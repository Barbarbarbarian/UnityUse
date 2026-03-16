namespace UnityUse.Cli.CliFramework
{
    public class Command
    {
        public string Name { get; }
		public string? Alias { get; }
        public string Description { get; }
        public string Usage { get; }
        public string? DetailDescription { get; }
        
        public Func<string[], bool> Validate { get; }
        public Action<string[]> Execute { get; }

        public Command(string name, string description, string usage,
            Func<string[], bool> validator, Action<string[]> action,
            string? detailDescription = null, string? alias = null)
        {
            Name = name;
            Description = description;
            Usage = usage;
            Validate = validator;
            Execute = action;
            DetailDescription = detailDescription;
            Alias = alias;
        }
    }
}