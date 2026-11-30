namespace WebClient.Data;

public sealed class DatabaseManifest
{
    public int Version { get; set; }
    public DateTimeOffset PublishedAt { get; set; }
    public string Notes { get; set; } = "";
    public string File { get; set; } = "";
    public long Bytes { get; set; }
    public string Sha256 { get; set; } = "";
    public string Encoding { get; set; } = "";
    public string CompressedFile { get; set; } = "";
    public long CompressedBytes { get; set; }
    public string CompressedSha256 { get; set; } = "";
}
