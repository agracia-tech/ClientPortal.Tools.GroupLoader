using GroupLoader.Input;
using GroupLoader.Parsing;
using GroupLoader.Reference;
using GroupLoader.Wording;
using static GroupLoader.Tests.MasterRows;

namespace GroupLoader.Tests;

/// <summary>One test per message rule of the parser, plus the turned-off and parent-correction rules.</summary>
public sealed class RowParserTests
{
	private static readonly ReferenceData Catalogs = FakeReference.Create(groupNameMaxLength: 20);

	/* ---- a clean row -------------------------------------------------------------------------- */

	[Fact]
	public void A_clean_row_can_be_loaded()
	{
		var row = Assert.IsType<LoadableRow>(Parse(Row(groupName: "  Group A  ", lives: 25)));

		Assert.Equal(FakeReference.Key(FakeReference.AcmeEast, FakeReference.Commercial, FakeReference.Mx), row.Group.Key);
		Assert.Equal("Group A", row.Group.GroupName);
		Assert.Equal(25, row.Group.LifeCount);
		Assert.Null(row.Correction);
	}

	[Fact]
	public void An_import_map_spelling_of_the_lob_resolves()
	{
		var row = Assert.IsType<LoadableRow>(Parse(Row(lob: "comm")));

		Assert.Equal(FakeReference.Commercial, row.Group.Key.LobId);
	}

	[Fact]
	public void The_program_resolves_through_its_alias()
	{
		var row = Assert.IsType<LoadableRow>(Parse(Row(program: "rx")));

		Assert.Equal(FakeReference.Rx, row.Group.Key.ChannelId);
	}

	/* ---- YH Client Sub # ---------------------------------------------------------------------- */

	[Fact]
	public void A_blank_sub_number_is_missing() =>
		AssertOnly(Row(sub: Blank), "the YH Client Sub # is missing", "add the YH Client Sub # this group belongs to");

	[Fact]
	public void NA_as_sub_number_with_lives_is_missing() =>
		AssertOnly(Row(sub: "NA", lives: 40), "the YH Client Sub # is missing", "add the YH Client Sub # this group belongs to");

	[Fact]
	public void A_sub_number_that_is_not_a_number_is_missing() =>
		AssertOnly(Row(sub: "10l"), "the YH Client Sub # is missing", "add the YH Client Sub # this group belongs to");

	[Fact]
	public void A_sub_number_not_in_clients_is_reported() =>
		AssertOnly(Row(sub: 999), "there is no sub-account 999 in our records", "correct the YH Client Sub #");

	[Fact]
	public void A_parent_number_as_sub_number_is_reported() =>
		AssertOnly(
			Row(sub: FakeReference.AcmeHealth),
			"100 is the parent organization's number, not a sub-account. Lives are recorded on the sub-accounts",
			"give the YH Client Sub # this group belongs to");

	/* ---- YH Client Parent #, only when the Sub # is missing ----------------------------------- */

	[Fact]
	public void A_missing_sub_and_an_unknown_parent_suggest_the_parent_whose_name_matches()
	{
		var problems = Problems(Row(sub: Blank, parent: 555, parentName: "ACME  health"));

		Assert.Equal(2, problems.Count);
		Assert.Equal("the YH Client Sub # is missing", problems[0].Found);
		Assert.Equal("there is no YH Client Parent # 555 (did you mean 100, Acme Health?)", problems[1].Found);
		Assert.Equal("correct the YH Client Parent #", problems[1].Need);
	}

	[Fact]
	public void A_missing_sub_and_an_unknown_parent_without_a_matching_name_suggest_nothing()
	{
		var problems = Problems(Row(sub: Blank, parent: 555, parentName: "Nobody Inc"));

		Assert.Equal("there is no YH Client Parent # 555", problems[1].Found);
	}

	/* ---- Lives -------------------------------------------------------------------------------- */

	[Fact]
	public void An_error_in_lives_is_reported() =>
		AssertOnly(Row(lives: SheetCell.OfError("#N/A")), "the Lives cell shows an error", "enter the number of lives");

	[Fact]
	public void Blank_lives_are_reported() =>
		AssertOnly(Row(lives: Blank), "the Lives cell is blank", "enter the number of lives");

	[Theory]
	[InlineData(12.5, "12.5")]
	[InlineData(-3.0, "-3")]
	public void Lives_that_are_not_a_whole_number_are_reported(double lives, string asWritten) =>
		AssertOnly(Row(lives: lives), $"'{asWritten}' is not a number of lives", "enter the number of lives as a whole number");

	[Fact]
	public void Text_lives_are_reported_as_written() =>
		AssertOnly(Row(lives: "about 40"), "'about 40' is not a number of lives", "enter the number of lives as a whole number");

	/* ---- Group Name --------------------------------------------------------------------------- */

	[Fact]
	public void A_blank_group_name_is_reported() =>
		AssertOnly(Row(groupName: "  "), "the Group Name is blank", "add the group name");

	[Theory]
	[InlineData("Mx")]
	[InlineData("Pharmacy")]
	public void A_program_as_group_name_is_reported(string groupName) =>
		AssertOnly(Row(groupName: groupName), $"'{groupName}' is the program, not a group name", "add the group name");

	[Fact]
	public void A_group_name_over_the_column_length_is_reported() =>
		AssertOnly(
			Row(groupName: new string('x', 21)),
			"the Group Name is longer than 20 characters",
			"shorten the group name to 20 characters or fewer");

	/* ---- LOB ---------------------------------------------------------------------------------- */

	[Fact]
	public void A_blank_lob_is_reported() =>
		AssertOnly(Row(lob: Blank), "the LOB is blank", $"set the LOB to {FakeReference.ActiveLobList}");

