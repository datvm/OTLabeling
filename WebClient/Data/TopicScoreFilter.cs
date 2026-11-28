using System.Globalization;

namespace WebClient.Data;

public static class TopicScoreFilter
{
    public static bool TryNumber(string? text, out double value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var trimmed = text.Trim();
        var parsed = double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
            || double.TryParse(trimmed, NumberStyles.Float, CultureInfo.CurrentCulture, out value);
        return parsed && double.IsFinite(value);
    }

    public static bool TryParse(string? text, out double? min, out double? max)
    {
        min = null;
        max = null;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var trimmed = text.Trim();
        if (trimmed.StartsWith(">=", StringComparison.Ordinal))
            return TryNumber(trimmed[2..], out var low) && Assign(low, null, out min, out max);

        if (trimmed.StartsWith("<=", StringComparison.Ordinal))
            return TryNumber(trimmed[2..], out var high) && Assign(null, high, out min, out max);

        var split = trimmed.IndexOf("..", StringComparison.Ordinal);
        if (split <= 0 || split >= trimmed.Length - 2)
            return false;

        if (!TryNumber(trimmed[..split], out var rangeMin) || !TryNumber(trimmed[(split + 2)..], out var rangeMax))
            return false;

        return Assign(rangeMin, rangeMax, out min, out max);
    }

    public static string? Format(double? min, double? max)
    {
        if (min is double low && max is double high)
            return TopicDisplay.Number(low) + ".." + TopicDisplay.Number(high);

        if (min is double onlyMin)
            return ">=" + TopicDisplay.Number(onlyMin);

        if (max is double onlyMax)
            return "<=" + TopicDisplay.Number(onlyMax);

        return null;
    }

    public static bool Contains(double? min, double? max, double score)
    {
        if (min is null && max is null)
            return false;

        if (min is double low && score < low)
            return false;

        if (max is double high && score > high)
            return false;

        return true;
    }

    public static string Describe(double? min, double? max)
    {
        if (min is double low && max is double high)
            return TopicDisplay.Number(low) + " to " + TopicDisplay.Number(high);

        if (min is double onlyMin)
            return "at least " + TopicDisplay.Number(onlyMin);

        if (max is double onlyMax)
            return "at most " + TopicDisplay.Number(onlyMax);

        return "";
    }

    static bool Assign(double? low, double? high, out double? min, out double? max)
    {
        min = low;
        max = high;
        return true;
    }
}

public static class TopicOptionFilter
{
    public static bool TryParse(
        string? text,
        TopicRow topic,
        out TopicOptionRow? option,
        out double? min,
        out double? max)
    {
        option = null;
        min = null;
        max = null;
        if (string.IsNullOrWhiteSpace(text) || topic.Options.Count == 0)
            return false;

        var trimmed = text.Trim();
        var optionText = trimmed;
        var bar = trimmed.LastIndexOf('|');
        if (bar > 0 && bar < trimmed.Length - 1 && TopicScoreFilter.TryParse(trimmed[(bar + 1)..], out min, out max))
            optionText = trimmed[..bar];
        else
        {
            min = null;
            max = null;
        }

        option = topic.Options.FirstOrDefault(item =>
            item.Text.Equals(optionText, StringComparison.OrdinalIgnoreCase));
        return option is not null;
    }

    public static string Format(string option, double? min, double? max)
    {
        var range = TopicScoreFilter.Format(min, max);
        return range is null ? option : option + "|" + range;
    }

    public static bool Matches(double? min, double? max, double probability)
    {
        if (min is double low && probability < low)
            return false;

        if (max is double high && probability > high)
            return false;

        return true;
    }

    public static string Describe(string option, double? min, double? max)
    {
        var range = TopicScoreFilter.Describe(min, max);
        return range.Length == 0 ? option : option + ", " + range;
    }
}
