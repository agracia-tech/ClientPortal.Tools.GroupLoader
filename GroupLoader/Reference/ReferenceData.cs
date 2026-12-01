using GroupLoader.Domain;

namespace GroupLoader.Reference;

/// <summary>An active dbo.LOB row.</summary>
internal sealed record Lob
{
	public required LobId Id { get; init; }

	public required string Name { get; init; }
}

/// <summary>An active dbo.LOB_Import_Map row: another spelling of a line of business.</summary>
internal sealed record LobAlias
{
	public required string SourceName { get; init; }

	public required LobId LobId { get; init; }
}

/// <summary>An active crm.Channels row; <see cref="Code"/> is MX or RX.</summary>
internal sealed record Channel
{
	public required ChannelId Id { get; init; }

	public required string Code { get; init; }
}

/// <summary>A dbo.Clients row. ParentId 0: a parent organization. Any other value: a sub-account of that parent.</summary>
internal sealed record Client
{
	public required int ClientId { get; init; }

	public required string Name { get; init; }

	public required int? ParentId { get; init; }

	/// <summary>dbo.Clients.IsActive is 1. The CRM refuses a new life count for a client that is not active.</summary>
	public required bool IsActive { get; init; }
}

/// <summary>A program as the business writes it (Medical, Pharmacy) and the channel it resolves to.</summary>
internal sealed record ProgramChannel
{
	public required ChannelId Id { get; init; }

	public required string Code { get; init; }

	/// <summary>Medical or Pharmacy: how the program is always shown in messages.</summary>
	public required string ProgramName { get; init; }
}

/// <summary>
/// Everything the rows are checked against, read from yhcore at startup (fakes in tests). Nothing here is
/// hard-coded except the two program words the messages use; the codes they stand for come from the
/// ChannelAliases configuration and the channel ids from crm.Channels.
/// </summary>
internal sealed class ReferenceData
{
	/// <summary>The program words shown to the business. Each must have an alias in ChannelAliases.</summary>
	internal static IReadOnlyList<string> ProgramWords { get; } = ["Medical", "Pharmacy"];

	private readonly Dictionary<string, Lob> _lobsByName;
	private readonly Dictionary<LobId, Lob> _lobsById;
	private readonly Dictionary<string, Lob> _lobsByAlias;
	private readonly Dictionary<string, ProgramChannel> _programsByAlias;
	private readonly Dictionary<ChannelId, ProgramChannel> _programsById;
	private readonly Dictionary<int, Client> _clients;

	private ReferenceData(
		IReadOnlyList<Lob> activeLobs,
		Dictionary<string, Lob> lobsByAlias,
		Dictionary<string, ProgramChannel> programsByAlias,
		Dictionary<int, Client> clients,
		int groupNameMaxLength)
	{
		ActiveLobs = activeLobs;
		_lobsByName = activeLobs.ToDictionary(l => l.Name.Trim(), StringComparer.OrdinalIgnoreCase);
		_lobsById = activeLobs.ToDictionary(l => l.Id);
		_lobsByAlias = lobsByAlias;
		_programsByAlias = programsByAlias;
		_programsById = programsByAlias.Values.DistinctBy(p => p.Id).ToDictionary(p => p.Id);
		_clients = clients;
		GroupNameMaxLength = groupNameMaxLength;
	}

	/// <summary>Active lines of business, sorted by name.</summary>
	public IReadOnlyList<Lob> ActiveLobs { get; }

	/// <summary>GroupName's length in crm.ClientGroupLoadTableType, in characters.</summary>
	public int GroupNameMaxLength { get; }

	/// <summary>The active lines of business written for a person: "A, B, C, D or E".</summary>
	public string ActiveLobList => JoinWithOr(ActiveLobs.Select(l => l.Name.Trim()).ToList());

