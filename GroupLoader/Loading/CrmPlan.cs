using GroupLoader.Domain;
using GroupLoader.Parsing;
using GroupLoader.Reference;

namespace GroupLoader.Loading;

/// <summary>What the CRM needs for a key so that its lives equal the list total.</summary>
internal enum CrmAction
{
	/// <summary>One open row and its LifeCount equals the list total.</summary>
	NoChange,

	/// <summary>No open row and the list total is above 0.</summary>
	Create,

	/// <summary>One open row with another LifeCount, and the list total is above 0.</summary>
	Change,

	/// <summary>One open row with lives, and every row of the key on the list has 0 lives.</summary>
	SetZero,

	/// <summary>No open row and the list total is 0.</summary>
	Nothing
}

/// <summary>Why a key gets no CRM change and no group load. Checked in this order; the first that applies is reported.</summary>
internal enum HeldBackReason
{
	/// <summary>More than one open row.</summary>
	MultipleOpenRows,

	/// <summary>The open row starts today or later: closing it today would make a period of zero days.</summary>
	RowStartsToday,

	/// <summary>dbo.Clients.IsActive is not 1: the CRM procedure refuses the client.</summary>
	SubAccountInactive,

	/// <summary>The sub-account has an open row on another channel. Only when LifeCounts.EnforceSingleChannelPerClient is 1.</summary>
	OtherProgramOnSubAccount,

	/// <summary>The list creates both channels on a sub-account that has no open row. Only when LifeCounts.EnforceSingleChannelPerClient is 1.</summary>
	BothProgramsOnNewSubAccount,

	/// <summary>The key has active groups and its total changes: changing a life count under groups is not designed yet.</summary>
	HasGroupsAndTotalChanges
}

/// <summary>The plan for one key (sub-account + LOB + program) whose rows have no problem on the list.</summary>
internal sealed record CrmKeyPlan
{
	public required GroupKey Key { get; init; }

	public required CrmAction Action { get; init; }

	public required HeldBackReason? HeldBack { get; init; }

	/// <summary>The sum of the key's rows with lives; 0 when every row has 0 lives.</summary>
	public required long ListTotal { get; init; }

	/// <summary>The key's crm.LifeCounts rows open today.</summary>
	public required IReadOnlyList<LifeCountOnRecord> Open { get; init; }

	/// <summary>The key's master-list row numbers, in order.</summary>
	public required IReadOnlyList<int> Rows { get; init; }

	/// <summary>Lives in the CRM today: the one open row's count; null when there is none (or several).</summary>
	public long? CrmToday => Open.Count == 1 ? Open[0].LifeCount : null;

	/// <summary>The one open row, when there is exactly one.</summary>
	public LifeCountOnRecord? OpenRow => Open.Count == 1 ? Open[0] : null;

	/// <summary>Needs a CRM change the business approves: Create, Change or SetZero, and not held back.</summary>
	public bool NeedsApproval => HeldBack is null && Action is CrmAction.Create or CrmAction.Change or CrmAction.SetZero;
}

