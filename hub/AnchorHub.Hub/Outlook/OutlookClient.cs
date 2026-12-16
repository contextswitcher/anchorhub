using System.Diagnostics;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AnchorHub.Core;

namespace AnchorHub.Hub.Outlook;

// Classic Outlook over COM, through a one-shot powershell.exe per call — the
// same Click-to-Run type-library workaround as OneNoteClient. Script and request
// go to stdin as one Base64 line each, as either would run into the 32k limit of
// the command line, which only holds a constant loader. The request is only
// parsed as JSON, so its content can never become code.
[SupportedOSPlatform("windows")]
internal static class OutlookClient
{
    private const string PsScript = """
        $ErrorActionPreference = 'Stop'
        $ProgressPreference = 'SilentlyContinue'
        function Out($p, $s) { Write-Output ($p + [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($s))) }
        function Running {
            try { [Runtime.InteropServices.Marshal]::GetActiveObject('Outlook.Application') }
            catch { throw 'Outlook is not running.' }
        }
        # Without a StoreID, the default store is tried first, then every other open store.
        function Resolve($ol, $entryId, $storeId) {
            if ($storeId) { return $ol.Session.GetItemFromID($entryId, $storeId) }
            try { return $ol.Session.GetItemFromID($entryId) } catch {}
            foreach ($store in $ol.Session.Stores) {
                try { return $ol.Session.GetItemFromID($entryId, $store.StoreID) } catch {}
            }
            throw 'No item with this EntryID in any open store.'
        }
        # Like Resolve, for a folder.
        function ResolveFolder($ol, $entryId, $storeId) {
            if ($storeId) { return $ol.Session.GetFolderFromID($entryId, $storeId) }
            try { return $ol.Session.GetFolderFromID($entryId) } catch {}
            foreach ($store in $ol.Session.Stores) {
                try { return $ol.Session.GetFolderFromID($entryId, $store.StoreID) } catch {}
            }
            throw 'No folder with this EntryID in any open store.'
        }
        # The default calendar (olFolderCalendar) of the default store, or of the one store with this display name.
        function Calendar($ol, $name) {
            if (-not $name) { return $ol.Session.GetDefaultFolder(9) }
            $found = @()
            foreach ($store in $ol.Session.Stores) { if ([string]::Equals([string]$store.DisplayName, [string]$name)) { $found += $store } }
            if ($found.Count -eq 0) { throw "No store has the display name '$name'." }
            if ($found.Count -gt 1) { throw "More than one store has the display name '$name'." }
            return $found[0].GetDefaultFolder(9)
        }
        # Same predicate as KoppterBlocks.IsOwn in AnchorHub.Core; checked again here right before a Delete().
        function HasKoppterCategory($c) {
            if (-not $c) { return $false }
            foreach ($p in ([string]$c -split '[,;]')) { if ($p.Trim() -ieq 'koppter') { return $true } }
            return $false
        }
        function BlockId($it) {
            try { $p = $it.UserProperties.Find('KoppterBlockId'); if ($null -ne $p) { return [string]$p.Value } } catch {}
            return $null
        }
        function IsOwn($it) {
            if ($it.Class -ne 26) { return $false }                                    # olAppointment
            if ([string]::IsNullOrWhiteSpace((BlockId $it))) { return $false }
            if (-not (HasKoppterCategory $it.Categories)) { return $false }
            if ($it.IsRecurring) { return $false }
            return ($it.MeetingStatus -eq 0)                                            # olNonMeeting
        }
        # Why a linked item must not be deleted, or '' when it may be: only plain, single
        # appointments of the user. Deleting a meeting concerns its attendees, and the
        # link to one date of a series names the whole series.
        function WhyKeep($it) {
            if ($it.Class -ne 26) { return 'not an appointment' }
            if ($it.IsRecurring) { return 'a recurring series' }
            if ($it.MeetingStatus -ne 0) { return 'a meeting with others' }
            if (IsOwn $it) { return 'a block of koppter' }
            return ''
        }
        # The item of a link; $null when it is gone or already in Deleted Items.
        function Appointment($ol, $l) {
            try { $it = Resolve $ol $l.entryId $l.storeId } catch { return $null }
            try { if ($it.Parent.EntryID -eq $it.Parent.Store.GetDefaultFolder(3).EntryID) { return $null } } catch {}
            return $it
        }
        function Fmt($d) { $d.ToString('yyyy-MM-ddTHH:mm', [Globalization.CultureInfo]::InvariantCulture) }
        function HasCategory($c, $name) {
            if (-not $c) { return $false }
            foreach ($p in ([string]$c -split '[,;]')) { if ($p.Trim() -ieq $name) { return $true } }
            return $false
        }
        function Prop($it, $name) {
            try { $p = $it.UserProperties.Find($name); if ($null -ne $p) { return [string]$p.Value } } catch {}
            return ''
        }
        function IsMirror($it) { ($it.Class -eq 26) -and (HasCategory $it.Categories 'AnchorHub') -and (Prop $it 'AnchorHubMirrorOf') -and -not $it.IsRecurring }
        function OpenInWindow($ol, $entryId) {
            foreach ($i in $ol.Inspectors) { try { if ($i.CurrentItem.EntryID -eq $entryId) { return $true } } catch {} }
            return $false
        }
        # Replaces the marked first paragraph with the new line (or removes it), through
        # Outlook's Word editor so that the formatting of the body stays. Hyperlinks are
        # added from the last to the first, as each turns its text into a field.
        function WriteLine($it, $marker, $old, $w) {
            $insp = $it.GetInspector
            try {
                $doc = $insp.WordEditor
                if ($null -eq $doc) { throw 'Outlook gave no Word editor for the item.' }
                if ($old) {
                    $first = $doc.Paragraphs.Item(1).Range
                    if (([string]$first.Text).StartsWith($marker)) { [void]$first.Delete() }
                }
                if ($w.text) {
                    $doc.Range(0, 0).InsertBefore($w.text + "`r")
                    $spans = @($w.spans)
                    for ($k = $spans.Count - 1; $k -ge 0; $k--) {
                        $s = $spans[$k]
                        $r = $doc.Range($s.start, $s.start + $s.length)
                        if ($s.done) { $r.Font.StrikeThrough = $true }
                        [void]$doc.Hyperlinks.Add($r, $s.address, $s.subAddress)
                    }
                }
                $p = $it.UserProperties.Find('AnchorHubBacklinks')
                if ($w.text) {
                    if ($null -eq $p) { $p = $it.UserProperties.Add('AnchorHubBacklinks', 1, $false) }   # olText, no folder field
                    $p.Value = $w.signature
                } elseif ($null -ne $p) { $p.Delete() }
                # Only closing the inspector with olSave commits the Word editor's changes:
                # Save() followed by olDiscard keeps the property but loses the line.
                $id = $it.EntryID
                $insp.Close(0)                                                                   # olSave
                $insp = $null
                $saved = $ol.Session.GetItemFromID($id, $it.Parent.StoreID)
                if ($w.text -and -not ([string]$saved.Body).StartsWith($marker)) {
                    $p = $saved.UserProperties.Find('AnchorHubBacklinks')
                    if ($null -ne $p) { $p.Delete(); $saved.Save() }                             # so the next run retries
                    throw 'Outlook did not keep the line.'
                }
            } finally { if ($null -ne $insp) { try { $insp.Close(1) } catch {} } }               # olDiscard after an error
        }
        function BacklinkRow($list, $seen, $it, $storeId) {
            if ($it.Class -ne 26 -or (IsOwn $it)) { return }
            $row = [ordered]@{
                mode = ''; entryId = ''; storeId = $storeId; subject = [string]$it.Subject; location = [string]$it.Location
                body = ''; signature = ''; start = (Fmt $it.Start); end = (Fmt $it.End); allDay = [bool]$it.AllDayEvent; mirrorOf = $null
            }
            if (IsMirror $it) {
                $row.mode = 'existing-mirror'; $row.entryId = $it.EntryID
                $row.signature = Prop $it 'AnchorHubBacklinks'; $row.mirrorOf = Prop $it 'AnchorHubMirrorOf'
                [void]$list.Add($row); return
            }
            $status = [int]$it.MeetingStatus
            if ($status -eq 5 -or $status -eq 7) { return }                                     # canceled
            $master = if ($it.IsRecurring) { $it.GetRecurrencePattern().Parent } else { $it }
            $row.entryId = $master.EntryID
            if ($status -eq 1) {                                                                 # olMeeting: the user organizes it
                $row.mode = 'mirror'; $row.body = [string]$it.Body
            } else {
                if ($seen.ContainsKey($master.EntryID)) { return }
                $seen[$master.EntryID] = $true
                $row.mode = 'body'; $row.subject = [string]$master.Subject; $row.location = [string]$master.Location
                $row.body = [string]$master.Body; $row.signature = Prop $master 'AnchorHubBacklinks'
            }
            [void]$list.Add($row)
        }
        function ParseTime($s) { [DateTime]::ParseExact($s, 'yyyy-MM-ddTHH:mm', [Globalization.CultureInfo]::InvariantCulture) }
        function Row($it) {
            [ordered]@{
                entryId       = $it.EntryID
                blockId       = (BlockId $it)
                categories    = $it.Categories
                isRecurring   = [bool]$it.IsRecurring
                meetingStatus = [int]$it.MeetingStatus
                start         = (Fmt $it.Start)
                end           = (Fmt $it.End)
                subject       = $it.Subject
                allDay        = [bool]$it.AllDayEvent
                busyStatus    = [int]$it.BusyStatus
            }
        }
        function Listed($list, $it, $onlyMarked) {
            try {
                if ($it.Class -eq 26 -and (-not $onlyMarked -or (HasKoppterCategory $it.Categories))) { [void]$list.Add((Row $it)) }
            } catch {}
        }
        try {
            $req = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String([Console]::In.ReadLine())) | ConvertFrom-Json
            if ($req.action -eq 'capture') {
                $ol = Running
                $win = $ol.ActiveWindow()
                $item = $null
                if ($win -and $win.Class -eq 35) { $item = $win.CurrentItem }                 # olInspector
                if (-not $item) {
                    $exp = $ol.ActiveExplorer()
                    if ($exp -and $exp.Selection.Count -gt 0) { $item = $exp.Selection.Item(1) }
                }
                if (-not $item) { throw 'No Outlook item is selected or open.' }
                if (-not $item.EntryID) { throw 'The item is not saved yet (no EntryID).' }
                $sender = $null; $received = $null
                try { $sender = $item.SenderName } catch {}
                try { $received = $item.ReceivedTime.ToString('o') } catch {}
                Out 'ok:' (@{
                    entryId  = $item.EntryID
                    storeId  = $item.Parent.StoreID
                    subject  = $item.Subject
                    sender   = $sender
                    received = $received
                } | ConvertTo-Json -Compress)
            } elseif ($req.action -eq 'open') {
                try { $ol = [Runtime.InteropServices.Marshal]::GetActiveObject('Outlook.Application') }
                catch { $ol = New-Object -ComObject 'Outlook.Application' }
                if ($req.folder) {
                    # Shows the folder in the main window, or in a new one when none is open.
                    $f = ResolveFolder $ol $req.entryId $req.storeId
                    $exp = $ol.ActiveExplorer()
                    if ($exp) { $exp.CurrentFolder = $f; $exp.Activate() } else { $f.Display() }
                } else {
                    $item = Resolve $ol $req.entryId $req.storeId
                    $item.Display()
                    $item.GetInspector.Activate()
                }
                Out 'ok:' ''
            } elseif ($req.action -eq 'complete') {
                $ol = Running
                $item = Resolve $ol $req.entryId $req.storeId
                if ($item.Class -eq 48) { $item.MarkComplete() }                      # olTask
                elseif ($item.IsMarkedAsTask) { $item.FlagStatus = 1 }                  # olFlagComplete
                else { throw 'The item is neither a task nor flagged.' }
                $item.Save()
                Out 'ok:' ''
            } elseif ($req.action -eq 'todos') {
                $ol = Running
                $list = New-Object System.Collections.ArrayList
                foreach ($store in $ol.Session.Stores) {
                    try { $folder = $store.GetDefaultFolder(28) } catch { continue }   # olFolderToDo
                    if (-not $folder) { continue }
                    $storeId = $store.StoreID; $storeName = $store.DisplayName
                    foreach ($it in $folder.Items) {
                        try {
                            $cls = $it.Class
                            $due = $null; $start = $null; $received = $null; $sender = $null
                            if ($cls -eq 48) {                                              # olTask
                                if ($it.Complete) { continue }
                                $kind = 'task'; $due = $it.DueDate; $start = $it.StartDate
                            } else {
                                if ($it.FlagStatus -eq 1) { continue }                      # olFlagComplete
                                $kind = if ($cls -eq 43) { 'mail' } else { 'other' }        # olMail
                                $due = $it.TaskDueDate; $start = $it.TaskStartDate
                                try { $received = $it.ReceivedTime.ToString('o') } catch {}
                                try { $sender = $it.SenderName } catch {}
                            }
                            [void]$list.Add([ordered]@{
                                entryId  = $it.EntryID
                                storeId  = $storeId
                                store    = $storeName
                                kind     = $kind
                                subject  = $it.Subject
                                due      = if ($due)   { $due.ToString('yyyy-MM-dd') }   else { $null }
                                start    = if ($start) { $start.ToString('yyyy-MM-dd') } else { $null }
                                received = $received
                                sender   = $sender
                            })
                        } catch {}
                    }
                }
                Out 'ok:' (ConvertTo-Json -InputObject @($list) -Compress -Depth 3)
            } elseif ($req.action -eq 'calendar-list') {
                $ol = Running
                $folder = Calendar $ol $req.calendar
                $list = New-Object System.Collections.ArrayList
                $items = $folder.Items
                if ($req.from) {
                    $items.Sort('[Start]')
                    $items.IncludeRecurrences = [bool]$req.recurrences
                    # Restrict takes dates in the user's locale; the window is widened by a
                    # day so that C# applies the exact window.
                    $from = (ParseTime $req.from).AddDays(-1).ToString('g')
                    $to   = (ParseTime $req.to).AddDays(1).ToString('g')
                    $r = $items.Restrict("[Start] < '$to' AND [End] > '$from'")
                    # With recurrences, Count is unreliable; GetFirst/GetNext is the documented way.
                    $it = $r.GetFirst()
                    while ($null -ne $it) { Listed $list $it $req.onlyMarked; $it = $r.GetNext() }
                } else {
                    foreach ($it in $items) { Listed $list $it $req.onlyMarked }
                }
                if ($req.colors) {
                    $cats = New-Object System.Collections.ArrayList
                    foreach ($c in $ol.Session.Categories) {
                        try { [void]$cats.Add([ordered]@{ name = [string]$c.Name; color = [int]$c.Color }) } catch {}
                    }
                    Out 'ok:' (ConvertTo-Json -Compress -Depth 4 -InputObject ([ordered]@{ items = @($list); colors = @($cats) }))
                } else {
                    Out 'ok:' (ConvertTo-Json -InputObject @($list) -Compress -Depth 3)
                }
            } elseif ($req.action -eq 'calendar-apply') {
                $ol = Running
                $folder = Calendar $ol $req.calendar
                $folderId = $folder.EntryID; $storeId = $folder.StoreID
                $deleted = New-Object System.Collections.ArrayList
                $errors = New-Object System.Collections.ArrayList
                $skipped = 0; $created = 0
                foreach ($id in $req.deletes) {
                    $it = $null
                    try { $it = $ol.Session.GetItemFromID($id, $storeId) } catch {}
                    try {
                        if ($null -eq $it -or -not (IsOwn $it) -or $it.Parent.EntryID -ne $folderId) { $skipped++; continue }
                        $row = [ordered]@{ entryId = $it.EntryID; start = (Fmt $it.Start); subject = $it.Subject }
                        $it.Delete()
                        [void]$deleted.Add($row)
                    } catch { [void]$errors.Add("delete ${id}: " + $_.ToString()) }
                }
                foreach ($b in $req.creates) {
                    try {
                        $a = $folder.Items.Add(1)                                          # olAppointmentItem
                        $a.Subject = $b.subject
                        $a.Start = ParseTime $b.start
                        $a.End = ParseTime $b.end
                        $a.Body = $b.body
                        $a.BusyStatus = 1                                                  # olTentative
                        $a.Sensitivity = 2                                                 # olPrivate
                        $a.ReminderSet = $false
                        $a.Categories = 'koppter'
                        $p = $a.UserProperties.Add('KoppterBlockId', 1, $false)            # olText, no folder field
                        $p.Value = $b.id
                        $a.Save()
                        $created++
                    } catch { [void]$errors.Add("create $($b.id): " + $_.ToString()) }
                }
                Out 'ok:' (ConvertTo-Json -Compress -Depth 3 -InputObject ([ordered]@{
                    deleted = @($deleted); skipped = $skipped; created = $created; errors = @($errors)
                }))
            } elseif ($req.action -eq 'item-read') {
                $ol = Running
                $it = Resolve $ol $req.entryId $req.storeId
                $isAppt = ($it.Class -eq 26)                                           # olAppointment
                Out 'ok:' (ConvertTo-Json -Compress -InputObject ([ordered]@{
                    class         = [int]$it.Class
                    entryId       = $it.EntryID
                    storeId       = $it.Parent.StoreID
                    categories    = [string]$it.Categories
                    blockId       = if ($isAppt) { BlockId $it } else { $null }
                    isRecurring   = if ($isAppt) { [bool]$it.IsRecurring } else { $false }
                    meetingStatus = if ($isAppt) { [int]$it.MeetingStatus } else { 0 }
                    separator     = [Globalization.CultureInfo]::CurrentCulture.TextInfo.ListSeparator
                }))
            } elseif ($req.action -eq 'appointments-read') {
                $ol = Running
                $list = New-Object System.Collections.ArrayList
                foreach ($l in $req.links) {
                    $row = [ordered]@{ state = 'gone'; reason = ''; subject = ''; start = ''; end = ''; allDay = $false }
                    $it = Appointment $ol $l
                    if ($null -ne $it) {
                        $row.subject = [string]$it.Subject
                        $row.reason = WhyKeep $it
                        $row.state = if ($it.Class -ne 26) { 'other' } elseif ($row.reason) { 'protected' } else { 'deletable' }
                        if ($it.Class -eq 26) { $row.start = Fmt $it.Start; $row.end = Fmt $it.End; $row.allDay = [bool]$it.AllDayEvent }
                    }
                    [void]$list.Add($row)
                }
                Out 'ok:' (ConvertTo-Json -InputObject @($list) -Compress -Depth 3)
            } elseif ($req.action -eq 'appointments-delete') {
                $ol = Running
                $deleted = New-Object System.Collections.ArrayList
                $failed = New-Object System.Collections.ArrayList
                foreach ($l in $req.links) {
                    try {
                        # Re-read and re-check right before the deletion.
                        $it = Appointment $ol $l
                        if ($null -eq $it) { throw 'not found in Outlook' }
                        $why = WhyKeep $it
                        if ($why) { throw $why }
                        if ((Fmt $it.Start) -cne [string]$l.start) { throw 'moved to another time meanwhile' }
                        $row = [ordered]@{ entryId = $it.EntryID; start = (Fmt $it.Start); subject = [string]$it.Subject }
                        $it.Delete()
                        [void]$deleted.Add($row)
                    } catch { [void]$failed.Add([ordered]@{ link = $l.link; error = $_.Exception.Message }) }
                }
                Out 'ok:' (ConvertTo-Json -Compress -Depth 3 -InputObject ([ordered]@{ deleted = @($deleted); failed = @($failed) }))
            } elseif ($req.action -eq 'categories-set') {
                # Re-read and re-check right before the change; only Categories is written.
                $ol = Running
                $it = $ol.Session.GetItemFromID($req.entryId, $req.storeId)
                if ($it.Class -ne 26) { throw 'The item is not an appointment.' }
                if (IsOwn $it) { throw 'The item is one of koppter''s own blocks.' }
                if ([string]$it.Categories -cne [string]$req.expected) { throw 'The categories of the item changed meanwhile.' }
                $it.Categories = [string]$req.categories
                $it.Save()
                Out 'ok:' ''
            } elseif ($req.action -eq 'backlinks-list') {
                $ol = Running
                $folder = Calendar $ol $req.calendar
                $list = New-Object System.Collections.ArrayList
                $seen = @{}
                $items = $folder.Items
                $items.Sort('[Start]')
                $items.IncludeRecurrences = $true
                $from = (ParseTime $req.from).ToString('g')
                $to   = (ParseTime $req.to).ToString('g')
                $r = $items.Restrict("[Start] < '$to' AND [End] > '$from'")
                $it = $r.GetFirst()
                while ($null -ne $it) { try { BacklinkRow $list $seen $it $folder.StoreID } catch {}; $it = $r.GetNext() }
                Out 'ok:' (ConvertTo-Json -InputObject @($list) -Compress -Depth 3)
            } elseif ($req.action -eq 'backlinks-apply') {
                $ol = Running
                $folder = Calendar $ol $req.calendar
                $storeId = $folder.StoreID
                $errors = New-Object System.Collections.ArrayList
                $deleted = New-Object System.Collections.ArrayList
                $written = 0; $created = 0
                foreach ($w in $req.writes) {
                    try {
                        # Re-read and re-check right before the change: never a meeting the
                        # user organizes (its body goes to the attendees with the next update).
                        $it = $ol.Session.GetItemFromID($w.entryId, $storeId)
                        if ($it.Class -ne 26) { throw 'not an appointment' }
                        if (IsOwn $it) { throw 'one of koppter''s own blocks' }
                        if ([int]$it.MeetingStatus -eq 1) { throw 'a meeting you organize' }
                        $old = Prop $it 'AnchorHubBacklinks'
                        if ($old -cne [string]$w.expected) { throw 'its links changed meanwhile' }
                        if (OpenInWindow $ol $it.EntryID) { throw 'open in a window' }
                        WriteLine $it $req.marker $old $w
                        $written++
                    } catch { [void]$errors.Add([ordered]@{ subject = [string]$w.subject; error = $_.ToString() }) }
                }
                foreach ($id in $req.deletes) {
                    try {
                        $it = $ol.Session.GetItemFromID($id, $storeId)
                        if (-not (IsMirror $it)) { throw 'not one of AnchorHub''s mirrors' }
                        $row = [ordered]@{ entryId = $it.EntryID; start = (Fmt $it.Start); subject = [string]$it.Subject }
                        $it.Delete()
                        [void]$deleted.Add($row)
                    } catch { [void]$errors.Add([ordered]@{ subject = "mirror $id"; error = $_.ToString() }) }
                }
                foreach ($c in $req.creates) {
                    try {
                        $a = $folder.Items.Add(1)                                                # olAppointmentItem
                        $a.Subject = $c.subject
                        $a.AllDayEvent = [bool]$c.allDay
                        $a.Start = ParseTime $c.start
                        $a.End = ParseTime $c.end
                        $a.Location = $c.location
                        $a.BusyStatus = 0                                                        # olFree
                        $a.Sensitivity = 2                                                       # olPrivate
                        $a.ReminderSet = $false
                        $a.Categories = 'AnchorHub'
                        $p = $a.UserProperties.Add('AnchorHubMirrorOf', 1, $false)
                        $p.Value = $c.key
                        $a.Save()
                        WriteLine $a $req.marker '' $c
                        $created++
                    } catch { [void]$errors.Add([ordered]@{ subject = [string]$c.subject; error = $_.ToString() }) }
                }
                Out 'ok:' (ConvertTo-Json -Compress -Depth 3 -InputObject ([ordered]@{
                    written = $written; created = $created; deleted = @($deleted); errors = @($errors)
                }))
            } else { throw 'unknown action' }
        } catch { Out 'err:' $_.ToString() }
        """;

