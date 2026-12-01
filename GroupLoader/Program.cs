using GroupLoader.CommandLine;
using GroupLoader.Data;
using GroupLoader.Domain;
using GroupLoader.Input;
using GroupLoader.Loading;
using GroupLoader.Parsing;
using GroupLoader.Reference;
using GroupLoader.Review;
using GroupLoader.Wording;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;

namespace GroupLoader;

internal static class Program
{
	/// <summary>Every read: catalogs, shapes, what is on record.</summary>
	private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(60);

	/// <summary>The one call to crm.usp_LoadClientGroups.</summary>
	private static readonly TimeSpan LoadTimeout = TimeSpan.FromMinutes(5);

	/// <returns>0 when the run finished; 1 when it stopped.</returns>
	private static async Task<int> Main(string[] args)
	{
		using var cancellation = new CancellationTokenSource();

		Console.CancelKeyPress += (_, e) =>
		{
			e.Cancel = true;
			cancellation.Cancel();
		};

		try
		{
			await RunAsync(args, cancellation.Token);
			return 0;
		}
		catch (StopRunException stop)
		{
			Console.Error.WriteLine();
			Console.Error.WriteLine($"Stopped: {stop.Message}");
			return 1;
		}
		catch (Exception) when (cancellation.IsCancellationRequested)
		{
			Console.Error.WriteLine();
			Console.Error.WriteLine("Stopped: cancelled with Ctrl+C. A dry run saved nothing; a real run that was loading may have been cut short by the server.");
			return 1;
		}
		catch (Exception unexpected)
		{
			Console.Error.WriteLine();
			Console.Error.WriteLine($"Stopped by an unexpected error: {unexpected}");
			return 1;
		}
	}

	private static async Task RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
	{
		var options = RunOptions.Parse(args);
		var (connectionString, channelAliases) = ReadConfiguration();

		var masterList = MasterListReader.Read(options.InputPath);
		Console.WriteLine($"Master list: {options.InputPath} (sheet '{masterList.SheetName}', header on row {masterList.HeaderRow}, {masterList.Rows.Count} rows)");

		if (masterList.Rows.Count == 0)
		{
			throw new StopRunException("The master list has no rows below its header.");
		}

		EnsureWritable(options.OutputPath);

		await using var connection = new SqlConnection(connectionString);
		await connection.OpenAsync(cancellationToken);
		var database = new YhcoreDatabase(connection, ReadTimeout, LoadTimeout);

		// 1. The guard runs before anything else is read.
		var identity = await database.ReadIdentityAsync(cancellationToken);
		YhcoreDatabase.Guard(identity);
		Console.WriteLine($"Server: {identity.ServerName} / {identity.DatabaseName} (as {identity.LoginName})");
		var today = await database.ReadTodayAsync(cancellationToken);

		// 2. The shapes the tool depends on, before any row is read or sent.
		await database.CheckSchemaAsync(cancellationToken);
		var tableType = TableTypeShape.Create(await database.ReadTableTypeAsync(cancellationToken));
		var procedure = ProcedureShape.Create(await database.ReadProcedureParametersAsync(cancellationToken));
		var loadedBy = procedure.LoadedByParameter(identity.LoginName);

		var reference = ReferenceData.Create(
			activeLobs: await database.ReadActiveLobsAsync(cancellationToken),
			lobAliases: await database.ReadLobAliasesAsync(cancellationToken),
			activeChannels: await database.ReadActiveChannelsAsync(cancellationToken),
			channelAliases: channelAliases,
			clients: await database.ReadClientsAsync(cancellationToken),
			groupNameMaxLength: tableType.GroupNameMaxLength);

		// 3. Parse, then read what is on record for the file's sub-accounts and keys.
		var readings = RowParser.ParseAll(masterList.Rows, reference);
		var subs = readings.Select(r => r.SubAccount).OfType<SubClientId>().ToHashSet();
		var onRecord = OnRecord.Create(await database.ReadOpenLifeCountsAsync(subs, today, cancellationToken));

		var allKeys = readings.Where(r => r.Key.HasValue).Select(r => r.Key.GetValueOrDefault()).ToHashSet();
		var activeGroups = await database.ReadActiveGroupsAsync(allKeys, today, cancellationToken);
		var crmPlan = CrmPlanner.Create(readings, reference, onRecord, activeGroups, today);

		// Until the CRM changes are applied (next phase), only keys whose CRM lives already equal the list are loaded.
		var teamByKey = crmPlan.Values
			.Where(p => p.HeldBack is not null || p.NeedsApproval)
			.ToDictionary(
				p => p.Key,
				p => p.HeldBack is not null
					? CrmMessages.HeldBack(p, reference, onRecord, today)
					: "The lives in the CRM must be updated first.");
		var allowed = crmPlan.Values.Where(p => p.HeldBack is null && p.Action == CrmAction.NoChange).Select(p => p.Key).ToHashSet();
		var plan = LoadPlan.Create(readings, activeGroups, allowed);

		if (plan.KeysWithActiveGroups.Count > 0 && options.EffectiveDate is null)
		{
			throw new StopRunException(
				$"{plan.KeysWithActiveGroups.Count} sub-account / LOB / program combinations in the file already have groups today, and the file " +
				"changes them. Replacing groups needs the date the change takes effect, so nothing was loaded. Run again with --effective-date yyyy-MM-dd.");
		}

		// 4. The one call.
		IReadOnlyList<LoadResultRow> results = [];

		if (plan.RowsToSend.Count > 0)
		{
			var records = tableType.ToRecords(plan.RowsToSend);
			Console.WriteLine(options.DryRun
				? $"Loading {plan.RowsToSend.Count} rows (dry run: rolled back afterwards)..."
				: $"Loading {plan.RowsToSend.Count} rows...");
			results = await database.LoadAsync(records, loadedBy, options.EffectiveDate, options.DryRun, cancellationToken);
		}
		else
		{
			Console.WriteLine("Nothing to load: no row is both valid and changed.");
		}

		var siblings = await database.ReadSiblingGroupsAsync(ReviewBuilder.SiblingScopes(results, reference), today, cancellationToken);

		// 5. The workbook.
		var book = ReviewBuilder.Build(new ReviewInputs
		{
			Mode = RunMode.Apply,
			Readings = readings,
			Reference = reference,
			Plan = plan,
			TeamByKey = teamByKey,
			ExtraTeamLines = [],
			Results = results,
			SiblingGroups = siblings,
			EffectiveDate = options.EffectiveDate,
			Today = today,
			DryRun = options.DryRun
		});

		ReviewWorkbookWriter.Write(book, options.OutputPath);
		PrintSummary(book, options.OutputPath);
	}

