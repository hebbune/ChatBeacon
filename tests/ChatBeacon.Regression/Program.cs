using ChatTwo.Util;

int passed = 0, failed = 0;
void Check(string name, bool ok)
{
    if (ok) { passed++; Console.WriteLine("PASS " + name); }
    else { failed++; Console.Error.WriteLine("FAIL " + name); }
}
const int capacity = 500;
Check("empty draft flag", RegressionPolicy.LocationInsertion("", "<flag>", capacity) == DraftInsertion.Append);
Check("existing draft flag", RegressionPolicy.LocationInsertion("Meet here ", "<flag>", capacity) == DraftInsertion.Append);
Check("position", RegressionPolicy.LocationInsertion("", "<pos>", capacity) == DraftInsertion.Append);
Check("duplicate flag", RegressionPolicy.LocationInsertion("Here <flag>", "<flag>", capacity) == DraftInsertion.Duplicate);
Check("different placeholder", RegressionPolicy.LocationInsertion("<pos>", "<flag>", capacity) == DraftInsertion.Append);
Check("empty insertion", RegressionPolicy.LocationInsertion("hello", "", capacity) == DraftInsertion.Duplicate);
Check("exact 499 bytes", RegressionPolicy.LocationInsertion(new string('a', 493), "<flag>", capacity) == DraftInsertion.Append);
Check("reject 500 bytes", RegressionPolicy.LocationInsertion(new string('a', 494), "<flag>", capacity) == DraftInsertion.Full);
Check("UTF8 multibyte capacity", RegressionPolicy.LocationInsertion(new string('界', 165), "<flag>", capacity) == DraftInsertion.Full);
Check("UTF8 valid insertion", RegressionPolicy.LocationInsertion(new string('界', 164), "<flag>", capacity) == DraftInsertion.Append);
Check("PM empty", RegressionPolicy.PageStart(0, 0) == 0);
Check("PM short", RegressionPolicy.PageStart(0, 18) == 0);
Check("PM exactly one page", RegressionPolicy.PageStart(0, 200) == 0);
Check("PM long", RegressionPolicy.PageStart(0, 10000) == 9800);
Check("PM configured limit", RegressionPolicy.HistoryFirst(10000, 50) == 9950);
Check("PM older overlap", RegressionPolicy.NextPageEnd(0, 10000, 10000, true) == 9900);
Check("PM newer overlap", RegressionPolicy.NextPageEnd(0, 9900, 10000, false) == 10000);
Check("PM oldest bound", RegressionPolicy.NextPageEnd(0, 250, 10000, true) == 200);
Check("PM newest bound", RegressionPolicy.NextPageEnd(0, 9990, 10000, false) == 10000);
Check("PM configured lower bound", RegressionPolicy.PageStart(9950, 10000) == 9950);
foreach (var count in new[] { 0, 1, 199, 200, 201, 250, 1000, 10000 })
foreach (var limit in new[] { 1, 50, 200, 201, 10000 })
{
    int first = RegressionPolicy.HistoryFirst(count, limit), end = count;
    bool ok = true;
    while (true)
    {
        int start = RegressionPolicy.PageStart(first, end);
        if (start < first || end > count || end - start > 200 || start > end) { ok = false; break; }
        if (start == first) break;
        int next = RegressionPolicy.NextPageEnd(first, end, count, true);
        if (next >= end || next <= start) { ok = false; break; }
        end = next;
    }
    while (ok && end < count)
    {
        int next = RegressionPolicy.NextPageEnd(first, end, count, false);
        if (next <= end || RegressionPolicy.PageStart(first, next) > end) { ok = false; break; }
        end = next;
    }
    Check($"PM round trip count={count} limit={limit}", ok && end == count);
}
const long budget = 128L * 1024 * 1024;
Check("texture exact budget", RegressionPolicy.CanReserveTexture(0, budget, budget));
Check("texture reject over budget", !RegressionPolicy.CanReserveTexture(0, budget + 1, budget));
Check("texture reject when full", !RegressionPolicy.CanReserveTexture(budget, 1, budget));
Check("texture reject zero", !RegressionPolicy.CanReserveTexture(0, 0, budget));
Check("texture reject negative", !RegressionPolicy.CanReserveTexture(0, -1, budget));
Check("texture no overflow", !RegressionPolicy.CanReserveTexture(1, long.MaxValue, budget));
Check("texture released capacity", RegressionPolicy.CanReserveTexture(budget - 4096, 4096, budget));

