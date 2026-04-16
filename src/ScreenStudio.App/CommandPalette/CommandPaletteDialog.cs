using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;

namespace ScreenStudio.App;

internal sealed class CommandPaletteDialog : ContentDialog
{
    private sealed class CommandPaletteListEntry
    {
        public required CommandPaletteItem Item { get; init; }

        public required string DisplayTitle { get; init; }

        public required string DisplaySubtitle { get; init; }
    }

    private readonly Func<IReadOnlyList<CommandPaletteItem>> _itemFactory;
    private readonly AutoSuggestBox _searchBox;
    private readonly ListView _resultsList;
    private readonly TextBlock _emptyStateText;
    private readonly DataTemplate _itemTemplate;
    private IReadOnlyList<CommandPaletteItem> _allItems = Array.Empty<CommandPaletteItem>();
    private List<CommandPaletteListEntry> _filteredEntries = [];

    public bool IsOpen { get; private set; }

    public CommandPaletteDialog(
        string title,
        Func<IReadOnlyList<CommandPaletteItem>> itemFactory)
    {
        _itemFactory = itemFactory;
        Title = title;
        CloseButtonText = "Close";
        DefaultButton = ContentDialogButton.Close;

        _itemTemplate = (DataTemplate)XamlReader.Load(
            """
            <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel Spacing="2" Padding="0,4,0,4">
                    <TextBlock Text="{Binding DisplayTitle}"
                               TextWrapping="WrapWholeWords" />
                    <TextBlock Text="{Binding DisplaySubtitle}"
                               FontSize="12"
                               Foreground="{ThemeResource TextFillColorSecondaryBrush}"
                               TextWrapping="WrapWholeWords" />
                </StackPanel>
            </DataTemplate>
            """);

        _searchBox = new AutoSuggestBox
        {
            PlaceholderText = "Type a command",
            QueryIcon = new SymbolIcon(Symbol.Find),
        };
        _searchBox.TextChanged += OnSearchTextChanged;
        _searchBox.KeyDown += OnSearchBoxKeyDown;

        _resultsList = new ListView
        {
            IsItemClickEnabled = true,
            SelectionMode = ListViewSelectionMode.Single,
            ItemTemplate = _itemTemplate,
            MinHeight = 320,
        };
        _resultsList.ItemClick += OnResultsListItemClick;
        _resultsList.DoubleTapped += OnResultsListDoubleTapped;
        _resultsList.KeyDown += OnResultsListKeyDown;

        _emptyStateText = new TextBlock
        {
            Text = "No matching actions in this window.",
            Visibility = Visibility.Collapsed,
        };

        Content = new StackPanel
        {
            Spacing = 12,
            Width = 560,
            Children =
            {
                _searchBox,
                _resultsList,
                _emptyStateText,
            },
        };

        Opened += OnOpened;
        Closed += OnClosed;
    }

    public async Task ShowPaletteAsync(XamlRoot xamlRoot)
    {
        XamlRoot = xamlRoot;
        RefreshItems();
        await ShowAsync();
    }

    public void RefreshItems()
    {
        _allItems = _itemFactory() ?? Array.Empty<CommandPaletteItem>();
        ApplyFilter(_searchBox.Text);
    }

    private void OnOpened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        IsOpen = true;
        _searchBox.Focus(FocusState.Programmatic);
    }

    private void OnClosed(ContentDialog sender, ContentDialogClosedEventArgs args)
    {
        IsOpen = false;
    }

    private void OnSearchTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
        => ApplyFilter(sender.Text);

    private async void OnSearchBoxKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Enter)
        {
            e.Handled = true;
            await ExecuteSelectedAsync();
        }
        else if (e.Key == Windows.System.VirtualKey.Down)
        {
            if (_resultsList.Items.Count == 0)
                return;

            e.Handled = true;
            _resultsList.SelectedIndex = Math.Max(0, _resultsList.SelectedIndex);
            _resultsList.Focus(FocusState.Programmatic);
        }
    }

    private async void OnResultsListItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is CommandPaletteListEntry entry)
        {
            _resultsList.SelectedItem = entry;
            await ExecuteSelectedAsync();
        }
    }

    private async void OnResultsListDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
        => await ExecuteSelectedAsync();

    private async void OnResultsListKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Enter)
            return;

        e.Handled = true;
        await ExecuteSelectedAsync();
    }

    private void ApplyFilter(string? query)
    {
        _filteredEntries = CommandPaletteMatcher.Filter(_allItems, query)
            .Select(item => new CommandPaletteListEntry
            {
                Item = item,
                DisplayTitle = $"{item.Group} · {item.Title}",
                DisplaySubtitle = item.IsEnabled
                    ? item.Subtitle ?? string.Empty
                    : string.IsNullOrWhiteSpace(item.DisabledReason)
                        ? "Unavailable in the current state."
                        : $"Unavailable: {item.DisabledReason}",
            })
            .ToList();

        _resultsList.ItemsSource = _filteredEntries;
        _emptyStateText.Visibility = _filteredEntries.Count == 0
            ? Visibility.Visible
            : Visibility.Collapsed;

        SelectFirstEnabledEntry();
    }

    private void SelectFirstEnabledEntry()
    {
        if (_filteredEntries.Count == 0)
        {
            _resultsList.SelectedIndex = -1;
            return;
        }

        int enabledIndex = _filteredEntries.FindIndex(entry => entry.Item.IsEnabled);
        _resultsList.SelectedIndex = enabledIndex >= 0 ? enabledIndex : 0;
    }

    private async Task ExecuteSelectedAsync()
    {
        if (_resultsList.SelectedItem is not CommandPaletteListEntry entry || !entry.Item.IsEnabled)
            return;

        Hide();
        await entry.Item.ExecuteAsync();
    }
}
