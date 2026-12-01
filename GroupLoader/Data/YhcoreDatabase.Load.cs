using System.Data;
using GroupLoader.Domain;
using GroupLoader.Loading;
using Microsoft.Data.SqlClient;
using Microsoft.Data.SqlClient.Server;

namespace GroupLoader.Data;

/// <summary>Who and where the connection is.</summary>
internal sealed record ServerIdentity
{
	public required string ServerName { get; init; }

	public required string DatabaseName { get; init; }

	public required string LoginName { get; init; }
}

/// <summary>A group active today under another sub-account of a parent, for the duplicate-name message.</summary>
internal sealed record SiblingGroup
{
	public required SubClientId Sub { get; init; }

	public required ParentClientId Parent { get; init; }

	public required LobId LobId { get; init; }

	public required ChannelId ChannelId { get; init; }

	public required string GroupName { get; init; }
}

internal sealed partial class YhcoreDatabase
{
	internal const string AllowedServer = "sql-yh-dev-eus-01";
	internal const string AllowedDatabase = "yhcore_latest";

	private const string ActiveToday = "{0}.DateActivated <= @Today AND ({0}.DateDeactivated IS NULL OR {0}.DateDeactivated > @Today)";

	/* ---- guard and shapes --------------------------------------------------------------------- */

	internal async Task<ServerIdentity> ReadIdentityAsync(CancellationToken cancellationToken)
	{
		const string sql = "SELECT @@SERVERNAME AS ServerName, DB_NAME() AS DatabaseName, SUSER_SNAME() AS LoginName;";

		var rows = await ReadAsync(
			sql: sql,
			source: "the server identity",
			columns: ["ServerName", "DatabaseName", "LoginName"],
			map: c => new ServerIdentity
			{
				ServerName = c.NullableText("ServerName") ?? string.Empty,
				DatabaseName = c.NullableText("DatabaseName") ?? string.Empty,
				LoginName = c.NullableText("LoginName") ?? string.Empty
			},
			cancellationToken: cancellationToken);

		return rows.Single();
	}

	/// <summary>Today, as yhcore counts it: dbo.GetEasternDate(), read once at start and used everywhere.</summary>
	internal async Task<DateOnly> ReadTodayAsync(CancellationToken cancellationToken)
	{
		var rows = await ReadAsync(
			sql: "SELECT dbo.GetEasternDate() AS Today;",
			source: "dbo.GetEasternDate()",
			columns: ["Today"],
			map: c => c.Date("Today"),
			cancellationToken: cancellationToken);

		return rows.Single();
	}

	/// <summary>Stops unless the connection is dev yhcore. Nothing has been written when this runs.</summary>
	internal static void Guard(ServerIdentity identity)
	{
		if (!string.Equals(identity.ServerName, AllowedServer, StringComparison.OrdinalIgnoreCase) ||
			!string.Equals(identity.DatabaseName, AllowedDatabase, StringComparison.OrdinalIgnoreCase))
		{
			throw new StopRunException(
				$"This tool runs only against {AllowedServer} / {AllowedDatabase}. The connection string points at " +
				$"'{identity.ServerName}' / '{identity.DatabaseName}'. Nothing was read or changed.");
		}

		if (identity.LoginName.Length == 0)
		{
			throw new StopRunException("SUSER_SNAME() returned nothing, so the load cannot say who loaded it.");
		}
	}