    /// <summary>The selected (or open) Outlook item as JSON, with its anchor URI added.</summary>
    // [impl->req~ank.outlook.capture~1]
    public static JsonObject Capture()
    {
        var item = JsonNode.Parse(Run(new { action = "capture" }))!.AsObject();
        item["anchor"] = new OutlookAnchor(
            (string)item["entryId"]!, (string?)item["storeId"], (string?)item["subject"]).ToUri();
        return item;
    }

    // [impl->req~ank.outlook.open~2]
    public static void Open(OutlookAnchor anchor) =>
        Run(new { action = "open", entryId = anchor.EntryId, storeId = anchor.StoreId, folder = anchor.IsFolder });

    /// <summary>The open items of the To-Do List of every store, shaped by <see cref="OutlookTodos"/>.</summary>
    // [impl->req~ank.outlook.todos~1]
    public static JsonArray Todos() => OutlookTodos.Shape(JsonNode.Parse(Run(new { action = "todos" })));

    // [impl->req~ank.outlook.complete~1]
    public static void Complete(OutlookAnchor anchor) =>
        Run(new { action = "complete", entryId = anchor.EntryId, storeId = anchor.StoreId });

    /// <summary>
    /// The appointments of the target calendar: with <paramref name="from"/> and
    /// <paramref name="to"/>, those around that window (a day wider; callers
    /// apply the exact window), otherwise the whole folder. With
    /// <paramref name="onlyMarked"/>, only items with the koppter category.
    /// </summary>
    public static IReadOnlyList<CalendarItem> CalendarItems(
        string? calendar, DateTime? from, DateTime? to, bool recurrences, bool onlyMarked) =>
        KoppterBlocks.ParseItems(JsonNode.Parse(Run(new
        {
            action = "calendar-list",
            calendar,
            from = from is { } f ? KoppterBlocks.FormatTime(f) : null,
            to = to is { } t ? KoppterBlocks.FormatTime(t) : null,
            recurrences,
            onlyMarked,
        })));

