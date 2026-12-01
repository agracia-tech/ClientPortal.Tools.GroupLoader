using GroupLoader.Input;

namespace GroupLoader.Review;

/// <summary>Where a master-list row ended up. Every row lands in exactly one place.</summary>
internal enum RowPlace
{
	Added,
	UpToDate,

	/// <summary>Plan mode only: nothing wrong on the list; added once the CRM lives are approved and updated.</summary>
	Ready,

	Review,
	NotActive,
	ForOurTeam
}

/// <summary>A row on "Rows to review".</summary>
internal sealed record ReviewLine
{
	public required MasterListRow Source { get; init; }

	public required string Found { get; init; }

	public required string Need { get; init; }
}

/// <summary>A row on "Corrected by us".</summary>
internal sealed record CorrectedLine
{
	public required MasterListRow Source { get; init; }

	public required string WhatWeCorrected { get; init; }
}

/// <summary>A row on "Not active".</summary>
internal sealed record NotActiveLine
{
	public required MasterListRow Source { get; init; }

	public required string HowTreated { get; init; }
}

/// <summary>A line on "For our team". <see cref="ExcelRow"/> is null for a key the procedure answered that is not in the file.</summary>
internal sealed record TeamLine
{
	public required int? ExcelRow { get; init; }

	public required string SubNumber { get; init; }

	public required string Lob { get; init; }

	public required string Program { get; init; }

	public required string WhatHappened { get; init; }
}

/// <summary>Row counts. Added + UpToDate + Ready + Review + NotActive + ForOurTeam = Total; Corrected rows are inside those.</summary>
internal sealed record ReviewCounts
{
	public required int Total { get; init; }

	public required int Added { get; init; }

	public required int UpToDate { get; init; }

	/// <summary>Plan mode only.</summary>
	public required int Ready { get; init; }

	public required int Review { get; init; }

	/// <summary>Parent organizations (by Parent Name) across the rows to review.</summary>
	public required int Parents { get; init; }

	public required int Corrected { get; init; }

	public required int NotActive { get; init; }

	/// <summary>Master-list rows on "For our team" (lines for keys not in the file are not rows and are not counted).</summary>
	public required int ForOurTeam { get; init; }

	/// <summary>Keys not in the file the procedure answered DefaultCreated for.</summary>
	public required int DefaultGroupsCreated { get; init; }

	/// <summary>Keys not in the file the procedure answered DefaultNotCreated for.</summary>
	public required int DefaultGroupsNotCreated { get; init; }
}

/// <summary>--plan writes nothing to the database; --apply changes the approved CRM lives and loads the groups.</summary>
internal enum RunMode
{
	Plan,
	Apply
}

/// <summary>Everything the review workbook shows.</summary>
internal sealed record ReviewBook
{
	public required RunMode Mode { get; init; }

	public required IReadOnlyList<ReviewLine> RowsToReview { get; init; }

	public required IReadOnlyList<CorrectedLine> Corrected { get; init; }

	public required IReadOnlyList<NotActiveLine> NotActive { get; init; }

	public required IReadOnlyList<TeamLine> ForOurTeam { get; init; }

	public required ReviewCounts Counts { get; init; }

	public required DateOnly CheckedOn { get; init; }

	public required bool DryRun { get; init; }
}
