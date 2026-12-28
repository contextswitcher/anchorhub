using AnchorHub.Core;
using AnchorHub.Hub.NativeMessaging;

namespace AnchorHub.Hub.Cli;

internal static class Commands
{
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static int Lookup(string url)
    {
        var normalized = UrlNormalizer.TryNormalize(url);
        if (normalized is null)
        {
            Console.Error.WriteLine("Invalid or unsupported URL.");
            return 1;
        }

        using var client = new OneNoteClient();

        Console.WriteLine($"Normalised URL : {normalized.Normalized}");
        Console.WriteLine($"Host           : {normalized.Host}");
        Console.WriteLine();

        if (HostFallbackPolicy.IsSearchEngineHost(normalized) ||
            HostFallbackPolicy.IsNoIdentityHost(normalized) ||
            GoogleScholarUrlHelper.IsNoIdentityUrl(url))
        {
            Console.WriteLine("Host has no content identity (search engine / web-app shell / Scholar non-profile) — no lookup performed.");
            return 0;
        }

        // Pass 1 substitutes the Scholar canonical form when applicable
        // (see GoogleScholarUrlHelper for rationale).
        var pass1Term = GoogleScholarUrlHelper.CanonicalProfileTerm(url) ?? normalized.Normalized;
        Console.Write($"Pass 1 (exact)     searching \"{pass1Term}\" (phrase-quoted) ... ");
        var matches    = client.FindPages(pass1Term);
        Console.WriteLine($"{matches.Count} hit(s)");

        var matchType  = "exact";
        var searchTerm = pass1Term;

        if (matches.Count == 0)
        {
            var forge     = ForgeUrlHelper.ExtractTerms(normalized);
            var linkedIn  = LinkedInUrlHelper.ExtractPersonName(normalized);
            var reddit    = RedditUrlHelper.ExtractTerm(normalized);
            var appSlug   = AppCatalogUrlHelper.ExtractAppSlug(normalized);
            var idealo    = IdealoUrlHelper.ExtractProductName(normalized);
            var researchGate = ResearchGateUrlHelper.ExtractPersonName(normalized);
            var academiaEdu = AcademiaEduUrlHelper.ExtractPersonName(normalized);
            var wikiTitle = WikipediaUrlHelper.ExtractArticleTitle(normalized);

            if (forge.HasValue && ForgeUrlHelper.IsRepoSubpath(normalized))
            {
                Console.WriteLine("Forge deep link (issue/PR/commit/blob/…) — skipping helper fallback.");
            }
            else if (forge.HasValue)
            {
                var host = forge.Value.Host;
                if (!string.IsNullOrEmpty(forge.Value.Org) && !string.IsNullOrEmpty(forge.Value.Project))
                {
                    searchTerm = $"{host}/{forge.Value.Org}/{forge.Value.Project}";
                    Console.Write($"Pass 2 (forge-repo)  searching \"{searchTerm}\" ... ");
                    matches    = client.FindPages(searchTerm);
                    matchType  = "related";
                    Console.WriteLine($"{matches.Count} hit(s)");
                }
                if (matches.Count == 0 && !string.IsNullOrEmpty(forge.Value.Org))
                {
                    searchTerm = $"{host}/{forge.Value.Org}";
                    Console.Write($"Pass 3 (forge-org)   searching \"{searchTerm}\" ... ");
                    matches    = client.FindPages(searchTerm);
                    matchType  = "related";
                    Console.WriteLine($"{matches.Count} hit(s)");
                }
                if (matches.Count == 0 && !string.IsNullOrEmpty(forge.Value.Project))
                {
                    searchTerm = forge.Value.Project!;
                    Console.Write($"Pass 4 (forge-proj)  searching \"{searchTerm}\" ... ");
                    matches    = client.FindPages(searchTerm);
                    matchType  = "related";
                    Console.WriteLine($"{matches.Count} hit(s)");
                }
            }
            else if (linkedIn != null)
            {
                Console.Write($"Pass 2 (li-name)   searching \"{linkedIn}\" ... ");
                matches    = client.FindPages(linkedIn);
                matchType  = "related";
                searchTerm = linkedIn;
                Console.WriteLine($"{matches.Count} hit(s)");
            }
            else if (reddit != null)
            {
                Console.Write($"Pass 2 (subreddit) searching \"{reddit}\" ... ");
                matches    = client.FindPages(reddit);
                matchType  = "related";
                searchTerm = reddit;
                Console.WriteLine($"{matches.Count} hit(s)");
            }
            else if (appSlug != null)
            {
                Console.Write($"Pass 2 (app-slug)  searching \"{appSlug}\" ... ");
                matches    = client.FindPages(appSlug);
                matchType  = "related";
                searchTerm = appSlug;
                Console.WriteLine($"{matches.Count} hit(s)");
            }
            else if (idealo != null)
            {
                Console.Write($"Pass 2 (idealo)    searching \"{idealo}\" ... ");
                matches    = client.FindPages(idealo);
                matchType  = "related";
                searchTerm = idealo;
                Console.WriteLine($"{matches.Count} hit(s)");
            }
            else if (researchGate != null)
            {
                Console.Write($"Pass 2 (rg-name)   searching \"{researchGate}\" ... ");
                matches    = client.FindPages(researchGate);
                matchType  = "related";
                searchTerm = researchGate;
                Console.WriteLine($"{matches.Count} hit(s)");
            }
            else if (academiaEdu != null)
            {
                Console.Write($"Pass 2 (acad-name) searching \"{academiaEdu}\" ... ");
                matches    = client.FindPages(academiaEdu);
                matchType  = "related";
                searchTerm = academiaEdu;
                Console.WriteLine($"{matches.Count} hit(s)");
            }
            else if (wikiTitle != null)
            {
                Console.Write($"Pass 2 (wiki-title) searching \"{wikiTitle}\" ... ");
                matches    = client.FindPages(wikiTitle);
                matchType  = "related";
                searchTerm = wikiTitle;
                Console.WriteLine($"{matches.Count} hit(s)");
            }
            else if (!HostFallbackPolicy.ShouldSkipHostFallback(normalized))
            {
                Console.Write($"Pass 2 (host-only) searching \"{normalized.Host}\" ... ");
                matches    = client.FindPages(normalized.Host);
                matchType  = "host-only";
                searchTerm = normalized.Host;
                Console.WriteLine($"{matches.Count} hit(s)");
            }
            else
            {
                Console.WriteLine($"Pass 2 skipped — \"{normalized.Host}\" is in the no-host-fallback list.");
            }
        }

        Console.WriteLine();

        if (matches.Count == 0)
        {
            Console.WriteLine("No matches found.");
            return 0;
        }

        Console.WriteLine($"{matches.Count} match(es) [{matchType}] (search term: {searchTerm})\n");
        foreach (var m in matches)
        {
            Console.WriteLine($"  {m.Title}");
            Console.WriteLine($"    Notebook: {m.NotebookName}  /  Section: {m.SectionName}");
            Console.WriteLine($"    PageId: {m.PageId}");
            Console.WriteLine();
        }

        return 0;
    }

