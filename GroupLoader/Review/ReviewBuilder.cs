using GroupLoader.Data;
using GroupLoader.Domain;
using GroupLoader.Loading;
using GroupLoader.Parsing;
using GroupLoader.Reference;
using GroupLoader.Wording;

namespace GroupLoader.Review;

/// <summary>Everything the review is built from. No database: the reads and writes happened before.</summary>
internal sealed record ReviewInputs
{
	public required RunMode Mode { get; init; }

	public required IReadOnlyList<RowReading> Readings { get; init; }

	public required ReferenceData Reference { get; init; }

	/// <summary>
	/// The groups sent (apply) or ready to send (plan), and the keys already up to date. Keys held back, not
	/// approved, or whose CRM change failed are not in it.
	/// </summary>
	public required LoadPlan Plan { get; init; }

	/// <summary>Keys that go to "For our team" whole, with the reason in plain words.</summary>
	public required IReadOnlyDictionary<GroupKey, string> TeamByKey { get; init; }

	/// <summary>"For our team" lines that belong to no master-list row (an approved line that matches nothing).</summary>
	public required IReadOnlyList<TeamLine> ExtraTeamLines { get; init; }

	/// <summary>The procedure's result set; empty in plan mode and when nothing was sent.</summary>
	public required IReadOnlyList<LoadResultRow> Results { get; init; }

	/// <summary>Groups under other sub-accounts of the same parents, for the duplicate-name message.</summary>
	public required IReadOnlyList<SiblingGroup> SiblingGroups { get; init; }

	/// <summary>dbo.GetEasternDate(): the date every CRM change and every corrective load takes effect.</summary>
	public required DateOnly Today { get; init; }

	public required bool DryRun { get; init; }
}

/// <summary>
/// Places every master-list row in exactly one tab and words what the business needs to do. The business only
/// sees problems inside the list itself; nothing here compares the list with the CRM.
/// </summary>
internal static class ReviewBuilder
{
	internal const string NotActiveMarkedNa = "Marked NA with 0 lives: treated as not active. No group was created and nothing is needed.";
	internal const string NotActiveTurnedOff = "0 lives: treated as turned off. No group was created and nothing is needed.";

	/// <summary>A row of an applied SetZero key: sent with 0 lives and loaded.</summary>
	internal const string NotActiveSetZeroKept = "0 lives: turned off. The group is kept with 0 lives and the lives in the CRM were set to 0.";