string root = args.Length == 1 ? args[0] : Directory.GetCurrentDirectory();
string Read(string path) => File.ReadAllText(Path.Combine(root, path));
string log = Read("ChatTwo/Ui/ChatLog/ChatLog.Window.cs");
string manager = Read("ChatTwo/MessageManager.cs");
string settings = Read("ChatTwo/Ui/Settings.cs");
string payload = Read("ChatTwo/Ui/Handler/PayloadHandler.cs");
string input = Read("ChatTwo/Ui/Handler/InputHandler.cs");
string native = Read("ChatTwo/GameFunctions/Chat.cs");
string popout = Read("ChatTwo/Ui/Popout.cs");
string emote = Read("ChatTwo/EmoteCache.cs");
string package = Read("PACKAGE-RELEASE.ps1");
string Slice(string s, string start, string end)
{
    int i = s.IndexOf(start, StringComparison.Ordinal);
    int j = i < 0 ? -1 : s.IndexOf(end, i + start.Length, StringComparison.Ordinal);
    return i < 0 || j < 0 ? "" : s[i..j];
}
string apply = Slice(log, "private void ApplyTabWindowChoice()", "internal void AddPopOutsToDraw()");
Check("source guard: manual popout settings", apply.Length > 0 && !apply.Contains("SettingsWindow.IsOpen") && apply.Contains("SyncLiveTabWindow"));
string manual = Slice(manager, "private void DrainManualTell()", "internal void DrainTellPopouts()");
Check("source guard: manual Tell settings", manual.Length > 0 && !manual.Contains("SettingsWindow.IsOpen") && manual.Contains("SyncLiveTabWindow"));
Check("source guard: archived Tell settings", !manager.Contains("Close settings before opening a conversation"));
Check("source guard: settings editor sync", settings.Contains("editable.PopOut = live.PopOut") && settings.Contains("if (created) Mutable.Tabs.Add(live.Clone())"));
Check("source guard: popup entry", payload.Contains("ImGui.Selectable(\"Open tell conversation\")") && !payload.Contains("!InputHandler.Plugin.SettingsWindow.IsOpen && !Sheets.IsInForay()"));
Check("source guard: location direct chat", native.Contains("string.IsNullOrEmpty(addIfNotPresent) && Plugin.Functions.KeybindManager.DirectChat"));
Check("source guard: active input insertion", input.Contains("CallbackAlways && pendingNativeLocations.Count != 0") && input.Contains("data.InsertChars(data.BufTextLen, insertion)"));
Check("source guard: no auto send on location", log.Contains("InputHandler.InsertNativeLocation(nativeText)"));
Check("source guard: idle worker", manager.Contains("WaitHandle.WaitAny(wakeHandles)") && !manager.Contains("Thread.Sleep(1)"));
Check("source guard: wake incoming messages", manager.Contains("if (queued) PendingWake.Set()"));
Check("source guard: PM policy connected", popout.Contains("RegressionPolicy.ResolveHistoryPage(") && popout.Contains("i < end; i++"));
Check("source guard: texture budget connected", emote.Contains("RegressionPolicy.CanReserveTexture(current, bytes, TextureBudget)") && emote.Contains("128L * 1024 * 1024"));
Check("source guard: bounded emote concurrency", emote.Contains("SemaphoreSlim DecodeSlots = new(2, 2)"));
Check("source guard: encoded memory cleared", emote.Contains("RawData = [];"));
Check("source guard: nested ZIP excluded", package.Contains("ChatBeacon/latest.zip") && package.Contains("Remove-Item -LiteralPath $nestedZip"));
Check("source guard: native dependencies preserved", package.Contains("libSkiaSharp.dll") && package.Contains("e_sqlite3.dll"));
Check("pulse short duration", RegressionPolicy.ShouldPulse(true, false, 4999, 1000));
Check("pulse stops at four seconds", !RegressionPolicy.ShouldPulse(true, false, 5000, 1000));
Check("pulse until read", RegressionPolicy.ShouldPulse(true, true, 100000, 1000));
Check("pulse disabled", !RegressionPolicy.ShouldPulse(false, true, 100000, 1000));
Check("pulse missing event", !RegressionPolicy.ShouldPulse(true, true, 100000, 0));
Check("selection forward", RegressionPolicy.SelectionIntersection(2, 9, 4, 12) == (4, 9));
Check("selection backward", RegressionPolicy.SelectionIntersection(9, 2, 4, 12) == (4, 9));
Check("selection across lines", RegressionPolicy.SelectionIntersection(2, 15, 5, 10) == (5, 10));
var outside = RegressionPolicy.SelectionIntersection(0, 3, 5, 10);
Check("selection outside segment", outside.End <= outside.Start);
string config = Read("ChatTwo/Configuration.cs");
Check("source guard: selection opt-in", config.Contains("public bool BeaconDirectTextSelection;") && config.Contains("BeaconDirectTextSelection = other.BeaconDirectTextSelection"));
Check("source guard: bottom placement retained", config.Contains("BeaconBottomTabs = !other.SidebarTabView && other.BeaconBottomTabs") && log.Contains("DrawTabBar(drawHistory: false)"));
Check("source guard: selection in both logs", log.Contains("handler.TextSelection.Begin(tab.Identifier)") && popout.Contains("TextSelection.Begin(Tab.Identifier)"));
string selection = Read("ChatTwo/Ui/Handler/MessageTextSelection.cs");
Check("source guard: privacy selection disabled", selection.Contains("!PlayerUtil.ScreenshotMode") && selection.Contains("if (PlayerUtil.ScreenshotMode ||"));
string store = Read("ChatTwo/MessageStore.cs");
Check("source guard: migration preserves original", !store.Contains("File.Delete(DbPath)") && !manager.Contains("attempting fresh database"));
Check("source guard: WAL-aware backup", store.Contains("Connection.BackupDatabase(backup)"));
Check("source guard: independent SQLite readers", store.Contains("Mode = SqliteOpenMode.ReadOnly") && store.Contains("new MessageEnumerator(command.ExecuteReader(), command, connection)"));
Check("source guard: no forced GC on DB dispose", !store.Contains("GC.Collect()") && !store.Contains("GC.WaitForPendingFinalizers()"));
Check("source guard: writer shutdown closes admission", manager.Contains("acceptingMessages = false") && manager.Contains("if (acceptingMessages) PendingSync.Enqueue"));
Check("source guard: emote catalogue admission", emote.Contains("if (stopping || State is not LoadingState.Unloaded) return;"));
Check("source guard: atomic emote cache writes", emote.Contains("File.Move(tempPath, filePath, overwrite: true)") && emote.Contains("File.Delete(tempPath)"));
Check("source guard: serialized database writes", store.Contains("private readonly object writeGate") && store.Split("lock (writeGate)").Length - 1 == 5);
Check("source guard: superseded history loads discarded", manager.Contains("generation != Volatile.Read(ref historyGeneration)") && manager.Contains("FilterAllTabs(onLogin, receiver, generation)"));
Check("source guard: export readers always disposed", Read("ChatTwo/Ui/DbViewer.cs").Split("await using (var rangeMessageEnumerator").Length - 1 == 2);
var catalogue = new[] { "heart", "wave" };
var blocked = new HashSet<string>(StringComparer.Ordinal) { "wave" };
var blockedSnapshot = new HashSet<string>(blocked, blocked.Comparer);
Check("picker unchanged inputs reuse results", RegressionPolicy.PickerInputsMatch(false, false, "he", "HE", catalogue, catalogue, blockedSnapshot, blocked));
Check("picker changed category rebuilds", !RegressionPolicy.PickerInputsMatch(false, true, "he", "he", catalogue, catalogue, blockedSnapshot, blocked));
Check("picker changed query rebuilds", !RegressionPolicy.PickerInputsMatch(false, false, "he", "wa", catalogue, catalogue, blockedSnapshot, blocked));
Check("picker refreshed catalogue rebuilds", !RegressionPolicy.PickerInputsMatch(false, false, "he", "he", catalogue, new[] { "heart", "wave" }, blockedSnapshot, blocked));
blocked.Add("heart");
Check("picker in-place blocklist mutation rebuilds", !RegressionPolicy.PickerInputsMatch(false, false, "he", "he", catalogue, catalogue, blockedSnapshot, blocked));
Check("picker changed blocklist comparer rebuilds", !RegressionPolicy.PickerInputsMatch(false, false, "he", "he", catalogue, catalogue, blockedSnapshot, new HashSet<string>(blockedSnapshot, StringComparer.OrdinalIgnoreCase)));
Check("picker no previous snapshot rebuilds", !RegressionPolicy.PickerInputsMatch(true, true, "", "", null, null, null, blocked));
var widths = new BoundedRenderCache<int, float>(2);
widths.Store(1, 42f);
widths.Store(2, 84f);
Check("render cache hit", widths.TryGet(1, out var width) && width == 42f);
widths.Store(1, 43f);
Check("render cache replacement preserves entries", widths.Count == 2 && widths.TryGet(1, out width) && width == 43f);
widths.Store(3, 126f);
Check("render cache bounded eviction", widths.Count == 1 && !widths.TryGet(1, out _) && widths.TryGet(3, out width) && width == 126f);
widths.Clear();
Check("render cache releases entries", widths.Count == 0);
var disabledCache = new BoundedRenderCache<int, float>(0);
disabledCache.Store(1, 1f);
Check("render cache zero capacity", disabledCache.Count == 0);
string picker = Read("ChatTwo/Ui/Handler/BeaconEmojiPicker.cs");
Check("source guard: picker cache connected and released", picker.Contains("var entries = GetEntries(regular, filter)") && picker.Contains("if (cachedEntries != null) ReleaseEntries()"));
Check("source guard: private width font and content invalidation", popout.Contains("ReferenceEquals(previousContent, content)") && popout.Contains("cached.FontRevision == revision") && popout.Contains("cached.FontSize == fontSize"));
Check("source guard: PM width cache does not retain pruned message content", popout.Contains("WeakReference<List<Chunk>>") && popout.Contains("cached.Content.TryGetTarget"));
Check("source guard: bounded private measurements", popout.Contains("privateWidths = new(400)") && popout.Contains("privateWidths.Clear()"));
Check("source guard: disabled selection returns before draw work", selection.Contains("if (!enabled)") && selection.Contains("return null;"));
string host = Read("ChatTwo/Http/HostContext.cs");
string sse = Read("ChatTwo/Http/SSEConnection.cs");
string server = Read("ChatTwo/Http/ServerCore.cs");
string routes = Read("ChatTwo/Http/RouteController.cs");
Check("source guard: SSE connection snapshots", host.Contains("lock (lifecycleGate) return readyConnections.ToArray()") && !host.Contains("public readonly List<SSEConnection>"));
Check("source guard: SSE initial snapshot precedes broadcast registration", routes.IndexOf("await HostContext.Core.PrepareNewClient(sse)", StringComparison.Ordinal) < routes.IndexOf("HostContext.ActivateConnection(sse)", StringComparison.Ordinal) && host.Contains("readyConnections.Clear()"));
Check("source guard: SSE admission bounded", host.Contains("eventConnections.Count >= 16"));
Check("source guard: SSE backlog bounded", sse.Contains("BoundedEventQueue<BaseEvent> outbound = new(256)") && sse.Contains("if (!outbound.TryWrite(outgoingEvent)) RequestStop()"));
Check("source guard: SSE no idle polling", sse.Contains("outbound.ReadAllAsync(token)") && !sse.Contains("Task.Delay(10"));
Check("source guard: SSE cleanup on failed preparation", routes.Contains("HostContext.RemoveConnection(sse)") && routes.Contains("await sse.DisposeAsync()"));
Check("source guard: SSE final completion", sse.Contains("ctx.Response.ResponseSent = true;") && sse.Contains("completion.TrySetResult()"));
Check("source guard: no sync bulk history wait", !server.Contains("ReadMessageList().Result"));
Check("source guard: worker late cleanup", manager.Contains("PendingMessageThread.Join()"));
Check("source guard: unread increment atomic", config.Contains("Interlocked.Increment(ref Unread)"));
var events = new BoundedEventQueue<int>(2);
Check("event queue accepts capacity", events.TryWrite(1) && events.TryWrite(2));
Check("event queue rejects overflow without dropping", !events.TryWrite(3));
events.Complete();
Check("event queue rejects writes after close", !events.TryWrite(4));
var received = new List<int>();
await foreach (var value in events.ReadAllAsync(CancellationToken.None)) received.Add(value);
Check("event queue preserves FIFO on overflow", received.SequenceEqual(new[] { 1, 2 }));
var wakingQueue = new BoundedEventQueue<int>(1);
using (var wakeTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(3)))
{
    await using var iterator = wakingQueue.ReadAllAsync(wakeTimeout.Token).GetAsyncEnumerator();
    var waiting = iterator.MoveNextAsync().AsTask();
    Check("event queue idle consumer waits", !waiting.IsCompleted);
    Check("event queue accepts wake event", wakingQueue.TryWrite(42));
    Check("event queue wakes consumer", await waiting && iterator.Current == 42);
    wakingQueue.Complete();
    Check("event queue completes consumer", !await iterator.MoveNextAsync());
}
var cancellationQueue = new BoundedEventQueue<int>(1);
using (var cancel = new CancellationTokenSource())
{
    await using var iterator = cancellationQueue.ReadAllAsync(cancel.Token).GetAsyncEnumerator();
    var waiting = iterator.MoveNextAsync().AsTask();
    cancel.Cancel();
    bool cancelled = false;
    try { await waiting.WaitAsync(TimeSpan.FromSeconds(3)); }
    catch (OperationCanceledException) { cancelled = true; }
    Check("event queue cancellation releases idle reader", cancelled);
}
var concurrentQueue = new BoundedEventQueue<int>(32);
int admitted = 0;
Parallel.For(0, 128, i => { if (concurrentQueue.TryWrite(i)) Interlocked.Increment(ref admitted); });
concurrentQueue.Complete();
var delivered = new HashSet<int>();
await foreach (var value in concurrentQueue.ReadAllAsync(CancellationToken.None)) delivered.Add(value);
Check("event queue concurrent producer bound", admitted == 32 && delivered.Count == 32);
var t0 = DateTimeOffset.FromUnixTimeMilliseconds(1000);
var lowId = Guid.Parse("00000000-0000-0000-0000-000000000001");
var highId = Guid.Parse("00000000-0000-0000-0000-000000000002");
Check("history earlier first", RegressionPolicy.CompareHistory(t0, highId, t0.AddMilliseconds(1), lowId) < 0);
Check("history same millisecond deterministic", RegressionPolicy.CompareHistory(t0, lowId, t0.AddTicks(1), highId) < 0);
Check("history same ID and timestamp equal", RegressionPolicy.CompareHistory(t0, lowId, t0, lowId) == 0);
Check("history prune exact overflow", RegressionPolicy.PruneCount(10001, 10000) == 1);
Check("history prune large batch", RegressionPolicy.PruneCount(20000, 10000) == 10000);
Check("history no prune under limit", RegressionPolicy.PruneCount(5, 10) == 0);
Check("history invalid negative limit safe", RegressionPolicy.PruneCount(5, -1) == 5);
Check("source guard: async timeout owns lock before release", config.Contains("if (!await LockSlim.WaitAsync(millisecondsTimeout)") && config.Contains("throw new TimeoutException"));
Check("source guard: reader lease idempotent", config.Contains("Interlocked.Exchange(ref released, 1) == 0"));
Check("source guard: live delivery independent of history failure", manager.Contains("live delivery will continue") && manager.Contains("pendingMessage.ReceivedAt"));
Check("source guard: deleted rows not resurrected", store.Contains("Deleted = messages.Deleted"));
Check("source guard: stable query order", store.Contains("ORDER BY Date DESC, Id DESC") && store.Contains("ORDER BY Date ASC, Id ASC"));
Check("source guard: newer database schema refused", store.Contains("if (userVersion > 3)"));
Check("source guard: all migrations transactional", store.Split("DatabaseMigration.Apply(Connection,").Length - 1 == 4);
Check("source guard: migration backup retained", !store.Contains("File.Delete($\"{DbPath}-migration-bak\")"));
SQLitePCL.Batteries_V2.Init();
using (var db = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:"))
{
    db.Open();
    long Scalar(string sql)
    {
        using var command = db.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(command.ExecuteScalar());
    }
    DatabaseMigration.Apply(db, 1, "CREATE TABLE history(Id INTEGER PRIMARY KEY, Body TEXT); INSERT INTO history VALUES(1, 'original');");
    Check("SQLite migration commits schema version", Scalar("PRAGMA user_version") == 1);
    Check("SQLite migration commits data", Scalar("SELECT COUNT(*) FROM history") == 1);
    bool migrationFailed = false;
    try
    {
        DatabaseMigration.Apply(db, 2, "ALTER TABLE history ADD COLUMN NewField INTEGER; INSERT INTO history(Id, Body) VALUES(2, 'temporary'); INSERT INTO nonexistent VALUES(1);");
    }
    catch (Microsoft.Data.Sqlite.SqliteException) { migrationFailed = true; }
    Check("SQLite intentional failure propagates", migrationFailed);
    Check("SQLite failure rolls back schema", Scalar("SELECT COUNT(*) FROM pragma_table_info('history') WHERE name='NewField'") == 0);
    Check("SQLite failure rolls back data", Scalar("SELECT COUNT(*) FROM history") == 1);
    Check("SQLite failure preserves schema version", Scalar("PRAGMA user_version") == 1);
    DatabaseMigration.Apply(db, 2, "ALTER TABLE history ADD COLUMN NewField INTEGER;");
    Check("SQLite retry after rollback succeeds", Scalar("PRAGMA user_version") == 2 && Scalar("SELECT COUNT(*) FROM pragma_table_info('history') WHERE name='NewField'") == 1);
}
Check("source guard: history generation verified inside list lock", config.Contains("if (stillCurrent != null && !stillCurrent()) return;") && manager.Contains("AddSortPrune(pendingMessages, MessageDisplayLimit, StillCurrent)"));
using (var db = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:"))
{
    db.Open();
    long Scalar(string sql)
    {
        using var command = db.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(command.ExecuteScalar());
    }
    // Exercise the exact migration SQL from MessageStore on a legacy row.
    string MigrationSql(int version)
    {
        string marker = $"DatabaseMigration.Apply(Connection, {version}, @\"";
        int start = store.IndexOf(marker, StringComparison.Ordinal);
        if (start < 0) throw new InvalidOperationException($"Missing migration {version}");
        start += marker.Length;
        int end = store.IndexOf("\");", start, StringComparison.Ordinal);
        if (end < 0) throw new InvalidOperationException($"Invalid migration {version}");
        return store[start..end];
    }
    DatabaseMigration.Apply(db, 0, MigrationSql(0));
    using (var insert = db.CreateCommand())
    {
        insert.CommandText = "INSERT INTO messages(Id, Receiver, ContentId, Date, Code, Sender, Content, SenderSource, ContentSource, SortCode, ExtraChatChannel) VALUES (X'0102', 99, 88, 1234, 10, X'01', X'02', X'03', X'04', 10, X'00');";
        insert.ExecuteNonQuery();
    }
    Check("legacy schema created with original row", Scalar("SELECT COUNT(*) FROM messages") == 1);
    DatabaseMigration.Apply(db, 1, MigrationSql(1));
    DatabaseMigration.Apply(db, 2, MigrationSql(2));
    DatabaseMigration.Apply(db, 3, MigrationSql(3));
    Check("production migration chain reaches v3", Scalar("PRAGMA user_version") == 3);
    Check("production migration retains legacy row", Scalar("SELECT COUNT(*) FROM messages WHERE Receiver=99 AND Date=1234 AND Content=X'02' AND Deleted=false") == 1);
    Check("production migration preserves channel", Scalar("SELECT ChatType FROM messages") == 10);
    Check("production migration removes obsolete Code", Scalar("SELECT COUNT(*) FROM pragma_table_info('messages') WHERE name='Code'") == 0);
}
// Pinned-page behavior must match in the main window and private windows.
var historyIds = Enumerable.Range(1, 500).Select(i => new Guid(i, 0, 0, new byte[8])).ToArray();
var latest = RegressionPolicy.ResolveHistoryPage(historyIds, 10000, null, 0, static id => id);
Check("shared page latest", latest == (0, 300, 500, (Guid?)null, 499));
var pinnedPage = RegressionPolicy.ResolveHistoryPage(historyIds, 10000, historyIds[299], 299, static id => id);
Check("shared page pinned", pinnedPage.Start == 100 && pinnedPage.End == 300 && pinnedPage.Pin == historyIds[299]);
var appended = historyIds.Append(Guid.NewGuid()).ToArray();
Check("shared page remains pinned after live arrival", RegressionPolicy.ResolveHistoryPage(appended, 10000, pinnedPage.Pin, pinnedPage.Hint, static id => id) == pinnedPage);
var pruned = historyIds.Skip(4).ToArray();
var movedPin = RegressionPolicy.ResolveHistoryPage(pruned, 10000, pinnedPage.Pin, pinnedPage.Hint, static id => id);
Check("shared page finds near shifted pin", movedPin.End == 296 && movedPin.Pin == pinnedPage.Pin);
var heavilyPruned = historyIds.Skip(100).ToArray();
var farPin = RegressionPolicy.ResolveHistoryPage(heavilyPruned, 10000, pinnedPage.Pin, pinnedPage.Hint, static id => id);
Check("shared page finds far shifted pin", farPin.End == 200 && farPin.Pin == pinnedPage.Pin);
var missingPin = RegressionPolicy.ResolveHistoryPage(historyIds, 10000, Guid.Empty, 200, static id => id);
Check("shared page missing pin falls back to oldest retained page", missingPin.Start == 0 && missingPin.End == 200 && missingPin.Pin == historyIds[199]);
var limited = RegressionPolicy.ResolveHistoryPage(historyIds, 50, pinnedPage.Pin, pinnedPage.Hint, static id => id);
Check("shared page reduced limit excludes old pin", limited.First == 450 && limited.Start == 450 && limited.End == 500 && limited.Pin == null);
var emptyPage = RegressionPolicy.ResolveHistoryPage(Array.Empty<Guid>(), 10000, Guid.Empty, 500, static id => id);
Check("shared page empty after clear", emptyPage.Start == 0 && emptyPage.End == 0 && emptyPage.Pin == null);
Check("shared page last pin returns live mode", RegressionPolicy.ResolveHistoryPage(historyIds, 10000, historyIds[^1], 499, static id => id).Pin == null);
Check("shared scroll older wheel", RegressionPolicy.HistoryScrollIntent(true, false, false, true, true, true, false, 1, false, false, false) == (true, false));
Check("shared scroll newer wheel", RegressionPolicy.HistoryScrollIntent(true, false, false, true, true, false, true, -1, false, false, false) == (false, true));
Check("shared scroll drag to edge", RegressionPolicy.HistoryScrollIntent(true, false, false, true, true, true, false, 0, true, true, false) == (true, false));
Check("shared scroll no transition on resize", RegressionPolicy.HistoryScrollIntent(true, false, false, true, true, true, true, 0, false, true, true) == (false, false));
Check("shared scroll no transition on first draw", RegressionPolicy.HistoryScrollIntent(false, false, false, true, true, true, true, 1, true, true, true) == (false, false));
Check("shared scroll no transition restoring", RegressionPolicy.HistoryScrollIntent(true, true, false, true, true, true, true, 1, true, true, true) == (false, false));
Check("shared scroll no transition settling", RegressionPolicy.HistoryScrollIntent(true, false, true, true, true, true, true, -1, true, true, true) == (false, false));
Check("shared scroll cannot pass oldest bound", RegressionPolicy.HistoryScrollIntent(true, false, false, false, true, true, false, 1, false, false, false) == (false, false));
Check("shared scroll cannot pass newest bound", RegressionPolicy.HistoryScrollIntent(true, false, false, true, false, false, true, -1, false, false, false) == (false, false));
string mainMessenger = Read("ChatTwo/Ui/BeaconMessenger.cs");
Check("source guard: both renderers share paging and scroll intent", mainMessenger.Contains("RegressionPolicy.ResolveHistoryPage(") && popout.Contains("RegressionPolicy.ResolveHistoryPage(") && mainMessenger.Contains("RegressionPolicy.HistoryScrollIntent(") && popout.Contains("RegressionPolicy.HistoryScrollIntent("));
Check("source guard: all conversation entry points share defaults", manager.Split("conversation = CreateConversation(").Length - 1 == 3 && manager.Split("conversation = TabsUtil.VanillaTellExclusive").Length - 1 == 1);
Check("source guard: all conversation lookups use same identity rules", manager.Split("var conversation = FindConversation(").Length - 1 == 3);
Check("session live same character and generation", RegressionPolicy.IsLiveSession(42, 42, 5, 5, true));
Check("session old character rejected", !RegressionPolicy.IsLiveSession(42, 43, 5, 5, true));
Check("session same character after relog rejected", !RegressionPolicy.IsLiveSession(42, 42, 5, 6, true));
Check("session logout rejects late delivery", !RegressionPolicy.IsLiveSession(42, 42, 5, 5, false));
Check("session unknown receiver rejected", !RegressionPolicy.IsLiveSession(0, 0, 5, 5, true));
Check("source guard: live message admission checked under lock", config.Contains("if (stillCurrent != null && !stillCurrent()) return false;") && manager.Contains("TryAddLiveMessage(message,") && manager.Contains("SessionGeneration = Volatile.Read(ref sessionGeneration)"));
Check("source guard: duplicate live rows do not broadcast again", manager.Contains("if (added && tab.Identifier == currentTabId && StillCurrent())"));
Check("source guard: layout change preserves selected channel", log.Contains("layout != lastTabLayout") && log.Contains("Plugin.WantedTab = Plugin.LastTab"));
string unicode = "A😀e\u0301👩‍💻Z";
int[] boundaries = System.Globalization.StringInfo.ParseCombiningCharacters(unicode);
for (int i = -1; i <= unicode.Length + 1; i++)
{
    int boundary = RegressionPolicy.TextElementBoundary(unicode, i);
    Check($"Unicode selection boundary {i}", boundary >= 0 && boundary <= Math.Clamp(i, 0, unicode.Length) &&
        (boundary == unicode.Length || boundaries.Contains(boundary)));
}
Check("source guard: clipboard selection respects full message graphemes", selection.Contains("RegressionPolicy.TextElementBoundary(body, nearest)") && selection.Contains("RegressionPolicy.TextElementBoundary(body, start + chunkOffset"));
var random = new Random(20261217);
for (int trial = 0; trial < 64; trial++)
{
    int n = random.Next(0, 1200);
    int limit = random.Next(1, 1200);
    var ids = Enumerable.Range(1, n).Select(i => new Guid(i, 0, 0, new byte[8])).ToList();
    Guid? pin = n == 0 || trial % 3 == 0 ? null : ids[random.Next(n)];
    int hint = random.Next(-20, n + 20);
    if (trial % 4 == 0 && ids.Count > 0) ids.RemoveRange(0, random.Next(ids.Count + 1));
    var page = RegressionPolicy.ResolveHistoryPage(ids, limit, pin, hint, static id => id);
    int first = Math.Max(0, ids.Count - Math.Clamp(limit, 1, 10000));
    int index = pin.HasValue ? ids.IndexOf(pin.Value) : -1;
    int expectedEnd = !pin.HasValue ? ids.Count : index >= first ? index + 1 : Math.Min(ids.Count, first + 200);
    Check($"paging stress {trial}", page.First == first && page.End == expectedEnd &&
        page.Start == Math.Max(first, expectedEnd - 200) && page.Hint == expectedEnd - 1 &&
        page.Pin == (expectedEnd < ids.Count ? ids[expectedEnd - 1] : (Guid?)null));
}
for (int trial = 0; trial < 32; trial++)
{
    int size = random.Next(1, 128);
    var queue = new BoundedEventQueue<int>(size);
    int accepted = 0;
    Parallel.For(0, size * 3, i => { if (queue.TryWrite(i)) Interlocked.Increment(ref accepted); });
    queue.Complete();
    var unique = new HashSet<int>();
    await foreach (var value in queue.ReadAllAsync(CancellationToken.None)) unique.Add(value);
    Check($"concurrent queue stress {trial}", accepted == size && unique.Count == size && !queue.TryWrite(-1));
}
string leftClick = Slice(payload, "private void LeftClickPayload(", "private void ClickLinkPayload(");
Check("source guard: left-click never falls back to context menu", leftClick.Length > 0 && !leftClick.Contains("RightClickPayload(") && !leftClick.Contains("OpenMessageContext("));
Check("source guard: ordinary left-click exits before popup sound", payload.Contains("if (button == ImGuiMouseButton.Left && !CanActivateLink(payload)) return;") &&
    payload.IndexOf("if (button == ImGuiMouseButton.Left && !CanActivateLink(payload)) return;", StringComparison.Ordinal) <
    payload.IndexOf("UIGlobals.PlaySoundEffect(PopupSfx);", payload.IndexOf("public unsafe void Click(", StringComparison.Ordinal), StringComparison.Ordinal));
Check("source guard: map and URL left-click navigation retained", leftClick.Contains("Plugin.GameGui.OpenMapWithMapLink(map)") && leftClick.Contains("WrapperUtil.TryOpenUri(uri.Uri)") && payload.Contains("payload is MapLinkPayload or QuestPayload"));
Check("source guard: right-click bubble menus retained", mainMessenger.Contains("ImGui.IsMouseClicked(ImGuiMouseButton.Right)") && popout.Contains("ImGui.IsMouseClicked(ImGuiMouseButton.Right)") && System.Text.RegularExpressions.Regex.IsMatch(payload, @"case ImGuiMouseButton\.Right:\s+RightClickPayload\(chunk, payload\);"));
var hoverGate = new HoverDwell<object>(150);
var hoverA = new object();
var hoverB = new object();
hoverGate.Observe(hoverA, 1, 1000);
Check("hover no immediate tooltip", hoverGate.Take(1, 1000) == null);
hoverGate.Observe(hoverA, 2, 1100);
Check("hover dwell not yet reached", hoverGate.Take(2, 1100) == null);
hoverGate.Observe(hoverA, 3, 1150);
Check("hover dwell emits candidate", ReferenceEquals(hoverGate.Take(3, 1150), hoverA));
Check("hover emits once per frame", hoverGate.Take(3, 1151) == null);
hoverGate.Observe(hoverA, 4, 1160);
Check("hover stable target remains visible", ReferenceEquals(hoverGate.Take(4, 1160), hoverA));
hoverGate.Observe(hoverB, 5, 1170);
Check("hover changing link restarts dwell", hoverGate.Take(5, 1170) == null);
Check("hover leaving link clears candidate", hoverGate.Take(6, 1500) == null);
hoverGate.Observe(hoverB, 7, 1600);
Check("hover reenter requires new dwell", hoverGate.Take(7, 1600) == null);
hoverGate.Observe(hoverB, 10, 2000);
Check("hover skipped frames reset dwell", hoverGate.Take(10, 2000) == null);
string hoverRenderer = Read("ChatTwo/Util/ImGuiUtil.cs");
Check("source guard: hover deferred until after rows", payload.Contains("hover.Observe(payload,") && payload.Contains("DrawHover(candidate)") && !hoverRenderer.Contains("PayloadBounds"));
Check("source guard: noninteractive tooltip chunks isolated", hoverRenderer.Contains("if (handler == null) return false;"));
Check("source guard: highlight geometry bounded", payload.Contains("highlightFrame != frame") && payload.Contains("highlightBounds.Count < 64") && payload.Contains("highlightMessage = null;"));
Check("source guard: rich tooltip parsing reused", payload.Contains("hoverDescription ??= ChunkUtil.ToChunks") && payload.Contains("hoverName = hoverDescription = null;"));
Check("link preview lightweight default", RegressionPolicy.NormalizeLinkPreviewMode(0) == 0);
Check("link preview detailed retained", RegressionPolicy.NormalizeLinkPreviewMode(1) == 1);
Check("link preview disabled retained", RegressionPolicy.NormalizeLinkPreviewMode(2) == 2);
Check("link preview invalid modes safe", RegressionPolicy.NormalizeLinkPreviewMode(-1) == 0 && RegressionPolicy.NormalizeLinkPreviewMode(99) == 0);
Check("link preview blank label fallback", RegressionPolicy.PreviewLabel("", "External link") == "External link");
Check("link preview normal domain retained", RegressionPolicy.PreviewLabel("example.org", "Link") == "example.org");
Check("link preview long domain bounded", RegressionPolicy.PreviewLabel(new string('x', 200), "Link").Length == 64);
hoverGate.Reset();
Check("hover reset discards pending target", hoverGate.Take(10, 3000) == null);
hoverGate.Observe(hoverA, 11, 3000);
Check("hover reset requires fresh dwell", hoverGate.Take(11, 3000) == null);
string lightweight = Slice(payload, "private void DrawLightweightHover(", "private void DrawHover(");
Check("source guard: lightweight preview bypasses tooltip and native UI", lightweight.Contains("ImGui.GetForegroundDrawList()") && !lightweight.Contains("DoHover(") && !lightweight.Contains("OpenItemTooltip") && !lightweight.Contains("GetFromGameIcon") && !lightweight.Contains("ImGuiUtil.Tooltip"));
Check("source guard: detailed preview explicitly selected", payload.Contains("if (previewMode == 0) DrawLightweightHover(candidate);") && payload.Contains("if (Popup != null || previewMode == 2) candidate = null;"));
Check("source guard: link preview setting copied", config.Contains("BeaconLinkPreviewMode = RegressionPolicy.NormalizeLinkPreviewMode(other.BeaconLinkPreviewMode)"));
Check("source guard: URL hover avoids style lookup", !Slice(payload, "private void HoverUri(", "private static bool CanActivateLink(").Contains("ImGuiUtil.WarningText"));
// The overlay position is pure math, with no Dalamud or ImGui dependencies.
var previewOrigin = new System.Numerics.Vector2(100, 200);
var previewViewport = new System.Numerics.Vector2(800, 600);
var previewSize = new System.Numerics.Vector2(220, 60);
System.Numerics.Vector2 Position(float x, float y) => RegressionPolicy.PlaceLinkPreview(
    new(x, y), new(x + 80, y + 20), previewSize, previewOrigin, previewViewport, 7, 8);
Check("preview aligns with link left edge below", Position(300, 300) == new System.Numerics.Vector2(300, 327));
Check("preview flips above at bottom", Position(300, 750) == new System.Numerics.Vector2(300, 683));
Check("preview stays within right edge", Position(850, 300) == new System.Numerics.Vector2(672, 327));
Check("preview stays within left edge", Position(90, 300) == new System.Numerics.Vector2(108, 327));
Check("preview respects offset viewport", Position(300, 210).Y >= 208);
var oversizedPreview = RegressionPolicy.PlaceLinkPreview(new(30, 30), new(80, 50), new(400, 300), new(0, 0), new(100, 100), 7, 8);
Check("preview oversized viewport clamp is safe", oversizedPreview == new System.Numerics.Vector2(8, 8));
Check("source guard: preview uses hovered link rectangle", payload.Contains("previewAnchorMin = ImGui.GetItemRectMin()") && payload.Contains("previewAnchorMax = ImGui.GetItemRectMax()") && lightweight.Contains("RegressionPolicy.PlaceLinkPreview(") && !lightweight.Contains("ImGui.GetMousePos()"));
Check("source guard: preview text measurements cached per font", lightweight.Contains("previewMeasuredFontSize != fontSize || previewMeasuredRevision != revision") && payload.Contains("previewMeasuredFontSize = -1f;"));
Check("source guard: preview theme uses live palette without style lookup", lightweight.Contains("Plugin.Config.BeaconAccent") && !lightweight.Contains("StyleModel") && !lightweight.Contains("BeginTooltip"));
Check("source guard: preview font revision uses plugin instance", lightweight.Contains("InputHandler.Plugin.FontManager.FontRevision") && !lightweight.Contains("int revision = Plugin.FontManager"));
string contextRequest = Slice(payload, "private void RightClickPayload(", "internal void OpenMessageContext(");
string contextDraw = Slice(payload, "private unsafe void DrawPopups()", "private void Integrations(");
Check("source guard: right click queues original context without sound or popup", contextRequest.Contains("contextOpenRequested = true;") && !contextRequest.Contains("ImGui.OpenPopup") && !contextRequest.Contains("PlaySoundEffect"));
Check("source guard: popup opens and draws under same scope", contextDraw.Contains("ImGui.OpenPopup(PopupId)") && contextDraw.Contains("ImRaii.Popup(PopupId)") && contextDraw.Contains("probe.RecordPopup("));
Check("source guard: original context actions remain directly available", contextDraw.Contains("ContextFooter(drawn, chunk)") && contextDraw.Contains("Integrations(chunk, payload)") && !payload.Contains("More actions..."));
Check("source guard: context lifetime reset on tab changes", log.Contains("handler.BeginContextFrame(tab.Identifier)") && popout.Contains("BeginContextFrame(Tab.Identifier)"));
string popupDiagnostics = Read("ChatTwo/BeaconPerformance.cs");
Check("source guard: empty diagnostic is one shot", contextDraw.Contains("emptyContext = probe.ConsumeEmptyProbe()") && popupDiagnostics.Contains("EmptyNext = false;"));
Check("source guard: empty popup bypasses content generation", contextDraw.IndexOf("if (emptyContext)", StringComparison.Ordinal) < contextDraw.IndexOf("switch (payload)", StringComparison.Ordinal) && contextDraw.Contains("Context popup timing test"));
Check("source guard: viewport comparison recorded", contextDraw.Contains("ImGui.GetWindowViewport().Handle != parentViewport") && popupDiagnostics.Contains("SeparateViewport = separateViewport;"));
Check("source guard: context popup pinned to owning viewport", contextDraw.Contains("ImGui.SetNextWindowViewport(parentViewport->ID)") && contextDraw.IndexOf("ImGui.SetNextWindowViewport", StringComparison.Ordinal) < contextDraw.IndexOf("ImRaii.Popup(PopupId)", StringComparison.Ordinal));
Check("source guard: delayed popup hitches sampled over eight draw intervals", popupDiagnostics.Contains("FollowingLimit = 8") && popupDiagnostics.Contains("PeakFollowingIntervalMs = Math.Max") && popupDiagnostics.Contains("FollowingSamples >= FollowingLimit"));
string submenu = Slice(payload, "private unsafe ImRaii.MenuDisposable ContextMenu(", "private void Integrations(");
Check("source guard: all context submenus pinned via one helper", submenu.Contains("ImGui.SetNextWindowViewport(contextViewportId)") && submenu.Contains("ImRaii.Menu(label)") && payload.Split("ImRaii.Menu(").Length - 1 == 1 && payload.Split("ContextMenu(").Length - 1 == 7);
Check("source guard: submenu viewport diagnostic", submenu.Contains("RecordSubmenu(") && popupDiagnostics.Contains("SubmenuSeparateViewport |= separateViewport"));
Check("source guard: popup interaction hitch measured beyond initial eight frames", popupDiagnostics.Contains("if (contextVisibleLastDraw)") && popupDiagnostics.Contains("PeakContextIntervalMs = Math.Max"));
Check("source guard: selection submenu text cached and privacy invalidated", payload.Contains("contextSelectionText == null || contextSelectionScreenshotMode != PlayerUtil.ScreenshotMode") && payload.Contains("contextSelectionBytes = System.Text.Encoding.UTF8.GetByteCount(contextSelectionText) + 1"));
string sharedTooltip = Slice(hoverRenderer, "public static void Tooltip(string tooltip)", "public static SingleFontChooserDialog?");
Check("source guard: shared tooltip pinned to current viewport", sharedTooltip.Contains("PinNextWindowToCurrentViewport();") && hoverRenderer.Contains("ImGui.SetNextWindowViewport(viewport->ID)"));
Check("source guard: emoji picker and image preview pinned", picker.Replace("\r\n", "\n").Contains("PinNextWindowToCurrentViewport();\n        using var popup = ImRaii.Popup") && picker.Replace("\r\n", "\n").Contains("PinNextWindowToCurrentViewport();\n                            using var tip = ImRaii.Tooltip()"));
Check("source guard: channel popups pinned in both chat windows", log.Replace("\r\n", "\n").Contains("PinNextWindowToCurrentViewport();\n        using (var popup = ImRaii.Popup(ChatChannelPicker))") && popout.Replace("\r\n", "\n").Contains("PinNextWindowToCurrentViewport();\n        using (var popup = ImRaii.Popup(ChatChannelPicker))"));
Check("source guard: lock toggle updates live setting and defers save", log.Contains("Plugin.SettingsWindow.SyncChatMovement(!canMove);") && Slice(log, "id: \"main-chat-position-lock\"", "FontAwesomeIcon.Cog").Contains("Plugin.DeferredSaveFrames = 60;"));
string pluginSave = Read("ChatTwo/Plugin.cs");
Check("source guard: pending configuration flushed on unload", pluginSave.Contains("if (initialized && DeferredSaveFrames >= 0)") && pluginSave.Contains("ChatBeacon deferred configuration save took"));
Check("source guard: auto translate popup pinned", Read("ChatTwo/Ui/Handler/AutoCompleteHandler.cs").Contains("PinNextWindowToCurrentViewport();"));
Check("source guard: draft tooltips pinned", input.Split("ImGuiUtil.PinNextWindowToCurrentViewport();").Length - 1 >= 2);
string sidebarSettings = Read("ChatTwo/Ui/SettingsTabs/BeaconPage.cs");
string sidebarCommands = Read("ChatTwo/Plugin.cs");
Check("source guard: sidebar search defaults hidden", config.Contains("public bool BeaconShowSidebarSearch = false;") && config.Contains("BeaconShowSidebarSearch = other.BeaconShowSidebarSearch;"));
Check("source guard: sidebar conversations defaults hidden", config.Contains("public bool BeaconShowSidebarConversations = false;") && config.Contains("BeaconShowSidebarConversations = other.BeaconShowSidebarConversations;"));
Check("source guard: sidebar buttons independently gated", log.Contains("Plugin.Config.BeaconShowSidebarSearch && ImGui.Button(\"Search chat\"") && log.Contains("Plugin.Config.BeaconShowSidebarConversations && ImGui.Button(\"Find conversations\""));
Check("source guard: both sidebar toggles exposed in settings", sidebarSettings.Contains("ref c.BeaconShowSidebarSearch") && sidebarSettings.Contains("ref c.BeaconShowSidebarConversations"));
Check("source guard: search commands unaffected by sidebar visibility", sidebarCommands.Contains("Commands.Register(\"/cbsearch\", \"Search current chat tab.\").Execute += (_, _) => Search.Toggle();") && sidebarCommands.Contains("Commands.Register(\"/cbconversations\", \"Search saved private conversations.\").Execute += (_, _) => Archive.Toggle();"));
// Exercise the actual diagnostic implementation with synthetic monotonic clocks.
var popupProbe = new ChatTwo.ContextPopupProbe();
long Clock(int milliseconds) => (long)(milliseconds * (System.Diagnostics.Stopwatch.Frequency / 1000.0));
bool Near(double actual, double expected) => Math.Abs(actual - expected) < .01;
void RecordProbe(bool opening, int ms, int duration, bool separate = false)
{
    popupProbe.RecordPopup(opening, "Message", Clock(ms), Clock(ms+1), Clock(ms+2),
        Clock(ms+3), Clock(ms+4), Clock(ms+5), Clock(ms+duration), separate);
}
Check("popup probe starts empty", popupProbe.OpenCount == 0 && !popupProbe.HasNextFrame && !popupProbe.ConsumeEmptyProbe());
popupProbe.EmptyNext = true;
Check("popup empty test consumed once", popupProbe.ConsumeEmptyProbe() && !popupProbe.ConsumeEmptyProbe());
popupProbe.BeginDraw(Clock(100));
RecordProbe(true, 101, 6);
popupProbe.EndDraw(Clock(100), Clock(108));
Check("popup probe opening phases", popupProbe.OpenCount == 1 && Near(popupProbe.PopupMs, 6) && Near(popupProbe.OpenMs, 1) && Near(popupProbe.BeginMs, 1) && Near(popupProbe.FooterMs, 1) && Near(popupProbe.EndMs, 1));
Check("popup probe callback duration", Near(popupProbe.CallbackMs, 8) && !popupProbe.HasNextFrame);
popupProbe.BeginDraw(Clock(120));
Check("popup probe next interval separates callback", popupProbe.HasNextFrame && Near(popupProbe.NextFrameIntervalMs, 20) && Near(popupProbe.OutsideCallbackMs, 12));
popupProbe.RecordSubmenu(false);
popupProbe.RecordSubmenu(true);
popupProbe.RecordSubmenu(false);
Check("popup probe records any separate submenu", popupProbe.SubmenuDraws == 3 && popupProbe.SubmenuSeparateViewport);
RecordProbe(false, 121, 9);
popupProbe.EndDraw(Clock(120), Clock(131));
Check("popup probe peak draw retains opening", Near(popupProbe.PeakPopupMs, 9) && Near(popupProbe.PopupMs, 6));
for (int sample = 2; sample <= 8; sample++)
{
    int time = 100 + sample * 20;
    popupProbe.BeginDraw(Clock(time));
    RecordProbe(false, time+1, 6);
    popupProbe.EndDraw(Clock(time), Clock(time+8));
}
Check("popup probe eight interval limit", popupProbe.FollowingSamples == 8 && Near(popupProbe.PeakFollowingIntervalMs, 20));
popupProbe.BeginDraw(Clock(340));
Check("popup probe detects delayed interaction hitch", popupProbe.FollowingSamples == 8 && Near(popupProbe.PeakContextIntervalMs, 80) && Near(popupProbe.PeakFollowingIntervalMs, 20));
popupProbe.EndDraw(Clock(340), Clock(341));
popupProbe.BeginDraw(Clock(500));
Check("popup probe stops interaction sampling on close", Near(popupProbe.PeakContextIntervalMs, 80));
RecordProbe(true, 501, 6);
popupProbe.EndDraw(Clock(500), Clock(508));
Check("popup probe resets on new opening", popupProbe.OpenCount == 2 && popupProbe.SubmenuDraws == 0 && !popupProbe.SubmenuSeparateViewport && popupProbe.FollowingSamples == 0 && !popupProbe.HasNextFrame && Near(popupProbe.PeakContextIntervalMs, 0));
string gifChunks = Read("ChatTwo/Ui/Handler/ChunkHandler.cs");
string gifPreview = Read("ChatTwo/Ui/InputPreview.cs");
string stableSlot = Slice(emote, "protected static void SubmitTexture(", "public virtual void Draw(");
string gifDraw = Slice(emote, "public sealed class ImGuiGif", "public override void InnerDispose()");
Check("source guard: stable emote item registered before drawing pixels", stableSlot.Contains("ImGui.Dummy(size);") && stableSlot.Contains("AddImage(texture.Handle, ImGui.GetItemRectMin(), ImGui.GetItemRectMax())"));
Check("source guard: fixed chat emote slot for static and animated images", gifChunks.Contains("image.Draw(emoteSize, stableSlot: true)") && gifPreview.Contains("image.Draw(emoteSize, stableSlot: true)"));
Check("source guard: temporary budget denial preserves slot", gifChunks.Contains("!image.Failed || image.BudgetDenied") && gifPreview.Contains("!image.Failed || image.BudgetDenied"));
Check("source guard: gif slot still registered if texture unavailable", gifDraw.Contains("SubmitTexture(null, size, stableSlot);") && gifDraw.Contains("SubmitTexture(Frames[DisplayFrame].Texture, size, stableSlot)"));
Check("source guard: repeated gif instances use same frame", gifDraw.Contains("if (GlobalFrameCount != frameCount)") && gifDraw.Contains("DisplayFrame = CurrentFrame;") && gifDraw.Contains("Frames[DisplayFrame].Texture"));
Console.WriteLine($"Regression summary: {passed} passed, {failed} failed.");
return failed == 0 ? 0 : 1;
