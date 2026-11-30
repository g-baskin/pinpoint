using System.Windows.Input;
using System.Windows.Interop;
using Pinpoint.Core;

namespace Pinpoint.App;

/// <summary>System-wide shortcuts via RegisterHotKey on a hidden message window.</summary>
internal sealed class HotKeyCenter : IDisposable
{
    private readonly HwndSource _source;
    private readonly Dictionary<int, Action> _handlers = [];

    public HotKeyCenter()
    {
        _source = new HwndSource(new HwndSourceParameters("PinpointHotKeys") { Width = 0, Height = 0, WindowStyle = 0 });
        _source.AddHook(WndProc);
    }

    /// <summary>Registers Ctrl/Shift/Alt/Win + key. Returns false if another app already owns the shortcut.</summary>
    public bool Register(int id, ModifierKeys modifiers, Key key, Action handler)
    {
        uint mods = Native.MOD_NOREPEAT;
        if (modifiers.HasFlag(ModifierKeys.Control)) mods |= Native.MOD_CONTROL;
        if (modifiers.HasFlag(ModifierKeys.Shift)) mods |= Native.MOD_SHIFT;
        if (modifiers.HasFlag(ModifierKeys.Alt)) mods |= Native.MOD_ALT;
        if (modifiers.HasFlag(ModifierKeys.Windows)) mods |= Native.MOD_WIN;
        if (!Native.RegisterHotKey(_source.Handle, id, mods, (uint)KeyInterop.VirtualKeyFromKey(key)))
        {
            PinpointLog.App.Error($"hotkey {id} ({modifiers}+{key}) unavailable");
            return false;
        }
        _handlers[id] = handler;
        return true;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Native.WM_HOTKEY && _handlers.TryGetValue(wParam.ToInt32(), out var h))
        {
            handled = true;
            h();
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        foreach (var id in _handlers.Keys) Native.UnregisterHotKey(_source.Handle, id);
        _handlers.Clear();
        _source.Dispose();
    }
}
