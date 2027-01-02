using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using AvaloniaEdit;
using KubeNimbus.App.ViewModels;
using KubeNimbus.Core.Commands;
using KubeNimbus.Core.Settings;

namespace KubeNimbus.App.Views;

/// <summary>
/// Esc goes back to the list — from anywhere on the page except a text box, whose Esc is
/// its own (the log filter clears itself). Same carve-out the inspector's Esc makes. On the
/// Cmd scheme ⌘[ goes back too (<see cref="CommandId.BackToApplications"/>), from a text box
/// as well, because it is no text key there.
/// </summary>
public partial class ApplicationPageView : UserControl
{
    public ApplicationPageView()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnPageKeyDown, RoutingStrategies.Bubble);
        AddHandler(PointerPressedEvent, OnPagePointerPressed, RoutingStrategies.Bubble, handledEventsToo: true);

        PodList.AddHandler(GotFocusEvent, OnPodListGotFocus, RoutingStrategies.Bubble);

        PageColumns.SizeChanged += (_, _) => ApplyDetailsWidth();
        DetailsSplitter.AddHandler(PointerPressedEvent, OnSplitterPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        DetailsSplitter.DragCompleted += OnSplitterDragCompleted;

        // The arrow keys resize too, and raise no drag event. On release, so holding one down
        // writes the settings file once.
        DetailsSplitter.AddHandler(KeyUpEvent, (_, _) => StoreDetailsWidth(), RoutingStrategies.Bubble, handledEventsToo: true);
    }

    /// <summary>The list whose width this view follows, while the view is on screen.</summary>
    private ApplicationsViewModel? _widthSource;

    /// <summary>What held keyboard focus when the splitter was pressed; it gets it back (#266).</summary>
    private IInputElement? _focusBeforeSplitter;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        FollowWidth(this.IsAttachedToVisualTree());
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        FollowWidth(false);
    }

    /// <summary>Subscribed only while attached: the list outlives every page opened from it.</summary>
    private void FollowWidth(bool attached)
    {
        if (_widthSource is not null)
        {
            _widthSource.PropertyChanged -= OnWidthSourceChanged;
        }

        _widthSource = attached ? (DataContext as ApplicationPageViewModel)?.List : null;
        if (_widthSource is not null)
        {
            _widthSource.PropertyChanged += OnWidthSourceChanged;
            ApplyDetailsWidth();
        }
    }

    private void OnWidthSourceChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ApplicationsViewModel.DetailsWidth))
        {
            ApplyDetailsWidth();
        }
    }

    /// <summary>
    /// The stored width, with bounds on the column because that is where a GridSplitter reads
    /// them. The upper bound follows the page's own width, so a column dragged wide in a
    /// maximized window does not push the logs out of a small one; the stored width is left
    /// alone and comes back with the room.
    /// </summary>
    private void ApplyDetailsWidth()
    {
        if (_widthSource is not { } source)
        {
            return;
        }

        var column = PageColumns.ColumnDefinitions[0];
        column.MinWidth = AppSettings.MinApplicationDetailsWidth;
        if (PageColumns.Bounds.Width > 0)
        {
            column.MaxWidth = Math.Clamp(
                PageColumns.Bounds.Width - PageColumns.ColumnDefinitions[1].Width.Value - AppSettings.MinApplicationLogsWidth,
                AppSettings.MinApplicationDetailsWidth, AppSettings.MaxApplicationDetailsWidth);
        }

        column.Width = new GridLength(source.DetailsWidth);
    }

    private void StoreDetailsWidth()
    {
        // Unmoved, the column still holds the stored width, which may be more than this window
        // has room for, so only a real move is written.
        if (_widthSource is { } source && PageColumns.ColumnDefinitions[0].Width is { IsAbsolute: true } width
            && width.Value != source.DetailsWidth)
        {
            source.DetailsWidth = Math.Clamp(
                width.Value, AppSettings.MinApplicationDetailsWidth, AppSettings.MaxApplicationDetailsWidth);
        }
    }

    private void OnSplitterPressed(object? sender, PointerPressedEventArgs e)
    {
        var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
        _focusBeforeSplitter = ReferenceEquals(focused, DetailsSplitter) ? null : focused;
    }

    private void OnSplitterDragCompleted(object? sender, VectorEventArgs e)
    {
        StoreDetailsWidth();

        var previous = _focusBeforeSplitter;
        _focusBeforeSplitter = null;
        if (previous is InputElement { IsEffectivelyVisible: true, IsEffectivelyEnabled: true } element
            && TopLevel.GetTopLevel(element) is not null)
        {
            element.Focus();
        }
    }

    /// <summary>
    /// Tab into the pod list lands on the selected pod, both ways (#236). The list is one Tab
    /// stop and virtualizes, and the selected pod's row is often below the page's fold when the
    /// page opens, so it had no container to be the stop: Tab entered on the first row and
    /// Shift+Tab, after the walk had scrolled, on the selected one. A Tab that arrives on another
    /// row is moved to the selected one, brought into view. The list's own arrow keys are not
    /// Tab focus and are left alone.
    /// </summary>
    private void OnPodListGotFocus(object? sender, FocusChangedEventArgs e)
    {
        if (e.NavigationMethod != NavigationMethod.Tab || PodList.SelectedItem is not { } selected
            || e.Source is not ListBoxItem { } arrived || ReferenceEquals(arrived.DataContext, selected))
        {
            return;
        }

        PodList.ScrollIntoView(selected);
        if (PodList.ContainerFromItem(selected) is { } container)
        {
            container.Focus(NavigationMethod.Tab);
        }
    }

    /// <summary>
    /// A click on the page's background (a finding, the timeline, a caption) moves nothing
    /// by itself — none of those is focusable — so focus could stay wherever it was, including
    /// on the list the page hides, and Esc would go there. A control on the page that takes
    /// focus on press (the pod list, the log filter) has done so before this bubbles here, and
    /// is left alone.
    /// </summary>
    private void OnPagePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is Visual focused
            && (ReferenceEquals(focused, this) || this.IsVisualAncestorOf(focused)))
        {
            return;
        }

        Focus(NavigationMethod.Pointer);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        FollowWidth(true);

        // Take focus so Esc works at once, without a click first.
        Focus();
    }

    private void OnPageKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled || DataContext is not ApplicationPageViewModel vm
            || !CommandBindings.Matches(CommandId.BackToApplications, e)
            || (e.Key == Key.Escape && e.Source is TextBox or TextEditor))
        {
            return;
        }

        vm.BackCommand.Execute(null);
        e.Handled = true;
    }
}
