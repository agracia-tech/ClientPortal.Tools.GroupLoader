using ClosedXML.Excel;
using GroupLoader.Input;
using GroupLoader.Loading;
using GroupLoader.Reference;
using GroupLoader.Review;
using GroupLoader.Wording;

namespace GroupLoader.Approval;

/// <summary>One line of "Lives to update": a key whose CRM lives must change to equal the list total.</summary>
internal sealed record ApprovalLine
{
	public required CrmKeyPlan Plan { get; init; }

	/// <summary>The sub-account's parent, as dbo.Clients names it.</summary>
	public required string ParentName { get; init; }

	/// <summary>The sub-account, as dbo.Clients names it.</summary>
	public required string SubAccount { get; init; }

	public required string Lob { get; init; }

	public required string Program { get; init; }

	public required string Change { get; init; }
}

/// <summary>A line read back from the approval workbook the business returned, its values as written.</summary>
internal sealed record ApprovedLine
{
	public required int ExcelRow { get; init; }

	public required SheetCell SubNumber { get; init; }

	public required SheetCell Lob { get; init; }

	public required SheetCell Program { get; init; }

	public required SheetCell CrmToday { get; init; }

	public required SheetCell ListTotal { get; init; }
}

/// <summary>
/// "&lt;input&gt; - CRM Lives to Update.xlsx": the CRM changes the business approves before --apply makes them. Only
/// Create, Change and SetZero lines appear; same styling as the review workbook.
/// </summary>
internal static class ApprovalWorkbook
{
	internal const string ReadMeSheet = "Read me";
	internal const string LinesSheet = "Lives to update";

	internal const string ChangeUpdate = "Update the number";
	internal const string ChangeNew = "New: no lives in the CRM yet";
	internal const string ChangeSetZero = "Set to 0 (turned off)";

	internal const string ParentNameHeader = "Parent Name";
	internal const string SubNumberHeader = "YH Client Sub #";
	internal const string SubAccountHeader = "Sub-account";
	internal const string LobHeader = "LOB";
	internal const string ProgramHeader = "YH Program";
	internal const string CrmTodayHeader = "Lives in the CRM today";
	internal const string ListTotalHeader = "Lives on the master list";
	internal const string ChangeHeader = "Change";
	internal const string RowsHeader = "Rows in master list";

	internal static IReadOnlyList<string> Headers { get; } =
	[
		ParentNameHeader, SubNumberHeader, SubAccountHeader, LobHeader, ProgramHeader, CrmTodayHeader, ListTotalHeader, ChangeHeader, RowsHeader
	];

	/// <summary>The lines to approve: Create, Change and SetZero keys that are not held back; sorted Update, New, Set to 0, then Parent Name, then Sub #.</summary>
	internal static IReadOnlyList<ApprovalLine> Lines(IEnumerable<CrmKeyPlan> plans, ReferenceData reference) =>
		plans
			.Where(p => p.NeedsApproval)
			.Select(p =>
			{
				var sub = reference.FindClient(p.Key.SubClientId.Value);
				var parent = sub?.ParentId is int parentId ? reference.FindClient(parentId) : null;

				return new ApprovalLine
				{
					Plan = p,
					ParentName = parent?.Name.Trim() ?? string.Empty,
					SubAccount = sub?.Name.Trim() ?? string.Empty,
					Lob = reference.LobName(p.Key.LobId),
					Program = reference.ProgramName(p.Key.ChannelId),
					Change = p.Action switch
					{
						CrmAction.Change => ChangeUpdate,
						CrmAction.Create => ChangeNew,
						CrmAction.SetZero => ChangeSetZero,
						_ => throw new InvalidOperationException($"A {p.Action} key needs no approval; this is a bug.")
					}
				};
			})
			.OrderBy(l => SortOrder(l.Plan.Action))
			.ThenBy(l => l.ParentName, StringComparer.OrdinalIgnoreCase)
			.ThenBy(l => l.Plan.Key.SubClientId.Value)
			.ThenBy(l => l.Lob, StringComparer.OrdinalIgnoreCase)
			.ThenBy(l => l.Program, StringComparer.OrdinalIgnoreCase)
			.ToList();

