namespace GroupLoader.Domain;

/// <summary>
/// One row that can be sent to crm.usp_LoadClientGroups. Only <see cref="Create"/> makes one, so a row with a
/// blank or over-long name, or with negative lives, cannot exist. 0 lives is sent only for a SetZero key: the group
/// is kept with 0 lives.
/// </summary>
internal sealed record GroupLoadRow
{
	private GroupLoadRow(GroupKey key, string groupName, int lifeCount, int excelRow)
	{
		Key = key;
		GroupName = groupName;
		LifeCount = lifeCount;
		ExcelRow = excelRow;
	}

	public GroupKey Key { get; }

	/// <summary>Trimmed.</summary>
	public string GroupName { get; }

	/// <summary>0 or more; 0 only on a turned-off row, sent only for a SetZero key.</summary>
	public int LifeCount { get; }

	/// <summary>The master-list row it comes from.</summary>
	public int ExcelRow { get; }

	internal static GroupLoadRow Create(GroupKey key, string groupName, int lifeCount, int groupNameMaxLength, int excelRow)
	{
		var trimmed = groupName.Trim();

		if (trimmed.Length == 0 || trimmed.Length > groupNameMaxLength)
		{
			throw new ArgumentException($"Group name '{groupName}' is blank or longer than {groupNameMaxLength} characters.", nameof(groupName));
		}

		if (lifeCount < 0)
		{
			throw new ArgumentOutOfRangeException(nameof(lifeCount), lifeCount, "A row sent to the load has 0 lives or more.");
		}

		return new GroupLoadRow(key, trimmed, lifeCount, excelRow);
	}
}
