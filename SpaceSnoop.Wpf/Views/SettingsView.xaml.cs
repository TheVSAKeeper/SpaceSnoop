using SpaceSnoop.Wpf.Views.Settings;
using System.ComponentModel;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace SpaceSnoop.Wpf.Views;

public partial class SettingsView : UserControl, IView<SettingsViewModel>
{
    private const double AnchorSlack = 4;

    private readonly List<FrameworkElement> _anchors = [];

    private SettingsSectionList? _sections;
    private SettingsSubsection? _alignedChild;
    private int _scrollVersion;

    private ScrollViewer? ActiveViewer => CardHost.Children.OfType<ScrollViewer>().FirstOrDefault(viewer => viewer.IsVisible);

    public SettingsView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void SuppressAutoScroll(object sender, RequestBringIntoViewEventArgs e)
    {
        if (e.OriginalSource is not TextBox)
        {
            e.Handled = true;
        }
    }

    private void OnAreaSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var compact = e.NewSize.Width < 860;
        var visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        if (Rail.Visibility == visibility)
        {
            return;
        }

        var search = Keyboard.FocusedElement as TextBox;
        var transfer = search is not null && (Rail.IsKeyboardFocusWithin || SectionSearch.IsKeyboardFocused);
        var start = search?.SelectionStart ?? 0;
        var length = search?.SelectionLength ?? 0;
        Rail.Visibility = visibility;
        if (!transfer)
        {
            return;
        }

