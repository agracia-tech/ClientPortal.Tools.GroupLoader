using GroupLoader.Domain;

namespace GroupLoader.Wording;

/// <summary>A message for a row on "Rows to review": what we found and what we need.</summary>
internal sealed record ReviewMessage
{
	public required string Found { get; init; }

	public required string Need { get; init; }
}

/// <summary>
/// Messages about a whole key (sub-account + LOB + program); the same text goes on every row of the key. The words
/// are the agreed ones. {LOB} / {Program} reads "Medicare / Medical".
/// </summary>
internal static class LoadMessages
{
	internal static ReviewMessage TurnedOffOne(long onFile, string lob, string program) => new()
	{
		Found = $"This group is marked as turned off (0 lives), but we still have {Counts.Lives(onFile)} on record for this sub-account in {lob} / {program}.",
		Need = "Please tell us whether the group is still active (and how many lives it has), or whether the lives on record should be closed."
	};

	internal static ReviewMessage TurnedOffSeveral(long onFile, string lob, string program) => new()
	{
		Found = $"All the groups for this sub-account in {lob} / {program} are marked as turned off (0 lives), but we still have {Counts.Lives(onFile)} on record.",
		Need = "Please tell us whether the groups are still active (and how many lives each one has), or whether the lives on record should be closed."
	};

	internal static ReviewMessage NoOpenRowElsewhere(SubClientId sub, string lob, string program) => new()
	{
		Found = $"Sub-account {sub.Text} exists and has lives recorded, but not in {lob} / {program}.",
		Need = "Please confirm the correct LOB and YH Program for this group (see what we have on record)."
	};

	internal static ReviewMessage NoOpenRowAnywhere(SubClientId sub) => new()
	{
		Found = $"Sub-account {sub.Text} exists, but no lives are recorded for it in any LOB or YH Program.",
		Need = "Please confirm the YH Client Sub # is the right one. If the account is not active, set its lives to 0. If it is active, the lives need to be recorded for it before this group can be added."
	};

	internal static ReviewMessage DoesNotReconcileOne(long lives, long onFile, string lob, string program) => new()
	{
		Found = $"This group has {Counts.Lives(lives)}. We have {Counts.Lives(onFile)} on record for this sub-account in {lob} / {program}.",
		Need = "Please confirm which number is correct."
	};

	internal static ReviewMessage DoesNotReconcileSeveral(long sum, long onFile, string lob, string program) => new()
	{
		Found = $"The groups for this sub-account in {lob} / {program} add up to {Counts.Lives(sum)}. We have {Counts.Lives(onFile)} on record.",
		Need = "Please confirm the correct number of lives for each group. Together they must equal the sub-account's total."
	};

	internal static ReviewMessage DuplicateWithinSubAccount(string groupName) => new()
	{
		Found = $"More than one group in this sub-account is named '{groupName}'.",
		Need = "Please give each group a name that tells them apart."
	};

	internal static ReviewMessage DuplicateInSibling(SubClientId other, string lob, string program) => new()
	{
		Found = $"Sub-account {other.Text} of the same parent already uses this group name in {lob} / {program}.",
		Need = "Please give each group a different name."
	};

	/// <summary>A good row of a key that another row holds back.</summary>
	internal static ReviewMessage KeyHeldBack(int problemRow) => new()
	{
		Found = $"Another row of this sub-account, LOB and program needs a change first (row {problemRow.ToString(System.Globalization.CultureInfo.InvariantCulture)}).",
		Need = "No change needed on this row."
	};

	internal static ReviewMessage InvalidRow { get; } = new()
	{
		Found = "This row has a value the system could not accept.",
		Need = "Please check the values in this row."
	};

	/* ---- for our team: not shown on "Rows to review" ------------------------------------------- */

	internal static string MultipleOpenRows(SubClientId sub, string lob, string program) =>
		$"We have more than one open life count for sub-account {sub.Text} in {lob} / {program}, so the groups cannot be matched to one of them. The extra one must be closed first.";

	internal static string EffectiveDateRequired =>
		"This sub-account already has groups, so the change needs an effective date. Run again with --effective-date.";

	internal static string EffectiveDateNotAfterCurrentCounts(DateOnly? effectiveDate, DateOnly? start) =>
		$"The effective date {DateOrUnknown(effectiveDate)} is not after the date the current life count started ({DateOrUnknown(start)}). Run again with a later date.";

	internal static string Unexplained(string outcome, string? reason) =>
		$"The load returned '{outcome} / {reason}', which this tool does not explain yet.";

	/// <summary>Not in the agreed list: the procedure answered nothing for a key that was sent.</summary>
	internal static string NoResult =>
		"The load returned no result for this sub-account, LOB and program, which this tool does not explain yet.";

	/// <summary>Not in the agreed list: the procedure answered more than once for one key.</summary>
	internal static string SeveralResults(IEnumerable<(string Outcome, string? Reason)> results) =>
		$"The load returned {string.Join(", ", results.Select(r => $"'{r.Outcome} / {r.Reason}'"))} for this sub-account, LOB and program, which this tool does not explain yet.";

	private static string DateOrUnknown(DateOnly? date) => date is { } d ? Counts.IsoDate(d) : "unknown";
}
