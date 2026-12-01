namespace GroupLoader.Input;

/// <summary>One non-empty row of the master list, with its Excel row number. Every message refers to that number.</summary>
internal sealed record MasterListRow
{
	public required int ExcelRow { get; init; }

	public required SheetCell ParentName { get; init; }

	public required SheetCell ParentNumber { get; init; }

	public required SheetCell Lob { get; init; }

	public required SheetCell GroupName { get; init; }

	/// <summary>Read and shown as written; never interpreted.</summary>
	public required SheetCell Notes { get; init; }

	public required SheetCell SubNumber { get; init; }

	public required SheetCell Lives { get; init; }

	public required SheetCell Program { get; init; }

	public required SheetCell RebatePartner { get; init; }

	/// <summary>The nine columns in the master list's header order; used to spot a row repeated exactly.</summary>
	public IReadOnlyList<SheetCell> Cells =>
		[ParentName, ParentNumber, Lob, GroupName, Notes, SubNumber, Lives, Program, RebatePartner];
}
