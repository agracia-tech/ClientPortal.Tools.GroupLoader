using GroupLoader.Input;

namespace GroupLoader.Tests;

/// <summary>
/// Master-list rows for tests. Every column defaults to a clean Acme Health East / Commercial / Medical row with
/// 25 lives; a test names only what it changes. A value is a string (text cell), an int or double (number cell)
/// or a <see cref="SheetCell"/>; <see cref="Blank"/> is an empty cell. Null means "the default".
/// </summary>
internal static class MasterRows
{
	internal static SheetCell Blank => SheetCell.Blank;

	internal static MasterListRow Row(
		int excelRow = 2,
		object? parentName = null,
		object? parent = null,
		object? lob = null,
		object? groupName = null,
		object? notes = null,
		object? sub = null,
		object? lives = null,
		object? program = null,
		object? rebatePartner = null) => new()
	{
		ExcelRow = excelRow,
		ParentName = Cell(parentName ?? "Acme Health"),
		ParentNumber = Cell(parent ?? FakeReference.AcmeHealth),
		Lob = Cell(lob ?? "Commercial"),
		GroupName = Cell(groupName ?? "Group A"),
		Notes = Cell(notes ?? Blank),
		SubNumber = Cell(sub ?? FakeReference.AcmeEast),
		Lives = Cell(lives ?? 25),
		Program = Cell(program ?? "Medical"),
		RebatePartner = Cell(rebatePartner ?? Blank)
	};

	internal static SheetCell Cell(object value) => value switch
	{
		SheetCell cell => cell,
		string text => SheetCell.OfText(text),
		int number => SheetCell.OfNumber(number),
		double number => SheetCell.OfNumber(number),
		_ => throw new ArgumentException($"A test cell cannot be a {value.GetType().Name}.", nameof(value))
	};
}
