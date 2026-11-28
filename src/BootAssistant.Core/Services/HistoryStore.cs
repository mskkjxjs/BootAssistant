using BootAssistant.Core.Models;
using Microsoft.Data.Sqlite;

namespace BootAssistant.Core.Services;

/// <summary>
/// SQLite store for execution history (<c>data/history.db</c>) configured with WAL mode for safe concurrent access between GUI and Runner.
/// </summary>
public sealed class HistoryStore
{
    static HistoryStore()
    {
        SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_winsqlite3());
    }

    private readonly PortablePaths _paths;
    private readonly string _connectionString;
    private bool _initialized;
    private readonly Lock _initLock = new();

    public HistoryStore(PortablePaths paths)
    {
        _paths = paths;
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = paths.HistoryDbPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = true,
            DefaultTimeout = 5,
        }.ToString();
    }

    public void EnsureInitialized()
    {
        if (_initialized)
        {
            return;
        }

        lock (_initLock)
        {
            if (_initialized)
            {
                return;
            }

            _paths.EnsureDirectories();
            using SqliteConnection conn = OpenConnection(ensureInit: false);
            using SqliteCommand cmd = conn.CreateCommand();
            cmd.CommandText = """
                PRAGMA journal_mode = WAL;
                PRAGMA synchronous = NORMAL;
                PRAGMA busy_timeout = 5000;

                CREATE TABLE IF NOT EXISTS run_records (
                    run_id TEXT PRIMARY KEY,
                    task_id TEXT NOT NULL,
                    task_name TEXT NOT NULL,
                    trigger_source TEXT NOT NULL,
                    started_at_ticks INTEGER NOT NULL,
                    started_at_iso TEXT NOT NULL,
                    ended_at_iso TEXT,
                    duration_ms INTEGER,
                    exit_code INTEGER,
                    status TEXT NOT NULL,
                    log_relative_path TEXT,
                    output_summary TEXT NOT NULL DEFAULT '',
                    error_summary TEXT NOT NULL DEFAULT ''
                );

                CREATE INDEX IF NOT EXISTS idx_run_records_started ON run_records(started_at_ticks DESC);
                CREATE INDEX IF NOT EXISTS idx_run_records_task ON run_records(task_id, started_at_ticks DESC);
                CREATE INDEX IF NOT EXISTS idx_run_records_status ON run_records(status, started_at_ticks DESC);
                """;
            cmd.ExecuteNonQuery();
            _initialized = true;
        }
    }

    public void InsertStart(RunRecord record)
    {
        using SqliteConnection conn = OpenConnection();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO run_records (
                run_id, task_id, task_name, trigger_source,
                started_at_ticks, started_at_iso, ended_at_iso,
                duration_ms, exit_code, status,
                log_relative_path, output_summary, error_summary
            ) VALUES (
                $runId, $taskId, $taskName, $triggerSource,
                $startedTicks, $startedIso, $endedIso,
                $durationMs, $exitCode, $status,
                $logPath, $outSummary, $errSummary
            );
            """;
        BindRecordParameters(cmd, record);
        cmd.ExecuteNonQuery();
    }

    public void UpdateCompletion(RunRecord record)
    {
        using SqliteConnection conn = OpenConnection();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE run_records
            SET ended_at_iso = $endedIso,
                duration_ms = $durationMs,
                exit_code = $exitCode,
                status = $status,
                log_relative_path = $logPath,
                output_summary = $outSummary,
                error_summary = $errSummary
            WHERE run_id = $runId;
            """;
        BindRecordParameters(cmd, record);
        cmd.ExecuteNonQuery();
    }

    public RunRecord? GetById(string runId)
    {
        using SqliteConnection conn = OpenConnection();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM run_records WHERE run_id = $runId LIMIT 1;";
        cmd.Parameters.AddWithValue("$runId", runId);
        using SqliteDataReader reader = cmd.ExecuteReader();
        return reader.Read() ? ReadRow(reader) : null;
    }

    public RunRecord? GetLatestForTask(string taskId)
    {
        using SqliteConnection conn = OpenConnection();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT * FROM run_records
            WHERE task_id = $taskId
            ORDER BY started_at_ticks DESC
            LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("$taskId", taskId);
        using SqliteDataReader reader = cmd.ExecuteReader();
        return reader.Read() ? ReadRow(reader) : null;
    }

    public Dictionary<string, RunRecord> GetLatestByTaskIds()
    {
        using SqliteConnection conn = OpenConnection();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT r.*
            FROM run_records r
            INNER JOIN (
                SELECT task_id, MAX(started_at_ticks) AS max_ticks
                FROM run_records
                GROUP BY task_id
            ) latest ON r.task_id = latest.task_id AND r.started_at_ticks = latest.max_ticks;
            """;

        Dictionary<string, RunRecord> map = new(StringComparer.OrdinalIgnoreCase);
        using SqliteDataReader reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            RunRecord rec = ReadRow(reader);
            map[rec.TaskId] = rec;
        }

        return map;
    }

    public HistoryPageResult QueryPage(HistoryQueryFilter filter)
    {
        using SqliteConnection conn = OpenConnection();
        List<string> clauses = [];
        using SqliteCommand countCmd = conn.CreateCommand();
        using SqliteCommand pageCmd = conn.CreateCommand();

        if (!string.IsNullOrWhiteSpace(filter.TaskId))
        {
            clauses.Add("task_id = $taskId");
            countCmd.Parameters.AddWithValue("$taskId", filter.TaskId);
            pageCmd.Parameters.AddWithValue("$taskId", filter.TaskId);
        }

        if (filter.Status is { } status)
        {
            clauses.Add("status = $status");
            countCmd.Parameters.AddWithValue("$status", status.ToString());
            pageCmd.Parameters.AddWithValue("$status", status.ToString());
        }

        if (!string.IsNullOrWhiteSpace(filter.SearchKeyword))
        {
            clauses.Add("(task_name LIKE $kw OR output_summary LIKE $kw OR error_summary LIKE $kw OR trigger_source LIKE $kw)");
            string kw = $"%{filter.SearchKeyword.Trim()}%";
            countCmd.Parameters.AddWithValue("$kw", kw);
            pageCmd.Parameters.AddWithValue("$kw", kw);
        }

        if (filter.FromTime is { } from)
        {
            clauses.Add("started_at_ticks >= $fromTicks");
            countCmd.Parameters.AddWithValue("$fromTicks", from.UtcTicks);
            pageCmd.Parameters.AddWithValue("$fromTicks", from.UtcTicks);
        }

        if (filter.ToTime is { } to)
        {
            clauses.Add("started_at_ticks <= $toTicks");
            countCmd.Parameters.AddWithValue("$toTicks", to.UtcTicks);
            pageCmd.Parameters.AddWithValue("$toTicks", to.UtcTicks);
        }

        string whereSql = clauses.Count == 0 ? string.Empty : "WHERE " + string.Join(" AND ", clauses);

        countCmd.CommandText = $"SELECT COUNT(*) FROM run_records {whereSql};";
        int totalCount = Convert.ToInt32(countCmd.ExecuteScalar());

        int pageSize = Math.Clamp(filter.PageSize, 1, 500);
        int offset = Math.Max(0, filter.PageIndex) * pageSize;

        pageCmd.CommandText = $"""
            SELECT * FROM run_records
            {whereSql}
            ORDER BY started_at_ticks DESC
            LIMIT $limit OFFSET $offset;
            """;
        pageCmd.Parameters.AddWithValue("$limit", pageSize);
        pageCmd.Parameters.AddWithValue("$offset", offset);

        List<RunRecord> items = [];
        using SqliteDataReader reader = pageCmd.ExecuteReader();
        while (reader.Read())
        {
            items.Add(ReadRow(reader));
        }

        return new HistoryPageResult(items, totalCount);
    }

    public OverviewRunStats GetOverviewStats(DateTimeOffset now, int maxRecentFailures = 8)
    {
        using SqliteConnection conn = OpenConnection();
        long sinceTicks = now.AddHours(-24).UtcTicks;

        int succeeded = 0;
        int failed = 0;
        int running = 0;

        using (SqliteCommand aggCmd = conn.CreateCommand())
        {
            aggCmd.CommandText = """
                SELECT status, COUNT(*)
                FROM run_records
                WHERE started_at_ticks >= $sinceTicks OR status = 'Running'
                GROUP BY status;
                """;
            aggCmd.Parameters.AddWithValue("$sinceTicks", sinceTicks);

            using SqliteDataReader reader = aggCmd.ExecuteReader();
            while (reader.Read())
            {
                string st = reader.GetString(0);
                int count = reader.GetInt32(1);
                if (st == nameof(RunStatus.Succeeded))
                {
                    succeeded += count;
                }
                else if (st == nameof(RunStatus.Running))
                {
                    running += count;
                }
                else if (st is nameof(RunStatus.Failed) or nameof(RunStatus.TimedOut) or nameof(RunStatus.Killed))
                {
                    failed += count;
                }
            }
        }

        List<RunRecord> failures = [];
        using (SqliteCommand failCmd = conn.CreateCommand())
        {
            failCmd.CommandText = """
                SELECT * FROM run_records
                WHERE status IN ('Failed', 'TimedOut', 'Killed')
                ORDER BY started_at_ticks DESC
                LIMIT $limit;
                """;
            failCmd.Parameters.AddWithValue("$limit", maxRecentFailures);

            using SqliteDataReader reader = failCmd.ExecuteReader();
            while (reader.Read())
            {
                failures.Add(ReadRow(reader));
            }
        }

        return new OverviewRunStats(succeeded, failed, running, failures);
    }

    public TaskRunStats GetTaskStats(string taskId, int maxRecent = 20)
    {
        using SqliteConnection conn = OpenConnection();
        int total = 0;
        int succeeded = 0;
        int failed = 0;
        double avgDuration = 0;

        using (SqliteCommand cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT
                    COUNT(*),
                    SUM(CASE WHEN status = 'Succeeded' THEN 1 ELSE 0 END),
                    SUM(CASE WHEN status IN ('Failed', 'TimedOut', 'Killed') THEN 1 ELSE 0 END),
                    AVG(CASE WHEN duration_ms IS NOT NULL THEN duration_ms END)
                FROM run_records
                WHERE task_id = $taskId AND status != 'Running';
                """;
            cmd.Parameters.AddWithValue("$taskId", taskId);

            using SqliteDataReader reader = cmd.ExecuteReader();
            if (reader.Read())
            {
                total = reader.IsDBNull(0) ? 0 : reader.GetInt32(0);
                succeeded = reader.IsDBNull(1) ? 0 : reader.GetInt32(1);
                failed = reader.IsDBNull(2) ? 0 : reader.GetInt32(2);
                avgDuration = reader.IsDBNull(3) ? 0 : reader.GetDouble(3);
            }
        }

        List<RunRecord> recent = [];
        using (SqliteCommand listCmd = conn.CreateCommand())
        {
            listCmd.CommandText = """
                SELECT * FROM run_records
                WHERE task_id = $taskId
                ORDER BY started_at_ticks DESC
                LIMIT $limit;
                """;
            listCmd.Parameters.AddWithValue("$taskId", taskId);
            listCmd.Parameters.AddWithValue("$limit", maxRecent);
            using SqliteDataReader reader = listCmd.ExecuteReader();
            while (reader.Read())
            {
                recent.Add(ReadRow(reader));
            }
        }

        double rate = total > 0 ? Math.Round(succeeded * 100.0 / total, 1) : 0;
        return new TaskRunStats(total, succeeded, failed, rate, avgDuration, recent);
    }

    public void PruneTaskAndGlobalRetention(string taskId, LogRetentionPolicy policy)
    {
        using SqliteConnection conn = OpenConnection();
        List<(string RunId, string? LogPath)> toDelete = [];

        // 1. Per-task max runs
        if (policy.MaxRunsPerTask > 0)
        {
            using SqliteCommand cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT run_id, log_relative_path FROM run_records
                WHERE task_id = $taskId AND status != 'Running'
                ORDER BY started_at_ticks DESC
                LIMIT -1 OFFSET $keepCount;
                """;
            cmd.Parameters.AddWithValue("$taskId", taskId);
            cmd.Parameters.AddWithValue("$keepCount", policy.MaxRunsPerTask);
            using SqliteDataReader reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                toDelete.Add((reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1)));
            }
        }

        // 2. Max age days
        if (policy.MaxAgeDays > 0)
        {
            long cutoffTicks = DateTimeOffset.Now.AddDays(-policy.MaxAgeDays).UtcTicks;
            using SqliteCommand cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT run_id, log_relative_path FROM run_records
                WHERE started_at_ticks < $cutoff AND status != 'Running';
                """;
            cmd.Parameters.AddWithValue("$cutoff", cutoffTicks);
            using SqliteDataReader reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                toDelete.Add((reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1)));
            }
        }

        DeleteRecordsAndLogs(conn, toDelete);

        // 3. Total log folder size limit
        if (policy.MaxTotalSizeMb > 0 && Directory.Exists(_paths.LogsDirectory))
        {
            long maxBytes = policy.MaxTotalSizeMb * 1024L * 1024L;
            long currentBytes = GetLogsDiskUsageBytes();
            if (currentBytes > maxBytes)
            {
                List<(string RunId, string? LogPath)> oldest = [];
                using SqliteCommand cmd = conn.CreateCommand();
                cmd.CommandText = """
                    SELECT run_id, log_relative_path FROM run_records
                    WHERE log_relative_path IS NOT NULL AND status != 'Running'
                    ORDER BY started_at_ticks ASC
                    LIMIT 200;
                    """;
                using SqliteDataReader reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    oldest.Add((reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1)));
                }

                List<(string RunId, string? LogPath)> sizePruned = [];
                foreach ((string runId, string? relLog) in oldest)
                {
                    if (currentBytes <= maxBytes)
                    {
                        break;
                    }

                    if (!string.IsNullOrEmpty(relLog))
                    {
                        string full = _paths.ResolveDataRelativePath(relLog);
                        if (File.Exists(full))
                        {
                            currentBytes -= new FileInfo(full).Length;
                        }
                    }

                    sizePruned.Add((runId, relLog));
                }

                DeleteRecordsAndLogs(conn, sizePruned);
            }
        }
    }

    public void ClearAllHistory()
    {
        using SqliteConnection conn = OpenConnection();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM run_records WHERE status != 'Running';";
        cmd.ExecuteNonQuery();

        if (Directory.Exists(_paths.LogsDirectory))
        {
            foreach (string file in Directory.EnumerateFiles(_paths.LogsDirectory, "*.log", SearchOption.AllDirectories))
            {
                try
                {
                    File.Delete(file);
                }
                catch
                {
                    // Ignore open file currently written by a running task
                }
            }
        }
    }

    public long GetLogsDiskUsageBytes()
    {
        long total = 0;
        try
        {
            if (Directory.Exists(_paths.LogsDirectory))
            {
                foreach (string f in Directory.EnumerateFiles(_paths.LogsDirectory, "*", SearchOption.AllDirectories))
                {
                    total += new FileInfo(f).Length;
                }
            }

            if (File.Exists(_paths.HistoryDbPath))
            {
                total += new FileInfo(_paths.HistoryDbPath).Length;
            }
        }
        catch
        {
            // Ignore transient access error
        }

        return total;
    }

    public string ReadLogText(RunRecord record)
    {
        if (string.IsNullOrWhiteSpace(record.LogRelativePath))
        {
            return string.Empty;
        }

        string fullPath = _paths.ResolveDataRelativePath(record.LogRelativePath);
        if (!File.Exists(fullPath))
        {
            return string.Empty;
        }

        using FileStream fs = new(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using StreamReader sr = new(fs, System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return sr.ReadToEnd();
    }

    private void DeleteRecordsAndLogs(SqliteConnection conn, List<(string RunId, string? LogPath)> records)
    {
        if (records.Count == 0)
        {
            return;
        }

        HashSet<string> seen = new(StringComparer.Ordinal);
        using SqliteTransaction tx = conn.BeginTransaction();
        using SqliteCommand delCmd = conn.CreateCommand();
        delCmd.Transaction = tx;
        delCmd.CommandText = "DELETE FROM run_records WHERE run_id = $runId;";
        SqliteParameter runIdParam = delCmd.Parameters.Add("$runId", SqliteType.Text);

        foreach ((string runId, string? relLog) in records)
        {
            if (!seen.Add(runId))
            {
                continue;
            }

            runIdParam.Value = runId;
            delCmd.ExecuteNonQuery();

            if (!string.IsNullOrWhiteSpace(relLog))
            {
                try
                {
                    string full = _paths.ResolveDataRelativePath(relLog);
                    if (File.Exists(full))
                    {
                        File.Delete(full);
                    }
                }
                catch
                {
                    // Ignore deletion error
                }
            }
        }

        tx.Commit();
    }

    private SqliteConnection OpenConnection(bool ensureInit = true)
    {
        if (ensureInit)
        {
            EnsureInitialized();
        }

        SqliteConnection conn = new(_connectionString);
        conn.Open();
        return conn;
    }

    private static void BindRecordParameters(SqliteCommand cmd, RunRecord record)
    {
        cmd.Parameters.AddWithValue("$runId", record.RunId);
        cmd.Parameters.AddWithValue("$taskId", record.TaskId);
        cmd.Parameters.AddWithValue("$taskName", record.TaskNameSnapshot);
        cmd.Parameters.AddWithValue("$triggerSource", record.TriggerSource);
        cmd.Parameters.AddWithValue("$startedTicks", record.StartedAt.UtcTicks);
        cmd.Parameters.AddWithValue("$startedIso", record.StartedAt.ToString("O"));
        cmd.Parameters.AddWithValue("$endedIso", (object?)record.EndedAt?.ToString("O") ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$durationMs", (object?)record.DurationMs ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$exitCode", (object?)record.ExitCode ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$status", record.Status.ToString());
        cmd.Parameters.AddWithValue("$logPath", (object?)record.LogRelativePath ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$outSummary", record.OutputSummary ?? string.Empty);
        cmd.Parameters.AddWithValue("$errSummary", record.ErrorSummary ?? string.Empty);
    }

    private static RunRecord ReadRow(SqliteDataReader reader)
    {
        int runIdOrd = reader.GetOrdinal("run_id");
        int taskIdOrd = reader.GetOrdinal("task_id");
        int taskNameOrd = reader.GetOrdinal("task_name");
        int triggerOrd = reader.GetOrdinal("trigger_source");
        int startedIsoOrd = reader.GetOrdinal("started_at_iso");
        int endedIsoOrd = reader.GetOrdinal("ended_at_iso");
        int durationOrd = reader.GetOrdinal("duration_ms");
        int exitCodeOrd = reader.GetOrdinal("exit_code");
        int statusOrd = reader.GetOrdinal("status");
        int logPathOrd = reader.GetOrdinal("log_relative_path");
        int outSumOrd = reader.GetOrdinal("output_summary");
        int errSumOrd = reader.GetOrdinal("error_summary");

        string statusText = reader.GetString(statusOrd);
        if (!Enum.TryParse(statusText, ignoreCase: true, out RunStatus status))
        {
            status = RunStatus.Failed;
        }

        return new RunRecord
        {
            RunId = reader.GetString(runIdOrd),
            TaskId = reader.GetString(taskIdOrd),
            TaskNameSnapshot = reader.GetString(taskNameOrd),
            TriggerSource = reader.GetString(triggerOrd),
            StartedAt = DateTimeOffset.Parse(reader.GetString(startedIsoOrd)),
            EndedAt = reader.IsDBNull(endedIsoOrd) ? null : DateTimeOffset.Parse(reader.GetString(endedIsoOrd)),
            DurationMs = reader.IsDBNull(durationOrd) ? null : reader.GetInt64(durationOrd),
            ExitCode = reader.IsDBNull(exitCodeOrd) ? null : reader.GetInt32(exitCodeOrd),
            Status = status,
            LogRelativePath = reader.IsDBNull(logPathOrd) ? null : reader.GetString(logPathOrd),
            OutputSummary = reader.IsDBNull(outSumOrd) ? string.Empty : reader.GetString(outSumOrd),
            ErrorSummary = reader.IsDBNull(errSumOrd) ? string.Empty : reader.GetString(errSumOrd),
        };
    }
}
