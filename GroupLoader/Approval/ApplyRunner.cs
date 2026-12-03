using System.Data.Common;
using GroupLoader.Domain;
using GroupLoader.Loading;
using GroupLoader.Wording;
using Microsoft.Data.SqlClient;

namespace GroupLoader.Approval;

/// <summary>What --apply works from, all decided before the first write.</summary>
internal sealed record ApplyRequest
{
	public required IReadOnlyDictionary<GroupKey, CrmKeyPlan> CrmPlan { get; init; }

	/// <summary>Keys whose CRM change (Create, Change, SetZero) the business approved, numbers unchanged.</summary>
	public required IReadOnlySet<GroupKey> Approved { get; init; }

	/// <summary>Keys with ANY crm.ClientGroup row: the procedure loads them as Corrective.</summary>
	public required IReadOnlySet<GroupKey> EverGrouped { get; init; }

	/// <summary>The rows that may be sent, per key, and the NoChange keys already up to date.</summary>
	public required LoadPlan Plan { get; init; }

	/// <summary>'group-loader:' + the login, for the CRM procedures' @User.</summary>
	public required string User { get; init; }

	/// <summary>dbo.GetEasternDate(): every CRM change and every load takes effect on it.</summary>
	public required DateOnly Today { get; init; }

	public required bool DryRun { get; init; }
}

/// <summary>What --apply did.</summary>
internal sealed record ApplyOutcome
{
	/// <summary>The rows whose key is reported from <see cref="Results"/>: loaded, or rejected for a duplicate name.</summary>
	public required IReadOnlyList<GroupLoadRow> RowsSent { get; init; }

	/// <summary>Step 2's whole answer, and step 3's answer for each key that is reported from it.</summary>
	public required IReadOnlyList<LoadResultRow> Results { get; init; }

	/// <summary>Keys that go to "For our team", with the reason.</summary>
	public required IReadOnlyDictionary<GroupKey, string> TeamByKey { get; init; }

	/// <summary>Keys whose CRM change was made, kept and checked.</summary>
	public required IReadOnlySet<GroupKey> CrmApplied { get; init; }

	/// <summary>Approved keys whose CRM change was refused, failed its check, or was undone with its load.</summary>
	public required int CrmNotApplied { get; init; }

	/// <summary>DefaultCreated / DefaultNotCreated rows step 3's calls returned for other keys; only counted.</summary>
	public required int Step3DefaultsCreated { get; init; }

	public required int Step3DefaultsNotCreated { get; init; }

	/// <summary>Any other row step 3's calls returned for another key; only counted.</summary>
	public required int Step3OtherAnswers { get; init; }

	/// <summary>A dry run whose outer transaction a procedure rolled back: nothing more was sent after that.</summary>
	public required bool DryRunInterrupted { get; init; }

	/// <summary>Step, key and call, in the order they happened; tests check the order.</summary>
	public required IReadOnlyList<string> Log { get; init; }
}

/// <summary>
/// --apply, in three steps, in this order:
/// 1. keys with NO group ever and an approved CRM change: one transaction per key, Deactivate then Insert;
/// 2. one crm.usp_LoadClientGroups call with the rows of every key with no group ever that is ready (step 1's keys
///    that passed the check, and the NoChange keys); it runs before step 3, so the default groups it creates never
///    land on a key it loads;
/// 3. keys that HAVE groups: one transaction per key with its CRM change (if any) and a load of only its rows,
///    committed only when the load answers Loaded for it; otherwise the whole key is rolled back.
/// A dry run runs everything inside one outer transaction, a savepoint per key, rolled back at the end.
/// </summary>
internal static class ApplyRunner
{
	internal static async Task<ApplyOutcome> RunAsync(IApplyDatabase database, ApplyRequest request, CancellationToken cancellationToken)
	{
		var run = new Run(database, request);

		if (request.DryRun)
		{
			await database.BeginTransactionAsync(cancellationToken);
		}

		try
		{
			var step1Applied = await run.Step1Async(cancellationToken);
			await run.Step2Async(step1Applied, cancellationToken);
			await run.Step3Async(cancellationToken);
		}
		finally
		{
			if (request.DryRun)
			{
				await database.RollbackAsync();
			}
		}

		return run.Outcome();
	}