    /// <summary>
    /// Like <see cref="CalendarItems"/> with recurrences expanded, plus the session's
    /// categories (name → <c>OlCategoryColor</c>), read in the same PowerShell call.
    /// </summary>
    // [impl->req~ank.outlook.busy~3]
    public static (IReadOnlyList<CalendarItem> Items, IReadOnlyDictionary<string, int> Colors) BusyItems(
        string? calendar, DateTime from, DateTime to)
    {
        var result = JsonNode.Parse(Run(new
        {
            action = "calendar-list",
            calendar,
            from = KoppterBlocks.FormatTime(from),
            to = KoppterBlocks.FormatTime(to),
            recurrences = true,
            onlyMarked = false,
            colors = true,
        }))!.AsObject();
        return (KoppterBlocks.ParseItems(result["items"]), OutlookCategories.ParseColors(result["colors"]));
    }

    /// <summary>What each link names now: state, reason, subject, start, end, allDay.</summary>
    // [impl->req~ank.outlook.appointments~1]
    public static JsonArray Appointments(IReadOnlyList<(string Link, OutlookAnchor Anchor)> links) =>
        OutlookAppointments.Shape(links.Select(l => l.Link).ToList(), JsonNode.Parse(Run(new
        {
            action = "appointments-read",
            links = links.Select(l => new { entryId = l.Anchor.EntryId, storeId = l.Anchor.StoreId }).ToArray(),
        }))!.AsArray());

