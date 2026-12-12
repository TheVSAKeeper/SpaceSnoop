using Microsoft.Extensions.DependencyInjection;
using KeepShell.Testing;
using SpaceSnoop.Wpf.Bootstrap;
using SpaceSnoop.Wpf.ViewModels;
using SpaceSnoop.Wpf.ViewModels.Settings;
using SpaceSnoop.Wpf.Views;
using SpaceSnoop.Wpf.Views.Settings;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace SpaceSnoop.Wpf.Tests;

public partial class BindingSmokeTests
{
    [Test]
    public void Основное_меню_вмещает_подписи_при_крупном_шрифте()
    {
        var preferences = _services.GetRequiredService<ShellPreferences>();
        var previous = (preferences.FontScale, preferences.NavCollapsed);
        try
        {
            preferences.FontScale = 1.6;
            preferences.NavCollapsed = false;
            Settle();
            var rail = Descendant<KeepShell.Views.NavigationRailView>(_window)!;
            var captions = Descendants<TextBlock>(rail)
                .Where(text => text.IsVisible && _shell.Sections.Any(item => text.DataContext == item && text.Text == item.Title))
                .ToArray();
            Assert.That(captions.Select(caption => caption.Text), Does.Contain("Синхронизация"));
            foreach (var caption in captions)
            {
                var typeface = new Typeface(caption.FontFamily, caption.FontStyle, caption.FontWeight, caption.FontStretch);
                var measured = new FormattedText(caption.Text, CultureInfo.CurrentUICulture, caption.FlowDirection, typeface,
                    caption.FontSize, caption.Foreground, VisualTreeHelper.GetDpi(caption).PixelsPerDip);
                Assert.That(caption.ActualWidth, Is.GreaterThanOrEqualTo(measured.Width - 0.5), caption.Text);
            }
        }
        finally
        {
            (preferences.FontScale, preferences.NavCollapsed) = previous;
            Settle();
        }
    }

