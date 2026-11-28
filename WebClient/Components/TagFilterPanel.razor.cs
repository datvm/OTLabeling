using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using WebClient.Components;
using WebClient.Data;

namespace WebClient.Components;

public partial class TagFilterPanel
{
    static readonly string[] Testaments = [BibleBookRow.OldTestament, BibleBookRow.NewTestament];
    // TopicAnswerSql has no numeric Noul cutoff. No is <= 0.3, Yes is >= 0.7, and Ambiguous is between. 0.5 is inside Ambiguous.
    const double NoulNo = 0.3;
    const double NoulYes = 0.7;
    const double NoulAmbiguous = 0.5;

    static readonly string[] YesNoChoices = ["Yes", "No", "None"];
    static readonly string[] AmbiguousChoices = ["Yes", "No", "Ambiguous", "None"];
    readonly Dictionary<string, string> noulSliderText = new(StringComparer.OrdinalIgnoreCase);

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
    public bool IncludeAmbiguous { get; set; }

    [Parameter]
    public bool ShowCountNote { get; set; } = true;

    [Parameter]
    public bool TopicSlider { get; set; }

    IReadOnlyList<string> TopicChoices => IncludeAmbiguous ? AmbiguousChoices : YesNoChoices;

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
        {
            return IncludeAmbiguous
                ? "Yes, No, or Ambiguous keeps verses with that answer. None leaves the topic out. Each chosen topic must match."
                : "Yes or No keeps verses with that answer. None leaves the topic out. Each chosen topic must match.";
        }

        var parts = new List<string>();
        if (kinds.Contains(TopicKinds.Noul))
        {
            parts.Add(IncludeAmbiguous
                ? "Yes, No, or Ambiguous keeps verses with that Noul answer."
                : "Yes or No keeps verses with that Noul answer.");
        }

        if (kinds.Contains(TopicKinds.Score) || kinds.Contains(TopicKinds.Choice))
            parts.Add("An option keeps verses by that option's probability, from 0 to 1. At least and at most limit it.");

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

        if (kinds.Contains(TopicKinds.Score) || kinds.Contains(TopicKinds.Choice))
            parts.Add("Score and Choice follow the options in order. At least and at most limit that option's probability, from 0 to 1.");

