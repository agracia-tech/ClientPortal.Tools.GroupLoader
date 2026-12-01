using GroupLoader.Domain;

namespace GroupLoader.Loading;

/// <summary>A crm.LifeCounts row open today (DateActivated on or before today, DateDeactivated empty or after today).</summary>
internal sealed record LifeCountOnRecord
{
	public required int LivesId { get; init; }

	public required GroupKey Key { get; init; }

	public required long LifeCount { get; init; }

	public required DateOnly DateActivated { get; init; }
}

/// <summary>
/// The crm.LifeCounts rows open today for the sub-accounts in the file: what the CRM holds the old way. Used only
/// to plan the CRM changes; the business review never compares the list with it.
/// </summary>
internal sealed class OnRecord
{
	private readonly ILookup<SubClientId, LifeCountOnRecord> _bySub;

	private OnRecord(IEnumerable<LifeCountOnRecord> rows) => _bySub = rows.ToLookup(r => r.Key.SubClientId);

	internal static OnRecord Create(IEnumerable<LifeCountOnRecord> rows) => new(rows);

	/// <summary>True when the sub-account has a row open in any LOB or program.</summary>
	public bool HasAny(SubClientId sub) => _bySub[sub].Any();

	public IReadOnlyList<LifeCountOnRecord> ForSub(SubClientId sub) => _bySub[sub].ToList();

	public IReadOnlyList<LifeCountOnRecord> ForKey(GroupKey key) => _bySub[key.SubClientId].Where(r => r.Key == key).ToList();
}
