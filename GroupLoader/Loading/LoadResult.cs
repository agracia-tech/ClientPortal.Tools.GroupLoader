using System.Data.Common;
using GroupLoader.Data;
using GroupLoader.Domain;

namespace GroupLoader.Loading;

/// <summary>One row of crm.usp_LoadClientGroups's result set: the outcome for one key.</summary>
internal sealed record LoadResultRow
{
	public required GroupKey Key { get; init; }

	public required string Outcome { get; init; }

	public required string? Reason { get; init; }

	public required string? Mode { get; init; }

	public required DateOnly? StartDate { get; init; }

	public required long? LivesId { get; init; }

	public required long? OnFileCount { get; init; }

	public required int? GroupsLoaded { get; init; }

	public required long? LoadedTotal { get; init; }
}

/// <summary>The procedure's result-set column names, in one place; a test pins them.</summary>
internal static class LoadResultColumns
{
	internal const string ClientId = "ClientID";
	internal const string LobId = "LOBID";
	internal const string ChannelId = "ChannelID";
	internal const string Outcome = "Outcome";
	internal const string Reason = "Reason";
	internal const string Mode = "Mode";
	internal const string StartDate = "StartDate";
	internal const string LivesId = "LivesID";
	internal const string OnFileCount = "OnFileCount";
	internal const string GroupsLoaded = "GroupsLoaded";
	internal const string LoadedTotal = "LoadedTotal";

	internal static IReadOnlyList<string> All { get; } =
		[ClientId, LobId, ChannelId, Outcome, Reason, Mode, StartDate, LivesId, OnFileCount, GroupsLoaded, LoadedTotal];
}

/// <summary>
/// Reads the result set by column name. A renamed or missing column stops with the real column names; it never
/// becomes 0 or null.
/// </summary>
internal static class LoadResultReader
{
	internal const string Source = "crm.usp_LoadClientGroups's result set";

	internal static async Task<IReadOnlyList<LoadResultRow>> ReadAllAsync(DbDataReader reader, CancellationToken cancellationToken)
	{
		var columns = ColumnReader.Open(reader, Source, LoadResultColumns.All);
		var rows = new List<LoadResultRow>();

		while (await reader.ReadAsync(cancellationToken))
		{
			rows.Add(new LoadResultRow
			{
				Key = new GroupKey(
					SubClientId: new SubClientId(columns.Int32(LoadResultColumns.ClientId)),
					LobId: new LobId(columns.Int32(LoadResultColumns.LobId)),
					ChannelId: new ChannelId(columns.Int32(LoadResultColumns.ChannelId))),
				Outcome = columns.NullableText(LoadResultColumns.Outcome) ?? string.Empty,
				Reason = columns.NullableText(LoadResultColumns.Reason),
				Mode = columns.NullableText(LoadResultColumns.Mode),
				StartDate = columns.NullableDate(LoadResultColumns.StartDate),
				LivesId = columns.NullableInt64(LoadResultColumns.LivesId),
				OnFileCount = columns.NullableInt64(LoadResultColumns.OnFileCount),
				GroupsLoaded = columns.NullableInt32(LoadResultColumns.GroupsLoaded),
				LoadedTotal = columns.NullableInt64(LoadResultColumns.LoadedTotal)
			});
		}

		return rows;
	}
}
