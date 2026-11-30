using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using WebClient.Components;
using WebClient.Data;

namespace WebClient.Components;

public partial class VerseRow
{
    [Parameter, EditorRequired]
    public int VerseNumber { get; set; }

    [Parameter, EditorRequired]
    public string Text { get; set; } = "";

    [Parameter]
    public IReadOnlyList<List<VerseTagRef>> Tags { get; set; } = [];

    [Parameter]
    public IReadOnlyList<VerseTopicChip> Topics { get; set; } = [];

    [Parameter]
    public bool ShowTopics { get; set; } = true;

    [Parameter]
    public int? ActiveTagId { get; set; }

    [Parameter]
    public Func<int, string>? TagLink { get; set; }

    [Parameter]
    public bool GroupParents { get; set; }

    [Parameter]
    public TagIndex? Index { get; set; }

    [Parameter]
    public IReadOnlyDictionary<int, VerseTagRow>? TagsById { get; set; }

    string TagHref(int id) => TagLink?.Invoke(id) ?? $"tags/{id}";

    string TagClass(int id) =>
        id == ActiveTagId ? "verse-tag is-current" : "verse-tag";

    static string TopicClass(VerseTopicChip topic) =>
        topic.Kind == TopicKinds.Noul && topic.Answer == "Yes"
            ? "verse-topic is-yes"
            : "verse-topic";

    static string TopicText(VerseTopicChip topic)
    {
        if (topic.Kind == TopicKinds.Noul && topic.Answer.Length > 0)
            return topic.Label + " " + topic.Answer;

        return topic.Label;
    }

}
