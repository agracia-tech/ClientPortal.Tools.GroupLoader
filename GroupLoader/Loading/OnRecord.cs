using GroupLoader.Domain;
using GroupLoader.Reference;
using GroupLoader.Wording;

namespace GroupLoader.Loading;

/// <summary>A crm.LifeCounts row open today (DateActivated on or before today, DateDeactivated empty or after today).</summary>
internal sealed record LifeCountOnRecord
{
	public required GroupKey Key { get; init; }

	public required long LifeCount { get; init; }
}

/// <summary>The life counts open today for the sub-accounts in the file. Read only; the tool never changes them.</summary>
internal sealed class OnRecord
{
	private readonly ILookup<SubClientId, LifeCountOnRecord> _bySub;

	private OnRecord(IEnumerable<LifeCountOnRecord> rows) => _bySub = rows.ToLookup(r => r.Key.SubClientId);

	internal static OnRecord Create(IEnumerable<LifeCountOnRecord> rows) => new(rows);

	/// <summary>True when the sub-account has lives open in any LOB or program.</summary>
	public bool HasAny(SubClientId sub) => _bySub[sub].Any();

	/// <summary>The lives open for the key (summed when more than one row is open); null when none is.</summary>
	public long? ForKey(GroupKey key)
	{
		var rows = _bySub[key.SubClientId].Where(r => r.Key == key).ToList();
		return rows.Count == 0 ? null : rows.Sum(r => r.LifeCount);
	}

	/// <summary>"Commercial / Medical: 21,985 lives; Medicare / Medical: 10,039 lives", sorted by LOB then program.</summary>
	public string Describe(SubClientId sub, ReferenceData reference)
	{
		var lines = _bySub[sub]
			.GroupBy(r => r.Key)
			.Select(g => (Lob: reference.LobName(g.Key.LobId), Program: reference.ProgramName(g.Key.ChannelId), Lives: g.Sum(r => r.LifeCount)))
			.OrderBy(l => l.Lob, StringComparer.OrdinalIgnoreCase)
			.ThenBy(l => l.Program, StringComparer.OrdinalIgnoreCase)
			.Select(l => $"{l.Lob} / {l.Program}: {Counts.Lives(l.Lives)}")
			.ToList();

		return lines.Count == 0 ? "No lives on record" : string.Join("; ", lines);
	}
}
