using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using WebClient.Data;

namespace WebClient.Components;

public partial class TagFilterPanel
{
    static readonly string[] Testaments = [BibleBookRow.OldTestament, BibleBookRow.NewTestament];
    // TopicAnswerSql: No is <= 0.3, Yes is >= 0.7, and the middle band is between.
    const double NoulNo = 0.3;
    const double NoulYes = 0.7;

    static readonly string[] TopicChoices = ["Yes", "No", "None"];

    [Parameter, EditorRequired]
    public TagFilterSelection Selection { get; set; } = null!;

    [Parameter, EditorRequired]
    public TagCatalog Catalog { get; set; } = null!;

    [Parameter, EditorRequired]
    public TopicCatalog Topics { get; set; } = null!;

    [Parameter]
    public EventCallback Changed { get; set; }

    [Parameter]
    public EventCallback Cleared { get; set; }

    [Parameter]
    public bool ShowKeyword { get; set; } = true;

    [Parameter]
    public bool ShowCountNote { get; set; } = true;

    [Parameter]
    public bool TopicSlider { get; set; }

    string TagHint()
    {
        var match = Selection.MatchAnyTag
            ? "Any selected tag may be on the verse."
            : "Every selected tag must be on the verse.";
        if (!ShowCountNote)
            return match + " A selected tag includes its descendants.";

        return match + " A tag stays when it shares those verses. The number is the count of those verses.";
    }

    string TopicHelp() => TopicSlider ? SliderTopicHelp() : RadioTopicHelp();

    string RadioTopicHelp()
    {
        var kinds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var topic in Topics.Topics)
            kinds.Add(topic.Kind);

        if (kinds.Count == 1 && kinds.Contains(TopicKinds.Noul))
            return "Yes or No keeps verses with that answer. None leaves the topic out. Each chosen topic must match.";

        var parts = new List<string>();
        if (kinds.Contains(TopicKinds.Noul))
            parts.Add("Yes or No keeps verses with that Noul answer.");

        if (kinds.Contains(TopicKinds.Score))
            parts.Add("A Score option keeps verses where that level is the winner.");

        if (kinds.Contains(TopicKinds.Choice))
            parts.Add("A Choice option keeps verses whose winning choice is that option.");

