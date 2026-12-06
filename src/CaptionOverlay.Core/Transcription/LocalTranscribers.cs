using Microsoft.Extensions.Logging;

namespace CaptionOverlay.Core.Transcription;

/// <summary>Picks the local engine by model file: <c>*.gguf</c> runs on transcribe.cpp, everything else on whisper.cpp.</summary>
public static class LocalTranscribers
{
    public static bool IsGguf(string path) => path.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase);

    public static async Task<ITranscriber> LoadAsync(
        LocalWhisperOptions options, GpuPreference gpu, ILogger? logger = null, CancellationToken ct = default) =>
        IsGguf(options.ModelPath)
            ? await TranscribeCppTranscriber.LoadAsync(options, gpu, logger, ct).ConfigureAwait(false)
            : await LocalWhisperTranscriber.LoadAsync(options, gpu, logger, ct).ConfigureAwait(false);

    /// <summary>Validates that a file loads as a model (for custom model import).</summary>
    public static async Task ValidateModelAsync(string path, GpuPreference runtimePreference = GpuPreference.Auto, CancellationToken ct = default)
    {
        if (!IsGguf(path))
        {
            await LocalWhisperTranscriber.ValidateModelAsync(path, runtimePreference, ct).ConfigureAwait(false);
            return;
        }
        var t = await TranscribeCppTranscriber.LoadAsync(new LocalWhisperOptions { ModelPath = path }, GpuPreference.CpuOnly, null, ct).ConfigureAwait(false);
        await t.DisposeAsync().ConfigureAwait(false);
    }
}
