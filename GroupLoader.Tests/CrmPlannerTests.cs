using GroupLoader.Domain;
using GroupLoader.Input;
using GroupLoader.Loading;
using GroupLoader.Parsing;
using static GroupLoader.Tests.FakeReference;
using static GroupLoader.Tests.MasterRows;

namespace GroupLoader.Tests;

/// <summary>The CRM plan per key: each action, and each reason a key is held back. Catalogs and the CRM are fakes.</summary>
public sealed class CrmPlannerTests
{
	private static readonly GroupKey East = Key(AcmeEast, Commercial, Mx);

	/* ---- actions ------------------------------------------------------------------------------ */

	[Fact]
	public void The_crm_already_holds_the_list_total()
	{
		var plan = Single([Row(lives: 25)], open: [Open(East, 25)]);

		Assert.Equal(CrmAction.NoChange, plan.Action);
		Assert.Null(plan.HeldBack);
		Assert.False(plan.NeedsApproval);
	}

	[Fact]
	public void No_open_row_and_lives_on_the_list_is_a_new_line()
	{
		var plan = Single([Row(lives: 25)], open: []);

		Assert.Equal(CrmAction.Create, plan.Action);
		Assert.Null(plan.CrmToday);
		Assert.True(plan.NeedsApproval);
	}

	[Fact]
	public void Another_number_in_the_crm_is_an_update()
	{
		var plan = Single([Row(lives: 25)], open: [Open(East, 30)]);

		Assert.Equal(CrmAction.Change, plan.Action);
		Assert.Equal(30L, plan.CrmToday);
		Assert.Equal(25L, plan.ListTotal);
	}

	[Fact]
	public void Every_row_at_0_while_the_crm_has_lives_sets_it_to_0()
	{
		var plan = Single([Row(lives: 0)], open: [Open(East, 30)]);

		Assert.Equal(CrmAction.SetZero, plan.Action);
		Assert.Equal(0L, plan.ListTotal);
	}

	[Fact]
	public void Every_row_at_0_and_nothing_in_the_crm_needs_nothing()
	{
		var plan = Single([Row(lives: 0)], open: []);

		Assert.Equal(CrmAction.Nothing, plan.Action);
		Assert.False(plan.NeedsApproval);
	}

	[Fact]
	public void The_list_total_adds_the_rows_with_lives()
	{
		var plan = Single(
			[Row(excelRow: 2, groupName: "A", lives: 10), Row(excelRow: 3, groupName: "B", lives: 15), Row(excelRow: 4, groupName: "C", lives: 0)],
			open: [Open(East, 25)]);

		Assert.Equal(25L, plan.ListTotal);
		Assert.Equal(CrmAction.NoChange, plan.Action);
		Assert.Equal(new[] { 2, 3, 4 }, plan.Rows);
	}

	[Fact]
	public void A_key_with_a_problem_on_the_list_is_not_planned()
	{
		var plans = Plan([Row(excelRow: 2, groupName: "A"), Row(excelRow: 3, groupName: Blank)], open: [Open(East, 30)]);

		Assert.Empty(plans);
	}

	/* ---- held back ---------------------------------------------------------------------------- */

	[Fact]
	public void More_than_one_open_row_is_held_back()
	{
		var plan = Single([Row(lives: 25)], open: [Open(East, 10, livesId: 1), Open(East, 15, livesId: 2)]);

		Assert.Equal(HeldBackReason.MultipleOpenRows, plan.HeldBack);
	}

	[Fact]
	public void An_open_row_that_starts_today_is_held_back()
	{
		var plan = Single([Row(lives: 25)], open: [Open(East, 30, since: Today)]);

		Assert.Equal(CrmAction.Change, plan.Action);
		Assert.Equal(HeldBackReason.RowStartsToday, plan.HeldBack);
	}

	[Fact]
	public void An_open_row_that_starts_today_and_already_matches_is_not_held_back()
	{
		var plan = Single([Row(lives: 30)], open: [Open(East, 30, since: Today)]);

		Assert.Equal(CrmAction.NoChange, plan.Action);
		Assert.Null(plan.HeldBack);
	}

	[Fact]
	public void A_sub_account_that_is_not_active_is_held_back()
	{
		var plan = Single([Row(sub: AcmeInactive, lives: 25)], open: []);

		Assert.Equal(HeldBackReason.SubAccountInactive, plan.HeldBack);
	}

