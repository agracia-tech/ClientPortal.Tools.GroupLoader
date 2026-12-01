using GroupLoader.Data;
using GroupLoader.Domain;
using GroupLoader.Loading;
using GroupLoader.Wording;
using Microsoft.Data.SqlClient;

namespace GroupLoader.Approval;

/// <summary>What applying the approved CRM changes did.</summary>
internal sealed record CrmApplyResult
{
	/// <summary>Keys changed and checked: exactly one open row, equal to the list total.</summary>
	public required IReadOnlySet<GroupKey> Applied { get; init; }

	/// <summary>Keys not applied, with the reason for our team.</summary>
	public required IReadOnlyDictionary<GroupKey, string> Failed { get; init; }

	/// <summary>
	/// Dry run only: a CRM procedure's ROLLBACK ended the outer transaction, so nothing more may be sent (it would
	/// no longer be rolled back).
	/// </summary>
	public required bool DryRunInterrupted { get; init; }
}

/// <summary>
/// Applies each approved key: deactivate its open row (if any) as of today, insert the list total from today,
/// commit, then check. A real run gives each key its own transaction; a dry run gives each key a savepoint
/// inside the one outer transaction the caller opened.
/// </summary>
internal static class CrmApplier
{
	internal static async Task<CrmApplyResult> ApplyAsync(
		YhcoreDatabase database,
		IReadOnlyList<CrmKeyPlan> approved,
		string user,
		DateOnly today,
		bool dryRun,
		CancellationToken cancellationToken)
	{
		var applied = new HashSet<GroupKey>();
		var failed = new Dictionary<GroupKey, string>();
		var interrupted = false;

		for (var i = 0; i < approved.Count; i++)
		{
			var plan = approved[i];

			if (interrupted)
			{
				failed[plan.Key] = CrmMessages.DryRunInterrupted;
				continue;
			}

			var savepoint = $"GroupLoaderKey{i}";

			if (dryRun)
			{
				await database.SaveAsync(savepoint, cancellationToken);
			}
			else
			{
				await database.BeginTransactionAsync(cancellationToken);
			}

			try
			{
				if (plan.OpenRow is { } open)
				{
					await database.DeactivateAsync(open.LivesId, today, user, cancellationToken);
				}

				await database.InsertAsync(plan.Key, checked((int)plan.ListTotal), today, user, cancellationToken);

				if (!dryRun)
				{
					await database.CommitAsync(cancellationToken);
				}
			}
			catch (SqlException refused)
			{
				failed[plan.Key] = CrmMessages.Refused(FirstMessage(refused));

				if (!dryRun)
				{
					// The procedure may already have rolled the key's transaction back; RollbackAsync allows for that.
					await database.RollbackAsync();
				}
				else if (database.TransactionAlive)
				{
					await database.RollbackToAsync(savepoint);
				}
				else
				{
					// The procedure's ROLLBACK ended the dry run's outer transaction: stop sending anything.
					await database.RollbackAsync();
					interrupted = true;
				}

				continue;
			}
			catch
			{
				if (!dryRun)
				{
					await database.RollbackAsync();
				}

				throw;
			}

			var openNow = await database.ReadOpenLifeCountsForKeyAsync(plan.Key, today, cancellationToken);

			if (openNow.Count == 1 && openNow[0].LifeCount == plan.ListTotal)
			{
				applied.Add(plan.Key);
			}
			else
			{
				failed[plan.Key] = CrmMessages.CheckFailed(plan.ListTotal);
			}
		}

		return new CrmApplyResult { Applied = applied, Failed = failed, DryRunInterrupted = interrupted };
	}

	private static string FirstMessage(SqlException exception) =>
		exception.Errors.Count > 0 ? exception.Errors[0].Message : exception.Message;
}
