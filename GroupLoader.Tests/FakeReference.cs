using GroupLoader.Domain;
using GroupLoader.Reference;

namespace GroupLoader.Tests;

/// <summary>
/// Catalogs and clients for tests, built in memory; nothing comes from a database.
/// </summary>
/// <remarks>
/// Two parents: Acme Health (100) with sub-accounts 101 and 102; Beta Care (200) with sub-account 201.
/// Active LOBs: Commercial, Exchange, Medicaid, Medicare, Self-Funded; "Comm" is an import-map spelling of
/// Commercial. Channels MX (10) and RX (20).
/// </remarks>
internal static class FakeReference
{
	internal static readonly LobId Commercial = new(1);
	internal static readonly LobId Medicare = new(2);
	internal static readonly LobId Medicaid = new(3);
	internal static readonly LobId Exchange = new(4);
	internal static readonly LobId SelfFunded = new(5);

	internal static readonly ChannelId Mx = new(10);
	internal static readonly ChannelId Rx = new(20);

	internal const int AcmeHealth = 100;
	internal const int AcmeEast = 101;
	internal const int AcmeWest = 102;
	internal const int BetaCare = 200;
	internal const int BetaNorth = 201;

	internal const string ActiveLobList = "Commercial, Exchange, Medicaid, Medicare or Self-Funded";

	internal static ReferenceData Create(int groupNameMaxLength = 100) => ReferenceData.Create(
		activeLobs:
		[
			new Lob { Id = Commercial, Name = "Commercial" },
			new Lob { Id = Medicare, Name = "Medicare" },
			new Lob { Id = Medicaid, Name = "Medicaid" },
			new Lob { Id = Exchange, Name = "Exchange" },
			new Lob { Id = SelfFunded, Name = "Self-Funded" }
		],
		lobAliases: [new LobAlias { SourceName = "Comm", LobId = Commercial }],
		activeChannels: [new Channel { Id = Mx, Code = "MX" }, new Channel { Id = Rx, Code = "RX" }],
		channelAliases: new Dictionary<string, string>
		{
			["Medical"] = "MX",
			["Mx"] = "MX",
			["Pharmacy"] = "RX",
			["Rx"] = "RX"
		},
		clients:
		[
			new Client { ClientId = AcmeHealth, Name = "Acme Health", ParentId = 0 },
			new Client { ClientId = AcmeEast, Name = "Acme Health East", ParentId = AcmeHealth },
			new Client { ClientId = AcmeWest, Name = "Acme Health West", ParentId = AcmeHealth },
			new Client { ClientId = BetaCare, Name = "Beta Care", ParentId = 0 },
			new Client { ClientId = BetaNorth, Name = "Beta Care North", ParentId = BetaCare }
		],
		groupNameMaxLength: groupNameMaxLength);

	internal static GroupKey Key(int sub, LobId lob, ChannelId channel) => new(new SubClientId(sub), lob, channel);
}
