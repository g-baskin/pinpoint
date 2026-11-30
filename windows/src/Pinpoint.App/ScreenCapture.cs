using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Pinpoint.Core;

namespace Pinpoint.App;

/// <summary>A display. Bounds are physical pixels in virtual-screen coordinates (the app is per-monitor DPI aware).</summary>
internal sealed record MonitorInfo(IntPtr Handle, string Name, RectD Bounds, bool Primary, double Scale);

/// <summary>A normal app window; Frame is its visible frame in virtual-screen physical pixels.</summary>
internal sealed record WindowInfo(IntPtr Handle, string Owner, string Title, RectD Frame);

/// <summary>Screen and window capture with GDI (works without any permission prompt on Windows).</summary>
internal static class ScreenCapture
{
    public static List<MonitorInfo> Monitors()
    {
        var list = new List<MonitorInfo>();
        Native.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr h, IntPtr _, ref Native.RECT _, IntPtr _) =>
        {
            var info = new Native.MONITORINFOEX { Size = Marshal.SizeOf<Native.MONITORINFOEX>(), Device = "" };
            if (!Native.GetMonitorInfo(h, ref info)) return true;
            double scale = Native.GetDpiForMonitor(h, 0, out var dpi, out _) == 0 ? dpi / 96.0 : 1;
            var r = info.Monitor;
            bool primary = (info.Flags & Native.MONITORINFOF_PRIMARY) != 0;
            list.Add(new MonitorInfo(h, "", new RectD(r.Left, r.Top, r.Width, r.Height), primary, scale));
            return true;
        }, IntPtr.Zero);
        // Number them left to right, like the Display settings page roughly does.
        return list.OrderBy(m => m.Bounds.X).ThenBy(m => m.Bounds.Y)
            .Select((m, i) => m with { Name = $"Display {i + 1}{(m.Primary ? " (main)" : "")}" }).ToList();
    }

    public static PointD CursorPosition()
    {
        Native.GetCursorPos(out var p);
        return new PointD(p.X, p.Y);
    }

    public static MonitorInfo MonitorUnderCursor()
    {
        var all = Monitors();
        var p = CursorPosition();
        return all.FirstOrDefault(m => m.Bounds.Contains(p)) ?? all.FirstOrDefault(m => m.Primary) ?? all[0];
    }

    public static RectD VirtualScreen => new(
        Native.GetSystemMetrics(Native.SM_XVIRTUALSCREEN), Native.GetSystemMetrics(Native.SM_YVIRTUALSCREEN),
        Native.GetSystemMetrics(Native.SM_CXVIRTUALSCREEN), Native.GetSystemMetrics(Native.SM_CYVIRTUALSCREEN));

    public static PixelImage CaptureMonitor(MonitorInfo m) => CaptureRect(m.Bounds);

    /// <summary>A display as a screenshot: with the pointer when that setting is on (falling back to GDI if that fails).</summary>
    public static PixelImage Screenshot(MonitorInfo m)
    {
        if (!AppSettings.Shared.ShowPointerInScreenshots) return CaptureMonitor(m);
        try { return PointerShot.Capture(m); }
        catch (Exception e)
        {
            PinpointLog.Capture.Error($"screenshot with pointer failed, using GDI: {e.Message}");
            return CaptureMonitor(m);
        }
    }

    /// <summary>Every display in one screenshot, honouring the pointer setting.</summary>
    public static PixelImage ScreenshotAll()
    {
        if (!AppSettings.Shared.ShowPointerInScreenshots) return CaptureAll();
        var vs = VirtualScreen.Integral;
        var canvas = PixelImage.Solid((int)vs.Width, (int)vs.Height, 0, 0, 0);
        foreach (var m in Monitors())
        {
            var shot = Screenshot(m);
            int ox = (int)(m.Bounds.X - vs.X), oy = (int)(m.Bounds.Y - vs.Y);
            int cols = Math.Min(shot.Width, canvas.Width - ox);
            for (int y = 0; y < shot.Height && oy + y < canvas.Height; y++)
                if (cols > 0 && ox >= 0 && oy + y >= 0)
                    Array.Copy(shot.Rgba, y * shot.Width * 4, canvas.Rgba, ((oy + y) * canvas.Width + ox) * 4, cols * 4);
        }
        return canvas;
    }

    /// <summary>Every display in one image, laid out as arranged in Windows Display settings; gaps stay black.</summary>
    public static PixelImage CaptureAll() => CaptureRect(VirtualScreen);

    public static PixelImage CaptureRect(RectD rect)
    {
        var r = rect.Integral;
        int x = (int)r.X, y = (int)r.Y, w = (int)r.Width, h = (int)r.Height;
        if (w <= 0 || h <= 0) throw new InvalidOperationException("Nothing to capture.");
        IntPtr screen = Native.GetDC(IntPtr.Zero), mem = IntPtr.Zero, bmp = IntPtr.Zero;
        try
        {
            mem = Native.CreateCompatibleDC(screen);
            bmp = Native.CreateCompatibleBitmap(screen, w, h);
            if (mem == IntPtr.Zero || bmp == IntPtr.Zero) throw new Win32Exception("Couldn't allocate a bitmap for the capture.");
            var old = Native.SelectObject(mem, bmp);
            bool ok = Native.BitBlt(mem, 0, 0, w, h, screen, x, y, Native.SRCCOPY | Native.CAPTUREBLT);
            Native.SelectObject(mem, old);
            if (!ok) throw new Win32Exception(Marshal.GetLastWin32Error(), "Windows refused to copy the screen.");
            return ReadBitmap(screen, bmp, w, h);
        }
        finally
        {
            if (bmp != IntPtr.Zero) Native.DeleteObject(bmp);
            if (mem != IntPtr.Zero) Native.DeleteDC(mem);
            Native.ReleaseDC(IntPtr.Zero, screen);
        }
    }

    private static PixelImage ReadBitmap(IntPtr hdc, IntPtr bmp, int w, int h)
    {
        var info = new Native.BITMAPINFOHEADER { Size = Marshal.SizeOf<Native.BITMAPINFOHEADER>(), Width = w, Height = -h, Planes = 1, BitCount = 32 };
        var bgra = new byte[w * h * 4];
        if (Native.GetDIBits(hdc, bmp, 0, (uint)h, bgra, ref info, 0) == 0) throw new Win32Exception("Couldn't read the captured pixels.");
        for (int i = 0; i < bgra.Length; i += 4)
        {
            (bgra[i], bgra[i + 2]) = (bgra[i + 2], bgra[i]);
            bgra[i + 3] = 255;
        }
        return new PixelImage(w, h, bgra);
    }

    /// <summary>The window itself, including parts covered by other windows. Null when the app won't draw off-screen.</summary>
    public static PixelImage? CaptureWindow(WindowInfo win)
    {
        if (!Native.GetWindowRect(win.Handle, out var wr) || wr.Width <= 0 || wr.Height <= 0) return null;
        IntPtr screen = Native.GetDC(IntPtr.Zero), mem = IntPtr.Zero, bmp = IntPtr.Zero;
        try
        {
            mem = Native.CreateCompatibleDC(screen);
            bmp = Native.CreateCompatibleBitmap(screen, wr.Width, wr.Height);
            if (mem == IntPtr.Zero || bmp == IntPtr.Zero) return null;
            var old = Native.SelectObject(mem, bmp);
            bool ok = Native.PrintWindow(win.Handle, mem, Native.PW_RENDERFULLCONTENT);
            Native.SelectObject(mem, old);
            if (!ok) return null;
            var full = ReadBitmap(screen, bmp, wr.Width, wr.Height);
            // GetWindowRect includes the invisible resize border; keep just the visible frame.
            var img = full.Crop(win.Frame.Offset(-wr.Left, -wr.Top)) ?? full;
            return LooksBlank(img) ? null : img;
        }
        finally
        {
            if (bmp != IntPtr.Zero) Native.DeleteObject(bmp);
            if (mem != IntPtr.Zero) Native.DeleteDC(mem);
            Native.ReleaseDC(IntPtr.Zero, screen);
        }
    }

    /// <summary>Some GPU-drawn apps give PrintWindow an all-black image.</summary>
    private static bool LooksBlank(PixelImage img)
    {
        var px = img.Rgba;
        int step = Math.Max(4, px.Length / 4 / 2000) * 4;
        for (int i = 0; i < px.Length; i += step)
            if (px[i] > 8 || px[i + 1] > 8 || px[i + 2] > 8) return false;
        return true;
    }

    /// <summary>Normal app windows on screen, front to back.</summary>
    public static List<WindowInfo> VisibleWindows()
    {
        var me = (uint)Environment.ProcessId;
        var names = new Dictionary<uint, string>();
        var list = new List<WindowInfo>();
        Native.EnumWindows((h, _) =>
        {
            if (!Native.IsWindowVisible(h) || Native.IsIconic(h)) return true;
            if ((Native.GetWindowLong(h, Native.GWL_EXSTYLE) & Native.WS_EX_TOOLWINDOW) != 0) return true;
            if (Native.DwmGetWindowAttribute(h, Native.DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0) return true;
            Native.GetWindowThreadProcessId(h, out var pid);
            if (pid == me) return true;
            var title = Native.WindowText(h);
            if (title.Length == 0) return true;
            if (Native.DwmGetWindowAttribute(h, Native.DWMWA_EXTENDED_FRAME_BOUNDS, out Native.RECT r, Marshal.SizeOf<Native.RECT>()) != 0 &&
                !Native.GetWindowRect(h, out r)) return true;
            if (r.Width <= 40 || r.Height <= 40) return true;
            if (!names.TryGetValue(pid, out var owner)) names[pid] = owner = AppName(pid);
            list.Add(new WindowInfo(h, owner, title, new RectD(r.Left, r.Top, r.Width, r.Height)));
            return true;
        }, IntPtr.Zero);
        return list;
    }

    /// <summary>The name of the app in front, for naming captures.</summary>
    public static string? ForegroundAppName()
    {
        var h = Native.GetForegroundWindow();
        if (h == IntPtr.Zero) return null;
        Native.GetWindowThreadProcessId(h, out var pid);
        return pid == Environment.ProcessId ? null : AppName(pid);
    }

    private static string AppName(uint pid)
    {
        try
        {
            using var p = Process.GetProcessById((int)pid);
            try
            {
                var desc = p.MainModule?.FileVersionInfo.FileDescription;
                if (!string.IsNullOrWhiteSpace(desc)) return desc.Trim();
            }
            catch (Exception e) when (e is Win32Exception or InvalidOperationException) { }
            return p.ProcessName;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return ""; }
    }
}