    /// <summary>Deletes appointments, each re-checked by the script right before; every deletion is logged.</summary>
    // [impl->req~ank.outlook.appointments-delete~1]
    public static JsonObject DeleteAppointments(IReadOnlyList<AppointmentDeletion> deletions)
    {
        var result = JsonNode.Parse(Run(new
        {
            action = "appointments-delete",
            links = deletions.Select(d => new { link = d.Link, entryId = d.Anchor.EntryId, storeId = d.Anchor.StoreId, start = d.Start }).ToArray(),
        }))!.AsObject();
        var deleted = result["deleted"] as JsonArray ?? [];
        foreach (var d in deleted)
            Log($"outlook-appointments deleted entryId={(string?)d?["entryId"]} start={(string?)d?["start"]} subject={JsonSerializer.Serialize((string?)d?["subject"])}");
        return new JsonObject { ["deleted"] = deleted.Count, ["failed"] = result["failed"]?.DeepClone() ?? new JsonArray() };
    }

    /// <summary>An item resolved from an anchor, as <c>outlook-sideline</c> needs it.</summary>
    public sealed record ItemInfo(
        int Class, string EntryId, string StoreId, string Categories,
        string? BlockId, bool IsRecurring, int MeetingStatus, char Separator);

    // [impl->req~ank.outlook.sideline~1]
    public static ItemInfo ReadItem(OutlookAnchor anchor)
    {
        var o = JsonNode.Parse(Run(new { action = "item-read", entryId = anchor.EntryId, storeId = anchor.StoreId }))!.AsObject();
        var sep = (string?)o["separator"];
        return new ItemInfo(
            (int?)o["class"] ?? 0,
            (string?)o["entryId"] ?? anchor.EntryId,
            (string?)o["storeId"] ?? "",
            (string?)o["categories"] ?? "",
            (string?)o["blockId"],
            (bool?)o["isRecurring"] ?? true,
            (int?)o["meetingStatus"] ?? -1,
            sep is { Length: > 0 } && (sep[0] == ',' || sep[0] == ';') ? sep[0] : ',');
    }

