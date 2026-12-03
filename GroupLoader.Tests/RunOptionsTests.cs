using GroupLoader.CommandLine;

namespace GroupLoader.Tests;

/// <summary>The command line. Changes always take effect today, so there is no effective date to give.</summary>
public sealed class RunOptionsTests
{
	[Fact]
	public void The_effective_date_is_refused()
	{
		var error = Assert.Throws<StopRunException>(() => RunOptions.Parse(
			["--file", "list.xlsx", "--apply", "--approved", "approved.xlsx", "--effective-date", "2026-12-01"]));

		Assert.Equal("--effective-date is no longer used: changes always take effect today.", error.Message);
	}
}