        // WPF moves focus away from a collapsed search box after the Loaded pass.
        _ = Dispatcher.InvokeAsync(() =>
        {
            if (!IsVisible || Rail.Visibility != visibility || Keyboard.FocusedElement is not (null or Window))
            {
                return;
            }

            var moved = compact ? SectionSearch.Focus() : Rail.MoveFocus(new(FocusNavigationDirection.First));
            if (moved && Keyboard.FocusedElement is TextBox target)
            {
                target.Select(start, length);
            }
        }, DispatcherPriority.Input);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_sections is not null || DataContext is not SettingsViewModel model)
        {
            return;
        }

        _sections = model.Sections;
        _sections.ChildActivated += OnChildActivated;
        _sections.PropertyChanged += OnSectionsChanged;
        UpdateSectionPicker();

        QueueScroll(_sections.SelectedChild);
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_sections is null)
        {
            return;
        }

        _sections.ChildActivated -= OnChildActivated;
        _sections.PropertyChanged -= OnSectionsChanged;
        _sections = null;
        _alignedChild = null;
        SectionPicker.ItemsSource = null;
        _scrollVersion++;
        _anchors.Clear();
    }

    private void OnChildActivated(object? sender, SettingsSubsection child)
    {
        QueueScroll(child);
    }

    private void OnSectionsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsSectionList.Selected))
        {
            _anchors.Clear();
            SectionPicker.SelectedItem = _sections?.Selected;
            QueueScroll(null);
        }
        else if (e.PropertyName == nameof(SettingsSectionList.NoMatches))
        {
            UpdateSectionPicker();
        }
    }

    private void UpdateSectionPicker()
    {
        if (_sections is null)
        {
            return;
        }

        // SettingsRail owns the query and raises NoMatches after filtering all sections.
        SectionPicker.ItemsSource = _sections.Items.Where(section => section.IsVisible).ToArray();
        SectionPicker.SelectedItem = _sections.Selected;
    }

    private void OnSectionPicked(object sender, SelectionChangedEventArgs e)
    {
        if (SectionPicker.SelectedItem is SettingsSection { IsVisible: true, IsSelected: false } section)
        {
            _sections?.SelectCommand.Execute(section);
        }
    }

    private void OnSubsectionPicked(object sender, SelectionChangedEventArgs e)
    {
        if (_sections?.Selected is { } section
            && SubsectionPicker.SelectedItem is SettingsSubsection { IsSelected: false } child
            && section.Children.Contains(child))
        {
            _sections.SelectChildCommand.Execute(child);
        }
    }

    private void OnClearSearch(object sender, RoutedEventArgs e)
    {
        SectionSearch.Clear();
        SectionSearch.Focus();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || !SectionSearch.IsVisible)
        {
            return;
        }

        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
        {
            SectionSearch.Focus();
            SectionSearch.SelectAll();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && SectionSearch.IsKeyboardFocused && ActiveViewer is { } cards)
        {
            e.Handled = cards.Focus();
        }
        else if (e.Key == Key.Escape && CardHost.IsKeyboardFocusWithin)
        {
            e.Handled = SectionSearch.Focus();
        }
        else if (e.Key == Key.Escape && SectionSearch.IsKeyboardFocused && SectionSearch.Text.Length > 0)
        {
            SectionSearch.Clear();
            e.Handled = true;
        }
    }

    private void OnCardsScrolled(object sender, ScrollChangedEventArgs e)
    {
        if (_sections?.Selected is not { Children.Count: > 0 } section
            || e.OriginalSource is not ScrollViewer { IsVisible: true, ScrollableHeight: > 0 } cards
            || !ReferenceEquals(cards.Parent, CardHost))
        {
            return;
        }

        // Several subsections can share the last scroll position in a tall viewport.
        // Keep the explicit choice until the user actually scrolls away from it.
        if (_alignedChild is { } aligned && ReferenceEquals(aligned, _sections.SelectedChild)
            && Offset(aligned, cards) is { } offset)
        {
            var target = Math.Clamp(offset, 0, cards.ScrollableHeight);
            if (Math.Abs(cards.VerticalOffset - target) <= AnchorSlack)
            {
                return;
            }

            if (e.ViewportWidthChange != 0 || e.ViewportHeightChange != 0)
            {
                cards.ScrollToVerticalOffset(target);
                return;
            }
        }

        _alignedChild = null;
        _sections.SelectedChild = cards.VerticalOffset >= (cards.ScrollableHeight - AnchorSlack)
            ? LastAnchored(section)
            : Reached(section, cards);
    }

    private SettingsSubsection Reached(SettingsSection section, ScrollViewer cards)
    {
        SettingsSubsection? reached = null;

        foreach (var child in section.Children)
        {
            if (Offset(child, cards) is { } offset && offset <= (cards.VerticalOffset + AnchorSlack))
            {
                reached = child;
            }
        }

        return reached ?? section.Children[0];
    }

    private SettingsSubsection LastAnchored(SettingsSection section)
    {
        for (var index = section.Children.Count - 1; index >= 0; index--)
        {
            if (Find(section.Children[index].Key) is not null)
            {
                return section.Children[index];
            }
        }

        return section.Children[0];
    }

    private void QueueScroll(SettingsSubsection? child)
    {
        _alignedChild = child;
        var version = ++_scrollVersion;
        var section = _sections?.Selected;
        _ = Dispatcher.InvokeAsync(
            () =>
            {
                if (version != _scrollVersion || section is null || !ReferenceEquals(section, _sections?.Selected) || ActiveViewer is not { } cards)
                {
                    return;
                }

                if (child is null)
                {
                    cards.ScrollToTop();
                }
                else if (Offset(child, cards) is { } offset)
                {
                    _alignedChild = child;
                    _sections!.SelectedChild = child;
                    cards.ScrollToVerticalOffset(offset);
                }
            },
            DispatcherPriority.Loaded);
    }

    private double? Offset(SettingsSubsection child, ScrollViewer cards)
    {
        if (Find(child.Key) is not { } block)
        {
            return null;
        }

        return block.TransformToAncestor(cards).Transform(default).Y + cards.VerticalOffset;
    }

    private FrameworkElement? Find(string key)
    {
        if (_anchors.Count == 0 && ActiveViewer is { } cards)
        {
            Collect(cards);
        }

        return _anchors.FirstOrDefault(anchor => anchor.IsVisible
            && string.Equals(SettingsBlock.GetKey(anchor), key, StringComparison.Ordinal));
    }

    private void Collect(DependencyObject root)
    {
        if (root is FrameworkElement element && SettingsBlock.GetKey(element) is { Length: > 0 })
        {
            _anchors.Add(element);
        }

        var count = VisualTreeHelper.GetChildrenCount(root);

        for (var index = 0; index < count; index++)
        {
            Collect(VisualTreeHelper.GetChild(root, index));
        }
    }
}
