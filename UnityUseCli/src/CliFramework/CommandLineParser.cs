using System.Text.RegularExpressions;

namespace UnityUse.Cli.CliFramework
{
	public static class CommandLineParser
	{
		public static string[] SplitArguments(string commandLine)
		{
			// Support both single and double quoted arguments
			// Matches: "double quoted" | 'single quoted' | unquoted
			var regex = new Regex(@"(?:""(?<arg>[^""]*)""|'(?<arg>[^']*)'|(?<arg>\S+))");
			var matches = regex.Matches(commandLine);
			var args = new List<string>();
            
			foreach (Match match in matches)
			{
				if (match.Groups["arg"].Success)
				{
					args.Add(match.Groups["arg"].Value);
				}
			}
			return args.ToArray();
		}
	}
}