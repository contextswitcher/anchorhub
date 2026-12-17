using System.Collections.Concurrent;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using AnchorHub.Core;

namespace AnchorHub.Hub.NativeMessaging;

/// <summary>
/// Shows the icon of an application on the OneNote section tabs its items link to, until stdin
/// closes. OneNote has no API to draw on a tab, and a sign in the name of the section would rename
/// it for everybody who shares the notebook. So a transparent window that lets clicks through lies
/// over the tabs of each OneNote window. It is owned by that window: Windows keeps it directly above,
/// and minimizes, closes and moves it to another virtual desktop with it.
/// </summary>
// The main thread only pumps messages. An owner in another process ties the input queues of both
// threads together, so whatever may block (UI Automation, COM) runs on the worker thread.
// [impl->req~ank.onenote.tab-icons~1]
[SupportedOSPlatform("windows")]
internal sealed class OneNoteTabIcons
{
    /// <summary>What no event tells (a renamed tab, an open File menu) shows up after this time.</summary>
    private static readonly TimeSpan Poll = TimeSpan.FromSeconds(2);
    /// <summary>How long OneNote may take to redraw its tabs after an event.</summary>
    private const int SettleMs = 120;
    /// <summary>Tabs OneNote's hierarchy does not know (yet) are looked up again after this time.</summary>
    private static readonly TimeSpan RetryUnknown = TimeSpan.FromSeconds(30);

    private sealed record Tab(string Name, Rectangle Bounds);
    private sealed record Icon(Rectangle Bounds, bool Faded);
    private sealed record Lookup(IReadOnlyList<TabMark>? Marks, DateTime At);
    private sealed class Overlay
    {
        public IntPtr Window;
        /// <summary>From the corner of the OneNote window to that of the overlay.</summary>
        public Size Offset;
        public Point Origin;
        /// <summary>What was last drawn; null to draw again.</summary>
        public IReadOnlyList<Icon>? Icons;
    }

    private readonly string _source;
    private readonly string _statePath;
    private readonly AutoResetEvent _changed = new(false);
    private readonly ConcurrentQueue<Action> _ui = new();
    private readonly uint _uiThread = GetCurrentThreadId();

    // UI thread only.
    private readonly Dictionary<IntPtr, Overlay> _overlays = new();
    private readonly Dictionary<uint, IntPtr> _hooks = new();
    private readonly WinEventProc _onEvent; // a field, so that it is not collected
    private Bitmap? _icon;

    // Worker thread only.
    private readonly Dictionary<string, Lookup> _lookups = new();
    private BacklinkState _state = new();
    /// <summary>The windows in view whose icons are up to date, as far as events tell.</summary>
    private readonly HashSet<IntPtr> _settled = new();
    private DateTime _stateWritten;
    private string? _lastError;

    private OneNoteTabIcons(string source, string statePath)
    {
        _source = source;
        _statePath = statePath;
        _onEvent = OnEvent;
    }

    public static int Run(string source, string statePath)
    {
        // UI Automation and the windows have to speak of the same (physical) pixels.
        SetProcessDpiAwarenessContext(new IntPtr(-4));
        return new OneNoteTabIcons(source, statePath).Loop();
    }

    private int Loop()
    {
        PeekMessage(out _, IntPtr.Zero, 0, 0, 0); // creates the queue the other threads post to
        new Thread(Work) { IsBackground = true, Name = "tabs" }.Start();
        new Thread(() =>
        {
            using var stdin = Console.OpenStandardInput();
            var buffer = new byte[256];
            while (stdin.Read(buffer) > 0) { }
            PostThreadMessage(_uiThread, WmQuit, 0, 0);
        }) { IsBackground = true, Name = "stdin" }.Start();

        while (GetMessage(out var message, IntPtr.Zero, 0, 0) > 0)
        {
            while (_ui.TryDequeue(out var action)) action();
            DispatchMessage(ref message);
        }
        foreach (var overlay in _overlays.Values) DestroyWindow(overlay.Window);
        return 0;
    }

    private void Post(Action action)
    {
        _ui.Enqueue(action);
        PostThreadMessage(_uiThread, WmApp, 0, 0);
    }

    // ── Worker: which icon belongs where ─────────────────────────────────────

    private void Work()
    {
        UiAutomation.IUIAutomation? automation = null;
        while (true)
        {
            try
            {
                Scan(automation ??= UiAutomation.Create());
                _lastError = null;
            }
            catch (Exception e)
            {
                // OneNote is busy or just closed, or the file is being replaced: the next round tries again.
                if (e.Message != _lastError) Console.Error.WriteLine($"Tab icons: {e.Message}");
                _lastError = e.Message;
            }
            if (_changed.WaitOne(Poll))
            {
                Thread.Sleep(SettleMs);
                _settled.Clear();
            }
        }
    }