	/// <summary>The keys in a stable order: sub-account, LOB, channel.</summary>
	private static List<GroupKey> Ordered(IEnumerable<GroupKey> keys) =>
		keys.OrderBy(k => k.SubClientId.Value).ThenBy(k => k.LobId.Value).ThenBy(k => k.ChannelId.Value).ToList();

	private static string FirstMessage(DbException exception) =>
		exception is SqlException { Errors.Count: > 0 } sql ? sql.Errors[0].Message : exception.Message;

	/// <summary>One run's state. Not shared: one instance per call to <see cref="RunAsync"/>.</summary>
	private sealed class Run(IApplyDatabase database, ApplyRequest request)
	{
		private readonly ILookup<GroupKey, GroupLoadRow> _rowsByKey = request.Plan.RowsToSend.ToLookup(r => r.Key);
		private readonly List<GroupLoadRow> _rowsSent = [];
		private readonly List<LoadResultRow> _results = [];
		private readonly Dictionary<GroupKey, string> _team = new();
		private readonly HashSet<GroupKey> _crmApplied = [];
		private readonly List<string> _log = [];
		private int _crmNotApplied;
		private int _defaultsCreated;
		private int _defaultsNotCreated;
		private int _otherAnswers;
		private int _savepoints;
		private bool _interrupted;

		private IEnumerable<GroupKey> NoChangeKeys => request.CrmPlan.Values
			.Where(p => p.HeldBack is null && p.Action == CrmAction.NoChange)
			.Select(p => p.Key);

		/* ---- step 1: CRM changes of keys with no group ever ---------------------------------- */

		internal async Task<IReadOnlySet<GroupKey>> Step1Async(CancellationToken cancellationToken)
		{
			var applied = new HashSet<GroupKey>();

			foreach (var key in Ordered(request.Approved.Where(k => !request.EverGrouped.Contains(k))))
			{
				if (_interrupted)
				{
					_team[key] = CrmMessages.DryRunInterrupted;
					continue;
				}

				_log.Add($"step 1 {Describe(key)}");
				var savepoint = await BeginKeyAsync(cancellationToken);

				try
				{
					await ChangeCrmAsync(request.CrmPlan[key], cancellationToken);
					await CommitKeyAsync(cancellationToken);
				}
				catch (DbException refused)
				{
					_team[key] = CrmMessages.Refused(FirstMessage(refused));
					_crmNotApplied++;
					await UndoKeyAsync(savepoint);
					continue;
				}
				catch
				{
					await AbandonKeyAsync();
					throw;
				}

				if (await CheckCrmAsync(key, cancellationToken))
				{
					applied.Add(key);
				}
			}

			return applied;
		}

		/* ---- step 2: one load for the keys with no group ever --------------------------------- */

		internal async Task Step2Async(IReadOnlySet<GroupKey> step1Applied, CancellationToken cancellationToken)
		{
			var keys = Ordered(step1Applied.Concat(NoChangeKeys.Where(k => !request.EverGrouped.Contains(k))).Distinct())
				.Where(k => _rowsByKey.Contains(k))
				.ToList();

			if (keys.Count == 0)
			{
				return;
			}

			if (_interrupted)
			{
				foreach (var key in keys)
				{
					_team[key] = CrmMessages.DryRunInterrupted;
				}

				return;
			}

			var rows = keys.SelectMany(k => _rowsByKey[k]).ToList();
			_log.Add($"step 2 load {string.Join(", ", keys.Select(Describe))}");

			try
			{
				_results.AddRange(await database.LoadGroupsAsync(rows, request.Today, cancellationToken));
				_rowsSent.AddRange(rows);
			}
			catch (DbException failed)
			{
				foreach (var key in keys)
				{
					_team[key] = CrmMessages.LoadFailed(FirstMessage(failed), crmChanged: step1Applied.Contains(key));
				}

				if (request.DryRun && !database.TransactionAlive)
				{
					await database.RollbackAsync();
					_interrupted = true;
				}
			}
		}

