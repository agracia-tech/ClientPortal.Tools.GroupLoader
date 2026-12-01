using System.Data;
using System.Globalization;
using Microsoft.Data.SqlClient;

namespace GroupLoader.Loading;

/// <summary>A parameter of crm.usp_LoadClientGroups as sys.parameters describes it.</summary>
internal sealed record ProcedureParameter
{
	public required string Name { get; init; }

	public required string TypeSchema { get; init; }

	public required string TypeName { get; init; }

	public required bool IsTableType { get; init; }

	/// <summary>sys.parameters.max_length: bytes, -1 for (max).</summary>
	public required int MaxLength { get; init; }

	public override string ToString() => IsTableType
		? $"{Name} {TypeSchema}.{TypeName}"
		: TableTypeColumn.IsText(TypeName)
			? $"{Name} {TypeName}({(MaxLength == -1 ? "max" : TableTypeColumn.TextLength(TypeName, MaxLength).ToString(CultureInfo.InvariantCulture))})"
			: $"{Name} {TypeName}";
}

/// <summary>
/// crm.usp_LoadClientGroups, checked against the three parameters the tool sends: @Rows (the table type),
/// @LoadedBy (text) and @EffectiveDate (date). @LoadedBy is sent with the parameter's real type and length.
/// </summary>
internal sealed class ProcedureShape
{
	internal const string ProcedureName = "crm.usp_LoadClientGroups";

	/// <summary>The agreed ceiling for @LoadedBy, whatever the parameter allows.</summary>
	internal const int LoadedByMaxLength = 150;

	private readonly ProcedureParameter _loadedBy;

	private ProcedureShape(ProcedureParameter loadedBy) => _loadedBy = loadedBy;

	internal static ProcedureShape Create(IReadOnlyList<ProcedureParameter> parameters)
	{
		var shape = parameters.Count == 0
			? "no parameters (the procedure was not found)"
			: string.Join(", ", parameters);

		var byName = parameters.ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);
		var expected = new[] { "@Rows", "@LoadedBy", "@EffectiveDate" };

		if (byName.Count != expected.Length || !expected.All(byName.ContainsKey))
		{
			throw new StopRunException(
				$"{ProcedureName} does not take the parameters the tool sends (@Rows, @LoadedBy, @EffectiveDate). It has: {shape}.");
		}

		var rows = byName["@Rows"];

		if (!rows.IsTableType ||
			!string.Equals($"{rows.TypeSchema}.{rows.TypeName}", TableTypeShape.TypeName, StringComparison.OrdinalIgnoreCase))
		{
			throw new StopRunException($"{ProcedureName}'s @Rows is not {TableTypeShape.TypeName}. It has: {shape}.");
		}

		var loadedBy = byName["@LoadedBy"];

		if (loadedBy.IsTableType || loadedBy.TypeName is not ("varchar" or "nvarchar"))
		{
			throw new StopRunException($"{ProcedureName}'s @LoadedBy is not varchar or nvarchar. It has: {shape}.");
		}

		var effectiveDate = byName["@EffectiveDate"];

		if (effectiveDate.IsTableType || effectiveDate.TypeName != "date")
		{
			throw new StopRunException($"{ProcedureName}'s @EffectiveDate is not a date. It has: {shape}.");
		}

		return new ProcedureShape(loadedBy);
	}

	/// <summary>'group-loader:' + the login, stopped when longer than 150 or than the parameter.</summary>
	internal SqlParameter LoadedByParameter(string login)
	{
		var value = $"group-loader:{login}";
		var length = TableTypeColumn.TextLength(_loadedBy.TypeName, _loadedBy.MaxLength);

		if (value.Length > LoadedByMaxLength || value.Length > length)
		{
			throw new StopRunException(
				$"@LoadedBy would be '{value}' ({value.Length} characters), longer than {Math.Min(LoadedByMaxLength, length)}. Nothing was loaded.");
		}

		return new SqlParameter(
			_loadedBy.Name,
			_loadedBy.TypeName == "varchar" ? SqlDbType.VarChar : SqlDbType.NVarChar,
			_loadedBy.MaxLength == -1 ? -1 : length)
		{
			Value = value
		};
	}
}