    private void Scan(UiAutomation.IUIAutomation automation)
    {
        var frames = Frames();
        var pids = frames.Select(f => { GetWindowThreadProcessId(f, out var pid); return pid; }).ToHashSet();
        Post(() => Keep(frames, pids));
        if (frames.Count == 0)
        {
            _lookups.Clear();
            return;
        }
        ReadState();
        // Reading the tabs costs OneNote some 50 ms. Windows nobody sees can wait until somebody
        // does, and without an event only the window in use can have changed.
        var visible = frames.Where(f => !IsIconic(f) && !IsCloaked(f)).ToList();
        _settled.IntersectWith(visible);
        var foreground = GetForegroundWindow();
        foreach (var frame in visible.Where(f => f == foreground || !_settled.Contains(f)))
        {
            GetWindowRect(frame, out var before);
            var icons = Icons(automation, frame);
            GetWindowRect(frame, out var after);
            // Moved while being read: the positions are worth nothing.
            if (!before.Equals(after)) _changed.Set();
            else
            {
                _settled.Add(frame);
                Post(() => Show(frame, new Point(before.Left, before.Top), icons));
            }
        }
    }

    private void ReadState()
    {
        var written = File.GetLastWriteTimeUtc(_statePath); // the year 1601 when there is no file
        if (written == _stateWritten) return;
        _state = File.Exists(_statePath) ? OneNoteTabs.ParseState(File.ReadAllText(_statePath)) : new BacklinkState();
        _stateWritten = written;
        _lookups.Clear();
        _settled.Clear();
        var png = _state.Sources.GetValueOrDefault(_source)?.Icon;
        var icon = png is null ? null : new Bitmap(new MemoryStream(Convert.FromBase64String(png)));
        Post(() =>
        {
            _icon?.Dispose();
            _icon = icon;
            foreach (var overlay in _overlays.Values) overlay.Icons = null;
        });
    }

    private IReadOnlyList<Icon> Icons(UiAutomation.IUIAutomation automation, IntPtr frame)
    {
        foreach (var strip in Strips(frame))
        {
            var element = automation.ElementFromHandle(strip);
            var tabs = Tabs(automation, element);
            if (tabs.Count == 0) continue;
            var button = element.FindFirst(UiAutomation.Descendants,
                automation.CreatePropertyCondition(UiAutomation.ClassName, "NetUINotebookDropdownButton"));
            var container = button?.GetCurrentPropertyValue(UiAutomation.Name) as string ?? "";
            if (Marks(container, tabs.Select(t => t.Name).ToList()) is not { } marks) return [];
            return tabs.Zip(marks)
                .Where(t => t.Second != TabMark.None)
                .Select(t => new Icon(Place(t.First.Bounds), t.Second == TabMark.Done))
                .Where(i => !IsCovered(frame, strip, i.Bounds))
                .ToList();
        }
        return [];
    }

    private static List<Tab> Tabs(UiAutomation.IUIAutomation automation, UiAutomation.IUIAutomationElement strip)
    {
        var tabs = new List<Tab>();
        var found = strip.FindAll(UiAutomation.Descendants,
            automation.CreatePropertyCondition(UiAutomation.ClassName, "NetUISectionTab"));
        for (var i = 0; i < (found?.GetLength() ?? 0); i++)
        {
            var tab = found!.GetElement(i);
            if (tab.GetCurrentPropertyValue(UiAutomation.IsOffscreen) is true) continue;
            if (tab.GetCurrentPropertyValue(UiAutomation.Name) is string { Length: > 0 } name &&
                tab.GetCurrentPropertyValue(UiAutomation.BoundingRectangle) is double[] { Length: 4 } r && r[2] > 0 && r[3] > 0)
                tabs.Add(new Tab(name, new Rectangle((int)r[0], (int)r[1], (int)r[2], (int)r[3])));
        }
        return tabs;
    }

    /// <summary>The marks of the tabs; OneNote is asked once for each set of tabs.</summary>
    private IReadOnlyList<TabMark>? Marks(string container, List<string> tabs)
    {
        var key = string.Join('\n', tabs.Prepend(container));
        if (_lookups.TryGetValue(key, out var known) && (known.Marks is not null || DateTime.UtcNow - known.At < RetryUnknown))
            return known.Marks;
        // Not kept: a COM reference would keep OneNote running after its last window closed.
        using var client = new OneNoteClient();
        var marks = OneNoteTabs.Marks(client.HierarchyXml(), _state, _source, container, tabs);
        _lookups[key] = new Lookup(marks, DateTime.UtcNow);
        return marks;
    }