    /// <summary>
    /// Writes <paramref name="categories"/> to the appointment and saves it, after the
    /// script checked again that it is an appointment, not own, and still has
    /// <paramref name="expected"/> as its categories.
    /// </summary>
    // [impl->req~ank.outlook.sideline~1]
    public static void SetCategories(ItemInfo item, string expected, string categories) =>
        Run(new { action = "categories-set", entryId = item.EntryId, storeId = item.StoreId, expected, categories });

    /// <summary>The appointments of the target calendar in [from, to) as <c>outlook-backlinks-sync</c> needs them.</summary>
    // [impl->req~ank.outlook.backlinks~1]
    public static IReadOnlyList<BacklinkItem> BacklinkItems(string? calendar, DateTime from, DateTime to) =>
        OutlookBacklinks.ParseItems(JsonNode.Parse(Run(new
        {
            action = "backlinks-list",
            calendar,
            from = KoppterBlocks.FormatTime(from),
            to = KoppterBlocks.FormatTime(to),
        })));

    /// <summary>A line to write into the body of an item (null <see cref="Line"/>: remove it).</summary>
    public sealed record BacklinkWrite(BacklinkItem Item, BacklinkLine? Line);

    /// <summary>
    /// Writes the lines, deletes the mirrors (each only when the script still finds it
    /// one of AnchorHub's mirrors) and creates the new ones. Every deletion is logged.
    /// Returns the result of the script: written, created, deleted, errors.
    /// </summary>
    // [impl->req~ank.outlook.backlinks~1]
    public static JsonObject ApplyBacklinks(string? calendar, IEnumerable<BacklinkWrite> writes,
        IEnumerable<string> deletes, IEnumerable<BacklinkMirror> creates)
    {
        var result = JsonNode.Parse(Run(new
        {
            action = "backlinks-apply",
            calendar,
            marker = OutlookBacklinks.Marker,
            writes = writes.Select(w => new
            {
                entryId = w.Item.EntryId,
                subject = w.Item.Subject,
                expected = w.Item.Signature,
                text = w.Line?.Text ?? "",
                signature = w.Line?.Signature ?? "",
                spans = Spans(w.Line),
            }).ToArray(),
            deletes = deletes.ToArray(),
            creates = creates.Select(m => new
            {
                key = m.Key,
                subject = m.Subject,
                start = KoppterBlocks.FormatTime(m.Original.Start),
                end = KoppterBlocks.FormatTime(m.Original.End),
                allDay = m.Original.AllDay,
                location = m.Original.Location,
                text = m.Line.Text,
                signature = m.Line.Signature,
                spans = Spans(m.Line),
            }).ToArray(),
        }))!.AsObject();
        foreach (var d in result["deleted"] as JsonArray ?? [])
            Log($"outlook-backlinks deleted mirror entryId={(string?)d?["entryId"]} start={(string?)d?["start"]} subject={JsonSerializer.Serialize((string?)d?["subject"])}");
        return result;
    }

