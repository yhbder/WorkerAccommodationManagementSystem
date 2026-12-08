using System.Data;
using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Infrastructure;

/// <summary>
/// Explicit row locks for the few rows that writers must not race on. Readers run under read-committed snapshot
/// and never wait on these; a writer takes an update lock held to the end of its transaction, always in the same
/// order (movement, employer, worker, beds, then the number counter), so two writers cannot deadlock on each other.
/// <see cref="MovementService"/> locks the whole chain; the other bed writers (estate edits, maintenance holds and
/// releases, inventory confirmation) lock only the beds through <see cref="WithLockedBedsAsync"/>, which also puts
/// their read-modify-write under one transaction so they see the committed state after the lock.
/// </summary>
public static class RowLocks
{
    public const string Movements = "Movements";
    public const string Employers = "Employers";
    public const string Workers = "Workers";
    public const string Beds = "Beds";

    /// <summary>Update-locks the given rows of a table (sorted, so every caller takes them in the same order) until the transaction ends.</summary>
    public static async Task LockAsync(AppDbContext db, string table, IEnumerable<Guid> ids, CancellationToken ct)
    {
        if (table is not (Movements or Employers or Workers or Beds)) throw new ArgumentException("Unknown table", nameof(table));
        var list = ids.Distinct().OrderBy(id => id).ToList();
        if (list.Count == 0) return;
        var placeholders = string.Join(", ", list.Select((_, i) => "{" + i + "}"));
        await db.Database.ExecuteSqlRawAsync($"SELECT [Id] FROM [{table}] WITH (UPDLOCK, ROWLOCK, HOLDLOCK) WHERE [Id] IN ({placeholders})", list.Cast<object>(), ct);
    }

    /// <summary>
    /// Runs <paramref name="work"/> in a read-committed transaction (under the retrying execution strategy, so every
    /// attempt starts from an empty change tracker) with the beds chosen by <paramref name="bedIds"/> update-locked
    /// first. <paramref name="bedIds"/> runs inside the transaction too, so it may load what it needs; everything
    /// <paramref name="work"/> loads afterwards reflects the state other writers committed while it waited.
    /// Returns null from <paramref name="bedIds"/> to skip locking (nothing bed-related in this call).
    /// </summary>
    public static Task<T> WithLockedBedsAsync<T>(this AppDbContext db, Func<CancellationToken, Task<IEnumerable<Guid>?>> bedIds, Func<CancellationToken, Task<T>> work, CancellationToken ct) =>
        db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
            var ids = await bedIds(ct);
            if (ids is not null)
            {
                var list = ids.ToList();
                await LockAsync(db, Beds, list, ct);
                // Anything bedIds() loaded before the lock is re-read so the checks below see the committed state.
                foreach (var entry in db.ChangeTracker.Entries<Bed>().Where(e => list.Contains(e.Entity.Id)).ToList())
                    await entry.ReloadAsync(ct);
            }
            var result = await work(ct);
            await tx.CommitAsync(ct);
            return result;
        });
}
