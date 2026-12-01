using System.Data;
using GroupLoader.Domain;
using GroupLoader.Reference;
using Microsoft.Data.SqlClient;

namespace GroupLoader.Data;

/// <summary>
/// Every read and the one write against yhcore. One open connection, an explicit command timeout on every
/// command, no retries. Every value is read through <see cref="ColumnReader"/>.
/// </summary>
internal sealed partial class YhcoreDatabase(SqlConnection connection, TimeSpan readTimeout, TimeSpan loadTimeout)
{
	/// <summary>The connection, for the other part of this class (primary-constructor parameters are visible only here).</summary>
	private SqlConnection Connection => connection;

	/// <summary>The load's own timeout: one call that may write many rows.</summary>
	private int LoadTimeoutSeconds => (int)loadTimeout.TotalSeconds;

	private int ReadTimeoutSeconds => (int)readTimeout.TotalSeconds;

	/* ---- catalogs ------------------------------------------------------------------------------ */

	internal async Task<IReadOnlyList<Lob>> ReadActiveLobsAsync(CancellationToken cancellationToken)
	{
		const string sql = """
			SELECT l.LOBID, l.LineOfBusiness
			FROM dbo.LOB AS l
			WHERE l.isActive = 1 AND l.DateDeactivated IS NULL;
			""";

		return await ReadAsync(
			sql: sql,
			source: "dbo.LOB",
			columns: ["LOBID", "LineOfBusiness"],
			map: c => new Lob { Id = new LobId(c.Int32("LOBID")), Name = c.Text("LineOfBusiness") },
			cancellationToken: cancellationToken);
	}

	internal async Task<IReadOnlyList<LobAlias>> ReadLobAliasesAsync(CancellationToken cancellationToken)
	{
		const string sql = """
			SELECT m.SourceLOBName, m.LOBID
			FROM dbo.LOB_Import_Map AS m
			WHERE m.IsActive = 1 AND m.SourceLOBName IS NOT NULL AND m.LOBID IS NOT NULL;
			""";

		return await ReadAsync(
			sql: sql,
			source: "dbo.LOB_Import_Map",
			columns: ["SourceLOBName", "LOBID"],
			map: c => new LobAlias { SourceName = c.Text("SourceLOBName"), LobId = new LobId(c.Int32("LOBID")) },
			cancellationToken: cancellationToken);
	}

	internal async Task<IReadOnlyList<Channel>> ReadActiveChannelsAsync(CancellationToken cancellationToken)
	{
		const string sql = """
			SELECT ch.ChannelId, ch.Channel
			FROM crm.Channels AS ch
			WHERE ch.DateDeactivated IS NULL;
			""";

		return await ReadAsync(
			sql: sql,
			source: "crm.Channels",
			columns: ["ChannelId", "Channel"],
			map: c => new Channel { Id = new ChannelId(c.Int32("ChannelId")), Code = c.Text("Channel") },
			cancellationToken: cancellationToken);
	}

	/// <summary>All of dbo.Clients: the parent-name suggestion compares against every parent organization.</summary>
	internal async Task<IReadOnlyList<Client>> ReadClientsAsync(CancellationToken cancellationToken)
	{
		const string sql = """
			SELECT c.ClientID, c.ClientName, c.ParentID, c.IsActive
			FROM dbo.Clients AS c;
			""";

		return await ReadAsync(
			sql: sql,
			source: "dbo.Clients",
			columns: ["ClientID", "ClientName", "ParentID", "IsActive"],
			map: c => new Client
			{
				ClientId = c.Int32("ClientID"),
				Name = c.NullableText("ClientName") ?? string.Empty,
				ParentId = c.NullableInt32("ParentID"),
				IsActive = c.IsOne("IsActive")
			},
			cancellationToken: cancellationToken);
	}

	/* ---- plumbing ------------------------------------------------------------------------------ */

	/// <summary>
	/// A command on the connection, enlisted in the open transaction when there is one: SqlClient refuses a
	/// command without it while a transaction is open, so every command goes through here.
	/// </summary>
	private SqlCommand Command(string sql, CommandType commandType = CommandType.Text)
	{
		var command = connection.CreateCommand();
		command.CommandText = sql;
		command.CommandType = commandType;
		command.CommandTimeout = ReadTimeoutSeconds;

		if (_transaction is not null)
		{
			command.Transaction = _transaction;
		}

		return command;
	}

	private async Task<IReadOnlyList<T>> ReadAsync<T>(
		string sql,
		string source,
		IReadOnlyList<string> columns,
		Func<ColumnReader, T> map,
		CancellationToken cancellationToken,
		Action<SqlParameterCollection>? parameters = null)
	{
		await using var command = Command(sql);
		parameters?.Invoke(command.Parameters);

		await using var reader = await command.ExecuteReaderAsync(cancellationToken);
		var columnReader = ColumnReader.Open(reader, source, columns);
		var rows = new List<T>();

		while (await reader.ReadAsync(cancellationToken))
		{
			rows.Add(map(columnReader));
		}

		return rows;
	}

	private static SqlParameter DateParameter(string name, DateOnly date) =>
		new(name, SqlDbType.Date) { Value = date.ToDateTime(TimeOnly.MinValue) };
}
