using GroupLoader.Domain;
using GroupLoader.Parsing;

namespace GroupLoader.Loading;

/// <summary>A group active today in crm.ClientGroup, with its open crm.ClientGroupLifeCount (null when none is open).</summary>
internal sealed record ActiveGroup
{
	public required GroupKey Key { get; init; }

	public required string GroupName { get; init; }

	public required long? OpenCount { get; init; }
}

/// <summary>
/// What may be sent to crm.usp_LoadClientGroups. A NoChange key (sub-account + LOB + program) whose rows in the file
/// are exactly the groups active today, with exactly their open counts, is already up to date and is not sent.
/// </summary>
internal sealed record LoadPlan
{
	public required IReadOnlyList<GroupLoadRow> RowsToSend { get; init; }

	public required IReadOnlySet<GroupKey> UpToDateKeys { get; init; }

	/// <param name="readings">Every row.</param>
	/// <param name="activeGroups">Groups active today for the keys.</param>
	/// <param name="allowedKeys">The keys that may be sent: no list problem, not held back, and their CRM lives in place.</param>
	/// <param name="zeroLivesKeys">
	/// The SetZero keys being applied: their turned-off rows are sent with LifeCount 0, so the groups are kept with
	/// 0 lives and add up to the CRM's 0.
	/// </param>
	/// <param name="upToDateCandidates">
	/// The keys skipped when their active groups already equal the list (names trimmed, compared case-insensitively,
	/// same counts): the NoChange keys. Any other allowed key is sent whatever its groups.
	/// </param>
	internal static LoadPlan Create(
		IReadOnlyList<RowReading> readings,
		IReadOnlyList<ActiveGroup> activeGroups,
		IReadOnlySet<GroupKey> allowedKeys,
		IReadOnlySet<GroupKey> zeroLivesKeys,
		IReadOnlySet<GroupKey> upToDateCandidates)
	{
		var activeByKey = activeGroups.ToLookup(g => g.Key);
		var keysWithProblems = KeysWithProblems(readings);
		var upToDate = new HashSet<GroupKey>();
		var rowsToSend = new List<GroupLoadRow>();

		// A key with a problem on any of its rows is held back whole: none of its rows is sent.
		foreach (var key in readings
			.OfType<LoadableRow>()
			.Where(r => !keysWithProblems.ContainsKey(r.Group.Key) && allowedKeys.Contains(r.Group.Key))
			.GroupBy(r => r.Group.Key))
		{
			var rows = key.Select(r => r.Group).ToList();

			if (upToDateCandidates.Contains(key.Key) && IsUpToDate(rows, activeByKey[key.Key].ToList()))
			{
				upToDate.Add(key.Key);
				continue;
			}

			rowsToSend.AddRange(rows);
		}

		// SetZero keys: every row has 0 lives. A turned-off row with another problem (a repeat, no group name ...) is
		// not sent; it stays "Not active".
		rowsToSend.AddRange(readings
			.OfType<TurnedOffRow>()
			.Select(r => r.ZeroLivesGroup)
			.OfType<GroupLoadRow>()
			.Where(g => zeroLivesKeys.Contains(g.Key) && allowedKeys.Contains(g.Key) && !keysWithProblems.ContainsKey(g.Key)));

		return new LoadPlan { RowsToSend = rowsToSend, UpToDateKeys = upToDate };
	}

	/// <summary>Keys with at least one row that has a problem, with the first such row's number.</summary>
	internal static IReadOnlyDictionary<GroupKey, int> KeysWithProblems(IReadOnlyList<RowReading> readings) =>
		readings
			.OfType<ProblemRow>()
			.Where(r => r.Key.HasValue)
			.GroupBy(r => r.Key.GetValueOrDefault())
			.ToDictionary(g => g.Key, g => g.Min(r => r.Source.ExcelRow));

	/// <summary>Names trimmed and compared case-insensitively; every group and every count must match.</summary>
	private static bool IsUpToDate(IReadOnlyList<GroupLoadRow> fileRows, IReadOnlyList<ActiveGroup> active)
	{
		if (active.Count != fileRows.Count || active.Any(g => g.OpenCount is null))
		{
			return false;
		}

		var file = Sorted(fileRows.Select(r => (r.GroupName, (long)r.LifeCount)));
		var record = Sorted(active.Select(g => (g.GroupName, g.OpenCount ?? -1)));
		return file.SequenceEqual(record);
	}

	private static List<(string Name, long Count)> Sorted(IEnumerable<(string Name, long Count)> groups) =>
		groups
			.Select(g => (Name: g.Name.Trim().ToUpperInvariant(), g.Count))
			.OrderBy(g => g.Name, StringComparer.Ordinal)
			.ThenBy(g => g.Count)
			.ToList();
}
