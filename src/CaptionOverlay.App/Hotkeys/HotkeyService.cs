using System.Runtime.InteropServices;
using Avalonia.Input;
using Microsoft.Extensions.Logging;

namespace CaptionOverlay.App.Hotkeys;

public sealed record Hotkey(KeyModifiers Modifiers, Key Key)
{
    /// <summary>Parses "Ctrl+Alt+C" style strings (Cmd = the Command key). Returns null for empty/invalid input.</summary>
    public static Hotkey? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }
        var modifiers = KeyModifiers.None;
        Key? key = null;
        foreach (var raw in text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (raw.ToLowerInvariant())
            {
                case "ctrl" or "control":
                    modifiers |= KeyModifiers.Control;
                    break;
                case "alt" or "option" or "opt":
                    modifiers |= KeyModifiers.Alt;
                    break;
                case "shift":
                    modifiers |= KeyModifiers.Shift;
                    break;
                case "cmd" or "command" or "win" or "windows" or "meta":
                    modifiers |= KeyModifiers.Meta;
                    break;
                default:
                    if (Enum.TryParse<Key>(raw, ignoreCase: true, out var k))
                    {
                        key = k;
                    }
                    else if (raw.Length == 1 && char.IsDigit(raw[0]))
                    {
                        key = Key.D0 + (raw[0] - '0');
                    }
                    else
                    {
                        return null;
                    }
                    break;
            }
        }
        return key is null || modifiers == KeyModifiers.None ? null : new Hotkey(modifiers, key.Value);
    }

    public override string ToString()
    {
        var parts = new List<string>();
        if (Modifiers.HasFlag(KeyModifiers.Control))
        {
            parts.Add("Ctrl");
        }
        if (Modifiers.HasFlag(KeyModifiers.Alt))
        {
            parts.Add("Alt");
        }
        if (Modifiers.HasFlag(KeyModifiers.Shift))
        {
            parts.Add("Shift");
        }
        if (Modifiers.HasFlag(KeyModifiers.Meta))
        {
            parts.Add("Cmd");
        }
        parts.Add(Key is >= Key.D0 and <= Key.D9 ? ((int)(Key - Key.D0)).ToString(System.Globalization.CultureInfo.InvariantCulture) : Key.ToString());
        return string.Join('+', parts);
    }
}

/// <summary>Global hotkeys through the Carbon hot-key API (works without any privacy permission).</summary>
public sealed class HotkeyService : IDisposable
{
    private const string Carbon = "/System/Library/Frameworks/Carbon.framework/Carbon";
    private const uint HotKeyClass = 0x6B657962; // 'keyb'
    private const uint HotKeyPressed = 5;
    private const uint SignatureCapo = 0x43415054; // 'CAPT'

    private readonly ILogger _logger;
    private readonly Dictionary<uint, Action> _handlers = [];
    private readonly Dictionary<uint, IntPtr> _registrations = [];
    private readonly EventHandlerProc _proc; // kept alive: Carbon holds the pointer
    private uint _nextId = 1;
    private IntPtr _handlerRef;

