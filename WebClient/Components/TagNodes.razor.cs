using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using WebClient.Components;
using WebClient.Data;

namespace WebClient.Components;

public partial class TagNodes
{
    [Parameter]
    public IReadOnlyList<VerseTagRow> Nodes { get; set; } = [];

    [Parameter]
    public IReadOnlyDictionary<int, List<VerseTagRow>> ChildrenByParent { get; set; } = new Dictionary<int, List<VerseTagRow>>();

    [Parameter]
    public string PathPrefix { get; set; } = "";

    [Parameter]
    public Func<string, bool> IsOpen { get; set; } = _ => false;

    [Parameter]
    public EventCallback<string> OnToggle { get; set; }

    [Parameter]
    public Func<int, string> LinkFor { get; set; } = static id => $"tags/{id}";

    EventCallback PanelToggle(string path) =>
        EventCallback.Factory.Create(this, () => OnToggle.InvokeAsync(path));

    List<VerseTagRow> ChildrenOf(VerseTagRow tag) =>
        ChildrenIn(PathPrefix, tag.Id);

    List<VerseTagRow> ChildrenIn(string parentPath, int tagId)
    {
        if (PanelPath.Contains(parentPath, tagId))
            return [];

        return ChildrenByParent.TryGetValue(tagId, out var children) ? children : [];
    }

    bool HasDirectLeaf(IReadOnlyList<VerseTagRow> children, string path)
    {
        foreach (var child in children)
        {
            if (ChildrenIn(path, child.Id).Count == 0)
                return true;
        }

        return false;
    }

    bool LeavesCounted(IReadOnlyList<VerseTagRow> children, string path)
    {
        foreach (var child in children)
        {
            if (ChildrenIn(path, child.Id).Count == 0 && !child.CountKnown)
                return false;
        }

        return true;
    }

    string VerseTotal(IReadOnlyList<VerseTagRow> children, string path)
    {
        var total = 0;
        var more = false;
        foreach (var child in children)
        {
            if (ChildrenIn(path, child.Id).Count > 0)
            {
                more = true;
                continue;
            }

            total += child.VerseCount;
        }

        var number = total.ToString(CultureInfo.InvariantCulture);
        if (more)
            number += "+";

        return number + " verses";
    }

    static string Subtags(int count) =>
        count.ToString(CultureInfo.InvariantCulture) + " subtags";

    static string LeafVerses(VerseTagRow tag) =>
        tag.VerseCount.ToString(CultureInfo.InvariantCulture) + " verses";

    static int Depth(string prefix)
    {
        if (string.IsNullOrEmpty(prefix))
            return 0;

        var depth = 0;
        foreach (var character in prefix)
        {
            if (character == '/')
                depth++;
        }

        return depth;
    }

}
