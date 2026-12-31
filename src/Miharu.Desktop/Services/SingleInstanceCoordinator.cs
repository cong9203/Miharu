using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Miharu.Infrastructure.Platform;

namespace Miharu.Desktop.Services;

/// <summary>
/// Ensures a single primary Miharu instance per Windows user session using a session-local Mutex
/// and a <see cref="PipeOptions.CurrentUserOnly"/> Named Pipe for forwarding CLI/Open With arguments.
/// </summary>
internal sealed class SingleInstanceCoordinator : IDisposable
{
    private const int ConnectTimeoutTotalMs = 1500;
    private const int ReadTimeoutMs = 2000;
    private const int AckTimeoutMs = 1000;

    private readonly Mutex _mutex;
    private readonly string _pipeName;
    private readonly CancellationTokenSource _serverCts = new();
    private Task? _serverTask;
    private bool _disposed;

    private SingleInstanceCoordinator(Mutex mutex, string pipeName, bool isPrimaryInstance)
    {
        _mutex = mutex;
        _pipeName = pipeName;
        IsPrimaryInstance = isPrimaryInstance;
    }

    public bool IsPrimaryInstance { get; }

    public event Action<IReadOnlyList<string>>? ArgumentsReceived;

    /// <summary>
    /// Computes deterministic per-user Mutex and Named Pipe identifiers using pure <c>net11.0</c> APIs
    /// (zero extra Windows principal package dependency).
    /// </summary>
    public static (string MutexName, string PipeName) BuildSessionIdentifiers()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string userName = Environment.UserName;
        string rawKey = $"{localAppData}|{userName}".ToLowerInvariant();
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(rawKey));
        string hex = Convert.ToHexStringLower(hash.AsSpan(0, 8));
        return ($@"Local\Miharu.SingleInstance.{hex}", $"Miharu.Ipc.{hex}");
    }

    /// <summary>
    /// Attempts to acquire primary instance ownership for the current user session.
    /// When another instance already owns the Mutex, forwards <paramref name="args"/> over the Named Pipe
    /// and returns a coordinator with <see cref="IsPrimaryInstance"/> set to <see langword="false"/>.
    /// </summary>
    public static SingleInstanceCoordinator AcquireOrForward(IReadOnlyList<string> args)
    {
        (string mutexName, string pipeName) = BuildSessionIdentifiers();

        bool createdNew;
        Mutex mutex;
        try
        {
            mutex = new Mutex(initiallyOwned: true, mutexName, out createdNew);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("SingleInstanceCoordinator.Mutex", ex);
            // Fall back to allowing startup rather than crashing on restricted environments.
            return new SingleInstanceCoordinator(new Mutex(initiallyOwned: false), pipeName, isPrimaryInstance: true);
        }

        if (createdNew)
        {
            return new SingleInstanceCoordinator(mutex, pipeName, isPrimaryInstance: true);
        }

        try
        {
            ForwardToPrimary(pipeName, args);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("SingleInstanceCoordinator.ForwardToPrimary", ex);
        }

        mutex.Dispose();
        return new SingleInstanceCoordinator(new Mutex(initiallyOwned: false), pipeName, isPrimaryInstance: false);
    }

    /// <summary>
    /// Starts the asynchronous Named Pipe listener loop on the primary instance.
    /// </summary>
    public void StartServer()
    {
        if (!IsPrimaryInstance || _disposed || _serverTask is not null)
        {
            return;
        }

        _serverTask = Task.Run(() => RunServerLoopAsync(_serverCts.Token));
    }

    private static void ForwardToPrimary(string pipeName, IReadOnlyList<string> args)
    {
        var deadline = Environment.TickCount64 + ConnectTimeoutTotalMs;

        while (true)
        {
            int remainingMs = (int)(deadline - Environment.TickCount64);
            if (remainingMs <= 0)
            {
                CrashLogger.LogMessage("WARN", "SingleInstanceCoordinator.ForwardToPrimary", "Timed out connecting to primary instance pipe.");
                return;
            }

            try
            {
                using var client = new NamedPipeClientStream(
                    serverName: ".",
                    pipeName: pipeName,
                    direction: PipeDirection.InOut,
                    options: PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

                client.Connect(Math.Min(remainingMs, 400));

                using var writeCts = new CancellationTokenSource(AckTimeoutMs);
                SingleInstanceIpcProtocol.WriteRequestAsync(client, args, writeCts.Token).GetAwaiter().GetResult();

                using var ackCts = new CancellationTokenSource(AckTimeoutMs);
                int serverPid = SingleInstanceIpcProtocol.ReadAckAsync(client, ackCts.Token).GetAwaiter().GetResult();

                if (OperatingSystem.IsWindows() && serverPid > 0)
                {
                    _ = AllowSetForegroundWindow(serverPid);
                }

                return;
            }
            catch (TimeoutException)
            {
                // Primary may still be binding the pipe during cold start; retry briefly within total deadline.
                Thread.Sleep(50);
            }
            catch (IOException)
            {
                // Pipe busy or transiently restarting; retry briefly within total deadline.
                Thread.Sleep(50);
            }
        }
    }

    private async Task RunServerLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            NamedPipeServerStream? server = null;
            try
            {
                server = new NamedPipeServerStream(
                    pipeName: _pipeName,
                    direction: PipeDirection.InOut,
                    maxNumberOfServerInstances: 1,
                    transmissionMode: PipeTransmissionMode.Byte,
                    options: PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

                await server.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);

                using var readCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                readCts.CancelAfter(ReadTimeoutMs);

                IReadOnlyList<string> receivedArgs = await SingleInstanceIpcProtocol
                    .ReadRequestAsync(server, readCts.Token)
                    .ConfigureAwait(false);

                await SingleInstanceIpcProtocol
                    .WriteAckAsync(server, Environment.ProcessId, readCts.Token)
                    .ConfigureAwait(false);

                ArgumentsReceived?.Invoke(receivedArgs);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                CrashLogger.LogMessage("WARN", "SingleInstanceCoordinator.ServerLoop", $"IPC connection error: {ex.Message}");
                await Task.Delay(50, CancellationToken.None).ConfigureAwait(false);
            }
            finally
            {
                if (server is not null)
                {
                    try
                    {
                        await server.DisposeAsync().ConfigureAwait(false);
                    }
                    catch
                    {
                        // Ignore disposal errors on broken pipes.
                    }
                }
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _serverCts.Cancel();
        _serverCts.Dispose();

        if (IsPrimaryInstance)
        {
            try
            {
                _mutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // Mutex may not be owned if acquired in fallback mode or released on another thread.
            }
        }

        _mutex.Dispose();
    }

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(int dwProcessId);
}