		/* ---- step 3: keys with groups, one at a time ------------------------------------------ */

		internal async Task Step3Async(CancellationToken cancellationToken)
		{
			var noChange = NoChangeKeys
				.Where(k => request.EverGrouped.Contains(k) && !request.Plan.UpToDateKeys.Contains(k) && _rowsByKey.Contains(k));
			var approved = request.Approved.Where(request.EverGrouped.Contains);

			foreach (var key in Ordered(noChange.Concat(approved).Distinct()))
			{
				var crmChange = request.Approved.Contains(key);

				if (_interrupted)
				{
					_team[key] = CrmMessages.DryRunInterrupted;
					continue;
				}

				var rows = _rowsByKey[key].ToList();

				if (rows.Count == 0)
				{
					_team[key] = CrmMessages.NothingToSend;
					_crmNotApplied++;
					continue;
				}

				_log.Add($"step 3 {Describe(key)}");
				var savepoint = await BeginKeyAsync(cancellationToken);
				var crmDone = false;
				IReadOnlyList<LoadResultRow> answer;

				try
				{
					if (crmChange)
					{
						await ChangeCrmAsync(request.CrmPlan[key], cancellationToken);
						crmDone = true;
					}

					_log.Add($"step 3 load {Describe(key)}");
					answer = await database.LoadGroupsAsync(rows, request.Today, cancellationToken);
				}
				catch (DbException failed)
				{
					_team[key] = crmChange && !crmDone
						? CrmMessages.Refused(FirstMessage(failed))
						: CrmMessages.LoadFailedUndone(FirstMessage(failed), crmChange);
					_crmNotApplied += crmChange ? 1 : 0;
					await UndoKeyAsync(savepoint);
					continue;
				}
				catch
				{
					await AbandonKeyAsync();
					throw;
				}

				var own = answer.Where(r => r.Key == key).ToList();
				CountOthers(answer.Where(r => r.Key != key));

				if (own.Count == 1 && ProcedureVocabulary.IsOutcome(own[0], ProcedureVocabulary.Loaded))
				{
					await CommitKeyAsync(cancellationToken);
					_results.Add(own[0]);
					_rowsSent.AddRange(rows);

					if (crmChange)
					{
						await CheckCrmAsync(key, cancellationToken);
					}

					continue;
				}

				// Not Loaded: the whole key is undone, its CRM change included.
				_log.Add($"step 3 undo {Describe(key)}");
				await UndoKeyAsync(savepoint);
				_crmNotApplied += crmChange ? 1 : 0;

				if (own.Count == 1 && ProcedureVocabulary.IsRejectedFor(own[0], ProcedureVocabulary.DuplicateGroupName))
				{
					// The business fixes a repeated name: reported on "Rows to review" from the answer.
					_results.Add(own[0]);
					_rowsSent.AddRange(rows);
				}
				else
				{
					_team[key] = CrmMessages.LoadRefusedUndone(AnswerText(own), crmChange);
				}
			}
		}

		/* ---- per key -------------------------------------------------------------------------- */

		/// <summary>Deactivate the open row (if any) as of today, then insert the list total from today.</summary>
		private async Task ChangeCrmAsync(CrmKeyPlan plan, CancellationToken cancellationToken)
		{
			if (plan.OpenRow is { } open)
			{
				_log.Add($"deactivate {Describe(plan.Key)}");
				await database.DeactivateAsync(open.LivesId, request.Today, request.User, cancellationToken);
			}

			_log.Add($"insert {Describe(plan.Key)}");
			await database.InsertAsync(plan.Key, checked((int)plan.ListTotal), request.Today, request.User, cancellationToken);
		}

