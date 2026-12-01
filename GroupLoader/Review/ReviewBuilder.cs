using GroupLoader.Data;
using GroupLoader.Domain;
using GroupLoader.Loading;
using GroupLoader.Parsing;
using GroupLoader.Reference;
using GroupLoader.Wording;

namespace GroupLoader.Review;

/// <summary>Everything the review is built from. No database: the reads happened before.</summary>
internal sealed record ReviewInputs
{
	public required IReadOnlyList<RowReading> Readings { get; init; }

	public required ReferenceData Reference { get; init; }

	public required OnRecord OnRecord { get; init; }

	public required LoadPlan Plan { get; init; }

	/// <summary>The procedure's result set; empty when nothing was sent.</summary>
	public required IReadOnlyList<LoadResultRow> Results { get; init; }

	/// <summary>Groups under other sub-accounts of the same parents, for the duplicate-name message.</summary>
	public required IReadOnlyList<SiblingGroup> SiblingGroups { get; init; }

	public required DateOnly? EffectiveDate { get; init; }

	public required DateOnly Today { get; init; }

	public required bool DryRun { get; init; }
}

/// <summary>Places every master-list row in exactly one tab and words what the business needs to do.</summary>
internal static class ReviewBuilder
{
	internal const string NotActiveMarkedNa = "Marked NA with 0 lives: treated as not active. No group was created and nothing is needed.";
	internal const string NotActiveTurnedOff = "0 lives: treated as turned off. No group was created and nothing is needed.";

