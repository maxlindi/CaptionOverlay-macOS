using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CaptionOverlay.Core.Transcription;

/// <summary>
/// Local transcription of GGUF models (Parakeet and others) through transcribe.cpp (MIT,
/// github.com/handy-computer/transcribe.cpp): Vulkan GPU with CPU fallback. The native library is not part of the
/// repository; <c>scripts/fetch-transcribe.ps1</c> puts it into <c>native/transcribe</c>, the build copies it next to
/// the app. The models detect the spoken language themselves. One model instance, one inference at a time.
/// </summary>
public sealed class TranscribeCppTranscriber : ITranscriber
{
    private const int MinSamples = 16000;
    private const uint GgufMagic = 0x46554747; // "GGUF"

    // Backend registration is process-wide; native model loads and frees are serialized like whisper.cpp's.
    private static readonly SemaphoreSlim NativeGate = new(1, 1);
    private static bool _backendsReady;
    private static Native.LogCallback? _logCallback; // kept alive: the library holds the pointer

    private readonly SemaphoreSlim _inference = new(1, 1);
    private IntPtr _model;
    private IntPtr _session;

    private TranscribeCppTranscriber(string displayName, bool enablePartials, IntPtr model, IntPtr session, string runtime)
    {
        DisplayName = displayName;
        SupportsPartials = enablePartials;
        RuntimeDescription = runtime;
        _model = model;
        _session = session;
    }

    static TranscribeCppTranscriber() => NativeLibrary.SetDllImportResolver(typeof(TranscribeCppTranscriber).Assembly, Resolve);

    public static string NativeDirectory => Path.Combine(AppContext.BaseDirectory, "transcribe");

    public string DisplayName { get; }

    public string RuntimeDescription { get; }

    public bool SupportsPartials { get; }

    /// <summary>Loads the model (slow: seconds for large models). Throws <see cref="TranscriptionException"/> on invalid files.</summary>
    public static Task<TranscribeCppTranscriber> LoadAsync(
        LocalWhisperOptions options, GpuPreference gpu, ILogger? logger = null, CancellationToken ct = default)
    {
        logger ??= NullLogger.Instance;
        return Task.Run(() =>
        {
            if (!File.Exists(options.ModelPath))
            {
                throw new TranscriptionException(Loc.Format("Whisper_ModelNotFound", options.ModelPath)) { IsFatal = true };
            }
            if (!HasGgufMagic(options.ModelPath))
            {
                throw new TranscriptionException(Loc.Get("Gguf_InvalidModel")) { IsFatal = true };
            }

            var sw = Stopwatch.StartNew();
            NativeGate.Wait(ct);
            try
            {
                EnsureBackends(logger);
                Native.transcribe_model_load_params_init(out var parameters);
                if (gpu == GpuPreference.CpuOnly)
                {
                    parameters.Backend = Native.BackendCpu;
                }
                if (Native.transcribe_model_load_file(options.ModelPath, in parameters, out var model) != 0)
                {
                    throw new TranscriptionException(Loc.Get("Gguf_InvalidModel")) { IsFatal = true };
                }
                int status = Native.transcribe_session_init(model, IntPtr.Zero, out var session);
                if (status != 0)
                {
                    Native.transcribe_model_free(model);
                    throw new TranscriptionException(Native.Describe(status)) { IsFatal = true };
                }
                string backend = Marshal.PtrToStringUTF8(Native.transcribe_model_backend(model)) ?? "";
                string runtime = backend.StartsWith("Vulkan", StringComparison.OrdinalIgnoreCase) ? "GPU (Vulkan)"
                    : backend.StartsWith("Metal", StringComparison.OrdinalIgnoreCase) || backend.StartsWith("MTL", StringComparison.OrdinalIgnoreCase) ? "GPU (Metal)"
                    : backend.Equals("cpu", StringComparison.OrdinalIgnoreCase) ? "CPU" : backend;
                logger.LogInformation("Loaded model {Model} in {Ms} ms using transcribe.cpp {Version} on {Backend}",
                    Path.GetFileName(options.ModelPath), sw.ElapsedMilliseconds, Marshal.PtrToStringUTF8(Native.transcribe_version()), backend);
                // The very first GPU run on a PC compiles shaders (seconds): do it now, while the app shows "loading",
                // instead of delaying the first caption.
                var warmUp = new float[8 * 16000];
                var noise = new Random(1);
                for (int i = 0; i < warmUp.Length; i++)
                {
                    warmUp[i] = (float)(noise.NextDouble() - 0.5) * 0.02f;
                }
                _ = Native.transcribe_run(session, warmUp, warmUp.Length, IntPtr.Zero);
                return new TranscribeCppTranscriber(options.DisplayName, options.EnablePartials, model, session, runtime);
            }
            catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
            {
                throw new TranscriptionException(Loc.Get("Gguf_RuntimeMissing"), ex) { IsFatal = true };
            }
            finally
            {
                NativeGate.Release();
            }
        }, ct);
    }

