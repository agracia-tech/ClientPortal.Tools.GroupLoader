namespace GroupLoader.Loading;

/// <summary>
/// The words crm.usp_LoadClientGroups answers with, as returned in dev yhcore on 2026-11-30. Outcome is one of
/// Loaded, Rejected, DefaultCreated, DefaultNotCreated. Reason is NULL except on Rejected, where it names the rule.
/// </summary>
/// <remarks>
/// Only the Reasons listed here have a text. Any other Outcome, and a Rejected Reason without a text, goes to
/// "For our team" with the raw Outcome / Reason, so an unknown answer is visible, never dropped.
/// </remarks>
internal static class ProcedureVocabulary
{
	internal const string Loaded = "Loaded";
	internal const string Rejected = "Rejected";
	internal const string DefaultCreated = "DefaultCreated";
	internal const string DefaultNotCreated = "DefaultNotCreated";

	internal const string NoOpenRow = "NoOpenRow";
	internal const string MultipleOpenRows = "MultipleOpenRows";
	internal const string DoesNotReconcile = "DoesNotReconcile";
	internal const string DuplicateGroupName = "DuplicateGroupName";
	internal const string EffectiveDateRequired = "EffectiveDateRequired";
	internal const string EffectiveDateNotAfterCurrentCounts = "EffectiveDateNotAfterCurrentCounts";
	internal const string InvalidRow = "InvalidRow";

	internal static bool IsOutcome(LoadResultRow row, string outcome) => Same(row.Outcome, outcome);

	internal static bool IsRejectedFor(LoadResultRow row, string reason) => IsOutcome(row, Rejected) && Same(row.Reason, reason);

	private static bool Same(string? value, string expected) =>
		value is not null && string.Equals(value.Trim(), expected, StringComparison.OrdinalIgnoreCase);
}
