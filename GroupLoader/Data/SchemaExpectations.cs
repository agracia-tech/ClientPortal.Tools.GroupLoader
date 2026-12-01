namespace GroupLoader.Data;

/// <summary>
/// Every table and column the tool's queries name. Checked against sys.columns before anything else is read, so
/// a name that differs in yhcore stops the run with the table's real columns instead of failing mid-way.
/// </summary>
/// <remarks>Column names confirmed in dev yhcore on 2026-11-30.</remarks>
internal static class SchemaExpectations
{
	internal static IReadOnlyDictionary<string, IReadOnlyList<string>> Tables { get; } = new Dictionary<string, IReadOnlyList<string>>
	{
		["dbo.LOB"] = ["LOBID", "LineOfBusiness", "isActive", "DateDeactivated"],
		["dbo.LOB_Import_Map"] = ["SourceLOBName", "LOBID", "IsActive"],
		["crm.Channels"] = ["ChannelId", "Channel", "DateDeactivated"],
		["dbo.Clients"] = ["ClientID", "ClientName", "ParentID", "IsActive"],
		["crm.LifeCounts"] = ["LivesID", "ClientID", "LOBID", "ChannelId", "LifeCount", "DateActivated", "DateDeactivated"],
		["crm.ClientGroup"] = ["GroupID", "ClientID", "LOBID", "ChannelId", "GroupName", "DateActivated", "DateDeactivated"],
		["crm.ClientGroupLifeCount"] = ["GroupID", "LifeCount", "DateActivated", "DateDeactivated"]
	};
}
