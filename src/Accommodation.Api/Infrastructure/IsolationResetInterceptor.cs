using System.Data;
using System.Data.Common;
using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Accommodation.Api.Infrastructure;

/// <summary>
/// SQL Server keeps the isolation level a transaction set on the session, and a pooled connection carries it into
/// whatever request gets the connection next. In the load test, plain list and dashboard queries were found running
/// SERIALIZABLE after a serializable transaction had used their connection: they took range locks, waited on
/// writers and stalled for 20 seconds at a time. Whenever an explicit transaction that raised the level ends, the
/// session is put back to READ COMMITTED before the connection returns to the pool. Transactions that were already
/// read committed (every SaveChanges) cost nothing here.
/// <para>
/// The mark is kept per connection, not per transaction: a transaction that is disposed without a commit or a
/// rollback (an exception inside <c>await using var tx</c>) raises neither event, so the reset also runs when EF
/// closes or disposes a marked connection. The reset is best effort and never throws: it runs after the commit has
/// already happened, and a failure there must not turn a committed transaction into an error.
/// </para>
/// </summary>
public sealed class IsolationResetInterceptor : DbTransactionInterceptor, IDbConnectionInterceptor
{
    private readonly ConditionalWeakTable<DbConnection, object> _raised = [];

    // ---- Transactions --------------------------------------------------------------------------

    public override DbTransaction TransactionStarted(DbConnection connection, TransactionEndEventData eventData, DbTransaction result)
    {
        Note(connection, result);
        return result;
    }

    public override ValueTask<DbTransaction> TransactionStartedAsync(DbConnection connection, TransactionEndEventData eventData, DbTransaction result, CancellationToken cancellationToken = default)
    {
        Note(connection, result);
        return ValueTask.FromResult(result);
    }

    public override void TransactionCommitted(DbTransaction transaction, TransactionEndEventData eventData) => Reset(ConnectionOf(eventData));
    public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default) => ResetAsync(ConnectionOf(eventData));
    public override void TransactionRolledBack(DbTransaction transaction, TransactionEndEventData eventData) => Reset(ConnectionOf(eventData));
    public override Task TransactionRolledBackAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default) => ResetAsync(ConnectionOf(eventData));
    // A failed commit or rollback is left to the close below: the server-side transaction may still be open then,
    // and a command outside it would be refused.

    // ---- Connections: the transaction was disposed without commit or rollback ------------------

    public InterceptionResult ConnectionClosing(DbConnection connection, ConnectionEventData eventData, InterceptionResult result)
    {
        Reset(connection);
        return result;
    }

    public async ValueTask<InterceptionResult> ConnectionClosingAsync(DbConnection connection, ConnectionEventData eventData, InterceptionResult result)
    {
        await ResetAsync(connection);
        return result;
    }

    public InterceptionResult ConnectionDisposing(DbConnection connection, ConnectionEventData eventData, InterceptionResult result)
    {
        Reset(connection);
        return result;
    }

    public async ValueTask<InterceptionResult> ConnectionDisposingAsync(DbConnection connection, ConnectionEventData eventData, InterceptionResult result)
    {
        await ResetAsync(connection);
        return result;
    }

    // ---- Plumbing ------------------------------------------------------------------------------

    private void Note(DbConnection connection, DbTransaction transaction)
    {
        try { if (transaction.IsolationLevel is not (IsolationLevel.ReadCommitted or IsolationLevel.Unspecified)) _raised.AddOrUpdate(connection, new object()); }
        catch (InvalidOperationException) { /* already finished */ }
    }

    private static DbConnection? ConnectionOf(DbContextEventData eventData) => eventData.Context?.Database.GetDbConnection();

    /// <summary>The reset command when the connection is marked and still usable; removes the mark either way.</summary>
    private DbCommand? Command(DbConnection? connection)
    {
        if (connection is null || !_raised.TryGetValue(connection, out _)) return null;
        _raised.Remove(connection);
        if (connection.State != ConnectionState.Open) return null;   // closed or broken: not pooled with the level
        var cmd = connection.CreateCommand();
        cmd.CommandText = "SET TRANSACTION ISOLATION LEVEL READ COMMITTED";
        return cmd;
    }

    private void Reset(DbConnection? connection)
    {
        try
        {
            using var cmd = Command(connection);
            cmd?.ExecuteNonQuery();
        }
        catch (Exception) { /* a broken connection is not returned to the pool; nothing else to do */ }
    }

    private async Task ResetAsync(DbConnection? connection)
    {
        try
        {
            await using var cmd = Command(connection);
            // Not the caller's token: by now the transaction has ended, and a cancelled request must not leave the
            // level behind or surface as a failure of a commit that succeeded.
            if (cmd is not null) await cmd.ExecuteNonQueryAsync(CancellationToken.None);
        }
        catch (Exception) { /* a broken connection is not returned to the pool; nothing else to do */ }
    }
}
