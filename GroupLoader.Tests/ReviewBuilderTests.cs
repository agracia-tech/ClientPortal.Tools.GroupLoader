using GroupLoader.Domain;
using GroupLoader.Input;
using GroupLoader.Loading;
using GroupLoader.Parsing;
using GroupLoader.Review;
using static GroupLoader.Tests.MasterRows;

namespace GroupLoader.Tests;

/// <summary>
/// Where each row lands once what is on record and the procedure's answers are known: the turned-off rules, the
/// key that mixes 0-lives rows with live ones, and the messages per load result.
/// </summary>
public sealed class ReviewBuilderTests
{
	private static readonly GroupKey EastCommercialMedical = FakeReference.Key(FakeReference.AcmeEast, FakeReference.Commercial, FakeReference.Mx);

	/* ---- 0 lives ------------------------------------------------------------------------------ */

	[Fact]
	public void Zero_lives_with_nothing_on_record_is_not_active()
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
	public void Zero_lives_while_lives_are_still_on_record_asks_the_business()
	{
		var book = Build(rows: [Row(lives: 0)], onRecord: [OnFile(EastCommercialMedical, 1_250)]);

		var line = Assert.Single(book.RowsToReview);
		Assert.Equal(
			"This group is marked as turned off (0 lives), but we still have 1,250 lives on record for this sub-account in Commercial / Medical.",
			line.Found);
		Assert.Equal(
			"Please tell us whether the group is still active (and how many lives it has), or whether the lives on record should be closed.",
			line.Need);
		Assert.Equal("Commercial / Medical: 1,250 lives", line.OnRecord);
		Assert.Empty(book.NotActive);
	}

	[Fact]
	public void Several_zero_lives_rows_of_a_key_with_lives_on_record_get_the_plural_question()
	{
		var book = Build(
			rows: [Row(excelRow: 2, groupName: "Group A", lives: 0), Row(excelRow: 3, groupName: "Group B", lives: 0)],
			onRecord: [OnFile(EastCommercialMedical, 1)]);

		Assert.Equal(2, book.RowsToReview.Count);
		Assert.All(book.RowsToReview, line => Assert.Equal(
			"All the groups for this sub-account in Commercial / Medical are marked as turned off (0 lives), but we still have 1 life on record.",
			line.Found));
	}

	[Fact]
	public void A_key_mixing_zero_lives_rows_and_live_rows_loads_only_the_live_rows()
	{
		var rows = new[] { Row(excelRow: 2, groupName: "Closed", lives: 0), Row(excelRow: 3, groupName: "Open", lives: 30) };

		var book = Build(
			rows: rows,
			onRecord: [OnFile(EastCommercialMedical, 30)],
			answer: plan =>
			{
				var sent = Assert.Single(plan.RowsToSend);
				Assert.Equal("Open", sent.GroupName);
				return [Loaded(EastCommercialMedical)];
			});

		Assert.Equal(2, Assert.Single(book.NotActive).Source.ExcelRow);
		Assert.Equal(1, book.Counts.Added);
		Assert.Empty(book.RowsToReview);
	}

	/* ---- the procedure's answers -------------------------------------------------------------- */

	[Fact]
	public void One_row_that_does_not_reconcile()
	{
		var book = Build(rows: [Row(lives: 25)], answer: _ => [Rejected(EastCommercialMedical, "DoesNotReconcile", onFile: 30)]);

		var line = Assert.Single(book.RowsToReview);
		Assert.Equal("This group has 25 lives. We have 30 lives on record for this sub-account in Commercial / Medical.", line.Found);
		Assert.Equal("Please confirm which number is correct.", line.Need);
	}

	[Fact]
	public void Several_rows_that_do_not_reconcile_show_their_sum_on_every_row()
	{
		var book = Build(
			rows: [Row(excelRow: 2, groupName: "A", lives: 10), Row(excelRow: 3, groupName: "B", lives: 15)],
			answer: _ => [Rejected(EastCommercialMedical, "DoesNotReconcile", onFile: 30)]);

		Assert.Equal(2, book.RowsToReview.Count);
		Assert.All(book.RowsToReview, line =>
		{
			Assert.Equal("The groups for this sub-account in Commercial / Medical add up to 25 lives. We have 30 lives on record.", line.Found);
			Assert.Equal("Please confirm the correct number of lives for each group. Together they must equal the sub-account's total.", line.Need);
		});
	}

	[Fact]
	public void No_open_row_while_lives_are_open_elsewhere()
	{
		var book = Build(
			rows: [Row()],
			onRecord: [OnFile(FakeReference.Key(FakeReference.AcmeEast, FakeReference.Medicare, FakeReference.Mx), 10_039)],
			answer: _ => [Rejected(EastCommercialMedical, "NoOpenRow")]);

		var line = Assert.Single(book.RowsToReview);
		Assert.Equal("Sub-account 101 exists and has lives recorded, but not in Commercial / Medical.", line.Found);
		Assert.Equal("Medicare / Medical: 10,039 lives", line.OnRecord);
	}

	[Fact]
	public void No_open_row_anywhere()
	{
		var book = Build(rows: [Row()], answer: _ => [Rejected(EastCommercialMedical, "NoOpenRow")]);

		var line = Assert.Single(book.RowsToReview);
		Assert.Equal("Sub-account 101 exists, but no lives are recorded for it in any LOB or YH Program.", line.Found);
		Assert.Equal("No lives on record", line.OnRecord);
	}

