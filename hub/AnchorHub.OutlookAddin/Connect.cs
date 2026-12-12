using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using AnchorHub.Core;

namespace AnchorHub.OutlookAddin;

/// <summary>
/// Adds <i>Copy Link</i> to the context menu of a mail in Outlook's item list
/// and of a folder in the folder pane: it puts the item's
/// <c>anchor://outlook/message/…</c> (or the folder's <c>anchor://outlook/folder/…</c>) link on the clipboard,
/// the same link <c>ankd outlook-capture</c> prints, for ContextSwitcher tasks
/// and koppter notes. Clicking the link later runs <c>ankd outlook-open</c>
/// through the <c>anchor:</c> URL scheme the installer registers.
/// </summary>
// [impl->req~ank.outlook.copy-link~2]
[ComVisible(true)]
[Guid("2B286A86-C23A-4457-93F2-7D15D478FC0D")]
[ProgId("AnchorHub.OutlookAddin")]
[ClassInterface(ClassInterfaceType.AutoDispatch)]
public sealed class Connect : IDTExtensibility2, IRibbonExtensibility
{
    // Outlook asks for the context menus together with the explorer's ribbon.
    private const string ExplorerRibbon = "Microsoft.Outlook.Explorer";

    private const string CustomUi = """
        <customUI xmlns="http://schemas.microsoft.com/office/2009/07/customui">
          <contextMenus>
            <contextMenu idMso="ContextMenuMailItem">
              <button id="AnchorHubCopyLink" label="Copy Link" imageMso="HyperlinkInsert"
                      insertAfterMso="Copy" onAction="OnCopyLink"
                      screentip="Copy a link to this item for ContextSwitcher or koppter" />
            </contextMenu>
            <contextMenu idMso="ContextMenuFolder">
              <button id="AnchorHubCopyFolderLink" label="Copy Link" imageMso="HyperlinkInsert"
                      onAction="OnCopyFolderLink"
                      screentip="Copy a link to this folder for ContextSwitcher or koppter" />
            </contextMenu>
          </contextMenus>
        </customUI>
        """;

    public void OnConnection(object application, int connectMode, object addInInst, ref Array custom) { }
    public void OnDisconnection(int removeMode, ref Array custom) { }
    public void OnAddInsUpdate(ref Array custom) { }
    public void OnStartupComplete(ref Array custom) { }
    public void OnBeginShutdown(ref Array custom) { }

    public string GetCustomUI(string ribbonId) => ribbonId == ExplorerRibbon ? CustomUi : "";

    /// <summary>Ribbon callback for a folder: the context is the folder itself.</summary>
    // [impl->req~ank.outlook.copy-link~2]
    public void OnCopyFolderLink(object control)
    {
        object? folder = null;
        try
        {
            folder = ((dynamic)control).Context;
            dynamic f = folder!;
            string entryId = f.EntryID;
            string? storeId = null, name = null;
            try { storeId = f.StoreID; } catch (Exception) { }
            try { name = f.Name; } catch (Exception) { }
            Clipboard.SetText(OutlookAnchorUri.BuildFolder(entryId, storeId, name));
        }
        catch (Exception e)
        {
            MessageBox.Show("Could not copy the link: " + e.Message, "AnchorHub");
        }
        finally
        {
            if (folder != null && Marshal.IsComObject(folder)) Marshal.ReleaseComObject(folder);
        }
    }

    /// <summary>Ribbon callback; Office finds it by name through IDispatch.</summary>
    public void OnCopyLink(object control)
    {
        object? selection = null, item = null;
        try
        {
            selection = ((dynamic)control).Context;
            dynamic sel = selection!;
            if (sel.Count < 1) return;
            item = sel.Item(1);
            dynamic it = item!;
            string entryId = it.EntryID;
            if (string.IsNullOrEmpty(entryId))
            {
                MessageBox.Show("The item is not saved yet, so it has no link.", "AnchorHub");
                return;
            }
            string? storeId = null, subject = null;
            try { storeId = it.Parent.StoreID; } catch (Exception) { }
            try { subject = it.Subject; } catch (Exception) { }
            Clipboard.SetText(OutlookAnchorUri.Build(entryId, storeId, subject));
        }
        catch (Exception e)
        {
            MessageBox.Show("Could not copy the link: " + e.Message, "AnchorHub");
        }
        finally
        {
            if (item != null && Marshal.IsComObject(item)) Marshal.ReleaseComObject(item);
            if (selection != null && Marshal.IsComObject(selection)) Marshal.ReleaseComObject(selection);
        }
    }
}