	/// <summary>Every table and column in <see cref="SchemaExpectations"/> exists, or the run stops with the real columns.</summary>
	internal async Task CheckSchemaAsync(CancellationToken cancellationToken)
	{
		var tables = SchemaExpectations.Tables.Keys.ToList();
		var sql = $"""
			SELECT OBJECT_SCHEMA_NAME(c.object_id) AS SchemaName, OBJECT_NAME(c.object_id) AS TableName, c.name AS ColumnName
			FROM sys.columns AS c
			WHERE c.object_id IN ({string.Join(", ", tables.Select((_, i) => $"OBJECT_ID(@Table{i})"))})
			ORDER BY c.object_id, c.column_id;
			""";

		var columns = await ReadAsync(
			sql: sql,
			source: "sys.columns",
			columns: ["SchemaName", "TableName", "ColumnName"],
			map: c => (Table: $"{c.Text("SchemaName")}.{c.Text("TableName")}", Column: c.Text("ColumnName")),
			cancellationToken: cancellationToken,
			parameters: p =>
			{
				for (var i = 0; i < tables.Count; i++)
				{
					p.Add(new SqlParameter($"@Table{i}", SqlDbType.NVarChar, 256) { Value = tables[i] });
				}
			});

		var actual = columns.ToLookup(c => c.Table, c => c.Column, StringComparer.OrdinalIgnoreCase);
		var problems = new List<string>();

		foreach (var (table, expected) in SchemaExpectations.Tables)
		{
			var real = actual[table].ToList();

			if (real.Count == 0)
			{
				problems.Add($"{table} was not found.");
				continue;
			}

			var missing = expected.Where(e => !real.Contains(e, StringComparer.OrdinalIgnoreCase)).ToList();

			if (missing.Count > 0)
			{
				problems.Add($"{table} has no column {string.Join(", ", missing)}. Its columns are: {string.Join(", ", real)}.");
			}
		}

		if (problems.Count > 0)
		{
			throw new StopRunException(
				"yhcore does not have the columns this tool reads (the names are in Data/SchemaExpectations.cs and the queries):" +
				Environment.NewLine + string.Join(Environment.NewLine, problems.Select(p => "  " + p)));
		}
	}

	internal async Task<IReadOnlyList<TableTypeColumn>> ReadTableTypeAsync(CancellationToken cancellationToken)
	{
		const string sql = """
			SELECT c.name AS ColumnName, ty.name AS TypeName, c.max_length AS MaxLength
			FROM sys.table_types AS tt
			JOIN sys.columns AS c ON c.object_id = tt.type_table_object_id
			JOIN sys.types AS ty ON ty.user_type_id = c.system_type_id
			WHERE tt.schema_id = SCHEMA_ID(N'crm') AND tt.name = N'ClientGroupLoadTableType'
			ORDER BY c.column_id;
			""";

		return await ReadAsync(
			sql: sql,
			source: "sys.columns of crm.ClientGroupLoadTableType",
			columns: ["ColumnName", "TypeName", "MaxLength"],
			map: c => new TableTypeColumn { Name = c.Text("ColumnName"), TypeName = c.Text("TypeName"), MaxLength = c.Int32("MaxLength") },
			cancellationToken: cancellationToken);
	}

	internal async Task<IReadOnlyList<ProcedureParameter>> ReadProcedureParametersAsync(CancellationToken cancellationToken)
	{
		const string sql = """
			SELECT p.name AS ParameterName, SCHEMA_NAME(ty.schema_id) AS TypeSchema, ty.name AS TypeName,
				ty.is_table_type AS IsTableType, p.max_length AS MaxLength
			FROM sys.parameters AS p
			JOIN sys.types AS ty ON ty.user_type_id = p.user_type_id
			WHERE p.object_id = OBJECT_ID(N'crm.usp_LoadClientGroups')
			ORDER BY p.parameter_id;
			""";

		return await ReadAsync(
			sql: sql,
			source: "sys.parameters of crm.usp_LoadClientGroups",
			columns: ["ParameterName", "TypeSchema", "TypeName", "IsTableType", "MaxLength"],
			map: c => new ProcedureParameter
			{
				Name = c.Text("ParameterName"),
				TypeSchema = c.Text("TypeSchema"),
				TypeName = c.Text("TypeName"),
				IsTableType = c.Boolean("IsTableType"),
				MaxLength = c.Int32("MaxLength")
			},
			cancellationToken: cancellationToken);
	}

	/* ---- what is on record -------------------------------------------------------------------- */

