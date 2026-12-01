using System.Globalization;

namespace GroupLoader.Domain;

/// <summary>A dbo.Clients.ClientID known to be a sub-account (ParentID is another client).</summary>
internal readonly record struct SubClientId(int Value)
{
	public string Text => Value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>A dbo.Clients.ClientID known to be a parent organization (ParentID = 0).</summary>
internal readonly record struct ParentClientId(int Value)
{
	public string Text => Value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>A dbo.LOB.LOBID.</summary>
internal readonly record struct LobId(int Value);

/// <summary>A crm.Channels.ChannelId.</summary>
internal readonly record struct ChannelId(int Value);

/// <summary>One sub-account, line of business and program: the unit the procedure loads and answers for.</summary>
internal readonly record struct GroupKey(SubClientId SubClientId, LobId LobId, ChannelId ChannelId);
