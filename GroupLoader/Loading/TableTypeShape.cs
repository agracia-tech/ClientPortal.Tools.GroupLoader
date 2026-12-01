using System.Data;
using GroupLoader.Domain;
using Microsoft.Data.SqlClient.Server;

namespace GroupLoader.Loading;

/// <summary>A column of crm.ClientGroupLoadTableType as sys.columns describes it.</summary>
internal sealed record TableTypeColumn
{
	public required string Name { get; init; }

	/// <summary>The system type name: int, varchar, nvarchar ...</summary>
	public required string TypeName { get; init; }

	/// <summary>sys.columns.max_length: bytes, -1 for (max).</summary>
	public required int MaxLength { get; init; }

	public override string ToString() => MaxLength == -1 || !IsText(TypeName)
		? $"{Name} {TypeName}{(MaxLength == -1 ? "(max)" : string.Empty)}"
		: $"{Name} {TypeName}({TextLength(TypeName, MaxLength)})";

	internal static bool IsText(string typeName) => typeName is "varchar" or "char" or "nvarchar" or "nchar";

	/// <summary>Characters a text column holds: nvarchar/nchar store two bytes per character.</summary>
	internal static int TextLength(string typeName, int maxLength) =>
		maxLength == -1 ? int.MaxValue : typeName is "nvarchar" or "nchar" ? maxLength / 2 : maxLength;
}

/// <summary>
/// crm.ClientGroupLoadTableType, checked against the columns the load sends, in order. The TVP is built from the
/// real types and lengths (VarChar with the column's length for a varchar column, never the NVarChar default), so
/// the server never converts a value on the way in.
/// </summary>
internal sealed class TableTypeShape
{
	internal const string TypeName = "crm.ClientGroupLoadTableType";

	internal const string StatusActive = "Active";

	internal static IReadOnlyList<string> ExpectedColumns { get; } = ["ClientID", "LOBID", "ChannelId", "GroupName", "LifeCount", "Status"];

	private readonly IReadOnlyList<TableTypeColumn> _columns;
	private readonly SqlMetaData[] _metaData;

	private TableTypeShape(IReadOnlyList<TableTypeColumn> columns, SqlMetaData[] metaData)
	{
		_columns = columns;
		_metaData = metaData;
		GroupNameMaxLength = TableTypeColumn.TextLength(columns[3].TypeName, columns[3].MaxLength);
	}

	/// <summary>GroupName's length in characters.</summary>
	public int GroupNameMaxLength { get; }

	internal static TableTypeShape Create(IReadOnlyList<TableTypeColumn> columns)
	{
		var names = columns.Select(c => c.Name).ToList();

		if (!names.SequenceEqual(ExpectedColumns, StringComparer.OrdinalIgnoreCase))
		{
			throw new StopRunException(
				$"{TypeName} does not have the columns the load sends. Expected, in order: {string.Join(", ", ExpectedColumns)}. " +
				$"It has: {(columns.Count == 0 ? "no columns (the type was not found)" : string.Join(", ", columns))}.");
		}

		var metaData = new SqlMetaData[columns.Count];

		for (var i = 0; i < columns.Count; i++)
		{
			var column = columns[i];
			var isText = TableTypeColumn.IsText(column.TypeName);
			var wantText = i is 3 or 5;

			if (isText != wantText)
			{
				throw new StopRunException(
					$"{TypeName}.{column.Name} is {column}, but the load sends {(wantText ? "text" : "a whole number")} there. " +
					$"Its columns are: {string.Join(", ", columns)}.");
			}

			metaData[i] = column.TypeName switch
			{
				"int" => new SqlMetaData(column.Name, SqlDbType.Int),
				"bigint" => new SqlMetaData(column.Name, SqlDbType.BigInt),
				"smallint" => new SqlMetaData(column.Name, SqlDbType.SmallInt),
				"tinyint" => new SqlMetaData(column.Name, SqlDbType.TinyInt),
				"varchar" => new SqlMetaData(column.Name, SqlDbType.VarChar, column.MaxLength == -1 ? SqlMetaData.Max : column.MaxLength),
				"char" => new SqlMetaData(column.Name, SqlDbType.Char, column.MaxLength),
				"nvarchar" => new SqlMetaData(column.Name, SqlDbType.NVarChar, column.MaxLength == -1 ? SqlMetaData.Max : column.MaxLength / 2),
				"nchar" => new SqlMetaData(column.Name, SqlDbType.NChar, column.MaxLength / 2),
				_ => throw new StopRunException(
					$"{TypeName}.{column.Name} is {column}, a type this tool does not send. Its columns are: {string.Join(", ", columns)}.")
			};
		}

		if (TableTypeColumn.TextLength(columns[5].TypeName, columns[5].MaxLength) < StatusActive.Length)
		{
			throw new StopRunException($"{TypeName}.Status is {columns[5]}, too short for '{StatusActive}'.");
		}

		return new TableTypeShape(columns, metaData);
	}

	/// <summary>
	/// One record per row, built before anything is sent: a value that does not fit its column (an id too large
	/// for a smallint, a name too long) throws here, before the load starts.
	/// </summary>
	internal IReadOnlyList<SqlDataRecord> ToRecords(IReadOnlyList<GroupLoadRow> rows)
	{
		var records = new List<SqlDataRecord>(rows.Count);

		foreach (var row in rows)
		{
			var record = new SqlDataRecord(_metaData);
			record.SetValue(0, Whole(0, row.Key.SubClientId.Value));
			record.SetValue(1, Whole(1, row.Key.LobId.Value));
			record.SetValue(2, Whole(2, row.Key.ChannelId.Value));
			record.SetValue(3, Text(3, row.GroupName));
			record.SetValue(4, Whole(4, row.LifeCount));
			record.SetValue(5, Text(5, StatusActive));
			records.Add(record);
		}

		return records;
	}

	private object Whole(int ordinal, long value)
	{
		try
		{
			return _metaData[ordinal].SqlDbType switch
			{
				// Boxed as the column's own CLR type: SqlDataRecord rejects an Int64 for an int column.
				SqlDbType.Int => (object)checked((int)value),
				SqlDbType.BigInt => (object)value,
				SqlDbType.SmallInt => (object)checked((short)value),
				SqlDbType.TinyInt => (object)checked((byte)value),
				var other => throw new InvalidOperationException($"{TypeName}.{_columns[ordinal].Name} is {other}, not a whole number.")
			};
		}
		catch (OverflowException)
		{
			throw new StopRunException($"{value} does not fit {TypeName}.{_columns[ordinal]}.");
		}
	}

	private string Text(int ordinal, string value)
	{
		var column = _columns[ordinal];

		return value.Length <= TableTypeColumn.TextLength(column.TypeName, column.MaxLength)
			? value
			: throw new InvalidOperationException($"'{value}' is longer than {TypeName}.{column}; parsing should have stopped it. This is a bug.");
	}
}