	/// <summary>crm.LifeCounts rows open today for the given sub-accounts.</summary>
	internal async Task<IReadOnlyList<LifeCountOnRecord>> ReadOpenLifeCountsAsync(
		IReadOnlyCollection<SubClientId> subs,
		DateOnly today,
		CancellationToken cancellationToken)
	{
		if (subs.Count == 0)
		{
			return [];
		}

		var table = new DataTable();
		table.Columns.Add("ClientID", typeof(int));

		foreach (var sub in subs)
		{
			table.Rows.Add(sub.Value);
		}

		await FillTempTableAsync(
			create: "CREATE TABLE #GroupLoaderSubs (ClientID int NOT NULL PRIMARY KEY);",
			tableName: "#GroupLoaderSubs",
			rows: table,
			cancellationToken: cancellationToken);

		var sql = $"""
			SELECT lc.LivesID, lc.ClientID, lc.LOBID, lc.ChannelId, lc.LifeCount, lc.DateActivated
			FROM crm.LifeCounts AS lc
			JOIN #GroupLoaderSubs AS s ON s.ClientID = lc.ClientID
			WHERE {string.Format(ActiveToday, "lc")};
			""";

		return await ReadAsync(
			sql: sql,
			source: "crm.LifeCounts",
			columns: ["LivesID", "ClientID", "LOBID", "ChannelId", "LifeCount", "DateActivated"],
			map: c => new LifeCountOnRecord
			{
				LivesId = c.Int32("LivesID"),
				Key = new GroupKey(
					SubClientId: new SubClientId(c.Int32("ClientID")),
					LobId: new LobId(c.Int32("LOBID")),
					ChannelId: new ChannelId(c.Int32("ChannelId"))),
				LifeCount = c.Int64("LifeCount"),
				DateActivated = c.Date("DateActivated")
			},
			cancellationToken: cancellationToken,
			parameters: p => p.Add(DateParameter("@Today", today)));
	}

	/// <summary>Groups active today for the given keys, each with its open count (null when none is open).</summary>
	internal async Task<IReadOnlyList<ActiveGroup>> ReadActiveGroupsAsync(
		IReadOnlyCollection<GroupKey> keys,
		DateOnly today,
		CancellationToken cancellationToken)
	{
		if (keys.Count == 0)
		{
			return [];
		}

		var table = new DataTable();
		table.Columns.Add("ClientID", typeof(int));
		table.Columns.Add("LOBID", typeof(int));
		table.Columns.Add("ChannelId", typeof(int));

		foreach (var key in keys)
		{
			table.Rows.Add(key.SubClientId.Value, key.LobId.Value, key.ChannelId.Value);
		}

		await FillTempTableAsync(
			create: "CREATE TABLE #GroupLoaderKeys (ClientID int NOT NULL, LOBID int NOT NULL, ChannelId int NOT NULL, PRIMARY KEY (ClientID, LOBID, ChannelId));",
			tableName: "#GroupLoaderKeys",
			rows: table,
			cancellationToken: cancellationToken);

		var sql = $"""
			SELECT g.ClientID, g.LOBID, g.ChannelId, g.GroupName, glc.LifeCount AS OpenCount
			FROM crm.ClientGroup AS g
			JOIN #GroupLoaderKeys AS k ON k.ClientID = g.ClientID AND k.LOBID = g.LOBID AND k.ChannelId = g.ChannelId
			LEFT JOIN crm.ClientGroupLifeCount AS glc
				ON glc.GroupID = g.GroupID AND {string.Format(ActiveToday, "glc")}
			WHERE {string.Format(ActiveToday, "g")};
			""";

		return await ReadAsync(
			sql: sql,
			source: "crm.ClientGroup",
			columns: ["ClientID", "LOBID", "ChannelId", "GroupName", "OpenCount"],
			map: c => new ActiveGroup
			{
				Key = new GroupKey(
					SubClientId: new SubClientId(c.Int32("ClientID")),
					LobId: new LobId(c.Int32("LOBID")),
					ChannelId: new ChannelId(c.Int32("ChannelId"))),
				GroupName = c.NullableText("GroupName") ?? string.Empty,
				OpenCount = c.NullableInt64("OpenCount")
			},
			cancellationToken: cancellationToken,
			parameters: p => p.Add(DateParameter("@Today", today)));
	}

