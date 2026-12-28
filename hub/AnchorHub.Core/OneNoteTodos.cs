using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace AnchorHub.Core;

/// <summary>A page of a selected notebook, from OneNote's hierarchy.</summary>
/// <param name="Notebook">The path of the notebook, as in the request.</param>
/// <param name="Sections">The names of the section groups and the section, outermost first.</param>
/// <param name="SectionPath">The path of the section, which the links to its paragraphs contain.</param>
/// <param name="Modified">OneNote's <c>lastModifiedTime</c> of the page.</param>
/// <param name="Viewed">Whether a window of OneNote shows the page.</param>
public sealed record TodoPage(
    string Id, string Title, string Notebook, string NotebookName, IReadOnlyList<string> Sections, string SectionPath, string Modified, bool Viewed);

/// <summary>A paragraph with a checkbox, from the XML of its page.</summary>
/// <param name="Parents">The texts of the paragraphs above it, outermost first, up to the nearest one that has a checkbox itself.</param>
public sealed record TodoParagraph(string ObjectId, string Text, IReadOnlyList<string> Parents, bool Done);

/// <summary>What the cache keeps of a paragraph: all that needs the page to be read.</summary>
public sealed record CachedTodo(string Text, IReadOnlyList<string> Parents, bool Done, string Link);

/// <summary>What the cache keeps of a page, and when it was read.</summary>
public sealed record CachedPage(string Modified, string SectionPath, DateTime ReadAt, IReadOnlyList<CachedTodo> Todos);

/// <summary>The pages to read in this run, and those to read after them while there is time, in this order.</summary>
public sealed record ReadingPlan(IReadOnlyList<TodoPage> Now, IReadOnlyList<TodoPage> Later);

/// <summary>
/// The paragraphs of OneNote with a checkbox (the tag <em>To Do</em>). Everything except the COM calls
/// lives here, so it is unit tested.
/// </summary>
// [impl->req~ank.onenote.todos~1]
public static class OneNoteTodos
{
    /// <summary>The symbol of the empty checkbox; the name of the tag depends on the language of OneNote.</summary>
    private const string CheckboxSymbol = "3";