/// <summary>
/// The master list is the source: per key, the CRM must hold the list total. Keys with a problem on the list are
/// not planned; they wait for the list to be corrected.
/// </summary>
internal static class CrmPlanner
{
	/// <param name="readings">Every row of the list.</param>
	/// <param name="reference">Catalogs and clients.</param>
	/// <param name="onRecord">The crm.LifeCounts rows open today.</param>
	/// <param name="activeGroups">Groups active today for the keys.</param>
	/// <param name="today">dbo.GetEasternDate().</param>
	/// <param name="enforceSingleChannel">
	/// dbo.fn_GetConfigBool('LifeCounts.EnforceSingleChannelPerClient') is 1: crm.usp_LifeCounts_Insert refuses a
	/// second channel on a sub-account, so such keys are held back. When it is not 1, they are planned like any other.
	/// </param>
	internal static IReadOnlyDictionary<GroupKey, CrmKeyPlan> Create(
		IReadOnlyList<RowReading> readings,
		ReferenceData reference,
		OnRecord onRecord,
		IReadOnlyList<ActiveGroup> activeGroups,
		DateOnly today,
		bool enforceSingleChannel)
	{
		var keysWithProblems = LoadPlan.KeysWithProblems(readings);
		var keysWithGroups = activeGroups.Select(g => g.Key).ToHashSet();

		// First pass: the action, from the list total and the rows open today.
		var firstPass = readings
			.Where(r => r is LoadableRow or TurnedOffRow)
			.Where(r => r.Key.HasValue && !keysWithProblems.ContainsKey(r.Key.GetValueOrDefault()))
			.GroupBy(r => r.Key.GetValueOrDefault())
			.Select(g =>
			{
				var listTotal = g.OfType<LoadableRow>().Sum(r => (long)r.Group.LifeCount);
				var open = onRecord.ForKey(g.Key);

				return new CrmKeyPlan
				{
					Key = g.Key,
					Action = ActionFor(listTotal, open),
					HeldBack = null,
					ListTotal = listTotal,
					Open = open,
					Rows = g.Select(r => r.Source.ExcelRow).Order().ToList()
				};
			})
			.ToList();

		// Sub-accounts with no open row that the list would create on more than one channel.
		var newOnBothChannels = firstPass
			.Where(p => p.Action == CrmAction.Create && !onRecord.HasAny(p.Key.SubClientId))
			.GroupBy(p => p.Key.SubClientId)
			.Where(g => g.Select(p => p.Key.ChannelId).Distinct().Count() > 1)
			.Select(g => g.Key)
			.ToHashSet();

		// Second pass: the held-back reasons, first one that applies.
		return firstPass
			.Select(p => p with
			{
				HeldBack = HeldBackFor(
					plan: p,
					reference: reference,
					onRecord: onRecord,
					keysWithGroups: keysWithGroups,
					newOnBothChannels: newOnBothChannels,
					today: today,
					enforceSingleChannel: enforceSingleChannel)
			})
			.ToDictionary(p => p.Key);
	}

	internal static CrmAction ActionFor(long listTotal, IReadOnlyList<LifeCountOnRecord> open)
	{
		if (open.Count == 0)
		{
			return listTotal > 0 ? CrmAction.Create : CrmAction.Nothing;
		}

		// With several open rows the key is held back; the action records what the list asks for.
		var crm = open.Count == 1 ? open[0].LifeCount : open.Sum(r => r.LifeCount);

		if (open.Count == 1 && crm == listTotal)
		{
			return CrmAction.NoChange;
		}

		return listTotal > 0 ? CrmAction.Change : CrmAction.SetZero;
	}

	private static HeldBackReason? HeldBackFor(
		CrmKeyPlan plan,
		ReferenceData reference,
		OnRecord onRecord,
		HashSet<GroupKey> keysWithGroups,
		HashSet<SubClientId> newOnBothChannels,
		DateOnly today,
		bool enforceSingleChannel)
	{
		if (plan.Open.Count > 1)
		{
			return HeldBackReason.MultipleOpenRows;
		}

		if (plan.Action is not (CrmAction.Create or CrmAction.Change or CrmAction.SetZero))
		{
			return null;
		}

		var sub = plan.Key.SubClientId;

		if (plan.OpenRow is { } open && open.DateActivated >= today)
		{
			return HeldBackReason.RowStartsToday;
		}

		if (reference.FindClient(sub.Value)?.IsActive != true)
		{
			return HeldBackReason.SubAccountInactive;
		}

		if (enforceSingleChannel && onRecord.ForSub(sub).Any(r => r.Key.ChannelId != plan.Key.ChannelId))
		{
			return HeldBackReason.OtherProgramOnSubAccount;
		}

		if (enforceSingleChannel && plan.Action == CrmAction.Create && newOnBothChannels.Contains(sub))
		{
			return HeldBackReason.BothProgramsOnNewSubAccount;
		}

		if (plan.Action is CrmAction.Change or CrmAction.SetZero && keysWithGroups.Contains(plan.Key))
		{
			return HeldBackReason.HasGroupsAndTotalChanges;
		}

		return null;
	}
}
