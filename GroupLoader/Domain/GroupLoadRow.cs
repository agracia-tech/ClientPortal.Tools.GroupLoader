namespace GroupLoader.Domain;

/// <summary>
/// One row that can be sent to crm.usp_LoadClientGroups. Only <see cref="Create"/> makes one, so a row with a
/// blank or over-long name, or with no lives, cannot exist.
/// </summary>
internal sealed record GroupLoadRow
{
	private GroupLoadRow(GroupKey key, string groupName, int lifeCount)
	{
		Key = key;
		GroupName = groupName;
		LifeCount = lifeCount;
	}

	public GroupKey Key { get; }

	/// <summary>Trimmed.</summary>
	public string GroupName { get; }

	/// <summary>Always 1 or more: a row with 0 lives is a turned-off group and is never sent.</summary>
	public int LifeCount { get; }

	internal static GroupLoadRow Create(GroupKey key, string groupName, int lifeCount, int groupNameMaxLength)
	{
		var trimmed = groupName.Trim();

		if (trimmed.Length == 0 || trimmed.Length > groupNameMaxLength)
		{
			throw new ArgumentException($"Group name '{groupName}' is blank or longer than {groupNameMaxLength} characters.", nameof(groupName));
		}

		if (lifeCount < 1)
		{
			throw new ArgumentOutOfRangeException(nameof(lifeCount), lifeCount, "A row sent to the load has at least one life.");
		}

		return new GroupLoadRow(key, trimmed, lifeCount);
	}
}