	internal static ReviewBook Build(ReviewInputs inputs)
	{
		var reference = inputs.Reference;
		var resultsByKey = inputs.Results.ToLookup(r => r.Key);
		var sentByKey = inputs.Plan.RowsToSend.ToLookup(r => r.Key);
		var sentRows = inputs.Plan.RowsToSend.Select(r => r.ExcelRow).ToHashSet();
		var keysWithProblems = LoadPlan.KeysWithProblems(inputs.Readings);
		var outcomes = new Dictionary<GroupKey, KeyOutcome>();

		var review = new List<ReviewLine>();
		var notActive = new List<NotActiveLine>();
		var team = new List<TeamLine>(inputs.ExtraTeamLines);
		var placed = new List<(RowReading Reading, RowPlace Place)>();

		void ToTeam(RowReading reading, string text)
		{
			team.Add(new TeamLine
			{
				ExcelRow = reading.Source.ExcelRow,
				SubNumber = reading.Source.SubNumber.Text,
				Lob = reading.Source.Lob.Text,
				Program = reading.Source.Program.Text,
				WhatHappened = text
			});
			placed.Add((reading, RowPlace.ForOurTeam));
		}

		void ToReview(RowReading reading, string found, string need)
		{
			review.Add(new ReviewLine { Source = reading.Source, Found = found, Need = need });
			placed.Add((reading, RowPlace.Review));
		}

		// The procedure's answer for a sent key, read once per key.
		KeyOutcome OutcomeFor(GroupKey key)
		{
			if (!outcomes.TryGetValue(key, out var outcome))
			{
				outcome = Interpret(key, sentByKey[key].ToList(), resultsByKey[key].ToList(), inputs);
				outcomes[key] = outcome;
			}

			return outcome;
		}

		foreach (var reading in inputs.Readings)
		{
			switch (reading)
			{
				case ProblemRow problem:
					var (found, need) = RowProblem.Combine(problem.Problems);
					ToReview(reading, found, need);
					break;

				case TurnedOffRow { Key: GroupKey offKey } when !keysWithProblems.ContainsKey(offKey) && inputs.TeamByKey.TryGetValue(offKey, out var offText):
					ToTeam(reading, offText);
					break;

				// A SetZero key's row, sent with 0 lives.
				case TurnedOffRow { Key: GroupKey sentKey } sentOff when inputs.Mode == RunMode.Apply && sentRows.Contains(sentOff.Source.ExcelRow):
					switch (OutcomeFor(sentKey))
					{
						case KeyOutcome.Loaded:
							notActive.Add(new NotActiveLine { Source = sentOff.Source, HowTreated = NotActiveSetZeroKept });
							placed.Add((reading, RowPlace.NotActive));
							break;
						case KeyOutcome.ForBusiness zeroBusiness:
							ToReview(reading, zeroBusiness.Message.Found, zeroBusiness.Message.Need);
							break;
						case KeyOutcome.ForTeam zeroTeam:
							ToTeam(reading, zeroTeam.Text);
							break;
						default:
							throw new InvalidOperationException($"Row {reading.Source.ExcelRow} has no outcome; this is a bug.");
					}

					break;

				case TurnedOffRow off:
					notActive.Add(new NotActiveLine { Source = off.Source, HowTreated = off.MarkedNa ? NotActiveMarkedNa : NotActiveTurnedOff });
					placed.Add((reading, RowPlace.NotActive));
					break;

				case LoadableRow held when keysWithProblems.TryGetValue(held.Group.Key, out var problemRow):
					var heldBack = LoadMessages.KeyHeldBack(problemRow);
					ToReview(reading, heldBack.Found, heldBack.Need);
					break;

				case LoadableRow forTeam when inputs.TeamByKey.TryGetValue(forTeam.Group.Key, out var teamText):
					ToTeam(reading, teamText);
					break;

				case LoadableRow upToDate when inputs.Plan.UpToDateKeys.Contains(upToDate.Group.Key):
					placed.Add((reading, RowPlace.UpToDate));
					break;

				case LoadableRow ready when inputs.Mode == RunMode.Plan && sentByKey.Contains(ready.Group.Key):
					placed.Add((reading, RowPlace.Ready));
					break;

				case LoadableRow loadable when inputs.Mode == RunMode.Apply && sentByKey.Contains(loadable.Group.Key):
					switch (OutcomeFor(loadable.Group.Key))
					{
						case KeyOutcome.Loaded:
							placed.Add((reading, RowPlace.Added));
							break;
						case KeyOutcome.ForBusiness business:
							ToReview(reading, business.Message.Found, business.Message.Need);
							break;
						case KeyOutcome.ForTeam teamOutcome:
							ToTeam(reading, teamOutcome.Text);
							break;
						default:
							throw new InvalidOperationException($"Row {reading.Source.ExcelRow} has no outcome; this is a bug.");
					}

					break;

				default:
					throw new InvalidOperationException(
						$"Row {reading.Source.ExcelRow} is a {reading.GetType().Name} that is neither sent, held back nor up to date; this is a bug.");
			}
		}

		// Keys the procedure answered that are not in the file: DefaultCreated / DefaultNotCreated, and anything else.
		var defaultGroups = 0;
		var defaultsNotCreated = 0;

		foreach (var answered in resultsByKey.Where(g => !sentByKey.Contains(g.Key)))
		{
			foreach (var result in answered)
			{
				if (ProcedureVocabulary.IsOutcome(result, ProcedureVocabulary.DefaultCreated))
				{
					defaultGroups++;
					continue;
				}

				if (ProcedureVocabulary.IsOutcome(result, ProcedureVocabulary.DefaultNotCreated))
				{
					defaultsNotCreated++;
					continue;
				}

				team.Add(new TeamLine
				{
					ExcelRow = null,
					SubNumber = answered.Key.SubClientId.Text,
					Lob = reference.LobName(answered.Key.LobId),
					Program = reference.ProgramName(answered.Key.ChannelId),
					WhatHappened = LoadMessages.Unexplained(result.Outcome, result.Reason)
				});
			}
		}

		var corrected = placed
			.Where(p => p.Reading.Correction is not null && p.Place != RowPlace.NotActive)
			.Select(p => new CorrectedLine { Source = p.Reading.Source, WhatWeCorrected = CorrectionText(p.Reading.Correction!, p.Place) })
			.OrderBy(l => l.Source.ExcelRow)
			.ToList();

		var counts = new ReviewCounts
		{
			Total = inputs.Readings.Count,
			Added = placed.Count(p => p.Place == RowPlace.Added),
			UpToDate = placed.Count(p => p.Place == RowPlace.UpToDate),
			Ready = placed.Count(p => p.Place == RowPlace.Ready),
			Review = review.Count,
			Parents = review.Select(l => l.Source.ParentName.Trimmed).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
			Corrected = corrected.Count,
			NotActive = notActive.Count,
			ForOurTeam = team.Count(t => t.ExcelRow is not null),
			DefaultGroupsCreated = defaultGroups,
			DefaultGroupsNotCreated = defaultsNotCreated
		};

		if (counts.Added + counts.UpToDate + counts.Ready + counts.Review + counts.NotActive + counts.ForOurTeam != counts.Total ||
			placed.Count != counts.Total)
		{
			throw new StopRunException(
				$"The counts do not add up: added {counts.Added} + up to date {counts.UpToDate} + ready {counts.Ready} + to review {counts.Review} " +
				$"+ not active {counts.NotActive} + for our team {counts.ForOurTeam} is not {counts.Total} rows. This is a bug in the tool; the workbook was not written.");
		}

		return new ReviewBook
		{
			Mode = inputs.Mode,
			RowsToReview = review
				.OrderBy(l => l.Source.ParentName.Trimmed, StringComparer.OrdinalIgnoreCase)
				.ThenBy(l => l.Source.SubNumber.IsEmpty)
				.ThenBy(l => RowParser.WholeId(l.Source.SubNumber) ?? int.MaxValue)
				.ThenBy(l => l.Source.SubNumber.Trimmed, StringComparer.OrdinalIgnoreCase)
				.ThenBy(l => l.Source.ExcelRow)
				.ToList(),
			Corrected = corrected,
			NotActive = notActive.OrderBy(l => l.Source.ExcelRow).ToList(),
			ForOurTeam = team.OrderBy(t => t.ExcelRow ?? int.MaxValue).ToList(),
			Counts = counts,
			CheckedOn = inputs.Today,
			DryRun = inputs.DryRun
		};
	}