        parts.Add("None leaves the topic out. Each chosen topic must match.");
        return string.Join(' ', parts);
    }

    string NoulSliderHelp()
    {
        var no = TopicDisplay.Number(NoulNo);
        var yes = TopicDisplay.Number(NoulYes);
        if (!IncludeAmbiguous)
            return "Drag from 0 to 1. No is " + no + " or below and Yes is " + yes + " or above. The buttons set " + no + " and " + yes + ".";

        var middle = TopicDisplay.Number(NoulAmbiguous);
        return "Drag from 0 to 1. No is " + no + " or below, Ambiguous is between " + no + " and " + yes + ", and Yes is " + yes + " or above. The buttons set " + no + ", " + middle + ", and " + yes + ".";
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

    string ProbabilityBound(TopicRow topic, bool minimum)
    {
        if (!Selection.TopicAnswers.TryGetValue(topic.Code, out var stored))
            return "";

        if (!TopicOptionFilter.TryParse(stored, topic, out _, out var min, out var max))
            return "";

        var value = minimum ? min : max;
        return value is double number ? TopicDisplay.Number(number) : "";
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

        double? min = null;
        double? max = null;
        if (Selection.TopicAnswers.TryGetValue(topic.Code, out var stored))
            TopicOptionFilter.TryParse(stored, topic, out _, out min, out max);

        Selection.TopicAnswers[topic.Code] = TopicOptionFilter.Format(option.Text, min, max);
        Changed.InvokeAsync();
    }

    void SetProbabilityBound(TopicRow topic, bool minimum, ChangeEventArgs change)
    {
        if (!Selection.TopicAnswers.TryGetValue(topic.Code, out var stored))
            return;

        if (!TopicOptionFilter.TryParse(stored, topic, out var option, out var min, out var max) || option is null)
            return;

        var text = change.Value?.ToString() ?? "";
        if (text.Trim().Length == 0)
        {
            if (minimum)
                min = null;
            else
                max = null;
        }
        else if (!TopicScoreFilter.TryNumber(text, out var number))
        {
            return;
        }
        else if (minimum)
        {
            min = number;
        }
        else
        {
            max = number;
        }

        Selection.TopicAnswers[topic.Code] = TopicOptionFilter.Format(option.Text, min, max);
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

    static string ValueButtonClass(bool selected) =>
        selected ? "btn btn-outline-secondary btn-sm active" : "btn btn-outline-secondary btn-sm";

    string SliderReadout(TopicRow topic)
    {
        if (topic.Kind == TopicKinds.Noul)
        {
            var answer = TopicChoice(topic.Code);
            if (answer == "None")
                return "None";

            return TopicDisplay.Number(NoulShown(topic.Code)) + " " + answer;
        }

        if (topic.Kind is TopicKinds.Score or TopicKinds.Choice)
        {
            var selected = SelectedOption(topic);
            if (selected == "None")
                return "None";

            for (var index = 0; index < topic.Options.Count; index++)
            {
                if (topic.Options[index].Text.Equals(selected, StringComparison.OrdinalIgnoreCase))
                    return OptionLabel(topic, index);
            }
        }

        return TopicChoice(topic.Code);
    }

    string NoulSliderValue(string code)
    {
        var answer = TopicChoice(code);
        if (noulSliderText.TryGetValue(code, out var text)
            && TopicScoreFilter.TryNumber(text, out var position)
            && position is >= 0 and <= 1
            && (answer == "None" || NoulBucket(position) == answer))
            return text;

        var fallback = answer == "None"
            ? (IncludeAmbiguous ? NoulAmbiguous : NoulNo)
            : NoulCanonical(answer);
        return TopicDisplay.Number(fallback);
    }

    double NoulShown(string code)
    {
        var text = NoulSliderValue(code);
        return TopicScoreFilter.TryNumber(text, out var position) ? position : NoulAmbiguous;
    }

    void SetNoul(string code, string answer)
    {
        if (answer == "None")
        {
            SetTopic(code, "None");
            return;
        }

        noulSliderText[code] = TopicDisplay.Number(NoulCanonical(answer));
        SetTopic(code, answer);
    }

    void SlideNoul(string code, ChangeEventArgs change)
    {
        var text = change.Value?.ToString() ?? "";
        if (!TopicScoreFilter.TryNumber(text, out var position))
            return;

        if (position < 0)
        {
            position = 0;
            text = "0";
        }
        else if (position > 1)
        {
            position = 1;
            text = "1";
        }

        noulSliderText[code] = text;
        var answer = NoulBucket(position);
        if (TopicChoice(code) != answer)
            SetTopic(code, answer);
    }

    string NoulBucket(double position)
    {
        if (position <= NoulNo)
            return "No";

        if (position >= NoulYes)
            return "Yes";

        if (!IncludeAmbiguous)
            return position < NoulAmbiguous ? "No" : "Yes";

        return "Ambiguous";
    }

    static double NoulCanonical(string answer) => answer switch
    {
        "No" => NoulNo,
        "Yes" => NoulYes,
        _ => NoulAmbiguous,
    };

    string LevelMin(TopicRow topic)
    {
        LevelRange(topic, out var min, out _);
        return min.ToString(CultureInfo.InvariantCulture);
    }

    string LevelMax(TopicRow topic)
    {
        LevelRange(topic, out _, out var max);
        return max.ToString(CultureInfo.InvariantCulture);
    }

    string LevelValue(TopicRow topic)
    {
        LevelRange(topic, out var min, out _);
        var selected = SelectedOption(topic);
        if (selected != "None")
        {
            foreach (var option in topic.Options)
            {
                if (option.Text.Equals(selected, StringComparison.OrdinalIgnoreCase))
                    return option.SortOrder.ToString(CultureInfo.InvariantCulture);
            }
        }

        return min.ToString(CultureInfo.InvariantCulture);
    }

    static void LevelRange(TopicRow topic, out int min, out int max)
    {
        min = 0;
        max = 0;
        if (topic.Options.Count == 0)
            return;

        min = topic.Options[0].SortOrder;
        max = min;
        for (var index = 1; index < topic.Options.Count; index++)
        {
            var sort = topic.Options[index].SortOrder;
            if (sort < min)
                min = sort;
            if (sort > max)
                max = sort;
        }
    }

    void SlideLevel(TopicRow topic, ChangeEventArgs change)
    {
        if (topic.Options.Count == 0 || !TopicScoreFilter.TryNumber(change.Value?.ToString(), out var raw))
            return;

        var target = (int)Math.Round(raw, MidpointRounding.AwayFromZero);
        TopicOptionRow? best = null;
        var bestDistance = int.MaxValue;
        foreach (var option in topic.Options)
        {
            var distance = Math.Abs(option.SortOrder - target);
            if (distance < bestDistance)
            {
                best = option;
                bestDistance = distance;
            }
        }

        if (best is null || SelectedOption(topic).Equals(best.Text, StringComparison.OrdinalIgnoreCase))
            return;

        SetOption(topic, best.Text);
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
