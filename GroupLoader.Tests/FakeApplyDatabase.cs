using GroupLoader.Approval;
using GroupLoader.Domain;
using GroupLoader.Loading;

namespace GroupLoader.Tests;

/// <summary>
/// An <see cref="IApplyDatabase"/> that records every call in order and answers the load as the test says (Loaded
/// for every key, by default). The CRM check reads back what Insert last wrote for the key. Opens no connection.
/// </summary>
internal sealed class FakeApplyDatabase : IApplyDatabase
{
	private readonly Dictionary<GroupKey, long> _inserted = new();

	/// <summary>Every call, in order: begin, commit, rollback, save, rollback to, deactivate, insert, load.</summary>
	internal List<string> Calls { get; } = [];

	/// <summary>The rows of each load call, in order.</summary>
	internal List<IReadOnlyList<GroupLoadRow>> Loads { get; } = [];

	/// <summary>What the procedure answers for the rows of one call.</summary>
	internal Func<IReadOnlyList<GroupLoadRow>, IReadOnlyList<LoadResultRow>> Answer { get; set; } =
		rows => rows.Select(r => r.Key).Distinct().Select(k => ReviewBuilderTests.Answer(k, "Loaded")).ToList();

	public bool TransactionAlive => true;

	public Task BeginTransactionAsync(CancellationToken cancellationToken) => Record("begin");

	public Task CommitAsync(CancellationToken cancellationToken) => Record("commit");

	public Task RollbackAsync() => Record("rollback");

	public Task SaveAsync(string savepoint, CancellationToken cancellationToken) => Record("save");

	public Task RollbackToAsync(string savepoint) => Record("rollback to savepoint");

	public Task DeactivateAsync(int livesId, DateOnly deactivatedAt, string user, CancellationToken cancellationToken) =>
		Record($"deactivate {livesId}");

	public Task<int> InsertAsync(GroupKey key, int lifeCount, DateOnly dateActivated, string user, CancellationToken cancellationToken)
	{
		Calls.Add($"insert {key.SubClientId.Text} {lifeCount}");
		_inserted[key] = lifeCount;
		return Task.FromResult(1000 + Calls.Count);
	}

	public Task<IReadOnlyList<LifeCountOnRecord>> ReadOpenLifeCountsForKeyAsync(GroupKey key, DateOnly today, CancellationToken cancellationToken) =>
		Task.FromResult<IReadOnlyList<LifeCountOnRecord>>(
			_inserted.TryGetValue(key, out var lives)
				? new[] { FakeReference.Open(key, lives, livesId: 999, since: today) }
				: Array.Empty<LifeCountOnRecord>());

	public Task<IReadOnlyList<LoadResultRow>> LoadGroupsAsync(IReadOnlyList<GroupLoadRow> rows, DateOnly effectiveDate, CancellationToken cancellationToken)
	{
		Calls.Add($"load {string.Join(", ", rows.Select(r => r.Key.SubClientId.Text).Distinct())}");
		Loads.Add(rows.ToList());
		return Task.FromResult(Answer(rows));
	}

	private Task Record(string call)
	{
		Calls.Add(call);
		return Task.CompletedTask;
	}
}
