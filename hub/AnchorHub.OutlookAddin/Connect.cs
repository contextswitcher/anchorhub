using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Xml.Linq;
using AnchorHub.Core;

namespace AnchorHub.OutlookAddin;

/// <summary>
/// Adds <i>Copy Link</i> to the context menu of a mail or appointment in Outlook's item list or calendar
/// and of a folder in the folder pane: it puts the item's
/// <c>anchor://outlook/message/…</c> (or the folder's <c>anchor://outlook/folder/…</c>) link on the clipboard,
/// the same link <c>ankd outlook-capture</c> prints, for ContextSwitcher tasks
/// and koppter notes. Clicking the link later runs <c>ankd outlook-open</c>
/// through the <c>anchor:</c> URL scheme the installer registers.
/// Below the folder's <i>Copy Link</i>, an entry names the ContextSwitcher task
/// or category that holds the folder's link, or says <i>No context</i>.
/// </summary>
// [impl->req~ank.outlook.folder-context~1]
// [impl->req~ank.outlook.copy-link~3]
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
            <contextMenu idMso="ContextMenuCalendarItem">
              <button id="AnchorHubCopyAppointmentLink" label="Copy Link" imageMso="HyperlinkInsert"
                      onAction="OnCopyLink"
                      screentip="Copy a link to each selected appointment for ContextSwitcher or koppter" />
            </contextMenu>
            <contextMenu idMso="ContextMenuFolder">
              <button id="AnchorHubCopyFolderLink" label="Copy Link" imageMso="HyperlinkInsert"
                      onAction="OnCopyFolderLink"
                      screentip="Copy a link to this folder for ContextSwitcher or koppter" />
              <button id="AnchorHubFolderContext" getLabel="GetContextLabel"
                      getVisible="IsOneContextOrNone" getEnabled="HasContext" onAction="OnOpenContext" />
              <dynamicMenu id="AnchorHubFolderContexts" getLabel="GetContextLabel"
                      getVisible="AreSeveralContexts" getContent="GetContexts" />
            </contextMenu>
          </contextMenus>
        </customUI>
        """;

    private static readonly XNamespace RibbonXml = "http://schemas.microsoft.com/office/2009/07/customui";

    private readonly OutlookContexts _contexts = new OutlookContexts(ContextSwitcherPaths.ResolveTasksDirectory);

    private object? _application;
    private FolderMarks? _marks;

    public void OnConnection(object application, int connectMode, object addInInst, ref Array custom)
    {
        _application = application;
        // Switched on in a running Outlook (ext_cm_AfterStartup): no OnStartupComplete follows.
        if (connectMode == 0) StartMarks();
    }

    // Its first scan reads every task file in the background, so the first
    // right-click does not wait for that either.
    private void StartMarks()
    {
        if (_marks != null || _application == null) return;
        try { _marks = new FolderMarks(((dynamic)_application).Session, _contexts, ContextSwitcherPaths.ResolveTasksDirectory()); }
        catch (Exception) { } // the menu entries work without the icons
    }

    private void StopMarks()
    {
        _marks?.Dispose();
        _marks = null;
        _application = null;
    }

    public void OnDisconnection(int removeMode, ref Array custom) => StopMarks();
    public void OnAddInsUpdate(ref Array custom) { }
    public void OnStartupComplete(ref Array custom) => StartMarks();
    public void OnBeginShutdown(ref Array custom) => StopMarks();

    public string GetCustomUI(string ribbonId) => ribbonId == ExplorerRibbon ? CustomUi : "";

    /// <summary>Ribbon callback for a folder: the context is the folder itself.</summary>
    // [impl->req~ank.outlook.copy-link~3]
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

    public string GetContextLabel(object control)
    {
        var found = ContextsOf(control);
        return found.Count switch
        {
            0 => "No context",
            1 => "Context: " + Escape(found[0].Label),
            _ => found.Count + " contexts",
        };
    }

    public bool HasContext(object control) => ContextsOf(control).Count > 0;

    public bool IsOneContextOrNone(object control) => ContextsOf(control).Count < 2;

    public bool AreSeveralContexts(object control) => ContextsOf(control).Count > 1;

    /// <summary>The submenu of a folder several tasks or categories hold.</summary>
    public string GetContexts(object control) =>
        new XElement(RibbonXml + "menu", ContextsOf(control).Select((context, i) =>
            new XElement(RibbonXml + "button",
                new XAttribute("id", "AnchorHubContext" + i),
                new XAttribute("label", Escape(context.Label)),
                new XAttribute("tag", context.Url),
                new XAttribute("onAction", nameof(OnOpenTaggedContext))))).ToString();

    public void OnOpenContext(object control)
    {
        var found = ContextsOf(control);
        if (found.Count > 0) Open(found[0].Url);
    }

    public void OnOpenTaggedContext(object control) => Open((string)((dynamic)control).Tag);

    private static void Open(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose(); }
        catch (Exception e) { MessageBox.Show("Could not open ContextSwitcher: " + e.Message, "AnchorHub"); }
    }

    // A label's & marks the access key.
    private static string Escape(string label) => label.Replace("&", "&&");

    // An exception in a callback would let Outlook drop the entry or the add-in.
    private IReadOnlyList<OutlookContext> ContextsOf(object control)
    {
        object? folder = null;
        try
        {
            folder = ((dynamic)control).Context;
            string entryId = ((dynamic)folder!).EntryID;
            return _contexts.Find(entryId);
        }
        catch (Exception)
        {
            return Array.Empty<OutlookContext>();
        }
        finally
        {
            if (folder != null && Marshal.IsComObject(folder)) Marshal.ReleaseComObject(folder);
        }
    }

    /// <summary>Ribbon callback; Office finds it by name through IDispatch.</summary>
    public void OnCopyLink(object control)
    {
        object? selection = null;
        try
        {
            selection = ((dynamic)control).Context;
            dynamic sel = selection!;
            var links = new List<string>();
            for (int i = 1; i <= (int)sel.Count; i++)
            {
                var link = LinkOf((object)sel.Item(i));
                // Several dates of a series have the same EntryID.
                if (link != null && !links.Contains(link)) links.Add(link);
            }
            if (links.Count > 0) Clipboard.SetText(string.Join("\r\n", links));
            else MessageBox.Show("The item is not saved yet, so it has no link.", "AnchorHub");
        }
        catch (Exception e)
        {
            MessageBox.Show("Could not copy the link: " + e.Message, "AnchorHub");
        }
        finally
        {
            if (selection != null && Marshal.IsComObject(selection)) Marshal.ReleaseComObject(selection);
        }
    }

    // Null for an item not saved yet.
    private static string? LinkOf(object item)
    {
        try
        {
            dynamic it = item;
            string entryId = it.EntryID;
            if (string.IsNullOrEmpty(entryId)) return null;
            string? storeId = null, subject = null;
            try { storeId = it.Parent.StoreID; } catch (Exception) { }
            try { subject = it.Subject; } catch (Exception) { }
            return OutlookAnchorUri.Build(entryId, storeId, subject);
        }
        finally
        {
            if (Marshal.IsComObject(item)) Marshal.ReleaseComObject(item);
        }
    }
}
