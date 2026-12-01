using ClosedXML.Excel;
using GroupLoader.Review;
using static GroupLoader.Tests.MasterRows;
using static GroupLoader.Tests.ReviewBuilderTests;

namespace GroupLoader.Tests;

/// <summary>The workbook as the business opens it: its tabs, its counts and its sentences.</summary>
public sealed class ReviewWorkbookTests
{
	private static readonly Domain.GroupKey EastCommercialMedical =
		FakeReference.Key(FakeReference.AcmeEast, FakeReference.Commercial, FakeReference.Mx);

	[Fact]
	public void The_three_tabs_exist_after_the_read_me()
	{
		using var workbook = Reopen(MixedBook(dryRun: false));

		Assert.Equal(
			new[] { ReviewWorkbookWriter.ReadMeSheet, ReviewWorkbookWriter.ReviewSheet, ReviewWorkbookWriter.CorrectedSheet, ReviewWorkbookWriter.NotActiveSheet },
			workbook.Worksheets.Select(w => w.Name));
	}

	[Fact]
	public void For_our_team_appears_only_when_it_has_rows()
	{
		var book = Build(rows: [Row()], answer: _ => [Rejected(EastCommercialMedical, "SomethingNew")]);

		using var workbook = Reopen(book);

		Assert.Contains(workbook.Worksheets, w => w.Name == ReviewWorkbookWriter.TeamSheet);
	}

	[Fact]
	public void The_counts_add_up()
	{
		var c = MixedBook(dryRun: false).Counts;

		Assert.Equal(c.Total, c.Added + c.UpToDate + c.Review + c.NotActive + c.ForOurTeam);
	}

	[Fact]
	public void A_row_with_two_problems_gets_one_combined_sentence()
	{
		using var workbook = Reopen(MixedBook(dryRun: false));
		var sheet = workbook.Worksheet(ReviewWorkbookWriter.ReviewSheet);

		Assert.Equal("What we found", sheet.Cell(1, 10).GetString());
		Assert.Equal(3, sheet.Cell(2, 1).GetValue<int>());
		Assert.Equal("The Group Name is blank; the LOB is blank.", sheet.Cell(2, 10).GetString());
		Assert.Equal($"Please add the group name; set the LOB to {FakeReference.ActiveLobList}.", sheet.Cell(2, 11).GetString());
		Assert.Equal("Commercial / Medical: 25 lives", sheet.Cell(2, 12).GetString());
	}

	[Fact]
	public void The_file_values_are_written_as_written()
	{
		using var workbook = Reopen(MixedBook(dryRun: false));
		var sheet = workbook.Worksheet(ReviewWorkbookWriter.NotActiveSheet);

		Assert.Equal("NA", sheet.Cell(2, 4).GetString());
		Assert.Equal(0, sheet.Cell(2, 8).GetValue<int>());
		Assert.Equal("#,##0", sheet.Cell(2, 8).Style.NumberFormat.Format);
	}

	[Fact]
	public void The_read_me_states_the_date_and_a_dry_run()
	{
		using var workbook = Reopen(MixedBook(dryRun: true));
		var paragraphs = workbook.Worksheet(ReviewWorkbookWriter.ReadMeSheet)
			.Column(1)
			.CellsUsed()
			.Select(c => c.GetString())
			.ToList();

		Assert.Equal(ReadMe.Title, paragraphs[0]);
		Assert.Contains("Thank you for the master client list. 1 of its 4 rows was added.", paragraphs);
		Assert.Contains("Checked on November 30, 2026.", paragraphs);
		Assert.Equal("Dry run: nothing was saved.", paragraphs[^1]);
	}

	/* ---- helpers ------------------------------------------------------------------------------ */

	/// <summary>
	/// Row 2 loads; row 3 has two problems; row 4 is turned off (NA); row 5 has its parent corrected and the
	/// procedure answers that it does not reconcile.
	/// </summary>
	private static ReviewBook MixedBook(bool dryRun) => Build(
		rows:
		[
			Row(excelRow: 2),
			Row(excelRow: 3, groupName: Blank, lob: Blank),
			Row(excelRow: 4, sub: "NA", lives: 0),
			Row(excelRow: 5, sub: FakeReference.AcmeWest, parent: FakeReference.BetaCare)
		],
		onRecord: [OnFile(EastCommercialMedical, 25)],
		answer: _ =>
		[
			Loaded(EastCommercialMedical),
			Rejected(FakeReference.Key(FakeReference.AcmeWest, FakeReference.Commercial, FakeReference.Mx), "DoesNotReconcile", onFile: 40)
		],
		dryRun: dryRun);

	private static XLWorkbook Reopen(ReviewBook book)
	{
		var stream = new MemoryStream();
		ReviewWorkbookWriter.Write(book, stream);
		stream.Position = 0;
		return new XLWorkbook(stream);
	}
}
