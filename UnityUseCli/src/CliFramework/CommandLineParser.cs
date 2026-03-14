using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace CyberMaestro.CommandInterpreter.Core
{
	public static class CommandLineParser
	{
		public static string[] SplitArguments(string commandLine)
		{
			var regex = new Regex(@"(?:""(?<arg>[^""]*)""|(?<arg>\S+))");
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