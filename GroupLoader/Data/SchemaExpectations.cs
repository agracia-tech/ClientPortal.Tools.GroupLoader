namespace GroupLoader.Data;

/// <summary>
/// Every table and column the tool's queries name. Checked against sys.columns before anything else is read, so
/// a name that differs in yhcore stops the run with the table's real columns instead of failing mid-way.
/// </summary>
/// <remarks>
/// The brief names dbo.LOB, crm.Channels and dbo.Clients's columns. The others are the tool's assumption and the
/// check is what confirms them: dbo.LOB_Import_Map.LOBID; crm.LifeCounts's ClientID, LOBID, ChannelId and
/// LifeCount; crm.ClientGroup's ClientGroupID, ClientID, LOBID, ChannelId and GroupName; crm.ClientGroupLifeCount
/// as a whole.
/// </remarks>
internal static class SchemaExpectations
{
	internal static IReadOnlyDictionary<string, IReadOnlyList<string>> Tables { get; } = new Dictionary<string, IReadOnlyList<string>>
	{
		["dbo.LOB"] = ["LOBID", "LineOfBusiness", "isActive", "DateDeactivated"],
		["dbo.LOB_Import_Map"] = ["SourceLOBName", "LOBID", "IsActive"],
		["crm.Channels"] = ["ChannelId", "Channel", "DateDeactivated"],
		["dbo.Clients"] = ["ClientID", "ClientName", "ParentID"],
		["crm.LifeCounts"] = ["ClientID", "LOBID", "ChannelId", "LifeCount", "DateActivated", "DateDeactivated"],
		["crm.ClientGroup"] = ["ClientGroupID", "ClientID", "LOBID", "ChannelId", "GroupName", "DateActivated", "DateDeactivated"],
		["crm.ClientGroupLifeCount"] = ["ClientGroupID", "LifeCount", "DateActivated", "DateDeactivated"]
	};
}
