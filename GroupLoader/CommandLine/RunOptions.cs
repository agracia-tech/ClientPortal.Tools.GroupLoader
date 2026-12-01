using System.Globalization;
using GroupLoader.Review;

namespace GroupLoader.CommandLine;

/// <summary>
/// The command line, parsed once. An instance always has an existing input file and output paths that are not
/// the input file; anything else stops the run with a message that says how to call the tool.
/// </summary>
internal sealed record RunOptions
{
	internal const string Usage =
		"Usage:" + "\n" +
		"  plan (default, writes nothing to the database):" + "\n" +
		"    dotnet run -- --file \"<master list.xlsx>\" [--out \"<review workbook.xlsx>\"]" + "\n" +
		"  apply the approved CRM lives and load the groups:" + "\n" +
		"    dotnet run -- --file \"<master list.xlsx>\" --apply --approved \"<approval workbook.xlsx>\" [--effective-date yyyy-MM-dd] [--dry-run] [--out \"<review workbook.xlsx>\"]";

	private RunOptions()
	{
	}

	public required RunMode Mode { get; init; }

	/// <summary>Full path of the master client list.</summary>
	public required string InputPath { get; init; }

	/// <summary>Full path of the review workbook to write.</summary>
	public required string ReviewPath { get; init; }

	/// <summary>Plan: the approval workbook to write, next to the input.</summary>
	public required string ApprovalPath { get; init; }

	/// <summary>Apply: the approval workbook the business sent back.</summary>
	public required string? ApprovedPath { get; init; }

	/// <summary>Apply: effective date for keys that already have groups; null when not given.</summary>
	public required DateOnly? EffectiveDate { get; init; }

	/// <summary>Apply: everything runs inside one transaction that is rolled back.</summary>
	public required bool DryRun { get; init; }

	internal static RunOptions Parse(IReadOnlyList<string> args)
	{
		string? file = null;
		string? output = null;
		string? approved = null;
		DateOnly? effectiveDate = null;
		var dryRun = false;
		var plan = false;
		var apply = false;
		var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

		for (var i = 0; i < args.Count; i++)
		{
			var name = args[i];

			if (!seen.Add(name))
			{
				throw new StopRunException($"{name} was given more than once.{Environment.NewLine}{Usage}");
			}

			switch (name.ToLowerInvariant())
			{
				case "--file":
					file = ValueAfter(args, ref i, name);
					break;
				case "--out":
					output = ValueAfter(args, ref i, name);
					break;
				case "--approved":
					approved = ValueAfter(args, ref i, name);
					break;
				case "--effective-date":
					var text = ValueAfter(args, ref i, name);
					if (!DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
					{
						throw new StopRunException($"--effective-date must be a date written yyyy-MM-dd; '{text}' is not.");
					}

					effectiveDate = date;
					break;
				case "--dry-run":
					dryRun = true;
					break;
				case "--plan":
					plan = true;
					break;
				case "--apply":
					apply = true;
					break;
				default:
					throw new StopRunException($"'{name}' is not an option of this tool.{Environment.NewLine}{Usage}");
			}
		}

		if (plan && apply)
		{
			throw new StopRunException($"--plan and --apply cannot be given together.{Environment.NewLine}{Usage}");
		}

		if (!apply && (approved is not null || dryRun || effectiveDate is not null))
		{
			throw new StopRunException($"--approved, --dry-run and --effective-date go with --apply; --plan writes nothing to the database.{Environment.NewLine}{Usage}");
		}

		if (apply && string.IsNullOrWhiteSpace(approved))
		{
			throw new StopRunException($"--apply needs --approved with the approval workbook the business sent back.{Environment.NewLine}{Usage}");
		}

		if (string.IsNullOrWhiteSpace(file))
		{
			throw new StopRunException($"--file is required.{Environment.NewLine}{Usage}");
		}

		var inputPath = Path.GetFullPath(file);

		if (!File.Exists(inputPath))
		{
			throw new StopRunException($"The master list was not found: {inputPath}");
		}

		var folder = Path.GetDirectoryName(inputPath) ?? Directory.GetCurrentDirectory();
		var inputName = Path.GetFileNameWithoutExtension(inputPath);
		var reviewPath = Path.GetFullPath(string.IsNullOrWhiteSpace(output) ? Path.Combine(folder, $"{inputName} - Rows to Review.xlsx") : output);
		var approvalPath = Path.Combine(folder, $"{inputName} - CRM Lives to Update.xlsx");
		var approvedPath = approved is null ? null : Path.GetFullPath(approved);

		if (approvedPath is not null && !File.Exists(approvedPath))
		{
			throw new StopRunException($"The approved workbook was not found: {approvedPath}");
		}

		var paths = new[] { inputPath, reviewPath, apply ? approvedPath! : approvalPath };

		if (paths.Distinct(StringComparer.OrdinalIgnoreCase).Count() != paths.Length)
		{
			throw new StopRunException(
				"The master list, the review workbook and the " + (apply ? "approved" : "approval") + " workbook must be three different files; " +
				"choose another --out so nothing is overwritten.");
		}

		return new RunOptions
		{
			Mode = apply ? RunMode.Apply : RunMode.Plan,
			InputPath = inputPath,
			ReviewPath = reviewPath,
			ApprovalPath = approvalPath,
			ApprovedPath = approvedPath,
			EffectiveDate = effectiveDate,
			DryRun = dryRun
		};
	}

	private static string ValueAfter(IReadOnlyList<string> args, ref int i, string name)
	{
		if (i + 1 >= args.Count || args[i + 1].StartsWith("--", StringComparison.Ordinal))
		{
			throw new StopRunException($"{name} needs a value.{Environment.NewLine}{Usage}");
		}

		i++;
		return args[i];
	}
}
