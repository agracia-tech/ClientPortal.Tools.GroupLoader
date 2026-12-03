using System.Globalization;
using GroupLoader.Domain;
using GroupLoader.Input;
using GroupLoader.Reference;
using GroupLoader.Wording;

namespace GroupLoader.Parsing;

/// <summary>
/// Turns master-list rows into <see cref="RowReading"/>s. Rules, in order:
/// 1. Lives exactly 0: turned off, never loaded.
/// 2. The YH Client Parent # is never sent; the parent comes from dbo.Clients. A mismatch is recorded as a correction.
/// 3. Every other problem is collected, and a row with any problem is not loaded.
/// </summary>
internal static class RowParser
{
	internal static IReadOnlyList<RowReading> ParseAll(IReadOnlyList<MasterListRow> rows, ReferenceData reference)
	{
		var firstRowBySignature = new Dictionary<string, int>(StringComparer.Ordinal);
		var readings = new List<RowReading>(rows.Count);

		foreach (var row in rows.OrderBy(r => r.ExcelRow))
		{
			var signature = string.Join('\u001F', row.Cells.Select(c => c.Text));
			int? repeats = firstRowBySignature.TryGetValue(signature, out var first) ? first : null;

			if (repeats is null)
			{
				firstRowBySignature[signature] = row.ExcelRow;
			}

			readings.Add(Parse(row, reference, repeats));
		}

		return readings;
	}

	/// <param name="row">The row.</param>
	/// <param name="reference">Catalogs and clients.</param>
	/// <param name="repeatsRow">The earlier row this one repeats exactly, if any.</param>
	internal static RowReading Parse(MasterListRow row, ReferenceData reference, int? repeatsRow)
	{
		var problems = new List<RowProblem>();

		// Sub # and, when it is missing, the Parent #.
		var subNumber = WholeId(row.SubNumber);
		SubClientId? subAccount = null;
		ParentCorrection? correction = null;

		if (subNumber is not int sub)
		{
			problems.Add(RowProblems.SubMissing);

			if (!row.ParentNumber.IsEmpty && (WholeId(row.ParentNumber) is not int parentNumber || reference.FindClient(parentNumber) is null))
			{
				var named = reference.ParentsNamed(row.ParentName.Text);
				(int, string)? suggestion = named.Count == 1 ? (named[0].ClientId, named[0].Name.Trim()) : null;
				problems.Add(RowProblems.ParentNotFound(row.ParentNumber.Trimmed, suggestion));
			}
		}
		else
		{
			// A client with no ParentID (or a negative one) is neither a parent nor a sub-account.
			if (reference.FindClient(sub)?.ParentId is not int parentOnRecord || parentOnRecord < 0)
			{
				problems.Add(RowProblems.SubNotFound(sub));
			}
			else if (parentOnRecord == 0)
			{
				problems.Add(RowProblems.SubIsParent(sub));
			}
			else
			{
				var subId = new SubClientId(sub);
				subAccount = subId;
				correction = ParentCorrectionFor(row, subId, parentOnRecord, reference);
			}
		}

		// Lives.
		int? lives = null;

		if (row.Lives.Kind == CellKind.Error)
		{
			problems.Add(RowProblems.LivesError);
		}
		else if (row.Lives.IsEmpty)
		{
			problems.Add(RowProblems.LivesBlank);
		}
		else if (WholeLives(row.Lives) is int count)
		{
			lives = count;
		}
		else
		{
			problems.Add(RowProblems.LivesNotNumber(row.Lives.Trimmed));
		}

		// Group Name.
		if (row.GroupName.Kind == CellKind.Error)
		{
			problems.Add(RowProblems.GroupError);
		}
		else if (row.GroupName.IsEmpty)
		{
			problems.Add(RowProblems.GroupBlank);
		}
		else if (reference.IsProgramWord(row.GroupName.Text))
		{
			problems.Add(RowProblems.GroupIsProgram(row.GroupName.Trimmed));
		}
		else if (row.GroupName.Trimmed.Length > reference.GroupNameMaxLength)
		{
			problems.Add(RowProblems.GroupTooLong(reference.GroupNameMaxLength));
		}

		// LOB.
		Lob? lob = null;

		if (row.Lob.IsEmpty)
		{
			problems.Add(RowProblems.LobBlank(reference.ActiveLobList));
		}
		else if (reference.FindLob(row.Lob.Text) is { } found)
		{
			lob = found;
		}
		else if (reference.IsProgramWord(row.Lob.Text))
		{
			problems.Add(RowProblems.LobIsProgram(row.Lob.Trimmed, reference.ActiveLobList));
		}
		else if (reference.SuggestLob(row.Lob.Text) is { } suggested)
		{
			problems.Add(RowProblems.LobTypo(row.Lob.Trimmed, suggested.Name.Trim(), reference.ActiveLobList));
		}
		else
		{
			problems.Add(RowProblems.LobOther(row.Lob.Trimmed, reference.ActiveLobList));
		}

		// YH Program.
		ProgramChannel? program = null;

		if (row.Program.IsEmpty)
		{
			problems.Add(RowProblems.ProgramBlank);
		}
		else if (reference.FindProgram(row.Program.Text) is { } channel)
		{
			program = channel;
		}
		else
		{
			problems.Add(RowProblems.ProgramOther(row.Program.Trimmed));
		}

		if (repeatsRow is int earlier)
		{
			problems.Add(RowProblems.RepeatsRow(earlier));
		}

		GroupKey? key = subAccount is { } s && lob is not null && program is not null
			? new GroupKey(s, lob.Id, program.Id)
			: null;

		// Rule 1: 0 lives is a group turned off, whatever else is on the row.
		if (lives == 0)
		{
			return new TurnedOffRow
			{
				Source = row,
				Key = key,
				SubAccount = subAccount,
				Correction = correction,
				MarkedNa = IsNa(row.SubNumber) || IsNa(row.RebatePartner),
				HasOtherProblems = problems.Count > 0,
				ZeroLivesGroup = problems.Count == 0 && key is GroupKey zeroKey
					? GroupLoadRow.Create(
						key: zeroKey,
						groupName: row.GroupName.Text,
						lifeCount: 0,
						groupNameMaxLength: reference.GroupNameMaxLength,
						excelRow: row.ExcelRow)
					: null
			};
		}

		if (problems.Count > 0 || key is not GroupKey loadKey || lives is not int livesCount)
		{
			return new ProblemRow
			{
				Source = row,
				Key = key,
				SubAccount = subAccount,
				Correction = correction,
				Problems = problems.Count > 0
					? problems
					: throw new InvalidOperationException($"Row {row.ExcelRow} has no problem but did not resolve; this is a bug.")
			};
		}

		return new LoadableRow
		{
			Source = row,
			Key = loadKey,
			SubAccount = subAccount,
			Correction = correction,
			Group = GroupLoadRow.Create(
				key: loadKey,
				groupName: row.GroupName.Text,
				lifeCount: livesCount,
				groupNameMaxLength: reference.GroupNameMaxLength,
				excelRow: row.ExcelRow)
		};
	}

