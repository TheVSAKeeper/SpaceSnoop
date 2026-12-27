using KeepShell.Bootstrap;
using KeepShell.Services.Platform;
using KeepShell.Testing;
using KeepShell.ViewModels;
using KeepShell.Views;
using Microsoft.Extensions.DependencyInjection;
using SpaceSnoop.Core.Domain;
using SpaceSnoop.Wpf.Bootstrap;
using SpaceSnoop.Wpf.Bootstrap.Storage;
using SpaceSnoop.Wpf.ViewModels;
using SpaceSnoop.Wpf.ViewModels.Dialogs;
using SpaceSnoop.Wpf.Views;
using SpaceSnoop.Wpf.Views.Dialogs;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace SpaceSnoop.Wpf.Tests;

[TestFixture]
[Apartment(ApartmentState.STA)]
[NonParallelizable]
public class DeleteDialogLayoutTests
{
    private const int Rows = 4314;
    private const int Pages = 12;
    private const double WindowWidth = 1440;
    private const double WindowHeight = 900;

    private string _root = null!;
    private ServiceProvider _services = null!;
    private KeepShellLogging _logging = null!;
    private VisualTestHost _host = null!;
    private MainWindow _window = null!;
    private ModalHostViewModel _modals = null!;

    [OneTimeSetUp]
    public void OneTimeSetUp()
    {
        // Класс App брать нельзя: его OnStartup висит в очереди диспетчера и на первой же прокачке
        // запускает настоящее приложение – разбор в docs/ui-tests-window-focus.md.
        _ = TestApplication.Ensure(AppResources.Sources);

        _root = Path.Combine(Path.GetTempPath(), "spacesnoop-delete-layout", Guid.NewGuid().ToString("N"));

        ISettingsStore settings = new MemorySettings();
        settings.SetBool(SettingsKeys.UpdateCheckOnStartup, false);

        AppThemes.Register();
        ThemeManager.Apply(AppThemes.LightKey);
        ViewLocator.InstallIntoApplication();

        _logging = KeepShellLogging.Bootstrap(
            new()
            {
                LogsDirectory = Path.Combine(_root, "logs"),
                FileNamePrefix = AppInfo.LogFilePrefix,
            });

        _services = App.ConfigureServices(settings, _logging);
        _window = _services.GetRequiredService<MainWindow>();
        _modals = _services.GetRequiredService<ModalHostViewModel>();

        // Фикстура проверяет, что список берёт клавиатурный фокус, а Focus() в неактивируемом окне
        // отвечает false – ей нужен настоящий фокус, и хост вернёт активное окно человеку сам.
        _host = VisualTestHost.Show(_window, WindowWidth, WindowHeight, true);
        _host.Settle();
    }

