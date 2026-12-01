using System.Globalization;

namespace GroupLoader.CommandLine;

/// <summary>
/// The command line, parsed once. An instance always has an existing input file and an output path that is not
/// the input file; anything else stops the run with a message that says how to call the tool.
/// </summary>
internal sealed record RunOptions
{
	internal const string Usage =
		"Usage: dotnet run -- --file \"<master list.xlsx>\" [--effective-date yyyy-MM-dd] [--dry-run] [--out \"<review workbook.xlsx>\"]";

	private RunOptions()
	{
	}

	/// <summary>Full path of the master client list.</summary>
	public required string InputPath { get; init; }

	/// <summary>Full path of the review workbook to write.</summary>
	public required string OutputPath { get; init; }

	/// <summary>Effective date for keys that already have groups; null when not given.</summary>
	public required DateOnly? EffectiveDate { get; init; }

	/// <summary>True: the load runs inside a transaction that is rolled back.</summary>
	public required bool DryRun { get; init; }

	internal static RunOptions Parse(IReadOnlyList<string> args)
	{
		string? file = null;
		string? output = null;
		DateOnly? effectiveDate = null;
		var dryRun = false;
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
				default:
					throw new StopRunException($"'{name}' is not an option of this tool.{Environment.NewLine}{Usage}");
			}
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

		var outputPath = Path.GetFullPath(
			string.IsNullOrWhiteSpace(output)
				? Path.Combine(
					Path.GetDirectoryName(inputPath) ?? Directory.GetCurrentDirectory(),
					$"{Path.GetFileNameWithoutExtension(inputPath)} - Rows to Review.xlsx")
				: output);

		if (string.Equals(inputPath, outputPath, StringComparison.OrdinalIgnoreCase))
		{
			throw new StopRunException("--out points at the master list itself; choose another file so the master list is not overwritten.");
		}

		return new RunOptions
		{
			InputPath = inputPath,
			OutputPath = outputPath,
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
