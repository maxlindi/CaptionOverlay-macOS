using System.Runtime.InteropServices;

namespace CaptionOverlay.Core.Diagnostics;

public sealed record GpuInfo(string Name, string Vendor, long DedicatedMemoryBytes, bool IsLikelyDiscrete);

public sealed record HardwareSummary(
    int PhysicalCores,
    int LogicalProcessors,
    long TotalMemoryBytes,
    IReadOnlyList<GpuInfo> Gpus)
{
    public GpuInfo? BestGpu => Gpus.OrderByDescending(g => g.IsLikelyDiscrete).ThenByDescending(g => g.DedicatedMemoryBytes).FirstOrDefault();

    public override string ToString()
    {
        var gpus = Gpus.Count == 0 ? "none detected" : string.Join("; ", Gpus.Select(g => $"{g.Name} ({g.DedicatedMemoryBytes / (1024 * 1024)} MB)"));
        return $"CPU: {PhysicalCores} cores / {LogicalProcessors} threads, RAM: {TotalMemoryBytes / (1024 * 1024 * 1024.0):F1} GB, GPU: {gpus}";
    }

    /// <summary>Localized one-line summary for the UI (<see cref="ToString"/> stays English for logs and diagnostics).</summary>
    public string Describe() => Loc.Format("Hardware_Summary", PhysicalCores, LogicalProcessors, TotalMemoryBytes / (1024 * 1024 * 1024.0),
        Gpus.Count == 0 ? Loc.Get("Hardware_NoGpu") : string.Join("; ", Gpus.Select(g => $"{g.Name} ({g.DedicatedMemoryBytes / (1024 * 1024)} MB)")));
}

public static partial class HardwareInfo
{
    private static readonly Lazy<int> PhysicalCores = new(QueryPhysicalCores);

    public static int PhysicalCoreCount => PhysicalCores.Value;

    public static HardwareSummary Query() => new(PhysicalCoreCount, Environment.ProcessorCount, QueryTotalMemory(), QueryGpus());

    private static int QueryPhysicalCores() => SysctlInt("hw.physicalcpu") is > 0 and var n ? (int)n : Environment.ProcessorCount;

    private static long QueryTotalMemory() => SysctlInt("hw.memsize") ?? GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;

    /// <summary>
    /// Apple Silicon has one GPU that shares the unified memory with the CPU. It always counts as capable: Metal runs
    /// the models. (Intel Macs report their CPU name and no GPU hint.)
    /// </summary>
    private static List<GpuInfo> QueryGpus()
    {
        string chip = SysctlString("machdep.cpu.brand_string") ?? "";
        if (RuntimeInformation.ProcessArchitecture == Architecture.Arm64 || chip.StartsWith("Apple", StringComparison.Ordinal))
        {
            return [new GpuInfo(string.IsNullOrEmpty(chip) ? "Apple GPU" : chip + " GPU", "Apple", QueryTotalMemory(), true)];
        }
        return [];
    }

    private static long? SysctlInt(string name)
    {
        try
        {
            nuint size = 8;
            long value = 0;
            return OperatingSystem.IsMacOS() && sysctlbyname(name, ref value, ref size, IntPtr.Zero, 0) == 0 ? value : null;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    private static string? SysctlString(string name)
    {
        try
        {
            if (!OperatingSystem.IsMacOS())
            {
                return null;
            }
            nuint size = 0;
            if (sysctlbyname(name, IntPtr.Zero, ref size, IntPtr.Zero, 0) != 0 || size == 0)
            {
                return null;
            }
            IntPtr buffer = Marshal.AllocHGlobal((int)size);
            try
            {
                return sysctlbyname(name, buffer, ref size, IntPtr.Zero, 0) == 0 ? Marshal.PtrToStringUTF8(buffer) : null;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    [LibraryImport("libc", EntryPoint = "sysctlbyname", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int sysctlbyname(string name, ref long value, ref nuint size, IntPtr newValue, nuint newSize);

    [LibraryImport("libc", EntryPoint = "sysctlbyname", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int sysctlbyname(string name, IntPtr value, ref nuint size, IntPtr newValue, nuint newSize);
}