using GroupLoader.Approval;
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
	/// <summary>Every read: catalogs, shapes, what the CRM holds.</summary>
	private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(60);

	/// <summary>Each write: a CRM procedure call, and the one call to crm.usp_LoadClientGroups.</summary>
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
			Console.Error.WriteLine(
				"Stopped: cancelled with Ctrl+C. A plan or a dry run saved nothing; in a real run, each CRM key already committed stays, " +
				"the key in progress was rolled back, and a group load in progress may have been cut short by the server.");
			return 1;
		}
		catch (Exception unexpected)
		{
			Console.Error.WriteLine();
			Console.Error.WriteLine($"Stopped by an unexpected error: {unexpected}");
			return 1;
		}
	}

	/// <summary>What both modes read before deciding anything.</summary>
	private sealed record Context
	{
		public required YhcoreDatabase Database { get; init; }

		public required ServerIdentity Identity { get; init; }

		public required DateOnly Today { get; init; }

		public required TableTypeShape TableType { get; init; }

		public required SqlParameter LoadedBy { get; init; }

		public required ReferenceData Reference { get; init; }

		public required IReadOnlyList<RowReading> Readings { get; init; }

		public required OnRecord OnRecord { get; init; }

		public required IReadOnlyList<ActiveGroup> ActiveGroups { get; init; }

		public required IReadOnlyDictionary<GroupKey, CrmKeyPlan> CrmPlan { get; init; }

		/// <summary>Held-back keys, with the reason in plain words.</summary>
		public required IReadOnlyDictionary<GroupKey, string> HeldBack { get; init; }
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

		// The approved file is read before connecting, so a wrong file stops the run before anything is read or written.
		IReadOnlyList<ApprovedLine> approvedLines = options.ApprovedPath is { } approvedPath ? ApprovalWorkbook.Read(approvedPath) : [];

		EnsureWritable(options.ReviewPath);

		if (options.Mode == RunMode.Plan)
		{
			EnsureWritable(options.ApprovalPath);
		}

		await using var connection = new SqlConnection(connectionString);
		await connection.OpenAsync(cancellationToken);
		var context = await ReadContextAsync(new YhcoreDatabase(connection, ReadTimeout, LoadTimeout), masterList, channelAliases, cancellationToken);

		if (options.Mode == RunMode.Plan)
		{
			Plan(options, context);
		}
		else
		{
			await ApplyAsync(options, context, approvedLines, cancellationToken);
		}
	}

	private static async Task<Context> ReadContextAsync(
		YhcoreDatabase database,
		MasterList masterList,
		IReadOnlyDictionary<string, string> channelAliases,
		CancellationToken cancellationToken)
	{
		// 1. The guard runs before anything else is read.
		var identity = await database.ReadIdentityAsync(cancellationToken);
		YhcoreDatabase.Guard(identity);
		Console.WriteLine($"Server: {identity.ServerName} / {identity.DatabaseName} (as {identity.LoginName})");

		var today = await database.ReadTodayAsync(cancellationToken);
		Console.WriteLine($"Today (dbo.GetEasternDate()): {Counts.IsoDate(today)}");

		// 2. The shapes the tool depends on, before any row is read or sent.
		await database.CheckSchemaAsync(cancellationToken);
		var tableType = TableTypeShape.Create(await database.ReadTableTypeAsync(cancellationToken));
		var procedure = ProcedureShape.Create(await database.ReadProcedureParametersAsync(ProcedureShape.ProcedureName, cancellationToken));
		var loadedBy = procedure.LoadedByParameter(identity.LoginName);

		CrmProcedures.Check(
			CrmProcedures.Deactivate,
			CrmProcedures.DeactivateParameters,
			await database.ReadProcedureParametersAsync(CrmProcedures.Deactivate, cancellationToken));
		CrmProcedures.Check(
			CrmProcedures.Insert,
			CrmProcedures.InsertParameters,
			await database.ReadProcedureParametersAsync(CrmProcedures.Insert, cancellationToken));

		var reference = ReferenceData.Create(
			activeLobs: await database.ReadActiveLobsAsync(cancellationToken),
			lobAliases: await database.ReadLobAliasesAsync(cancellationToken),
			activeChannels: await database.ReadActiveChannelsAsync(cancellationToken),
			channelAliases: channelAliases,
			clients: await database.ReadClientsAsync(cancellationToken),
			groupNameMaxLength: tableType.GroupNameMaxLength);

		// 3. Parse, then read what the CRM holds today for the file's sub-accounts and keys.
		var readings = RowParser.ParseAll(masterList.Rows, reference);
		var subs = readings.Select(r => r.SubAccount).OfType<SubClientId>().ToHashSet();
		var onRecord = OnRecord.Create(await database.ReadOpenLifeCountsAsync(subs, today, cancellationToken));
		var keys = readings.Select(r => r.Key).OfType<GroupKey>().ToHashSet();
		var activeGroups = await database.ReadActiveGroupsAsync(keys, today, cancellationToken);

		// 4. The CRM plan: per key, what the CRM needs so that its lives equal the list total.
		var enforceSingleChannel = await database.ReadEnforceSingleChannelAsync(cancellationToken);
		Console.WriteLine($"{YhcoreDatabase.SingleChannelSetting}: {(enforceSingleChannel ? 1 : 0)}");

		var crmPlan = CrmPlanner.Create(
			readings: readings,
			reference: reference,
			onRecord: onRecord,
			activeGroups: activeGroups,
			today: today,
			enforceSingleChannel: enforceSingleChannel);
		var heldBack = crmPlan.Values
			.Where(p => p.HeldBack is not null)
			.ToDictionary(p => p.Key, p => CrmMessages.HeldBack(p, reference, onRecord, today));

		return new Context
		{
			Database = database,
			Identity = identity,
			Today = today,
			TableType = tableType,
			LoadedBy = loadedBy,
			Reference = reference,
			Readings = readings,
			OnRecord = onRecord,
			ActiveGroups = activeGroups,
			CrmPlan = crmPlan,
			HeldBack = heldBack
		};
	}

	/* ---- --plan ------------------------------------------------------------------------------- */

	/// <summary>Writes the review workbook and the approval workbook. Nothing is written to the database.</summary>
	private static void Plan(RunOptions options, Context context)
	{
		// Rows ready to be added: keys with no list problem and not held back, whose CRM lives already match or will
		// after approval. SetZero and Nothing keys have no row with lives.
		var ready = context.CrmPlan.Values
			.Where(p => p.HeldBack is null && p.Action is CrmAction.NoChange or CrmAction.Create or CrmAction.Change)
			.Select(p => p.Key)
			.ToHashSet();

		var book = ReviewBuilder.Build(new ReviewInputs
		{
			Mode = RunMode.Plan,
			Readings = context.Readings,
			Reference = context.Reference,
			Plan = LoadPlan.Create(context.Readings, context.ActiveGroups, ready),
			TeamByKey = context.HeldBack,
			ExtraTeamLines = [],
			Results = [],
			SiblingGroups = [],
			EffectiveDate = null,
			Today = context.Today,
			DryRun = false
		});

		var lines = ApprovalWorkbook.Lines(context.CrmPlan.Values, context.Reference);

		ReviewWorkbookWriter.Write(book, options.ReviewPath);
		ApprovalWorkbook.Write(lines, context.Today, options.ApprovalPath);

		PrintSummary(book, options.ReviewPath);
		Console.WriteLine();
		Console.WriteLine($"CRM lives to update: {lines.Count:N0} lines " +
			$"(update {lines.Count(l => l.Plan.Action == CrmAction.Change):N0}, new {lines.Count(l => l.Plan.Action == CrmAction.Create):N0}, " +
			$"set to 0 {lines.Count(l => l.Plan.Action == CrmAction.SetZero):N0}); held back: {context.HeldBack.Count:N0} keys");
		Console.WriteLine($"Approval workbook: {options.ApprovalPath}");
	}

	/* ---- --apply ------------------------------------------------------------------------------ */

	private static async Task ApplyAsync(RunOptions options, Context context, IReadOnlyList<ApprovedLine> approvedLines, CancellationToken cancellationToken)
	{
		var database = context.Database;

		// Everything that can stop the run is checked before the first write.
		var user = CrmProcedures.User(context.Identity.LoginName);
		var match = ApprovalMatcher.Match(context.CrmPlan, approvedLines, context.Reference);
		var approved = context.CrmPlan.Values
			.Where(p => match.Approved.Contains(p.Key))
			.OrderBy(p => p.Key.SubClientId.Value)
			.ThenBy(p => p.Key.LobId.Value)
			.ThenBy(p => p.Key.ChannelId.Value)
			.ToList();

		var tooLarge = approved.Where(p => p.ListTotal > int.MaxValue).Select(p => p.Key.SubClientId.Text).ToList();

		if (tooLarge.Count > 0)
		{
			throw new StopRunException($"The list total of sub-account {string.Join(", ", tooLarge)} does not fit @LifeCount INT. Nothing was changed.");
		}

		var noChange = context.CrmPlan.Values.Where(p => p.HeldBack is null && p.Action == CrmAction.NoChange).Select(p => p.Key).ToHashSet();
		var candidates = noChange.Concat(approved.Select(p => p.Key)).ToHashSet();
		var candidatePlan = LoadPlan.Create(context.Readings, context.ActiveGroups, candidates);

		if (candidatePlan.KeysWithActiveGroups.Count > 0 && options.EffectiveDate is null)
		{
			throw new StopRunException(
				$"{candidatePlan.KeysWithActiveGroups.Count} sub-account / LOB / program combinations to load already have groups today, and the file " +
				"changes them. Replacing groups needs the date the change takes effect, so nothing was changed. Run again with --effective-date yyyy-MM-dd.");
		}

		var teamByKey = new Dictionary<GroupKey, string>(context.HeldBack);

		foreach (var (key, reason) in match.NotApplied)
		{
			teamByKey[key] = reason;
		}

		Console.WriteLine(options.DryRun
			? $"Applying {approved.Count:N0} approved CRM changes (dry run: rolled back at the end)..."
			: $"Applying {approved.Count:N0} approved CRM changes...");

		IReadOnlyList<LoadResultRow> results = [];
		IReadOnlyList<SiblingGroup> siblings = [];
		LoadPlan loadPlan;
		CrmApplyResult crm;

		if (options.DryRun)
		{
			await database.BeginTransactionAsync(cancellationToken);
		}

		try
		{
			crm = await CrmApplier.ApplyAsync(database, approved, user, context.Today, options.DryRun, cancellationToken);

			foreach (var (key, reason) in crm.Failed)
			{
				teamByKey[key] = reason;
			}

			if (crm.DryRunInterrupted)
			{
				// The outer transaction is gone: sending anything more would no longer be rolled back.
				foreach (var key in noChange)
				{
					teamByKey.TryAdd(key, CrmMessages.DryRunInterrupted);
				}

				foreach (var key in crm.Applied)
				{
					teamByKey[key] = CrmMessages.DryRunInterrupted;
				}
			}

			IReadOnlySet<GroupKey> allowed = crm.DryRunInterrupted ? new HashSet<GroupKey>() : noChange.Concat(crm.Applied).ToHashSet();
			loadPlan = LoadPlan.Create(context.Readings, context.ActiveGroups, allowed);

			if (loadPlan.RowsToSend.Count > 0)
			{
				Console.WriteLine($"Loading {loadPlan.RowsToSend.Count:N0} group rows...");
				results = await database.LoadAsync(context.TableType.ToRecords(loadPlan.RowsToSend), context.LoadedBy, options.EffectiveDate, cancellationToken);
			}
			else
			{
				Console.WriteLine("No group rows to load.");
			}

			siblings = await database.ReadSiblingGroupsAsync(ReviewBuilder.SiblingScopes(results, context.Reference), context.Today, cancellationToken);
		}
		finally
		{
			if (options.DryRun)
			{
				await database.RollbackAsync();
			}
		}

		var book = ReviewBuilder.Build(new ReviewInputs
		{
			Mode = RunMode.Apply,
			Readings = context.Readings,
			Reference = context.Reference,
			Plan = loadPlan,
			TeamByKey = teamByKey,
			ExtraTeamLines = match.Unmatched,
			Results = results,
			SiblingGroups = siblings,
			EffectiveDate = options.EffectiveDate,
			Today = context.Today,
			DryRun = options.DryRun
		});

		ReviewWorkbookWriter.Write(book, options.ReviewPath);
		PrintSummary(book, options.ReviewPath);
		Console.WriteLine();
		Console.WriteLine($"CRM changes: applied {crm.Applied.Count:N0}{(options.DryRun ? " (dry run: rolled back)" : string.Empty)}, " +
			$"failed {crm.Failed.Count:N0}, not approved or changed since approval {match.NotApplied.Count:N0}, " +
			$"approved lines matching nothing {match.Unmatched.Count:N0}");

		if (crm.DryRunInterrupted)
		{
			Console.WriteLine("The dry run stopped early: a CRM procedure rolled back its transaction. See 'For our team'.");
		}
	}

	/* ---- plumbing ----------------------------------------------------------------------------- */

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
	/// Each workbook must be writable before anything is read or changed: a run that changes the CRM and then
	/// cannot save the review (open in Excel, folder missing) would leave nobody knowing what happened.
	/// </summary>
	private static void EnsureWritable(string path)
	{
		var directory = Path.GetDirectoryName(path);

		if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
		{
			throw new StopRunException($"The folder for {path} does not exist.");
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
			throw new StopRunException($"{path} cannot be written ({exception.Message}). If it is open in Excel, close it and run again. Nothing was changed.");
		}
	}

	private static void PrintSummary(ReviewBook book, string outputPath)
	{
		var c = book.Counts;

		Console.WriteLine();
		Console.WriteLine($"Rows in the master list:  {c.Total,6:N0}");

		if (book.Mode == RunMode.Plan)
		{
			Console.WriteLine($"  ready to add:           {c.Ready,6:N0}   (after the CRM lives are approved and updated)");
		}
		else
		{
			Console.WriteLine($"  added:                  {c.Added,6:N0}{(book.DryRun ? "   (dry run: nothing was saved)" : string.Empty)}");
		}

		Console.WriteLine($"  already up to date:     {c.UpToDate,6:N0}");
		Console.WriteLine($"  to review:              {c.Review,6:N0}");
		Console.WriteLine($"  not active:             {c.NotActive,6:N0}");
		Console.WriteLine($"  for our team:           {c.ForOurTeam,6:N0}");
		Console.WriteLine($"  corrected by us:        {c.Corrected,6:N0}   (inside the counts above)");

		if (book.Mode == RunMode.Apply)
		{
			Console.WriteLine($"Default groups the procedure created for keys not in the file: {c.DefaultGroupsCreated:N0} (not created: {c.DefaultGroupsNotCreated:N0})");
		}

		var extra = book.ForOurTeam.Count(t => t.ExcelRow is null);

		if (extra > 0)
		{
			Console.WriteLine($"Lines on 'For our team' that belong to no master-list row: {extra:N0}");
		}

		Console.WriteLine($"Review workbook: {outputPath}");
	}
}
