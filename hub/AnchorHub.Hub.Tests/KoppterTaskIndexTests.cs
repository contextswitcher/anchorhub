using AnchorHub.Hub.Koppter;

namespace AnchorHub.Hub.Tests;

public sealed class KoppterTaskIndexTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "anchorhub-koppter-tests-" + Guid.NewGuid().ToString("N"));

    public KoppterTaskIndexTests() => Directory.CreateDirectory(Path.Combine(_dir, "notes"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
    }

    // [utest->req~ank.koppter.task-match~2]
    [Fact]
    public void Finds_tasks_by_url_in_line_or_in_note()
    {
        var todo = Path.Combine(_dir, "todo.txt");
        File.WriteAllLines(todo, [
            "(A) 2026-12-01 Review the PR https://github.com/owner/repo/pull/1/ +work due:2026-12-12",
            "x 2026-12-02 2026-12-01 Read the paper note:a1b2.md @desk",
            "Unrelated task https://example.org/other",
        ]);
        File.WriteAllText(Path.Combine(_dir, "notes", "a1b2.md"), "See [the PR](https://github.com/owner/repo/pull/1).");

        var found = KoppterTaskIndex.FindTasks(todo, "https://github.com/owner/repo/pull/1?tab=files");

        Assert.Equal(2, found.Count);
        Assert.Equal(new KoppterMatch("Review the PR https://github.com/owner/repo/pull/1/", false, "https://github.com/owner/repo/pull/1/"), found[0]);
        Assert.Equal(new KoppterMatch("Read the paper", true, "https://github.com/owner/repo/pull/1"), found[1]);
    }

    [Fact]
    public void Unescapes_java_properties_paths() =>
        Assert.Equal(@"C:\Users\me\todo.txt", KoppterTaskIndex.UnescapeProperty(@"C\:\\Users\\me\\todo.txt"));
}