	internal static IReadOnlyList<Paragraph> ReadMe(IReadOnlyList<ApprovalLine> lines, DateOnly today)
	{
		static string LineCount(int count) => count == 1 ? "1 line" : $"{Counts.Number(count)} lines";

		var updates = lines.Count(l => l.Plan.Action == CrmAction.Change);
		var creates = lines.Count(l => l.Plan.Action == CrmAction.Create);
		var zeros = lines.Count(l => l.Plan.Action == CrmAction.SetZero);

		return
		[
			new() { Kind = ParagraphKind.Title, Text = "Master client list: lives to update in the CRM" },
			new()
			{
				Kind = ParagraphKind.Body,
				Text = "We are taking the master client list as the source for the new breakdown by sub-account and group. To load the groups, " +
					"the lives in the CRM for each sub-account, LOB and program have to equal the total of its groups on the list. The next tab " +
					"lists every place where the CRM has to change for that, so you can approve it before we do it."
			},
			new() { Kind = ParagraphKind.Indented, Text = $"Update the number: {LineCount(updates)}. The CRM has a different total than the list." },
			new() { Kind = ParagraphKind.Indented, Text = $"New: {LineCount(creates)}. The CRM has no lives yet for that sub-account, LOB and program." },
			new() { Kind = ParagraphKind.Indented, Text = $"Set to 0 (turned off): {LineCount(zeros)}. Every group on the list has 0 lives, but the CRM still has lives." },
			new() { Kind = ParagraphKind.Body, Text = "The CRM keeps the previous number as history; the new number starts on the day we make the change." },
			new()
			{
				Kind = ParagraphKind.Body,
				Text = "Lines that already match are not listed, and nothing changes for them. Lines that need a change on the list first are not " +
					"listed either; they wait for the list to be corrected."
			},
			new() { Kind = ParagraphKind.Body, Text = "To approve, send this file back. To leave a line out, delete its row." },
			new() { Kind = ParagraphKind.Body, Text = $"Checked on {Counts.LongDate(today)}, against the CRM as of that day." }
		];
	}

	internal static void Write(IReadOnlyList<ApprovalLine> lines, DateOnly today, string path)
	{
		using var workbook = Build(lines, today);
		workbook.SaveAs(path);
	}

	internal static void Write(IReadOnlyList<ApprovalLine> lines, DateOnly today, Stream destination)
	{
		using var workbook = Build(lines, today);
		workbook.SaveAs(destination);
	}

	internal static XLWorkbook Build(IReadOnlyList<ApprovalLine> lines, DateOnly today)
	{
		var workbook = WorkbookStyle.NewWorkbook();

		WorkbookStyle.WriteParagraphs(workbook.AddWorksheet(ReadMeSheet), ReadMe(lines, today));
		WorkbookStyle.WriteTable(
			sheet: workbook.AddWorksheet(LinesSheet),
			headers: Headers,
			addedColumns: 0,
			widths: [28, 14, 32, 16, 12, 16, 16, 28, 20],
			livesColumns: [6, 7],
			rows: lines
				.Select(l => new object?[]
				{
					l.ParentName,
					l.Plan.Key.SubClientId.Value,
					l.SubAccount,
					l.Lob,
					l.Program,
					l.Plan.CrmToday,
					l.Plan.ListTotal,
					l.Change,
					string.Join(", ", l.Plan.Rows)
				})
				.ToList());

		return workbook;
	}

	/// <summary>
	/// Reads "Lives to update" from the workbook the business returned: its columns by header text (row 1), its
	/// rows as written, empty rows skipped. Only cached values are read.
	/// </summary>
	internal static IReadOnlyList<ApprovedLine> Read(string path)
	{
		using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
		using var workbook = new XLWorkbook(stream);

		var sheet = workbook.Worksheets.FirstOrDefault(w => string.Equals(w.Name.Trim(), LinesSheet, StringComparison.OrdinalIgnoreCase))
			?? throw new StopRunException($"The approved workbook has no '{LinesSheet}' tab: {path}");

		var lastColumn = sheet.LastColumnUsed()?.ColumnNumber() ?? 0;
		var lastRow = sheet.LastRowUsed()?.RowNumber() ?? 0;
		var columns = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

		for (var column = 1; column <= lastColumn; column++)
		{
			columns.TryAdd(MasterListReader.ToSheetCell(sheet.Cell(1, column).CachedValue).Trimmed, column);
		}

		string[] needed = [SubNumberHeader, LobHeader, ProgramHeader, CrmTodayHeader, ListTotalHeader];
		var missing = needed.Where(h => !columns.ContainsKey(h)).ToList();

		if (missing.Count > 0)
		{
			throw new StopRunException(
				$"The '{LinesSheet}' tab of the approved workbook has no column headed {string.Join(", ", missing.Select(m => $"'{m}'"))}: {path}");
		}

		var lines = new List<ApprovedLine>();

		for (var row = 2; row <= lastRow; row++)
		{
			SheetCell CellAt(string header) => MasterListReader.ToSheetCell(sheet.Cell(row, columns[header]).CachedValue);

			var line = new ApprovedLine
			{
				ExcelRow = row,
				SubNumber = CellAt(SubNumberHeader),
				Lob = CellAt(LobHeader),
				Program = CellAt(ProgramHeader),
				CrmToday = CellAt(CrmTodayHeader),
				ListTotal = CellAt(ListTotalHeader)
			};

			if (!(line.SubNumber.IsEmpty && line.Lob.IsEmpty && line.Program.IsEmpty && line.CrmToday.IsEmpty && line.ListTotal.IsEmpty))
			{
				lines.Add(line);
			}
		}

		return lines;
	}

	private static int SortOrder(CrmAction action) => action switch
	{
		CrmAction.Change => 0,
		CrmAction.Create => 1,
		CrmAction.SetZero => 2,
		_ => 3
	};
}
