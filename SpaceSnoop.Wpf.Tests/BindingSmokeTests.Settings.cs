using Microsoft.Extensions.DependencyInjection;
using SpaceSnoop.Wpf.Bootstrap;
using SpaceSnoop.Wpf.ViewModels.Settings;
using SpaceSnoop.Wpf.Views.Settings;
using System.Windows.Controls;

namespace SpaceSnoop.Wpf.Tests;

public partial class BindingSmokeTests
{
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
            var cards = Descendants<ScrollViewer>(_window).Single(viewer => viewer.Name == "Cards");
            var appearance = Descendant<SettingsAppearanceCard>(cards);
            Assert.That(appearance, Is.Not.Null);
            Assert.That(Descendant<SettingsScanCard>(cards), Is.Null);
            cards.MaxHeight = SettingsCardsProbeHeight;
            var target = sections["scan"].Children[^1];
            sections.SelectChildCommand.Execute(target);
            Settle();

            Assert.That(Descendant<SettingsScanCard>(cards)?.IsVisible, Is.True);
            Assert.That(cards.VerticalOffset, Is.Positive);
            Assert.That(sections.SelectedChild, Is.SameAs(target));

            sections.SelectCommand.Execute(sections["appearance"]);
            Settle();
            Assert.That(Descendant<SettingsAppearanceCard>(cards), Is.SameAs(appearance));
            Assert.That(Descendant<SettingsAgentCard>(cards), Is.Null);
            Assert.That(_sink.Errors, Is.Empty, () => string.Join(Environment.NewLine, _sink.Errors));
        }
        finally
        {
            sections.Restore(restore);
            Assert.That(_shell.TryNavigate(SectionKey.Scan), Is.True);
            Settle();
        }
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
