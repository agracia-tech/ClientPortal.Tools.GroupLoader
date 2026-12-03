using GroupLoader.Approval;
using GroupLoader.Domain;
using GroupLoader.Input;
using GroupLoader.Loading;
using GroupLoader.Parsing;
using GroupLoader.Review;
using static GroupLoader.Tests.FakeReference;
using static GroupLoader.Tests.MasterRows;

namespace GroupLoader.Tests;

/// <summary>
/// --apply in three steps, against a fake database: step 1 (CRM changes of keys with no group) and step 2 (one load
/// for them) run before any step 3 key; a step 3 key is one unit, rolled back whole when its load is not Loaded.
/// </summary>
public sealed class ApplyRunnerTests
{
	private static readonly GroupKey East = Key(AcmeEast, Commercial, Mx);
	private static readonly GroupKey West = Key(AcmeWest, Commercial, Mx);
	private static readonly GroupKey North = Key(BetaNorth, Commercial, Mx);

	[Fact]
	public async Task Steps_1_and_2_run_before_any_step_3_key()
	{
		// West: new, no group ever (steps 1 and 2). North: already right, no group ever (step 2). East: changes, has groups (step 3).
		var run = await Run(
			rows:
			[
				Row(excelRow: 2, sub: AcmeEast, lives: 25),
				Row(excelRow: 3, sub: AcmeWest, lives: 10),
				Row(excelRow: 4, sub: BetaNorth, parent: BetaCare, parentName: "Beta Care", lives: 5)
			],
			open: [Open(East, 30, livesId: 7), Open(North, 5, livesId: 8)],
			approved: [West, East],
			everGrouped: [East]);

		var log = run.Outcome.Log.ToList();
		var lastStep1 = log.FindLastIndex(l => l.StartsWith("step 1", StringComparison.Ordinal));
		var step2 = log.FindIndex(l => l.StartsWith("step 2", StringComparison.Ordinal));
		var firstStep3 = log.FindIndex(l => l.StartsWith("step 3", StringComparison.Ordinal));

		Assert.True(lastStep1 >= 0 && step2 > lastStep1 && firstStep3 > step2, string.Join(" | ", log));
		Assert.Equal("step 2 load 102/1/10, 201/1/10", log[step2]);
		Assert.Equal(
			new[] { "begin", "insert 102 10", "commit", "load 102, 201", "begin", "deactivate 7", "insert 101 25", "load 101", "commit" },
			run.Database.Calls);
		Assert.Equal(2, run.Outcome.CrmApplied.Count);
	}

	[Fact]
	public async Task A_rejected_step_3_key_is_rolled_back_with_its_crm_change_and_goes_to_our_team()
	{
		var run = await Run(
			rows: [Row(sub: AcmeEast, lives: 25)],
			open: [Open(East, 30, livesId: 7)],
			approved: [East],
			everGrouped: [East],
			answer: rows => [ReviewBuilderTests.Answer(East, "Rejected", "DoesNotReconcile")]);

		Assert.Equal(new[] { "begin", "deactivate 7", "insert 101 25", "load 101", "rollback" }, run.Database.Calls);
		Assert.Empty(run.Outcome.CrmApplied);

		var book = Review(run);
		var line = Assert.Single(book.ForOurTeam);
		Assert.Equal(
			"The load refused this sub-account's groups (Rejected / DoesNotReconcile); its CRM change was undone, so nothing changed for it.",
			line.WhatHappened);
		Assert.Empty(book.RowsToReview);
	}

	[Fact]
	public async Task A_step_3_key_rejected_for_a_repeated_name_is_rolled_back_and_goes_to_rows_to_review()
	{
		var run = await Run(
			rows: [Row(excelRow: 2, sub: AcmeEast, groupName: "Retail", lives: 10), Row(excelRow: 3, sub: AcmeEast, groupName: " retail ", lives: 15)],
			open: [Open(East, 30, livesId: 7)],
			approved: [East],
			everGrouped: [East],
			answer: rows => [ReviewBuilderTests.Answer(East, "Rejected", "DuplicateGroupName")]);

		Assert.Equal("rollback", run.Database.Calls[^1]);
		Assert.DoesNotContain("commit", run.Database.Calls);

		var book = Review(run);
		Assert.Equal(2, book.RowsToReview.Count);
		Assert.All(book.RowsToReview, l => Assert.Equal("More than one group in this sub-account is named 'Retail'.", l.Found));
		Assert.Empty(book.ForOurTeam);
	}

