using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace AnchorHub.Core;

/// <summary>A ContextSwitcher task or category that holds the link of an Outlook folder.</summary>
public sealed class OutlookContext
{
    public OutlookContext(string title, string status, string url)
    {
        Title = title;
        Status = status;
        Url = url;
    }

    public string Title { get; }

    /// <summary><c>active</c>, <c>suspended</c> or <c>done</c>; <c>active</c> for a category.</summary>
    public string Status { get; }

    /// <summary><c>contextswitcher://task/…</c> or <c>contextswitcher://category/…</c>.</summary>
    public string Url { get; }

    /// <summary>The title, with the status when it is not active (as in ContextSwitcher's browser popup).</summary>
    public string Label => Status == "active" ? Title : Title + " (" + Status + ")";
}

/// <summary>
/// Finds the ContextSwitcher tasks and categories whose file holds the
/// <c>anchor://outlook/folder/&lt;EntryID&gt;</c> link of an Outlook folder. Each
/// file is read once and again only when its size or write time changes, so a
/// context menu can ask on every opening.
/// </summary>
// Like OutlookAnchorUri.cs, the Outlook add-in (net48) compiles this file as a
// link: keep it free of packages and of APIs that .NET Framework 4.8 lacks.
// [impl->req~ank.outlook.folder-context~1]
public sealed class OutlookContexts
{
    private const string CategoryFile = "CONTEXTSWITCHER.md";
    private const string TemplateFile = "TEMPLATE.md";

    private static readonly Regex FolderLink =
        new Regex(Regex.Escape(OutlookAnchorUri.FolderPrefix) + "([0-9A-Za-z]+)(?:\\?(?:\\S*?&)?x-store=([0-9A-Za-z]+))?", RegexOptions.IgnoreCase);

    private readonly Func<string> _tasksDir;
    private readonly object _lock = new object();
    private Dictionary<string, Known> _files = new Dictionary<string, Known>(StringComparer.OrdinalIgnoreCase);

    public OutlookContexts(Func<string> tasksDir) => _tasksDir = tasksDir;

    /// <summary>The contexts of a folder: active ones first, then by title.</summary>
    public IReadOnlyList<OutlookContext> Find(string entryId)
    {
        lock (_lock)
        {
            Refresh();
            return _files.Values
                .Where(f => f.Context != null && f.Folders.ContainsKey(entryId))
                .Select(f => f.Context!)
                .OrderBy(c => c.Status == "active" ? 0 : 1)
                .ThenBy(c => c.Title, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }
    }

    /// <summary>EntryID to StoreID (null when the link names none) of every folder some context links to.</summary>
    // [impl->req~ank.outlook.folder-icon~1]
    public IReadOnlyDictionary<string, string?> LinkedFolders()
    {
        lock (_lock)
        {
            Refresh();
            var folders = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            foreach (var folder in _files.Values.Where(f => f.Context != null).SelectMany(f => f.Folders))
                if (!folders.TryGetValue(folder.Key, out var store) || store == null)
                    folders[folder.Key] = folder.Value;
            return folders;
        }
    }

    // ContextSwitcher keeps tasks in the tasks directory and its immediate
    // subdirectories, one per category.
    private void Refresh()
    {
        var now = new Dictionary<string, Known>(StringComparer.OrdinalIgnoreCase);
        var root = new DirectoryInfo(_tasksDir());
        if (root.Exists)
        {
            AddFiles(root, "", now);
            foreach (var dir in root.GetDirectories())
            {
                try { AddFiles(dir, dir.Name, now); }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
            }
        }
        _files = now;
    }

    private void AddFiles(DirectoryInfo dir, string category, Dictionary<string, Known> now)
    {
        foreach (var file in dir.GetFiles("*.md"))
        {
            if (file.Name.Equals(TemplateFile, StringComparison.OrdinalIgnoreCase)) continue;
            if (_files.TryGetValue(file.FullName, out var known)
                && known.Length == file.Length && known.Written == file.LastWriteTimeUtc)
            {
                now[file.FullName] = known;
                continue;
            }
            try { now[file.FullName] = Read(file, category); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                // Being written or gone; the next call reads it again.
            }
        }
    }

    private static Known Read(FileInfo file, string category)
    {
        var known = new Known(file.Length, file.LastWriteTimeUtc);
        string content;
        // ContextSwitcher may have the file open or replace it meanwhile.
        using (var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var reader = new StreamReader(stream))
            content = reader.ReadToEnd();
        foreach (Match match in FolderLink.Matches(content)) 
            known.Folders[match.Groups[1].Value] = match.Groups[2].Success ? match.Groups[2].Value : null;
        if (known.Folders.Count == 0) return known;

        if (file.Name.Equals(CategoryFile, StringComparison.OrdinalIgnoreCase))
        {
            if (category.Length > 0)
                known.Context = new OutlookContext(category, "active",
                    "contextswitcher://category/" + Uri.EscapeDataString(category));
            return known;
        }
        var name = Path.GetFileNameWithoutExtension(file.Name);
        known.Context = new OutlookContext(
            Scalar(content, "title") ?? name,
            Scalar(content, "status") ?? "active",
            "contextswitcher://task/" + (category.Length > 0 ? Uri.EscapeDataString(category) + "/" : "")
                + Uri.EscapeDataString(name));
        return known;
    }

    // ponytail: one-line scalars only (what ContextSwitcher writes), as the
    // add-in carries no YAML library; a block scalar shows as "|".
    private static string? Scalar(string content, string key)
    {
        using var lines = new StringReader(content);
        if (lines.ReadLine()?.TrimEnd() != "---") return null;
        string? line;
        while ((line = lines.ReadLine()) != null && !line.StartsWith("---", StringComparison.Ordinal))
        {
            if (!line.StartsWith(key + ":", StringComparison.Ordinal)) continue;
            var value = line.Substring(key.Length + 1).Trim();
            if (value.Length >= 2 && value[0] == '"')
            {
                var end = value.LastIndexOf('"');
                if (end > 0) return value.Substring(1, end - 1).Replace("\\\"", "\"").Replace("\\\\", "\\");
            }
            if (value.Length >= 2 && value[0] == '\'')
            {
                var end = value.LastIndexOf('\'');
                if (end > 0) return value.Substring(1, end - 1).Replace("''", "'");
            }
            var comment = value.IndexOf(" #", StringComparison.Ordinal);
            if (comment >= 0) value = value.Substring(0, comment).TrimEnd();
            return value.Length == 0 ? null : value;
        }
        return null;
    }

    private sealed class Known
    {
        public Known(long length, DateTime written)
        {
            Length = length;
            Written = written;
        }

        public long Length { get; }
        public DateTime Written { get; }
        public Dictionary<string, string?> Folders { get; } = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        public OutlookContext? Context { get; set; }
    }
}
