using System.IO.Pipes;

namespace CaptionOverlay.App.Infrastructure;

/// <summary>
/// One instance per user. The first instance owns a lock file and listens on a local pipe (a Unix socket on macOS);
/// a second launch pings that pipe, so the first one brings its settings window forward, and exits.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private const string PipeName = "CaptionOverlay.Activate";
    private readonly FileStream _lock;
    private readonly CancellationTokenSource _cts = new();

    private SingleInstance(FileStream lockFile, Action onActivate)
    {
        _lock = lockFile;
        _ = Task.Run(async () =>
        {
            while (!_cts.IsCancellationRequested)
            {
                try
                {
                    await using var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                    await server.WaitForConnectionAsync(_cts.Token).ConfigureAwait(false);
                    onActivate();
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (IOException)
                {
                    await Task.Delay(200).ConfigureAwait(false);
                }
            }
        });
    }

    /// <summary>Returns null if another instance is already running (it has been asked to show itself).</summary>
    public static SingleInstance? TryAcquire(Action onActivate)
    {
        string path = Path.Combine(Path.GetTempPath(), $"CaptionOverlay.{Environment.UserName}.lock");
        try
        {
            var stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            return new SingleInstance(stream, onActivate);
        }
        catch (IOException)
        {
            try
            {
                using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
                client.Connect(1000);
            }
            catch (Exception ex) when (ex is TimeoutException or IOException)
            {
                // the other instance is starting up or shutting down
            }
            return null;
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        _lock.Dispose();
    }
}
