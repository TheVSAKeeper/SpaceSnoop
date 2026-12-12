using SpaceSnoop.Wpf.Views.Settings;
using System.ComponentModel;
using System.Windows.Media;
using System.Windows.Threading;

namespace SpaceSnoop.Wpf.Views;

public partial class SettingsView : UserControl, IView<SettingsViewModel>
{
    private const double AnchorSlack = 4;

    private readonly List<FrameworkElement> _anchors = [];

    private SettingsSectionList? _sections;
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

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_sections is not null || DataContext is not SettingsViewModel model)
        {
            return;
        }

        _sections = model.Sections;
        _sections.ChildActivated += OnChildActivated;
        _sections.PropertyChanged += OnSectionsChanged;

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
            QueueScroll(null);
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
