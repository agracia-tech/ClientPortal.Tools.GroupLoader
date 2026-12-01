using ClosedXML.Excel;
using GroupLoader.Input;

namespace GroupLoader.Review;

/// <summary>
/// The styling every workbook the tool writes shares: Arial 10 everywhere, title Arial 14 bold; navy headers with
/// white bold text and the columns we added in amber; a thin light bottom border, wrapped text, top alignment,
/// panes frozen at B2, a filter, and lives as #,##0.
/// </summary>
internal static class WorkbookStyle
{
	private const string Font = "Arial";

	private static readonly XLColor Navy = XLColor.FromArgb(0x1E, 0x27, 0x61);
	private static readonly XLColor Amber = XLColor.FromArgb(0xF3, 0x9C, 0x12);
	private static readonly XLColor Rule = XLColor.FromArgb(0xD0, 0xD5, 0xE0);

	internal static XLWorkbook NewWorkbook()
	{
		var workbook = new XLWorkbook();
		workbook.Style.Font.FontName = Font;
		workbook.Style.Font.FontSize = 10;
		return workbook;
	}

	/// <summary>One paragraph per cell in column A, 120 wide, wrapped; the title in Arial 14 bold.</summary>
	internal static void WriteParagraphs(IXLWorksheet sheet, IReadOnlyList<Paragraph> paragraphs)
	{
		sheet.Column(1).Width = 120;
		var row = 1;

		foreach (var paragraph in paragraphs)
		{
			var cell = sheet.Cell(row++, 1);
			cell.Value = paragraph.Text;
			cell.Style.Alignment.WrapText = true;
			cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;

			switch (paragraph.Kind)
			{
				case ParagraphKind.Title:
					cell.Style.Font.FontSize = 14;
					cell.Style.Font.Bold = true;
					break;
				case ParagraphKind.Indented:
					cell.Style.Alignment.Indent = 2;
					break;
			}
		}
	}

	/// <param name="sheet">The sheet to fill from A1.</param>
	/// <param name="headers">Header texts.</param>
	/// <param name="addedColumns">How many columns, at the right, are ours rather than the business's (amber headers).</param>
	/// <param name="widths">One width per column.</param>
	/// <param name="livesColumns">1-based columns formatted #,##0.</param>
	/// <param name="rows">One array per row: int, long, string, <see cref="SheetCell"/> or null.</param>
	internal static void WriteTable(
		IXLWorksheet sheet,
		IReadOnlyList<string> headers,
		int addedColumns,
		IReadOnlyList<double> widths,
		IReadOnlyList<int> livesColumns,
		IReadOnlyList<object?[]> rows)
	{
		for (var column = 1; column <= headers.Count; column++)
		{
			var cell = sheet.Cell(1, column);
			cell.Value = headers[column - 1];
			cell.Style.Font.Bold = true;
			cell.Style.Font.FontColor = XLColor.White;
			cell.Style.Fill.BackgroundColor = column > headers.Count - addedColumns ? Amber : Navy;
			sheet.Column(column).Width = widths[column - 1];
		}

		for (var i = 0; i < rows.Count; i++)
		{
			for (var column = 1; column <= headers.Count; column++)
			{
				Put(sheet.Cell(i + 2, column), rows[i][column - 1]);
			}
		}

		var lastRow = rows.Count + 1;
		var table = sheet.Range(1, 1, lastRow, headers.Count);
		table.Style.Alignment.WrapText = true;
		table.Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
		table.Style.Border.BottomBorder = XLBorderStyleValues.Thin;
		table.Style.Border.BottomBorderColor = Rule;

		if (rows.Count > 0)
		{
			foreach (var lives in livesColumns)
			{
				sheet.Range(2, lives, lastRow, lives).Style.NumberFormat.Format = "#,##0";
			}
		}

		table.SetAutoFilter();
		sheet.SheetView.Freeze(1, 1);
	}

	/// <summary>A number stays a number (so #,##0 applies); everything else is written as the text the business wrote.</summary>
	private static void Put(IXLCell cell, object? value)
	{
		switch (value)
		{
			case null:
				break;
			case int number:
				cell.Value = number;
				break;
			case long number:
				cell.Value = (double)number;
				break;
			case string text:
				cell.Value = text;
				break;
			case SheetCell { Kind: CellKind.Blank }:
				break;
			case SheetCell { Kind: CellKind.Number, Number: double number }:
				cell.Value = number;
				break;
			case SheetCell sheetCell:
				cell.Value = sheetCell.Text;
				break;
			default:
				throw new InvalidOperationException($"The workbook cannot write a {value.GetType().Name}; this is a bug.");
		}
	}
}
