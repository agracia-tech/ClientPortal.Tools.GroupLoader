using GroupLoader.CommandLine;
using Microsoft.Extensions.Configuration;

namespace GroupLoader;

internal static class Program
{
	private static int Main(string[] args)
	{
		try
		{
			var options = RunOptions.Parse(args);
			var connectionString = ReadConnectionString();

			Console.WriteLine($"Master list: {options.InputPath}");
			Console.WriteLine($"Connection configured: {!string.IsNullOrWhiteSpace(connectionString)}");
			return 0;
		}
		catch (StopRunException stop)
		{
			Console.Error.WriteLine(stop.Message);
			return 1;
		}
	}

	private static string ReadConnectionString()
	{
		var configuration = new ConfigurationBuilder()
			.SetBasePath(AppContext.BaseDirectory)
			.AddJsonFile("appsettings.json", optional: false)
			.AddUserSecrets(typeof(Program).Assembly, optional: true)
			.Build();

		var connectionString = configuration.GetConnectionString("yhcore");

		if (string.IsNullOrWhiteSpace(connectionString))
		{
			throw new StopRunException(
				"The yhcore connection string is not set. From the GroupLoader folder run:" + Environment.NewLine +
				"  dotnet user-secrets set \"ConnectionStrings:yhcore\" \"Server=<server>;Database=<database>;Authentication=Active Directory Default;Encrypt=True;\"");
		}

		return connectionString;
	}
}