    /// <summary>
    /// The icon sits left of the name: of a tab 30 px high, OneNote keeps 18 px free there, and 14 px
    /// when it cuts the name off.
    /// </summary>
    private static Rectangle Place(Rectangle tab)
    {
        var size = tab.Height * 2 / 5;
        return new Rectangle(tab.Left + tab.Height / 15, tab.Top + (tab.Height - size) / 2, size, size);
    }

    /// <summary>Whether another part of the OneNote window, such as the File menu, lies over the tabs.</summary>
    private static bool IsCovered(IntPtr frame, IntPtr strip, Rectangle icon)
    {
        // Skips the overlay, as it lets clicks through. Windows of others cover the overlay, too.
        var hit = WindowFromPoint(new Pt { X = icon.Left + icon.Width / 2, Y = icon.Top + icon.Height / 2 });
        return hit != strip && GetAncestor(hit, GaRoot) == frame;
    }

    /// <summary>Whether the window is on another virtual desktop.</summary>
    private static bool IsCloaked(IntPtr window) =>
        DwmGetWindowAttribute(window, 14, out var cloaked, sizeof(int)) == 0 && cloaked != 0;

    private static List<IntPtr> Frames()
    {
        var frames = new List<IntPtr>();
        EnumWindows((h, _) =>
        {
            if (IsWindowVisible(h) && ClassOf(h) == "Framework::CFrame") frames.Add(h);
            return true;
        }, 0);
        return frames;
    }

    /// <summary>The wide, flat panes of OneNote's navigation: one of them holds the section tabs.</summary>
    private static List<IntPtr> Strips(IntPtr frame)
    {
        var strips = new List<IntPtr>();
        EnumChildWindows(frame, (h, _) =>
        {
            if (ClassOf(h) == "NetUIHWND" && ClassOf(GetParent(h)) == "OneNote::NavigationUIHost" && IsWindowVisible(h) &&
                GetWindowRect(h, out var r) && r.Bottom - r.Top >= 16 && r.Right - r.Left > 3 * (r.Bottom - r.Top))
                strips.Add(h);
            return true;
        }, 0);
        return strips;
    }

    private static string ClassOf(IntPtr window)
    {
        var name = new StringBuilder(64);
        return GetClassName(window, name, name.Capacity) > 0 ? name.ToString() : "";
    }

    // ── UI thread: the overlays ──────────────────────────────────────────────

    /// <summary>Drops the overlays of closed windows and listens to the OneNote processes there are.</summary>
    private void Keep(List<IntPtr> frames, HashSet<uint> pids)
    {
        foreach (var frame in _overlays.Keys.Except(frames).ToList())
        {
            DestroyWindow(_overlays[frame].Window); // fails harmlessly when it went with its owner
            _overlays.Remove(frame);
        }
        foreach (var pid in _hooks.Keys.Except(pids).ToList())
        {
            UnhookWinEvent(_hooks[pid]);
            _hooks.Remove(pid);
        }
        foreach (var pid in pids.Except(_hooks.Keys).ToList())
            _hooks[pid] = SetWinEventHook(EventLocationChange, EventNameChange, IntPtr.Zero, _onEvent, pid, 0, 0);
    }

    private void OnEvent(IntPtr hook, uint e, IntPtr window, int objectId, int childId, uint thread, uint time)
    {
        if (objectId != 0 || !_overlays.TryGetValue(window, out var overlay)) return;
        if (e == EventLocationChange && overlay.Window != IntPtr.Zero && GetWindowRect(window, out var r))
            SetWindowPos(overlay.Window, IntPtr.Zero, r.Left + overlay.Offset.Width, r.Top + overlay.Offset.Height, 0, 0,
                SwpNoSize | SwpNoZOrder | SwpNoActivate);
        _changed.Set();
    }

