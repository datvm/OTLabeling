using WebClient.Data;

namespace WebClient.Pages;

public partial class Topics
{
    List<TopicRow> topics = [];
    bool ready;
    string? error;
    bool databaseReady;

    protected override async Task OnInitializedAsync()
    {
        await Databases.EnsureReadyAsync();
        databaseReady = true;
        if (!Databases.IsOpen)
            return;

        try
        {
            topics = (await Db.GetTopicsAsync()).ToList();
            ready = true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
        }
    }
}
