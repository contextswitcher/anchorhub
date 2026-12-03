using AnchorHub.Core;

namespace AnchorHub.Core.Tests;

// [utest->req~ank.outlook.backlinks~1]
public class OutlookBacklinksTests
{
    [Fact]
    public void UrlsComeFromLocationAndBodyWithoutOwnLineAndBareHosts()
    {
        var body = "⚓ OneNote: Page<onenote:https://d.docs.live.net/x/Notes/>\r\n" +
                   "Join Zoom Meeting\r\nhttps://uni.zoom.us/j/636?pwd=abc.\r\n" +
                   "Chat (https://uni.zoom.us/launch/jc/636), see https://zoom.us/ too";
        Assert.Equal(
            ["https://uni.zoom.us/j/636?pwd=abc", "https://uni.zoom.us/launch/jc/636"],
            OutlookBacklinks.Urls("https://uni.zoom.us/j/636?pwd=abc", body));
    }

    [Fact]
    public void BuildPlacesSpansOnLabels()
    {
        var line = OutlookBacklinks.Build(
            [new("Zeta", "onenote:z"), new("Alpha", "onenote:a")],
            [new("Done task", "contextswitcher://task/d", Done: true), new("Open task", "contextswitcher://task/o")])!;

        Assert.Equal("⚓ OneNote: Alpha; Zeta · ContextSwitcher: Open task; Done task", line.Text);
        Assert.Equal(["Alpha", "Zeta", "Open task", "Done task"],
            line.Spans.Select(s => line.Text.Substring(s.Start, s.Length)));
        Assert.True(line.Spans[3].Done);
        Assert.Null(OutlookBacklinks.Build([], []));
        Assert.Equal("⚓ ContextSwitcher: T", OutlookBacklinks.Build([], [new("T", "u")])!.Text);
    }

    [Fact]
    public void TaskUrlEncodesSegments() =>
        Assert.Equal("contextswitcher://task/my%20group/fix%23npe", OutlookBacklinks.TaskUrl("my group/fix#npe"));

    [Fact]
    public void PlanMirrorsKeepsEqualAndReplacesChangedAndOrphaned()
    {
        var t = new DateTime(2026, 12, 3, 10, 30, 0);
        BacklinkItem Orig(string id, DateTime start) =>
            new("mirror", id, "S", "Sync", "https://z/j/1", "", "", start, start.AddHours(1), false, null);
        var line = OutlookBacklinks.Build([new("P", "onenote:p")], [])!;
        var same = new BacklinkMirror(Orig("A", t), line);
        var moved = new BacklinkMirror(Orig("B", t.AddDays(1)), line);
        BacklinkItem Existing(string id, BacklinkMirror m, DateTime start, string? key = null) =>
            new("existing-mirror", id, "S", m.Subject, m.Original.Location, "", line.Signature,
                start, start.AddHours(1), false, key ?? m.Key);

        var (deletes, creates) = OutlookBacklinks.PlanMirrors(
            [
                Existing("m1", same, t),                       // equal: stays
                Existing("m2", same, t),                       // duplicate: goes
                Existing("m3", moved, t, OutlookBacklinks.MirrorKey("B", t)), // original moved: goes
                Existing("m4", same, t, "GONE|2026-12-01T10:00"), // original gone: goes
            ],
            [same, moved]);

        Assert.Equal(["m2", "m3", "m4"], deletes);
        Assert.Equal([moved], creates);
    }
}
