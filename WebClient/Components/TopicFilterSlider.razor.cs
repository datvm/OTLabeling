using System.Globalization;
using Microsoft.AspNetCore.Components;
using WebClient.Data;

namespace WebClient.Components;

public partial class TopicFilterSlider
{
    // TopicAnswerSql: No is <= 0.3, Yes is >= 0.7, and the middle band is between.
    const double NoulNo = 0.3;
    const double NoulYes = 0.7;
    const double NoulMiddle = 0.5;

    string? noulSliderText;

    [Parameter, EditorRequired]
    public TopicRow Topic { get; set; } = null!;

    [Parameter]
    public string Choice { get; set; } = "None";

    [Parameter]
    public bool ShowNone { get; set; } = true;

    [Parameter]
    public bool ShowHeading { get; set; } = true;

    [Parameter]
    public string ControlId { get; set; } = "";

    [Parameter]
    public EventCallback<TopicSliderValue> ValueChanged { get; set; }

    string BaseId => ControlId.Length > 0
        ? ControlId
        : "topic-" + Topic.Id.ToString(CultureInfo.InvariantCulture);

    string SliderId => BaseId + "-slider";

    bool ChoiceEquals(string selected) =>
        Choice.Equals(selected, StringComparison.OrdinalIgnoreCase);

    static string ValueButtonClass(bool selected) =>
        selected ? "btn btn-outline-secondary btn-sm active" : "btn btn-outline-secondary btn-sm";

    string OptionLabel(int index)
    {
        var option = Topic.Options[index];
        if (Topic.Kind == TopicKinds.Score)
            return option.SortOrder.ToString(CultureInfo.InvariantCulture) + ". " + option.Text;

        return option.Text;
    }

    string Readout()
    {
        if (Topic.Kind == TopicKinds.Noul)
        {
            if (Choice == "None")
                return "None";

            return TopicDisplay.Number(NoulShown()) + " " + Choice;
        }

        if (Topic.Kind is TopicKinds.Score or TopicKinds.Choice)
        {
            if (Choice == "None")
                return "None";

            for (var index = 0; index < Topic.Options.Count; index++)
            {
                if (Topic.Options[index].Text.Equals(Choice, StringComparison.OrdinalIgnoreCase))
                    return OptionLabel(index);
            }
        }

        return Choice;
    }

    string NoulSliderValue()
    {
        if (noulSliderText is not null
            && TopicScoreFilter.TryNumber(noulSliderText, out var position)
            && position is >= 0 and <= 1
            && (Choice == "None" || NoulBucket(position) == Choice))
            return noulSliderText;

        var fallback = Choice == "None" ? NoulMiddle : NoulCanonical(Choice);
        return TopicDisplay.Number(fallback);
    }

    double NoulShown()
    {
        var text = NoulSliderValue();
        return TopicScoreFilter.TryNumber(text, out var position) ? position : NoulMiddle;
    }

    Task SetNoul(string answer)
    {
        noulSliderText = answer == "None" ? null : TopicDisplay.Number(NoulCanonical(answer));
        return Raise(answer);
    }

    Task SlideNoul(ChangeEventArgs change)
    {
        var text = change.Value?.ToString() ?? "";
        if (!TopicScoreFilter.TryNumber(text, out var position))
            return Task.CompletedTask;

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

        noulSliderText = text;
        var answer = NoulBucket(position);
        return Choice == answer ? Task.CompletedTask : Raise(answer);
    }

    static string NoulBucket(double position)
    {
        if (position <= NoulNo)
            return "No";

        if (position >= NoulYes)
            return "Yes";

        return "Ambiguous";
    }

    static double NoulCanonical(string answer) => answer switch
    {
        "No" => NoulNo,
        "Yes" => NoulYes,
        _ => NoulMiddle,
    };

    string LevelMin()
    {
        LevelRange(out var min, out _);
        return min.ToString(CultureInfo.InvariantCulture);
    }

    string LevelMax()
    {
        LevelRange(out _, out var max);
        return max.ToString(CultureInfo.InvariantCulture);
    }

    string LevelValue()
    {
        LevelRange(out var min, out _);
        if (Choice != "None")
        {
            foreach (var option in Topic.Options)
            {
                if (option.Text.Equals(Choice, StringComparison.OrdinalIgnoreCase))
                    return option.SortOrder.ToString(CultureInfo.InvariantCulture);
            }
        }

        return min.ToString(CultureInfo.InvariantCulture);
    }

    void LevelRange(out int min, out int max)
    {
        min = 0;
        max = 0;
        if (Topic.Options.Count == 0)
            return;

        min = Topic.Options[0].SortOrder;
        max = min;
        for (var index = 1; index < Topic.Options.Count; index++)
        {
            var sort = Topic.Options[index].SortOrder;
            if (sort < min)
                min = sort;
            if (sort > max)
                max = sort;
        }
    }

    Task SlideLevel(ChangeEventArgs change)
    {
        if (Topic.Options.Count == 0 || !TopicScoreFilter.TryNumber(change.Value?.ToString(), out var raw))
            return Task.CompletedTask;

        var target = (int)Math.Round(raw, MidpointRounding.AwayFromZero);
        TopicOptionRow? best = null;
        var bestDistance = int.MaxValue;
        foreach (var option in Topic.Options)
        {
            var distance = Math.Abs(option.SortOrder - target);
            if (distance < bestDistance)
            {
                best = option;
                bestDistance = distance;
            }
        }

        if (best is null || Choice.Equals(best.Text, StringComparison.OrdinalIgnoreCase))
            return Task.CompletedTask;

        return SetOption(best.Text);
    }

    Task SetOption(string choice)
    {
        if (choice == "None")
            return Raise("None");

        if (Choice.Equals(choice, StringComparison.OrdinalIgnoreCase))
            return Task.CompletedTask;

        return Raise(choice);
    }

    Task Raise(string choice) =>
        ValueChanged.InvokeAsync(new TopicSliderValue
        {
            Choice = choice,
        });
}

public sealed class TopicSliderValue
{
    public string Choice { get; init; } = "None";
}
