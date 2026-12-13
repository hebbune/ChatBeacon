using ChatTwo.Code;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using MessagePack;
using Microsoft.Data.Sqlite;

namespace ChatTwo;

/// <summary>Local, read-only archive; uses independent connections rather than the live writer.</summary>
internal static class BeaconConversationArchive
{
    internal sealed record Contact(string Name, uint World, long LastDate, long Count, byte[][] Senders, ulong Receiver = 0);
    internal sealed record Entry(DateTimeOffset Date, bool Outgoing, string Text);
    internal sealed record DirectoryResult(Contact[] Contacts, long Unidentified);
    internal sealed record Page(Entry[] Entries, bool HasOlder);
    internal const int PageSize = 100;

    private static SqliteConnection Open(string path)
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false, DefaultTimeout = 5
        }.ToString());
        try { db.Open(); return db; }
        catch { db.Dispose(); throw; }
    }

    private static void BindReceiver(SqliteCommand cmd, ulong receiver, bool bindReceiver = true)
    {
        if (bindReceiver) cmd.Parameters.AddWithValue("$receiver", receiver);
        cmd.Parameters.AddWithValue("$incoming", (int)ChatType.TellIncoming);
        cmd.Parameters.AddWithValue("$outgoing", (int)ChatType.TellOutgoing);
        cmd.CommandTimeout = 30;
    }

    internal static DirectoryResult List(string path, ulong receiver, string selfName, uint selfWorld, CancellationToken token, bool includeOtherCharacters = false)
    {
        using var db = Open(path);
        using var cmd = db.CreateCommand();
        // Cross-character browsing is explicit and read-only. Keep each local
        // character's contact separate, even if the other player is identical.
        cmd.CommandText = @"
            SELECT SenderSource, MAX(Date), COUNT(*), Receiver
            FROM messages
            WHERE " + (includeOtherCharacters ? "Receiver <> 0" : "Receiver = $receiver") + @"
            AND Deleted = false AND ChatType IN ($incoming, $outgoing)
            GROUP BY Receiver, SenderSource";
        BindReceiver(cmd, receiver, !includeOtherCharacters);
        var groups = new Dictionary<(ulong Owner, string Name, uint World), (string Name, long Last, long Count, List<byte[]> Blobs)>();
        long unidentified = 0;
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            token.ThrowIfCancellationRequested();
            long count = reader.GetInt64(2);
            try
            {
                if (reader.IsDBNull(0)) { unidentified += count; continue; }
                var blob = reader.GetFieldValue<byte[]>(0);
                var source = MessagePackSerializer.Deserialize<SeString>(blob, MessageStore.MsgPackOptions);
                var owner = (ulong)reader.GetInt64(3);
                var candidates = source.Payloads.OfType<PlayerPayload>()
                    .Where(p => !string.IsNullOrWhiteSpace(p.PlayerName) && p.World.RowId != 0 &&
                        !(owner == receiver && p.World.RowId == selfWorld && string.Equals(p.PlayerName, selfName, StringComparison.OrdinalIgnoreCase)))
                    .DistinctBy(p => (p.PlayerName.ToUpperInvariant(), p.World.RowId)).Take(2).ToArray();
                if (candidates.Length != 1) { unidentified += count; continue; }
                var person = candidates[0];
                var key = (owner, person.PlayerName.ToUpperInvariant(), person.World.RowId);
                var date = reader.GetInt64(1);
                if (!groups.TryGetValue(key, out var existing))
                    existing = (person.PlayerName, date, 0, new List<byte[]>());
                existing.Blobs.Add(blob);
                groups[key] = (existing.Name, Math.Max(existing.Last, date), existing.Count + count, existing.Blobs);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                unidentified += count;
            }
        }
        return new DirectoryResult(groups.Select(kv => new Contact(kv.Value.Name, kv.Key.World, kv.Value.Last,
            kv.Value.Count, kv.Value.Blobs.ToArray(), kv.Key.Owner)).OrderByDescending(c => c.LastDate).ToArray(), unidentified);
    }

    // TEMP tables are connection-local; the main database is opened read-only.
    // This avoids SQLite's bound-parameter limit even with many historical sender encodings.
    private static void PrepareContact(SqliteConnection db, Contact contact, CancellationToken token)
    {
        using var create = db.CreateCommand();
        create.CommandText = "CREATE TEMP TABLE cb_contact_sender (SenderSource BLOB PRIMARY KEY) WITHOUT ROWID";
        create.ExecuteNonQuery();
        using var transaction = db.BeginTransaction(deferred: true);
        using var insert = db.CreateCommand();
        insert.Transaction = transaction;
        insert.CommandText = "INSERT OR IGNORE INTO cb_contact_sender VALUES ($sender)";
        var parameter = insert.Parameters.Add("$sender", SqliteType.Blob);
        foreach (var blob in contact.Senders)
        {
            token.ThrowIfCancellationRequested();
            parameter.Value = blob;
            insert.ExecuteNonQuery();
        }
        transaction.Commit();
    }

    private const string Where = @" FROM messages m
        WHERE m.Receiver = $receiver AND m.Deleted = false AND m.ChatType IN ($incoming, $outgoing)
        AND m.SenderSource IN (SELECT SenderSource FROM temp.cb_contact_sender)
        ORDER BY m.Date DESC, m.Id DESC LIMIT $limit OFFSET $offset";

    internal static Page ReadPage(string path, ulong receiver, Contact contact, int page, CancellationToken token)
    {
        using var db = Open(path);
        PrepareContact(db, contact, token);
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT m.Date, m.ChatType, m.ContentSource" + Where.Replace("ORDER BY", "AND m.Date <= $asOf ORDER BY");
        cmd.Parameters.AddWithValue("$asOf", contact.LastDate);
        BindReceiver(cmd, receiver);
        cmd.Parameters.AddWithValue("$limit", PageSize + 1);
        cmd.Parameters.AddWithValue("$offset", (long)Math.Max(0, page) * PageSize);
        using var reader = cmd.ExecuteReader();
        var results = new List<Entry>();
        bool older = false;
        while (reader.Read())
        {
            token.ThrowIfCancellationRequested();
            if (results.Count == PageSize) { older = true; break; }
            var date = DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(0));
            var outgoing = reader.GetInt32(1) == (int)ChatType.TellOutgoing;
            string text;
            try { text = MessagePackSerializer.Deserialize<SeString>(reader.GetFieldValue<byte[]>(2), MessageStore.MsgPackOptions).TextValue; }
            catch { text = "[This saved message could not be decoded.]"; }
            results.Add(new Entry(date, outgoing, text));
        }
        results.Reverse();
        return new Page(results.ToArray(), older);
    }

    // Restore a single conversation independently of the global chat history limit.
    // Find all stored encodings of the same linked name/world before applying LIMIT.
    internal static Message[] ReadConversation(string path, ulong receiver, string name, uint world, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var db = Open(path);
        using var cmd = db.CreateCommand();
        cmd.CommandText = @"SELECT DISTINCT SenderSource FROM messages
            WHERE Receiver = $receiver AND Deleted = false AND ChatType IN ($incoming, $outgoing)";
        BindReceiver(cmd, receiver);
        var blobs = new List<byte[]>();
        using (var reader = cmd.ExecuteReader())
        {
            while (reader.Read())
            {
                token.ThrowIfCancellationRequested();
                if (reader.IsDBNull(0)) continue;
                try
                {
                    var blob = reader.GetFieldValue<byte[]>(0);
                    var sender = MessagePackSerializer.Deserialize<SeString>(blob, MessageStore.MsgPackOptions);
                    if (sender.Payloads.OfType<PlayerPayload>().Any(p => p.World.RowId == world &&
                        string.Equals(p.PlayerName, name, StringComparison.OrdinalIgnoreCase)))
                        blobs.Add(blob);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Preserve unreadable records; the archive can still recover other messages.
                }
            }
        }
        if (blobs.Count == 0) return [];
        return ReadRecent(path, receiver, new Contact(name, world, 0, 0, blobs.ToArray()), token);
    }

    internal static Message[] ReadRecent(string path, ulong receiver, Contact contact, CancellationToken token)
    {
        using var db = Open(path);
        PrepareContact(db, contact, token);
        using var cmd = db.CreateCommand();
        cmd.CommandText = @"SELECT m.Id, m.Receiver, m.ContentId, m.Date, m.ChatType, m.SourceKind,
            m.TargetKind, m.Sender, m.Content, m.SenderSource, m.ContentSource, m.ExtraChatChannel" + Where;
        BindReceiver(cmd, receiver);
        cmd.Parameters.AddWithValue("$limit", MessageManager.MessageDisplayLimit);
        cmd.Parameters.AddWithValue("$offset", 0);
        using var messages = new MessageEnumerator(cmd.ExecuteReader());
        var result = new List<Message>();
        foreach (var message in messages)
        {
            token.ThrowIfCancellationRequested();
            result.Add(message);
        }
        result.Reverse();
        return result.ToArray();
    }
}
