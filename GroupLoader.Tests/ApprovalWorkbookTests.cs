using ClosedXML.Excel;
using GroupLoader.Approval;
using GroupLoader.Domain;
using GroupLoader.Loading;
using static GroupLoader.Tests.FakeReference;
using static GroupLoader.Tests.MasterRows;

namespace GroupLoader.Tests;

/// <summary>The approval workbook: its three counts, its order, and only the lines that change the CRM.</summary>
public sealed class ApprovalWorkbookTests
{
	[Fact]
	public void The_read_me_counts_each_kind_of_change()
	{
		using var workbook = Reopen();
		var paragraphs = workbook.Worksheet(ApprovalWorkbook.ReadMeSheet).Column(1).CellsUsed().Select(c => c.GetString()).ToList();

		Assert.Equal("Master client list: lives to update in the CRM", paragraphs[0]);
		Assert.Contains("Update the number: 1 line. The CRM has a different total than the list.", paragraphs);
		Assert.Contains("New: 2 lines. The CRM has no lives yet for that sub-account, LOB and program.", paragraphs);
		Assert.Contains("Set to 0 (turned off): 1 line. Every group on the list has 0 lives, but the CRM still has lives.", paragraphs);
		Assert.Equal("Checked on November 30, 2026, against the CRM as of that day.", paragraphs[^1]);
	}

	[Fact]
	public void Lines_are_sorted_update_new_set_to_0_then_parent_then_sub_number()
	{
		using var workbook = Reopen();
		var sheet = workbook.Worksheet(ApprovalWorkbook.LinesSheet);

		Assert.Equal(ApprovalWorkbook.Headers, Enumerable.Range(1, 9).Select(c => sheet.Cell(1, c).GetString()));

		var lines = Enumerable.Range(2, 4)
			.Select(r => (Parent: sheet.Cell(r, 1).GetString(), Sub: sheet.Cell(r, 2).GetValue<int>(), Change: sheet.Cell(r, 8).GetString()))
			.ToList();

		Assert.Equal(
			new[]
			{
				("Acme Health", AcmeEast, ApprovalWorkbook.ChangeUpdate),
				("Acme Health", AcmeWest, ApprovalWorkbook.ChangeNew),
				("Beta Care", BetaNorth, ApprovalWorkbook.ChangeNew),
				("Acme Health", AcmeEast, ApprovalWorkbook.ChangeSetZero)
			},
			lines);
		Assert.True(sheet.Cell(6, 1).IsEmpty());
	}

	[Fact]
	public void Only_new_update_and_set_to_0_lines_are_listed()
	{
		var lines = ApprovalWorkbook.Lines(MixedPlan().Values, Create());

		Assert.Equal(4, lines.Count);
		Assert.All(lines, l => Assert.Contains(l.Plan.Action, new[] { CrmAction.Create, CrmAction.Change, CrmAction.SetZero }));
		Assert.All(lines, l => Assert.Null(l.Plan.HeldBack));
	}

	[Fact]
	public void A_new_line_leaves_the_crm_column_blank()
	{
		using var workbook = Reopen();
		var sheet = workbook.Worksheet(ApprovalWorkbook.LinesSheet);

		Assert.Equal(30, sheet.Cell(2, 6).GetValue<int>());
		Assert.Equal(25, sheet.Cell(2, 7).GetValue<int>());
		Assert.True(sheet.Cell(3, 6).IsEmpty());
		Assert.Equal("#,##0", sheet.Cell(2, 6).Style.NumberFormat.Format);
	}

	/* ---- helpers ------------------------------------------------------------------------------ */

	/// <summary>
	/// Update: Acme East Commercial 30 → 25. New: Acme West 10, Beta North 5. Set to 0: Acme East Medicare 7 → 0.
	/// Not listed: Acme East Exchange (already 12), Acme Closed (not active, held back).
	/// </summary>
	private static IReadOnlyDictionary<GroupKey, CrmKeyPlan> MixedPlan() => CrmPlannerTests.Plan(
		[
			Row(excelRow: 2, sub: AcmeEast, lives: 25),
			Row(excelRow: 3, sub: AcmeWest, lives: 10),
			Row(excelRow: 4, sub: BetaNorth, parent: BetaCare, parentName: "Beta Care", lives: 5),
			Row(excelRow: 5, sub: AcmeEast, lob: "Medicare", lives: 0),
			Row(excelRow: 6, sub: AcmeEast, lob: "Exchange", lives: 12),
			Row(excelRow: 7, sub: AcmeInactive, lives: 8)
		],
		open:
		[
			Open(Key(AcmeEast, Commercial, Mx), 30, livesId: 1),
			Open(Key(AcmeEast, Medicare, Mx), 7, livesId: 2),
			Open(Key(AcmeEast, Exchange, Mx), 12, livesId: 3)
		]);

	private static XLWorkbook Reopen()
	{
		var stream = new MemoryStream();
		ApprovalWorkbook.Write(ApprovalWorkbook.Lines(MixedPlan().Values, Create()), Today, stream);
		stream.Position = 0;
		return new XLWorkbook(stream);
	}
}