	/// <summary>The parent, LOB and program of every key the procedure rejected as DuplicateGroupName.</summary>
	internal static IReadOnlyCollection<(ParentClientId Parent, LobId LobId, ChannelId ChannelId)> SiblingScopes(
		IReadOnlyList<LoadResultRow> results,
		ReferenceData reference)
	{
		var scopes = new HashSet<(ParentClientId, LobId, ChannelId)>();

		foreach (var result in results.Where(r => ProcedureVocabulary.IsRejectedFor(r, ProcedureVocabulary.DuplicateGroupName)))
		{
			if (reference.FindClient(result.Key.SubClientId.Value)?.ParentId is int parent && parent > 0)
			{
				scopes.Add((new ParentClientId(parent), result.Key.LobId, result.Key.ChannelId));
			}
		}

		return scopes;
	}

	/* ---- the procedure's answer --------------------------------------------------------------- */

	private abstract record KeyOutcome
	{
		internal sealed record Loaded : KeyOutcome;

		internal sealed record ForBusiness : KeyOutcome
		{
			public required ReviewMessage Message { get; init; }
		}

		internal sealed record ForTeam : KeyOutcome
		{
			public required string Text { get; init; }
		}
	}

	/// <summary>
	/// Loaded is loaded. Rejected for a list problem (a repeated group name, an invalid value) goes to the business;
	/// any other Rejected reason, and any other Outcome, goes to our team, with the raw Outcome / Reason when the tool
	/// has no text for it.
	/// </summary>
	private static KeyOutcome Interpret(
		GroupKey key,
		IReadOnlyList<GroupLoadRow> sentRows,
		IReadOnlyList<LoadResultRow> results,
		ReviewInputs inputs)
	{
		if (results.Count == 0)
		{
			return new KeyOutcome.ForTeam { Text = LoadMessages.NoResult };
		}

		if (results.Count > 1)
		{
			return new KeyOutcome.ForTeam { Text = LoadMessages.SeveralResults(results.Select(r => (r.Outcome, r.Reason))) };
		}

		var result = results[0];

		if (ProcedureVocabulary.IsOutcome(result, ProcedureVocabulary.Loaded))
		{
			return new KeyOutcome.Loaded();
		}

		var unexplained = new KeyOutcome.ForTeam { Text = LoadMessages.Unexplained(result.Outcome, result.Reason) };

		if (!ProcedureVocabulary.IsOutcome(result, ProcedureVocabulary.Rejected))
		{
			return unexplained;
		}

		var lob = inputs.Reference.LobName(key.LobId);
		var program = inputs.Reference.ProgramName(key.ChannelId);

		switch (result.Reason?.Trim())
		{
			case ProcedureVocabulary.DuplicateGroupName:
				var repeated = sentRows
					.GroupBy(r => r.GroupName.Trim(), StringComparer.OrdinalIgnoreCase)
					.FirstOrDefault(g => g.Count() > 1);

				if (repeated is not null)
				{
					return Business(LoadMessages.DuplicateWithinSubAccount(repeated.First().GroupName.Trim()));
				}

				return SiblingUsingName(key, sentRows, inputs) is { } other
					? Business(LoadMessages.DuplicateInSibling(other, lob, program))
					: unexplained;

			case ProcedureVocabulary.InvalidRow:
				return Business(LoadMessages.InvalidRow);

			case ProcedureVocabulary.MultipleOpenRows:
				return new KeyOutcome.ForTeam { Text = LoadMessages.MultipleOpenRows(key.SubClientId, lob, program) };

			case ProcedureVocabulary.EffectiveDateRequired:
				return new KeyOutcome.ForTeam { Text = LoadMessages.EffectiveDateRequired };

			case ProcedureVocabulary.EffectiveDateNotAfterCurrentCounts:
				return new KeyOutcome.ForTeam { Text = LoadMessages.EffectiveDateNotAfterCurrentCounts(inputs.Today, result.StartDate) };

			default:
				// NoOpenRow and DoesNotReconcile included: once the CRM holds the list total they are not a list problem.
				return unexplained;
		}
	}

