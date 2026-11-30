using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using WebClient.Data;

namespace WebClient.Pages;

public partial class Sql
{
    const string DefaultSql =
        """
        SELECT name, type
        FROM sqlite_master
        WHERE name NOT LIKE 'sqlite_%'
        ORDER BY type, name
        """;

    IReadOnlyList<SqlTableResult>? tables;
    IReadOnlyList<string>? appliedQueries;
    bool databaseReady;
    bool running;
    string? runError;
    string? copyMessage;

    [SupplyParameterFromQuery(Name = AnalyzeShare.QueryKey)]
    public string[]? RequestedQueries { get; set; }

    string Statement { get; set; } = "";

    protected override async Task OnInitializedAsync()
    {
        await Databases.EnsureReadyAsync();
        databaseReady = true;
        if (!Databases.IsOpen)
            return;

        if (AnalyzeShare.Queries(RequestedQueries).Count > 0)
            return;

        Statement = DefaultSql;
    }

    protected override Task OnParametersSetAsync() => ApplyRequestedQueryAsync();

    async Task ApplyRequestedQueryAsync()
    {
        if (!databaseReady || !Databases.IsOpen)
            return;

        var requested = AnalyzeShare.Queries(RequestedQueries);
        if (requested.Count == 0)
        {
            appliedQueries = null;
            return;
        }

        if (AnalyzeShare.Same(appliedQueries, requested))
            return;

        if (running)
            return;

        appliedQueries = requested;
        foreach (var statement in requested)
        {
            Statement = statement;
            await Run();
            if (runError is not null)
                break;
        }
    }

    async Task OnSqlKey(KeyboardEventArgs key)
    {
        if (key.Key != "Enter" || (!key.CtrlKey && !key.MetaKey))
            return;

        await Run();
    }

    async Task Run()
    {
        if (running)
            return;

        runError = null;
        copyMessage = null;
        tables = null;
        if (string.IsNullOrWhiteSpace(Statement))
        {
            runError = "Enter a SQLite statement.";
            return;
        }

        running = true;
        try
        {
            tables = await Db.QueryTableAsync(Statement);
        }
        catch (Exception ex)
        {
            runError = ex.Message;
        }
        finally
        {
            running = false;
        }

        if (!AnalyzeShare.Same(appliedQueries, AnalyzeShare.Queries(RequestedQueries)))
            await ApplyRequestedQueryAsync();
    }

    string ShareUrl()
    {
        IReadOnlyList<string> sqls = string.IsNullOrWhiteSpace(Statement) ? [] : [Statement];
        return Nav.ToAbsoluteUri(AnalyzeShare.Path("sql", sqls)).AbsoluteUri;
    }

    async Task CopyShareUrl()
    {
        try
        {
            await Js.InvokeVoidAsync("appDb.copyText", ShareUrl());
            copyMessage = "Copied.";
        }
        catch (Exception ex)
        {
            copyMessage = ex.Message;
        }
    }

    static string RowCountText(SqlTableResult table)
    {
        if (table.Columns.Count == 0)
            return "The statement completed.";

        var count = table.Rows.Count.ToString(CultureInfo.InvariantCulture);
        return table.Truncated
            ? "Showing the first " + count + " rows."
            : count + " rows";
    }

    static string? ValueAt(List<string?> row, int index)
        => index < row.Count ? row[index] : null;
}
