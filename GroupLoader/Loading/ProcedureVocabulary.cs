namespace GroupLoader.Loading;

/// <summary>
/// The result names crm.usp_LoadClientGroups answers with, as the brief lists them. A name is looked up in Reason
/// first, then in Outcome, compared exactly (ordinal, case-insensitive).
/// </summary>
/// <remarks>
/// A loaded key is recognized without assuming the procedure's word for success: no Reason, no listed name, and
/// GroupsLoaded of 1 or more. Anything else that is not listed here goes to "For our team" with the procedure's own
/// Outcome / Reason, so an unknown answer is visible, never dropped.
/// </remarks>
internal static class ProcedureVocabulary
{
	internal const string NoOpenRow = "NoOpenRow";
	internal const string DoesNotReconcile = "DoesNotReconcile";
	internal const string DuplicateGroupName = "DuplicateGroupName";
	internal const string InvalidRow = "InvalidRow";
	internal const string MultipleOpenRows = "MultipleOpenRows";
	internal const string EffectiveDateRequired = "EffectiveDateRequired";
	internal const string EffectiveDateNotAfterCurrentCounts = "EffectiveDateNotAfterCurrentCounts";

	private static readonly string[] Listed =
	[
		NoOpenRow, DoesNotReconcile, DuplicateGroupName, InvalidRow, MultipleOpenRows, EffectiveDateRequired, EffectiveDateNotAfterCurrentCounts
	];

	/// <summary>The listed name the row carries in Reason, else in Outcome; null when it carries none.</summary>
	internal static string? ListedName(LoadResultRow row) =>
		Match(row.Reason) ?? Match(row.Outcome);

	internal static bool IsLoaded(LoadResultRow row) =>
		string.IsNullOrWhiteSpace(row.Reason) && ListedName(row) is null && row.GroupsLoaded is >= 1;

	private static string? Match(string? value) =>
		value is null ? null : Listed.FirstOrDefault(name => string.Equals(name, value.Trim(), StringComparison.OrdinalIgnoreCase));
}
