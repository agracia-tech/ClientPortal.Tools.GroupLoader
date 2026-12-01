using GroupLoader.Domain;
using GroupLoader.Loading;
using GroupLoader.Parsing;
using GroupLoader.Reference;
using GroupLoader.Review;
using GroupLoader.Wording;

namespace GroupLoader.Approval;

/// <summary>Which keys the business approved, against the plan recomputed at --apply time.</summary>
internal sealed record ApprovalMatch
{
	/// <summary>Keys whose line is still in the approved file with exactly the recomputed numbers.</summary>
	public required IReadOnlySet<GroupKey> Approved { get; init; }

	/// <summary>Keys not applied: removed from the file, or changed since the approval.</summary>
	public required IReadOnlyDictionary<GroupKey, string> NotApplied { get; init; }

	/// <summary>Approved lines that match no key needing approval today.</summary>
	public required IReadOnlyList<TeamLine> Unmatched { get; init; }
}

/// <summary>
/// A line is applied only when its Sub #, LOB, YH Program, "Lives in the CRM today" and "Lives on the master list"
/// equal the recomputed plan for that key; otherwise the key is not touched. A key with no line was not approved.
/// </summary>
internal static class ApprovalMatcher
{
	internal static ApprovalMatch Match(
		IReadOnlyDictionary<GroupKey, CrmKeyPlan> plan,
		IReadOnlyList<ApprovedLine> lines,
		ReferenceData reference)
	{
		var pending = plan.Values.Where(p => p.NeedsApproval).ToDictionary(p => p.Key);
		var matched = new HashSet<GroupKey>();
		var changed = new HashSet<GroupKey>();
		var unmatched = new List<TeamLine>();

		foreach (var line in lines)
		{
			if (KeyOf(line, reference) is not GroupKey key || !pending.TryGetValue(key, out var keyPlan))
			{
				unmatched.Add(new TeamLine
				{
					ExcelRow = null,
					SubNumber = line.SubNumber.Text,
					Lob = line.Lob.Text,
					Program = line.Program.Text,
					WhatHappened = CrmMessages.UnmatchedApprovedLine(line.ExcelRow)
				});
				continue;
			}

			if (SameNumbers(line, keyPlan))
			{
				matched.Add(key);
			}
			else
			{
				changed.Add(key);
			}
		}

		var notApplied = new Dictionary<GroupKey, string>();

		foreach (var key in pending.Keys)
		{
			if (changed.Contains(key))
			{
				notApplied[key] = CrmMessages.ChangedAfterApproval;
			}
			else if (!matched.Contains(key))
			{
				notApplied[key] = CrmMessages.NotApproved;
			}
		}

		return new ApprovalMatch
		{
			Approved = matched.Where(k => !changed.Contains(k)).ToHashSet(),
			NotApplied = notApplied,
			Unmatched = unmatched
		};
	}

	/// <summary>The key a line names: its Sub # as a number, its LOB and its program resolved like the master list's.</summary>
	private static GroupKey? KeyOf(ApprovedLine line, ReferenceData reference)
	{
		if (RowParser.WholeId(line.SubNumber) is not int sub ||
			reference.FindLob(line.Lob.Text) is not { } lob ||
			reference.FindProgram(line.Program.Text) is not { } program)
		{
			return null;
		}

		return new GroupKey(new SubClientId(sub), lob.Id, program.Id);
	}

	/// <summary>"Lives in the CRM today" blank stands for a key with no open row (a New line).</summary>
	private static bool SameNumbers(ApprovedLine line, CrmKeyPlan plan)
	{
		var crmMatches = line.CrmToday.IsEmpty
			? plan.CrmToday is null
			: RowParser.WholeLives(line.CrmToday) is int crm && plan.CrmToday == crm;

		return crmMatches && RowParser.WholeLives(line.ListTotal) is int list && plan.ListTotal == list;
	}
}
