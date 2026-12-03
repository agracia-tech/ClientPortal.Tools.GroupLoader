using GroupLoader.Domain;
using GroupLoader.Input;
using GroupLoader.Loading;
using GroupLoader.Parsing;
using GroupLoader.Review;
using static GroupLoader.Tests.FakeReference;
using static GroupLoader.Tests.MasterRows;

namespace GroupLoader.Tests;

/// <summary>
/// Where each row lands: 0 lives, a key held back by a problem row, a key for our team, plan mode, and the load's
/// answers. Nothing here compares the list with the CRM.
/// </summary>
public sealed class ReviewBuilderTests
{
	private static readonly GroupKey East = Key(AcmeEast, Commercial, Mx);

	/* ---- 0 lives ------------------------------------------------------------------------------ */

	[Fact]
	public void Zero_lives_is_not_active()
	{
		var book = Build(rows: [Row(lives: 0)]);

		var line = Assert.Single(book.NotActive);
		Assert.Equal("0 lives: treated as turned off. No group was created and nothing is needed.", line.HowTreated);
		Assert.Empty(book.RowsToReview);
	}

	[Fact]
	public void Zero_lives_marked_NA_is_not_active_as_NA()
	{
		var book = Build(rows: [Row(sub: "NA", lives: 0)]);

		var line = Assert.Single(book.NotActive);
		Assert.Equal("Marked NA with 0 lives: treated as not active. No group was created and nothing is needed.", line.HowTreated);
	}

	[Fact]
	public void A_key_mixing_zero_lives_rows_and_live_rows_loads_only_the_live_rows()
	{
		var book = Build(
			rows: [Row(excelRow: 2, groupName: "Closed", lives: 0), Row(excelRow: 3, groupName: "Open", lives: 30)],
			answer: plan =>
			{
				Assert.Equal("Open", Assert.Single(plan.RowsToSend).GroupName);
				return [Answer(East, "Loaded")];
			});

		Assert.Equal(2, Assert.Single(book.NotActive).Source.ExcelRow);
		Assert.Equal(1, book.Counts.Added);
	}

	/* ---- a problem on one row holds the whole key back ---------------------------------------- */

	[Fact]
	public void The_good_rows_of_a_key_with_a_problem_row_wait_for_it()
	{
		var book = Build(
			rows: [Row(excelRow: 2, groupName: "Good"), Row(excelRow: 3, groupName: Blank)],
			answer: plan =>
			{
				Assert.Empty(plan.RowsToSend);
				return [];
			});

		Assert.Equal(2, book.RowsToReview.Count);
		var good = Assert.Single(book.RowsToReview, l => l.Source.ExcelRow == 2);
		Assert.Equal("Another row of this sub-account, LOB and program needs a change first (row 3).", good.Found);
		Assert.Equal("No change needed on this row.", good.Need);
	}

	/* ---- keys for our team -------------------------------------------------------------------- */

	[Fact]
	public void Every_row_of_a_key_for_our_team_goes_there_with_its_reason()
	{
		var book = Build(
			rows: [Row(excelRow: 2, groupName: "A", lives: 10), Row(excelRow: 3, groupName: "B", lives: 0)],
			teamByKey: new Dictionary<GroupKey, string> { [East] = "Held back for a test." });

		Assert.Equal(2, book.ForOurTeam.Count);
		Assert.All(book.ForOurTeam, t => Assert.Equal("Held back for a test.", t.WhatHappened));
		Assert.Empty(book.NotActive);
		Assert.Equal(2, book.Counts.ForOurTeam);
	}

	/* ---- plan mode ---------------------------------------------------------------------------- */

	[Fact]
	public void In_plan_mode_good_rows_are_ready_to_be_added()
	{
		var book = Build(rows: [Row()], mode: RunMode.Plan);

		Assert.Equal(1, book.Counts.Ready);
		Assert.Equal(0, book.Counts.Added);
		Assert.Empty(book.RowsToReview);
	}

	/* ---- the load's answers ------------------------------------------------------------------- */

	[Fact]
	public void Loaded_is_added()
	{
		var book = Build(rows: [Row()], answer: _ => [Answer(East, "Loaded")]);

		Assert.Equal(1, book.Counts.Added);
	}

	[Fact]
	public void Two_groups_of_a_sub_account_with_the_same_name()
	{
		var book = Build(
			rows: [Row(excelRow: 2, groupName: "Retail", lives: 10), Row(excelRow: 3, groupName: " retail ", lives: 15)],
			answer: _ => [Answer(East, "Rejected", "DuplicateGroupName")]);

		Assert.Equal(2, book.RowsToReview.Count);
		Assert.All(book.RowsToReview, line => Assert.Equal("More than one group in this sub-account is named 'Retail'.", line.Found));
	}

	[Theory]
	[InlineData("DoesNotReconcile")]
	[InlineData("NoOpenRow")]
	public void A_crm_comparison_answer_is_never_shown_to_the_business(string reason)
	{
		var book = Build(rows: [Row()], answer: _ => [Answer(East, "Rejected", reason)]);

		Assert.Empty(book.RowsToReview);
		var line = Assert.Single(book.ForOurTeam);
		Assert.Equal($"The load returned 'Rejected / {reason}', which this tool does not explain yet.", line.WhatHappened);
	}

