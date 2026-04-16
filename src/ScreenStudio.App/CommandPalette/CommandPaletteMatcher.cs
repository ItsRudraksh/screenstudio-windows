namespace ScreenStudio.App;

internal static class CommandPaletteMatcher
{
    public static IReadOnlyList<CommandPaletteItem> Filter(
        IReadOnlyList<CommandPaletteItem> items,
        string? query)
    {
        if (items.Count == 0)
            return items;

        string normalizedQuery = Normalize(query);
        if (normalizedQuery.Length == 0)
        {
            return items
                .OrderBy(item => item.Group, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.Title, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        string[] tokens = normalizedQuery
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        return items
            .Select(item => new
            {
                Item = item,
                Score = Score(item, normalizedQuery, tokens),
            })
            .Where(entry => entry.Score >= 0)
            .OrderBy(entry => entry.Score)
            .ThenBy(entry => entry.Item.Group, StringComparer.OrdinalIgnoreCase)
            .ThenBy(entry => entry.Item.Title, StringComparer.OrdinalIgnoreCase)
            .Select(entry => entry.Item)
            .ToArray();
    }

    private static int Score(CommandPaletteItem item, string normalizedQuery, IReadOnlyList<string> tokens)
    {
        string title = Normalize(item.Title);
        string subtitle = Normalize(item.Subtitle);
        string group = Normalize(item.Group);
        string keywords = Normalize(item.Keywords);
        string haystack = string.Join(' ', [title, subtitle, group, keywords]);

        if (!tokens.All(token => haystack.Contains(token, StringComparison.Ordinal)))
            return -1;

        if (title.StartsWith(normalizedQuery, StringComparison.Ordinal))
            return 0;

        if (title.Contains(normalizedQuery, StringComparison.Ordinal))
            return 1;

        if (group.StartsWith(normalizedQuery, StringComparison.Ordinal))
            return 2;

        if (tokens.All(token => title.Contains(token, StringComparison.Ordinal)))
            return 3;

        if (subtitle.Contains(normalizedQuery, StringComparison.Ordinal))
            return 4;

        if (keywords.Contains(normalizedQuery, StringComparison.Ordinal))
            return 5;

        return 6;
    }

    private static string Normalize(string? value)
        => string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : value.Trim().ToLowerInvariant();
}
