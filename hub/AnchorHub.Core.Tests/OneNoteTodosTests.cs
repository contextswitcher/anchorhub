using AnchorHub.Core;
using Xunit;

namespace AnchorHub.Core.Tests;

// [utest->req~ank.onenote.todos~1]
public class OneNoteTodosTests
{
    private const string Hierarchy = """
        <one:Notebooks xmlns:one="http://schemas.microsoft.com/office/onenote/2013/onenote">
          <one:Notebook name="Projects" nickname="My projects" path="https://x/Projects/">
            <one:Section name="General" path="https://x/Projects/General.one">
              <one:Page ID="p1" name="Open points" lastModifiedTime="2026-12-01T10:00:00.000Z"/>
              <one:Page ID="p2" name="Deleted" lastModifiedTime="2026-12-01T10:00:00.000Z" isInRecycleBin="true"/>
            </one:Section>
            <one:SectionGroup name="Tools">
              <one:Section name="AnchorHub" path="https://x/Projects/Tools/AnchorHub.one">
                <one:Page ID="p3" name="Ideas" lastModifiedTime="2026-12-02T10:00:00.000Z"/>
              </one:Section>
            </one:SectionGroup>
            <one:SectionGroup name="OneNote_RecycleBin" isRecycleBin="true">
              <one:Section name="Old" path="https://x/Projects/OneNote_RecycleBin/Old.one">
                <one:Page ID="p4" name="Old" lastModifiedTime="2026-12-02T10:00:00.000Z"/>
              </one:Section>
            </one:SectionGroup>
          </one:Notebook>
          <one:Notebook name="Shared" path="https://x/Shared/">
            <one:Section name="S" path="https://x/Shared/S.one">
              <one:Page ID="p5" name="Theirs" lastModifiedTime="2026-12-02T10:00:00.000Z"/>
            </one:Section>
          </one:Notebook>
        </one:Notebooks>
        """;

    private static string Page(string content, string title = "") => $"""
        <one:Page xmlns:one="http://schemas.microsoft.com/office/onenote/2013/onenote" ID="p1">
          <one:TagDef index="0" type="0" symbol="3" name="Aufgaben"/>
          <one:TagDef index="1" type="1" symbol="13" name="Wichtig"/>
          <one:Title><one:OE objectID="t">{title}<one:T><![CDATA[Open points]]></one:T></one:OE></one:Title>
          <one:Outline><one:OEChildren>{content}</one:OEChildren></one:Outline>
        </one:Page>
        """;

    private static string Paragraph(string id, string text, string tag = "", string children = "") =>
        $"<one:OE objectID=\"{id}\">{tag}<one:T><![CDATA[{text}]]></one:T>{(children == "" ? "" : $"<one:OEChildren>{children}</one:OEChildren>")}</one:OE>";

    private const string Open = "<one:Tag index=\"0\" completed=\"false\"/>";
    private const string Done = "<one:Tag index=\"0\" completed=\"true\"/>";
    private const string Important = "<one:Tag index=\"1\" completed=\"false\"/>";

    private static string OnlyText(string html) => Assert.Single(OneNoteTodos.Paragraphs(Page(Paragraph("a", html, Open)))).Text;

    // [utest->req~ank.onenote.notebooks~1]
    [Fact]
    public void ListsTheNotebooksByTheNameThatOneNoteShows()
    {
        var notebooks = OneNoteTodos.Notebooks(Hierarchy);
        Assert.Equal(["My projects", "Shared"], notebooks.Select(n => (string?)n!["name"]));
        Assert.Equal(["https://x/Projects/", "https://x/Shared/"], notebooks.Select(n => (string?)n!["path"]));
    }

    [Fact]
    public void PagesAreThoseOfTheSelectedNotebooksOutsideTheRecycleBin()
    {
        var pages = OneNoteTodos.Pages(Hierarchy, ["https://x/projects/"]);
        Assert.Equal(["p1", "p3"], pages.Select(p => p.Id));
        Assert.Equal(["Tools", "AnchorHub"], pages[1].Sections);
        Assert.Equal("My projects", pages[1].NotebookName);
        Assert.Empty(OneNoteTodos.Pages(Hierarchy, []));
    }

    [Fact]
    public void NamesTheNotebooksThatAreNotOpen() =>
        Assert.Equal(["https://x/Gone/"], OneNoteTodos.Missing(Hierarchy, ["https://x/Shared/", "https://x/Gone/"]));

