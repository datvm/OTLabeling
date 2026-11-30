namespace WebClient.Data;

public sealed class SqlTableResult
{
    public List<string> Columns { get; set; } = [];
    public List<List<string?>> Rows { get; set; } = [];
    public bool Truncated { get; set; }
}
