using GroupLoader.Wording;

namespace GroupLoader.Review;

internal enum ParagraphKind
{
	Title,
	Body,
	Indented
}

internal sealed record Paragraph
{
	public required ParagraphKind Kind { get; init; }

	public required string Text { get; init; }
}

/// <summary>
/// The "Read me" tab: one paragraph per cell. A paragraph about a count appears only when the count is above
/// zero. Each count paragraph has a singular wording for exactly one row.
/// </summary>
internal static class ReadMe
{
	internal const string Title = "Master client list: rows we need help with";

	internal static IReadOnlyList<Paragraph> Paragraphs(ReviewBook book)
	{
		var c = book.Counts;
		var paragraphs = new List<Paragraph> { new() { Kind = ParagraphKind.Title, Text = Title } };

		void Body(string text) => paragraphs.Add(new Paragraph { Kind = ParagraphKind.Body, Text = text });
		void Indented(string text) => paragraphs.Add(new Paragraph { Kind = ParagraphKind.Indented, Text = text });

		if (c.Added > 0)
		{
			Body($"Thank you for the master client list. {N(c.Added)} of its {Rows(c.Total)} {(c.Added == 1 ? "was" : "were")} added.");
		}

		if (c.UpToDate > 0)
		{
			Body(c.UpToDate == 1
				? "1 row was already in the system exactly as it is, so nothing changed for it."
				: $"{N(c.UpToDate)} rows were already in the system exactly as they are, so nothing changed for them.");
		}

		if (c.Review > 0)
		{
			var parents = c.Parents == 1 ? "1 parent organization" : $"{N(c.Parents)} parent organizations";

			Body(c.Review == 1
				? $"1 row (across {parents}) could not be added yet. It is on the next tab, with your own columns, plus three columns on the right:"
				: $"{N(c.Review)} rows (across {parents}) could not be added yet. They are on the next tab, with your own columns, plus three columns on the right:");
			Indented("What we found: why the row could not be added.");
			Indented("What we need from you: the change that fixes it.");
			Indented("What we have on record: the lives we currently hold for that sub-account, to compare.");
		}

		if (c.Corrected > 0)
		{
			Body(c.Corrected == 1
				? "1 row had a YH Client Parent # that does not match our records; the Parent Name and the YH Client Sub # did. " +
					"We used the parent from our records, so nothing is needed from you for it. " +
					"It is on the 'Corrected by us' tab so the master list can be updated to match."
				: $"{N(c.Corrected)} rows had a YH Client Parent # that does not match our records; the Parent Name and the YH Client Sub # did. " +
					"We used the parent from our records, so nothing is needed from you for them. " +
					"They are on the 'Corrected by us' tab so the master list can be updated to match.");
		}

		if (c.NotActive > 0)
		{
			Body(c.NotActive == 1
				? "1 row has 0 lives and nothing in our records says otherwise. We understand 0 lives as a group that was turned off " +
					"(its last known count, when there is one, is in your Notes column), so no group was created for it and nothing is needed. " +
					"It is on the 'Not active' tab so you can see it; if it is active, please give its lives. " +
					"Rows with 0 lives where we still have lives on record are on 'Rows to review', with a question."
				: $"{N(c.NotActive)} rows have 0 lives and nothing in our records says otherwise. We understand 0 lives as a group that was turned off " +
					"(its last known count, when there is one, is in your Notes column), so no group was created for them and nothing is needed. " +
					"They are on the 'Not active' tab so you can see them; if any of them is active, please give its lives. " +
					"Rows with 0 lives where we still have lives on record are on 'Rows to review', with a question.");
		}

		Body("Please make the changes in the master list itself and send the whole file back. Rows that are already in the system are left as they are.");
		Body("Two rules every sub-account must meet: each group has its own name, and the groups' lives add up to the lives we have on record " +
			"for that sub-account, line of business and program.");
		Body($"Checked on {Counts.LongDate(book.CheckedOn)}.");

		if (book.DryRun)
		{
			Body("Dry run: nothing was saved.");
		}

		return paragraphs;
	}

	private static string N(int count) => Counts.Number(count);

	private static string Rows(int count) => count == 1 ? "1 row" : $"{N(count)} rows";
}
