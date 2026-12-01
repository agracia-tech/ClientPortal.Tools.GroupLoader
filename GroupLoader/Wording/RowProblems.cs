using System.Globalization;

namespace GroupLoader.Wording;

/// <summary>The problems found while reading a row. The words are the agreed ones; change them only with the business.</summary>
internal static class RowProblems
{
	internal static RowProblem SubMissing { get; } = new()
	{
		Found = "the YH Client Sub # is missing",
		Need = "add the YH Client Sub # this group belongs to"
	};

	internal static RowProblem SubNotFound(int sub) => new()
	{
		Found = $"there is no sub-account {Id(sub)} in our records",
		Need = "correct the YH Client Sub #"
	};

	internal static RowProblem SubIsParent(int sub) => new()
	{
		Found = $"{Id(sub)} is the parent organization's number, not a sub-account. Lives are recorded on the sub-accounts",
		Need = "give the YH Client Sub # this group belongs to"
	};

	internal static RowProblem ParentNotFound(string parentAsWritten, (int Id, string Name)? suggestion) => new()
	{
		Found = suggestion is { } s
			? $"there is no YH Client Parent # {parentAsWritten} (did you mean {Id(s.Id)}, {s.Name}?)"
			: $"there is no YH Client Parent # {parentAsWritten}",
		Need = "correct the YH Client Parent #"
	};

	internal static RowProblem LivesError { get; } = new()
	{
		Found = "the Lives cell shows an error",
		Need = "enter the number of lives"
	};

	internal static RowProblem LivesBlank { get; } = new()
	{
		Found = "the Lives cell is blank",
		Need = "enter the number of lives"
	};

	internal static RowProblem LivesNotNumber(string asWritten) => new()
	{
		Found = $"'{asWritten}' is not a number of lives",
		Need = "enter the number of lives as a whole number"
	};

	internal static RowProblem GroupBlank { get; } = new()
	{
		Found = "the Group Name is blank",
		Need = "add the group name"
	};

	/// <summary>Not in the agreed list: an error cell must not be loaded as a group called "#N/A".</summary>
	internal static RowProblem GroupError { get; } = new()
	{
		Found = "the Group Name cell shows an error",
		Need = "add the group name"
	};

	internal static RowProblem GroupIsProgram(string asWritten) => new()
	{
		Found = $"'{asWritten}' is the program, not a group name",
		Need = "add the group name"
	};

	internal static RowProblem GroupTooLong(int maxLength) => new()
	{
		Found = $"the Group Name is longer than {Id(maxLength)} characters",
		Need = $"shorten the group name to {Id(maxLength)} characters or fewer"
	};

	internal static RowProblem LobBlank(string activeLobs) => Lob("the LOB is blank", activeLobs);

	internal static RowProblem LobIsProgram(string asWritten, string activeLobs) =>
		Lob($"'{asWritten}' is a YH Program, not a line of business", activeLobs);

	internal static RowProblem LobTypo(string asWritten, string suggestion, string activeLobs) =>
		Lob($"'{asWritten}' is not a line of business (did you mean {suggestion}?)", activeLobs);

	internal static RowProblem LobOther(string asWritten, string activeLobs) => Lob($"the LOB is '{asWritten}'", activeLobs);

	internal static RowProblem ProgramBlank { get; } = new()
	{
		Found = "the YH Program is blank",
		Need = "set the YH Program to Medical or Pharmacy"
	};

	internal static RowProblem ProgramOther(string asWritten) => new()
	{
		Found = $"the YH Program is '{asWritten}'",
		Need = "set the YH Program to Medical or Pharmacy"
	};

	internal static RowProblem RepeatsRow(int excelRow) => new()
	{
		Found = $"this row repeats row {Id(excelRow)}",
		Need = "remove one of the two rows"
	};

	private static RowProblem Lob(string found, string activeLobs) => new() { Found = found, Need = $"set the LOB to {activeLobs}" };

	/// <summary>Account numbers and row numbers: no thousands separator.</summary>
	private static string Id(int value) => value.ToString(CultureInfo.InvariantCulture);
}