    // Word's Hyperlinks.Add takes the part after '#' (OneNote's page part) as SubAddress.
    private static object[] Spans(BacklinkLine? line) =>
        (line?.Spans ?? []).Select(s =>
        {
            var hash = s.Url.IndexOf('#');
            return (object)new
            {
                start = s.Start,
                length = s.Length,
                address = hash < 0 ? s.Url : s.Url[..hash],
                subAddress = hash < 0 ? "" : s.Url[(hash + 1)..],
                done = s.Done,
            };
        }).ToArray();

    /// <summary>The outcome of <see cref="Apply"/>.</summary>
    public sealed record ApplyResult(int Deleted, int Skipped, int Created);

    /// <summary>
    /// Deletes the items with these EntryIDs — each only when the script, right
    /// before the Delete(), still finds it own and in the target calendar;
    /// otherwise it is skipped — and creates the blocks. Every deletion is logged.
    /// Throws after logging when a delete or create failed.
    /// </summary>
    // [impl->req~ank.outlook.blocks-sync~1]
    // [impl->req~ank.outlook.blocks-clear~1]
    public static ApplyResult Apply(string? calendar, IEnumerable<string> deletes, IEnumerable<KoppterBlock> creates)
    {
        var result = JsonNode.Parse(Run(new
        {
            action = "calendar-apply",
            calendar,
            deletes = deletes.ToArray(),
            creates = creates.Select(b => new
            {
                id = b.Id,
                start = KoppterBlocks.FormatTime(b.Start),
                end = KoppterBlocks.FormatTime(b.End),
                subject = b.Subject,
                body = b.Body,
            }).ToArray(),
        }))!.AsObject();
        var deleted = result["deleted"] as JsonArray ?? [];
        foreach (var d in deleted)
            Log($"outlook-blocks deleted entryId={(string?)d?["entryId"]} start={(string?)d?["start"]} subject={JsonSerializer.Serialize((string?)d?["subject"])}");
        var errors = (result["errors"] as JsonArray ?? []).Select(e => (string?)e).ToList();
        var created = (int?)result["created"] ?? 0;
        if (errors.Count > 0)
            throw new InvalidOperationException(
                $"Outlook COM error after {deleted.Count} deleted and {created} created: {string.Join("; ", errors)}");
        return new ApplyResult(deleted.Count, (int?)result["skipped"] ?? 0, created);
    }