	/// <summary>Groups active today under any sub-account of the given parents, in the given LOB and program.</summary>
	internal async Task<IReadOnlyList<SiblingGroup>> ReadSiblingGroupsAsync(
		IReadOnlyCollection<(ParentClientId Parent, LobId LobId, ChannelId ChannelId)> scopes,
		DateOnly today,
		CancellationToken cancellationToken)
	{
		if (scopes.Count == 0)
		{
			return [];
		}

		var table = new DataTable();
		table.Columns.Add("ParentID", typeof(int));
		table.Columns.Add("LOBID", typeof(int));
		table.Columns.Add("ChannelId", typeof(int));

		foreach (var scope in scopes)
		{
			table.Rows.Add(scope.Parent.Value, scope.LobId.Value, scope.ChannelId.Value);
		}

		await FillTempTableAsync(
			create: "CREATE TABLE #GroupLoaderSiblings (ParentID int NOT NULL, LOBID int NOT NULL, ChannelId int NOT NULL, PRIMARY KEY (ParentID, LOBID, ChannelId));",
			tableName: "#GroupLoaderSiblings",
			rows: table,
			cancellationToken: cancellationToken);

		var sql = $"""
			SELECT g.ClientID, c.ParentID, g.LOBID, g.ChannelId, g.GroupName
			FROM crm.ClientGroup AS g
			JOIN dbo.Clients AS c ON c.ClientID = g.ClientID
			JOIN #GroupLoaderSiblings AS s ON s.ParentID = c.ParentID AND s.LOBID = g.LOBID AND s.ChannelId = g.ChannelId
			WHERE {string.Format(ActiveToday, "g")};
			""";

		return await ReadAsync(
			sql: sql,
			source: "crm.ClientGroup",
			columns: ["ClientID", "ParentID", "LOBID", "ChannelId", "GroupName"],
			map: c => new SiblingGroup
			{
				Sub = new SubClientId(c.Int32("ClientID")),
				Parent = new ParentClientId(c.Int32("ParentID")),
				LobId = new LobId(c.Int32("LOBID")),
				ChannelId = new ChannelId(c.Int32("ChannelId")),
				GroupName = c.NullableText("GroupName") ?? string.Empty
			},
			cancellationToken: cancellationToken,
			parameters: p => p.Add(DateParameter("@Today", today)));
	}

	/* ---- the load ------------------------------------------------------------------------------ */

	/// <summary>
	/// The one call to crm.usp_LoadClientGroups. With <paramref name="dryRun"/> it runs inside a transaction that
	/// is rolled back after the result set is read, so nothing is saved.
	/// </summary>
	internal async Task<IReadOnlyList<LoadResultRow>> LoadAsync(
		IReadOnlyList<SqlDataRecord> rows,
		SqlParameter loadedBy,
		DateOnly? effectiveDate,
		bool dryRun,
		CancellationToken cancellationToken)
	{
		if (rows.Count == 0)
		{
			throw new InvalidOperationException("The load was called with no rows; SqlClient cannot send an empty table-valued parameter.");
		}

		var transaction = dryRun ? (SqlTransaction)await Connection.BeginTransactionAsync(cancellationToken) : null;

		try
		{
			await using var command = Command(ProcedureShape.ProcedureName, transaction, CommandType.StoredProcedure);
			command.CommandTimeout = LoadTimeoutSeconds;
			command.Parameters.Add(new SqlParameter("@Rows", SqlDbType.Structured) { TypeName = TableTypeShape.TypeName, Value = rows });
			command.Parameters.Add(loadedBy);
			command.Parameters.Add(new SqlParameter("@EffectiveDate", SqlDbType.Date)
			{
				Value = effectiveDate is { } date ? (object)date.ToDateTime(TimeOnly.MinValue) : DBNull.Value
			});

			IReadOnlyList<LoadResultRow> results;

			await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
			{
				results = await LoadResultReader.ReadAllAsync(reader, cancellationToken);

				// Drain any further result sets so an error the procedure raises after its result set surfaces here.
				while (await reader.NextResultAsync(cancellationToken))
				{
				}
			}

			if (transaction is not null)
			{
				// Not cancellable: a dry run must always roll back.
				await transaction.RollbackAsync(CancellationToken.None);
			}

			return results;
		}
		finally
		{
			if (transaction is not null)
			{
				await transaction.DisposeAsync();
			}
		}
	}

	/* ---- plumbing ------------------------------------------------------------------------------ */

	private async Task FillTempTableAsync(string create, string tableName, DataTable rows, CancellationToken cancellationToken)
	{
		await using (var command = Command($"IF OBJECT_ID(N'tempdb..{tableName}') IS NOT NULL DROP TABLE {tableName}; {create}"))
		{
			await command.ExecuteNonQueryAsync(cancellationToken);
		}

		using var bulkCopy = new SqlBulkCopy(Connection)
		{
			DestinationTableName = tableName,
			BulkCopyTimeout = ReadTimeoutSeconds
		};

		foreach (DataColumn column in rows.Columns)
		{
			bulkCopy.ColumnMappings.Add(column.ColumnName, column.ColumnName);
		}

		await bulkCopy.WriteToServerAsync(rows, cancellationToken);
	}
}
