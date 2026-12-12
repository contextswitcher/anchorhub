using System;
using System.Collections.Generic;

namespace AnchorHub.Core;

/// <summary>
/// Builds the text of an <see cref="OutlookAnchor"/>:
/// <c>anchor://outlook/message/&lt;EntryID&gt;?x-store=&lt;StoreID&gt;&amp;title=&lt;subject&gt;&amp;v=1</c>,
/// or for a folder <c>anchor://outlook/folder/&lt;EntryID&gt;?x-store=&lt;StoreID&gt;&amp;title=&lt;name&gt;&amp;v=1</c>.
/// </summary>
// The Outlook add-in (net48) compiles this file as a link, so the anchor it puts
// on the clipboard and the one ankd prints cannot drift apart: keep it free of
// APIs that .NET Framework 4.8 lacks (ranges, string.Join(char, …), records).
public static class OutlookAnchorUri
{
    public const string Prefix = "anchor://outlook/message/";
    public const string FolderPrefix = "anchor://outlook/folder/";

    public static string Build(string entryId, string? storeId, string? title) =>
        Build(Prefix, entryId, storeId, title);

    public static string BuildFolder(string entryId, string? storeId, string? name) =>
        Build(FolderPrefix, entryId, storeId, name);

    private static string Build(string prefix, string entryId, string? storeId, string? title)
    {
        var query = new List<string>();
        if (!string.IsNullOrEmpty(storeId)) query.Add("x-store=" + Uri.EscapeDataString(storeId));
        if (!string.IsNullOrEmpty(title))   query.Add("title="   + Uri.EscapeDataString(title));
        query.Add("v=1");
        return prefix + Uri.EscapeDataString(entryId) + "?" + string.Join("&", query);
    }
}