    [Fact]
    public void TakesParagraphsWithACheckboxAtAnyLevel()
    {
        var todos = OneNoteTodos.Paragraphs(Page(
            Paragraph("a", "Read", children: Paragraph("b", "Paper", Open) + Paragraph("c", "Note")) +
            Paragraph("d", "Big project", Done, Paragraph("e", "Step", children: Paragraph("f", "Detail", Open))) +
            Paragraph("g", "Important only", Important) +
            Paragraph("h", "", Open)));
        Assert.Equal(["b", "d", "f"], todos.Select(t => t.ObjectId));
        Assert.Equal([false, true, false], todos.Select(t => t.Done));
        Assert.Equal(["Read"], todos[0].Parents);
        Assert.Empty(todos[1].Parents);
        Assert.Equal(["Step"], todos[2].Parents);   // not "Big project", which is a task itself
    }

    [Fact]
    public void ACheckboxAtTheTitleMakesThePageATask() =>
        Assert.Equal("Open points", Assert.Single(OneNoteTodos.Paragraphs(Page(Paragraph("a", "Note"), Open))).Text);

    [Fact]
    public void TakesParagraphsInTables()
    {
        var table = "<one:OE objectID=\"t1\"><one:Table><one:Row><one:Cell><one:OEChildren>" + Paragraph("a", "In a cell", Open) +
                    "</one:OEChildren></one:Cell></one:Row></one:Table></one:OE>";
        var todo = Assert.Single(OneNoteTodos.Paragraphs(Page(table)));
        Assert.Equal("In a cell", todo.Text);
        Assert.Empty(todo.Parents);
    }

    [Fact]
    public void LeavesOutTheBlockWithBacklinks()
    {
        var xml = Page(Paragraph("a", "x", Open)).Replace("<one:Outline>", "<one:Outline><one:Meta name=\"anchorhub-backlinks\" content=\"1\"/>");
        Assert.Empty(OneNoteTodos.Paragraphs(xml));
    }

    [Theory]
    [InlineData("a <span style='font-weight:bold'>bold</span>&nbsp;word &amp; more", "a bold word & more")]
    [InlineData("one<br>\ntwo", "one two")]
    [InlineData("<a href=\"https://x.org/?a=1&amp;b=2\">https://x.org/?a=1&amp;b=2</a>", "https://x.org/?a=1&b=2")]
    [InlineData("See <a\nhref=\"https://x.org/\">the <b>page</b></a>.", "See [the page](https://x.org/).")]
    [InlineData("<a href=\"onenote:#Other&amp;end\">Other page</a>", "Other page")]
    [InlineData("a &lt;b&gt; c", "a <b> c")]
    public void TextHasNoMarkup(string html, string expected) => Assert.Equal(expected, OnlyText(html));

    [Fact]
    public void ReadsPagesWithACheckboxAndChangedOnesNowAndTheOthersInTurn()
    {
        var hour = new DateTime(2026, 12, 28, 8, 0, 0, DateTimeKind.Utc);
        TodoPage P(string id, string modified = "m", string section = "s", bool viewed = false) =>
            new(id, id, "n", "N", ["S"], section, modified, viewed);
        CachedPage C(int minute, params CachedTodo[] todos) => new("m", "s", hour.AddMinutes(minute), todos);
        var cache = new Dictionary<string, CachedPage>
        {
            ["recent"] = C(9), ["old"] = C(1), ["checkbox"] = C(9, new CachedTodo("t", [], true, "l")),
            ["changed"] = C(9), ["renamed section"] = C(9), ["viewed"] = C(9),
        };
        var plan = OneNoteTodos.Plan(
            [P("recent"), P("old"), P("new"), P("checkbox"), P("changed", modified: "m2"), P("renamed section", section: "s2"), P("viewed", viewed: true)],
            cache);
        Assert.Equal(["checkbox", "changed", "renamed section", "viewed"], plan.Now.Select(p => p.Id));
        Assert.Equal(["new", "old", "recent"], plan.Later.Select(p => p.Id));
    }

    [Fact]
    public void ParsesTheRequest() =>
        Assert.Equal(["https://x/A/"], OneNoteTodos.ParseRequest("""{"notebooks": ["https://x/A/", "https://x/a/"]}"""));

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"notebooks": [1]}""")]
    [InlineData("""{"notebooks": [""]}""")]
    public void RejectsAnInvalidRequest(string json) => Assert.Throws<FormatException>(() => OneNoteTodos.ParseRequest(json));
}