	/// <summary>A correction only when the file names a parent and it is not the one on record.</summary>
	private static ParentCorrection? ParentCorrectionFor(MasterListRow row, SubClientId sub, int parentId, ReferenceData reference)
	{
		if (row.ParentNumber.IsEmpty || WholeId(row.ParentNumber) == parentId)
		{
			return null;
		}

		// A parent missing from dbo.Clients cannot be named; the load still uses the sub-account's ParentID.
		if (reference.FindClient(parentId) is not { } parent)
		{
			return null;
		}

		return new ParentCorrection
		{
			FileValue = row.ParentNumber.Trimmed,
			Parent = new ParentClientId(parentId),
			ParentName = parent.Name.Trim(),
			Sub = sub
		};
	}

	/// <summary>A positive whole number: a number cell, or text of digits only.</summary>
	internal static int? WholeId(SheetCell cell) => cell.Kind switch
	{
		CellKind.Number when cell.Number is double n && n >= 1 && n <= int.MaxValue && n == Math.Floor(n) => (int)n,
		CellKind.Text when int.TryParse(cell.Trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out var i) && i >= 1 => i,
		_ => null
	};

	/// <summary>A whole number of 0 or more: a number cell, or text of digits (thousands separators allowed).</summary>
	internal static int? WholeLives(SheetCell cell) => cell.Kind switch
	{
		CellKind.Number when cell.Number is double n && n >= 0 && n <= int.MaxValue && n == Math.Floor(n) => (int)n,
		CellKind.Text when int.TryParse(cell.Trimmed, NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var i) && i >= 0 => i,
		_ => null
	};

	private static bool IsNa(SheetCell cell) =>
		string.Equals(cell.Trimmed, "NA", StringComparison.OrdinalIgnoreCase) ||
		string.Equals(cell.Trimmed, "N", StringComparison.OrdinalIgnoreCase);
}
