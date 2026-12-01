using ClosedXML.Excel;
using GroupLoader.Input;

namespace GroupLoader.Review;

/// <summary>
/// Writes the review workbook: Arial 10 everywhere, title Arial 14 bold; navy headers with white bold text and the
/// columns we added in amber; a thin light bottom border, wrapped text, top alignment, panes frozen at B2, a filter,
/// and Lives as #,##0.
/// </summary>
internal static class ReviewWorkbookWriter
{
	internal const string ReadMeSheet = "Read me";
	internal const string ReviewSheet = "Rows to review";
	internal const string CorrectedSheet = "Corrected by us";
	internal const string NotActiveSheet = "Not active";
	internal const string TeamSheet = "For our team";

	private const string Font = "Arial";

	private static readonly XLColor Navy = XLColor.FromArgb(0x1E, 0x27, 0x61);
	private static readonly XLColor Amber = XLColor.FromArgb(0xF3, 0x9C, 0x12);
	private static readonly XLColor Rule = XLColor.FromArgb(0xD0, 0xD5, 0xE0);

	private static readonly string[] SourceHeaders =
	[
		MasterListColumns.ParentName, MasterListColumns.ParentNumber, MasterListColumns.SubNumber, MasterListColumns.Lob,
		MasterListColumns.Program, MasterListColumns.GroupName, MasterListColumns.Lives, MasterListColumns.Notes
	];

	private static readonly double[] SourceWidths = [28, 14, 14, 16, 12, 30, 10, 30];

	/// <summary>Lives is the 8th column on the three tabs that repeat the master list's columns.</summary>
	private const int LivesColumn = 8;

	internal static void Write(ReviewBook book, string path)
	{
		using var workbook = Build(book);
		workbook.SaveAs(path);
	}

	internal static void Write(ReviewBook book, Stream destination)
	{
		using var workbook = Build(book);
		workbook.SaveAs(destination);
	}

	internal static XLWorkbook Build(ReviewBook book)
	{
		var workbook = new XLWorkbook();
		workbook.Style.Font.FontName = Font;
		workbook.Style.Font.FontSize = 10;

		WriteReadMe(workbook.AddWorksheet(ReadMeSheet), book);

		WriteTable(
			sheet: workbook.AddWorksheet(ReviewSheet),
			headers: ["Row in master list", .. SourceHeaders, "What we found", "What we need from you", "What we have on record"],
			addedColumns: 3,
			widths: [10, .. SourceWidths, 50, 50, 45],
			livesColumn: LivesColumn,
			rows: book.RowsToReview.Select(l => Source(l.Source).Concat(new object?[] { l.Found, l.Need, l.OnRecord }).ToArray()).ToList());

		WriteTable(
			sheet: workbook.AddWorksheet(CorrectedSheet),
			headers: ["Row", .. SourceHeaders, "What we corrected"],
			addedColumns: 1,
			widths: [10, .. SourceWidths, 70],
			livesColumn: LivesColumn,
			rows: book.Corrected.Select(l => Source(l.Source).Append(l.WhatWeCorrected).ToArray()).ToList());

		WriteTable(
			sheet: workbook.AddWorksheet(NotActiveSheet),
			headers: ["Row", .. SourceHeaders, "How we treated it"],
			addedColumns: 1,
			widths: [10, .. SourceWidths, 60],
			livesColumn: LivesColumn,
			rows: book.NotActive.Select(l => Source(l.Source).Append(l.HowTreated).ToArray()).ToList());

		if (book.ForOurTeam.Count > 0)
		{
			WriteTable(
				sheet: workbook.AddWorksheet(TeamSheet),
				headers: ["Row", "Sub #", "LOB", "YH Program", "What happened"],
				addedColumns: 1,
				widths: [10, 14, 16, 12, 90],
				livesColumn: null,
				rows: book.ForOurTeam
					.Select(t => new object?[] { t.ExcelRow, t.SubNumber, t.Lob, t.Program, t.WhatHappened })
					.ToList());
		}

		return workbook;
	}

	private static void WriteReadMe(IXLWorksheet sheet, ReviewBook book)
	{
		sheet.Column(1).Width = 120;
		var row = 1;

		foreach (var paragraph in ReadMe.Paragraphs(book))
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

	/// <summary>The master list's values as written, in the order of <see cref="SourceHeaders"/>, after the row number.</summary>
	private static object?[] Source(MasterListRow row) =>
		[row.ExcelRow, row.ParentName, row.ParentNumber, row.SubNumber, row.Lob, row.Program, row.GroupName, row.Lives, row.Notes];

	private static void WriteTable(
		IXLWorksheet sheet,
		IReadOnlyList<string> headers,
		int addedColumns,
		IReadOnlyList<double> widths,
		int? livesColumn,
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

		if (livesColumn is int lives && rows.Count > 0)
		{
			sheet.Range(2, lives, lastRow, lives).Style.NumberFormat.Format = "#,##0";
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