	[Fact]
	public void Medical_in_the_lob_column_is_the_program() =>
		AssertOnly(Row(lob: "Medical"), "'Medical' is a YH Program, not a line of business", $"set the LOB to {FakeReference.ActiveLobList}");

	[Fact]
	public void A_misspelled_lob_suggests_the_closest_one() =>
		AssertOnly(Row(lob: "Mediciad"), "'Mediciad' is not a line of business (did you mean Medicaid?)", $"set the LOB to {FakeReference.ActiveLobList}");

	[Fact]
	public void Any_other_lob_is_quoted() =>
		AssertOnly(Row(lob: "Dental Plus"), "the LOB is 'Dental Plus'", $"set the LOB to {FakeReference.ActiveLobList}");

	/* ---- YH Program --------------------------------------------------------------------------- */

	[Fact]
	public void A_blank_program_is_reported() =>
		AssertOnly(Row(program: Blank), "the YH Program is blank", "set the YH Program to Medical or Pharmacy");

	[Fact]
	public void An_unknown_program_is_quoted() =>
		AssertOnly(Row(program: "Dental"), "the YH Program is 'Dental'", "set the YH Program to Medical or Pharmacy");

	/* ---- duplicates --------------------------------------------------------------------------- */

	[Fact]
	public void A_row_repeated_exactly_is_reported_on_the_second_one()
	{
		var readings = RowParser.ParseAll([Row(excelRow: 2), Row(excelRow: 7)], Catalogs);

		Assert.IsType<LoadableRow>(readings[0]);
		var problem = Assert.Single(Assert.IsType<ProblemRow>(readings[1]).Problems);
		Assert.Equal("this row repeats row 2", problem.Found);
		Assert.Equal("remove one of the two rows", problem.Need);
	}

	/* ---- several problems --------------------------------------------------------------------- */

	[Fact]
	public void Two_problems_make_one_sentence_each()
	{
		var (found, need) = RowProblem.Combine(Problems(Row(groupName: Blank, lob: Blank)));

		Assert.Equal("The Group Name is blank; the LOB is blank.", found);
		Assert.Equal($"Please add the group name; set the LOB to {FakeReference.ActiveLobList}.", need);
	}

	/* ---- 0 lives: turned off ------------------------------------------------------------------ */

	[Fact]
	public void Zero_lives_is_a_group_turned_off()
	{
		var row = Assert.IsType<TurnedOffRow>(Parse(Row(lives: 0)));

		Assert.False(row.MarkedNa);
		Assert.False(row.HasOtherProblems);
		Assert.Equal(FakeReference.Key(FakeReference.AcmeEast, FakeReference.Commercial, FakeReference.Mx), row.Key);
	}

	[Fact]
	public void Zero_lives_with_NA_as_sub_number_is_marked_NA()
	{
		var row = Assert.IsType<TurnedOffRow>(Parse(Row(sub: "NA", lives: 0)));

		Assert.True(row.MarkedNa);
	}

	[Fact]
	public void Zero_lives_with_N_as_rebate_partner_is_marked_NA()
	{
		var row = Assert.IsType<TurnedOffRow>(Parse(Row(lives: 0, rebatePartner: "N")));

		Assert.True(row.MarkedNa);
	}

	[Fact]
	public void A_clean_zero_lives_row_carries_its_group_with_0_lives()
	{
		var row = Assert.IsType<TurnedOffRow>(Parse(Row(excelRow: 9, groupName: " Group A ", lives: 0)));
		var group = Assert.IsType<GroupLoader.Domain.GroupLoadRow>(row.ZeroLivesGroup);

		Assert.Equal("Group A", group.GroupName);
		Assert.Equal(0, group.LifeCount);
		Assert.Equal(9, group.ExcelRow);
	}

	[Fact]
	public void A_zero_lives_row_with_another_problem_carries_no_group()
	{
		var row = Assert.IsType<TurnedOffRow>(Parse(Row(groupName: Blank, lives: 0)));

		Assert.Null(row.ZeroLivesGroup);
	}

	[Fact]
	public void Zero_lives_with_another_problem_is_still_turned_off()
	{
		var row = Assert.IsType<TurnedOffRow>(Parse(Row(lob: Blank, lives: 0)));

		Assert.True(row.HasOtherProblems);
	}

	/* ---- YH Client Parent # mismatch ---------------------------------------------------------- */

	[Fact]
	public void A_parent_number_that_differs_from_the_record_is_corrected_and_the_row_still_loads()
	{
		var row = Assert.IsType<LoadableRow>(Parse(Row(parent: FakeReference.BetaCare)));
		var correction = Assert.IsType<ParentCorrection>(row.Correction);

		Assert.Equal("200", correction.FileValue);
		Assert.Equal(FakeReference.AcmeHealth, correction.Parent.Value);
		Assert.Equal("Acme Health", correction.ParentName);
		Assert.Equal(FakeReference.AcmeEast, correction.Sub.Value);
	}

	[Fact]
	public void A_parent_number_that_matches_the_record_needs_no_correction()
	{
		var row = Assert.IsType<LoadableRow>(Parse(Row(parent: "100")));

		Assert.Null(row.Correction);
	}

	/* ---- helpers ------------------------------------------------------------------------------ */

	private static RowReading Parse(MasterListRow row) => RowParser.Parse(row, Catalogs, repeatsRow: null);

	private static IReadOnlyList<RowProblem> Problems(MasterListRow row) => Assert.IsType<ProblemRow>(Parse(row)).Problems;

	private static void AssertOnly(MasterListRow row, string found, string need)
	{
		var problem = Assert.Single(Problems(row));

		Assert.Equal(found, problem.Found);
		Assert.Equal(need, problem.Need);
	}
}