	private static (string ConnectionString, IReadOnlyDictionary<string, string> ChannelAliases) ReadConfiguration()
	{
		var configuration = new ConfigurationBuilder()
			.SetBasePath(AppContext.BaseDirectory)
			.AddJsonFile("appsettings.json", optional: false)
			.AddUserSecrets(typeof(Program).Assembly, optional: true)
			.Build();

		var connectionString = configuration.GetConnectionString("yhcore");

		if (string.IsNullOrWhiteSpace(connectionString))
		{
			throw new StopRunException(
				"The yhcore connection string is not set. From the GroupLoader folder run:" + Environment.NewLine +
				"  dotnet user-secrets set \"ConnectionStrings:yhcore\" \"Server=<server>;Database=yhcore_latest;Authentication=Active Directory Default;Encrypt=True;\"");
		}

		var aliases = configuration.GetSection("ChannelAliases")
			.GetChildren()
			.Where(s => s.Value is not null)
			.ToDictionary(s => s.Key, s => s.Value!, StringComparer.OrdinalIgnoreCase);

		return (connectionString, aliases);
	}

	/// <summary>
	/// The review workbook must be writable before anything is loaded: a real run that loads and then cannot save
	/// the workbook (open in Excel, folder missing) would leave the business without the review.
	/// </summary>
	private static void EnsureWritable(string path)
	{
		var directory = Path.GetDirectoryName(path);

		if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
		{
			throw new StopRunException($"The folder for the review workbook does not exist: {directory}");
		}

		var existed = File.Exists(path);

		try
		{
			using (new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
			{
			}

			if (!existed)
			{
				File.Delete(path);
			}
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			throw new StopRunException($"The review workbook cannot be written ({exception.Message}). If it is open in Excel, close it and run again. Nothing was loaded.");
		}
	}

	private static void PrintSummary(ReviewBook book, string outputPath)
	{
		var c = book.Counts;

		Console.WriteLine();
		Console.WriteLine($"Rows in the master list:  {c.Total,6:N0}");
		Console.WriteLine($"  added:                  {c.Added,6:N0}{(book.DryRun ? "   (dry run: nothing was saved)" : string.Empty)}");
		Console.WriteLine($"  already up to date:     {c.UpToDate,6:N0}");
		Console.WriteLine($"  to review:              {c.Review,6:N0}");
		Console.WriteLine($"  not active:             {c.NotActive,6:N0}");
		Console.WriteLine($"  for our team:           {c.ForOurTeam,6:N0}");
		Console.WriteLine($"  corrected by us:        {c.Corrected,6:N0}   (inside the counts above)");
		Console.WriteLine($"Default groups the procedure created for keys not in the file: {c.DefaultGroupsCreated:N0} (not created: {c.DefaultGroupsNotCreated:N0})");

		var extra = book.ForOurTeam.Count(t => t.ExcelRow is null);

		if (extra > 0)
		{
			Console.WriteLine($"Answers for keys not in the file, on 'For our team': {extra:N0}");
		}

		Console.WriteLine($"Review workbook: {outputPath}");
	}
}
