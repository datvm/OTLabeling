using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using WebClient.Components;
using WebClient.Data;

namespace WebClient.Pages;

public partial class Database
{
    bool ready;
    string? actionError;

    protected override async Task OnInitializedAsync()
    {
        Databases.Changed += OnChanged;
        await Databases.EnsureReadyAsync();
        ready = true;
    }

    async Task DownloadAsync()
    {
        actionError = null;
        try
        {
            await Databases.DownloadAsync();
        }
        catch (Exception ex)
        {
            actionError = ex.Message;
        }
    }

    async Task RemoveAsync()
    {
        actionError = null;
        try
        {
            await Databases.RemoveAsync();
        }
        catch (Exception ex)
        {
            actionError = ex.Message;
        }
    }

    static bool HasPublished(DatabaseManifest manifest) => manifest.PublishedAt != default;

    static bool HasNotes(DatabaseManifest manifest) => !string.IsNullOrWhiteSpace(manifest.Notes);

    static string SizeText(long bytes) => $"{bytes / 1048576.0:0.0} MB";

    static string WhenText(DateTimeOffset time) => time.ToUniversalTime().ToString("yyyy-MM-dd HH:mm") + " UTC";

    void OnChanged() => _ = InvokeAsync(StateHasChanged);

    public void Dispose() => Databases.Changed -= OnChanged;

}
