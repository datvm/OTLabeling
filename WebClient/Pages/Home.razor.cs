using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using WebClient.Components;
using WebClient.Data;

namespace WebClient.Pages;

public partial class Home
{
    List<BookOrderRow>? orders;
    List<BibleBookRow>? books;
    string selectedOrder = LabelingDatabase.DefaultBookOrderCode;
    string? error;
    int loadVersion;
    bool databaseReady;

    static readonly (string Title, string Testament)[] BookSections =
    [
        ("Old Testament", BibleBookRow.OldTestament),
        ("New Testament", BibleBookRow.NewTestament),
    ];

    protected override async Task OnInitializedAsync()
    {
        await Databases.EnsureReadyAsync();
        databaseReady = true;
        if (!Databases.IsOpen)
            return;

        try
        {
            orders = (await Db.GetBookOrdersAsync()).ToList();
            var english = orders.FirstOrDefault(order => order.Code == LabelingDatabase.DefaultBookOrderCode);
            selectedOrder = english?.Code ?? orders.FirstOrDefault()?.Code ?? selectedOrder;
            await LoadBooksAsync();
        }
        catch (Exception ex)
        {
            error = ex.Message;
        }
    }

    async Task LoadBooksAsync()
    {
        var version = ++loadVersion;
        try
        {
            var rows = await Db.GetBooksAsync(selectedOrder);
            if (version != loadVersion)
                return;

            books = rows.ToList();
            error = null;
        }
        catch (Exception ex)
        {
            if (version != loadVersion)
                return;

            books = null;
            error = ex.Message;
        }
    }

}
