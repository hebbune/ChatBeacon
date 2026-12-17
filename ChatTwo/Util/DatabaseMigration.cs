using System.Data.Common;

namespace ChatTwo.Util;

// A migration and its schema version are one atomic operation. This is
// shared with the standalone SQLite tests; it does not depend on Dalamud.
internal static class DatabaseMigration
{
    internal static void Apply(DbConnection connection, int version, string sql)
    {
        if (version < 0) throw new ArgumentOutOfRangeException(nameof(version));
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        command.ExecuteNonQuery();
        command.CommandText = $"PRAGMA user_version = {version};";
        command.ExecuteNonQuery();
        transaction.Commit();
    }
}