	private static KeyOutcome Business(ReviewMessage message) => new KeyOutcome.ForBusiness { Message = message };

	/// <summary>
	/// Another sub-account of the same parent, LOB and program that uses one of the key's names: in the file
	/// first, then among the groups active today. The lowest number when there are several.
	/// </summary>
	private static SubClientId? SiblingUsingName(GroupKey key, IReadOnlyList<GroupLoadRow> sentRows, ReviewInputs inputs)
	{
		if (inputs.Reference.FindClient(key.SubClientId.Value)?.ParentId is not int parent || parent <= 0)
		{
			return null;
		}

		var names = sentRows.Select(r => r.GroupName.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);

		bool SameScope(SubClientId sub, LobId lob, ChannelId channel) =>
			sub != key.SubClientId && lob == key.LobId && channel == key.ChannelId;

		var inFile = inputs.Readings
			.OfType<LoadableRow>()
			.Where(r => SameScope(r.Group.Key.SubClientId, r.Group.Key.LobId, r.Group.Key.ChannelId))
			.Where(r => inputs.Reference.FindClient(r.Group.Key.SubClientId.Value)?.ParentId == parent)
			.Where(r => names.Contains(r.Group.GroupName.Trim()))
			.Select(r => r.Group.Key.SubClientId)
			.ToList();

		if (inFile.Count > 0)
		{
			return inFile.MinBy(s => s.Value);
		}

		var onRecord = inputs.SiblingGroups
			.Where(g => g.Parent.Value == parent && SameScope(g.Sub, g.LobId, g.ChannelId))
			.Where(g => names.Contains(g.GroupName.Trim()))
			.Select(g => g.Sub)
			.ToList();

		return onRecord.Count > 0 ? onRecord.MinBy(s => s.Value) : null;
	}

	private static string CorrectionText(ParentCorrection correction, RowPlace place)
	{
		var text = $"YH Client Parent # {correction.FileValue} corrected to {correction.Parent.Text} ({correction.ParentName}), " +
			$"the parent of sub-account {correction.Sub.Text} in our records.";

		return text + place switch
		{
			RowPlace.Added => " The group was added.",
			RowPlace.Ready => " The group is ready to be added.",
			RowPlace.Review => " The row still needs a change; see 'Rows to review'.",
			RowPlace.UpToDate => " The group was already in the system as it is, so nothing changed.",
			RowPlace.ForOurTeam => " Nothing else is needed from you for this row.",
			_ => throw new InvalidOperationException($"A corrected row cannot be {place}; this is a bug.")
		};
	}
}
