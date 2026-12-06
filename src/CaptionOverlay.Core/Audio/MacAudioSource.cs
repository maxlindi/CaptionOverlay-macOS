using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NAudio.Wave;

namespace CaptionOverlay.Core.Audio;

public sealed record AudioDeviceInfo(string Id, string Name, bool IsDefault);

public sealed record AudioAppInfo(string BundleId, string Name);

/// <summary>
/// macOS audio capture through the <c>captionaudio</c> helper (ScreenCaptureKit, see macos/captionaudio): all system
/// audio, the audio of one app, or the microphone. The helper writes a JSON header line followed by raw float32
/// samples; closing its stdin stops it. Device ids: <see cref="SystemId"/>, <see cref="MicrophoneId"/> or
/// <c>app:&lt;bundle id&gt;</c>.
/// </summary>
public sealed class MacAudioSource : IAudioSource
{
    public const string SystemId = "system";
    public const string MicrophoneId = "mic";
    public const string AppPrefix = "app:";

    private readonly string _mode;
    private readonly ILogger _logger;
    private readonly CancellationTokenSource _cts = new();
    private Process? _process;
    private Task? _reader;

    public MacAudioSource(string? deviceId, ILogger<MacAudioSource>? logger = null)
    {
        _mode = string.IsNullOrEmpty(deviceId) ? SystemId : deviceId;
        _logger = (ILogger?)logger ?? NullLogger.Instance;
    }

    public static bool IsAppId(string? deviceId) => deviceId?.StartsWith(AppPrefix, StringComparison.Ordinal) == true;

    public static string HelperPath => Path.Combine(AppContext.BaseDirectory, "helper", "captionaudio");

    public WaveFormat? SourceFormat { get; private set; }

    public bool IsLive => true;

    public event Action<AudioChunk>? SamplesAvailable;

    public event Action<string>? StatusChanged;

    public event Action? Completed
    {
        add { }
        remove { }
    }

    public static IReadOnlyList<AudioDeviceInfo> GetInputDevices() => [new(MicrophoneId, Loc.Get("Audio_Microphone"), false)];

    public static IReadOnlyList<AudioDeviceInfo> GetOutputDevices() => [new(SystemId, Loc.Get("Audio_SystemAudio"), true)];

    /// <summary>Running apps that can be captured on their own. Empty if the permission is missing.</summary>
    public static async Task<IReadOnlyList<AudioAppInfo>> GetApplicationsAsync(CancellationToken ct = default)
    {
        var result = new List<AudioAppInfo>();
        try
        {
            using var process = Start("list-apps");
            string output = await process.StandardOutput.ReadToEndAsync(ct).ConfigureAwait(false);
            await process.WaitForExitAsync(ct).ConfigureAwait(false);
            foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                using var doc = JsonDocument.Parse(line);
                result.Add(new AudioAppInfo(doc.RootElement.GetProperty("id").GetString()!, doc.RootElement.GetProperty("name").GetString()!));
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or JsonException or IOException or InvalidOperationException)
        {
            // Helper missing or not permitted: the list stays empty.
        }
        return result;
    }

    /// <summary>True if macOS allows capturing system audio for this app (Screen &amp; System Audio Recording).</summary>
    public static async Task<bool> HasPermissionAsync()
    {
        try
        {
            using var process = Start("check");
            await process.WaitForExitAsync().ConfigureAwait(false);
            return process.ExitCode == 0;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    public async Task StartAsync(CancellationToken ct)
    {
        if (!File.Exists(HelperPath))
        {
            throw new InvalidOperationException(Loc.Get("Audio_HelperMissing"));
        }
        string[] args = IsAppId(_mode) ? ["app", _mode[AppPrefix.Length..]] : [_mode == MicrophoneId ? "mic" : "system"];
        _process = Start(args);
        // The first line is the format header; if the helper exits before it, its stderr says why.
        string? header = await _process.StandardOutput.ReadLineAsync(ct).ConfigureAwait(false);
        if (header is null)
        {
            string error = (await _process.StandardError.ReadToEndAsync(ct).ConfigureAwait(false)).Trim();
            await _process.WaitForExitAsync(ct).ConfigureAwait(false);
            throw new InvalidOperationException(Describe(error, _process.ExitCode));
        }
        using (var doc = JsonDocument.Parse(header))
        {
            SourceFormat = WaveFormat.CreateIeeeFloatWaveFormat(doc.RootElement.GetProperty("rate").GetInt32(), doc.RootElement.GetProperty("channels").GetInt32());
        }
        _logger.LogInformation("macOS audio capture started ({Mode}, {Rate} Hz, {Channels} ch)", _mode, SourceFormat.SampleRate, SourceFormat.Channels);
        _ = Task.Run(() => PumpStderrAsync(_process));
        _reader = Task.Run(() => ReadSamplesAsync(_process, _cts.Token));
    }

    public async Task StopAsync()
    {
        await _cts.CancelAsync().ConfigureAwait(false);
        var process = _process;
        _process = null;
        if (process is not null)
        {
            try
            {
                process.StandardInput.Close(); // the helper exits when stdin closes
                if (!process.WaitForExit(1500))
                {
                    process.Kill();
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException)
            {
                // already gone
            }
            process.Dispose();
        }
        if (_reader is not null)
        {
            await Task.WhenAny(_reader, Task.Delay(1000)).ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);

    private async Task ReadSamplesAsync(Process process, CancellationToken ct)
    {
        var format = SourceFormat!;
        int frameBytes = sizeof(float) * format.Channels;
        var buffer = new byte[frameBytes * 2048];
        int filled = 0;
        try
        {
            var stream = process.StandardOutput.BaseStream;
            while (!ct.IsCancellationRequested)
            {
                int read = await stream.ReadAsync(buffer.AsMemory(filled), ct).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }
                filled += read;
                int usable = filled / frameBytes * frameBytes;
                if (usable == 0)
                {
                    continue;
                }
                var samples = new float[usable / sizeof(float)];
                Buffer.BlockCopy(buffer, 0, samples, 0, usable);
                Buffer.BlockCopy(buffer, usable, buffer, 0, filled - usable);
                filled -= usable;
                SamplesAvailable?.Invoke(new AudioChunk(samples, format.SampleRate, format.Channels));
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException)
        {
            // stopping
        }
        if (!ct.IsCancellationRequested)
        {
            StatusChanged?.Invoke(Loc.Get("Audio_CaptureEnded"));
        }
    }

    private async Task PumpStderrAsync(Process process)
    {
        try
        {
            while (await process.StandardError.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                _logger.LogInformation("captionaudio: {Line}", line);
                if (line.StartsWith("error:", StringComparison.Ordinal))
                {
                    StatusChanged?.Invoke(Describe(line, 0));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
            // process ended
        }
    }

    private static string Describe(string helperMessage, int exitCode)
    {
        if (exitCode == 3 || helperMessage.Contains("permission", StringComparison.Ordinal))
        {
            return Loc.Get("Audio_PermissionMissing");
        }
        if (exitCode == 4 || helperMessage.Contains("app-not-running", StringComparison.Ordinal))
        {
            return Loc.Get("Audio_AppNotRunning");
        }
        return helperMessage.Length > 0 ? helperMessage : Loc.Get("Audio_CaptureEnded");
    }

    private static Process Start(params string[] args)
    {
        var info = new ProcessStartInfo(HelperPath)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var a in args)
        {
            info.ArgumentList.Add(a);
        }
        return Process.Start(info) ?? throw new InvalidOperationException("captionaudio could not be started");
    }
}
