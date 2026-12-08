using System.Data;
using System.Data.Common;
using Accommodation.Api.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Accommodation.Api.Infrastructure;

/// <summary>
/// Hands out the human-readable numbers (MV-2026-0001, MR-2026-0001) from one counter row per prefix. The old way,
/// reading the highest number and inserting, deadlocked two concurrent check-ins on the number index under
/// serializable isolation and collided under read committed; a single-row UPDATE ... OUTPUT serialises only the
/// allocation itself, for the few milliseconds until the caller commits.
/// </summary>
public static class NumberSequences
{
    /// <summary>
    /// Reserves <paramref name="count"/> consecutive numbers for <paramref name="prefix"/> and returns the first.
    /// Runs on the context's current transaction when there is one. <paramref name="highestInUse"/> reads the
    /// highest number already in the numbered table: the counter always continues above it, so numbers written by
    /// another route (a migration import, a manual fix in SQL) are skipped rather than collided with, and the first
    /// allocation of a prefix (a new year) starts after it. If two callers race for that first row, the loser gets
    /// a duplicate-key error and must retry (<see cref="IsCollision"/>).
    /// </summary>
    public static async Task<int> NextAsync(AppDbContext db, string prefix, int count, Func<CancellationToken, Task<int>> highestInUse, CancellationToken ct)
    {
        var floor = await highestInUse(ct);
        var connection = db.Database.GetDbConnection();
        var opened = false;
        if (connection.State != ConnectionState.Open) { await db.Database.OpenConnectionAsync(ct); opened = true; }
        try
        {
            return await AllocateAsync(connection, db.Database.CurrentTransaction?.GetDbTransaction(), prefix, count, floor, ct);
        }
        finally
        {
            if (opened) await db.Database.CloseConnectionAsync();
        }
    }

    /// <summary>
    /// Reserves numbers on a connection and transaction of its own, committed at once, for a caller whose own
    /// transaction runs long (the Excel import): the counter row is then held for milliseconds instead of the whole
    /// run, so check-ins and new requests never queue behind an import. Numbers reserved by a run that later rolls
    /// back are simply never used.
    /// </summary>
    public static async Task<int> NextDetachedAsync(AppDbContext db, string prefix, int count, Func<CancellationToken, Task<int>> highestInUse, CancellationToken ct)
    {
        var floor = await highestInUse(ct);
        await using var connection = new SqlConnection(db.Database.GetConnectionString());
        await connection.OpenAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var first = await AllocateAsync(connection, tx, prefix, count, floor, ct);
        await tx.CommitAsync(ct);
        return first;
    }

    private static async Task<int> AllocateAsync(DbConnection connection, DbTransaction? transaction, string prefix, int count, int floor, CancellationToken ct)
    {
        await using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = "UPDATE [NumberSequences] SET [Next] = CASE WHEN [Next] <= @floor THEN @floor + 1 + @count ELSE [Next] + @count END " +
                          "OUTPUT inserted.[Next] - @count WHERE [Prefix] = @prefix";
        Add(cmd, "@count", count);
        Add(cmd, "@floor", floor);
        Add(cmd, "@prefix", prefix);
        if (await cmd.ExecuteScalarAsync(ct) is int first) return first;

        var start = floor + 1;
        cmd.CommandText = "INSERT INTO [NumberSequences] ([Prefix], [Next]) VALUES (@prefix, @next)";
        cmd.Parameters.Clear();
        Add(cmd, "@prefix", prefix);
        Add(cmd, "@next", start + count);
        await cmd.ExecuteNonQueryAsync(ct);
        return start;
    }

    /// <summary>Formats "{prefix}{n:0000}" for <paramref name="count"/> numbers from <paramref name="first"/>.</summary>
    public static string[] Format(string prefix, int first, int count) =>
        Enumerable.Range(first, count).Select(n => $"{prefix}{n:0000}").ToArray();

    /// <summary>Parses the numeric tail of the highest existing number, or 0 when there is none.</summary>
    public static int Tail(string? highest, string prefix) =>
        highest is not null && highest.Length > prefix.Length && int.TryParse(highest.AsSpan(prefix.Length), out var n) ? n : 0;

    /// <summary>A duplicate key on the counter row or on the numbered table: another caller got there first.</summary>
    public static bool IsCollision(Exception ex)
    {
        var sql = ex as SqlException ?? ex.InnerException as SqlException;
        return sql is not null && sql.Errors.Cast<SqlError>().Any(e => e.Number is 2601 or 2627);
    }

    private static void Add(DbCommand cmd, string name, object value)
    {
        var p = cmd.CreateParameter();
        p.ParameterName = name;
        p.Value = value;
        cmd.Parameters.Add(p);
    }
}
