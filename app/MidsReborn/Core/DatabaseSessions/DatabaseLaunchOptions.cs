namespace Mids_Reborn.Core.DatabaseSessions;

public sealed record DatabaseLaunchOptions
{
    private const string DatabaseArgument = "--database";

    public string? DatabasePath { get; init; }

    public string[] RemainingArguments { get; init; } = [];

    public static DatabaseLaunchOptions Parse(string[]? args)
    {
        if (args is null || args.Length == 0)
        {
            return new DatabaseLaunchOptions();
        }

        string? databasePath = null;
        var remaining = new List<string>();
        for (var index = 0; index < args.Length; index++)
        {
            if (!args[index].Equals(DatabaseArgument, StringComparison.OrdinalIgnoreCase))
            {
                remaining.Add(args[index]);
                continue;
            }

            if (index + 1 >= args.Length || string.IsNullOrWhiteSpace(args[index + 1]))
            {
                throw new ArgumentException("The --database argument requires an .mrbdb package path.");
            }

            databasePath = Path.GetFullPath(args[++index]);
        }

        return new DatabaseLaunchOptions
        {
            DatabasePath = databasePath,
            RemainingArguments = remaining.ToArray()
        };
    }
}