	[Fact]
	public void Two_groups_of_a_sub_account_with_the_same_name()
	{
		var book = Build(
			rows: [Row(excelRow: 2, groupName: "Retail", lives: 10), Row(excelRow: 3, groupName: " retail ", lives: 15)],
			answer: _ => [Rejected(EastCommercialMedical, "DuplicateGroupName")]);

		Assert.All(book.RowsToReview, line => Assert.Equal("More than one group in this sub-account is named 'Retail'.", line.Found));
	}

	[Fact]
	public void An_answer_the_tool_does_not_know_goes_to_our_team_and_is_never_dropped()
	{
		var book = Build(rows: [Row()], answer: _ => [Rejected(EastCommercialMedical, "SomethingNew")]);

		var line = Assert.Single(book.ForOurTeam);
		Assert.Equal(2, line.ExcelRow);
		Assert.Equal("The load returned 'Rejected / SomethingNew', which this tool does not explain yet.", line.WhatHappened);
		Assert.Equal(1, book.Counts.ForOurTeam);
	}

	[Fact]
	public void A_loaded_answer_for_a_key_not_in_the_file_counts_as_a_default_group()
	{
		var other = FakeReference.Key(FakeReference.AcmeWest, FakeReference.Commercial, FakeReference.Mx);

		var book = Build(rows: [Row()], answer: _ => [Loaded(EastCommercialMedical), Loaded(other)]);

		Assert.Equal(1, book.Counts.DefaultGroupsCreated);
		Assert.Equal(1, book.Counts.Added);
	}

	/* ---- up to date and corrected ------------------------------------------------------------- */

	[Fact]
	public void A_key_whose_groups_and_counts_already_match_is_not_sent()
	{
		var book = Build(
			rows: [Row(groupName: "group a", lives: 25)],
			active: [new ActiveGroup { Key = EastCommercialMedical, GroupName = "Group A ", OpenCount = 25 }],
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
		var book = Build(rows: [Row(parent: FakeReference.BetaCare)], answer: _ => [Loaded(EastCommercialMedical)]);

		var line = Assert.Single(book.Corrected);
		Assert.Equal(
			"YH Client Parent # 200 corrected to 100 (Acme Health), the parent of sub-account 101 in our records. The group was added.",
			line.WhatWeCorrected);
	}

	[Fact]
	public void The_counts_add_up()
	{
		var book = Build(
			rows:
			[
				Row(excelRow: 2),
				Row(excelRow: 3, sub: FakeReference.AcmeWest, groupName: Blank),
				Row(excelRow: 4, sub: FakeReference.BetaNorth, lives: 0),
				Row(excelRow: 5, sub: FakeReference.BetaNorth, lob: "Medicare", parent: FakeReference.BetaCare)
			],
			answer: _ =>
			[
				Loaded(EastCommercialMedical),
				Rejected(FakeReference.Key(FakeReference.BetaNorth, FakeReference.Medicare, FakeReference.Mx), "SomethingNew")
			]);

		var c = book.Counts;
		Assert.Equal(4, c.Total);
		Assert.Equal(c.Total, c.Added + c.UpToDate + c.Review + c.NotActive + c.ForOurTeam);
		Assert.Equal(1, c.Added);
		Assert.Equal(1, c.Review);
		Assert.Equal(1, c.NotActive);
		Assert.Equal(1, c.ForOurTeam);
	}

	/* ---- helpers ------------------------------------------------------------------------------ */

	internal static ReviewBook Build(
		IReadOnlyList<MasterListRow> rows,
		IReadOnlyList<LifeCountOnRecord>? onRecord = null,
		Func<LoadPlan, IReadOnlyList<LoadResultRow>>? answer = null,
		IReadOnlyList<ActiveGroup>? active = null,
		bool dryRun = false)
	{
		var reference = FakeReference.Create();
		var readings = RowParser.ParseAll(rows, reference);
		var plan = LoadPlan.Create(readings, active ?? Array.Empty<ActiveGroup>());
		var results = answer is null ? Array.Empty<LoadResultRow>() : answer(plan);

		return ReviewBuilder.Build(new ReviewInputs
		{
			Readings = readings,
			Reference = reference,
			OnRecord = OnRecord.Create(onRecord ?? Array.Empty<LifeCountOnRecord>()),
			Plan = plan,
			Results = results,
			SiblingGroups = [],
			EffectiveDate = null,
			Today = new DateOnly(2026, 11, 30),
			DryRun = dryRun
		});
	}

	internal static LifeCountOnRecord OnFile(GroupKey key, long lives) => new() { Key = key, LifeCount = lives };

	/// <summary>A loaded answer: no Reason, at least one group loaded. The Outcome text is test data.</summary>
	internal static LoadResultRow Loaded(GroupKey key) => Answer(key, outcome: "Done", reason: null, groupsLoaded: 1, onFile: null);

	internal static LoadResultRow Rejected(GroupKey key, string reason, long? onFile = null) =>
		Answer(key, outcome: "Rejected", reason: reason, groupsLoaded: 0, onFile: onFile);

	private static LoadResultRow Answer(GroupKey key, string outcome, string? reason, int? groupsLoaded, long? onFile) => new()
	{
		Key = key,
		Outcome = outcome,
		Reason = reason,
		Mode = null,
		StartDate = null,
		LivesId = null,
		OnFileCount = onFile,
		GroupsLoaded = groupsLoaded,
		LoadedTotal = null
	};
}