	internal static ReferenceData Create(
		IEnumerable<Lob> activeLobs,
		IEnumerable<LobAlias> lobAliases,
		IEnumerable<Channel> activeChannels,
		IReadOnlyDictionary<string, string> channelAliases,
		IEnumerable<Client> clients,
		int groupNameMaxLength)
	{
		var lobs = activeLobs.OrderBy(l => l.Name.Trim(), StringComparer.OrdinalIgnoreCase).ToList();

		if (lobs.Count == 0)
		{
			throw new StopRunException("dbo.LOB has no active line of business.");
		}

		var repeatedLobNames = lobs.GroupBy(l => l.Name.Trim(), StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToList();

		if (repeatedLobNames.Count > 0)
		{
			throw new StopRunException($"dbo.LOB has more than one active line of business named {string.Join(", ", repeatedLobNames)}; the tool cannot tell which one a row means.");
		}

		var lobsById = lobs.ToDictionary(l => l.Id);
		var lobsByAlias = new Dictionary<string, Lob>(StringComparer.OrdinalIgnoreCase);

		// An alias that points at an inactive line of business is left out: a row using it is reported, not loaded.
		foreach (var alias in lobAliases.Where(a => lobsById.ContainsKey(a.LobId)))
		{
			var name = alias.SourceName.Trim();

			if (lobsByAlias.TryGetValue(name, out var existing) && existing.Id != alias.LobId)
			{
				throw new StopRunException($"dbo.LOB_Import_Map maps '{name}' to more than one line of business ({existing.Name} and {lobsById[alias.LobId].Name}).");
			}

			lobsByAlias[name] = lobsById[alias.LobId];
		}

		var channelsByCode = new Dictionary<string, Channel>(StringComparer.OrdinalIgnoreCase);

		foreach (var channel in activeChannels)
		{
			if (!channelsByCode.TryAdd(channel.Code.Trim(), channel))
			{
				throw new StopRunException($"crm.Channels has more than one active channel with the code {channel.Code.Trim()}.");
			}
		}

		var programsByAlias = BuildPrograms(channelAliases, channelsByCode);
		var clientMap = clients.ToDictionary(c => c.ClientId);

		if (groupNameMaxLength < 1)
		{
			throw new StopRunException($"GroupName's length in crm.ClientGroupLoadTableType reads as {groupNameMaxLength}.");
		}

		return new ReferenceData(lobs, lobsByAlias, programsByAlias, clientMap, groupNameMaxLength);
	}

	private static Dictionary<string, ProgramChannel> BuildPrograms(
		IReadOnlyDictionary<string, string> channelAliases,
		Dictionary<string, Channel> channelsByCode)
	{
		var aliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

		foreach (var (alias, code) in channelAliases)
		{
			if (!aliases.TryAdd(alias.Trim(), code.Trim()))
			{
				throw new StopRunException($"ChannelAliases in appsettings.json lists '{alias.Trim()}' more than once.");
			}
		}

		var programNameByCode = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

		foreach (var word in ProgramWords)
		{
			if (!aliases.TryGetValue(word, out var code))
			{
				throw new StopRunException($"ChannelAliases in appsettings.json has no entry for '{word}'.");
			}

			if (!programNameByCode.TryAdd(code, word))
			{
				throw new StopRunException($"ChannelAliases in appsettings.json maps both {programNameByCode[code]} and {word} to {code}.");
			}
		}

		var programs = new Dictionary<string, ProgramChannel>(StringComparer.OrdinalIgnoreCase);

		foreach (var (alias, code) in aliases)
		{
			if (!channelsByCode.TryGetValue(code, out var channel))
			{
				throw new StopRunException($"ChannelAliases in appsettings.json maps '{alias}' to {code}, but crm.Channels has no active channel {code}.");
			}

			if (!programNameByCode.TryGetValue(code, out var programName))
			{
				throw new StopRunException($"ChannelAliases in appsettings.json maps '{alias}' to {code}, which neither Medical nor Pharmacy maps to.");
			}

			programs[alias] = new ProgramChannel { Id = channel.Id, Code = channel.Code.Trim(), ProgramName = programName };
		}

		return programs;
	}

	/// <summary>The cell trimmed, case-insensitive, against dbo.LOB.LineOfBusiness, then dbo.LOB_Import_Map.SourceLOBName.</summary>
	public Lob? FindLob(string text)
	{
		var trimmed = text.Trim();
		return _lobsByName.GetValueOrDefault(trimmed) ?? _lobsByAlias.GetValueOrDefault(trimmed);
	}

	/// <summary>The active line of business one or two letters away from the text, when exactly one is closest.</summary>
	public Lob? SuggestLob(string text)
	{
		var trimmed = text.Trim();
		var candidates = ActiveLobs
			.Select(l => (Lob: l, Distance: Levenshtein.Distance(trimmed, l.Name.Trim())))
			.Where(c => c.Distance is >= 1 and <= 2)
			.ToList();

		if (candidates.Count == 0)
		{
			return null;
		}

		var closest = candidates.Min(c => c.Distance);
		var best = candidates.Where(c => c.Distance == closest).ToList();
		return best.Count == 1 ? best[0].Lob : null;
	}

	/// <summary>Name of a line of business by id; an id that is not active is shown as its number.</summary>
	public string LobName(LobId id) =>
		_lobsById.TryGetValue(id, out var lob) ? lob.Name.Trim() : $"LOB {id.Value}";

	/// <summary>True when the text is one of the ChannelAliases (Medical, Mx, Pharmacy, Rx).</summary>
	public bool IsProgramWord(string text) => _programsByAlias.ContainsKey(text.Trim());

	public ProgramChannel? FindProgram(string text) => _programsByAlias.GetValueOrDefault(text.Trim());

	/// <summary>Medical or Pharmacy for a channel id; any other channel is shown as its id.</summary>
	public string ProgramName(ChannelId id) =>
		_programsById.TryGetValue(id, out var program) ? program.ProgramName : $"channel {id.Value}";

	public Client? FindClient(int clientId) => _clients.GetValueOrDefault(clientId);

	/// <summary>Parent organizations whose name equals the text with spaces removed, case-insensitive.</summary>
	public IReadOnlyList<Client> ParentsNamed(string parentName)
	{
		var wanted = WithoutSpaces(parentName);

		if (wanted.Length == 0)
		{
			return [];
		}

		return _clients.Values
			.Where(c => c.ParentId == 0 && string.Equals(WithoutSpaces(c.Name), wanted, StringComparison.OrdinalIgnoreCase))
			.ToList();
	}

	private static string WithoutSpaces(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

	internal static string JoinWithOr(IReadOnlyList<string> items) => items.Count switch
	{
		0 => string.Empty,
		1 => items[0],
		_ => $"{string.Join(", ", items.Take(items.Count - 1))} or {items[^1]}"
	};
}