	[Fact]
	public async Task A_no_change_key_whose_groups_differ_goes_through_step_3_with_no_crm_call()
	{
		var run = await Run(
			rows: [Row(sub: AcmeEast, groupName: "New name", lives: 25)],
			open: [Open(East, 25, livesId: 7)],
			approved: [],
			everGrouped: [East],
			active: [new ActiveGroup { Key = East, GroupName = "Old name", OpenCount = 25 }]);

		Assert.Equal(new[] { "begin", "load 101", "commit" }, run.Database.Calls);
		Assert.Contains("step 3 101/1/10", run.Outcome.Log);
	}

	[Fact]
	public async Task A_no_change_key_whose_groups_already_match_is_skipped()
	{
		var run = await Run(
			rows: [Row(sub: AcmeEast, groupName: "Group A", lives: 25)],
			open: [Open(East, 25, livesId: 7)],
			approved: [],
			everGrouped: [East],
			active: [new ActiveGroup { Key = East, GroupName = " group a", OpenCount = 25 }]);

		Assert.Empty(run.Database.Calls);
		Assert.Contains(East, run.Plan.UpToDateKeys);
	}

	[Fact]
	public async Task A_dry_run_rolls_a_rejected_step_3_key_back_to_its_savepoint_and_goes_on()
	{
		var run = await Run(
			rows: [Row(excelRow: 2, sub: AcmeEast, lives: 25), Row(excelRow: 3, sub: AcmeWest, lives: 10)],
			open: [Open(East, 30, livesId: 7), Open(West, 12, livesId: 8)],
			approved: [East, West],
			everGrouped: [East, West],
			answer: rows => rows[0].Key == East
				? new[] { ReviewBuilderTests.Answer(East, "Rejected", "SomethingNew") }
				: new[] { ReviewBuilderTests.Answer(rows[0].Key, "Loaded") },
			dryRun: true);

		Assert.Equal(
			new[]
			{
				"begin",
				"save", "deactivate 7", "insert 101 25", "load 101", "rollback to savepoint",
				"save", "deactivate 8", "insert 102 10", "load 102",
				"rollback"
			},
			run.Database.Calls);
		Assert.Contains(West, run.Outcome.CrmApplied);
	}

	/* ---- set to 0 keeps the groups with 0 lives ---------------------------------------------- */

	[Fact]
	public async Task A_set_to_0_key_sends_its_rows_with_0_lives_and_keeps_the_groups()
	{
		var run = await Run(
			rows: [Row(excelRow: 2, sub: AcmeEast, groupName: "A", lives: 0), Row(excelRow: 3, sub: AcmeEast, groupName: "B", lives: 0)],
			open: [Open(East, 30, livesId: 7)],
			approved: [East],
			everGrouped: [East]);

		Assert.Equal(new[] { "begin", "deactivate 7", "insert 101 0", "load 101", "commit" }, run.Database.Calls);
		var sent = Assert.Single(run.Database.Loads);
		Assert.Equal(new[] { ("A", 0), ("B", 0) }, sent.Select(r => (r.GroupName, r.LifeCount)));

		var book = Review(run);
		Assert.Equal(2, book.NotActive.Count);
		Assert.All(book.NotActive, l => Assert.Equal(
			"0 lives: turned off. The group is kept with 0 lives and the lives in the CRM were set to 0.", l.HowTreated));
	}

