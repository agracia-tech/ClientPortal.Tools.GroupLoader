using ClosedXML.Excel;
using GroupLoader.Input;

namespace GroupLoader.Review;

/// <summary>
/// Writes the review workbook: Read me, Rows to review, Not active, Corrected by us and, when it has rows, For
/// our team. Rows to review shows problems inside the list only; no column compares the list with the CRM.
/// </summary>
internal static class ReviewWorkbookWriter
{
	internal const string ReadMeSheet = "Read me";
	internal const string ReviewSheet = "Rows to review";
	internal const string NotActiveSheet = "Not active";
	internal const string CorrectedSheet = "Corrected by us";
	internal const string TeamSheet = "For our team";

	internal static IReadOnlyList<string> ReviewHeaders { get; } =
		["Row in master list", .. SourceHeaders(), "What we found", "What we need from you"];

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
		var workbook = WorkbookStyle.NewWorkbook();

		WorkbookStyle.WriteParagraphs(workbook.AddWorksheet(ReadMeSheet), ReadMe.Paragraphs(book));

		WorkbookStyle.WriteTable(
			sheet: workbook.AddWorksheet(ReviewSheet),
			headers: ReviewHeaders,
			addedColumns: 2,
			widths: [10, .. SourceWidths, 55, 55],
			livesColumns: [LivesColumn],
			rows: book.RowsToReview.Select(l => Source(l.Source).Concat(new object?[] { l.Found, l.Need }).ToArray()).ToList());

		WorkbookStyle.WriteTable(
			sheet: workbook.AddWorksheet(NotActiveSheet),
			headers: ["Row", .. SourceHeaders(), "How we treated it"],
			addedColumns: 1,
			widths: [10, .. SourceWidths, 60],
			livesColumns: [LivesColumn],
			rows: book.NotActive.Select(l => Source(l.Source).Append(l.HowTreated).ToArray()).ToList());

		WorkbookStyle.WriteTable(
			sheet: workbook.AddWorksheet(CorrectedSheet),
			headers: ["Row", .. SourceHeaders(), "What we corrected"],
			addedColumns: 1,
			widths: [10, .. SourceWidths, 70],
			livesColumns: [LivesColumn],
			rows: book.Corrected.Select(l => Source(l.Source).Append(l.WhatWeCorrected).ToArray()).ToList());

		if (book.ForOurTeam.Count > 0)
		{
			WorkbookStyle.WriteTable(
				sheet: workbook.AddWorksheet(TeamSheet),
				headers: ["Row", "Sub #", "LOB", "YH Program", "What happened"],
				addedColumns: 1,
				widths: [10, 14, 16, 12, 90],
				livesColumns: [],
				rows: book.ForOurTeam
					.Select(t => new object?[] { t.ExcelRow, t.SubNumber, t.Lob, t.Program, t.WhatHappened })
					.ToList());
		}

		return workbook;
	}

	private static string[] SourceHeaders() =>
	[
		MasterListColumns.ParentName, MasterListColumns.ParentNumber, MasterListColumns.SubNumber, MasterListColumns.Lob,
		MasterListColumns.Program, MasterListColumns.GroupName, MasterListColumns.Lives, MasterListColumns.Notes
	];

	/// <summary>The master list's values as written, in the order of the source headers, after the row number.</summary>
	private static object?[] Source(MasterListRow row) =>
		[row.ExcelRow, row.ParentName, row.ParentNumber, row.SubNumber, row.Lob, row.Program, row.GroupName, row.Lives, row.Notes];
}
