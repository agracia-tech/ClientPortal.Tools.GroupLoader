using System.Data;
using GroupLoader.Loading;

namespace GroupLoader.Tests;

/// <summary>
/// The CRM procedures' result sets are read by column name. These names are pinned here: a column renamed in a
/// procedure must fail loudly, never read as 0 or null.
/// </summary>
public sealed class CrmResultReaderTests
{
	[Fact]
	public void The_deactivate_result_column_names_are_the_agreed_ones()
	{
		Assert.Equal(
			new[] { "LivesId", "ClientId", "LobId", "ChannelId", "LifeCount", "DateActivated", "DateDeactivated", "IsActive" },
			CrmResultColumns.Deactivate);
	}

	[Fact]
	public void The_insert_result_column_name_is_the_agreed_one()
	{
		Assert.Equal(new[] { "LivesID" }, CrmResultColumns.Insert);
	}

	[Fact]
	public async Task A_deactivated_row_is_mapped_by_name()
	{
		var table = new DataTable();

		foreach (var column in CrmResultColumns.Deactivate)
		{
			table.Columns.Add(column, typeof(object));
		}

		table.Rows.Add(7, 101, 1, 10, 30, new DateTime(2026, 7, 1), new DateTime(2026, 11, 30), false);

		using var reader = table.CreateDataReader();
		var row = Assert.Single(await CrmResultReader.ReadDeactivateAsync(reader, CancellationToken.None));

		Assert.Equal(7, row.LivesId);
		Assert.Equal(FakeReference.Key(101, FakeReference.Commercial, FakeReference.Mx), row.Key);
		Assert.Equal(30L, row.LifeCount);
		Assert.Equal(new DateOnly(2026, 11, 30), row.DateDeactivated);
		Assert.False(row.IsActive);
	}

	[Fact]
	public async Task A_renamed_insert_column_fails_loudly()
	{
		var table = new DataTable();
		table.Columns.Add("NewLivesID", typeof(int));
		table.Rows.Add(8);

		using var reader = table.CreateDataReader();
		var error = await Assert.ThrowsAsync<InvalidOperationException>(() => CrmResultReader.ReadInsertAsync(reader, CancellationToken.None));

		Assert.Contains("no column named LivesID", error.Message, StringComparison.Ordinal);
	}

	[Fact]
	public void The_crm_procedures_parameters_are_checked()
	{
		var deactivate = new[]
		{
			Parameter("@LivesID", "int", 4),
			Parameter("@DeactivatedAt", "datetime", 8),
			Parameter("@User", "nvarchar", 100)
		};

		CrmProcedures.Check(CrmProcedures.Deactivate, CrmProcedures.DeactivateParameters, deactivate);

		var wrongLength = deactivate.Select(p => p.Name == "@User" ? p with { MaxLength = 200 } : p).ToArray();
		var error = Assert.Throws<StopRunException>(() => CrmProcedures.Check(CrmProcedures.Deactivate, CrmProcedures.DeactivateParameters, wrongLength));

		Assert.Contains("@User nvarchar(100)", error.Message, StringComparison.Ordinal);
	}

	[Fact]
	public void A_crm_user_longer_than_50_stops_the_run()
	{
		Assert.Equal("group-loader:someone@example.com", CrmProcedures.User("someone@example.com"));
		Assert.Throws<StopRunException>(() => CrmProcedures.User(new string('x', 40)));
	}

	private static ProcedureParameter Parameter(string name, string type, int maxLength) => new()
	{
		Name = name,
		TypeSchema = "sys",
		TypeName = type,
		IsTableType = false,
		MaxLength = maxLength
	};
}
