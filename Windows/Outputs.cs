using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace CueScreens;

/// A connected display, in real pixels.
public record DisplayInfo(string Device, int X, int Y, int Width, int Height, bool Main)
{
    public string Title => $"{Device.Replace(@"\\.\DISPLAY", "Display ")}  ·  {Width}×{Height}{(Main ? "  (main display)" : "")}";

    public static List<DisplayInfo> All()
    {
        var o = new List<DisplayInfo>();
        EnumDisplayMonitors(0, 0, (nint h, nint _, ref RECT _, nint _) =>
        {
            var i = new MONITORINFOEX { Size = Marshal.SizeOf<MONITORINFOEX>(), Device = "" };
            if (GetMonitorInfo(h, ref i))
                o.Add(new(i.Device, i.Monitor.L, i.Monitor.T, i.Monitor.R - i.Monitor.L, i.Monitor.B - i.Monitor.T, (i.Flags & 1) != 0));
            return true;
        }, 0);
        return o;
    }

    struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct MONITORINFOEX
    {
        public int Size; public RECT Monitor, Work; public int Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
    }
    delegate bool MonitorProc(nint monitor, nint dc, ref RECT rect, nint data);
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(nint dc, nint clip, MonitorProc proc, nint data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetMonitorInfoW")] static extern bool GetMonitorInfo(nint monitor, ref MONITORINFOEX info);
}

/// The windows that put screens on displays. Nothing opens until a screen is given an output.
public static class Outputs
{
    static readonly Dictionary<Guid, (string Target, Window Window)> open = [];

    public static void Start()
    {
        Live.Shared.Changed += Sync;
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplaysChanged;
        Sync();
    }
    public static void Stop() => Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplaysChanged;

    static void OnDisplaysChanged(object? s, EventArgs e) => Application.Current?.Dispatcher.BeginInvoke(() => { CloseAll(); Sync(); });
    public static bool AnyOpen => open.Count > 0;
    public static void CloseAll() { foreach (var id in open.Keys.ToList()) Close(id); }
    static void Close(Guid id) { if (open.Remove(id, out var w)) w.Window.Close(); }

    static void Sync()
    {
        var want = Live.Shared.ShowScreens ? Store.Shared.Show.Screens.Where(s => s.Enabled && s.Output.Case is "display" or "window").ToDictionary(s => s.Id) : [];
        foreach (var (id, w) in open.ToList()) if (!want.TryGetValue(id, out var s) || s.Output.ToString() != w.Target) Close(id);
        List<DisplayInfo>? displays = null;
        foreach (var s in want.Values.Where(s => !open.ContainsKey(s.Id)))
        {
            if (s.Output.Case == "window") { Show(s, null); continue; }
            displays ??= DisplayInfo.All();
            if (displays.FirstOrDefault(d => d.Device == s.Output.Str()) is { } d) Show(s, d);
        }
        // The PC stays awake while a screen is up.
        SetThreadExecutionState(open.Count > 0 ? 0x80000003 : 0x80000000);
    }

    static void Show(ScreenConfig s, DisplayInfo? d)
    {
        var w = new Window
        {
            Title = s.Name, Background = Brushes.Black, Content = new ScreenView(s.Id), ShowActivated = false, ShowInTaskbar = d == null,
            ThemeMode = ThemeMode.None, Width = 960, Height = 540,
        };
        if (d != null)
        {
            w.WindowStyle = WindowStyle.None; w.ResizeMode = ResizeMode.NoResize; w.Topmost = true; w.Cursor = Cursors.None;
            w.WindowStartupLocation = WindowStartupLocation.Manual;
            void Cover() => SetWindowPos(new WindowInteropHelper(w).Handle, -1, d.X, d.Y, d.Width, d.Height, 0x0010);
            w.SourceInitialized += (_, _) => Cover();
            // Moving to a display with another scaling resizes the window: cover the display again.
            w.DpiChanged += (_, _) => w.Dispatcher.BeginInvoke(Cover);
            w.ContentRendered += (_, _) => Cover();
        }
        else w.Closed += (_, _) =>
        {
            // The operator closed the test window: its screen goes back to no output.
            if (open.Remove(s.Id) && Application.Current != null) Store.Shared.EditShow(_ => s.Output = SwiftEnum.Of("none"), false);
        };
        open[s.Id] = (s.Output.ToString(), w);
        w.Show();
    }

    [DllImport("user32.dll")] static extern bool SetWindowPos(nint h, nint after, int x, int y, int w, int hgt, uint flags);
    [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint flags);
}
