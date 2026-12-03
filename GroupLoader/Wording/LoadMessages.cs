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
/// are the agreed ones. {LOB} / {Program} reads "Medicare / Medical". None of them compares the list with the CRM:
/// the list is the source, and a difference with the CRM is a CRM change, not a problem for the business.
/// </summary>
internal static class LoadMessages
{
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

	/// <summary>The tool always sends today as @EffectiveDate, so this answer means something else is wrong.</summary>
	internal static string EffectiveDateRequired =>
		"The load asked for an effective date although the tool sent today's; this needs a look.";

	/// <summary>Changes take effect today; a group or count of the key that starts today (or later) blocks that.</summary>
	internal static string EffectiveDateNotAfterCurrentCounts(DateOnly today, DateOnly? start) =>
		$"Changes take effect today ({Counts.IsoDate(today)}), but a group or count of this sub-account already starts on {DateOrUnknown(start)}. " +
		"Run --apply again on a later day.";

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
