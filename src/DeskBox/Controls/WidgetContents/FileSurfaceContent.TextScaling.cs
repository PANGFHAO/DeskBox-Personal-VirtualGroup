using DeskBox.Services;
using DeskBox.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DeskBox.Controls.WidgetContents;

public sealed partial class FileSurfaceContent
{
    private void FileSurfaceContent_TextScaleLoaded(
        object sender,
        RoutedEventArgs e)
    {
        WindowsCompatibilityService.TextScaleFactorChanged -=
            FileSurfaceContent_TextScaleFactorChanged;
        WindowsCompatibilityService.TextScaleFactorChanged +=
            FileSurfaceContent_TextScaleFactorChanged;
        ViewModel.PropertyChanged -= FileSurfaceContent_LayoutPropertyChanged;
        ViewModel.PropertyChanged += FileSurfaceContent_LayoutPropertyChanged;
        RefreshFileTextScaleFactor();
        ApplyUniformIconCellSize();
    }

    private void FileSurfaceContent_TextScaleUnloaded(
        object sender,
        RoutedEventArgs e)
    {
        WindowsCompatibilityService.TextScaleFactorChanged -=
            FileSurfaceContent_TextScaleFactorChanged;
        ViewModel.PropertyChanged -= FileSurfaceContent_LayoutPropertyChanged;
    }

    private void ItemsGrid_UniformPanelLoaded(
        object sender,
        RoutedEventArgs e) =>
        ApplyUniformIconCellSize();

    private void FileSurfaceContent_LayoutPropertyChanged(
        object? sender,
        System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(WidgetViewModel.IconCellWidth) or
            nameof(WidgetViewModel.IconCellHeight))
        {
            if (DispatcherQueue.HasThreadAccess)
            {
                ApplyUniformIconCellSize();
            }
            else
            {
                _ = DispatcherQueue.TryEnqueue(ApplyUniformIconCellSize);
            }
        }

        // Layout settings change what "trimmed" means and where the expanded
        // overlay may reach; collapse it until the next selection push.
        if (e.PropertyName is nameof(WidgetViewModel.IconCellWidth) or
            nameof(WidgetViewModel.IconCellHeight) or
            nameof(WidgetViewModel.IconLabelMaxLines) or
            nameof(WidgetViewModel.IconLabelMaxWidth) or
            nameof(WidgetViewModel.IconLabelFontSize))
        {
            HideAllNameExpansions();
        }
    }

    private void FileSurfaceContent_TextScaleFactorChanged()
    {
        if (_isDisposed)
        {
            return;
        }

        if (!DispatcherQueue.HasThreadAccess)
        {
            _ = DispatcherQueue.TryEnqueue(RefreshFileTextScaleFactor);
            return;
        }

        RefreshFileTextScaleFactor();
    }

    private void RefreshFileTextScaleFactor()
    {
        if (_isDisposed)
        {
            return;
        }

        ViewModel.UpdateSystemTextScaleFactor(
            WindowsCompatibilityService.ResolveSystemTextScaleFactor());
    }

    private void ApplyUniformIconCellSize()
    {
        if (_isDisposed ||
            ItemsGrid.ItemsPanelRoot is not ItemsWrapGrid panel)
        {
            return;
        }

        panel.Orientation = Orientation.Horizontal;
        panel.ItemWidth = ViewModel.IconCellWidth;
        panel.ItemHeight = ViewModel.IconCellHeight;
        ApplyIconGridHorizontalCentering();
    }

    /// <summary>
    /// Centers the icon grid block horizontally inside the widget. The wrap
    /// panel itself packs from the left, so the leftover width of the last
    /// column is folded into a symmetric left padding; reorder previews and
    /// post-drop layouts keep the same padding.
    /// </summary>
    private void ApplyIconGridHorizontalCentering()
    {
        if (_isDisposed || ViewModel.IsListMode)
        {
            return;
        }

        double width = ItemsGrid.ActualWidth;
        double cellWidth = ViewModel.IconCellWidth;
        if (width <= 0 || cellWidth <= 0)
        {
            return;
        }

        int columns = Math.Max(1, (int)Math.Floor(width / cellWidth));
        double leftover = width - (columns * cellWidth);
        double leftPadding = leftover > 1 ? Math.Round(leftover / 2) : 0;
        Thickness current = ItemsGrid.Padding;
        if (Math.Abs(current.Left - leftPadding) < 0.5)
        {
            return;
        }

        ItemsGrid.Padding = new Thickness(
            leftPadding,
            current.Top,
            0,
            current.Bottom);
    }
}
