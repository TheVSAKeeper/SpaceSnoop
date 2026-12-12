using Microsoft.Extensions.DependencyInjection;
using SpaceSnoop.Wpf.Bootstrap;
using SpaceSnoop.Wpf.ViewModels.Settings;
using SpaceSnoop.Wpf.Views.Settings;
using System.Windows.Automation;
using System.Windows.Controls;

namespace SpaceSnoop.Wpf.Tests;

public partial class BindingSmokeTests
{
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
