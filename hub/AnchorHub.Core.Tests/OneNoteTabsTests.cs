using AnchorHub.Core;
using Xunit;

namespace AnchorHub.Core.Tests;

// [utest->req~ank.onenote.tab-icons~1]
public class OneNoteTabsTests
{
    private const string Page = "0123abcd-0000-4000-8000-000000000001";
    private const string Hierarchy = """
        <one:Notebooks xmlns:one="http://schemas.microsoft.com/office/onenote/2013/onenote">
          <one:Notebook name="Papers" nickname="My papers">
            <one:Section name="Inbox" ID="{00000000-0000-0000-0000-00000000000A}{1}{B0}" path="https://x/Papers/Inbox.one"/>
            <one:SectionGroup name="2026">
              <one:Section name="A" ID="{00000000-0000-0000-0000-000000000001}{1}{B0}" path="https://x/Papers/2026/A.one"/>
              <one:Section name="B" ID="{00000000-0000-0000-0000-000000000002}{1}{B0}" path="https://x/Papers/2026/B.one"/>
            </one:SectionGroup>
          </one:Notebook>
          <one:Notebook name="Teaching">
            <one:SectionGroup name="2026" isCurrentlyViewed="true">
              <one:Section name="A" ID="{00000000-0000-0000-0000-000000000003}{1}{B0}" path="https://x/Teaching/2026/A.one" isCurrentlyViewed="true"/>
            </one:SectionGroup>
          </one:Notebook>
        </one:Notebooks>
        """;

    private static BacklinkState State(params (string Note, bool Done)[] links) => new()
    {
        Sources =
        {
            ["cs"] = new BacklinkSource { Links = links.Select(l => new Backlink(l.Note, "T", "x://t", l.Done)).ToList() },
        },
    };

    private static IReadOnlyList<TabMark>? Marks(BacklinkState state, string container, params string[] tabs) =>
        OneNoteTabs.Marks(Hierarchy, state, "cs", container, tabs);

    [Fact]
    public void LinkToASectionMarksItsTabWhateverTheCaseOfThePath()
    {
        var state = State(("onenote:https://X/papers/2026/B.one", false));
        Assert.Equal(new[] { TabMark.Open, TabMark.None }, Marks(state, "2026", "B", "A"));
    }

    [Fact]
    public void LinkToAPageMarksTheSectionThePageIsInNow()
    {
        var state = State(($"onenote:https://x/old/place.one#T&page-id={{{Page}}}&end", false));
        state.Pages[Page] = new BacklinkPage { PageId = "{00000000-0000-0000-0000-000000000002}{1}{E19}" };
        Assert.Equal(new[] { TabMark.None, TabMark.Open }, Marks(state, "2026", "A", "B"));
    }

    [Fact]
    public void AnOpenItemWinsOverADoneOne()
    {
        const string a = "onenote:https://x/Papers/2026/A.one", b = "onenote:https://x/Papers/2026/B.one";
        Assert.Equal(new[] { TabMark.Open, TabMark.Done }, Marks(State((a, false), (a, true), (b, true)), "2026", "A", "B"));
    }

    [Fact]
    public void GroupsOfTheSameNameAreToldApartByTabsThenByWhatIsInView()
    {
        var state = State(("onenote:https://x/Papers/2026/A.one", false));
        Assert.Equal(new[] { TabMark.Open, TabMark.None }, Marks(state, "2026", "A", "B"));
        Assert.Equal(new[] { TabMark.None }, Marks(state, "2026", "A"));
    }

    [Fact]
    public void NotebookIsFoundByItsNickname() =>
        Assert.Equal(new[] { TabMark.Open }, Marks(State(("onenote:https://x/Papers/Inbox.one", false)), "My papers", "Inbox"));

    [Fact]
    public void UnknownTabsHaveNoMarks() => Assert.Null(Marks(State(), "2026", "A", "New Section 1"));

    [Fact]
    public void LinksOfOtherSourcesDoNotCount() =>
        Assert.Equal(new[] { TabMark.None },
            OneNoteTabs.Marks(Hierarchy, State(("onenote:https://x/Papers/Inbox.one", false)), "koppter", "Papers", ["Inbox"]));
}