	[Fact]
	public void An_outcome_the_tool_does_not_know_goes_to_our_team_raw()
	{
		var book = Build(rows: [Row()], answer: _ => [Answer(East, "Postponed")]);

		Assert.Equal("The load returned 'Postponed / ', which this tool does not explain yet.", Assert.Single(book.ForOurTeam).WhatHappened);
	}

	[Fact]
	public void Default_answers_for_keys_not_in_the_file_are_counted()
	{
		var book = Build(
			rows: [Row()],
			answer: _ =>
			[
				Answer(East, "Loaded"),
				Answer(Key(AcmeWest, Commercial, Mx), "DefaultCreated"),
				Answer(Key(BetaNorth, Commercial, Mx), "DefaultNotCreated")
			]);

		Assert.Equal(1, book.Counts.DefaultGroupsCreated);
		Assert.Equal(1, book.Counts.DefaultGroupsNotCreated);
		Assert.Empty(book.ForOurTeam);
	}

	/* ---- up to date and corrected ------------------------------------------------------------- */

	[Fact]
	public void A_key_whose_groups_and_counts_already_match_is_not_sent()
	{
		var book = Build(
			rows: [Row(groupName: "group a", lives: 25)],
			active: [new ActiveGroup { Key = East, GroupName = "Group A ", OpenCount = 25 }],
			answer: plan =>
			{
				Assert.Empty(plan.RowsToSend);
				return [];
			});

		Assert.Equal(1, book.Counts.UpToDate);
	}

	[Fact]
	public void A_corrected_parent_says_the_group_was_added()
	{
		var book = Build(rows: [Row(parent: BetaCare)], answer: _ => [Answer(East, "Loaded")]);

		Assert.Equal(
			"YH Client Parent # 200 corrected to 100 (Acme Health), the parent of sub-account 101 in our records. The group was added.",
			Assert.Single(book.Corrected).WhatWeCorrected);
	}

	[Fact]
	public void The_counts_add_up()
	{
		var book = Build(
			rows:
			[
				Row(excelRow: 2),
				Row(excelRow: 3, sub: AcmeWest, groupName: Blank),
				Row(excelRow: 4, sub: BetaNorth, lives: 0),
				Row(excelRow: 5, sub: BetaNorth, lob: "Medicare", parent: BetaCare)
			],
			answer: _ => [Answer(East, "Loaded"), Answer(Key(BetaNorth, Medicare, Mx), "Rejected", "SomethingNew")]);

		var c = book.Counts;
		Assert.Equal(4, c.Total);
		Assert.Equal(c.Total, c.Added + c.UpToDate + c.Ready + c.Review + c.NotActive + c.ForOurTeam);
		Assert.Equal(1, c.Added);
		Assert.Equal(1, c.Review);
		Assert.Equal(1, c.NotActive);
		Assert.Equal(1, c.ForOurTeam);
	}

	/* ---- helpers ------------------------------------------------------------------------------ */

	/// <summary>
	/// Builds the review: every key with rows that has no list problem and is not in <paramref name="teamByKey"/>
	/// may be sent (as --apply does after the CRM changes); <paramref name="answer"/> stands in for the procedure.
	/// </summary>
	internal static ReviewBook Build(
		IReadOnlyList<MasterListRow> rows,
		RunMode mode = RunMode.Apply,
		Func<LoadPlan, IReadOnlyList<LoadResultRow>>? answer = null,
		IReadOnlyList<ActiveGroup>? active = null,
		IReadOnlyDictionary<GroupKey, string>? teamByKey = null,
		bool dryRun = false)
	{
		var reference = Create();
		var readings = RowParser.ParseAll(rows, reference);
		var team = teamByKey ?? new Dictionary<GroupKey, string>();
		var allowed = readings.OfType<LoadableRow>().Select(r => r.Group.Key).Where(k => !team.ContainsKey(k)).ToHashSet();
		var plan = LoadPlan.Create(
			readings: readings,
			activeGroups: active ?? Array.Empty<ActiveGroup>(),
			allowedKeys: allowed,
			zeroLivesKeys: new HashSet<GroupKey>(),
			upToDateCandidates: allowed);
		var results = answer is null ? Array.Empty<LoadResultRow>() : answer(plan);

		return ReviewBuilder.Build(new ReviewInputs
		{
			Mode = mode,
			Readings = readings,
			Reference = reference,
			Plan = plan,
			TeamByKey = team,
			ExtraTeamLines = [],
			Results = mode == RunMode.Plan ? Array.Empty<LoadResultRow>() : results,
			SiblingGroups = [],
			Today = Today,
			DryRun = dryRun
		});
	}

	internal static LoadResultRow Answer(GroupKey key, string outcome, string? reason = null) => new()
	{
		Key = key,
		Outcome = outcome,
		Reason = reason,
		Mode = null,
		StartDate = null,
		LivesId = null,
		OnFileCount = null,
		GroupsLoaded = null,
		LoadedTotal = null
	};
}
