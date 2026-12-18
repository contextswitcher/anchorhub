using System.Text.Json;
using System.Xml.Linq;

namespace AnchorHub.Core;

/// <summary>What the tab of a OneNote section shows; the higher value wins.</summary>
public enum TabMark
{
    /// <summary>No item of the application links into the section.</summary>
    None,
    /// <summary>Only done items link into the section.</summary>
    Done,
    /// <summary>At least one open item links into the section.</summary>
    Open,
}

/// <summary>
/// Decides which section tabs of a OneNote window get the icon of an application: those of sections
/// that one of its backlinks (<see cref="BacklinkState"/>) names, itself or one of its pages.
/// </summary>
// [impl->req~ank.onenote.tab-icons~1]
public static class OneNoteTabs
{
    /// <summary>The state in the file of <c>onenote-backlinks-sync</c>.</summary>
    public static BacklinkState ParseState(string json) =>
        JsonSerializer.Deserialize<BacklinkState>(json) ?? new BacklinkState();

    /// <summary>
    /// The marks of the tabs (section names, in any order) of a window whose notebook button shows
    /// <paramref name="container"/>: the name of the section group or notebook the tabs belong to.
    /// Null when the hierarchy (its XML from <c>GetHierarchy</c>, down to sections) has no such tabs.
    /// </summary>
    public static IReadOnlyList<TabMark>? Marks(
        string hierarchyXml, BacklinkState state, string source, string container, IReadOnlyCollection<string> tabs)
    {
        var root = XDocument.Parse(hierarchyXml).Root;
        if (root is null) return null;
        // UI Automation tells names only, and several groups may be called "2026": the tabs decide,
        // then the name of the group, then what OneNote says is in view.
        var parent = root.DescendantsAndSelf()
            .Where(e => e.Name.LocalName is "Notebook" or "SectionGroup")
            .Where(e => tabs.All(Sections(e).Select(Name).Contains))
            .OrderByDescending(e => Name(e) == container || e.Attribute("nickname")?.Value == container)
            .ThenByDescending(e => Sections(e).Any(IsViewed))
            .FirstOrDefault();
        if (parent is null) return null;

        var byId = new Dictionary<string, TabMark>(StringComparer.OrdinalIgnoreCase);
        var byPath = new Dictionary<string, TabMark>(StringComparer.OrdinalIgnoreCase);
        if (state.Sources.TryGetValue(source, out var links))
        {
            foreach (var link in links.Links)
            {
                var mark = link.Done ? TabMark.Done : TabMark.Open;
                // The ID of a page starts with that of its section, and is right after a section
                // moved, too. The section-id in a link is another one than in the hierarchy.
                if (state.Pages.TryGetValue(OneNoteBacklinks.Key(link.Note), out var page) && page.PageId is { } pageId)
                    Raise(byId, FirstGuid(pageId), mark);
                else if (OneNoteLinkParts.Parse(link.Note) is { } parts)
                    Raise(byPath, parts.SectionPath, mark);
            }
        }

        var marks = Sections(parent)
            .GroupBy(Name)
            .ToDictionary(g => g.Key, g => g.Max(s => Max(
                byId.GetValueOrDefault(FirstGuid(s.Attribute("ID")?.Value ?? "")),
                byPath.GetValueOrDefault(s.Attribute("path")?.Value ?? ""))));
        return tabs.Select(t => marks[t]).ToList();
    }

    private static IEnumerable<XElement> Sections(XElement parent) =>
        parent.Elements().Where(e => e.Name.LocalName == "Section");

    private static string Name(XElement e) => e.Attribute("name")?.Value ?? "";

    private static bool IsViewed(XElement e) => e.Attribute("isCurrentlyViewed")?.Value == "true";

    private static TabMark Max(TabMark a, TabMark b) => a > b ? a : b;

    private static void Raise(Dictionary<string, TabMark> marks, string key, TabMark mark) =>
        marks[key] = Max(marks.GetValueOrDefault(key), mark);

    /// <summary>The GUID of <c>{GUID}{1}{…}</c>.</summary>
    private static string FirstGuid(string id)
    {
        var end = id.IndexOf('}');
        return end < 0 ? id : id[..end].TrimStart('{');
    }
}
