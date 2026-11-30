using WebClient.Data;
using Xunit;

namespace WebClient.Tests;

public sealed class AnalyzeShareTests
{
    [Fact]
    public void Path_Empty_IsPage()
    {
        Assert.Equal("analyze", AnalyzeShare.Path([]));
        Assert.Equal("sql", AnalyzeShare.Path("sql", []));
    }

    [Fact]
    public void Path_SqlPage_RoundTripsQuery()
    {
        const string sql = "SELECT name, type FROM sqlite_master";
        var path = AnalyzeShare.Path("sql", [sql]);
        Assert.StartsWith("sql?query=", path, StringComparison.Ordinal);

        var encoded = Uri.UnescapeDataString(path["sql?query=".Length..]);
        var queries = AnalyzeShare.Queries([encoded]);
        Assert.Equal(["SELECT name,type FROM sqlite_master"], queries);
    }

    [Fact]
    public void Queries_SkipsBlankValues()
    {
        Assert.Empty(AnalyzeShare.Queries(null));
        Assert.Empty(AnalyzeShare.Queries(["", "  "]));
    }
}
