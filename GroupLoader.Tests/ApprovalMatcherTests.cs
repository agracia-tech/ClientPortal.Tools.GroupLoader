using GroupLoader.Approval;
using GroupLoader.Domain;
using GroupLoader.Input;
using GroupLoader.Wording;
using static GroupLoader.Tests.FakeReference;
using static GroupLoader.Tests.MasterRows;

namespace GroupLoader.Tests;

/// <summary>--apply applies a line only when it is still in the returned file with exactly the recomputed numbers.</summary>
public sealed class ApprovalMatcherTests
{
	private static readonly GroupKey East = Key(AcmeEast, Commercial, Mx);
	private static readonly GroupKey West = Key(AcmeWest, Commercial, Mx);

	[Fact]
	public void A_line_with_the_recomputed_numbers_is_applied()
	{
		var match = Match([Line(sub: AcmeEast, crmToday: 30, listTotal: 25), Line(sub: AcmeWest, crmToday: null, listTotal: 10)]);

		Assert.Equal(2, match.Approved.Count);
		Assert.Contains(East, match.Approved);
		Assert.Contains(West, match.Approved);
		Assert.Empty(match.NotApplied);
	}

	[Fact]
	public void A_line_whose_numbers_no_longer_match_is_not_applied()
	{
		var match = Match([Line(sub: AcmeEast, crmToday: 31, listTotal: 25), Line(sub: AcmeWest, crmToday: null, listTotal: 10)]);

		Assert.DoesNotContain(East, match.Approved);
		Assert.Equal(CrmMessages.ChangedAfterApproval, match.NotApplied[East]);
		Assert.Contains(West, match.Approved);
	}

	[Fact]
	public void A_new_line_that_now_shows_lives_in_the_crm_is_not_applied()
	{
		var match = Match([Line(sub: AcmeEast, crmToday: 30, listTotal: 25), Line(sub: AcmeWest, crmToday: 0, listTotal: 10)]);

		Assert.Equal(CrmMessages.ChangedAfterApproval, match.NotApplied[West]);
	}

	[Fact]
	public void A_deleted_line_is_not_applied()
	{
		var match = Match([Line(sub: AcmeWest, crmToday: null, listTotal: 10)]);

		Assert.DoesNotContain(East, match.Approved);
		Assert.Equal(CrmMessages.NotApproved, match.NotApplied[East]);
	}

	[Fact]
	public void A_line_that_matches_nothing_goes_to_our_team()
	{
		var match = Match([Line(sub: BetaNorth, crmToday: 5, listTotal: 6)]);

		var line = Assert.Single(match.Unmatched);
		Assert.Null(line.ExcelRow);
		Assert.Equal("201", line.SubNumber);
	}

	/* ---- helpers ------------------------------------------------------------------------------ */

	/// <summary>The plan: Acme East Commercial / Medical goes from 30 to 25 (Change); Acme West is new with 10 (Create).</summary>
	private static ApprovalMatch Match(IReadOnlyList<ApprovedLine> lines)
	{
		var plan = CrmPlannerTests.Plan(
			[Row(excelRow: 2, sub: AcmeEast, lives: 25), Row(excelRow: 3, sub: AcmeWest, lives: 10)],
			open: [Open(East, 30)]);

		return ApprovalMatcher.Match(plan, lines, Create());
	}

	private static ApprovedLine Line(int sub, int? crmToday, int listTotal) => new()
	{
		ExcelRow = 2,
		SubNumber = SheetCell.OfNumber(sub),
		Lob = SheetCell.OfText("Commercial"),
		Program = SheetCell.OfText("Medical"),
		CrmToday = crmToday is int crm ? SheetCell.OfNumber(crm) : SheetCell.Blank,
		ListTotal = SheetCell.OfNumber(listTotal)
	};
}
