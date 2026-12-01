namespace GroupLoader.Input;

/// <summary>The master list's headers. Columns are found by this text (trimmed, case-insensitive), never by position.</summary>
internal static class MasterListColumns
{
	internal const string ParentName = "Parent Name";
	internal const string ParentNumber = "YH Client Parent #";
	internal const string Lob = "LOB";
	internal const string GroupName = "Group Name";
	internal const string Notes = "Notes";
	internal const string SubNumber = "YH Client Sub #";
	internal const string Lives = "Lives";
	internal const string Program = "YH Program";
	internal const string RebatePartner = "Rebate Partner";

	internal static IReadOnlyList<string> All { get; } =
		[ParentName, ParentNumber, Lob, GroupName, Notes, SubNumber, Lives, Program, RebatePartner];
}
