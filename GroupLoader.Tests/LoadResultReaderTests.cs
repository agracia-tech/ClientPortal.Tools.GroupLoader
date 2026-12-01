using System.Data;
using GroupLoader.Loading;

namespace GroupLoader.Tests;

/// <summary>
/// The procedure's result set is read by column name. These names are pinned here: a column renamed in the
/// procedure must fail loudly, never read as 0 or null.
/// </summary>
public sealed class LoadResultReaderTests
{
	[Fact]
	public void The_result_set_column_names_are_the_agreed_ones()
	{
		Assert.Equal(
			new[] { "ClientID", "LOBID", "ChannelID", "Outcome", "Reason", "Mode", "StartDate", "LivesID", "OnFileCount", "GroupsLoaded", "LoadedTotal" },
			LoadResultColumns.All);
	}

	[Fact]
	public async Task A_row_is_mapped_by_name_whatever_the_column_order()
	{
		var table = ResultTable(LoadResultColumns.All.Reverse().ToArray());
		table.Rows.Add(Values(table, new Dictionary<string, object?>
		{
			["ClientID"] = 101,
			["LOBID"] = (short)1,
			["ChannelID"] = (byte)10,
			["Outcome"] = "Rejected",
			["Reason"] = "DoesNotReconcile",
			["Mode"] = null,
			["StartDate"] = new DateTime(2026, 7, 1),
			["LivesID"] = 9_000_000_001L,
			["OnFileCount"] = 30,
			["GroupsLoaded"] = 0,
			["LoadedTotal"] = null
		}));

		var row = Assert.Single(await Read(table));

		Assert.Equal(FakeReference.Key(101, FakeReference.Commercial, FakeReference.Mx), row.Key);
		Assert.Equal("Rejected", row.Outcome);
		Assert.Equal("DoesNotReconcile", row.Reason);
		Assert.Null(row.Mode);
		Assert.Equal(new DateOnly(2026, 7, 1), row.StartDate);
		Assert.Equal(9_000_000_001L, row.LivesId);
		Assert.Equal(30L, row.OnFileCount);
		Assert.Equal(0, row.GroupsLoaded);
		Assert.Null(row.LoadedTotal);
	}

	[Fact]
	public async Task A_renamed_column_fails_loudly_with_the_real_names()
	{
		var columns = LoadResultColumns.All.Select(c => c == "OnFileCount" ? "OnFile" : c).ToArray();
		var table = ResultTable(columns);

		var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Read(table));

		Assert.Contains("no column named OnFileCount", error.Message, StringComparison.Ordinal);
		Assert.Contains("OnFile,", error.Message, StringComparison.Ordinal);
	}

	[Fact]
	public async Task A_count_with_a_fraction_fails_instead_of_being_truncated()
	{
		var table = ResultTable(LoadResultColumns.All.ToArray());
		table.Columns["OnFileCount"]!.DataType = typeof(decimal);
		table.Rows.Add(Values(table, new Dictionary<string, object?>
		{
			["ClientID"] = 101,
			["LOBID"] = 1,
			["ChannelID"] = 10,
			["Outcome"] = "Rejected",
			["OnFileCount"] = 30.5m
		}));

		await Assert.ThrowsAsync<InvalidCastException>(() => Read(table));
	}

	/* ---- helpers ------------------------------------------------------------------------------ */

	/// <summary>An empty result set with these columns; each column typed as object so a test chooses each value's type.</summary>
	private static DataTable ResultTable(IReadOnlyList<string> columns)
	{
		var table = new DataTable();

		foreach (var column in columns)
		{
			table.Columns.Add(column, typeof(object));
		}

		return table;
	}

	private static object[] Values(DataTable table, IReadOnlyDictionary<string, object?> values) =>
		table.Columns
			.Cast<DataColumn>()
			.Select(c => values.TryGetValue(c.ColumnName, out var value) && value is not null ? value : DBNull.Value)
			.ToArray();

	private static async Task<IReadOnlyList<LoadResultRow>> Read(DataTable table)
	{
		using var reader = table.CreateDataReader();
		return await LoadResultReader.ReadAllAsync(reader, CancellationToken.None);
	}
}
