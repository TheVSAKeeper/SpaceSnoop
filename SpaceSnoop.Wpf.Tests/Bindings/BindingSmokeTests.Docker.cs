using KeepShell.Bootstrap;
using KeepShell.Services.Platform;
using KeepShell.Testing;
using Microsoft.Extensions.Logging.Abstractions;
using SpaceSnoop.Core.Docker;
using SpaceSnoop.Wpf.Bootstrap;
using SpaceSnoop.Wpf.ViewModels.Docker;
using SpaceSnoop.Wpf.Views;
using SpaceSnoop.Wpf.Views.Docker;
using System.Windows;
using System.Windows.Controls;

namespace SpaceSnoop.Wpf.Tests;

public partial class BindingSmokeTests
{
    [Test]
    public void При_сбое_Docker_повторная_проверка_видна_до_раскрытия_длинного_ответа()
    {
        var runner = new DockerViewModelTests.PausedRunner();
        var error = string.Join(Environment.NewLine, Enumerable.Repeat(new string('x', 240), 30));
        runner.Completion.SetResult(new(1, string.Empty, error));
        var clipboard = new FakeClipboard();
        var vm = new DockerViewModel(DockerViewModelTests.IsolatedService(runner), new NoopDialogs(), new FakeUiDispatcher(), clipboard, NullLogger<DockerViewModel>.Instance);
        var view = new DockerView { DataContext = vm };
        using var sink = BindingErrorSink.Attach();
        using var host = VisualTestHost.Show(new() { Content = view }, 530, 380);

        VisualTestHost.Run(vm.EnsureLoadedAsync);
        host.Settle();
        var unavailable = Descendant<DockerUnavailableView>(view)!;
        var retry = Descendants<Button>(unavailable).Single(button => ReferenceEquals(button.Command, vm.RefreshCommand));
        Assert.That(retry.TranslatePoint(new(0, retry.ActualHeight), view).Y, Is.LessThanOrEqualTo(view.ActualHeight));
        var expander = Descendant<Expander>(unavailable)!;
        Assert.That(expander.IsExpanded, Is.False);
        expander.IsExpanded = true;
        host.Settle();
        var response = Descendant<TextBox>(expander)!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(response.Text, Is.EqualTo(error));
            Assert.That(response.IsReadOnly, Is.True);
            Assert.That(response.TextWrapping, Is.EqualTo(TextWrapping.Wrap));
            Assert.That(response.ViewportHeight, Is.LessThan(response.ExtentHeight));
        }

