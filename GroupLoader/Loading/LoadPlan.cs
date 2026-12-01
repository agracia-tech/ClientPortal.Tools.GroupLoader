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
/// What is sent. A key (sub-account + LOB + program) whose rows in the file are exactly the groups active today,
/// with exactly their open counts, is already up to date and is not sent.
/// </summary>
internal sealed record LoadPlan
{
	public required IReadOnlyList<GroupLoadRow> RowsToSend { get; init; }

	public required IReadOnlySet<GroupKey> UpToDateKeys { get; init; }

	/// <summary>Keys to send that already have active groups: replacing them needs --effective-date.</summary>
	public required IReadOnlySet<GroupKey> KeysWithActiveGroups { get; init; }

	/// <param name="readings">Every row.</param>
	/// <param name="activeGroups">Groups active today for the keys.</param>
	/// <param name="allowedKeys">The keys that may be sent: no list problem, not held back, and their CRM lives in place.</param>
	internal static LoadPlan Create(IReadOnlyList<RowReading> readings, IReadOnlyList<ActiveGroup> activeGroups, IReadOnlySet<GroupKey> allowedKeys)
	{
		var activeByKey = activeGroups.ToLookup(g => g.Key);
		var keysWithProblems = KeysWithProblems(readings);
		var upToDate = new HashSet<GroupKey>();
		var withActiveGroups = new HashSet<GroupKey>();
		var rowsToSend = new List<GroupLoadRow>();

		// A key with a problem on any of its rows is held back whole: none of its rows is sent.
		foreach (var key in readings
			.OfType<LoadableRow>()
			.Where(r => !keysWithProblems.ContainsKey(r.Group.Key) && allowedKeys.Contains(r.Group.Key))
			.GroupBy(r => r.Group.Key))
		{
			var active = activeByKey[key.Key].ToList();

			if (IsUpToDate(key.Select(r => r.Group).ToList(), active))
			{
				upToDate.Add(key.Key);
				continue;
			}

			if (active.Count > 0)
			{
				withActiveGroups.Add(key.Key);
			}

			rowsToSend.AddRange(key.Select(r => r.Group));
		}

		return new LoadPlan { RowsToSend = rowsToSend, UpToDateKeys = upToDate, KeysWithActiveGroups = withActiveGroups };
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
