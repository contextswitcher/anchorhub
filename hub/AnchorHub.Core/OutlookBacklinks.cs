using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace AnchorHub.Core;

/// <summary>A link of the ⚓ line: a OneNote page or a ContextSwitcher task.</summary>
public sealed record BacklinkLink(string Label, string Url, bool Done = false);

/// <summary>A hyperlink of the ⚓ line, by character position in <see cref="BacklinkLine.Text"/>.</summary>
public sealed record BacklinkSpan(int Start, int Length, string Url, bool Done);

/// <summary>The ⚓ line written at the top of an Outlook item's body.</summary>
public sealed record BacklinkLine(string Text, IReadOnlyList<BacklinkSpan> Spans)
{
    /// <summary>What decides whether the item needs a rewrite: text, targets and done state.</summary>
    public string Signature => Text + "\n" + string.Join("\n", Spans.Select(s => $"{s.Url}|{s.Done}"));
}

/// <summary>
/// An appointment as <c>outlook-backlinks-sync</c> reads it. <see cref="Mode"/> is
/// <c>body</c> (the line goes into its body: private appointments, invited
/// meetings; series as their master), <c>mirror</c> (a meeting the user organizes,
/// one per occurrence: it gets a private mirror instead), or <c>existing-mirror</c>
/// (one of AnchorHub's mirrors, <see cref="MirrorOf"/> naming its original).
/// </summary>
public sealed record BacklinkItem(
    string Mode, string EntryId, string StoreId, string Subject, string Location, string Body,
    string Signature, DateTime Start, DateTime End, bool AllDay, string? MirrorOf);

/// <summary>A private mirror of a meeting the user organizes.</summary>
public sealed record BacklinkMirror(BacklinkItem Original, BacklinkLine Line)
{
    public string Key => OutlookBacklinks.MirrorKey(Original.EntryId, Original.Start);
    public string Subject => OutlookBacklinks.Marker + Original.Subject;
}

/// <summary>
// [impl->req~ank.outlook.backlinks~1]
/// Links from Outlook appointments back to the OneNote pages and ContextSwitcher
/// tasks that mention them (the item's EntryID or a web URL in it). The links must
/// never reach attendees, so a meeting the user organizes is never edited: it gets
/// a private, free mirror appointment instead.
/// </summary>
public static class OutlookBacklinks
{
    public const string Marker = "⚓ ";
    /// <summary>Category of the mirror appointments.</summary>
    public const string Category = "AnchorHub";
    /// <summary>User property with the <see cref="BacklinkLine.Signature"/> last written.</summary>
    public const string LineProperty = "AnchorHubBacklinks";
    /// <summary>User property of a mirror with the <see cref="MirrorKey"/> of its original.</summary>
    public const string MirrorProperty = "AnchorHubMirrorOf";

    private static readonly Regex UrlPattern = new(@"https?://[^\s<>""'\]\[]+", RegexOptions.IgnoreCase);