    // Free-text OneNote search by name (or any phrase). Mirrors the
    // `searchText` native-messaging action — no URL normalisation, no
    // host fallback, no helper passes. Useful for debugging the in-page
    // person-name scanner: when a marker is missing on a real page, run
    // `lookup-name "John Doe"` from the shell to verify whether OneNote
    // would have returned a hit at all.
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static int LookupName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            Console.Error.WriteLine("Empty name.");
            return 1;
        }

        using var client = new OneNoteClient();
        Console.WriteLine($"Search term : {name}");
        Console.Write($"FindPages \"{name}\" (phrase-quoted) ... ");
        var matches = client.FindPages(name);
        Console.WriteLine($"{matches.Count} hit(s)\n");

        if (matches.Count == 0)
        {
            Console.WriteLine("No matches found.");
            return 0;
        }

        foreach (var m in matches)
        {
            Console.WriteLine($"  {m.Title}");
            Console.WriteLine($"    Notebook: {m.NotebookName}  /  Section: {m.SectionName}");
            Console.WriteLine($"    PageId: {m.PageId}");
            Console.WriteLine();
        }
        return 0;
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static int SearchWsi(string url)
    {
        const string connStr =
            "Provider=Search.CollatorDSO.1;Extended Properties='Application=Windows'";

        var escaped = url.Replace("'", "''");
        var sql = $"""
            SELECT TOP 10
                   System.ItemUrl,
                   System.Title,
                   System.ItemPathDisplay,
                   System.ItemName,
                   System.Search.Contents
            FROM SYSTEMINDEX
            WHERE CONTAINS(System.Search.Contents, '"{escaped}"')
              AND System.ItemType = '.one'
            """;

        using var conn = new System.Data.OleDb.OleDbConnection(connStr);
        conn.Open();
        using var cmd = new System.Data.OleDb.OleDbCommand(sql, conn);
        using var reader = cmd.ExecuteReader();

        int count = 0;
        while (reader.Read())
        {
            count++;
            Console.WriteLine($"\n--- Result {count} ---");
            for (int i = 0; i < reader.FieldCount; i++)
            {
                var name  = reader.GetName(i);
                var value = reader.IsDBNull(i) ? "(null)" : reader.GetValue(i)?.ToString();
                Console.WriteLine($"  {name}: {value}");
            }
        }

        Console.WriteLine(count == 0
            ? "\nNo results found in Windows Search Index."
            : $"\n{count} result(s) found.");
        return 0;
    }

    // Prints the selected Outlook item as one JSON line (with its anchor URI),
    // so other tools (ContextSwitcher, koppter) can store the link.
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static int OutlookCapture()
    {
        Console.WriteLine(Outlook.OutlookClient.Capture().ToJsonString());
        return 0;
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static int OutlookOpen(string uri) => WithAnchor(uri, Outlook.OutlookClient.Open);

    // One JSON line with the open To-Do List items of all stores; koppter
    // mixes them into its task list.
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static int OutlookTodos()
    {
        Console.WriteLine(Outlook.OutlookClient.Todos().ToJsonString());
        return 0;
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static int OutlookComplete(string uri) => WithAnchor(uri, a =>
        Outlook.OutlookClient.Complete(a.IsFolder ? throw new InvalidOperationException("the link names a folder, not an item") : a));

    // Reads the sync request from stdin: it can be far larger than a command line.
    // [impl->req~ank.outlook.blocks-sync~1]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static int OutlookBlocksSync()
    {
        string json;
        using (var reader = new StreamReader(Console.OpenStandardInput(), new System.Text.UTF8Encoding(false)))
            json = reader.ReadToEnd();
        KoppterSyncRequest req;
        try { req = KoppterBlocks.ParseSyncRequest(json); }
        catch (FormatException ex) { return Usage($"invalid request: {ex.Message}"); }

        var items = Outlook.OutlookClient.CalendarItems(req.Calendar, req.From, req.To, recurrences: false, onlyMarked: true);
        var plan = KoppterBlocks.Plan(items, req.From, req.To, req.Blocks);
        var result = Outlook.OutlookClient.Apply(req.Calendar, plan.ToDelete.Select(i => i.EntryId), plan.ToAdd);
        Console.WriteLine(new System.Text.Json.Nodes.JsonObject
        {
            ["added"] = result.Created,
            ["deleted"] = result.Deleted,
            ["kept"] = plan.Kept.Count + result.Skipped,
        }.ToJsonString());
        return 0;
    }

    // [impl->req~ank.outlook.blocks-clear~1]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static int OutlookBlocksClear(string[] args)
    {
        var dryRun = false;
        string? calendar = null;
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--dry-run") dryRun = true;
            else if (args[i] == "--calendar" && i + 1 < args.Length && args[i + 1].Length > 0) calendar = args[++i];
            else return Usage($"outlook-blocks-clear: unexpected argument {args[i]}");
        }
        var own = Outlook.OutlookClient.CalendarItems(calendar, null, null, recurrences: false, onlyMarked: true)
            .Where(KoppterBlocks.IsOwn).ToList();
        if (dryRun)
        {
            Console.WriteLine(new System.Text.Json.Nodes.JsonObject { ["count"] = own.Count }.ToJsonString());
            return 0;
        }
        var result = Outlook.OutlookClient.Apply(calendar, own.Select(i => i.EntryId), []);
        Console.WriteLine(new System.Text.Json.Nodes.JsonObject { ["deleted"] = result.Deleted }.ToJsonString());
        return 0;
    }

    // [impl->req~ank.outlook.busy~3]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static int OutlookBusy(string[] args)
    {
        string? fromArg = null, toArg = null, calendar = null;
        for (var i = 0; i < args.Length; i++)
        {
            var hasValue = i + 1 < args.Length && args[i + 1].Length > 0;
            if (args[i] == "--from" && hasValue) fromArg = args[++i];
            else if (args[i] == "--to" && hasValue) toArg = args[++i];
            else if (args[i] == "--calendar" && hasValue) calendar = args[++i];
            else return Usage($"outlook-busy: unexpected argument {args[i]}");
        }
        if (KoppterBlocks.ParseDate(fromArg) is not { } from || KoppterBlocks.ParseDate(toArg) is not { } to)
            return Usage("outlook-busy needs --from yyyy-MM-dd and --to yyyy-MM-dd");
        if (from >= to) return Usage("outlook-busy: --from must be before --to");
        var (items, colors) = Outlook.OutlookClient.BusyItems(calendar, from, to);
        Console.WriteLine(KoppterBlocks.Busy(items, from, to, colors).ToJsonString());
        return 0;
    }

    // [impl->req~ank.outlook.appointments~1]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static int OutlookAppointmentsRead()
    {
        IReadOnlyList<(string, OutlookAnchor)> links;
        try { links = OutlookAppointments.ParseLinks(ReadStdin()); }
        catch (FormatException ex) { return Usage($"invalid request: {ex.Message}"); }
        Console.WriteLine(Outlook.OutlookClient.Appointments(links).ToJsonString());
        return 0;
    }

    // [impl->req~ank.outlook.appointments-delete~1]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static int OutlookAppointmentsDelete()
    {
        IReadOnlyList<AppointmentDeletion> deletions;
        try { deletions = OutlookAppointments.ParseDeletions(ReadStdin()); }
        catch (FormatException ex) { return Usage($"invalid request: {ex.Message}"); }
        Console.WriteLine(Outlook.OutlookClient.DeleteAppointments(deletions).ToJsonString());
        return 0;
    }

    private static string ReadStdin()
    {
        using var reader = new StreamReader(Console.OpenStandardInput(), new System.Text.UTF8Encoding(false));
        return reader.ReadToEnd();
    }

    // Changes only the categories of one appointment (for a series: the master).
    // [impl->req~ank.outlook.sideline~1]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static int OutlookSideline(string[] args)
    {
        if (args.Length != 2 || (args[1] != "on" && args[1] != "off"))
            return Usage("outlook-sideline needs <anchor> on|off");
        if (OutlookAnchor.TryParse(args[0]) is not { IsFolder: false } anchor)
            return Usage("not an anchor://outlook/message/... URI");
        var on = args[1] == "on";
        var item = Outlook.OutlookClient.ReadItem(anchor);
        if (item.Class != 26) return Refuse("the item is not an appointment");
        if (KoppterBlocks.IsOwn(item.BlockId, item.Categories, item.IsRecurring, item.MeetingStatus))
            return Refuse("the item is one of koppter's own blocks");
        var updated = OutlookCategories.SetSideline(item.Categories, on, item.Separator);
        if (updated != item.Categories) Outlook.OutlookClient.SetCategories(item, item.Categories, updated);
        Console.WriteLine(new System.Text.Json.Nodes.JsonObject { ["sideline"] = on }.ToJsonString());
        return 0;
    }

    // Links Outlook appointments back to the OneNote pages and ContextSwitcher tasks
    // that mention them. Meetings the user organizes are never edited (their body goes
    // to the attendees): they get a private, free mirror appointment instead.
    // [impl->req~ank.outlook.backlinks~1]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static int OutlookBacklinksSync(string[] args)
    {
        var days = 14;
        var dryRun = false;
        string? calendar = null;
        for (var i = 0; i < args.Length; i++)
        {
            var hasValue = i + 1 < args.Length && args[i + 1].Length > 0;
            if (args[i] == "--dry-run") dryRun = true;
            else if (args[i] == "--days" && hasValue && int.TryParse(args[i + 1], out var d) && d is > 0 and <= 366) { days = d; i++; }
            else if (args[i] == "--calendar" && hasValue) calendar = args[++i];
            else return Usage($"outlook-backlinks-sync: unexpected argument {args[i]}");
        }

        using var mutex = new Mutex(false, @"Local\AnchorHub.OutlookBacklinks");
        try { if (!mutex.WaitOne(TimeSpan.FromMinutes(2))) return Usage("another outlook-backlinks-sync is still running"); }
        catch (AbandonedMutexException) { /* the other run died; Outlook holds the state */ }
        try
        {
            var from = DateTime.Today;
            var items = Outlook.OutlookClient.BacklinkItems(calendar, from, from.AddDays(days));

            using var onenote = new OneNoteClient();
            var tasks = new ContextSwitcher.ContextSwitcherTaskIndex(ContextSwitcherPaths.ResolveTasksDirectory());
            var pageLinks = new Dictionary<string, string>();
            var notesFor = new Dictionary<string, List<BacklinkLink>>();
            var lineFor = new Dictionary<string, BacklinkLine?>();

            List<BacklinkLink> Notes(string query)
            {
                if (notesFor.TryGetValue(query, out var cached)) return cached;
                var notes = onenote.FindPages(query).Select(p =>
                {
                    if (!pageLinks.TryGetValue(p.PageId, out var link))
                        pageLinks[p.PageId] = link = onenote.PageLink(p.PageId);
                    return new BacklinkLink(p.Title, link);
                }).ToList();
                return notesFor[query] = notes;
            }

            BacklinkLine? Line(BacklinkItem item)
            {
                var urls = OutlookBacklinks.Urls(item.Location, item.Body);
                var key = item.EntryId + "\n" + string.Join("\n", urls);
                if (lineFor.TryGetValue(key, out var cached)) return cached;
                // The EntryID finds anchor://outlook/message/<EntryID> links; URLs are searched normalised, as the browser lookup does.
                var queries = urls.Select(u => UrlNormalizer.TryNormalize(u)!.Normalized).Append(item.EntryId).Distinct();
                var notes = queries.SelectMany(Notes);
                var linked = tasks.FindTasks(urls, item.EntryId).Select(t => new BacklinkLink(
                    t.Title, OutlookBacklinks.TaskUrl(t.TaskId), string.Equals(t.Status, "done", StringComparison.OrdinalIgnoreCase)));
                return lineFor[key] = OutlookBacklinks.Build(notes, linked);
            }

            var writes = new List<Outlook.OutlookClient.BacklinkWrite>();
            var unchanged = 0;
            foreach (var item in items.Where(i => i.Mode == "body"))
            {
                var line = Line(item);
                if ((line?.Signature ?? "") == item.Signature) unchanged++;
                else writes.Add(new(item, line));
            }
            var wanted = items.Where(i => i.Mode == "mirror")
                .Select(i => Line(i) is { } line ? new BacklinkMirror(i, line) : null)
                .OfType<BacklinkMirror>().ToList();
            var (deletes, creates) = OutlookBacklinks.PlanMirrors(items.Where(i => i.Mode == "existing-mirror"), wanted);

            if (dryRun)
            {
                Console.WriteLine(new System.Text.Json.Nodes.JsonObject
                {
                    ["write"] = new System.Text.Json.Nodes.JsonArray(writes.Select(w =>
                        (System.Text.Json.Nodes.JsonNode)new System.Text.Json.Nodes.JsonObject { ["subject"] = w.Item.Subject, ["line"] = w.Line?.Text }).ToArray()),
                    ["mirrorCreate"] = new System.Text.Json.Nodes.JsonArray(creates.Select(m =>
                        (System.Text.Json.Nodes.JsonNode)new System.Text.Json.Nodes.JsonObject { ["subject"] = m.Subject, ["start"] = KoppterBlocks.FormatTime(m.Original.Start), ["line"] = m.Line.Text }).ToArray()),
                    ["mirrorDelete"] = deletes.Count,
                    ["unchanged"] = unchanged,
                }.ToJsonString());
                return 0;
            }

            var result = writes.Count + deletes.Count + creates.Count == 0
                ? new System.Text.Json.Nodes.JsonObject()
                : Outlook.OutlookClient.ApplyBacklinks(calendar, writes, deletes, creates);
            var errors = result["errors"] as System.Text.Json.Nodes.JsonArray ?? [];
            var failedSubjects = errors.Select(e => (string?)e?["subject"]).ToHashSet();
            Console.WriteLine(new System.Text.Json.Nodes.JsonObject
            {
                ["updated"] = writes.Count(w => w.Line is not null && !failedSubjects.Contains(w.Item.Subject)),
                ["removed"] = writes.Count(w => w.Line is null && !failedSubjects.Contains(w.Item.Subject)),
                ["unchanged"] = unchanged,
                ["mirrored"] = (int?)result["created"] ?? 0,
                ["unmirrored"] = (result["deleted"] as System.Text.Json.Nodes.JsonArray)?.Count ?? 0,
                ["failed"] = errors.DeepClone(),
            }.ToJsonString());
            return 0;
        }
        finally { mutex.ReleaseMutex(); }
    }

    private static int Refuse(string message)
    {
        Console.Error.WriteLine($"Error: {message}");
        return 2;
    }

    private static int Usage(string message)
    {
        Console.Error.WriteLine($"Error: {message}");
        return 1;
    }

    private static int WithAnchor(string uri, Action<OutlookAnchor> action)
    {
        var anchor = OutlookAnchor.TryParse(uri);
        if (anchor is null)
        {
            Console.Error.WriteLine("Not an anchor://outlook/message/... or anchor://outlook/folder/... URI.");
            return 1;
        }
        action(anchor);
        return 0;
    }

    /// <summary>Where the links each source last sent, and the line written to each page, are kept.</summary>
    private static string BacklinkStatePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AnchorHub", "onenote-backlinks.json");

    private static readonly System.Text.Json.JsonSerializerOptions StateJson = new() { WriteIndented = true };

    // Reads the complete link set of one source from stdin and brings the
    // backlink line of every affected OneNote page up to date. OneNote is
    // only contacted when a line has to change.
    // [impl->req~ank.onenote.backlinks~2]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static int OneNoteBacklinksSync(string[] args)
    {
        var all = args.Contains("--all");
        string json;
        using (var reader = new StreamReader(Console.OpenStandardInput(), new System.Text.UTF8Encoding(false)))
            json = reader.ReadToEnd();
        BacklinkSyncRequest req;
        try { req = OneNoteBacklinks.ParseSyncRequest(json); }
        catch (FormatException ex) { return Usage($"invalid request: {ex.Message}"); }

        // ContextSwitcher and koppter may sync at the same time; the state file is shared.
        using var mutex = new Mutex(false, @"Local\AnchorHub.OneNoteBacklinks");
        try { if (!mutex.WaitOne(TimeSpan.FromMinutes(2))) return Usage("another backlink sync is still running"); }
        catch (AbandonedMutexException) { /* the other run died; its state file write is atomic */ }
        try
        {
            var path = BacklinkStatePath;
            var state = File.Exists(path)
                ? System.Text.Json.JsonSerializer.Deserialize<BacklinkState>(File.ReadAllText(path)) ?? new BacklinkState()
                : new BacklinkState();
            var work = OneNoteBacklinks.Plan(state, req, all);

            int updated = 0, removed = 0;
            var failed = new System.Text.Json.Nodes.JsonArray();
            if (work.Count > 0)
            {
                using var client = new OneNoteClient();
                foreach (var w in work)
                {
                    try
                    {
                        var pageId = WriteBacklinks(client, state, w);
                        OneNoteBacklinks.Done(state, w, pageId);
                        if (w.Line is null) removed++; else updated++;
                    }
                    catch (Exception ex) when (ex is InvalidOperationException or FormatException or System.Xml.XmlException)
                    {
                        // The page state stays as it was, so the next sync tries again.
                        failed.Add(new System.Text.Json.Nodes.JsonObject { ["note"] = w.Note, ["error"] = ex.Message });
                    }
                }
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, System.Text.Json.JsonSerializer.Serialize(state, StateJson));
            File.Move(tmp, path, overwrite: true);

            var touched = work.Select(w => w.Key).ToHashSet();
            Console.WriteLine(new System.Text.Json.Nodes.JsonObject
            {
                ["updated"] = updated,
                ["removed"] = removed,
                ["unchanged"] = req.Links.Select(l => OneNoteBacklinks.Key(l.Note)).Distinct().Count(k => !touched.Contains(k)),
                ["failed"] = failed,
            }.ToJsonString());
            return 0;
        }
        finally { mutex.ReleaseMutex(); }
    }

    // [impl->req~ank.onenote.notebooks~1]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static int OneNoteNotebooks()
    {
        if (!OneNoteRuns()) return 2;
        using var client = new OneNoteClient();
        Console.WriteLine(OneNoteTodos.Notebooks(client.HierarchyXml()).ToJsonString());
        return 0;
    }

    // Reads the paragraphs with a checkbox in the notebooks of the request on stdin; changes nothing.
    // [impl->req~ank.onenote.todos~1]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static int OneNoteTodosRead()
    {
        string json;
        using (var reader = new StreamReader(Console.OpenStandardInput(), new System.Text.UTF8Encoding(false)))
            json = reader.ReadToEnd();
        IReadOnlyList<string> notebooks;
        try { notebooks = OneNoteTodos.ParseRequest(json); }
        catch (FormatException ex) { return Usage($"invalid request: {ex.Message}"); }
        if (!OneNoteRuns()) return 2;

        using var client = new OneNoteClient();
        var hierarchy = client.PagesXml();
        var pages = OneNoteTodos.Pages(hierarchy, notebooks);
        var cache = ReadTodoCache();
        var plan = OneNoteTodos.Plan(pages, cache);
        var failed = new System.Text.Json.Nodes.JsonArray();
        foreach (var page in plan.Now) Read(page);
        var turn = System.Diagnostics.Stopwatch.StartNew();
        foreach (var page in plan.Later.TakeWhile(p => turn.Elapsed < (cache.ContainsKey(p.Id) ? TodoTurnAgain : TodoTurnFirst))) Read(page);

        // Pages of other notebooks stay out: their time would be old when the notebook is selected again.
        cache = pages.Where(p => cache.ContainsKey(p.Id)).ToDictionary(p => p.Id, p => cache[p.Id]);
        WriteTodoCache(cache);

        Console.WriteLine(new System.Text.Json.Nodes.JsonObject
        {
            ["todos"] = new System.Text.Json.Nodes.JsonArray(pages
                .Where(p => cache.ContainsKey(p.Id))
                .SelectMany(p => cache[p.Id].Todos.Select(t => (System.Text.Json.Nodes.JsonNode?)OneNoteTodos.Output(p, t)))
                .ToArray()),
            ["unread"] = pages.Count - cache.Count - failed.Count,
            ["missing"] = OneNoteTodos.Strings(OneNoteTodos.Missing(hierarchy, notebooks)),
            ["failed"] = failed,
        }.ToJsonString());
        return 0;

        void Read(TodoPage page)
        {
            try
            {
                var todos = OneNoteTodos.Paragraphs(client.GetPage(page.Id))
                    .Select(p => new CachedTodo(p.Text, p.Parents, p.Done, client.ParagraphLink(page.Id, p.ObjectId)))
                    .ToList();
                cache[page.Id] = new CachedPage(page.Modified, page.SectionPath, DateTime.UtcNow, todos);
            }
            catch (Exception ex) when (ex is InvalidOperationException or FormatException or System.Xml.XmlException)
            {
                cache.Remove(page.Id);
                failed.Add(new System.Text.Json.Nodes.JsonObject
                {
                    ["notebook"] = page.Notebook, ["sections"] = OneNoteTodos.Strings(page.Sections), ["page"] = page.Title, ["error"] = ex.Message,
                });
            }
        }
    }

    /// <summary>How long a run reads pages that were never read: about 300 pages.</summary>
    private static readonly TimeSpan TodoTurnFirst = TimeSpan.FromSeconds(10);

    /// <summary>How long a run reads pages again that are not known to have changed; short, as callers run the command every few minutes.</summary>
    private static readonly TimeSpan TodoTurnAgain = TimeSpan.FromSeconds(3);

    // The COM object would start OneNote, which the user may have closed on purpose.
    private static bool OneNoteRuns()
    {
        var running = System.Diagnostics.Process.GetProcessesByName("ONENOTE").Length > 0;
        if (!running) Console.Error.WriteLine("Error: OneNote is not running.");
        return running;
    }

    // Local, not roaming: the IDs of the pages are those of this computer.
    private static string TodoCachePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AnchorHub", "onenote-todos-1.json");

    private static Dictionary<string, CachedPage> ReadTodoCache()
    {
        try { return System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, CachedPage>>(File.ReadAllText(TodoCachePath)) ?? []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { return []; }
    }

    private static void WriteTodoCache(Dictionary<string, CachedPage> cache)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(TodoCachePath)!);
        var tmp = $"{TodoCachePath}.{Environment.ProcessId}.tmp";
        File.WriteAllText(tmp, System.Text.Json.JsonSerializer.Serialize(cache));
        File.Move(tmp, TodoCachePath, overwrite: true);
    }

    // Shows the icon of a source on the OneNote section tabs its links lead to, until stdin closes.
    // [impl->req~ank.onenote.tab-icons~1]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static int OneNoteTabIcons(string source) =>
        AnchorHub.Hub.NativeMessaging.OneNoteTabIcons.Run(source, BacklinkStatePath);

    // Returns the page ID written to (null when a removal found no page).
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static string? WriteBacklinks(OneNoteClient client, BacklinkState state, BacklinkWork work)
    {
        var parts = OneNoteLinkParts.Parse(work.Note)
            ?? throw new FormatException("not an onenote: link");
        if (parts.PageGuid is null) throw new FormatException("the link names no page (no page-id)");

        string? pageId = state.Pages.TryGetValue(work.Key, out var known) ? known.PageId : null;
        var xml = pageId is null ? null : client.TryGetPage(pageId);
        if (xml is null)
        {
            pageId = client.ResolveLink(parts);
            xml = pageId is null ? null : client.TryGetPage(pageId);
        }
        if (xml is null)
        {
            // A deleted page has nothing left to clean up.
            if (work.Line is null) return null;
            throw new InvalidOperationException("OneNote does not know the page");
        }

        var edit = OneNoteBacklinks.Edit(xml, work.Line);
        if (edit.DeleteObjectId is not null) client.DeleteContent(pageId!, edit.DeleteObjectId);
        if (edit.UpdateXml is not null) client.UpdatePage(edit.UpdateXml);
        return pageId;
    }

    public static int Unknown(string cmd)
    {
        Console.Error.WriteLine($"Unknown command: {cmd}");
        Console.Error.WriteLine("Commands: lookup <url> | lookup-name <name…> | search-wsi <url> | outlook-capture | outlook-open <anchor> | outlook-todos | outlook-complete <anchor> | outlook-blocks-sync (request on stdin) | outlook-blocks-clear [--dry-run] [--calendar <store>] | outlook-busy --from <date> --to <date> [--calendar <store>] | outlook-sideline <anchor> on|off | onenote-backlinks-sync [--all] (request on stdin) | onenote-tab-icons <source> (until stdin closes) | outlook-backlinks-sync [--days <n>] [--calendar <store>] [--dry-run]");
        return 1;
    }
}
