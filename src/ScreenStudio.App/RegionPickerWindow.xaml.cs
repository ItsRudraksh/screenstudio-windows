using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using ScreenStudio.Core.Export;
using ScreenStudio.Core.Models;
using ScreenStudio.Core.Session;
using Windows.Foundation;

namespace ScreenStudio.App;

internal sealed partial class RegionPickerWindow : Window
{
    private const int MinimumSelectionPixels = 32;

    private readonly DisplayMonitorSnapshot _targetDisplay;
    private readonly Int32Rect _virtualBounds;
    private readonly OutputRectF? _initialRegion;
    private readonly string? _backgroundImagePath;
    private readonly TaskCompletionSource<RegionPickerResult> _completionSource = new();
    private bool _isDragging;
    private Point _dragStartPoint;
    private OutputRectF? _selectedRegion;
    private OutputRectF? _previewRegion;
    private bool _finalized;

    public RegionPickerWindow(
        DisplayMonitorSnapshot targetDisplay,
        Int32Rect virtualBounds,
        OutputRectF? initialRegion,
        string? backgroundImagePath)
    {
        _targetDisplay = targetDisplay;
        _virtualBounds = virtualBounds;
        _initialRegion = initialRegion;
        _backgroundImagePath = backgroundImagePath;

        InitializeComponent();
        Closed += OnWindowClosed;

        InstructionTitleText.Text = $"Choose a recording region on {_targetDisplay.FriendlyName}";
        InstructionBodyText.Text = "Drag on the highlighted display to select the region. Region mode records only the selected area. Press Enter to confirm or Esc to cancel.";

        ConfigureWindowBounds();
        ApplyBackgroundImage();
        ApplyInitialRegion();
        UpdateTargetDisplayOutline();
        RefreshSelectionPresentation();
    }

    public Task<RegionPickerResult> PickAsync()
    {
        Activate();
        return _completionSource.Task;
    }

