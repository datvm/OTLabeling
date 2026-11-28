namespace WebClient.Data;

public sealed class DatabaseManifest
{
    public int Version { get; set; }
    public DateTimeOffset PublishedAt { get; set; }
    public string Notes { get; set; } = "";
    public string File { get; set; } = "";
    public long Bytes { get; set; }
    public string Sha256 { get; set; } = "";
}
