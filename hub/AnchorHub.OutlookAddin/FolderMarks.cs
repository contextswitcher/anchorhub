using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using AnchorHub.Core;

namespace AnchorHub.OutlookAddin;

/// <summary>
/// Gives the folders that a ContextSwitcher task or category links to a
/// gray-blue icon in Outlook's folder pane, and follows the task files.
/// Outlook has no color for a folder's row, and it forgets a custom icon when
/// it ends, so the icons are set at every start.
/// </summary>
// Create and dispose it on Outlook's main thread: the object model is called
// there only, the task files are read on a pool thread.
// [impl->req~ank.outlook.folder-icon~1]
public sealed class FolderMarks : IDisposable
{
    private readonly object _session;
    private readonly OutlookContexts _contexts;
    private readonly Control _ui = new Control();
    // One scan for a burst of file events, as a save or a sync causes.
    private readonly System.Windows.Forms.Timer _timer = new System.Windows.Forms.Timer { Interval = 500 };
    private readonly FileSystemWatcher? _watcher;
    private readonly HashSet<string> _marked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    // Outlook forgets nothing of these itself: the store is needed again to unmark.
    private readonly Dictionary<string, string?> _stores = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
    private bool _scanning;
    private bool _disposed;

    public FolderMarks(object session, OutlookContexts contexts, string tasksDir)
    {
        _session = session;
        _contexts = contexts;
        _ = _ui.Handle; // creates it on this thread, for BeginInvoke
        _timer.Tick += (_, _) => Scan();
        if (Directory.Exists(tasksDir))
        {
            _watcher = new FileSystemWatcher(tasksDir, "*.md") { IncludeSubdirectories = true };
            _watcher.Changed += (_, _) => Post(_timer.Start);
            _watcher.Created += (_, _) => Post(_timer.Start);
            _watcher.Deleted += (_, _) => Post(_timer.Start);
            _watcher.Renamed += (_, _) => Post(_timer.Start);
            _watcher.Error += (_, _) => Post(_timer.Start);
            _watcher.EnableRaisingEvents = true;
        }
        _timer.Start();
    }

    private void Post(Action action)
    {
        try { _ui.BeginInvoke((Action)(() => { if (!_disposed) action(); })); }
        catch (InvalidOperationException) { } // disposed meanwhile
    }

    private void Scan()
    {
        if (_scanning) return; // the timer keeps running and asks again
        _timer.Stop();
        _scanning = true;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            IReadOnlyDictionary<string, string?>? folders = null;
            try { folders = _contexts.LinkedFolders(); }
            catch (Exception) { } // the next change of a file scans again
            Post(() =>
            {
                _scanning = false;
                if (folders != null) Apply(folders);
            });
        });
    }

    /// <summary>Marks the linked folders (EntryID to StoreID) and unmarks those no longer linked.</summary>
    public void Apply(IReadOnlyDictionary<string, string?> linked)
    {
        foreach (var id in _marked.Where(id => !linked.ContainsKey(id)).ToList())
        {
            // Passing no picture is not documented; where Outlook refuses it,
            // the icon stays until Outlook ends.
            SetIcon(id, _stores[id], new DispatchWrapper(null));
            _marked.Remove(id);
        }
        foreach (var folder in linked.Where(f => !_marked.Contains(f.Key)).ToList())
        {
            // Refused for default folders such as the Inbox, and while a store
            // is not available; tried again after the next change.
            if (!SetIcon(folder.Key, folder.Value, FolderIcon.Picture())) continue;
            _marked.Add(folder.Key);
            _stores[folder.Key] = folder.Value;
        }
    }

    private bool SetIcon(string entryId, string? storeId, object picture)
    {
        object? folder = null;
        try
        {
            dynamic session = _session;
            folder = storeId == null ? session.GetFolderFromID(entryId) : session.GetFolderFromID(entryId, storeId);
            ((dynamic)folder!).SetCustomIcon(picture);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
        finally
        {
            if (folder != null && Marshal.IsComObject(folder)) Marshal.ReleaseComObject(folder);
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _watcher?.Dispose();
        _timer.Dispose();
        _ui.Dispose();
        if (Marshal.IsComObject(_session)) Marshal.ReleaseComObject(_session);
    }
}

/// <summary>The gray-blue folder, drawn so that it shows on Outlook's light and dark themes.</summary>
public static class FolderIcon
{
    private static readonly Color Front = Color.FromArgb(0x7C, 0xA3, 0xC7);
    private static readonly Color Back = Color.FromArgb(0x56, 0x7F, 0xA6);

    /// <summary>The sizes Outlook takes are 16, 24 and 32 pixels.</summary>
    public static Bitmap Draw(int size)
    {
        var bitmap = new Bitmap(size, size);
        using var g = Graphics.FromImage(bitmap);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.ScaleTransform(size / 16f, size / 16f);
        using var back = new SolidBrush(Back);
        using var front = new SolidBrush(Front);
        g.FillPolygon(back, new[] { new PointF(1, 3), new PointF(6, 3), new PointF(8, 5), new PointF(15, 5), new PointF(15, 13), new PointF(1, 13) });
        g.FillRectangle(front, 1, 7, 14, 7);
        return bitmap;
    }

    /// <summary>The icon as the IPictureDisp that SetCustomIcon takes.</summary>
    public static object Picture()
    {
        var small = SystemInformation.SmallIconSize.Width;
        using var bitmap = Draw(small >= 32 ? 32 : small >= 24 ? 24 : 16);
        var desc = new PictDesc { Size = Marshal.SizeOf(typeof(PictDesc)), Type = 3 /* PICTYPE_ICON */, Handle = bitmap.GetHicon() };
        var iid = new Guid("7BF80981-BF32-101A-8BBB-00AA00300CAB"); // IPictureDisp
        OleCreatePictureIndirect(ref desc, ref iid, true, out var picture); // owns the icon
        return picture;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PictDesc
    {
        public int Size;
        public int Type;
        public IntPtr Handle;
        public IntPtr Unused;
    }

    [DllImport("oleaut32.dll", PreserveSig = false)]
    private static extern void OleCreatePictureIndirect(ref PictDesc desc, ref Guid iid,
        [MarshalAs(UnmanagedType.Bool)] bool own, [MarshalAs(UnmanagedType.IDispatch)] out object picture);
}