	[Fact]
	public void A_sub_account_open_on_the_other_program_is_held_back()
	{
		var plan = Single([Row(lives: 25)], open: [Open(Key(AcmeEast, Medicare, Rx), 40)]);

		Assert.Equal(CrmAction.Create, plan.Action);
		Assert.Equal(HeldBackReason.OtherProgramOnSubAccount, plan.HeldBack);
	}

	[Fact]
	public void Both_programs_on_a_new_sub_account_are_held_back()
	{
		var plans = Plan(
			[Row(excelRow: 2, sub: AcmeSouth, program: "Medical"), Row(excelRow: 3, sub: AcmeSouth, program: "Pharmacy")],
			open: []);

		Assert.Equal(2, plans.Count);
		Assert.All(plans.Values, p => Assert.Equal(HeldBackReason.BothProgramsOnNewSubAccount, p.HeldBack));
	}

	/* ---- LifeCounts.EnforceSingleChannelPerClient ---------------------------------------------- */

	[Fact]
	public void With_the_single_channel_rule_at_1_a_second_program_is_held_back()
	{
		var plans = SingleChannelScenario(enforceSingleChannel: true);

		Assert.Equal(HeldBackReason.OtherProgramOnSubAccount, plans[East].HeldBack);
		Assert.Equal(HeldBackReason.BothProgramsOnNewSubAccount, plans[Key(AcmeSouth, Commercial, Mx)].HeldBack);
		Assert.Equal(HeldBackReason.BothProgramsOnNewSubAccount, plans[Key(AcmeSouth, Commercial, Rx)].HeldBack);
	}

	[Fact]
	public void With_the_single_channel_rule_at_0_a_second_program_is_planned()
	{
		var plans = SingleChannelScenario(enforceSingleChannel: false);

		Assert.Equal(3, plans.Count);
		Assert.All(plans.Values, p =>
		{
			Assert.Equal(CrmAction.Create, p.Action);
			Assert.Null(p.HeldBack);
			Assert.True(p.NeedsApproval);
		});
	}

	[Fact]
	public void A_changed_total_under_existing_groups_is_held_back()
	{
		var plan = Single(
			[Row(lives: 25)],
			open: [Open(East, 30)],
			groups: [new ActiveGroup { Key = East, GroupName = "Group A", OpenCount = 30 }]);

		Assert.Equal(HeldBackReason.HasGroupsAndTotalChanges, plan.HeldBack);
	}

	/* ---- helpers ------------------------------------------------------------------------------ */

	/// <param name="rows">The master list.</param>
	/// <param name="open">The crm.LifeCounts rows open today.</param>
	/// <param name="groups">Groups active today.</param>
	/// <param name="enforceSingleChannel">LifeCounts.EnforceSingleChannelPerClient; 1 unless a test says otherwise.</param>
	internal static IReadOnlyDictionary<GroupKey, CrmKeyPlan> Plan(
		IReadOnlyList<MasterListRow> rows,
		IReadOnlyList<LifeCountOnRecord> open,
		IReadOnlyList<ActiveGroup>? groups = null,
		bool enforceSingleChannel = true)
	{
		var reference = Create();

		return CrmPlanner.Create(
			readings: RowParser.ParseAll(rows, reference),
			reference: reference,
			onRecord: OnRecord.Create(open),
			activeGroups: groups ?? Array.Empty<ActiveGroup>(),
			today: Today,
			enforceSingleChannel: enforceSingleChannel);
	}

	/// <summary>
	/// Acme East is new on Medical while it has lives open under Pharmacy (another LOB); Acme South is new on both
	/// Medical and Pharmacy with nothing in the CRM.
	/// </summary>
	private static IReadOnlyDictionary<GroupKey, CrmKeyPlan> SingleChannelScenario(bool enforceSingleChannel) => Plan(
		rows:
		[
			Row(excelRow: 2, sub: AcmeEast, program: "Medical"),
			Row(excelRow: 3, sub: AcmeSouth, program: "Medical"),
			Row(excelRow: 4, sub: AcmeSouth, program: "Pharmacy")
		],
		open: [Open(Key(AcmeEast, Medicare, Rx), 40)],
		enforceSingleChannel: enforceSingleChannel);

	private static CrmKeyPlan Single(
		IReadOnlyList<MasterListRow> rows,
		IReadOnlyList<LifeCountOnRecord> open,
		IReadOnlyList<ActiveGroup>? groups = null) =>
		Assert.Single(Plan(rows, open, groups)).Value;
}
