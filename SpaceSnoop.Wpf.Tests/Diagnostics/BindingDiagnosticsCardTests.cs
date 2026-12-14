using KeepShell.Bootstrap;
using KeepShell.Testing;
using SpaceSnoop.Wpf.Bootstrap;
using SpaceSnoop.Wpf.Diagnostics;
using System.Diagnostics;
using System.Text.Json;
using System.Windows.Controls;
using System.Windows.Data;

namespace SpaceSnoop.Wpf.Tests;

[TestFixture]
[Apartment(ApartmentState.STA)]
[NonParallelizable]
public sealed class BindingDiagnosticsCardTests
{
    [Test]
    public void Захват_по_запросу_не_дублируется_и_не_выдаёт_текст_привязки()
    {
        _ = TestApplication.Ensure(AppResources.Sources);
        var source = PresentationTraceSources.DataBindingSource;
        var before = source.Listeners.OfType<BindingErrorSink>().Count();
        using var card = new BindingDiagnosticsCard(new FakeUiDispatcher());
        Assert.That(card.Collect(), Is.Empty);
        foreach (var manualStop in new[] { true, false })
        {
            card.Command.Execute(null);
            card.SetActive(false);
            Assert.That(source.Listeners.OfType<BindingErrorSink>().Count(), Is.EqualTo(before + 1));
            var block = new TextBlock { Name = "PrivateTarget" };
            block.SetBinding(TextBlock.TextProperty, new Binding("PrivateMissingField") { Source = "PrivateValue" });
            if (manualStop)
            {
                card.Command.Execute(null);
                Assert.That(source.Listeners.OfType<BindingErrorSink>().Count(), Is.EqualTo(before));
            }

            var entry = card.Collect().Single();
            Assert.That(entry.Name, Is.EqualTo("binding-errors.json"));
            Assert.That(entry.Text, Does.Not.Contain("Private"));
            using var report = JsonDocument.Parse(entry.Text);
            Assert.That(report.RootElement.GetProperty("Count").GetInt32(), Is.EqualTo(1));
            Assert.That(report.RootElement.GetProperty("RecentCategories").EnumerateArray().Single().GetString(), Is.EqualTo("path"));
            Assert.That(source.Listeners.OfType<BindingErrorSink>().Count(), Is.EqualTo(before));
        }

        card.Command.Execute(null);
        card.Dispose();
        Assert.That(source.Listeners.OfType<BindingErrorSink>().Count(), Is.EqualTo(before));
    }
}
