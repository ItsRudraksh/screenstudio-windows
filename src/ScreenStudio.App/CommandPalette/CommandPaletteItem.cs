namespace ScreenStudio.App;

internal sealed class CommandPaletteItem
{
    public required string Id { get; init; }

    public required string Title { get; init; }

    public string? Subtitle { get; init; }

    public required string Group { get; init; }

    public string? Keywords { get; init; }

    public bool IsEnabled { get; init; }

    public string? DisabledReason { get; init; }

    public required Func<Task> ExecuteAsync { get; init; }
}
