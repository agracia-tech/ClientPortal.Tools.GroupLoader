namespace GroupLoader.Wording;

/// <summary>One thing wrong with a row, in the business's words: what we found and what fixes it.</summary>
internal sealed record RowProblem
{
	public required string Found { get; init; }

	public required string Need { get; init; }

	/// <summary>
	/// A row's problems as two sentences: the found-texts joined with "; ", first letter capitalized, ending with
	/// "."; and "Please " + the need-texts (each once) joined with "; " + ".".
	/// </summary>
	internal static (string Found, string Need) Combine(IReadOnlyList<RowProblem> problems)
	{
		if (problems.Count == 0)
		{
			throw new ArgumentException("A row with no problem has nothing to combine.", nameof(problems));
		}

		var found = string.Join("; ", problems.Select(p => p.Found));
		var need = string.Join("; ", problems.Select(p => p.Need).Distinct(StringComparer.Ordinal));
		return ($"{char.ToUpperInvariant(found[0])}{found[1..]}.", $"Please {need}.");
	}
}
