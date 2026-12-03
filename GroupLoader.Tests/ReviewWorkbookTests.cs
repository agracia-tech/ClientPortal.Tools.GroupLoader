using ClosedXML.Excel;
using GroupLoader.Domain;
using GroupLoader.Review;
using static GroupLoader.Tests.FakeReference;
using static GroupLoader.Tests.MasterRows;
using static GroupLoader.Tests.ReviewBuilderTests;

namespace GroupLoader.Tests;

/// <summary>The review workbook as the business opens it: its tabs, its counts and its sentences, and no CRM comparison.</summary>
public sealed class ReviewWorkbookTests
{
	private static readonly GroupKey East = Key(AcmeEast, Commercial, Mx);

	[Fact]
	public void The_tabs_exist_in_order()
	{
		using var workbook = Reopen(MixedBook(dryRun: false));

		Assert.Equal(
			new[] { ReviewWorkbookWriter.ReadMeSheet, ReviewWorkbookWriter.ReviewSheet, ReviewWorkbookWriter.NotActiveSheet, ReviewWorkbookWriter.CorrectedSheet },
			workbook.Worksheets.Select(w => w.Name));
	}

	[Fact]
	public void For_our_team_appears_only_when_it_has_rows()
	{
		var book = Build(rows: [Row()], answer: _ => [Answer(East, "Rejected", "SomethingNew")]);

		using var workbook = Reopen(book);

		Assert.Contains(workbook.Worksheets, w => w.Name == ReviewWorkbookWriter.TeamSheet);
	}

	[Fact]
	public void The_counts_add_up()
	{
		var c = MixedBook(dryRun: false).Counts;

		Assert.Equal(c.Total, c.Added + c.UpToDate + c.Ready + c.Review + c.NotActive + c.ForOurTeam);
	}

	[Fact]
	public void A_row_with_two_problems_gets_one_combined_sentence()
	{
		using var workbook = Reopen(MixedBook(dryRun: false));
		var sheet = workbook.Worksheet(ReviewWorkbookWriter.ReviewSheet);

		Assert.Equal("What we found", sheet.Cell(1, 10).GetString());
		Assert.Equal(3, sheet.Cell(2, 1).GetValue<int>());
		Assert.Equal("The Group Name is blank; the LOB is blank.", sheet.Cell(2, 10).GetString());
		Assert.Equal($"Please add the group name; set the LOB to {ActiveLobList}.", sheet.Cell(2, 11).GetString());
	}

	[Fact]
	public void No_column_or_message_compares_the_list_with_the_crm()
	{
		using var workbook = Reopen(MixedBook(dryRun: false));
		var sheet = workbook.Worksheet(ReviewWorkbookWriter.ReviewSheet);

		Assert.Equal(
			new[]
			{
				"Row in master list", "Parent Name", "YH Client Parent #", "YH Client Sub #", "LOB", "YH Program", "Group Name", "Lives", "Notes",
				"What we found", "What we need from you"
			},
			ReviewWorkbookWriter.ReviewHeaders);
		Assert.True(sheet.Cell(1, 12).IsEmpty());

		var texts = sheet.CellsUsed().Select(c => c.GetString()).ToList();
		Assert.DoesNotContain(texts, t => t.Contains("on record", StringComparison.OrdinalIgnoreCase));
		Assert.DoesNotContain(texts, t => t.Contains("CRM", StringComparison.Ordinal));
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
		var paragraphs = workbook.Worksheet(ReviewWorkbookWriter.ReadMeSheet).Column(1).CellsUsed().Select(c => c.GetString()).ToList();

		Assert.Equal(ReadMe.Title, paragraphs[0]);
		Assert.Contains("Thank you for the master client list. 1 of its 4 rows was added.", paragraphs);
		Assert.Contains("Checked on November 30, 2026.", paragraphs);
		Assert.Equal("Dry run: nothing was saved.", paragraphs[^1]);
	}

	[Fact]
	public void The_read_me_does_not_claim_the_parent_name_was_checked()
	{
		using var workbook = Reopen(MixedBook(dryRun: false));
		var paragraphs = workbook.Worksheet(ReviewWorkbookWriter.ReadMeSheet).Column(1).CellsUsed().Select(c => c.GetString()).ToList();

		Assert.Contains(
			"1 row had a YH Client Parent # that does not match our records. We used the parent of the YH Client Sub # from our records, " +
			"so nothing is needed from you for the parent. It is on the 'Corrected by us' tab so the master list can be updated to match.",
			paragraphs);
	}

	/* ---- helpers ------------------------------------------------------------------------------ */

	/// <summary>
	/// Row 2 loads; row 3 has two problems; row 4 is turned off (NA); row 5 has its parent corrected and the
	/// procedure rejects it as an invalid row.
	/// </summary>
	private static ReviewBook MixedBook(bool dryRun) => Build(
		rows:
		[
			Row(excelRow: 2),
			Row(excelRow: 3, groupName: MasterRows.Blank, lob: MasterRows.Blank),           
			Row(excelRow: 4, sub: "NA", lives: 0),
			Row(excelRow: 5, sub: AcmeWest, parent: BetaCare)
		],
		answer: _ => [Answer(East, "Loaded"), Answer(Key(AcmeWest, Commercial, Mx), "Rejected", "InvalidRow")],
		dryRun: dryRun);

	private static XLWorkbook Reopen(ReviewBook book)
	{
		var stream = new MemoryStream();
		ReviewWorkbookWriter.Write(book, stream);
		stream.Position = 0;
		return new XLWorkbook(stream);
	}
}
