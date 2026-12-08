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
/// </summary>
public sealed class IsolationResetInterceptor : DbTransactionInterceptor
{
    private readonly ConditionalWeakTable<DbTransaction, object> _raised = [];

    public override DbTransaction TransactionStarted(DbConnection connection, TransactionEndEventData eventData, DbTransaction result)
    {
        Note(result);
        return result;
    }

    public override ValueTask<DbTransaction> TransactionStartedAsync(DbConnection connection, TransactionEndEventData eventData, DbTransaction result, CancellationToken cancellationToken = default)
    {
        Note(result);
        return ValueTask.FromResult(result);
    }

    public override void TransactionCommitted(DbTransaction transaction, TransactionEndEventData eventData) => Reset(transaction, eventData);
    public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default) => ResetAsync(transaction, eventData, cancellationToken);
    public override void TransactionRolledBack(DbTransaction transaction, TransactionEndEventData eventData) => Reset(transaction, eventData);
    public override Task TransactionRolledBackAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default) => ResetAsync(transaction, eventData, cancellationToken);

    private void Note(DbTransaction transaction)
    {
        try { if (transaction.IsolationLevel is not (IsolationLevel.ReadCommitted or IsolationLevel.Unspecified)) _raised.AddOrUpdate(transaction, new object()); }
        catch (InvalidOperationException) { /* already finished */ }
    }

    private DbCommand? Command(DbTransaction transaction, TransactionEndEventData eventData)
    {
        if (!_raised.TryGetValue(transaction, out _)) return null;
        _raised.Remove(transaction);
        var connection = eventData.Context?.Database.GetDbConnection();
        if (connection is not { State: ConnectionState.Open }) return null;
        var cmd = connection.CreateCommand();
        cmd.CommandText = "SET TRANSACTION ISOLATION LEVEL READ COMMITTED";
        return cmd;
    }

    private void Reset(DbTransaction transaction, TransactionEndEventData eventData)
    {
        using var cmd = Command(transaction, eventData);
        try { cmd?.ExecuteNonQuery(); } catch (DbException) { /* the connection is broken and will not be pooled */ }
    }

    private async Task ResetAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken ct)
    {
        await using var cmd = Command(transaction, eventData);
        if (cmd is null) return;
        try { await cmd.ExecuteNonQueryAsync(ct); } catch (DbException) { /* the connection is broken and will not be pooled */ }
    }
}