    public async Task<TranscriptionResult> TranscribeAsync(float[] samples16kMono, TranscriptionOptions opts, CancellationToken ct)
    {
        float[] samples = samples16kMono;
        if (samples.Length < MinSamples)
        {
            samples = new float[MinSamples];
            samples16kMono.CopyTo(samples, 0);
        }

        await _inference.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_session == IntPtr.Zero, this);
            return await Task.Run(() =>
            {
                var sw = Stopwatch.StartNew();
                int status = Native.transcribe_run(_session, samples, samples.Length, IntPtr.Zero);
                if (status != 0)
                {
                    throw new TranscriptionException(Native.Describe(status));
                }
                string text = (Marshal.PtrToStringUTF8(Native.transcribe_full_text(_session)) ?? "").Trim();
                string? language = Marshal.PtrToStringUTF8(Native.transcribe_detected_language(_session));
                sw.Stop();
                var duration = TimeSpan.FromSeconds(samples16kMono.Length / 16000.0);
                IReadOnlyList<TranscribedSegment> segments = text.Length == 0 ? [] : [new TranscribedSegment(text, TimeSpan.Zero, duration, null)];
                return new TranscriptionResult(text, string.IsNullOrEmpty(language) ? null : language, segments, sw.Elapsed);
            }, ct).ConfigureAwait(false);
        }
        finally
        {
            _inference.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        // Wait for a running inference before freeing the native model.
        await _inference.WaitAsync().ConfigureAwait(false);
        try
        {
            await NativeGate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (_session != IntPtr.Zero)
                {
                    Native.transcribe_session_free(_session);
                    Native.transcribe_model_free(_model);
                    _session = _model = IntPtr.Zero;
                }
            }
            finally
            {
                NativeGate.Release();
            }
        }
        finally
        {
            _inference.Release();
        }
    }

    private static void EnsureBackends(ILogger logger)
    {
        if (_backendsReady)
        {
            return;
        }
        // The library prints diagnostics to stderr by default: only warnings and errors go to the app log.
        _logCallback = (level, message, _) =>
        {
            if (level is Native.LogWarn or Native.LogError)
            {
                logger.LogWarning("transcribe.cpp: {Message}", Marshal.PtrToStringUTF8(message)?.TrimEnd());
            }
        };
        Native.transcribe_log_set(_logCallback, IntPtr.Zero);
        int status = Native.transcribe_init_backends(NativeDirectory);
        if (status != 0)
        {
            throw new TranscriptionException(Loc.Get("Gguf_RuntimeMissing") + " " + Native.Describe(status)) { IsFatal = true };
        }
        _backendsReady = true;
    }

    private static IntPtr Resolve(string name, Assembly assembly, DllImportSearchPath? searchPath)
    {
        // A full path makes Windows look for the library's own dependencies (ggml*.dll) in the same folder.
        string file = OperatingSystem.IsWindows() ? name + ".dll" : OperatingSystem.IsMacOS() ? "lib" + name + ".dylib" : "lib" + name + ".so";
        string path = Path.Combine(NativeDirectory, file);
        return name == Native.Library && File.Exists(path) ? NativeLibrary.Load(path) : IntPtr.Zero;
    }

    private static bool HasGgufMagic(string path)
    {
        Span<byte> header = stackalloc byte[4];
        using var stream = File.OpenRead(path);
        return stream.Read(header) == 4 && BitConverter.ToUInt32(header) == GgufMagic;
    }

    /// <summary>The calls of transcribe.h (v0.5.1) used here; NULL parameters mean the library's defaults.</summary>
    private static class Native
    {
        public const string Library = "transcribe";
        public const int BackendCpu = 1;
        public const int LogWarn = 2;
        public const int LogError = 3;

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate void LogCallback(int level, IntPtr message, IntPtr userData);

        [StructLayout(LayoutKind.Sequential)]
        public struct ModelLoadParams
        {
            public ulong StructSize;
            public int Backend;
            public IntPtr Device;
            public byte NoMmap;
        }

        public static string Describe(int status) => Marshal.PtrToStringUTF8(transcribe_status_string(status)) ?? $"error {status}";

        [DllImport(Library)] public static extern void transcribe_log_set(LogCallback callback, IntPtr userData);
        [DllImport(Library)] public static extern IntPtr transcribe_version();
        [DllImport(Library)] public static extern IntPtr transcribe_status_string(int status);
        [DllImport(Library)] public static extern int transcribe_init_backends([MarshalAs(UnmanagedType.LPUTF8Str)] string directory);
        [DllImport(Library)] public static extern void transcribe_model_load_params_init(out ModelLoadParams parameters);
        [DllImport(Library)] public static extern int transcribe_model_load_file([MarshalAs(UnmanagedType.LPUTF8Str)] string path, in ModelLoadParams parameters, out IntPtr model);
        [DllImport(Library)] public static extern IntPtr transcribe_model_backend(IntPtr model);
        [DllImport(Library)] public static extern void transcribe_model_free(IntPtr model);
        [DllImport(Library)] public static extern int transcribe_session_init(IntPtr model, IntPtr parameters, out IntPtr session);
        [DllImport(Library)] public static extern void transcribe_session_free(IntPtr session);
        [DllImport(Library)] public static extern int transcribe_run(IntPtr session, float[] samples, int count, IntPtr parameters);
        [DllImport(Library)] public static extern IntPtr transcribe_full_text(IntPtr session);
        [DllImport(Library)] public static extern IntPtr transcribe_detected_language(IntPtr session);
    }
}