	[Fact]
	public async Task The_repeated_name_check_covers_the_0_lives_rows_of_a_set_to_0_key()
	{
		var run = await Run(
			rows: [Row(excelRow: 2, sub: AcmeEast, groupName: "Retail", lives: 0), Row(excelRow: 3, sub: AcmeEast, groupName: " retail ", lives: 0)],
			open: [Open(East, 30, livesId: 7)],
			approved: [East],
			everGrouped: [East],
			answer: rows => [ReviewBuilderTests.Answer(East, "Rejected", "DuplicateGroupName")]);

		Assert.Equal("rollback", run.Database.Calls[^1]);

		var book = Review(run);
		Assert.Equal(2, book.RowsToReview.Count);
		Assert.All(book.RowsToReview, l => Assert.Equal("More than one group in this sub-account is named 'Retail'.", l.Found));
		Assert.Empty(book.NotActive);
	}

	/* ---- helpers ------------------------------------------------------------------------------ */

	internal sealed record Ran
	{
		public required IReadOnlyList<RowReading> Readings { get; init; }

		public required LoadPlan Plan { get; init; }

		public required ApplyOutcome Outcome { get; init; }

		public required FakeApplyDatabase Database { get; init; }
	}

	/// <param name="rows">The master list.</param>
	/// <param name="open">The crm.LifeCounts rows open today.</param>
	/// <param name="approved">Keys whose CRM change was approved.</param>
	/// <param name="everGrouped">Keys with any crm.ClientGroup row.</param>
	/// <param name="active">Groups active today.</param>
	/// <param name="answer">What the procedure answers; Loaded for every key unless the test says otherwise.</param>
	/// <param name="dryRun">One outer transaction with a savepoint per key.</param>
	internal static async Task<Ran> Run(
		IReadOnlyList<MasterListRow> rows,
		IReadOnlyList<LifeCountOnRecord> open,
		IReadOnlyList<GroupKey> approved,
		IReadOnlyList<GroupKey> everGrouped,
		IReadOnlyList<ActiveGroup>? active = null,
		Func<IReadOnlyList<GroupLoadRow>, IReadOnlyList<LoadResultRow>>? answer = null,
		bool dryRun = false)
	{
		var reference = Create();
		var readings = RowParser.ParseAll(rows, reference);
		var crmPlan = CrmPlanner.Create(
			readings: readings,
			reference: reference,
			onRecord: OnRecord.Create(open),
			today: Today,
			enforceSingleChannel: true);
		var noChange = crmPlan.Values.Where(p => p.HeldBack is null && p.Action == CrmAction.NoChange).Select(p => p.Key).ToHashSet();
		var approvedSet = approved.ToHashSet();
		var plan = LoadPlan.Create(
			readings: readings,
			activeGroups: active ?? Array.Empty<ActiveGroup>(),
			allowedKeys: noChange.Concat(approvedSet).ToHashSet(),
			zeroLivesKeys: approvedSet.Where(k => crmPlan[k].Action == CrmAction.SetZero).ToHashSet(),
			upToDateCandidates: noChange);

		var database = new FakeApplyDatabase();

		if (answer is not null)
		{
			database.Answer = answer;
		}

		var outcome = await ApplyRunner.RunAsync(
			database,
			new ApplyRequest
			{
				CrmPlan = crmPlan,
				Approved = approvedSet,
				EverGrouped = everGrouped.ToHashSet(),
				Plan = plan,
				User = "group-loader:test",
				Today = Today,
				DryRun = dryRun
			},
			CancellationToken.None);

		return new Ran { Readings = readings, Plan = plan, Outcome = outcome, Database = database };
	}

	/// <summary>The review workbook's content after the run, built as --apply builds it.</summary>
	internal static ReviewBook Review(Ran run) => ReviewBuilder.Build(new ReviewInputs
	{
		Mode = RunMode.Apply,
		Readings = run.Readings,
		Reference = Create(),
		Plan = new LoadPlan { RowsToSend = run.Outcome.RowsSent, UpToDateKeys = run.Plan.UpToDateKeys },
		TeamByKey = run.Outcome.TeamByKey,
		ExtraTeamLines = [],
		Results = run.Outcome.Results,
		SiblingGroups = [],
		Today = Today,
		DryRun = false
	});
}
