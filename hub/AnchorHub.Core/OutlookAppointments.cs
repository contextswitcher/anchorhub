using System.Text.Json;
using System.Text.Json.Nodes;

namespace AnchorHub.Core;

/// <summary>An appointment to delete, with the start its user saw when confirming.</summary>
public sealed record AppointmentDeletion(string Link, OutlookAnchor Anchor, string Start);

/// <summary>
/// The requests and answers of <c>ankd outlook-appointments</c> and
/// <c>ankd outlook-appointments-delete</c>.
/// </summary>
// [impl->req~ank.outlook.appointments~1]
// [impl->req~ank.outlook.appointments-delete~1]
public static class OutlookAppointments
{
    /// <summary><c>{"links": ["anchor://outlook/message/…", …]}</c>.</summary>
    public static IReadOnlyList<(string Link, OutlookAnchor Anchor)> ParseLinks(string json) =>
        Array(json, "links").Select(n => Item(n as JsonValue)).ToList();

    /// <summary><c>{"appointments": [{"link": "anchor://…", "start": "yyyy-MM-ddTHH:mm"}, …]}</c>.</summary>
    public static IReadOnlyList<AppointmentDeletion> ParseDeletions(string json) =>
        Array(json, "appointments").Select(n =>
        {
            if (n is not JsonObject o) throw new FormatException("an appointment is not an object");
            var (link, anchor) = Item(o["link"] as JsonValue);
            if (o["start"] is not JsonValue v || !v.TryGetValue<string>(out var start) || start.Length == 0)
                throw new FormatException($"no start for {link}");
            return new AppointmentDeletion(link, anchor, start);
        }).ToList();

    /// <summary>Puts each link in front of the row the script answered for it.</summary>
    public static JsonArray Shape(IReadOnlyList<string> links, JsonArray rows)
    {
        if (rows.Count != links.Count) throw new InvalidOperationException("Outlook answered for a different number of links");
        return new JsonArray(links.Select((link, i) => (JsonNode)new JsonObject
        {
            ["link"] = link,
            ["state"] = (string?)rows[i]!["state"],
            ["reason"] = (string?)rows[i]!["reason"],
            ["subject"] = (string?)rows[i]!["subject"],
            ["start"] = (string?)rows[i]!["start"],
            ["end"] = (string?)rows[i]!["end"],
            ["allDay"] = (bool?)rows[i]!["allDay"] ?? false,
        }).ToArray());
    }

    private static (string, OutlookAnchor) Item(JsonValue? value)
    {
        if (value is null || !value.TryGetValue<string>(out var link)) throw new FormatException("a link is not a string");
        return OutlookAnchor.TryParse(link) is { IsFolder: false } anchor
            ? (link, anchor)
            : throw new FormatException($"not an anchor://outlook/message/... link: {link}");
    }

    private static JsonArray Array(string json, string key)
    {
        try
        {
            return JsonNode.Parse(json) is JsonObject o && o[key] is JsonArray a
                ? a : throw new FormatException($"no array \"{key}\"");
        }
        catch (JsonException e) { throw new FormatException(e.Message); }
    }
}
