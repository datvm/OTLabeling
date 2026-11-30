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
}

public static class TopicOptionFilter
{
    public static bool TryParse(string? text, TopicRow topic, out TopicOptionRow? option)
    {
        option = null;
        if (string.IsNullOrWhiteSpace(text) || topic.Options.Count == 0)
            return false;

        var trimmed = text.Trim();
        var optionText = trimmed;
        var bar = trimmed.LastIndexOf('|');
        if (bar > 0)
            optionText = trimmed[..bar];

        option = topic.Options.FirstOrDefault(item =>
            item.Text.Equals(optionText, StringComparison.OrdinalIgnoreCase));
        return option is not null;
    }
}
