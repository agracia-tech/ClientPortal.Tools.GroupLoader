using System.Data.Common;
using GroupLoader.Data;
using GroupLoader.Domain;

namespace GroupLoader.Loading;

/// <summary>A parameter a procedure must have: name, system type and, for text, its length in characters.</summary>
internal sealed record ExpectedParameter
{
	public required string Name { get; init; }

	public required string TypeName { get; init; }

	public int? Characters { get; init; }

	public override string ToString() => Characters is int length ? $"{Name} {TypeName}({length})" : $"{Name} {TypeName}";
}

/// <summary>
/// The two CRM procedures, as they are in dev yhcore. Their parameters are checked at start; a difference stops
/// the run with the real shape before anything is written.
/// </summary>
internal static class CrmProcedures
{
	internal const string Deactivate = "crm.usp_LifeCounts_Deactivate";
	internal const string Insert = "crm.usp_LifeCounts_Insert";

	/// <summary>@User is NVARCHAR(50) on both procedures.</summary>
	internal const int UserMaxLength = 50;

	internal static IReadOnlyList<ExpectedParameter> DeactivateParameters { get; } =
	[
		new() { Name = "@LivesID", TypeName = "int" },
		new() { Name = "@DeactivatedAt", TypeName = "datetime" },
		new() { Name = "@User", TypeName = "nvarchar", Characters = UserMaxLength }
	];

	internal static IReadOnlyList<ExpectedParameter> InsertParameters { get; } =
	[
		new() { Name = "@ClientID", TypeName = "int" },
		new() { Name = "@AggID", TypeName = "int" },
		new() { Name = "@LOBID", TypeName = "int" },
		new() { Name = "@ChannelID", TypeName = "int" },
		new() { Name = "@LifeCount", TypeName = "int" },
		new() { Name = "@DateActivated", TypeName = "datetime" },
		new() { Name = "@DateDeactivated", TypeName = "datetime" },
		new() { Name = "@User", TypeName = "nvarchar", Characters = UserMaxLength }
	];

	/// <summary>Stops unless the procedure has exactly these parameters, with these types.</summary>
	internal static void Check(string procedure, IReadOnlyList<ExpectedParameter> expected, IReadOnlyList<ProcedureParameter> actual)
	{
		var matches = actual.Count == expected.Count && expected.All(e => actual.Any(a =>
			string.Equals(a.Name, e.Name, StringComparison.OrdinalIgnoreCase) &&
			!a.IsTableType &&
			string.Equals(a.TypeName, e.TypeName, StringComparison.OrdinalIgnoreCase) &&
			(e.Characters is null || TableTypeColumn.TextLength(a.TypeName, a.MaxLength) == e.Characters)));

		if (!matches)
		{
			throw new StopRunException(
				$"{procedure} does not have the parameters the tool sends. Expected: {string.Join(", ", expected)}. " +
				$"It has: {(actual.Count == 0 ? "no parameters (the procedure was not found)" : string.Join(", ", actual))}.");
		}
	}

	/// <summary>'group-loader:' + the login, for @User; the run stops before any write when it is longer than 50.</summary>
	internal static string User(string login)
	{
		var user = $"group-loader:{login}";

		return user.Length <= UserMaxLength
			? user
			: throw new StopRunException(
				$"@User for the CRM procedures would be '{user}' ({user.Length} characters), longer than their NVARCHAR({UserMaxLength}). Nothing was changed.");
	}
}

/// <summary>The row crm.usp_LifeCounts_Deactivate returns.</summary>
internal sealed record DeactivateResultRow
{
	public required int LivesId { get; init; }

	public required GroupKey Key { get; init; }

	public required long LifeCount { get; init; }

	public required DateOnly? DateActivated { get; init; }

	public required DateOnly? DateDeactivated { get; init; }

	public required bool IsActive { get; init; }
}

/// <summary>The CRM procedures' result-set column names, in one place; a test pins them.</summary>
internal static class CrmResultColumns
{
	internal static IReadOnlyList<string> Deactivate { get; } =
		["LivesId", "ClientId", "LobId", "ChannelId", "LifeCount", "DateActivated", "DateDeactivated", "IsActive"];

	internal static IReadOnlyList<string> Insert { get; } = ["LivesID"];
}

/// <summary>Reads the CRM procedures' result sets by column name; a renamed column fails loudly.</summary>
internal static class CrmResultReader
{
	internal static async Task<IReadOnlyList<DeactivateResultRow>> ReadDeactivateAsync(DbDataReader reader, CancellationToken cancellationToken)
	{
		var c = ColumnReader.Open(reader, $"{CrmProcedures.Deactivate}'s result set", CrmResultColumns.Deactivate);
		var rows = new List<DeactivateResultRow>();

		while (await reader.ReadAsync(cancellationToken))
		{
			rows.Add(new DeactivateResultRow
			{
				LivesId = c.Int32("LivesId"),
				Key = new GroupKey(
					SubClientId: new SubClientId(c.Int32("ClientId")),
					LobId: new LobId(c.Int32("LobId")),
					ChannelId: new ChannelId(c.Int32("ChannelId"))),
				LifeCount = c.Int64("LifeCount"),
				DateActivated = c.NullableDate("DateActivated"),
				DateDeactivated = c.NullableDate("DateDeactivated"),
				IsActive = c.IsOne("IsActive")
			});
		}

		return rows;
	}

	internal static async Task<IReadOnlyList<int>> ReadInsertAsync(DbDataReader reader, CancellationToken cancellationToken)
	{
		var c = ColumnReader.Open(reader, $"{CrmProcedures.Insert}'s result set", CrmResultColumns.Insert);
		var rows = new List<int>();

		while (await reader.ReadAsync(cancellationToken))
		{
			rows.Add(c.Int32("LivesID"));
		}

		return rows;
	}
}
