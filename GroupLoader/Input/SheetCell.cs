using System.Globalization;

namespace GroupLoader.Input;

internal enum CellKind
{
	Blank,
	Text,
	Number,
	Boolean,
	Error,
	DateTime,
	TimeSpan
}

/// <summary>
/// A cell of the master list as Excel last calculated it (the cached value; formulas are never recalculated).
/// <see cref="Text"/> is what the business sees, so messages and the review workbook repeat it as written.
/// </summary>
internal sealed record SheetCell
{
	private SheetCell(CellKind kind, string text, double? number)
	{
		Kind = kind;
		Text = text;
		Number = number;
	}

	public CellKind Kind { get; }

	/// <summary>The value as written; empty for a blank cell; the error text (#N/A ...) for an error cell.</summary>
	public string Text { get; }

	/// <summary>Set only for a number cell.</summary>
	public double? Number { get; }

	/// <summary>Blank, or text that is only white space.</summary>
	public bool IsEmpty => Kind == CellKind.Blank || (Kind == CellKind.Text && string.IsNullOrWhiteSpace(Text));

	public string Trimmed => Text.Trim();

	public static SheetCell Blank { get; } = new(CellKind.Blank, string.Empty, null);

	public static SheetCell OfText(string text) => new(CellKind.Text, text, null);

	/// <summary>G15: the 15 significant digits Excel itself shows, so 0.1 + 0.2 reads 0.3.</summary>
	public static SheetCell OfNumber(double number) =>
		new(CellKind.Number, number.ToString("G15", CultureInfo.InvariantCulture), number);

	public static SheetCell OfBoolean(bool value) => new(CellKind.Boolean, value ? "TRUE" : "FALSE", null);

	public static SheetCell OfError(string errorText) => new(CellKind.Error, errorText, null);

	public static SheetCell OfDateTime(DateTime value) =>
		new(
			CellKind.DateTime,
			value.TimeOfDay == TimeSpan.Zero
				? value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
				: value.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
			null);

	public static SheetCell OfTimeSpan(TimeSpan value) =>
		new(CellKind.TimeSpan, value.ToString("c", CultureInfo.InvariantCulture), null);
}
