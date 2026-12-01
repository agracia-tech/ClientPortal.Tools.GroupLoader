using System.Globalization;

namespace GroupLoader.Wording;

/// <summary>How numbers are written for the business.</summary>
internal static class Counts
{
	/// <summary>"1 life" or "21,985 lives".</summary>
	internal static string Lives(long count) =>
		count == 1 ? "1 life" : $"{count.ToString("N0", CultureInfo.InvariantCulture)} lives";

	/// <summary>"1,234" with no word.</summary>
	internal static string Number(long count) => count.ToString("N0", CultureInfo.InvariantCulture);

	/// <summary>"November 30, 2026".</summary>
	internal static string LongDate(DateOnly date) => date.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture);

	/// <summary>"2026-11-30", for our team.</summary>
	internal static string IsoDate(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