    private void ConfigureWindowBounds()
    {
        if (AppWindow.Presenter is OverlappedPresenter presenter)
            presenter.SetBorderAndTitleBar(false, false);

        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(_virtualBounds.X, _virtualBounds.Y, _virtualBounds.Width, _virtualBounds.Height));
        AppWindow.IsShownInSwitchers = false;
    }

    private void ApplyInitialRegion()
    {
        if (_initialRegion.HasValue)
            _selectedRegion = NormalizeRegion(_initialRegion.Value);
    }

    private void ApplyBackgroundImage()
    {
        if (string.IsNullOrWhiteSpace(_backgroundImagePath))
            return;

        if (!File.Exists(_backgroundImagePath))
            return;

        BackgroundImage.Source = new BitmapImage(new Uri(_backgroundImagePath));
    }

    private void UpdateTargetDisplayOutline()
    {
        Canvas.SetLeft(TargetDisplayOutline, _targetDisplay.Left - _virtualBounds.X);
        Canvas.SetTop(TargetDisplayOutline, _targetDisplay.Top - _virtualBounds.Y);
        TargetDisplayOutline.Width = _targetDisplay.Width;
        TargetDisplayOutline.Height = _targetDisplay.Height;
    }

    private void RefreshSelectionPresentation()
    {
        OutputRectF? region = _isDragging && _previewRegion.HasValue
            ? _previewRegion
            : _selectedRegion;

        ConfirmButton.IsEnabled = _selectedRegion.HasValue;
        RetryButton.IsEnabled = _selectedRegion.HasValue;

        if (!region.HasValue)
        {
            SelectionBorder.Visibility = Visibility.Collapsed;
            SelectionSummaryText.Text = "No region selected yet.";
            return;
        }

        Rect pixelRect = ToPixelRect(region.Value);
        SelectionBorder.Width = pixelRect.Width;
        SelectionBorder.Height = pixelRect.Height;
        Canvas.SetLeft(SelectionBorder, pixelRect.X - _virtualBounds.X);
        Canvas.SetTop(SelectionBorder, pixelRect.Y - _virtualBounds.Y);
        SelectionBorder.Visibility = Visibility.Visible;
        SelectionSummaryText.Text =
            $"Selected region: {Math.Round(pixelRect.X - _targetDisplay.Left)},{Math.Round(pixelRect.Y - _targetDisplay.Top)} - {Math.Round(pixelRect.Right - _targetDisplay.Left)},{Math.Round(pixelRect.Bottom - _targetDisplay.Top)} ({Math.Round(pixelRect.Width)} x {Math.Round(pixelRect.Height)}px)";
    }

    private Rect ToPixelRect(OutputRectF region)
    {
        return new Rect(
            _targetDisplay.Left + (region.Left * _targetDisplay.Width),
            _targetDisplay.Top + (region.Top * _targetDisplay.Height),
            Math.Max(1, region.Width * _targetDisplay.Width),
            Math.Max(1, region.Height * _targetDisplay.Height));
    }

    private void OnSelectionCanvasPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        Point screenPosition = ToScreenPoint(e.GetCurrentPoint(SelectionCanvas).Position);
        if (!IsInsideTargetDisplay(screenPosition))
            return;

        _dragStartPoint = screenPosition;
        _previewRegion = null;
        _isDragging = true;
        SelectionCanvas.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void OnSelectionCanvasPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_isDragging)
            return;

        Point screenPosition = ClampToTargetDisplay(ToScreenPoint(e.GetCurrentPoint(SelectionCanvas).Position));
        Point start = ClampToTargetDisplay(_dragStartPoint);

        _previewRegion = NormalizeRegion(new OutputRectF(
            (float)((Math.Min(start.X, screenPosition.X) - _targetDisplay.Left) / _targetDisplay.Width),
            (float)((Math.Min(start.Y, screenPosition.Y) - _targetDisplay.Top) / _targetDisplay.Height),
            (float)((Math.Max(start.X, screenPosition.X) - _targetDisplay.Left) / _targetDisplay.Width),
            (float)((Math.Max(start.Y, screenPosition.Y) - _targetDisplay.Top) / _targetDisplay.Height)));
        RefreshSelectionPresentation();
        e.Handled = true;
    }

    private void OnSelectionCanvasPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_isDragging)
            return;

        _isDragging = false;
        SelectionCanvas.ReleasePointerCaptures();

        if (_previewRegion.HasValue && IsLargeEnough(_previewRegion.Value))
            _selectedRegion = NormalizeRegion(_previewRegion.Value);

        _previewRegion = null;
        RefreshSelectionPresentation();
        e.Handled = true;
    }

    private void OnSelectionCanvasPointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        if (!_isDragging)
            return;

        _isDragging = false;

        if (_previewRegion.HasValue && IsLargeEnough(_previewRegion.Value))
            _selectedRegion = NormalizeRegion(_previewRegion.Value);

        _previewRegion = null;
        SelectionCanvas.ReleasePointerCaptures();
        RefreshSelectionPresentation();
    }

    private void OnConfirmClick(object sender, RoutedEventArgs e)
    {
        if (!_selectedRegion.HasValue)
            return;

        Complete(new RegionPickerResult(true, BuildRecordingRegionContract(_selectedRegion.Value), BuildRecordingCaptureIntentContract(_selectedRegion.Value), _selectedRegion));
    }

    private void OnRetryClick(object sender, RoutedEventArgs e)
    {
        _selectedRegion = null;
        _previewRegion = null;
        RefreshSelectionPresentation();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
        => Complete(RegionPickerResult.Cancelled());

    private void OnRootKeyDown(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case Windows.System.VirtualKey.Escape:
                Complete(RegionPickerResult.Cancelled());
                e.Handled = true;
                break;
            case Windows.System.VirtualKey.Enter:
                if (_selectedRegion.HasValue)
                {
                    Complete(new RegionPickerResult(true, BuildRecordingRegionContract(_selectedRegion.Value), BuildRecordingCaptureIntentContract(_selectedRegion.Value), _selectedRegion));
                    e.Handled = true;
                }
                break;
        }
    }

    private void OnWindowClosed(object sender, WindowEventArgs args)
    {
        if (!_finalized)
            Complete(RegionPickerResult.Cancelled(), closeWindow: false);
    }

    private void Complete(RegionPickerResult result, bool closeWindow = true)
    {
        if (_finalized)
            return;

        _finalized = true;
        _completionSource.TrySetResult(result);
        if (closeWindow)
            Close();
    }

    private RecordingRegionContract BuildRecordingRegionContract(OutputRectF region)
    {
        Int32Rect rect = ToDisplayRelativePixelRect(region);
        return new RecordingRegionContract
        {
            SourceDisplayName = _targetDisplay.FriendlyName,
            SourceWidth = _targetDisplay.Width,
            SourceHeight = _targetDisplay.Height,
            Left = rect.X,
            Top = rect.Y,
            Width = rect.Width,
            Height = rect.Height,
        };
    }

    private RecordingCaptureIntentContract BuildRecordingCaptureIntentContract(OutputRectF region)
    {
        Int32Rect rect = ToDisplayRelativePixelRect(region);
        return new RecordingCaptureIntentContract
        {
            Mode = RecordingCaptureIntentContract.RegionMode,
            TargetDisplayName = _targetDisplay.FriendlyName,
            TargetDisplayPixelWidth = _targetDisplay.Width,
            TargetDisplayPixelHeight = _targetDisplay.Height,
            TargetDisplayScalePercent = _targetDisplay.ScalePercent,
            TargetDisplayVirtualLeft = _targetDisplay.Left,
            TargetDisplayVirtualTop = _targetDisplay.Top,
            PixelLeft = rect.X,
            PixelTop = rect.Y,
            PixelWidth = rect.Width,
            PixelHeight = rect.Height,
            NormalizedLeft = region.Left,
            NormalizedTop = region.Top,
            NormalizedWidth = region.Width,
            NormalizedHeight = region.Height,
        };
    }

    private Int32Rect ToDisplayRelativePixelRect(OutputRectF region)
    {
        int left = Math.Clamp((int)Math.Round(region.Left * _targetDisplay.Width), 0, _targetDisplay.Width - 1);
        int top = Math.Clamp((int)Math.Round(region.Top * _targetDisplay.Height), 0, _targetDisplay.Height - 1);
        int right = Math.Clamp((int)Math.Round(region.Right * _targetDisplay.Width), left + 1, _targetDisplay.Width);
        int bottom = Math.Clamp((int)Math.Round(region.Bottom * _targetDisplay.Height), top + 1, _targetDisplay.Height);
        return NormalizeToEncoderSafeRect(left, top, right, bottom, _targetDisplay.Width, _targetDisplay.Height);
    }

    private static Int32Rect NormalizeToEncoderSafeRect(
        int left,
        int top,
        int right,
        int bottom,
        int displayWidth,
        int displayHeight)
    {
        if (((right - left) & 1) != 0)
        {
            if (right < displayWidth)
                right++;
            else if (left > 0)
                left--;
        }

        if (((bottom - top) & 1) != 0)
        {
            if (bottom < displayHeight)
                bottom++;
            else if (top > 0)
                top--;
        }

        return new Int32Rect(left, top, right - left, bottom - top);
    }

    private bool IsLargeEnough(OutputRectF region)
    {
        Int32Rect rect = ToDisplayRelativePixelRect(region);
        return rect.Width >= MinimumSelectionPixels && rect.Height >= MinimumSelectionPixels;
    }

    private static OutputRectF NormalizeRegion(OutputRectF region)
    {
        const double minimumSize = 0.02d;

        double left = Math.Clamp(Math.Min(region.Left, region.Right), 0d, 1d - minimumSize);
        double top = Math.Clamp(Math.Min(region.Top, region.Bottom), 0d, 1d - minimumSize);
        double right = Math.Clamp(Math.Max(region.Left, region.Right), left + minimumSize, 1d);
        double bottom = Math.Clamp(Math.Max(region.Top, region.Bottom), top + minimumSize, 1d);
        return new OutputRectF((float)left, (float)top, (float)right, (float)bottom);
    }

    private Point ToScreenPoint(Point windowPoint)
        => new(windowPoint.X + _virtualBounds.X, windowPoint.Y + _virtualBounds.Y);

    private Point ClampToTargetDisplay(Point screenPoint)
    {
        double x = Math.Clamp(screenPoint.X, _targetDisplay.Left, _targetDisplay.Right);
        double y = Math.Clamp(screenPoint.Y, _targetDisplay.Top, _targetDisplay.Bottom);
        return new Point(x, y);
    }

    private bool IsInsideTargetDisplay(Point screenPoint)
        => screenPoint.X >= _targetDisplay.Left
        && screenPoint.X <= _targetDisplay.Right
        && screenPoint.Y >= _targetDisplay.Top
        && screenPoint.Y <= _targetDisplay.Bottom;
}

internal readonly record struct RegionPickerResult(
    bool Confirmed,
    RecordingRegionContract? RecordingRegion,
    RecordingCaptureIntentContract? RecordingCaptureIntent,
    OutputRectF? NormalizedRegion)
{
    public static RegionPickerResult Cancelled() => new(false, null, null, null);
}