    /// <summary>
    /// The web URLs of an item, from its location and body (without a ⚓ line at the
    /// top), distinct, trailing punctuation trimmed. Bare-host URLs are left out: their
    /// normalised form is a prefix of every link to that host.
    /// </summary>
    public static IReadOnlyList<string> Urls(string? location, string? body)
    {
        var text = (location ?? "") + "\n" + StripLine(body ?? "");
        return UrlPattern.Matches(text)
            .Select(m => m.Value.TrimEnd('.', ',', ';', ':', '!', '?', ')', '}', '>'))
            .Where(u => UrlNormalizer.TryNormalize(u) is { } n && !n.Normalized.EndsWith("://" + n.Host + "/", StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    private static string StripLine(string body)
    {
        if (!body.StartsWith(Marker, StringComparison.Ordinal)) return body;
        var nl = body.IndexOf('\n');
        return nl < 0 ? "" : body[(nl + 1)..];
    }

    /// <summary>
    /// <c>⚓ OneNote: A; B · ContextSwitcher: X; Y</c>, pages by label, tasks open
    /// before done, then by label; null when there is nothing to link.
    /// </summary>
    public static BacklinkLine? Build(IEnumerable<BacklinkLink> notes, IEnumerable<BacklinkLink> tasks)
    {
        var sections = new List<(string Name, List<BacklinkLink> Links)>
        {
            ("OneNote", notes.DistinctBy(l => l.Url).OrderBy(l => l.Label, StringComparer.CurrentCultureIgnoreCase).ToList()),
            ("ContextSwitcher", tasks.DistinctBy(l => l.Url).OrderBy(l => l.Done).ThenBy(l => l.Label, StringComparer.CurrentCultureIgnoreCase).ToList()),
        };
        sections.RemoveAll(s => s.Links.Count == 0);
        if (sections.Count == 0) return null;

        var text = new System.Text.StringBuilder(Marker);
        var spans = new List<BacklinkSpan>();
        for (var i = 0; i < sections.Count; i++)
        {
            if (i > 0) text.Append(" · ");
            text.Append(sections[i].Name).Append(": ");
            for (var j = 0; j < sections[i].Links.Count; j++)
            {
                if (j > 0) text.Append("; ");
                var link = sections[i].Links[j];
                var label = string.IsNullOrWhiteSpace(link.Label) ? link.Url : link.Label.Trim();
                spans.Add(new BacklinkSpan(text.Length, label.Length, link.Url, link.Done));
                text.Append(label);
            }
        }
        return new BacklinkLine(text.ToString(), spans);
    }

    /// <summary><c>contextswitcher://task/&lt;id&gt;</c>, each path segment percent-encoded (as the popup does).</summary>
    public static string TaskUrl(string taskId) =>
        "contextswitcher://task/" + string.Join("/", taskId.Split('/').Select(Uri.EscapeDataString));

    /// <summary>Identifies one occurrence of an original: its EntryID and start.</summary>
    public static string MirrorKey(string entryId, DateTime start) => entryId + "|" + KoppterBlocks.FormatTime(start);

    /// <summary>
    /// Mirrors to delete (EntryIDs) and to create, so that exactly one mirror per
    /// wanted key exists, equal in time, subject, location and line. A changed mirror
    /// is deleted and created again; mirrors without a wanted original are deleted.
    /// </summary>
    public static (IReadOnlyList<string> Deletes, IReadOnlyList<BacklinkMirror> Creates) PlanMirrors(
        IEnumerable<BacklinkItem> existing, IEnumerable<BacklinkMirror> wanted)
    {
        var want = wanted.GroupBy(m => m.Key).ToDictionary(g => g.Key, g => g.First());
        var kept = new HashSet<string>();
        var deletes = new List<string>();
        foreach (var e in existing)
        {
            if (e.MirrorOf is { } key && !kept.Contains(key) && want.TryGetValue(key, out var w) &&
                e.Start == w.Original.Start && e.End == w.Original.End && e.AllDay == w.Original.AllDay &&
                e.Subject == w.Subject && e.Location == w.Original.Location && e.Signature == w.Line.Signature)
                kept.Add(key);
            else
                deletes.Add(e.EntryId);
        }
        return (deletes, want.Values.Where(m => !kept.Contains(m.Key)).ToList());
    }

    public static IReadOnlyList<BacklinkItem> ParseItems(JsonNode? raw) =>
        (raw as JsonArray ?? []).OfType<JsonObject>().Select(o => new BacklinkItem(
            (string?)o["mode"] ?? "",
            (string?)o["entryId"] ?? "",
            (string?)o["storeId"] ?? "",
            (string?)o["subject"] ?? "",
            (string?)o["location"] ?? "",
            (string?)o["body"] ?? "",
            (string?)o["signature"] ?? "",
            KoppterBlocks.ParseTime((string?)o["start"]) ?? default,
            KoppterBlocks.ParseTime((string?)o["end"]) ?? default,
            (bool?)o["allDay"] ?? false,
            (string?)o["mirrorOf"])).ToList();
}