    private static readonly Regex Anchor = new(
        """<a\s[^>]*?href\s*=\s*(?:"(?<url>[^"]*)"|'(?<url>[^']*)')[^>]*>(?<label>.*?)</a>""",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant);
    private static readonly Regex Break = new(@"<br\s*/?>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Markup = new("<[^>]*>", RegexOptions.CultureInvariant);
    private static readonly Regex Blanks = new(@"\s+", RegexOptions.CultureInvariant);

    /// <summary>Parses <c>{"notebooks": ["&lt;path&gt;", …]}</c>.</summary>
    public static IReadOnlyList<string> ParseRequest(string json)
    {
        JsonNode? root;
        try { root = JsonNode.Parse(json); }
        catch (JsonException e) { throw new FormatException(e.Message); }
        if ((root as JsonObject)?["notebooks"] is not JsonArray array) throw new FormatException("notebooks must be an array");
        return array
            .Select(n => n is JsonValue v && v.TryGetValue(out string? s) && !string.IsNullOrWhiteSpace(s)
                ? s
                : throw new FormatException("a notebook must be a non-empty string"))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>The open notebooks of the hierarchy as <c>{"name", "path"}</c>, in the order of OneNote.</summary>
    public static JsonArray Notebooks(string hierarchyXml) =>
        new(NotebookElements(hierarchyXml)
            .Select(n => (JsonNode?)new JsonObject { ["name"] = NotebookName(n), ["path"] = Attribute(n, "path") })
            .ToArray());

    /// <summary>The notebooks of the request that are not open in OneNote.</summary>
    public static IReadOnlyList<string> Missing(string hierarchyXml, IReadOnlyList<string> notebooks)
    {
        var open = NotebookElements(hierarchyXml).Select(n => Attribute(n, "path")).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return notebooks.Where(n => !open.Contains(n)).ToList();
    }

    /// <summary>The pages of the notebooks of the request, without those in a recycle bin, in the order of OneNote.</summary>
    public static IReadOnlyList<TodoPage> Pages(string hierarchyXml, IReadOnlyList<string> notebooks)
    {
        var result = new List<TodoPage>();
        foreach (var notebook in NotebookElements(hierarchyXml))
        {
            var path = notebooks.FirstOrDefault(n => n.Equals(Attribute(notebook, "path"), StringComparison.OrdinalIgnoreCase));
            if (path is not null) Collect(notebook, []);

            void Collect(XElement parent, IReadOnlyList<string> above)
            {
                foreach (var child in parent.Elements())
                {
                    if (IsRecycled(child)) continue;
                    switch (child.Name.LocalName)
                    {
                        case "SectionGroup":
                            Collect(child, [.. above, Attribute(child, "name")]);
                            break;
                        case "Section":
                            IReadOnlyList<string> sections = [.. above, Attribute(child, "name")];
                            result.AddRange(child.Elements()
                                .Where(p => p.Name.LocalName == "Page" && !IsRecycled(p))
                                .Select(p => new TodoPage(
                                    Attribute(p, "ID"), Attribute(p, "name"), path!, NotebookName(notebook),
                                    sections, Attribute(child, "path"), Attribute(p, "lastModifiedTime"),
                                    Attribute(p, "isCurrentlyViewed") == "true")));
                            break;
                    }
                }
            }
        }
        return result;
    }

    /// <summary>
    /// The paragraphs of a page (its XML from <c>GetPageContent</c>) that have a checkbox, at any level,
    /// in tables and in the title too. One without text is left out, and so is the block with backlinks.
    /// </summary>
    public static IReadOnlyList<TodoParagraph> Paragraphs(string pageXml)
    {
        var page = XDocument.Parse(pageXml).Root ?? throw new FormatException("empty page XML");
        var checkboxes = page.Elements()
            .Where(e => e.Name.LocalName == "TagDef" && Attribute(e, "symbol") == CheckboxSymbol)
            .Select(e => Attribute(e, "index"))
            .ToHashSet();
        if (checkboxes.Count == 0) return [];

        XElement? Checkbox(XElement paragraph) =>
            paragraph.Elements().FirstOrDefault(e => e.Name.LocalName == "Tag" && checkboxes.Contains(Attribute(e, "index")));

        return page.Elements()
            .Where(e => e.Name.LocalName is "Title" or "Outline" && !OneNoteBacklinks.IsMarked(e))
            .SelectMany(e => e.Descendants().Where(d => d.Name.LocalName == "OE"))
            .Select(p => (Paragraph: p, Checkbox: Checkbox(p), Text: Text(p)))
            .Where(p => p.Checkbox is not null && p.Text.Length > 0 && Attribute(p.Paragraph, "objectID").Length > 0)
            .Select(p => new TodoParagraph(
                Attribute(p.Paragraph, "objectID"),
                p.Text,
                p.Paragraph.Ancestors()                          // the nearest one first
                    .Where(a => a.Name.LocalName == "OE")
                    .TakeWhile(a => Checkbox(a) is null)
                    .Select(Text)
                    .Where(t => t.Length > 0)
                    .Reverse()
                    .ToList(),
                Attribute(p.Checkbox!, "completed") == "true"))
            .ToList();
    }

    /// <summary>
    /// Which pages to read. OneNote does not change the time of a page, nor that of its section, when a
    /// checkbox is added or ticked off, so an unchanged time does not mean an unchanged page. Read now are
    /// the pages that had a checkbox, those that a window shows and those with a new time or section; the
    /// others take turns: first those never read, then those read longest ago.
    /// </summary>
    public static ReadingPlan Plan(IReadOnlyList<TodoPage> pages, IReadOnlyDictionary<string, CachedPage> cache)
    {
        bool IsDue(TodoPage page) => cache.TryGetValue(page.Id, out var c) &&
            (page.Viewed || c.Todos.Count > 0 || c.Modified != page.Modified || c.SectionPath != page.SectionPath);
        return new ReadingPlan(
            pages.Where(IsDue).ToList(),
            pages.Where(p => !IsDue(p))
                .OrderBy(p => cache.TryGetValue(p.Id, out var c) ? c.ReadAt : DateTime.MinValue)
                .ToList());
    }

    /// <summary>One element of <c>todos</c> in the output.</summary>
    public static JsonObject Output(TodoPage page, CachedTodo todo) => new()
    {
        ["notebook"]     = page.Notebook,
        ["notebookName"] = page.NotebookName,
        ["sections"]     = Strings(page.Sections),
        ["page"]         = page.Title,
        ["parents"]      = Strings(todo.Parents),
        ["text"]         = todo.Text,
        ["done"]         = todo.Done,
        ["link"]         = todo.Link,
    };

    public static JsonArray Strings(IEnumerable<string> values) => new(values.Select(v => (JsonNode?)JsonValue.Create(v)).ToArray());

    /// <summary>
    /// The text of a paragraph without its markup, on one line. A link to the web becomes its address,
    /// or a Markdown link when it has a text of its own; any other link leaves its text.
    /// </summary>
    private static string Text(XElement paragraph)
    {
        var html = string.Concat(paragraph.Elements().Where(e => e.Name.LocalName == "T").Select(e => e.Value));
        html = Anchor.Replace(html, m =>
        {
            var url = WebUtility.HtmlDecode(m.Groups["url"].Value);
            var label = Plain(m.Groups["label"].Value);
            if (!IsWeb(url)) return m.Groups["label"].Value;
            return WebUtility.HtmlEncode(label.Length == 0 || IsWeb(label) ? url : $"[{label}]({url})");
        });
        return Plain(html);
    }

    private static string Plain(string html) =>
        Blanks.Replace(WebUtility.HtmlDecode(Markup.Replace(Break.Replace(html, " "), "")), " ").Trim();

    private static bool IsWeb(string url) =>
        url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("http://", StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<XElement> NotebookElements(string hierarchyXml) =>
        XDocument.Parse(hierarchyXml).Root?.Elements().Where(e => e.Name.LocalName == "Notebook") ?? [];

    // The name that OneNote shows: the user may have changed it, which leaves the folder's name as it is.
    private static string NotebookName(XElement notebook) =>
        Attribute(notebook, "nickname") is { Length: > 0 } nickname ? nickname : Attribute(notebook, "name");

    private static bool IsRecycled(XElement e) => Attribute(e, "isRecycleBin") == "true" || Attribute(e, "isInRecycleBin") == "true";

    private static string Attribute(XElement e, string name) => e.Attribute(name)?.Value ?? "";
}
