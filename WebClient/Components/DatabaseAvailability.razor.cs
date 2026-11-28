using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using WebClient.Components;
using WebClient.Data;

namespace WebClient.Components;

public partial class DatabaseAvailability
{
    [Parameter]
    public bool Ready { get; set; }

}