		/// <summary>After the change: exactly one open row, equal to the list total.</summary>
		private async Task<bool> CheckCrmAsync(GroupKey key, CancellationToken cancellationToken)
		{
			var plan = request.CrmPlan[key];
			var open = await database.ReadOpenLifeCountsForKeyAsync(key, request.Today, cancellationToken);

			if (open.Count == 1 && open[0].LifeCount == plan.ListTotal)
			{
				_crmApplied.Add(key);
				return true;
			}

			_team[key] = CrmMessages.CheckFailed(plan.ListTotal);
			_crmNotApplied++;
			return false;
		}

		/// <summary>A real run opens the key's own transaction; a dry run marks a savepoint in the outer one.</summary>
		private async Task<string> BeginKeyAsync(CancellationToken cancellationToken)
		{
			var savepoint = $"GroupLoaderKey{++_savepoints}";

			if (request.DryRun)
			{
				await database.SaveAsync(savepoint, cancellationToken);
			}
			else
			{
				await database.BeginTransactionAsync(cancellationToken);
			}

			return savepoint;
		}

		private async Task CommitKeyAsync(CancellationToken cancellationToken)
		{
			if (!request.DryRun)
			{
				_log.Add("commit");
				await database.CommitAsync(cancellationToken);
			}
		}

		/// <summary>
		/// Undoes the key. A real run rolls its transaction back (a procedure may already have). A dry run rolls back to
		/// the key's savepoint; when a procedure's ROLLBACK already ended the outer transaction, nothing more may be sent.
		/// </summary>
		private async Task UndoKeyAsync(string savepoint)
		{
			if (!request.DryRun)
			{
				_log.Add("rollback");
				await database.RollbackAsync();
			}
			else if (database.TransactionAlive)
			{
				_log.Add($"rollback to {savepoint}");
				await database.RollbackToAsync(savepoint);
			}
			else
			{
				await database.RollbackAsync();
				_interrupted = true;
			}
		}

		/// <summary>An unexpected error: a real run rolls the key back before the run stops; a dry run's outer rollback covers it.</summary>
		private async Task AbandonKeyAsync()
		{
			if (!request.DryRun)
			{
				await database.RollbackAsync();
			}
		}

		private void CountOthers(IEnumerable<LoadResultRow> others)
		{
			foreach (var other in others)
			{
				if (ProcedureVocabulary.IsOutcome(other, ProcedureVocabulary.DefaultCreated))
				{
					_defaultsCreated++;
				}
				else if (ProcedureVocabulary.IsOutcome(other, ProcedureVocabulary.DefaultNotCreated))
				{
					_defaultsNotCreated++;
				}
				else
				{
					_otherAnswers++;
				}
			}
		}

		private static string AnswerText(IReadOnlyList<LoadResultRow> own) => own.Count switch
		{
			0 => "no answer for it",
			1 => $"{own[0].Outcome} / {own[0].Reason}",
			_ => $"{own.Count} answers for it"
		};

		private static string Describe(GroupKey key) => $"{key.SubClientId.Text}/{key.LobId.Value}/{key.ChannelId.Value}";

		internal ApplyOutcome Outcome() => new()
		{
			RowsSent = _rowsSent,
			Results = _results,
			TeamByKey = _team,
			CrmApplied = _crmApplied,
			CrmNotApplied = _crmNotApplied,
			Step3DefaultsCreated = _defaultsCreated,
			Step3DefaultsNotCreated = _defaultsNotCreated,
			Step3OtherAnswers = _otherAnswers,
			DryRunInterrupted = _interrupted,
			Log = _log
		};
	}
}
