using System.Data.Common;

namespace GroupLoader.Data;

/// <summary>
/// Reads a result set's columns by name, with exact conversions. Every column is looked up before the first
/// row: a renamed or missing column stops with the result set's real column names instead of reading as 0 or
/// null, and a value that does not fit (a fraction, a number too large) throws instead of being truncated.
/// </summary>
internal sealed class ColumnReader
{
	private readonly DbDataReader _reader;
	private readonly string _source;
	private readonly Dictionary<string, int> _ordinals;

	private ColumnReader(DbDataReader reader, string source, Dictionary<string, int> ordinals)
	{
		_reader = reader;
		_source = source;
		_ordinals = ordinals;
	}

	/// <param name="reader">The open reader, before or on its first row.</param>
	/// <param name="source">Named in every error, e.g. "crm.usp_LoadClientGroups's result set".</param>
	/// <param name="columns">The columns the caller reads; matched case-insensitively.</param>
	internal static ColumnReader Open(DbDataReader reader, string source, IReadOnlyList<string> columns)
	{
		var available = Enumerable.Range(0, reader.FieldCount).Select(reader.GetName).ToList();
		var ordinals = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

		for (var i = 0; i < available.Count; i++)
		{
			ordinals.TryAdd(available[i], i);
		}

		var missing = columns.Where(c => !ordinals.ContainsKey(c)).ToList();

		if (missing.Count > 0)
		{
			throw new InvalidOperationException(
				$"{source} has no column named {string.Join(", ", missing)}. Its columns are: {string.Join(", ", available)}.");
		}

		return new ColumnReader(reader, source, ordinals);
	}

	internal int Int32(string column) => ToInt32(Required(column), $"{_source}.{column}");

	internal int? NullableInt32(string column) => Value(column) is { } value ? ToInt32(value, $"{_source}.{column}") : null;

	internal long Int64(string column) => ToInt64(Required(column), $"{_source}.{column}");

	internal long? NullableInt64(string column) => Value(column) is { } value ? ToInt64(value, $"{_source}.{column}") : null;

	internal string Text(string column) => Required(column) is string text
		? text
		: throw new InvalidCastException($"{_source}.{column} is not text.");

	internal string? NullableText(string column) => Value(column) switch
	{
		null => null,
		string text => text,
		_ => throw new InvalidCastException($"{_source}.{column} is not text.")
	};

	internal DateOnly? NullableDate(string column) => Value(column) switch
	{
		null => null,
		DateTime dateTime => DateOnly.FromDateTime(dateTime),
		DateOnly date => date,
		object other => throw new InvalidCastException($"{_source}.{column} holds {other} ({other.GetType().Name}), not a date.")
	};

	internal bool Boolean(string column) => Required(column) is bool value
		? value
		: throw new InvalidCastException($"{_source}.{column} is not a bit.");

	/// <summary>True only when the value is 1 (a bit or a whole number); NULL and every other value are false.</summary>
	internal bool IsOne(string column) => Value(column) switch
	{
		null => false,
		bool flag => flag,
		object other => ToInt64(other, $"{_source}.{column}") == 1
	};

	internal DateOnly Date(string column) =>
		NullableDate(column) ?? throw new InvalidOperationException($"{_source}.{column} is NULL where a date is required.");

	private object Required(string column) =>
		Value(column) ?? throw new InvalidOperationException($"{_source}.{column} is NULL where a value is required.");

	private object? Value(string column)
	{
		var value = _reader.GetValue(_ordinals[column]);
		return value is DBNull ? null : value;
	}

	internal static int ToInt32(object value, string column) => value switch
	{
		int i => i,
		short s => s,
		byte b => b,
		long l when l is >= int.MinValue and <= int.MaxValue => (int)l,
		decimal d when d == decimal.Truncate(d) && d >= int.MinValue && d <= int.MaxValue => (int)d,
		_ => throw new InvalidCastException($"{column} holds {value} ({value.GetType().Name}), which is not a whole number that fits in int.")
	};

	internal static long ToInt64(object value, string column) => value switch
	{
		long l => l,
		int i => i,
		short s => s,
		byte b => b,
		decimal d when d == decimal.Truncate(d) && d >= long.MinValue && d <= long.MaxValue => (long)d,
		_ => throw new InvalidCastException($"{column} holds {value} ({value.GetType().Name}), which is not a whole number that fits in bigint.")
	};
}
