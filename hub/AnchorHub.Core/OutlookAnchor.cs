using System.Web;

namespace AnchorHub.Core;

/// <summary>
/// A link to one Outlook item:
/// <c>anchor://outlook/message/&lt;EntryID&gt;?x-store=&lt;StoreID&gt;&amp;title=&lt;subject&gt;&amp;v=1</c>.
/// The EntryID survives moves between folders of the same store; the StoreID
/// lets Outlook resolve it without searching every open store. With
/// <see cref="IsFolder"/>, it names a mail folder instead:
/// <c>anchor://outlook/folder/&lt;EntryID&gt;?…</c>.
/// </summary>
// ponytail: EntryID breaks when a mail moves to another store (PST ↔ mailbox);
// add the Internet Message-ID as x-mid and a search fallback when that bites.
public sealed record OutlookAnchor(string EntryId, string? StoreId, string? Title, bool IsFolder = false)
{
    public string ToUri() => IsFolder
        ? OutlookAnchorUri.BuildFolder(EntryId, StoreId, Title)
        : OutlookAnchorUri.Build(EntryId, StoreId, Title);

    public static OutlookAnchor? TryParse(string uri)
    {
        var isFolder = uri.StartsWith(OutlookAnchorUri.FolderPrefix, StringComparison.OrdinalIgnoreCase);
        if (!isFolder && !uri.StartsWith(OutlookAnchorUri.Prefix, StringComparison.OrdinalIgnoreCase)) return null;
        var rest = uri[(isFolder ? OutlookAnchorUri.FolderPrefix : OutlookAnchorUri.Prefix).Length..];
        var q    = rest.IndexOf('?');
        var id   = Uri.UnescapeDataString(q < 0 ? rest : rest[..q]);
        if (id.Length == 0) return null;
        var query = HttpUtility.ParseQueryString(q < 0 ? "" : rest[(q + 1)..]);
        return new OutlookAnchor(id, query["x-store"], query["title"], isFolder);
    }
}