	internal static ReviewBook Build(ReviewInputs inputs)
	{
		var reference = inputs.Reference;
		var readingsByKey = inputs.Readings.Where(r => r.Key.HasValue).ToLookup(r => r.Key.GetValueOrDefault());
		var resultsByKey = inputs.Results.ToLookup(r => r.Key);
		var sentByKey = inputs.Plan.RowsToSend.ToLookup(r => r.Key);
		var keysWithProblems = LoadPlan.KeysWithProblems(inputs.Readings);
		var outcomes = new Dictionary<GroupKey, KeyOutcome>();

		var review = new List<ReviewLine>();
		var notActive = new List<NotActiveLine>();
		var team = new List<TeamLine>();
		var placed = new List<(RowReading Reading, RowPlace Place)>();

		foreach (var reading in inputs.Readings)
		{
			switch (reading)
			{
				case TurnedOffRow off when TurnedOffMessage(off, readingsByKey, inputs.OnRecord, reference) is { } message:
					review.Add(Line(reading, message.Found, message.Need, inputs));
					placed.Add((reading, RowPlace.Review));
					break;

				case TurnedOffRow off:
					notActive.Add(new NotActiveLine { Source = off.Source, HowTreated = off.MarkedNa ? NotActiveMarkedNa : NotActiveTurnedOff });
					placed.Add((reading, RowPlace.NotActive));
					break;

				case ProblemRow problem:
					var (found, need) = RowProblem.Combine(problem.Problems);
					review.Add(Line(reading, found, need, inputs));
					placed.Add((reading, RowPlace.Review));
					break;

				case LoadableRow held when keysWithProblems.TryGetValue(held.Group.Key, out var problemRow):
					var heldBack = LoadMessages.KeyHeldBack(problemRow);
					review.Add(Line(reading, heldBack.Found, heldBack.Need, inputs));
					placed.Add((reading, RowPlace.Review));
					break;

				case LoadableRow loadable when inputs.Plan.UpToDateKeys.Contains(loadable.Group.Key):
					placed.Add((reading, RowPlace.UpToDate));
					break;

				case LoadableRow loadable:
					var key = loadable.Group.Key;

					if (!outcomes.TryGetValue(key, out var outcome))
					{
						outcome = Interpret(key, sentByKey[key].ToList(), resultsByKey[key].ToList(), inputs);
						outcomes[key] = outcome;
					}

					switch (outcome)
					{
						case KeyOutcome.Loaded:
							placed.Add((reading, RowPlace.Added));
							break;
						case KeyOutcome.ForBusiness business:
							review.Add(Line(reading, business.Message.Found, business.Message.Need, inputs));
							placed.Add((reading, RowPlace.Review));
							break;
						case KeyOutcome.ForTeam forTeam:
							team.Add(new TeamLine
							{
								ExcelRow = reading.Source.ExcelRow,
								SubNumber = reading.Source.SubNumber.Text,
								Lob = reading.Source.Lob.Text,
								Program = reading.Source.Program.Text,
								WhatHappened = forTeam.Text
							});
							placed.Add((reading, RowPlace.ForOurTeam));
							break;
						default:
							throw new InvalidOperationException($"Row {reading.Source.ExcelRow} has no outcome; this is a bug.");
					}

					break;

				default:
					throw new InvalidOperationException($"Row {reading.Source.ExcelRow} is a {reading.GetType().Name}, which the review does not place; this is a bug.");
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

				var outcome = Interpret(answered.Key, [], [result], inputs);
				team.Add(new TeamLine
				{
					ExcelRow = null,
					SubNumber = answered.Key.SubClientId.Text,
					Lob = reference.LobName(answered.Key.LobId),
					Program = reference.ProgramName(answered.Key.ChannelId),
					WhatHappened = outcome is KeyOutcome.ForTeam forTeam ? forTeam.Text : LoadMessages.Unexplained(result.Outcome, result.Reason)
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
			Review = review.Count,
			Parents = review.Select(l => l.Source.ParentName.Trimmed).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
			Corrected = corrected.Count,
			NotActive = notActive.Count,
			ForOurTeam = team.Count(t => t.ExcelRow is not null),
			DefaultGroupsCreated = defaultGroups,
			DefaultGroupsNotCreated = defaultsNotCreated
		};

		if (counts.Added + counts.UpToDate + counts.Review + counts.NotActive + counts.ForOurTeam != counts.Total || placed.Count != counts.Total)
		{
			throw new StopRunException(
				$"The counts do not add up: added {counts.Added} + up to date {counts.UpToDate} + to review {counts.Review} + not active {counts.NotActive} " +
				$"+ for our team {counts.ForOurTeam} is not {counts.Total} rows. This is a bug in the tool; the workbook was not written.");
		}

		return new ReviewBook
		{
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

	/// <summary>The parent, LOB and program of every key the procedure answered DuplicateGroupName for.</summary>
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

	/* ---- turned off --------------------------------------------------------------------------- */

	/// <summary>
	/// The question for a turned-off row whose key is all 0 lives while lives are still open on record; null when
	/// the row is simply not active. A row with another problem is only ever not active.
	/// </summary>
	private static ReviewMessage? TurnedOffMessage(
		TurnedOffRow row,
		ILookup<GroupKey, RowReading> readingsByKey,
		OnRecord onRecord,
		ReferenceData reference)
	{
		if (row.HasOtherProblems || row.Key is not GroupKey key)
		{
			return null;
		}

		var keyRows = readingsByKey[key].ToList();

		if (!keyRows.All(r => r is TurnedOffRow) || onRecord.ForKey(key) is not long onFile || onFile <= 0)
		{
			return null;
		}

		var lob = reference.LobName(key.LobId);
		var program = reference.ProgramName(key.ChannelId);
		var asked = keyRows.Count(r => r is TurnedOffRow { HasOtherProblems: false });

		return asked == 1
			? LoadMessages.TurnedOffOne(onFile, lob, program)
			: LoadMessages.TurnedOffSeveral(onFile, lob, program);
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

		var lob = inputs.Reference.LobName(key.LobId);
		var program = inputs.Reference.ProgramName(key.ChannelId);
		var unexplained = new KeyOutcome.ForTeam { Text = LoadMessages.Unexplained(result.Outcome, result.Reason) };

		if (!ProcedureVocabulary.IsOutcome(result, ProcedureVocabulary.Rejected))
		{
			return unexplained;
		}

		switch (result.Reason?.Trim())
		{
			case ProcedureVocabulary.NoOpenRow:
				return Business(inputs.OnRecord.HasAny(key.SubClientId)
					? LoadMessages.NoOpenRowElsewhere(key.SubClientId, lob, program)
					: LoadMessages.NoOpenRowAnywhere(key.SubClientId));

			case ProcedureVocabulary.DoesNotReconcile when sentRows.Count > 0:
				var onFile = result.OnFileCount ?? inputs.OnRecord.ForKey(key) ?? 0;
				return Business(sentRows.Count == 1
					? LoadMessages.DoesNotReconcileOne(sentRows[0].LifeCount, onFile, lob, program)
					: LoadMessages.DoesNotReconcileSeveral(sentRows.Sum(r => (long)r.LifeCount), onFile, lob, program));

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
				return new KeyOutcome.ForTeam { Text = LoadMessages.EffectiveDateNotAfterCurrentCounts(inputs.EffectiveDate, result.StartDate) };

			default:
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

	/* ---- lines -------------------------------------------------------------------------------- */

	private static ReviewLine Line(RowReading reading, string found, string need, ReviewInputs inputs) => new()
	{
		Source = reading.Source,
		Found = found,
		Need = need,
		OnRecord = reading.SubAccount is { } sub ? inputs.OnRecord.Describe(sub, inputs.Reference) : string.Empty
	};

	private static string CorrectionText(ParentCorrection correction, RowPlace place)
	{
		var text = $"YH Client Parent # {correction.FileValue} corrected to {correction.Parent.Text} ({correction.ParentName}), " +
			$"the parent of sub-account {correction.Sub.Text} in our records.";

		return text + place switch
		{
			RowPlace.Added => " The group was added.",
			RowPlace.Review => " The row still needs a change; see 'Rows to review'.",
			RowPlace.UpToDate => " The group was already in the system as it is, so nothing changed.",
			RowPlace.ForOurTeam => " Nothing else is needed from you for this row.",
			_ => throw new InvalidOperationException($"A corrected row cannot be {place}; this is a bug.")
		};
	}
}
