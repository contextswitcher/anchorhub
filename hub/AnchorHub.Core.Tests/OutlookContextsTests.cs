using AnchorHub.Core;

namespace AnchorHub.Core.Tests;

// [utest->req~ank.outlook.folder-context~1]
public sealed class OutlookContextsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("anchorhub-contexts").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private void Write(string path, string content)
    {
        var file = Path.Combine(_dir, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, content);
    }

    private static string Task(string title, string status, string entryId) =>
        $"---\ntitle: {title}\nstatus: {status}\nbrowser:\n  urls:\n    - {OutlookAnchorUri.BuildFolder(entryId, "00CD", "Q-ADR")}\n---\n";

    [Fact]
    public void Find_TasksAndCategories_ActiveFirst()
    {
        Write("papers/old.md", Task("An old one", "done", "00AB"));
        Write("papers/q adr.md", Task("\"Q-ADR: \\\"Paper\\\"\"", "active", "00AB"));
        Write("papers/CONTEXTSWITCHER.md", Task("ignored", "active", "00AB"));
        Write("root.md", Task("Root", "active", "00AB12"));

        var found = new OutlookContexts(() => _dir).Find("00ab");

        Assert.Equal(["papers", "Q-ADR: \"Paper\"", "An old one (done)"], found.Select(c => c.Label));
        Assert.Equal(["contextswitcher://category/papers", "contextswitcher://task/papers/q%20adr", "contextswitcher://task/papers/old"],
            found.Select(c => c.Url));
    }

    [Fact]
    public void Find_SeesChangesOfTheFiles()
    {
        var contexts = new OutlookContexts(() => _dir);
        Write("a.md", Task("A", "active", "00AB"));
        Assert.Single(contexts.Find("00AB"));

        Write("a.md", "---\ntitle: A\n---\n");
        Assert.Empty(contexts.Find("00AB"));

        Write("b.md", Task("B", "active", "00AB"));
        File.Delete(Path.Combine(_dir, "a.md"));
        Assert.Equal("B", Assert.Single(contexts.Find("00AB")).Title);
    }

    // [utest->req~ank.outlook.folder-icon~1]
    [Fact]
    public void LinkedFolders_OfAllContexts_WithTheirStore()
    {
        Write("papers/a.md", Task("A", "done", "00AB") + "[x](anchor://outlook/folder/00EE?title=E&v=1) x-store=77");
        Write("papers/CONTEXTSWITCHER.md", Task("C", "active", "00CC"));
        Write("papers/b.md", "anchor://outlook/folder/00ab?v=1 anchor://outlook/message/00FF?x-store=00CD");

        var folders = new OutlookContexts(() => _dir).LinkedFolders();

        Assert.Equal(new Dictionary<string, string?> { ["00AB"] = "00CD", ["00CC"] = "00CD", ["00EE"] = null },
            folders.ToDictionary(f => f.Key.ToUpperInvariant(), f => f.Value));
    }

    [Fact]
    public void Find_NoTasksDirectory_IsNoContext() =>
        Assert.Empty(new OutlookContexts(() => Path.Combine(_dir, "none")).Find("00AB"));
}
