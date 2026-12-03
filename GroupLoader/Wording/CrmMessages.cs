using GroupLoader.Domain;
using GroupLoader.Loading;
using GroupLoader.Reference;

namespace GroupLoader.Wording;

/// <summary>
/// "For our team" texts about the CRM: why a key is held back, and what happened when a change was applied.
/// Not shown on "Rows to review".
/// </summary>
internal static class CrmMessages
{
	internal static string HeldBack(CrmKeyPlan plan, ReferenceData reference, OnRecord onRecord, DateOnly today)
	{
		var sub = plan.Key.SubClientId.Text;
		var scope = $"{reference.LobName(plan.Key.LobId)} / {reference.ProgramName(plan.Key.ChannelId)}";

		return plan.HeldBack switch
		{
			HeldBackReason.MultipleOpenRows =>
				$"We have more than one open life count for sub-account {sub} in {scope}, so we cannot tell which one to change. The extra one must be closed first.",
			HeldBackReason.RowStartsToday =>
				$"The open life count for sub-account {sub} in {scope} starts on {Counts.IsoDate(plan.OpenRow?.DateActivated ?? today)}, today or later, " +
				"so closing it today would leave a period of zero days. Run --plan again on a later day.",
			HeldBackReason.SubAccountInactive =>
				$"Sub-account {sub} is not active in our records, so the CRM will not take new lives for it.",
			HeldBackReason.OtherProgramOnSubAccount =>
				$"Sub-account {sub} already has lives under {OtherPrograms(plan, reference, onRecord)} in the CRM, and a sub-account can have only one program, so {scope} cannot be changed.",
			HeldBackReason.BothProgramsOnNewSubAccount =>
				$"The list gives sub-account {sub} lives under both Medical and Pharmacy, and it has none in the CRM yet; a sub-account can have only one program.",
			_ => throw new InvalidOperationException($"Key {sub} is not held back; this is a bug.")
		};
	}

	internal static string NotApproved =>
		"Not on the approved file (the line was removed), so the CRM was not changed and the groups were not added.";

	internal static string ChangedAfterApproval => "The CRM or the list changed after approval; run --plan again.";

	/// <summary>Not in the agreed list: an approved line that names no key needing a change today.</summary>
	internal static string UnmatchedApprovedLine(int approvedRow) =>
		$"Line {approvedRow.ToString(System.Globalization.CultureInfo.InvariantCulture)} of the approved file matches no line to update today. {ChangedAfterApproval}";

	internal static string Refused(string serverMessage) => $"The CRM refused the change: {serverMessage}";

	internal static string CheckFailed(long listTotal) =>
		$"After the change, the CRM does not show exactly one open life count of {Counts.Number(listTotal)} for this sub-account, LOB and program.";

	/// <summary>Step 2 (keys with no group ever): the one load call failed. Any CRM change of step 1 stays.</summary>
	internal static string LoadFailed(string serverMessage, bool crmChanged) => crmChanged
		? $"The load failed ({serverMessage}). The groups were not added; the lives in the CRM were updated and stay as updated."
		: $"The load failed ({serverMessage}). The groups were not added and nothing changed for this sub-account.";

	/// <summary>Step 3 (keys with groups): the load for this key failed; the key's transaction was rolled back.</summary>
	internal static string LoadFailedUndone(string serverMessage, bool crmChanged) => crmChanged
		? $"The load failed ({serverMessage}); its CRM change was undone, so nothing changed for it."
		: $"The load failed ({serverMessage}); nothing changed for it.";

	/// <summary>Step 3: the load did not answer Loaded for this key; the key's transaction was rolled back.</summary>
	internal static string LoadRefusedUndone(string answer, bool crmChanged) => crmChanged
		? $"The load refused this sub-account's groups ({answer}); its CRM change was undone, so nothing changed for it."
		: $"The load refused this sub-account's groups ({answer}); nothing changed for it.";

	/// <summary>Step 3: a key with groups and an approved change, none of whose rows can be sent.</summary>
	internal static string NothingToSend =>
		"No row of this sub-account, LOB and program can be sent (each row with 0 lives also has another problem on the list), " +
		"so its CRM change was not made.";

	internal static string DryRunInterrupted =>
		"Not tried: a CRM procedure rolled back the whole dry run at an earlier line, so the dry run stopped there.";

	private static string OtherPrograms(CrmKeyPlan plan, ReferenceData reference, OnRecord onRecord) =>
		ReferenceData.JoinWithOr(onRecord.ForSub(plan.Key.SubClientId)
			.Where(r => r.Key.ChannelId != plan.Key.ChannelId)
			.Select(r => reference.ProgramName(r.Key.ChannelId))
			.Distinct()
			.ToList());
}
