using System.Runtime.InteropServices;
using Avalonia.Controls;

namespace CaptionOverlay.App.Platform;

/// <summary>
/// NSWindow tweaks Avalonia has no API for: click-through, floating above full-screen apps, on every Space.
/// All calls are no-ops off macOS.
/// </summary>
internal static class MacWindow
{
    private const string ObjC = "/usr/lib/libobjc.dylib";
    private const long StatusWindowLevel = 25;
    private const ulong CanJoinAllSpaces = 1UL << 0;
    private const ulong IgnoresCycle = 1UL << 6;
    private const ulong FullScreenAuxiliary = 1UL << 8;

    /// <summary>Makes the window visible on every Space and above full-screen apps, without shadow.</summary>
    public static void MakeOverlay(Window window)
    {
        if (Handle(window) is not { } ns)
        {
            return;
        }
        Send(ns, "setLevel:", StatusWindowLevel);
        Send(ns, "setCollectionBehavior:", CanJoinAllSpaces | IgnoresCycle | FullScreenAuxiliary);
        Send(ns, "setHasShadow:", false);
        Send(ns, "setHidesOnDeactivate:", false);
    }

    /// <summary>True: mouse clicks pass through the window to the app below.</summary>
    public static void SetClickThrough(Window window, bool clickThrough)
    {
        if (Handle(window) is { } ns)
        {
            Send(ns, "setIgnoresMouseEvents:", clickThrough);
        }
    }

    private static IntPtr? Handle(Window window) =>
        OperatingSystem.IsMacOS() && window.TryGetPlatformHandle() is { Handle: var h } && h != IntPtr.Zero ? h : null;

    private static void Send(IntPtr target, string selector, long value) => objc_msgSend_long(target, sel_registerName(selector), value);

    private static void Send(IntPtr target, string selector, ulong value) => objc_msgSend_ulong(target, sel_registerName(selector), value);

    private static void Send(IntPtr target, string selector, bool value) => objc_msgSend_bool(target, sel_registerName(selector), value ? (byte)1 : (byte)0);

    [DllImport(ObjC)]
    private static extern IntPtr sel_registerName([MarshalAs(UnmanagedType.LPUTF8Str)] string name);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern void objc_msgSend_long(IntPtr target, IntPtr selector, long value);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern void objc_msgSend_ulong(IntPtr target, IntPtr selector, ulong value);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern void objc_msgSend_bool(IntPtr target, IntPtr selector, byte value);
}