    // The same daily file as the native-messaging host, so a deletion can be traced.
    private static void Log(string message)
    {
        var path = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "AnchorHub", "logs", $"host-{DateTime.UtcNow:yyyyMMdd}.log");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.AppendAllText(path, $"{DateTime.UtcNow:o} {message}\n");
        }
        catch (Exception ex) { Console.Error.WriteLine($"log-write failed: {ex.Message}"); }
    }

    private const string Loader =
        "& ([ScriptBlock]::Create([Text.Encoding]::UTF8.GetString([Convert]::FromBase64String([Console]::In.ReadLine()))))";

    private static string Run(object request)
    {
        var req = Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(request));
        var psi = new ProcessStartInfo("powershell.exe",
            "-NoProfile -NonInteractive -EncodedCommand " +
            Convert.ToBase64String(Encoding.Unicode.GetBytes(Loader)))
        {
            RedirectStandardInput  = true,
            RedirectStandardOutput = true,
            UseShellExecute        = false,
            CreateNoWindow         = true,
        };
        using var ps = Process.Start(psi)
            ?? throw new InvalidOperationException("Could not start PowerShell process.");
        ps.StandardInput.WriteLine(Convert.ToBase64String(Encoding.UTF8.GetBytes(PsScript)));
        ps.StandardInput.WriteLine(req);
        ps.StandardInput.Close();
        var line = ps.StandardOutput.ReadToEnd().Trim();
        ps.WaitForExit();

        var ok = line.StartsWith("ok:", StringComparison.Ordinal);
        if (!ok && !line.StartsWith("err:", StringComparison.Ordinal))
            throw new InvalidOperationException($"Unexpected PowerShell output: {line}");
        var payload = Encoding.UTF8.GetString(Convert.FromBase64String(line[(ok ? 3 : 4)..]));
        return ok ? payload : throw new InvalidOperationException($"Outlook COM error: {payload}");
    }
}