    [OneTimeTearDown]
    public void OneTimeTearDown()
    {
        _host?.Dispose();
        _services?.Dispose();
        _logging?.Dispose();

        try
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, true);
            }
        }
        catch (IOException exception)
        {
            TestContext.Out.WriteLine($"Не удалось удалить каталог стенда {_root}: {exception.Message}");
        }
    }

    [TestCase(AppThemes.DarkKey, 1, true)]
    [TestCase(AppThemes.LightKey, 1, true)]
    [TestCase(AppThemes.DarkKey, 1.6, true)]
    [TestCase(AppThemes.LightKey, 1.6, false)]
    public void Последний_объект_показывает_путь_под_именем_и_способ_удаления(string theme, double scale, bool permanent)
    {
        using var transition = ThemeTransitionOverlay.Suppress();
        using var sink = BindingErrorSink.Attach();
        var preferences = _services.GetRequiredService<ShellPreferences>();
        var originalScale = preferences.FontScale;
        var root = new DirectorySpace(@"C:\Library\Games\Portable", null, default, default);
        var dialog = _services.GetRequiredService<DeleteProgressDialogFactory>().Create(
            [new SampleFolder(root), new DirectorySpace("Backup", root, default, default)], permanent);
        try
        {
            preferences.FontScale = scale;
            ThemeManager.Apply(theme);
            (_window.Width, _window.Height) = scale > 1 ? (880, 584) : (1280, 790);
            _ = _modals.ShowAsync(dialog);
            _host.Settle();
            Assert.That(dialog.ShowIntro, Is.True);
            dialog.ExcludeCommand.Execute(dialog.Items[1]);
            _host.Settle();

            var view = Descendant<DeleteProgressDialogView>(_window)!;
            var row = dialog.Items.Single();
            var texts = Descendants<TextBlock>(view).Where(block => block.IsVisible).ToArray();
            var name = texts.Single(block => block.Text == row.Name);
            var parent = texts.Single(block => block.Text == row.ParentPath);
            var start = Descendants<Button>(view).Single(button => Equals(button.Command, dialog.StartCommand));
            var action = Descendants<ListBox>(view).Single(control => control.IsVisible);
            Assert.That(action.SelectedIndex, Is.Zero);
            Assert.That(Descendants<ComboBox>(view), Is.Empty);
            Capture($"single-{theme}-{scale * 100:0}");
            Assert.That(texts.Select(block => block.Text), Does.Contain(permanent ? "Удалить безвозвратно?" : "Переместить в корзину?"));
            Assert.That(texts.Select(block => block.Text), Does.Not.Contain(dialog.IntroText));
            Assert.That(parent.TranslatePoint(default, view).Y, Is.GreaterThan(name.TranslatePoint(default, view).Y));
            Assert.That(parent.TranslatePoint(default, view).X, Is.EqualTo(name.TranslatePoint(default, view).X).Within(1));
            Assert.That(start.TranslatePoint(new(0, start.ActualHeight), _window).Y, Is.LessThanOrEqualTo(_window.ActualHeight));
            Assert.That(action.TranslatePoint(new(action.ActualWidth, 0), view).X, Is.EqualTo(start.TranslatePoint(new(start.ActualWidth, 0), view).X).Within(1));
            Assert.That(sink.Errors, Is.Empty, () => string.Join(Environment.NewLine, sink.Errors));
        }
        finally
        {
            _modals.RequestCancel();
            preferences.FontScale = originalScale;
            ThemeManager.Apply(AppThemes.LightKey);
            (_window.Width, _window.Height) = (WindowWidth, WindowHeight);
            _host.Settle();
        }
    }

    private sealed class SampleFolder(DirectorySpace parent) : DirectorySpace("The Alters", parent, default, default)
    {
        public override long TotalSize => 51_110_000_000;
    }

    [Test]
    public void Быстрый_режим_действие_и_подтверждение_остановки_доступны_в_диалоге()
    {
        var dialog = _services.GetRequiredService<DeleteProgressDialogFactory>().Create(BuildItems(4), true);
        _ = _modals.ShowAsync(dialog);
        _host.Settle();
        try
        {
            var view = Descendant<DeleteProgressDialogView>(_window)!;
            var fast = Descendants<CheckBox>(view).Single(control => control.IsVisible);
            fast.IsChecked = true;
            var action = Descendants<ListBox>(view).Single(control => control.IsVisible);
            foreach (var choice in dialog.Completion.Choices)
            {
                action.SetCurrentValue(ListBox.SelectedItemProperty, choice);
                _host.Settle();
                Assert.That(dialog.Completion.Selected, Is.EqualTo(choice.Value));
                Assert.That(Descendants<TextBlock>(view).Any(block => block.IsVisible && block.Text == choice.Label), Is.True);
            }

            dialog.Completion.Selected = CompletionAction.Sleep;
            _host.Settle();
            var selected = (ListBoxItem)action.ItemContainerGenerator.ContainerFromItem(dialog.Completion.SelectedChoice);
            selected.IsSelected = false;
            _host.Settle();
            Assert.That(dialog.Fast, Is.True);
            Assert.That(dialog.Completion.Selected, Is.EqualTo(CompletionAction.Sleep));
            Assert.That(action.SelectedItem, Is.EqualTo(dialog.Completion.SelectedChoice));
            Assert.That(action.SelectedIndex, Is.EqualTo(action.Items.IndexOf(dialog.Completion.SelectedChoice)));
            Assert.That(selected.IsSelected, Is.True);
            action.SetCurrentValue(ListBox.SelectedIndexProperty, -1);
            _host.Settle();
            Assert.That(selected.IsSelected, Is.True);
            Assert.That(action.SelectedIndex, Is.EqualTo(action.Items.IndexOf(dialog.Completion.SelectedChoice)));
            Capture("fast");
            dialog.ShowRunningForAutomation(1);
            dialog.Stop.AskCommand.Execute(null);
            _host.Settle();
            Assert.That(Descendants<Button>(view).Any(button => button.IsVisible && Equals(button.Command, dialog.Stop.ConfirmCommand)), Is.True);
            Capture("stop");
            dialog.Stop.ContinueCommand.Execute(null);
            Assert.That(dialog.IsRunning && !dialog.CancelRequested, Is.True);
        }
        finally
        {
            dialog.IsRunning = false;
            _modals.RequestCancel();
            _host.Settle();
        }
    }

    private void Capture(string name)
    {
        if (TestContext.Parameters.Get("CaptureCleanupResult", false))
        {
            var output = Directory.CreateDirectory(Path.Combine(TestContext.CurrentContext.TestDirectory, "TestResults", "delete")).FullName;
            ViewCapture.Save(_window, Path.Combine(output, name + ".png"));
        }
    }

    [Test]
    public void Значок_идущей_строки_крутится_только_при_разрешённых_анимациях()
    {
        var dialog = _services.GetRequiredService<DeleteProgressDialogFactory>().Create(BuildItems(), false);

        _ = _modals.ShowAsync(dialog);
        _host.Settle();

        try
        {
            var (_, _, panel) = Parts();
            var row = dialog.Items[0];

            row.State = DeleteRowState.Deleting;
            _host.Settle();

            var rotation = Rotation(panel, row);

            Assert.That(rotation, Is.Not.Null, "У значка идущей строки нет поворота – крутить нечего.");

            var animated = SystemParameters.ClientAreaAnimation;

            TestContext.Out.WriteLine($"Анимации клиентской области: {animated}; поворот значка анимирован: {rotation!.HasAnimatedProperties}.");

            Assert.That(
                rotation.HasAnimatedProperties,
                Is.EqualTo(animated),
                animated
                    ? "Значок идущей строки не крутится, хотя анимации в системе разрешены."
                    : "Анимации в системе выключены, а значок идущей строки всё равно крутится – настройку никто не спросил.");
        }
        finally
        {
            _modals.RequestCancel();
            _host.Settle();
        }
    }

    [Test]
    public void Идущее_удаление_показывает_состояние_пачки_отмену_и_причину_отказа()
    {
        using var sink = BindingErrorSink.Attach();
        const string error = "Файл занят";
        var dialog = _services.GetRequiredService<DeleteProgressDialogFactory>().Create(BuildItems(3), false);

        _ = _modals.ShowAsync(dialog);
        _host.Settle();

        try
        {
            dialog.IsRunning = true;
            dialog.StatusText = "Удаление…";
            dialog.CountText = "1 / 3";
            dialog.IsChunkRunning = true;
            dialog.BatchCaption = "объекты 2–3 из 3";
            dialog.DiagnosticsText = "118 файлов/с";
            dialog.Items[0].State = DeleteRowState.Failed;
            dialog.Items[0].Error = error;
            _host.Settle();

            var view = Descendant<DeleteProgressDialogView>(_window)!;
            var progress = Descendants<ProgressBar>(view).Single();
            Assert.That(progress.IsIndeterminate, Is.False);

            var cancel = Descendants<Button>(view).Single(button => Equals(button.Content, "Остановить удаление"));
            using (Assert.EnterMultipleScope())
            {
                Assert.That(cancel.IsVisible && cancel.IsEnabled, Is.True);
                Assert.That(cancel.ToolTip, Does.Contain("в конце текущей пачки"));
            }

            dialog.ChunkElapsedText = "идёт 3 с";
            dialog.CancelRequested = true;
            _host.Settle();

            var text = Descendants<TextBlock>(view).Where(static block => block.IsVisible).ToList();
            using (Assert.EnterMultipleScope())
            {
                Assert.That(progress.IsIndeterminate, Is.True);
                Assert.That(cancel.Content, Is.EqualTo("Остановка запрошена…"));
                Assert.That(cancel.IsEnabled, Is.True);
                Assert.That(text.Any(block => block.Text == error), Is.True);
                Assert.That(
                    Descendants<FrameworkElement>(view).Any(element => element.ToolTip is string tip && tip.Contains(error, StringComparison.Ordinal)),
                    Is.True);

                Assert.That(
                    text.Any(block => block.Text == "118 файлов/с" && AutomationProperties.GetName(block) == "Диагностика удаления"),
                    Is.True);

                foreach (var announcement in new[]
                {
                    "Удаление…", "1 / 3", "объекты 2–3 из 3", "идёт 3 с",
                })
                {
                    Assert.That(
                        text.Any(block => block.Text == announcement && AutomationProperties.GetLiveSetting(block) == AutomationLiveSetting.Polite),
                        Is.True,
                        announcement);
                }

                Assert.That(sink.Errors, Is.Empty, () => string.Join(Environment.NewLine, sink.Errors));
            }

            dialog.IsChunkRunning = false;
            dialog.ChunkElapsedText = null;
            _host.Settle();
            Assert.That(progress.IsIndeterminate, Is.False);
        }
        finally
        {
            dialog.ClearForAutomation();
            _modals.RequestCancel();
            _host.Settle();
        }
    }

    [Test]
    public void Клавиатура_и_колесо_берут_экран_а_не_три_строки()
    {
        var dialog = _services.GetRequiredService<DeleteProgressDialogFactory>().Create(BuildItems(), false);

        _ = _modals.ShowAsync(dialog);
        _host.Settle();

        try
        {
            var (list, scroll, panel) = Parts();
            var viewport = scroll.ViewportHeight;

            list.Focus();

            Assert.That(
                Keyboard.FocusedElement,
                Is.SameAs(list),
                $"Клавиатурный фокус держит {Describe(Keyboard.FocusedElement)}, а не список – "
                + "PageDown и End до него не дойдут никогда.");

            Press(list, Key.PageDown);
            var page = scroll.VerticalOffset;

            Press(list, Key.End);
            var end = scroll.VerticalOffset;

            Press(list, Key.Home);
            var home = scroll.VerticalOffset;

            Wheel(panel, -Mouse.MouseWheelDeltaForOneLine);
            var wheel = scroll.VerticalOffset;

            TestContext.Out.WriteLine($"Видимая область {viewport:N1}: PageDown → {page:N1}, End → {end:N1}, Home → {home:N1}, щелчок колеса → {wheel:N1}.");

            using (Assert.EnterMultipleScope())
            {
                Assert.That(
                    page,
                    Is.GreaterThan(viewport - 2).And.LessThanOrEqualTo(viewport),
                    $"PageDown сдвинул список на {page:N1} при видимой области {viewport:N1} – это не экран.");

                Assert.That(
                    end,
                    Is.EqualTo(scroll.ScrollableHeight),
                    $"End остановился на {end:N1} вместо конца списка {scroll.ScrollableHeight:N1}.");

                Assert.That(home, Is.Zero, $"Home остановился на {home:N1} вместо начала списка.");

                Assert.That(
                    wheel,
                    Is.GreaterThan(viewport - 2).And.LessThanOrEqualTo(viewport),
                    $"Щелчок колеса дал {wheel:N1} строк при видимой области {viewport:N1} – шаг снова считанные строки.");
            }
        }
        finally
        {
            _modals.RequestCancel();
            _host.Settle();
        }
    }

    [Test]
    public void Список_диалога_удаления_раскладывает_только_видимое_и_переиспользует_строки()
    {
        var dialog = _services.GetRequiredService<DeleteProgressDialogFactory>().Create(BuildItems(), false);

        _ = _modals.ShowAsync(dialog);
        _host.Settle();

        try
        {
            var (list, scroll, panel) = Parts();

            using (Assert.EnterMultipleScope())
            {
                Assert.That(list.Items, Has.Count.EqualTo(Rows), "Список получил не все строки – мерить нечего.");

                Assert.That(
                    VirtualizingPanel.GetScrollUnit(list),
                    Is.EqualTo(ScrollUnit.Item),
                    "Прокрутка перешла в пиксели: видимая область больше не считается строками, и бюджет ниже теряет смысл.");
            }

            var viewport = scroll.ViewportHeight;

            Assert.That(
                viewport,
                Is.GreaterThan(0).And.LessThan(Rows),
                $"Видимая область списка – {viewport:N1} строк из {Rows}: высота пришла бесконечной, виртуализация выключена.");

            var budget = ((int)Math.Ceiling(viewport) * 5) + 16;
            var realized = new HashSet<UIElement>();
            var opened = Realized(panel);
            realized.UnionWith(opened);

            for (var page = 1; page <= Pages; page++)
            {
                var before = scroll.VerticalOffset;

                scroll.ScrollToVerticalOffset(page * viewport);
                _host.Settle();

                Assert.That(
                    scroll.VerticalOffset,
                    Is.GreaterThan(before),
                    $"Прокрутка встала на {before:N1} на {page}-м экране – дальше проверка переиспользования ничего не значит.");

                realized.UnionWith(Realized(panel));
            }

            TestContext.Out.WriteLine(
                $"Строк {Rows}, видимая область {viewport:N1}, при открытии реализовано {opened.Count}, "
                + $"за {Pages} экранов прокрутки создано {realized.Count} контейнеров при бюджете {budget}.");

            using (Assert.EnterMultipleScope())
            {
                Assert.That(
                    opened,
                    Has.Count.LessThanOrEqualTo(budget),
                    $"При открытии реализовано {opened.Count} строк из {Rows} – список раскладывается целиком.");

                Assert.That(
                    realized,
                    Has.Count.LessThanOrEqualTo(budget),
                    $"За {Pages} экранов прокрутки создано {realized.Count} контейнеров при бюджете {budget} – "
                    + "строки не переиспользуются, режим Recycling не работает.");
            }
        }
        finally
        {
            _modals.RequestCancel();
            _host.Settle();
        }
    }

    [Test]
    public void Список_догоняет_текущую_строку_и_уступает_ручной_прокрутке()
    {
        const int Followed = 3000;
        const int Later = 4000;
        const int AfterManual = 100;

        var dialog = _services.GetRequiredService<DeleteProgressDialogFactory>().Create(BuildItems(), false);

        _ = _modals.ShowAsync(dialog);
        _host.Settle();

        try
        {
            var (list, scroll, panel) = Parts();
            var viewport = scroll.ViewportHeight;

            Assert.That(scroll.VerticalOffset, Is.Zero, "Список открылся не с начала – движение за работой не от чего считать.");

            dialog.FollowIndex = Followed;
            _host.Settle();

            var followed = scroll.VerticalOffset;

            TestContext.Out.WriteLine($"Строка {Followed} из {Rows}: видимая область {viewport:N1}, смещение стало {followed:N1}.");

            using (Assert.EnterMultipleScope())
            {
                Assert.That(
                    followed,
                    Is.LessThanOrEqualTo(Followed).And.GreaterThan(Followed - viewport),
                    $"Строка {Followed} осталась вне видимой области [{followed:N1}; {followed + viewport:N1}) – список не следует за работой.");

                Assert.That(
                    Realized(panel).Any(child => ReferenceEquals((child as FrameworkElement)?.DataContext, dialog.Items[Followed])),
                    Is.True,
                    $"Строка {Followed} не реализована после прокрутки – смещение уехало не туда.");
            }

            dialog.FollowIndex = Later;
            _host.Settle();

            var later = scroll.VerticalOffset;

            Assert.That(
                later,
                Is.LessThanOrEqualTo(Later).And.GreaterThan(Later - viewport),
                $"Вторая пачка ушла на строку {Later}, а список остался на [{later:N1}; {later + viewport:N1}) – "
                + "следование приняло собственную прокрутку за руку человека и выключило себя.");

            scroll.ScrollToVerticalOffset(0);
            _host.Settle();

            var manual = scroll.VerticalOffset;

            dialog.FollowIndex = AfterManual;
            _host.Settle();

            using (Assert.EnterMultipleScope())
            {
                Assert.That(
                    scroll.VerticalOffset,
                    Is.EqualTo(manual),
                    $"После ручной прокрутки на {manual:N1} список уехал на {scroll.VerticalOffset:N1} – следование выдёргивает его из-под человека.");

                Assert.That(list.Items, Has.Count.EqualTo(Rows));
            }
        }
        finally
        {
            _modals.RequestCancel();
            _host.Settle();
        }
    }

    private static string Describe(IInputElement? element)
    {
        return element is null ? "ничего" : element.GetType().Name;
    }

    private static RotateTransform? Rotation(Panel panel, object row)
    {
        var container = panel.Children
            .Cast<UIElement>()
            .FirstOrDefault(child => ReferenceEquals((child as FrameworkElement)?.DataContext, row));

        return container is null ? null : Transform(container);
    }

    private static RotateTransform? Transform(DependencyObject root)
    {
        if ((root as UIElement)?.RenderTransform is RotateTransform rotate)
        {
            return rotate;
        }

        var count = VisualTreeHelper.GetChildrenCount(root);

        for (var index = 0; index < count; index++)
        {
            if (Transform(VisualTreeHelper.GetChild(root, index)) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }

    private static IReadOnlyList<SpaceBase> BuildItems(int count = Rows)
    {
        var root = new DirectorySpace(@"C:\Стенд", null, DateTime.Now, DateTime.Now);
        var items = new List<SpaceBase>(count);

        for (var index = 0; index < count; index++)
        {
            items.Add(new DirectorySpace($"объект-{index:D5}", root, DateTime.Now, DateTime.Now));
        }

        return items;
    }

    private (ItemsControl List, ScrollViewer Scroll, VirtualizingStackPanel Panel) Parts()
    {
        var list = ViewCapture.Find(_window, "MarkedItems") as ItemsControl;
        Assert.That(list, Is.Not.Null, "В диалоге удаления нет списка MarkedItems – проверять нечего.");

        var scroll = Descendant<ScrollViewer>(list);
        var panel = Descendant<VirtualizingStackPanel>(list);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(scroll, Is.Not.Null, "У списка нет своего ScrollViewer – прокручивает его кто-то снаружи.");
            Assert.That(panel, Is.Not.Null, "Список построен не виртуализирующей панелью.");
        }

        return (list, scroll!, panel!);
    }

    private void Press(UIElement target, Key key)
    {
        target.RaiseEvent(
            new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(_window), 0, key)
            {
                RoutedEvent = Keyboard.KeyDownEvent,
            });

        _host.Settle();
    }

    private void Wheel(UIElement target, int delta)
    {
        var preview = new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, delta)
        {
            RoutedEvent = UIElement.PreviewMouseWheelEvent,
        };

        target.RaiseEvent(preview);

        if (!preview.Handled)
        {
            target.RaiseEvent(
                new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, delta)
                {
                    RoutedEvent = UIElement.MouseWheelEvent,
                });
        }

        _host.Settle();
    }

    private static IReadOnlyCollection<UIElement> Realized(Panel panel)
    {
        return [.. panel.Children.Cast<UIElement>()];
    }

    private static T? Descendant<T>(DependencyObject root)
        where T : DependencyObject
    {
        return Descendants<T>(root).FirstOrDefault();
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root)
        where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);

            if (child is T found)
            {
                yield return found;
            }

            foreach (var nested in Descendants<T>(child))
            {
                yield return nested;
            }
        }
    }
}
