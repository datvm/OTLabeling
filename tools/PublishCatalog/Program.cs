using System.Text.Json;
using System.Text.Json.Serialization;
using Common;
using Microsoft.Data.Sqlite;

const string DatabaseFileName = "labeling.sqlite";
const string Usage = "Usage: dotnet run --project tools/PublishCatalog -- [--notes \"what changed\"] [--version N]";

var config = new ConfigProvider();
await config.LoadAsync();

var notes = Option(args, "--notes");
var versionText = Option(args, "--version");
RejectUnknown(args);

var version = versionText is null
    ? 0
    : int.Parse(versionText, System.Globalization.CultureInfo.InvariantCulture);
if (versionText is not null && version < 1)
    throw new InvalidOperationException("Version must be 1 or greater.");

var source = Path.GetFullPath(Path.Combine(config.AppConfigPath, config.AppConfig.DbPath));
if (!File.Exists(source))
    throw new InvalidOperationException($"Database file '{source}' does not exist.");

var catalogDir = Path.Combine(config.AppConfigPath, "db", "catalog");
Directory.CreateDirectory(catalogDir);
var destination = Path.Combine(catalogDir, DatabaseFileName);
var manifestPath = Path.Combine(catalogDir, "manifest.json");
var sqliteTemp = destination + ".tmp";
var manifestTemp = manifestPath + ".tmp";

var nextVersion = versionText is null ? ReadVersion(manifestPath) + 1 : version;
try
{
    File.Copy(source, sqliteTemp, overwrite: true);
    AnalyzeSqlite(sqliteTemp);
    var manifest = new CatalogManifest
    {
        Version = nextVersion,
        File = DatabaseFileName,
        Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim(),
    };
    var json = JsonSerializer.Serialize(manifest, CatalogManifest.WriteOptions);
    File.WriteAllText(manifestTemp, json + Environment.NewLine);
    File.Move(sqliteTemp, destination, overwrite: true);
    File.Move(manifestTemp, manifestPath, overwrite: true);
}
finally
{
    if (File.Exists(sqliteTemp))
        File.Delete(sqliteTemp);
    if (File.Exists(manifestTemp))
        File.Delete(manifestTemp);
}

Console.WriteLine($"Published catalog version {nextVersion} to '{catalogDir}'.");

static void AnalyzeSqlite(string path)
{
    var connectionString = new SqliteConnectionStringBuilder
    {
        DataSource = path,
        Mode = SqliteOpenMode.ReadWrite,
        Pooling = false,
    }.ToString();
    using var connection = new SqliteConnection(connectionString);
    connection.Open();
    using var command = connection.CreateCommand();
    command.CommandText = "ANALYZE;";
    command.CommandTimeout = 0;
    command.ExecuteNonQuery();
}

static int ReadVersion(string path)
{
    if (!File.Exists(path))
        return 0;

    var manifest = JsonSerializer.Deserialize<CatalogManifest>(File.ReadAllText(path), CatalogManifest.ReadOptions)
        ?? throw new InvalidOperationException($"Could not read '{path}'.");
    if (manifest.Version < 1)
        throw new InvalidOperationException($"'{path}' has no version. Pass --version.");

    return manifest.Version;
}

static string? Option(string[] args, string name)
{
    for (var index = 0; index < args.Length; index++)
    {
        if (!string.Equals(args[index], name, StringComparison.Ordinal))
            continue;

        if (index + 1 >= args.Length || args[index + 1].StartsWith("--", StringComparison.Ordinal))
            throw new InvalidOperationException($"'{name}' needs a value.");

        return args[index + 1];
    }

    return null;
}

static void RejectUnknown(string[] args)
{
    for (var index = 0; index < args.Length; index++)
    {
        var arg = args[index];
        if (arg is "--notes" or "--version")
        {
            index++;
            continue;
        }

        throw new InvalidOperationException($"Unknown argument '{arg}'. {Usage}");
    }
}

sealed class CatalogManifest
{
    public static readonly JsonSerializerOptions ReadOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    public static readonly JsonSerializerOptions WriteOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true,
    };

    public int Version { get; set; }
    public string File { get; set; } = "";
    public string? Notes { get; set; }
}
