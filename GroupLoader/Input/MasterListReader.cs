using ClosedXML.Excel;

namespace GroupLoader.Input;

/// <summary>The master list's first worksheet: its non-empty rows below the header row.</summary>
internal sealed record MasterList
{
	public required string SheetName { get; init; }

	public required int HeaderRow { get; init; }

	public required IReadOnlyList<MasterListRow> Rows { get; init; }
}

/// <summary>
/// Reads the master list with ClosedXML. Only <see cref="IXLCell.CachedValue"/> is read: it returns the value
/// Excel last calculated and never evaluates a formula (<see cref="IXLCell.Value"/> would).
/// </summary>
internal static class MasterListReader
{
	/// <summary>The header row is looked for in the first rows only; a master list does not start further down.</summary>
	private const int HeaderSearchRows = 10;

	internal static MasterList Read(string path)
	{
		// FileShare.ReadWrite: the business's file is often still open in Excel.
		using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
		using var workbook = new XLWorkbook(stream);

		var sheet = workbook.Worksheets.First();
		var lastRow = sheet.LastRowUsed()?.RowNumber() ?? 0;
		var lastColumn = sheet.LastColumnUsed()?.ColumnNumber() ?? 0;

		if (lastRow == 0 || lastColumn == 0)
		{
			throw new StopRunException($"The first worksheet of the master list ('{sheet.Name}') is empty.");
		}

		var (headerRow, columns) = FindHeader(sheet, lastRow, lastColumn);
		var rows = new List<MasterListRow>();

		for (var row = headerRow + 1; row <= lastRow; row++)
		{
			var isEmpty = true;

			for (var column = 1; column <= lastColumn && isEmpty; column++)
			{
				isEmpty = ToSheetCell(sheet.Cell(row, column).CachedValue).IsEmpty;
			}

			if (isEmpty)
			{
				continue;
			}

			SheetCell CellAt(string header) => ToSheetCell(sheet.Cell(row, columns[header]).CachedValue);

			rows.Add(new MasterListRow
			{
				ExcelRow = row,
				ParentName = CellAt(MasterListColumns.ParentName),
				ParentNumber = CellAt(MasterListColumns.ParentNumber),
				Lob = CellAt(MasterListColumns.Lob),
				GroupName = CellAt(MasterListColumns.GroupName),
				Notes = CellAt(MasterListColumns.Notes),
				SubNumber = CellAt(MasterListColumns.SubNumber),
				Lives = CellAt(MasterListColumns.Lives),
				Program = CellAt(MasterListColumns.Program),
				RebatePartner = CellAt(MasterListColumns.RebatePartner)
			});
		}

		return new MasterList { SheetName = sheet.Name, HeaderRow = headerRow, Rows = rows };
	}

	/// <summary>
	/// The header row is the row, among the first ones, holding the most of the expected headers. A missing or
	/// repeated header stops the run and is named.
	/// </summary>
	private static (int HeaderRow, Dictionary<string, int> Columns) FindHeader(IXLWorksheet sheet, int lastRow, int lastColumn)
	{
		var bestRow = 0;
		var bestColumns = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);

		for (var row = 1; row <= Math.Min(HeaderSearchRows, lastRow); row++)
		{
			var found = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);

			for (var column = 1; column <= lastColumn; column++)
			{
				var cell = ToSheetCell(sheet.Cell(row, column).CachedValue);
				var header = MasterListColumns.All.FirstOrDefault(h => string.Equals(h, cell.Trimmed, StringComparison.OrdinalIgnoreCase));

				if (header is not null)
				{
					if (!found.TryGetValue(header, out var list))
					{
						list = [];
						found[header] = list;
					}

					list.Add(column);
				}
			}

			if (found.Count > bestColumns.Count)
			{
				bestRow = row;
				bestColumns = found;
			}
		}

		var missing = MasterListColumns.All.Where(h => !bestColumns.ContainsKey(h)).ToList();

		if (missing.Count > 0)
		{
			throw new StopRunException(
				$"The master list's first worksheet ('{sheet.Name}') has no column headed {string.Join(", ", missing.Select(m => $"'{m}'"))}. " +
				$"Expected headers: {string.Join(" | ", MasterListColumns.All)}.");
		}

		var repeated = bestColumns.Where(pair => pair.Value.Count > 1).Select(pair => pair.Key).ToList();

		if (repeated.Count > 0)
		{
			throw new StopRunException(
				$"Row {bestRow} of the master list has more than one column headed {string.Join(", ", repeated.Select(r => $"'{r}'"))}; " +
				"the tool cannot tell which one to read.");
		}

		return (bestRow, bestColumns.ToDictionary(pair => pair.Key, pair => pair.Value[0], StringComparer.OrdinalIgnoreCase));
	}

	internal static SheetCell ToSheetCell(XLCellValue value) => value.Type switch
	{
		XLDataType.Blank => SheetCell.Blank,
		XLDataType.Text => SheetCell.OfText(value.GetText()),
		XLDataType.Number => SheetCell.OfNumber(value.GetNumber()),
		XLDataType.Boolean => SheetCell.OfBoolean(value.GetBoolean()),
		XLDataType.Error => SheetCell.OfError(ErrorText(value.GetError())),
		XLDataType.DateTime => SheetCell.OfDateTime(value.GetDateTime()),
		XLDataType.TimeSpan => SheetCell.OfTimeSpan(value.GetTimeSpan()),
		_ => throw new InvalidOperationException($"A cell holds a value of type {value.Type}, which this tool does not read.")
	};

	private static string ErrorText(XLError error) => error switch
	{
		XLError.NullValue => "#NULL!",
		XLError.DivisionByZero => "#DIV/0!",
		XLError.IncompatibleValue => "#VALUE!",
		XLError.CellReference => "#REF!",
		XLError.NameNotRecognized => "#NAME?",
		XLError.NumberInvalid => "#NUM!",
		XLError.NoValueAvailable => "#N/A",
		_ => "#ERROR"
	};
}