    public HotkeyService(ILogger logger)
    {
        _logger = logger;
        _proc = OnEvent;
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }
        var spec = new EventTypeSpec { EventClass = HotKeyClass, EventKind = HotKeyPressed };
        int status = InstallEventHandler(GetApplicationEventTarget(), _proc, 1, ref spec, IntPtr.Zero, out _handlerRef);
        if (status != 0)
        {
            _logger.LogWarning("Hotkey handler could not be installed (status {Status})", status);
        }
    }

    /// <summary>Registers a hotkey. Returns an error message if it is invalid or already taken by another app.</summary>
    public string? Register(string? text, Action handler)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null; // unbound
        }
        var hotkey = Hotkey.Parse(text);
        if (hotkey is null || !OperatingSystem.IsMacOS() || KeyCode(hotkey.Key) is not { } code)
        {
            return Loc.Format("Hotkeys_Invalid", text);
        }
        uint mods = 0;
        if (hotkey.Modifiers.HasFlag(KeyModifiers.Meta))
        {
            mods |= 0x100;
        }
        if (hotkey.Modifiers.HasFlag(KeyModifiers.Shift))
        {
            mods |= 0x200;
        }
        if (hotkey.Modifiers.HasFlag(KeyModifiers.Alt))
        {
            mods |= 0x800;
        }
        if (hotkey.Modifiers.HasFlag(KeyModifiers.Control))
        {
            mods |= 0x1000;
        }

        uint id = _nextId++;
        int status = RegisterEventHotKey(code, mods, new EventHotKeyId { Signature = SignatureCapo, Id = id }, GetApplicationEventTarget(), 0, out var reference);
        if (status != 0)
        {
            _logger.LogWarning("Hotkey {Hotkey} could not be registered (status {Status}, already in use?)", hotkey, status);
            return Loc.Format("Hotkeys_Taken", hotkey);
        }
        _handlers[id] = handler;
        _registrations[id] = reference;
        _logger.LogInformation("Registered hotkey {Hotkey}", hotkey);
        return null;
    }

    public void UnregisterAll()
    {
        foreach (var reference in _registrations.Values)
        {
            UnregisterEventHotKey(reference);
        }
        _registrations.Clear();
        _handlers.Clear();
    }

    public void Dispose()
    {
        UnregisterAll();
        if (_handlerRef != IntPtr.Zero)
        {
            RemoveEventHandler(_handlerRef);
            _handlerRef = IntPtr.Zero;
        }
    }

    private int OnEvent(IntPtr next, IntPtr theEvent, IntPtr userData)
    {
        const uint directObject = 0x2D2D2D2D; // '----'
        const uint typeHotKeyId = 0x686B6964; // 'hkid'
        var id = new EventHotKeyId();
        if (GetEventParameter(theEvent, directObject, typeHotKeyId, IntPtr.Zero, (uint)Marshal.SizeOf<EventHotKeyId>(), IntPtr.Zero, ref id) == 0
            && id.Signature == SignatureCapo && _handlers.TryGetValue(id.Id, out var handler))
        {
            handler();
            return 0;
        }
        return -9874; // eventNotHandledErr
    }

    /// <summary>ANSI virtual key codes (kVK_*).</summary>
    private static uint? KeyCode(Key key) => key switch
    {
        Key.A => 0, Key.S => 1, Key.D => 2, Key.F => 3, Key.H => 4, Key.G => 5, Key.Z => 6, Key.X => 7, Key.C => 8, Key.V => 9,
        Key.B => 11, Key.Q => 12, Key.W => 13, Key.E => 14, Key.R => 15, Key.Y => 16, Key.T => 17,
        Key.D1 => 18, Key.D2 => 19, Key.D3 => 20, Key.D4 => 21, Key.D6 => 22, Key.D5 => 23, Key.D9 => 25, Key.D7 => 26, Key.D8 => 28, Key.D0 => 29,
        Key.O => 31, Key.U => 32, Key.I => 34, Key.P => 35, Key.Enter => 36, Key.L => 37, Key.J => 38, Key.K => 40,
        Key.N => 45, Key.M => 46, Key.Tab => 48, Key.Space => 49, Key.Escape => 53,
        Key.F1 => 122, Key.F2 => 120, Key.F3 => 99, Key.F4 => 118, Key.F5 => 96, Key.F6 => 97, Key.F7 => 98, Key.F8 => 100,
        Key.F9 => 101, Key.F10 => 109, Key.F11 => 103, Key.F12 => 111,
        Key.Left => 123, Key.Right => 124, Key.Down => 125, Key.Up => 126,
        _ => null,
    };

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int EventHandlerProc(IntPtr nextHandler, IntPtr theEvent, IntPtr userData);

    [StructLayout(LayoutKind.Sequential)]
    private struct EventTypeSpec
    {
        public uint EventClass;
        public uint EventKind;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EventHotKeyId
    {
        public uint Signature;
        public uint Id;
    }

    [DllImport(Carbon)] private static extern IntPtr GetApplicationEventTarget();
    [DllImport(Carbon)] private static extern int InstallEventHandler(IntPtr target, EventHandlerProc handler, uint count, ref EventTypeSpec types, IntPtr userData, out IntPtr reference);
    [DllImport(Carbon)] private static extern int RemoveEventHandler(IntPtr reference);
    [DllImport(Carbon)] private static extern int RegisterEventHotKey(uint keyCode, uint modifiers, EventHotKeyId id, IntPtr target, uint options, out IntPtr reference);
    [DllImport(Carbon)] private static extern int UnregisterEventHotKey(IntPtr reference);
    [DllImport(Carbon)] private static extern int GetEventParameter(IntPtr theEvent, uint name, uint type, IntPtr actualType, uint size, IntPtr actualSize, ref EventHotKeyId data);
}
