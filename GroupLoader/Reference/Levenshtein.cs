namespace GroupLoader.Reference;

/// <summary>Edit distance, case-insensitive: how many letters must change to turn one text into the other.</summary>
internal static class Levenshtein
{
	internal static int Distance(string first, string second)
	{
		var a = first.ToUpperInvariant();
		var b = second.ToUpperInvariant();
		var previous = new int[b.Length + 1];
		var current = new int[b.Length + 1];

		for (var j = 0; j <= b.Length; j++)
		{
			previous[j] = j;
		}

		for (var i = 1; i <= a.Length; i++)
		{
			current[0] = i;

			for (var j = 1; j <= b.Length; j++)
			{
				var substitution = previous[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1);
				current[j] = Math.Min(Math.Min(previous[j] + 1, current[j - 1] + 1), substitution);
			}

			(previous, current) = (current, previous);
		}

		return previous[b.Length];
	}
}