    private void Show(IntPtr frame, Point origin, IReadOnlyList<Icon> icons)
    {
        if (!IsWindow(frame)) return;
        if (!_overlays.TryGetValue(frame, out var overlay)) _overlays[frame] = overlay = new Overlay();
        if (overlay.Origin == origin && overlay.Icons is not null && overlay.Icons.SequenceEqual(icons)) return;
        overlay.Origin = origin;
        overlay.Icons = icons;
        if (icons.Count == 0 || _icon is null)
        {
            if (overlay.Window != IntPtr.Zero) ShowWindow(overlay.Window, SwHide);
            return;
        }
        if (overlay.Window == IntPtr.Zero)
        {
            overlay.Window = CreateWindowEx(WsExLayered | WsExTransparent | WsExNoActivate | WsExToolWindow,
                "Static", "", WsPopup, 0, 0, 0, 0, frame, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            if (overlay.Window == IntPtr.Zero) // the OneNote window closed just now
            {
                overlay.Icons = null;
                return;
            }
        }
        var area = icons.Select(i => i.Bounds).Aggregate(Rectangle.Union);
        overlay.Offset = new Size(area.Left - origin.X, area.Top - origin.Y);
        using var image = Draw(_icon, icons, area);
        Paint(overlay.Window, image, area.Location);
        ShowWindow(overlay.Window, SwShowNoActivate);
    }

    private static Bitmap Draw(Bitmap icon, IReadOnlyList<Icon> icons, Rectangle area)
    {
        var image = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(image);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        using var faded = new ImageAttributes();
        faded.SetColorMatrix(new ColorMatrix { Matrix33 = 0.45f });
        foreach (var i in icons)
        {
            var at = i.Bounds with { X = i.Bounds.X - area.X, Y = i.Bounds.Y - area.Y };
            g.DrawImage(icon, at, 0, 0, icon.Width, icon.Height, GraphicsUnit.Pixel, i.Faded ? faded : null);
        }
        return image;
    }

    private static void Paint(IntPtr window, Bitmap image, Point at)
    {
        var dc = CreateCompatibleDC(IntPtr.Zero);
        var bitmap = image.GetHbitmap(Color.FromArgb(0));
        var old = SelectObject(dc, bitmap);
        try
        {
            var position = new Pt { X = at.X, Y = at.Y };
            var size = new Pt { X = image.Width, Y = image.Height };
            var source = new Pt();
            var blend = new Blend { SourceConstantAlpha = 255, AlphaFormat = 1 };
            UpdateLayeredWindow(window, IntPtr.Zero, ref position, ref size, dc, ref source, 0, ref blend, 2);
        }
        finally
        {
            SelectObject(dc, old);
            DeleteObject(bitmap);
            DeleteDC(dc);
        }
    }

    // ── Win32 ────────────────────────────────────────────────────────────────

    private const uint WmQuit = 0x12, WmApp = 0x8000, GaRoot = 2;
    private const uint EventLocationChange = 0x800B, EventNameChange = 0x800C;
    private const uint WsPopup = 0x80000000, WsExTransparent = 0x20, WsExToolWindow = 0x80, WsExLayered = 0x80000, WsExNoActivate = 0x8000000;
    private const uint SwpNoSize = 1, SwpNoZOrder = 4, SwpNoActivate = 0x10;
    private const int SwHide = 0, SwShowNoActivate = 4;

    private delegate bool EnumProc(IntPtr window, nint param);
    private delegate void WinEventProc(IntPtr hook, uint e, IntPtr window, int objectId, int childId, uint thread, uint time);

    [StructLayout(LayoutKind.Sequential)] private struct Pt { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct Msg { public IntPtr Window; public uint Message; public nint W, L; public uint Time; public Pt At; public uint Private; }
    [StructLayout(LayoutKind.Sequential)] private struct Blend { public byte Op, Flags, SourceConstantAlpha, AlphaFormat; }

    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern bool SetProcessDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] private static extern bool PeekMessage(out Msg m, IntPtr window, uint min, uint max, uint remove);
    [DllImport("user32.dll")] private static extern int GetMessage(out Msg m, IntPtr window, uint min, uint max);
    [DllImport("user32.dll")] private static extern nint DispatchMessage(ref Msg m);
    [DllImport("user32.dll")] private static extern bool PostThreadMessage(uint thread, uint message, nint w, nint l);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc proc, nint param);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, EnumProc proc, nint param);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, StringBuilder name, int max);
    [DllImport("user32.dll")] private static extern IntPtr GetParent(IntPtr window);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Pt point);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc proc, uint pid, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowEx(uint exStyle, string className, string title, uint style, int x, int y, int width, int height, IntPtr owner, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern bool UpdateLayeredWindow(IntPtr window, IntPtr screenDc, ref Pt at, ref Pt size, IntPtr dc, ref Pt source, uint key, ref Blend blend, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr item);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr item);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
}
