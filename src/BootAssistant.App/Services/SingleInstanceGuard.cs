using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;

namespace BootAssistant.App.Services;

/// <summary>
/// Ensures single-instance GUI execution per portable directory and activates the running window when opened again.
/// </summary>
public sealed class SingleInstanceGuard : IDisposable
{
    private readonly Mutex _mutex;
    private readonly bool _ownsMutex;
    private readonly string _pipeName;
    private readonly CancellationTokenSource _cts = new();

    private SingleInstanceGuard(Mutex mutex, bool ownsMutex, string pipeName)
    {
        _mutex = mutex;
        _ownsMutex = ownsMutex;
        _pipeName = pipeName;
    }

    public bool IsFirstInstance => _ownsMutex;

    public static SingleInstanceGuard AcquireOrNotifyExisting(string baseDirectory)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(baseDirectory.ToUpperInvariant()));
        string token = Convert.ToHexString(hash)[..16];
        string mutexName = $"Local\\BootAssistant_Gui_{token}";
        string pipeName = $"BootAssistant_Pipe_{token}";

        Mutex mutex = new(initiallyOwned: true, mutexName, out bool createdNew);
        if (!createdNew)
        {
            TrySignalExistingInstance(pipeName);
        }

        return new SingleInstanceGuard(mutex, createdNew, pipeName);
    }

    public void StartListeningForActivation(Action onActivateRequested)
    {
        if (!_ownsMutex)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            while (!_cts.IsCancellationRequested)
            {
                try
                {
                    await using NamedPipeServerStream server = new(
                        _pipeName,
                        PipeDirection.In,
                        1,
                        PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous);

                    await server.WaitForConnectionAsync(_cts.Token).ConfigureAwait(false);
                    using StreamReader reader = new(server, Encoding.UTF8);
                    string? cmd = await reader.ReadLineAsync(_cts.Token).ConfigureAwait(false);
                    if (string.Equals(cmd, "ACTIVATE", StringComparison.OrdinalIgnoreCase))
                    {
                        onActivateRequested();
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    await Task.Delay(500).ConfigureAwait(false);
                }
            }
        });
    }

    private static void TrySignalExistingInstance(string pipeName)
    {
        try
        {
            using NamedPipeClientStream client = new(".", pipeName, PipeDirection.Out);
            client.Connect(800);
            using StreamWriter writer = new(client, Encoding.UTF8) { AutoFlush = true };
            writer.WriteLine("ACTIVATE");
        }
        catch
        {
            // Ignore if existing instance is shutting down
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        if (_ownsMutex)
        {
            try
            {
                _mutex.ReleaseMutex();
            }
            catch
            {
                // Ignore thread affinity mismatch on process exit
            }
        }

        _mutex.Dispose();
        _cts.Dispose();
    }
}
