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
	/// <summary>The open transaction, if any; every command and bulk copy enlists in it.</summary>
	private SqlTransaction? _transaction;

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

	internal const string SingleChannelSetting = "LifeCounts.EnforceSingleChannelPerClient";

	/// <summary>
	/// The single-channel rule as crm.usp_LifeCounts_Insert reads it: dbo.fn_GetConfigBool(...) returns BIT; true only
	/// when it is 1. Stops the run, before any write, when the function does not exist.
	/// </summary>
	internal async Task<bool> ReadEnforceSingleChannelAsync(CancellationToken cancellationToken)
	{
		// Checked first, in its own batch: a batch that calls a missing function fails without saying which one.
		var exists = await ReadAsync(
			sql: "SELECT CAST(CASE WHEN OBJECT_ID(N'dbo.fn_GetConfigBool') IS NULL THEN 0 ELSE 1 END AS bit) AS FunctionExists;",
			source: "OBJECT_ID(N'dbo.fn_GetConfigBool')",
			columns: ["FunctionExists"],
			map: c => c.Boolean("FunctionExists"),
			cancellationToken: cancellationToken);

		if (!exists.Single())
		{
			throw new StopRunException(
				$"dbo.fn_GetConfigBool does not exist in this database, so the tool cannot read the {SingleChannelSetting} setting that " +
				"crm.usp_LifeCounts_Insert follows. Nothing was changed.");
		}

		var values = await ReadAsync(
			sql: "SELECT dbo.fn_GetConfigBool(@Setting) AS Enforce;",
			source: $"dbo.fn_GetConfigBool('{SingleChannelSetting}')",
			columns: ["Enforce"],
			map: c => c.IsOne("Enforce"),
			cancellationToken: cancellationToken,
			parameters: p => p.Add(new SqlParameter("@Setting", SqlDbType.NVarChar, 256) { Value = SingleChannelSetting }));

		return values.Single();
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

	internal async Task<IReadOnlyList<ProcedureParameter>> ReadProcedureParametersAsync(string procedure, CancellationToken cancellationToken)
	{
		const string sql = """
			SELECT p.name AS ParameterName, SCHEMA_NAME(ty.schema_id) AS TypeSchema, ty.name AS TypeName,
				ty.is_table_type AS IsTableType, p.max_length AS MaxLength
			FROM sys.parameters AS p
			JOIN sys.types AS ty ON ty.user_type_id = p.user_type_id
			WHERE p.object_id = OBJECT_ID(@Procedure)
			ORDER BY p.parameter_id;
			""";

		return await ReadAsync(
			sql: sql,
			source: $"sys.parameters of {procedure}",
			columns: ["ParameterName", "TypeSchema", "TypeName", "IsTableType", "MaxLength"],
			map: c => new ProcedureParameter
			{
				Name = c.Text("ParameterName"),
				TypeSchema = c.Text("TypeSchema"),
				TypeName = c.Text("TypeName"),
				IsTableType = c.Boolean("IsTableType"),
				MaxLength = c.Int32("MaxLength")
			},
			cancellationToken: cancellationToken,
			parameters: p => p.Add(new SqlParameter("@Procedure", SqlDbType.NVarChar, 256) { Value = procedure }));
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
			columns: LifeCountColumns,
			map: MapLifeCount,
			cancellationToken: cancellationToken,
			parameters: p => p.Add(DateParameter("@Today", today)));
	}

	/// <summary>The key's crm.LifeCounts rows open today: the check after a CRM change.</summary>
	internal async Task<IReadOnlyList<LifeCountOnRecord>> ReadOpenLifeCountsForKeyAsync(GroupKey key, DateOnly today, CancellationToken cancellationToken)
	{
		var sql = $"""
			SELECT lc.LivesID, lc.ClientID, lc.LOBID, lc.ChannelId, lc.LifeCount, lc.DateActivated
			FROM crm.LifeCounts AS lc
			WHERE lc.ClientID = @ClientID AND lc.LOBID = @LOBID AND lc.ChannelId = @ChannelId AND {string.Format(ActiveToday, "lc")};
			""";

		return await ReadAsync(
			sql: sql,
			source: "crm.LifeCounts",
			columns: LifeCountColumns,
			map: MapLifeCount,
			cancellationToken: cancellationToken,
			parameters: p =>
			{
				p.Add(new SqlParameter("@ClientID", SqlDbType.Int) { Value = key.SubClientId.Value });
				p.Add(new SqlParameter("@LOBID", SqlDbType.Int) { Value = key.LobId.Value });
				p.Add(new SqlParameter("@ChannelId", SqlDbType.Int) { Value = key.ChannelId.Value });
				p.Add(DateParameter("@Today", today));
			});
	}

	private static readonly string[] LifeCountColumns = ["LivesID", "ClientID", "LOBID", "ChannelId", "LifeCount", "DateActivated"];

	private static LifeCountOnRecord MapLifeCount(ColumnReader c) => new()
	{
		LivesId = c.Int32("LivesID"),
		Key = new GroupKey(
			SubClientId: new SubClientId(c.Int32("ClientID")),
			LobId: new LobId(c.Int32("LOBID")),
			ChannelId: new ChannelId(c.Int32("ChannelId"))),
		LifeCount = c.Int64("LifeCount"),
		DateActivated = c.Date("DateActivated")
	};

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

	/// <summary>
	/// The keys with ANY crm.ClientGroup row, whatever its dates (the default group included): the procedure's own
	/// test for a Corrective load. A key not returned has never had a group (an Initial load).
	/// </summary>
	internal async Task<IReadOnlySet<GroupKey>> ReadKeysEverGroupedAsync(IReadOnlyCollection<GroupKey> keys, CancellationToken cancellationToken)
	{
		if (keys.Count == 0)
		{
			return new HashSet<GroupKey>();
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
			create: "CREATE TABLE #GroupLoaderEverGrouped (ClientID int NOT NULL, LOBID int NOT NULL, ChannelId int NOT NULL, PRIMARY KEY (ClientID, LOBID, ChannelId));",
			tableName: "#GroupLoaderEverGrouped",
			rows: table,
			cancellationToken: cancellationToken);

		const string sql = """
			SELECT DISTINCT g.ClientID, g.LOBID, g.ChannelId
			FROM crm.ClientGroup AS g
			JOIN #GroupLoaderEverGrouped AS k ON k.ClientID = g.ClientID AND k.LOBID = g.LOBID AND k.ChannelId = g.ChannelId;
			""";

		var rows = await ReadAsync(
			sql: sql,
			source: "crm.ClientGroup",
			columns: ["ClientID", "LOBID", "ChannelId"],
			map: c => new GroupKey(
				SubClientId: new SubClientId(c.Int32("ClientID")),
				LobId: new LobId(c.Int32("LOBID")),
				ChannelId: new ChannelId(c.Int32("ChannelId"))),
			cancellationToken: cancellationToken);

		return rows.ToHashSet();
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
	/// The one call to crm.usp_LoadClientGroups, inside the open transaction when there is one (a dry run's outer
	/// transaction).
	/// </summary>
	internal async Task<IReadOnlyList<LoadResultRow>> LoadAsync(
		IReadOnlyList<SqlDataRecord> rows,
		SqlParameter loadedBy,
		DateOnly effectiveDate,
		CancellationToken cancellationToken)
	{
		if (rows.Count == 0)
		{
			throw new InvalidOperationException("The load was called with no rows; SqlClient cannot send an empty table-valued parameter.");
		}

		await using var command = Command(ProcedureShape.ProcedureName, CommandType.StoredProcedure);
		command.CommandTimeout = LoadTimeoutSeconds;
		command.Parameters.Add(new SqlParameter("@Rows", SqlDbType.Structured) { TypeName = TableTypeShape.TypeName, Value = rows });
		command.Parameters.Add(loadedBy);
		command.Parameters.Add(new SqlParameter("@EffectiveDate", SqlDbType.Date)
		{
			Value = effectiveDate.ToDateTime(TimeOnly.MinValue)
		});

		await using var reader = await command.ExecuteReaderAsync(cancellationToken);
		var results = await LoadResultReader.ReadAllAsync(reader, cancellationToken);

		// Drain any further result sets so an error the procedure raises after its result set surfaces here.
		while (await reader.NextResultAsync(cancellationToken))
		{
		}

		return results;
	}

	/* ---- the CRM changes ---------------------------------------------------------------------- */

	/// <summary>EXEC crm.usp_LifeCounts_Deactivate @LivesID, @DeactivatedAt, @User; expects its one row back for that LivesID.</summary>
	internal async Task DeactivateAsync(int livesId, DateOnly deactivatedAt, string user, CancellationToken cancellationToken)
	{
		await using var command = Command(CrmProcedures.Deactivate, CommandType.StoredProcedure);
		command.CommandTimeout = LoadTimeoutSeconds;
		command.Parameters.Add(new SqlParameter("@LivesID", SqlDbType.Int) { Value = livesId });
		command.Parameters.Add(new SqlParameter("@DeactivatedAt", SqlDbType.DateTime) { Value = deactivatedAt.ToDateTime(TimeOnly.MinValue) });
		command.Parameters.Add(new SqlParameter("@User", SqlDbType.NVarChar, CrmProcedures.UserMaxLength) { Value = user });

		await using var reader = await command.ExecuteReaderAsync(cancellationToken);
		var rows = await CrmResultReader.ReadDeactivateAsync(reader, cancellationToken);

		while (await reader.NextResultAsync(cancellationToken))
		{
		}

		if (rows.Count != 1 || rows[0].LivesId != livesId)
		{
			throw new InvalidOperationException(
				$"{CrmProcedures.Deactivate} for LivesID {livesId} returned {rows.Count} rows{(rows.Count == 1 ? $" for LivesID {rows[0].LivesId}" : string.Empty)}, not its one row.");
		}
	}

	/// <summary>
	/// EXEC crm.usp_LifeCounts_Insert with @AggID NULL (the sub-account keeps its current upstream partner) and
	/// @DateDeactivated NULL; returns the new LivesID.
	/// </summary>
	internal async Task<int> InsertAsync(GroupKey key, int lifeCount, DateOnly dateActivated, string user, CancellationToken cancellationToken)
	{
		await using var command = Command(CrmProcedures.Insert, CommandType.StoredProcedure);
		command.CommandTimeout = LoadTimeoutSeconds;
		command.Parameters.Add(new SqlParameter("@ClientID", SqlDbType.Int) { Value = key.SubClientId.Value });
		command.Parameters.Add(new SqlParameter("@AggID", SqlDbType.Int) { Value = DBNull.Value });
		command.Parameters.Add(new SqlParameter("@LOBID", SqlDbType.Int) { Value = key.LobId.Value });
		command.Parameters.Add(new SqlParameter("@ChannelID", SqlDbType.Int) { Value = key.ChannelId.Value });
		command.Parameters.Add(new SqlParameter("@LifeCount", SqlDbType.Int) { Value = lifeCount });
		command.Parameters.Add(new SqlParameter("@DateActivated", SqlDbType.DateTime) { Value = dateActivated.ToDateTime(TimeOnly.MinValue) });
		command.Parameters.Add(new SqlParameter("@DateDeactivated", SqlDbType.DateTime) { Value = DBNull.Value });
		command.Parameters.Add(new SqlParameter("@User", SqlDbType.NVarChar, CrmProcedures.UserMaxLength) { Value = user });

		await using var reader = await command.ExecuteReaderAsync(cancellationToken);
		var rows = await CrmResultReader.ReadInsertAsync(reader, cancellationToken);

		while (await reader.NextResultAsync(cancellationToken))
		{
		}

		return rows.Count == 1
			? rows[0]
			: throw new InvalidOperationException($"{CrmProcedures.Insert} returned {rows.Count} rows, not the one row with the new LivesID.");
	}

	/* ---- transactions -------------------------------------------------------------------------- */

	/// <summary>True while a transaction is open on this connection (it may have been rolled back by the server).</summary>
	internal bool InTransaction => _transaction is not null;

	/// <summary>
	/// True while the open transaction is still alive. A procedure that calls ROLLBACK ends the caller's
	/// transaction too; SqlClient then reports the transaction as having no connection.
	/// </summary>
	internal bool TransactionAlive => _transaction?.Connection is not null;

	internal async Task BeginTransactionAsync(CancellationToken cancellationToken)
	{
		if (_transaction is not null)
		{
			throw new InvalidOperationException("A transaction is already open on this connection; this is a bug.");
		}

		_transaction = (SqlTransaction)await Connection.BeginTransactionAsync(cancellationToken);
	}

	internal async Task CommitAsync(CancellationToken cancellationToken)
	{
		var transaction = _transaction ?? throw new InvalidOperationException("No transaction is open; this is a bug.");
		await transaction.CommitAsync(cancellationToken);
		_transaction = null;
		await transaction.DisposeAsync();
	}

	/// <summary>Rolls back the open transaction, unless the server already did. Never cancellable: a rollback must happen.</summary>
	internal async Task RollbackAsync()
	{
		var transaction = _transaction;

		if (transaction is null)
		{
			return;
		}

		_transaction = null;

		try
		{
			if (transaction.Connection is not null)
			{
				await transaction.RollbackAsync(CancellationToken.None);
			}
		}
		finally
		{
			await transaction.DisposeAsync();
		}
	}

	/// <summary>A savepoint inside the open transaction (a dry run's key).</summary>
	internal async Task SaveAsync(string savepoint, CancellationToken cancellationToken)
	{
		var transaction = _transaction ?? throw new InvalidOperationException("No transaction is open; this is a bug.");
		await transaction.SaveAsync(savepoint, cancellationToken);
	}

	/// <summary>Rolls the open transaction back to a savepoint; the transaction stays open.</summary>
	internal async Task RollbackToAsync(string savepoint)
	{
		var transaction = _transaction ?? throw new InvalidOperationException("No transaction is open; this is a bug.");
		await transaction.RollbackAsync(savepoint, CancellationToken.None);
	}

	/* ---- plumbing ------------------------------------------------------------------------------ */

	private async Task FillTempTableAsync(string create, string tableName, DataTable rows, CancellationToken cancellationToken)
	{
		await using (var command = Command($"IF OBJECT_ID(N'tempdb..{tableName}') IS NOT NULL DROP TABLE {tableName}; {create}"))
		{
			await command.ExecuteNonQueryAsync(cancellationToken);
		}

		// Inside an open transaction SqlBulkCopy must be given it, or SqlClient refuses the copy.
		using var bulkCopy = _transaction is { } transaction
			? new SqlBulkCopy(Connection, SqlBulkCopyOptions.Default, transaction)
			: new SqlBulkCopy(Connection);
		bulkCopy.DestinationTableName = tableName;
		bulkCopy.BulkCopyTimeout = ReadTimeoutSeconds;

		foreach (DataColumn column in rows.Columns)
		{
			bulkCopy.ColumnMappings.Add(column.ColumnName, column.ColumnName);
		}

		await bulkCopy.WriteToServerAsync(rows, cancellationToken);
	}
}
