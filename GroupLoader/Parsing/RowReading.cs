using GroupLoader.Domain;
using GroupLoader.Input;
using GroupLoader.Wording;

namespace GroupLoader.Parsing;

/// <summary>
/// What a master-list row turned out to be. Exactly one of three: a row that can be loaded, a row with
/// problems, or a row with 0 lives (a group the business turned off).
/// </summary>
internal abstract record RowReading
{
	public required MasterListRow Source { get; init; }

	/// <summary>Set when the Sub # is a sub-account and the LOB and program resolve.</summary>
	public required GroupKey? Key { get; init; }

	/// <summary>Set when the Sub # is a sub-account.</summary>
	public required SubClientId? SubAccount { get; init; }

	/// <summary>Set when the file's YH Client Parent # is not the sub-account's parent on record.</summary>
	public required ParentCorrection? Correction { get; init; }
}

/// <summary>Nothing wrong: can be sent to the load.</summary>
internal sealed record LoadableRow : RowReading
{
	public required GroupLoadRow Group { get; init; }
}

/// <summary>One or more problems; never sent to the load.</summary>
internal sealed record ProblemRow : RowReading
{
	public required IReadOnlyList<RowProblem> Problems { get; init; }
}

/// <summary>Lives is exactly 0: the business turned the group off. Never sent to the load.</summary>
internal sealed record TurnedOffRow : RowReading
{
	/// <summary>The Sub # or the Rebate Partner says NA or N.</summary>
	public required bool MarkedNa { get; init; }

	/// <summary>Something else is wrong too (no LOB, no group name ...): the row is only ever "Not active".</summary>
	public required bool HasOtherProblems { get; init; }

	/// <summary>
	/// The group with 0 lives, when nothing else is wrong and the key resolves: sent only when the key is SetZero (every
	/// row of the key has 0 lives while the CRM still has lives), so the group is kept with 0 lives.
	/// </summary>
	public required GroupLoadRow? ZeroLivesGroup { get; init; }
}

/// <summary>The parent on record replaces the file's YH Client Parent #; the Parent # is never sent to the database.</summary>
internal sealed record ParentCorrection
{
	public required string FileValue { get; init; }

	public required ParentClientId Parent { get; init; }

	public required string ParentName { get; init; }

	public required SubClientId Sub { get; init; }
}
