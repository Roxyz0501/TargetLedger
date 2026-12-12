using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace TargetLedger;

internal sealed record HistoryPage(DateOnly? Date, string Search, int Number, TargetSession[] Rows, bool HasNext, DateOnly[] Dates);

// Only completed sessions enter this queue. No timer or worker survives an idle queue.
internal sealed class HistoryStore(string root, Action<TargetSession, long>? committed = null,
    Action? notificationFailed = null) : IDisposable
{
    private const int Capacity = 2048, Batch = 64, DelayMs = 500, PageSize = 50;
    private const string DateFormat = "yyyy-MM-dd";
    private readonly object gate = new();
    private readonly record struct Pending(TargetSession Row, long Tick, long Route);
    private readonly Queue<Pending> pending = new();
    private Task? writer, reader;
    private TaskCompletionSource? wake;
    private bool stopping, flushing;
    private long revision;
    private volatile string? writeError, readError;
    private volatile HistoryPage? page;
    private volatile int generation;
    private Query? requested;
    private long requestedRevision = -1;
    private DateOnly[]? dates;

    public bool Failed => writeError != null;
    public bool ReadFailed => readError != null;
    public string? WriteError => writeError;
    public string? ReadError => readError;
    public HistoryPage? Page => page;
    public bool Loading { get { lock (gate) return reader != null; } }
    public long Revision => Interlocked.Read(ref revision);

    private string PathFor(DateOnly day) => Path.Combine(root, day.ToString(DateFormat, CultureInfo.InvariantCulture) + ".sqlite");
    private static string Terms(TargetSession row) =>
        string.Join('\n', row.Player, row.Owner, row.From.Map, row.To.Map).ToUpperInvariant();

    public bool TryAdd(TargetSession session, long route = 0)
    {
        lock (gate)
        {
            if (stopping || pending.Count >= Capacity) return false;
            pending.Enqueue(new(session, Environment.TickCount64, route));
            if (!Failed) writer ??= Task.Run(WriteLoop);
            if (pending.Count >= Batch) wake?.TrySetResult();
            return true;
        }
    }

    public void Retry()
    {
        lock (gate)
        {
            if (stopping || !Failed) return;
            writeError = null;
            writer ??= Task.Run(WriteLoop);
        }
    }

    public void Flush()
    {
        Task? task;
        lock (gate)
        {
            if (writer == null) return;
            flushing = true;
            wake?.TrySetResult();
            task = writer;
        }
        task.GetAwaiter().GetResult();
    }

    private async Task WriteLoop()
    {
        while (true)
        {
            TaskCompletionSource? signal;
            long remaining;
            lock (gate)
            {
                if (pending.Count == 0 || Failed)
                {
                    flushing = false;
                    writer = null;
                    return;
                }
                remaining = pending.Peek().Tick + DelayMs - Environment.TickCount64;
                signal = wake = !stopping && !flushing && pending.Count < Batch && remaining > 0
                    ? new(TaskCreationOptions.RunContinuationsAsynchronously) : null;
            }
            if (signal != null)
            {
                using var timer = new Timer(_ => signal.TrySetResult(), null, remaining, Timeout.Infinite);
                await signal.Task.ConfigureAwait(false);
            }
            Pending[] batch;
            lock (gate)
            {
                wake = null;
                batch = pending.Take(Batch).ToArray();
            }
            var saved = false;
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    Directory.CreateDirectory(root);
                    var groups = batch.ToLookup(item => DateOnly.FromDateTime(item.Row.Start.DateTime), item => item.Row);
                    foreach (var group in groups)
                    {
                        using var db = new DailyFile(PathFor(group.Key), writable: true);
                        db.Insert(group);
                    }
                    lock (gate)
                    {
                        foreach (var _ in batch) pending.Dequeue();
                        if (dates != null && groups.Any(group => !dates.Contains(group.Key)))
                            dates = dates.Union(groups.Select(group => group.Key)).OrderDescending().ToArray();
                        else if (requestedRevision == revision && requested is { } selected && reader == null && !ReadFailed)
                        {
                            // A new session outside the selected day or filter cannot change this page.
                            string term = selected.Search.Trim().ToUpperInvariant();
                            if (!groups.Any(group => (selected.Date == null || selected.Date == group.Key) &&
                                    (term.Length == 0 || group.Any(row => Terms(row).Contains(term, StringComparison.Ordinal)))))
                                requestedRevision++;
                        }
                        Interlocked.Increment(ref revision);
                    }
                    saved = true;
                    break;
                }
                catch (Exception ex)
                {
                    if (attempt == 3) { writeError = ex.Message; break; }
                    await Task.Delay(125 * attempt).ConfigureAwait(false);
                }
            }
            // Keep the notification boundary outside the transaction and its retry loop.
            // A partial multi-day commit cannot produce a duplicate notification.
            if (saved && committed != null)
            {
                try
                {
                    foreach (var item in batch)
                        if (item.Route != 0) committed(item.Row, item.Route);
                }
                catch (Exception)
                {
                    // Optional delivery must never terminate the local history writer.
                    notificationFailed?.Invoke();
                }
            }
        }
    }

    private readonly record struct Query(DateOnly? Date, string Search, int Number);
    private readonly record struct Cursor(DateOnly Day, long Before);
    private sealed record Cached(Query Query, HistoryPage Result, Cursor Next, long Expires);
    // Accessed only by the single reader. Adjacent pages seek directly from the last result.
    private readonly List<Cached> cache = [];
    private long cacheRevision = -1;

    public void Request(DateOnly? date, string search, int page)
    {
        var query = new Query(date, search, Math.Max(0, page));
        lock (gate)
        {
            if (stopping || (requested == query && (requestedRevision == revision || ReadFailed))) return;
            requested = query;
            StartRead();
        }
    }

    public void Refresh()
    {
        lock (gate)
        {
            if (stopping) return;
            dates = null;
            if (requested != null) StartRead();
        }
    }

    private void StartRead()
    {
        requestedRevision = revision;
        readError = null;
        generation++;
        reader ??= Task.Run(ReadLoop);
    }

    private async Task ReadLoop()
    {
        while (true)
        {
            Query query;
            int serial;
            long version;
            lock (gate)
            {
                if (stopping) { reader = null; return; }
                query = requested!.Value;
                serial = generation;
                version = requestedRevision;
                if (version != cacheRevision || dates == null) cache.Clear();
                cacheRevision = version;
            }
            HistoryPage? result = null;
            string? error = null;
            for (int attempt = 1; serial == generation; attempt++)
            {
                try
                {
                    result = Read(query, serial, version);
                    break;
                }
                catch (Exception ex)
                {
                    if (attempt == 3) { error = ex.Message; break; }
                    await Task.Delay(125 * attempt).ConfigureAwait(false);
                }
            }
            lock (gate)
            {
                if (serial != generation) continue;
                readError = error;
                if (result != null) page = result;
                reader = null;
                return;
            }
        }
    }

    private HistoryPage? Read(Query query, int serial, long version)
    {
        DateOnly[]? days;
        lock (gate) days = dates;
        if (days == null)
        {
            List<DateOnly> found = [];
            try
            {
                foreach (var file in Directory.EnumerateFiles(root, "*.sqlite"))
                {
                    if (serial != generation) return null;
                    if (DateOnly.TryParseExact(Path.GetFileNameWithoutExtension(file), DateFormat, CultureInfo.InvariantCulture,
                            DateTimeStyles.None, out var day)) found.Add(day);
                }
            }
            catch (DirectoryNotFoundException) { /* No completed sessions yet. */ }
            days = found.OrderDescending().ToArray();
            lock (gate) if (generation == serial && version == revision) dates = days;
        }
        long now = Environment.TickCount64;
        cache.RemoveAll(item => item.Expires <= now);
        if (cache.Find(item => item.Query == query) is { } hit) return hit.Result;
        var previous = query with { Number = query.Number - 1 };
        var anchor = cache.Find(item => item.Query == previous && item.Result.HasNext)?.Next;
        long skip = anchor == null ? (long)query.Number * PageSize : 0;
        List<TargetSession> rows = new(PageSize);
        Cursor next = default;
        string term = query.Search.Trim().ToUpperInvariant();
        bool more = false;
        foreach (var day in days)
        {
            if (serial != generation) return null;
            if (query.Date != null && query.Date != day || anchor != null && day > anchor.Value.Day) continue;
            using var db = new DailyFile(PathFor(day), writable: false);
            long before = anchor?.Day == day ? anchor.Value.Before : long.MaxValue;
            if (skip > 0)
            {
                long count = db.Count(term);
                if (skip >= count) { skip -= count; continue; }
            }
            foreach (var row in db.Select(term, before, PageSize + 1 - rows.Count, skip))
            {
                if (rows.Count == PageSize) { more = true; break; }
                rows.Add(JsonSerializer.Deserialize<TargetSession>(row.Body) ?? throw new InvalidDataException("Empty session"));
                next = new(day, row.Id);
            }
            if (more) break;
            skip = 0;
        }
        var result = new HistoryPage(query.Date, query.Search, query.Number, rows.ToArray(), more, days);
        if (cache.Count >= 6) cache.RemoveAt(0);
        cache.Add(new(query, result, next, now + 120_000));
        return result;
    }

    public void Dispose()
    {
        Task? readTask;
        lock (gate)
        {
            stopping = true;
            generation++;
            readTask = reader;
        }
        Flush();
        readTask?.GetAwaiter().GetResult();
    }

    // SQLite is part of Windows. A rollback journal protects each batch across interruptions.
    // Opening a page never creates a database. The unique event ID makes a replay after
    // an ambiguous commit, including a partially committed multi-day batch, idempotent.
    private sealed class DailyFile : IDisposable
    {
        private const string Library = "winsqlite3.dll";
        private readonly nint handle;
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_open_v2([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out nint db, int flags, nint vfs);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_busy_timeout(nint db, int milliseconds);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_prepare16_v2(nint db, [MarshalAs(UnmanagedType.LPWStr)] string sql, int bytes, out nint stmt, nint tail);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_bind_text16(nint stmt, int index, [MarshalAs(UnmanagedType.LPWStr)] string value, int length, nint destructor);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_bind_int64(nint stmt, int index, long value);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_step(nint stmt);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_reset(nint stmt);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        private static extern long sqlite3_column_int64(nint stmt, int index);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        private static extern nint sqlite3_column_text16(nint stmt, int index);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_finalize(nint stmt);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_close(nint db);

        public DailyFile(string path, bool writable)
        {
            // Allow SQLite to roll back an interrupted writer's hot journal on the next
            // open. Without CREATE, querying a missing date can never create a file.
            const int ReadWrite = 2, Create = 4;
            try
            {
                Check(sqlite3_open_v2(path, out handle, writable ? ReadWrite | Create : ReadWrite, 0));
                Check(sqlite3_busy_timeout(handle, 125));
            }
            catch { Dispose(); throw; }
        }

        private static void Check(int rc, int expected = 0)
        {
            if (rc != expected) throw new IOException($"SQLite error {rc}");
        }

        private nint Prepare(string sql, bool allowUninitialized = false)
        {
            int rc = sqlite3_prepare16_v2(handle, sql, -1, out var stmt, 0);
            // A crash before the first COMMIT can leave a valid database with no schema.
            // Never hide a malformed or incompatible file as an empty day.
            if (allowUninitialized && rc == 1)
            {
                var schema = Prepare("SELECT 1 FROM sqlite_master LIMIT 1");
                try { if (sqlite3_step(schema) == 101) return 0; }
                finally { sqlite3_finalize(schema); }
            }
            Check(rc);
            return stmt;
        }

        private static void Bind(nint stmt, int index, string text) => Check(sqlite3_bind_text16(stmt, index, text, -1, -1));
        private void Execute(string sql)
        {
            var stmt = Prepare(sql);
            try { Check(sqlite3_step(stmt), 101); }
            finally { sqlite3_finalize(stmt); }
        }

        public void Insert(IEnumerable<TargetSession> sessions)
        {
            Execute("BEGIN IMMEDIATE");
            Execute("CREATE TABLE IF NOT EXISTS sessions (event TEXT UNIQUE NOT NULL, terms TEXT NOT NULL, body TEXT NOT NULL)");
            var stmt = Prepare("INSERT OR IGNORE INTO sessions VALUES (?, ?, ?)");
            try
            {
                foreach (var row in sessions)
                {
                    Bind(stmt, 1, row.Id.ToString("N"));
                    Bind(stmt, 2, Terms(row));
                    Bind(stmt, 3, JsonSerializer.Serialize(row));
                    Check(sqlite3_step(stmt), 101);
                    Check(sqlite3_reset(stmt));
                }
            }
            finally { sqlite3_finalize(stmt); }
            Execute("COMMIT"); // Any failure rolls back on close.
        }

        public long Count(string term)
        {
            var stmt = Prepare("SELECT COUNT(*) FROM sessions" + (term.Length == 0 ? "" : " WHERE instr(terms, ?1)"), true);
            if (stmt == 0) return 0;
            try
            {
                if (term.Length > 0) Bind(stmt, 1, term);
                Check(sqlite3_step(stmt), 100);
                return sqlite3_column_int64(stmt, 0);
            }
            finally { sqlite3_finalize(stmt); }
        }

        public IEnumerable<(long Id, string Body)> Select(string term, long before, int limit, long skip)
        {
            var stmt = Prepare("SELECT rowid, body FROM sessions WHERE rowid < ?1" +
                (term.Length == 0 ? "" : " AND instr(terms, ?4)") + " ORDER BY rowid DESC LIMIT ?2 OFFSET ?3", true);
            if (stmt == 0) yield break;
            try
            {
                Check(sqlite3_bind_int64(stmt, 1, before));
                Check(sqlite3_bind_int64(stmt, 2, limit));
                Check(sqlite3_bind_int64(stmt, 3, skip));
                if (term.Length > 0) Bind(stmt, 4, term);
                int rc;
                while ((rc = sqlite3_step(stmt)) == 100)
                    yield return (sqlite3_column_int64(stmt, 0), Marshal.PtrToStringUni(sqlite3_column_text16(stmt, 1))!);
                Check(rc, 101);
            }
            finally { sqlite3_finalize(stmt); }
        }
        public void Dispose() { if (handle != 0) sqlite3_close(handle); }
    }
}
