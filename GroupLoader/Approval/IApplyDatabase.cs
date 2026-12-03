using GroupLoader.Data;
using GroupLoader.Domain;
using GroupLoader.Loading;

namespace GroupLoader.Approval;

/// <summary>
/// What the apply steps need from yhcore: the transaction, the two CRM procedures, the check read and the group
/// load. Production is <see cref="ApplyDatabase"/>; tests use a fake that records the order of the calls.
/// </summary>
internal interface IApplyDatabase
{
	/// <summary>True while the open transaction is still alive (a procedure's ROLLBACK ends it).</summary>
	bool TransactionAlive { get; }

	Task BeginTransactionAsync(CancellationToken cancellationToken);

	Task CommitAsync(CancellationToken cancellationToken);

	/// <summary>Rolls back the open transaction unless the server already did; never cancellable.</summary>
	Task RollbackAsync();

	Task SaveAsync(string savepoint, CancellationToken cancellationToken);

	Task RollbackToAsync(string savepoint);

	Task DeactivateAsync(int livesId, DateOnly deactivatedAt, string user, CancellationToken cancellationToken);

	Task<int> InsertAsync(GroupKey key, int lifeCount, DateOnly dateActivated, string user, CancellationToken cancellationToken);

	Task<IReadOnlyList<LifeCountOnRecord>> ReadOpenLifeCountsForKeyAsync(GroupKey key, DateOnly today, CancellationToken cancellationToken);

	/// <summary>One call to crm.usp_LoadClientGroups with these rows, all Active, and this @EffectiveDate.</summary>
	Task<IReadOnlyList<LoadResultRow>> LoadGroupsAsync(IReadOnlyList<GroupLoadRow> rows, DateOnly effectiveDate, CancellationToken cancellationToken);
}

/// <summary>
/// <see cref="IApplyDatabase"/> over the open yhcore connection. Each load builds the TVP from the table type's real
/// shape and a new @LoadedBy parameter (a SqlParameter belongs to one command only).
/// </summary>
internal sealed class ApplyDatabase(YhcoreDatabase database, TableTypeShape tableType, ProcedureShape procedure, string login) : IApplyDatabase
{
	public bool TransactionAlive => database.TransactionAlive;

	public Task BeginTransactionAsync(CancellationToken cancellationToken) => database.BeginTransactionAsync(cancellationToken);

	public Task CommitAsync(CancellationToken cancellationToken) => database.CommitAsync(cancellationToken);

	public Task RollbackAsync() => database.RollbackAsync();

	public Task SaveAsync(string savepoint, CancellationToken cancellationToken) => database.SaveAsync(savepoint, cancellationToken);

	public Task RollbackToAsync(string savepoint) => database.RollbackToAsync(savepoint);

	public Task DeactivateAsync(int livesId, DateOnly deactivatedAt, string user, CancellationToken cancellationToken) =>
		database.DeactivateAsync(livesId, deactivatedAt, user, cancellationToken);

	public Task<int> InsertAsync(GroupKey key, int lifeCount, DateOnly dateActivated, string user, CancellationToken cancellationToken) =>
		database.InsertAsync(key, lifeCount, dateActivated, user, cancellationToken);

	public Task<IReadOnlyList<LifeCountOnRecord>> ReadOpenLifeCountsForKeyAsync(GroupKey key, DateOnly today, CancellationToken cancellationToken) =>
		database.ReadOpenLifeCountsForKeyAsync(key, today, cancellationToken);

	public Task<IReadOnlyList<LoadResultRow>> LoadGroupsAsync(IReadOnlyList<GroupLoadRow> rows, DateOnly effectiveDate, CancellationToken cancellationToken) =>
		database.LoadAsync(tableType.ToRecords(rows), procedure.LoadedByParameter(login), effectiveDate, cancellationToken);
}