    [TestCase(1.0, 1)]
    [TestCase(1.6, 1)]
    [TestCase(1.6, 3)]
    public void Узкие_настройки_сохраняют_поиск_подраздел_и_фокус_при_смене_ширины(double scale, int index)
    {
        using var services = App.ConfigureServices(new MemorySettings(), _logging, _fixture);
        var preferences = services.GetRequiredService<ShellPreferences>();
        var previous = preferences.FontScale;
        var model = services.GetRequiredService<SettingsViewModel>();
        var sections = model.Sections;
        var view = new SettingsView { DataContext = model };
        var window = new Window { Content = view };
        try
        {
            preferences.FontScale = scale;
            using var host = VisualTestHost.Show(window, 634, 487, keyboardFocus: true);
            host.Settle();
            var card = Descendant<SettingsAppearanceCard>(view)!;
            Assert.That(card.ActualWidth, Is.GreaterThan(view.ActualWidth * 0.9));
            var search = Descendants<TextBox>(view).Single(box => box.Name == "SectionSearch");
            var picker = Descendants<ComboBox>(view).Single(box => box.Name == "SectionPicker");
            var child = Descendants<ComboBox>(view).Single(box => box.Name == "SubsectionPicker");
            Assert.That(search.Focus(), Is.True);
            search.Text = "нет-такой-настройки-xx";
            host.Settle();
            Assert.That(sections.NoMatches, Is.True);
            search.Text = "ntfs";
            host.Settle();
            Assert.That(picker.SelectedItem, Is.SameAs(sections["scan"]));
            Assert.That(search.IsKeyboardFocused, Is.True);
            Press(search, Key.Enter);
            host.Settle();

            var cards = Descendants<ScrollViewer>(view).Single(v => v.IsVisible && AutomationProperties.GetAutomationId(v) == "Cards");
            Assert.That(cards.IsKeyboardFocusWithin, Is.True);
            Press(cards, Key.Escape);
            host.Settle();
            Assert.That(search.IsKeyboardFocused, Is.True);
            var section = sections["scan"].Children[index];
            child.SetCurrentValue(ComboBox.SelectedItemProperty, section);
            host.Settle();
            Assert.That(cards.VerticalOffset, Is.Positive);
            Assert.That(sections.SelectedChild, Is.SameAs(section));
            var originalOffset = cards.VerticalOffset;
            search.Select(1, 2);
            window.Width = 1220;
            window.Height = 900;
            host.Settle();
            Assert.That(picker.IsVisible, Is.False);
            Assert.That(Keyboard.FocusedElement, Is.TypeOf<TextBox>());
            Assert.That(((TextBox)Keyboard.FocusedElement!).Text, Is.EqualTo("ntfs"));
            Assert.That(sections.Query, Is.EqualTo("ntfs"));
            Assert.That(sections.SelectedChild, Is.SameAs(section));
            window.Width = 634;
            window.Height = 487;
            host.Settle();
            Assert.That(search.Text, Is.EqualTo("ntfs"));
            Assert.That(search.IsKeyboardFocused, Is.True);
            Assert.That(search.SelectedText, Is.EqualTo("tf"));
            Assert.That(child.SelectedItem, Is.SameAs(section));
            Assert.That(cards.VerticalOffset, Is.Positive);
            Assert.That(cards.VerticalOffset, Is.EqualTo(originalOffset).Within(1));
            Assert.That(cards.ScrollableWidth, Is.Zero);
            cards.ScrollToHome();
            host.Settle();
            Assert.That(cards.VerticalOffset, Is.Zero);
            Assert.That(sections.SelectedChild, Is.SameAs(sections["scan"].Children[0]));
            Assert.That(child.SelectedItem, Is.SameAs(sections["scan"].Children[0]));
            Assert.That(_sink.Errors, Is.Empty, () => string.Join(Environment.NewLine, _sink.Errors));
        }
        finally
        {
            preferences.FontScale = previous;
        }

        static void Press(UIElement target, Key key)
        {
            target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target)!, Environment.TickCount, key)
            {
                RoutedEvent = Keyboard.KeyDownEvent,
            });
        }
    }

    [Test]
    public void Быстрое_переключение_настроек_не_возвращает_прокрутку_или_чужую_подсветку()
    {
        Assert.That(_shell.TryNavigate(SectionKey.Settings), Is.True);
        Settle();
        var sections = _services.GetRequiredService<SettingsViewModel>().Sections;
        var restore = sections.SelectedPath;
        var host = SettingsCardHost();
        var previousHeight = host.MaxHeight;

        try
        {
            host.MaxHeight = SettingsCardsProbeHeight;
            var scan = sections["scan"];
            sections.SelectChildCommand.Execute(scan.Children[^1]);
            Settle();
            Assert.That(ActiveSettingsViewer().VerticalOffset, Is.Positive);

            sections.SelectCommand.Execute(sections["appearance"]);
            sections.SelectChildCommand.Execute(scan.Children[^1]);
            sections.Filter("нет-такой-настройки-xx");
            Settle();
            using (Assert.EnterMultipleScope())
            {
                Assert.That(sections.NoMatches, Is.True);
                Assert.That(host.Children.OfType<ScrollViewer>().Any(viewer => viewer.IsVisible), Is.False);
            }

            sections.Filter(null);
            sections.SelectCommand.Execute(scan);
            Settle();
            using (Assert.EnterMultipleScope())
            {
                Assert.That(ActiveSettingsViewer().VerticalOffset, Is.Zero);
                Assert.That(sections.SelectedChild, Is.SameAs(scan.Children[0]));
                Assert.That(_sink.Errors, Is.Empty, () => string.Join(Environment.NewLine, _sink.Errors));
            }
        }
        finally
        {
            host.MaxHeight = previousHeight;
            sections.Filter(null);
            sections.Restore(restore);
            Settle();
        }
    }

    [Test]
    public void Настройки_строят_карточку_при_первом_обращении_и_прокручивают_к_подпункту()
    {
        Assert.That(_shell.TryNavigate(SectionKey.Scan), Is.True);
        Settle();
        var sections = _services.GetRequiredService<SettingsViewModel>().Sections;
        var restore = sections.SelectedPath;
        sections.Restore("appearance");

        try
        {
            Assert.That(_shell.TryNavigate(SectionKey.Settings), Is.True);
            Settle();
            var cards = SettingsCardHost();
            var firstViewer = ActiveSettingsViewer();
            var appearance = Descendant<SettingsAppearanceCard>(cards);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(appearance, Is.Not.Null);
                Assert.That(Descendant<SettingsScanCard>(cards), Is.Null);
            }

            cards.MaxHeight = SettingsCardsProbeHeight;
            var target = sections["scan"].Children[^1];
            sections.SelectChildCommand.Execute(target);
            Settle();

            using (Assert.EnterMultipleScope())
            {
                Assert.That(Descendant<SettingsScanCard>(cards)?.IsVisible, Is.True);
                Assert.That(ActiveSettingsViewer(), Is.Not.SameAs(firstViewer));
            }

            using (Assert.EnterMultipleScope())
            {
                Assert.That(ActiveSettingsViewer().VerticalOffset, Is.Positive);
                Assert.That(sections.SelectedChild, Is.SameAs(target));
            }

            sections.SelectCommand.Execute(sections["appearance"]);
            Settle();
            using (Assert.EnterMultipleScope())
            {
                Assert.That(ActiveSettingsViewer(), Is.SameAs(firstViewer));
                Assert.That(Descendant<SettingsAppearanceCard>(cards), Is.SameAs(appearance));
                Assert.That(Descendant<SettingsAgentCard>(cards), Is.Null);
                Assert.That(_sink.Errors, Is.Empty, () => string.Join(Environment.NewLine, _sink.Errors));
            }
        }
        finally
        {
            sections.Restore(restore);
            Assert.That(_shell.TryNavigate(SectionKey.Scan), Is.True);
            Settle();
        }
    }

    private Grid SettingsCardHost()
    {
        return Descendants<Grid>(_window).Single(grid => grid.Name == "CardHost" && grid.IsVisible);
    }

    private ScrollViewer ActiveSettingsViewer()
    {
        var viewers = SettingsCardHost().Children.OfType<ScrollViewer>().ToList();
        var active = viewers.Single(viewer => AutomationProperties.GetAutomationId(viewer) == "Cards");
        Assert.That(active, Is.SameAs(viewers.Single(viewer => viewer.IsVisible)));
        return active;
    }

    private void OpenAllSettingsCards()
    {
        var sections = _services.GetRequiredService<SettingsViewModel>().Sections;
        var restore = sections.SelectedPath;

        try
        {
            foreach (var section in sections.Items)
            {
                sections.SelectCommand.Execute(section);
                Settle();
            }
        }
        finally
        {
            sections.Restore(restore);
            Settle();
        }
    }
}
