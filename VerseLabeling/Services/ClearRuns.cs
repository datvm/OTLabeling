namespace VerseLabeling.Services;

static class ClearRuns
{
    public const string StepName = "clear-runs";

    static readonly string[] Tables =
    [
        "VerseTopicAnswers",
        "LabelRunTopicAnswers",
        "LabelRunTopics",
        "VerseTagResolutions",
        "LabelRunTags",
        "VerseTagMappings",
        "VerseTagParents",
        "VerseTags",
        "LabelRunChapters",
        "LabelRuns",
        "ChapterContexts",
    ];

    public static async Task RunAsync(LabelingContext database, ConfigProvider config)
    {
        var existing = await TableNamesAsync(database);
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        await using var transaction = await database.Database.BeginTransactionAsync();
        foreach (var table in Tables)
        {
            if (!existing.Contains(table))
                continue;

            counts[table] = await DeleteAsync(database, table);
        }

        await transaction.CommitAsync();

        var tags = counts.GetValueOrDefault("VerseTags");
        if (tags == 0)
            Console.WriteLine("There were no verse tags to clear.");
        else
            Console.WriteLine($"Cleared {tags} verse tags.");

        if (CurrentRun.Exists(config.AppConfigPath))
        {
            CurrentRun.Delete(config.AppConfigPath);
            Console.WriteLine("Cleared the current run.");
        }
        else
        {
            Console.WriteLine("There was no current run to clear.");
        }

        var logs = Path.Combine(config.AppConfigPath, "out", "verse-labeling");
        if (!Directory.Exists(logs))
        {
            Console.WriteLine("There were no run logs to clear.");
            return;
        }

        Directory.Delete(logs, recursive: true);
        Console.WriteLine("Cleared the run logs.");
    }

    static Task<int> DeleteAsync(LabelingContext database, string table) => table switch
    {
        "VerseTopicAnswers" => database.Database.ExecuteSqlAsync($"DELETE FROM \"VerseTopicAnswers\";"),
        "LabelRunTopicAnswers" => database.Database.ExecuteSqlAsync($"DELETE FROM \"LabelRunTopicAnswers\";"),
        "LabelRunTopics" => database.Database.ExecuteSqlAsync($"DELETE FROM \"LabelRunTopics\";"),
        "VerseTagResolutions" => database.Database.ExecuteSqlAsync($"DELETE FROM \"VerseTagResolutions\";"),
        "LabelRunTags" => database.Database.ExecuteSqlAsync($"DELETE FROM \"LabelRunTags\";"),
        "VerseTagMappings" => database.Database.ExecuteSqlAsync($"DELETE FROM \"VerseTagMappings\";"),
        "VerseTagParents" => database.Database.ExecuteSqlAsync($"DELETE FROM \"VerseTagParents\";"),
        "VerseTags" => database.Database.ExecuteSqlAsync($"DELETE FROM \"VerseTags\";"),
        "LabelRunChapters" => database.Database.ExecuteSqlAsync($"DELETE FROM \"LabelRunChapters\";"),
        "LabelRuns" => database.Database.ExecuteSqlAsync($"DELETE FROM \"LabelRuns\";"),
        "ChapterContexts" => database.Database.ExecuteSqlAsync($"DELETE FROM \"ChapterContexts\";"),
        _ => throw new LabelingException($"Table '{table}' is not a labeling table."),
    };

    static async Task<HashSet<string>> TableNamesAsync(LabelingContext database)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        await database.Database.OpenConnectionAsync();
        try
        {
            await using var command = database.Database.GetDbConnection().CreateCommand();
            command.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table';";
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
                names.Add(reader.GetString(0));
        }
        finally
        {
            await database.Database.CloseConnectionAsync();
        }

        return names;
    }
}