        parts.Add("None leaves the topic out. Each chosen topic must match.");
        return string.Join(' ', parts);
    }

    string SliderTopicHelp()
    {
        var kinds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var topic in Topics.Topics)
            kinds.Add(topic.Kind);

        var parts = new List<string> { "Drag the slider or press a button." };
        if (kinds.Contains(TopicKinds.Noul))
            parts.Add(NoulSliderHelp());

        if (kinds.Contains(TopicKinds.Score))
            parts.Add("Score follows the levels in order and keeps verses where that level is the winner.");

        if (kinds.Contains(TopicKinds.Choice))
            parts.Add("Choice follows the options in order and keeps verses whose winning choice is that option.");

        parts.Add("None leaves the topic out. Each chosen topic must match.");
        return string.Join(' ', parts);
    }

    string NoulSliderHelp()
    {
        var no = TopicDisplay.Number(NoulNo);
        var yes = TopicDisplay.Number(NoulYes);
        return "Drag from 0 to 1. No is " + no + " or below, values between " + no + " and " + yes + " keep the middle answers, and Yes is " + yes + " or above. The buttons set " + no + " and " + yes + ".";
    }

    List<BibleBookRow> SelectedBooks() =>
        Catalog.Books.Where(book => Selection.BookIds.Contains(book.Id)).ToList();

    void ToggleBooks() => Selection.BooksOpen = !Selection.BooksOpen;

    void ToggleTopics() => Selection.TopicsOpen = !Selection.TopicsOpen;

    List<TopicRow> ChosenTopics() =>
        Topics.Topics.Where(topic => Selection.TopicAnswers.ContainsKey(topic.Code)).ToList();

    void OnKeyword() => Changed.InvokeAsync();

    bool TestamentSelected(List<int> bookIds) =>
        bookIds.Count > 0 && bookIds.TrueForAll(Selection.BookIds.Contains);

    void SetBook(int bookId, ChangeEventArgs change)
    {
        if (change.Value is true)
            Selection.BookIds.Add(bookId);
        else
            Selection.BookIds.Remove(bookId);

        Changed.InvokeAsync();
    }

    void SetTestament(List<int> bookIds, ChangeEventArgs change)
    {
        if (change.Value is true)
        {
            foreach (var bookId in bookIds)
                Selection.BookIds.Add(bookId);
        }
        else
        {
            foreach (var bookId in bookIds)
                Selection.BookIds.Remove(bookId);
        }

        Changed.InvokeAsync();
    }

    void RemoveBook(int bookId)
    {
        Selection.BookIds.Remove(bookId);
        Changed.InvokeAsync();
    }

    string TopicChoice(string code) =>
        Selection.TopicAnswers.TryGetValue(code, out var answer) ? answer : "None";

    string TopicChoiceLabel(TopicRow topic)
    {
        var choice = TopicChoice(topic.Code);
        if (topic.Kind is TopicKinds.Score or TopicKinds.Choice
            && TopicOptionFilter.TryParse(choice, topic, out var option, out var min, out var max)
            && option is not null)
            return TopicOptionFilter.Describe(option.Text, min, max);

        return choice;
    }

    static string OptionLabel(TopicRow topic, int index)
    {
        var option = topic.Options[index];
        if (topic.Kind == TopicKinds.Score)
            return option.SortOrder.ToString(System.Globalization.CultureInfo.InvariantCulture) + ". " + option.Text;

        return option.Text;
    }

    string SelectedOption(TopicRow topic)
    {
        if (!Selection.TopicAnswers.TryGetValue(topic.Code, out var stored))
            return "None";

        if (!TopicOptionFilter.TryParse(stored, topic, out var option, out _, out _) || option is null)
            return "None";

        return option.Text;
    }

    void SetOption(TopicRow topic, string choice)
    {
        if (choice == "None")
        {
            Selection.TopicAnswers.Remove(topic.Code);
            Changed.InvokeAsync();
            return;
        }

        var option = topic.Options.FirstOrDefault(item =>
            item.Text.Equals(choice, StringComparison.OrdinalIgnoreCase));
        if (option is null)
            return;

        Selection.TopicAnswers[topic.Code] = option.Text;
        Changed.InvokeAsync();
    }

    void RemoveTopic(string code) => SetTopic(code, "None");

    void SetTopic(string code, string choice)
    {
        if (choice == "None")
            Selection.TopicAnswers.Remove(code);
        else
            Selection.TopicAnswers[code] = choice;

        Changed.InvokeAsync();
    }

    string SliderChoice(TopicRow topic) =>
        topic.Kind is TopicKinds.Score or TopicKinds.Choice ? SelectedOption(topic) : TopicChoice(topic.Code);

    void OnTopicSlider(TopicRow topic, TopicSliderValue value)
    {
        if (value.Choice == "None")
        {
            Selection.TopicAnswers.Remove(topic.Code);
            Changed.InvokeAsync();
            return;
        }

        if (topic.Kind == TopicKinds.Noul)
        {
            Selection.TopicAnswers[topic.Code] = value.Choice;
            Changed.InvokeAsync();
            return;
        }

        Selection.TopicAnswers[topic.Code] = value.Choice;
        Changed.InvokeAsync();
    }

    void SetMatch(bool matchAny)
    {
        if (Selection.MatchAnyTag == matchAny)
            return;

        Selection.MatchAnyTag = matchAny;
        Changed.InvokeAsync();
    }

    void PickTag(int id)
    {
        if (!Selection.TagIds.Contains(id))
            Selection.TagIds.Add(id);

        Selection.TagQuery = "";
        Selection.Suggestions = [];
        Changed.InvokeAsync();
    }

    void RemoveTag(int id)
    {
        Selection.TagIds.Remove(id);
        Changed.InvokeAsync();
    }

    void OnTagQuery() => Selection.RefreshSuggestions(Catalog);

    void OnTagKeyDown(KeyboardEventArgs key)
    {
        if (key.Key == "Escape")
        {
            Selection.TagQuery = "";
            Selection.Suggestions = [];
            return;
        }

        if (key.Key == "Enter" && Selection.Suggestions.Count > 0)
            PickTag(Selection.Suggestions[0].Id);
    }

    void OnCleared() => Cleared.InvokeAsync();

}
