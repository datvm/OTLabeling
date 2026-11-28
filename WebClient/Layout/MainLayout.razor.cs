using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using WebClient.Components;
using WebClient.Data;

namespace WebClient.Layout;

public partial class MainLayout
{
    protected override void OnInitialized()
    {
        Database.QueryingChanged += OnQueryingChanged;
    }

    protected override Task OnInitializedAsync() => Databases.EnsureReadyAsync();

    void OnQueryingChanged() => StateHasChanged();

    public void Dispose() => Database.QueryingChanged -= OnQueryingChanged;

}