        var copy = Descendants<Button>(expander).Single(button => ReferenceEquals(button.Command, vm.CopyErrorCommand));
        copy.Command!.Execute(null);
        Assert.That(clipboard.LastText, Is.EqualTo(error));
        runner.Pause = false;
        VisualTestHost.Run(() => vm.RefreshCommand.ExecuteAsync(null));
        host.Settle();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(expander.IsExpanded, Is.False);
            Assert.That(unavailable.IsVisible, Is.False);
            Assert.That(vm.IsAvailable, Is.True);
            Assert.That(vm.UnavailableReason, Is.Null);
            Assert.That(sink.Errors, Is.Empty, () => string.Join(Environment.NewLine, sink.Errors));
        }
    }

    [Test]
    public void Длинная_группа_Docker_создаёт_только_видимые_строки_и_сохраняет_цель_подтверждения()
    {
        var vm = new DockerViewModel(
            DockerViewModelTests.IsolatedService(new DockerViewModelTests.PausedRunner()),
            new NoopDialogs(),
            new FakeUiDispatcher(),
            new FakeClipboard(),
            NullLogger<DockerViewModel>.Instance)
        {
            IsAvailable = true,
        };

        var images = Enumerable.Range(1, 200)
            .Select(i => new DockerObject(DockerObjectKind.Image, $"image-{i}", $"app:{i}", "1 MB", i, false, "linux/amd64"))
            .ToArray();

        var group = new DockerGroupViewModel(DockerObjectKind.Image, images);
        vm.Groups.Add(group);
        var view = new DockerGroupsView
        {
            DataContext = vm,
        };

        using var sink = BindingErrorSink.Attach();
        using var host = VisualTestHost.Show(
            new()
            {
                Content = view,
            },
            900,
            800);

        group.ToggleCommand.Execute(null);
        host.Settle();
        var scroll = Descendant<ScrollViewer>(view)!;
        var first = group.Rest[0];
        var last = group.Rest[^1];
        var shown = Descendants<Button>(scroll).Select(button => button.DataContext).OfType<DockerObjectViewModel>().Distinct().ToList();
        Assert.That(shown, Does.Contain(first));
        Assert.That(shown, Does.Not.Contain(last));
        first.ArmDeleteCommand.Execute(null);
        scroll.ScrollToEnd();
        host.Settle();
        var lastAction = Descendants<Button>(scroll).Single(button => ReferenceEquals(button.Command, last.ArmDeleteCommand));
        Assert.That(lastAction.IsVisible, Is.True);
        lastAction.Command.Execute(null);
        host.Settle();
        var confirm = Descendants<Button>(scroll).Single(button => button.IsVisible && ReferenceEquals(button.Command, vm.RemoveObjectCommand));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(confirm.CommandParameter, Is.SameAs(last));
            Assert.That(group.Remove(group.Preview[1]), Is.True);
        }

        host.Settle();
        Assert.That(group.Preview[^1], Is.SameAs(first));
        var targets = Descendants<Button>(view)
            .Where(button => button.IsVisible && ReferenceEquals(button.Command, vm.RemoveObjectCommand))
            .Select(button => button.CommandParameter);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                targets,
                Is.EquivalentTo(
                    new[]
                    {
                        first, last,
                    }));

            Assert.That(sink.Errors, Is.Empty, () => string.Join(Environment.NewLine, sink.Errors));
        }
    }

    [Test]
    public void Итоговая_строка_Docker_видна_при_пустом_StatusText_и_скрыта_без_категорий()
    {
        var runner = new DockerViewModelTests.PausedRunner
        {
            Pause = false,
        };

        var service = new DockerService(runner, administratorCheck: static () => true);
        var vm = new DockerViewModel(service, new NoopDialogs(), new FakeUiDispatcher(), new FakeClipboard(), NullLogger<DockerViewModel>.Instance);
        var view = new DockerView
        {
            DataContext = vm,
            Margin = new(20),
        };

        var window = new Window
        {
            Content = view,
        };

        window.SetResourceReference(Window.BackgroundProperty, "Bg.Base");
        using var sink = BindingErrorSink.Attach();
        using var host = VisualTestHost.Show(window, 900, 600);

        VisualTestHost.Run(() => vm.EnsureLoadedAsync());
        vm.StatusText = null;
        host.Settle();

        var bucketsView = Descendant<DockerBucketsView>(view)!;
        var expectedTotals = vm.TotalsText;
        Assert.That(expectedTotals, Is.Not.Null.And.Not.Empty);
        var totalsBlock = Descendants<TextBlock>(bucketsView).Single(x => x.Text == expectedTotals);
        Assert.That(totalsBlock.IsVisible, Is.True);

        var cleanupView = Descendant<DockerCleanupView>(view)!;
        var expander = Descendants<Expander>(cleanupView).Single(x => Equals(x.Header, "Вернуть место на диск Windows"));
        expander.IsExpanded = true;
        vm.IsBusy = true;
        host.Settle();

        var compactButton = Descendants<Button>(expander).Single(x => ReferenceEquals(x.Command, vm.Compact.RunCommand));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(compactButton.IsEnabled, Is.False);
            Assert.That(compactButton.ToolTip, Is.EqualTo("Дождитесь завершения текущей операции Docker"));
        }

        vm.IsBusy = false;
        vm.Buckets.Clear();
        host.Settle();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(vm.TotalsText, Is.Null);
            Assert.That(totalsBlock.Visibility, Is.EqualTo(Visibility.Collapsed));
            Assert.That(sink.Errors, Is.Empty, () => string.Join(Environment.NewLine, sink.Errors));
        }
    }

    [TestCase(AppThemes.LightKey)]
    [TestCase(AppThemes.DarkKey)]
    public void Холодный_опрос_Docker_и_его_отмена_не_показывают_ошибку_доступности(string theme)
    {
        ThemeManager.Apply(theme);
        var runner = new DockerViewModelTests.PausedRunner();
        var vm = new DockerViewModel(DockerViewModelTests.IsolatedService(runner), new NoopDialogs(), new FakeUiDispatcher(), new FakeClipboard(), NullLogger<DockerViewModel>.Instance);
        var view = new DockerView
        {
            DataContext = vm,
            Margin = new(20),
        };

        var window = new Window
        {
            Content = view,
        };

        window.SetResourceReference(Window.BackgroundProperty, "Bg.Base");
        using var sink = BindingErrorSink.Attach();
        using var host = VisualTestHost.Show(window, 900, 600);
        var unavailable = ((StackPanel)((ScrollViewer)view.Content).Content)
            .Children.OfType<DockerUnavailableView>()
            .Single();

        try
        {
            VisualTestHost.Run(async () =>
            {
                var run = vm.EnsureLoadedAsync();
                try
                {
                    await runner.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
                    host.Settle();
                    using (Assert.EnterMultipleScope())
                    {
                        Assert.That(vm.IsBusy, Is.True);
                        Assert.That(vm.CanRun, Is.False);
                        Assert.That(unavailable.IsVisible, Is.False);
                    }

                    SaveDockerFrame(window, $"cold-poll-{theme}");
                }
                finally
                {
                    vm.CancelCommand?.Execute(null);
                    await run;
                }

                host.Settle();
                using (Assert.EnterMultipleScope())
                {
                    Assert.That(vm.IsBusy, Is.False);
                    Assert.That(vm.CanRun, Is.False);
                    Assert.That(unavailable.IsVisible, Is.False);
                    Assert.That(vm.StatusText, Does.Contain("остановлен"));
                }

                SaveDockerFrame(window, $"cold-canceled-{theme}");
                runner.Completion.TrySetResult(new(-1, string.Empty, "Docker offline"));
                await vm.EnsureLoadedAsync();
                host.Settle();
                using (Assert.EnterMultipleScope())
                {
                    Assert.That(unavailable.IsVisible, Is.True);
                    Assert.That(vm.CanRun, Is.False);
                }

                SaveDockerFrame(window, $"failed-poll-{theme}");
            });

            Assert.That(sink.Errors, Is.Empty, () => string.Join(Environment.NewLine, sink.Errors));
        }
        finally
        {
            ThemeManager.Apply(AppThemes.LightKey);
        }
    }

    private static void SaveDockerFrame(FrameworkElement element, string name)
    {
        if (!TestContext.Parameters.Get("CaptureColdDocker", false))
        {
            return;
        }

        var directory = Path.Combine(TestContext.CurrentContext.TestDirectory, "TestResults", "cold-docker");
        Directory.CreateDirectory(directory);
        ViewCapture.Save(element, Path.Combine(directory, name + ".png"));
    }
}
