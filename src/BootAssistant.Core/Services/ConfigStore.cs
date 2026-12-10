using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BootAssistant.Core.Models;

namespace BootAssistant.Core.Services;

/// <summary>
/// Thread-safe and cross-process atomic store for <c>data/config.json</c>.
/// Uses a named mutex and write-temp-then-replace to prevent corruption when GUI and Runner access concurrently.
/// </summary>
public sealed class ConfigStore
{
    private readonly PortablePaths _paths;
    private readonly AppLogger _logger;
    private readonly string _mutexName;

    public ConfigStore(PortablePaths paths, AppLogger? logger = null)
    {
        _paths = paths;
        _logger = logger ?? new AppLogger(paths, "ConfigStore");
        _mutexName = BuildMutexName(paths.ConfigFilePath);
    }

    public PortablePaths Paths => _paths;

    public AppConfig Load()
    {
        return ExecuteWithMutex(() =>
        {
            if (!File.Exists(_paths.ConfigFilePath))
            {
                return CreateDefaultConfig();
            }

            try
            {
                string json = File.ReadAllText(_paths.ConfigFilePath, Encoding.UTF8);
                AppConfig? config = JsonSerializer.Deserialize(json, CoreJsonContext.Default.AppConfig);
                if (config is null)
                {
                    return CreateDefaultConfig();
                }

                if (MigrateIfNeeded(config, _paths))
                {
                    // Persist migrated task-level delays & synced .ps1 Start-Sleep blocks
                    string migratedJson = JsonSerializer.Serialize(config, CoreJsonContext.Default.AppConfig);
                    File.WriteAllText(_paths.ConfigFilePath, migratedJson, new UTF8Encoding(false));
                }
                EnsureDefaultMappings(config);
                return config;
            }
            catch (Exception ex)
            {
                _logger.Error("Failed to parse config.json; backing up corrupt file and returning defaults.", ex);
                TryBackupCorruptConfig();
                return CreateDefaultConfig();
            }
        });
    }

    public void Save(AppConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        ExecuteWithMutex(() =>
        {
            _paths.EnsureDirectories();
            config.SchemaVersion = AppConfig.CurrentSchemaVersion;

            string json = JsonSerializer.Serialize(config, CoreJsonContext.Default.AppConfig);
            string tempPath = $"{_paths.ConfigFilePath}.{Guid.NewGuid():N}.tmp";

            try
            {
                File.WriteAllText(tempPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                File.Move(tempPath, _paths.ConfigFilePath, overwrite: true);
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    try
                    {
                        File.Delete(tempPath);
                    }
                    catch
                    {
                        // Ignore cleanup error
                    }
                }
            }

            return true;
        });
    }

    public T Mutate<T>(Func<AppConfig, T> mutator)
    {
        return ExecuteWithMutex(() =>
        {
            AppConfig config;
            if (!File.Exists(_paths.ConfigFilePath))
            {
                config = CreateDefaultConfig();
            }
            else
            {
                string json = File.ReadAllText(_paths.ConfigFilePath, Encoding.UTF8);
                config = JsonSerializer.Deserialize(json, CoreJsonContext.Default.AppConfig) ?? CreateDefaultConfig();
                MigrateIfNeeded(config, _paths);
                EnsureDefaultMappings(config);
            }

            T result = mutator(config);

            _paths.EnsureDirectories();
            config.SchemaVersion = AppConfig.CurrentSchemaVersion;
            string outJson = JsonSerializer.Serialize(config, CoreJsonContext.Default.AppConfig);
            string tempPath = $"{_paths.ConfigFilePath}.{Guid.NewGuid():N}.tmp";
            File.WriteAllText(tempPath, outJson, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Move(tempPath, _paths.ConfigFilePath, overwrite: true);

            return result;
        });
    }

    private static AppConfig CreateDefaultConfig() => new()
    {
        SchemaVersion = AppConfig.CurrentSchemaVersion,
        Groups =
        [
            new TaskGroup { Id = "startup", Name = "登录与启动", SortOrder = 0 },
            new TaskGroup { Id = "maintenance", Name = "定时维护", SortOrder = 1 },
        ],
        Tags =
        [
            new TaskTag { Id = "silent", Name = "静默", ColorHex = "#3B82F6" },
            new TaskTag { Id = "daily", Name = "日常", ColorHex = "#10B981" },
            new TaskTag { Id = "network", Name = "网络", ColorHex = "#8B5CF6" },
        ],
    };

    private static bool MigrateIfNeeded(AppConfig config, PortablePaths paths)
    {
        bool changed = false;
        if (config.SchemaVersion < 1)
        {
            config.SchemaVersion = 1;
            changed = true;
        }

        if (string.IsNullOrWhiteSpace(config.TaskFolder))
        {
            config.TaskFolder = @"\BootAssistant";
            changed = true;
        }

        // Migrate any legacy trigger-level DelaySeconds up to task-level DelaySeconds and embed Start-Sleep into managed .ps1 scripts
        foreach (TaskDefinition task in config.Tasks)
        {
            int maxTriggerDelay = 0;
            foreach (TriggerDefinition trig in task.Triggers)
            {
                if (trig.DelaySeconds > 0)
                {
                    if (trig.DelaySeconds > maxTriggerDelay)
                    {
                        maxTriggerDelay = trig.DelaySeconds;
                    }

                    trig.DelaySeconds = 0;
                    changed = true;
                }
            }

            if (task.DelaySeconds == 0 && maxTriggerDelay > 0)
            {
                task.DelaySeconds = maxTriggerDelay;
                changed = true;
            }

            if (Ps1DelaySynchronizer.IsPowerShellScriptPath(task.ScriptPath))
            {
                string fullPs1 = paths.ResolvePath(task.ScriptPath);
                if (task.DelaySeconds > 0 && paths.IsInsideBaseDirectory(fullPs1) && File.Exists(fullPs1))
                {
                    Ps1DelaySynchronizer.TrySyncPs1File(paths, task.ScriptPath, task.DelaySeconds);
                }
                else if (task.DelaySeconds == 0 && Ps1DelaySynchronizer.TryReadEmbeddedDelaySeconds(fullPs1) is { } embeddedSec && embeddedSec > 0)
                {
                    task.DelaySeconds = embeddedSec;
                    changed = true;
                }
            }
        }

        return changed;
    }

    private static void EnsureDefaultMappings(AppConfig config)
    {
        if (config.Settings.InterpreterMappings.Count == 0)
        {
            config.Settings.InterpreterMappings = InterpreterMapping.CreateDefaults();
        }
    }

    private void TryBackupCorruptConfig()
    {
        try
        {
            string backup = $"{_paths.ConfigFilePath}.{DateTime.Now:yyyyMMddHHmmss}.corrupt.bak";
            File.Copy(_paths.ConfigFilePath, backup, overwrite: true);
        }
        catch
        {
            // Ignore backup errors
        }
    }

    private T ExecuteWithMutex<T>(Func<T> action)
    {
        using Mutex mutex = new(initiallyOwned: false, _mutexName);
        bool acquired = false;
        try
        {
            try
            {
                acquired = mutex.WaitOne(TimeSpan.FromSeconds(10));
            }
            catch (AbandonedMutexException)
            {
                acquired = true;
            }

            return action();
        }
        finally
        {
            if (acquired)
            {
                mutex.ReleaseMutex();
            }
        }
    }

    private static string BuildMutexName(string path)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(path.ToUpperInvariant()));
        return $"Local\\BootAssistant_Cfg_{Convert.ToHexString(hash)[..16]}";
    }
}
