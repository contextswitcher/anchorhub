using System.Text.Json.Nodes;
using AnchorHub.Core;

namespace AnchorHub.Core.Tests;

// [utest->req~ank.outlook.appointments~1]
// [utest->req~ank.outlook.appointments-delete~1]
public class OutlookAppointmentsTests
{
    private const string Link = "anchor://outlook/message/00AB?x-store=00CD&title=Blocker&v=1";

    [Fact]
    public void Requests_AreParsed()
    {
        Assert.Equal((Link, new OutlookAnchor("00AB", "00CD", "Blocker")),
            Assert.Single(OutlookAppointments.ParseLinks($$"""{"links":["{{Link}}"]}""")));
        Assert.Equal(new AppointmentDeletion(Link, new OutlookAnchor("00AB", "00CD", "Blocker"), "2027-01-05T10:00"),
            Assert.Single(OutlookAppointments.ParseDeletions(
                $$"""{"appointments":[{"link":"{{Link}}","start":"2027-01-05T10:00"}]}""")));
    }

    // One bad entry refuses the whole request, before Outlook is asked.
    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("""{"appointments":["anchor://outlook/message/00AB"]}""")]
    [InlineData("""{"appointments":[{"link":"anchor://outlook/message/00AB"}]}""")]
    [InlineData("""{"appointments":[{"link":"anchor://outlook/folder/00AB","start":"2027-01-05T10:00"}]}""")]
    [InlineData("""{"appointments":[{"link":"https://example.org","start":"2027-01-05T10:00"}]}""")]
    public void InvalidDeletions_AreRefused(string json) =>
        Assert.Throws<FormatException>(() => OutlookAppointments.ParseDeletions(json));

    [Fact]
    public void Shape_PairsLinksAndRows()
    {
        var rows = JsonNode.Parse("""[{"state":"deletable","reason":"","subject":"B","start":"s","end":"e","allDay":true}]""")!.AsArray();
        var row = Assert.Single(OutlookAppointments.Shape([Link], rows))!;
        Assert.Equal(Link, (string?)row["link"]);
        Assert.Equal("deletable", (string?)row["state"]);
        Assert.True((bool)row["allDay"]!);
        Assert.Throws<InvalidOperationException>(() => OutlookAppointments.Shape([], rows));
    }
}
