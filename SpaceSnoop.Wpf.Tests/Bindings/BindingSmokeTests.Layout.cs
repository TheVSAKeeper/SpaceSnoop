using KeepShell.Bootstrap;
using KeepShell.Services.Platform;
using KeepShell.Testing;
using KeepShell.Views.Controls;
using Microsoft.Extensions.DependencyInjection;
using SpaceSnoop.Wpf.Bootstrap;
using SpaceSnoop.Wpf.Bootstrap.Gallery;
using SpaceSnoop.Wpf.Bootstrap.Storage;
using SpaceSnoop.Wpf.Localization;
using SpaceSnoop.Wpf.ViewModels;
using SpaceSnoop.Wpf.ViewModels.Overview;
using SpaceSnoop.Wpf.ViewModels.Scan;
using SpaceSnoop.Wpf.ViewModels.Schedule;
using SpaceSnoop.Wpf.ViewModels.Settings;
using SpaceSnoop.Wpf.ViewModels.Sync;
using SpaceSnoop.Wpf.Views;
using SpaceSnoop.Wpf.Views.Overview;
using SpaceSnoop.Wpf.Views.Scan;
using SpaceSnoop.Wpf.Views.Schedule;
using SpaceSnoop.Wpf.Views.Settings;
using SpaceSnoop.Wpf.Views.Sync;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace SpaceSnoop.Wpf.Tests;

public partial class BindingSmokeTests
{
    [Test]
    public void Карта_скрывает_подсказку_и_сохраняет_плитки_при_переходе_на_другую_страницу()
    {
        var scan = _services.GetRequiredService<ScanViewModel>();
        var previousMode = scan.ViewMode;
        Assert.That(_shell.TryNavigate(SectionKey.Scan), Is.True);

        try
        {
            scan.ViewMode = ScanViewMode.Treemap;
            Settle();
            var view = Descendants<ScanView>(_window).Single(static page => page.IsVisible);
            var map = Descendants<TreemapView>(view).Single(static item => item.IsVisible);
            var point = new Point(map.ActualWidth / 2, map.ActualHeight / 2);
            var tooltip = map.ShowTooltipForAutomation(point);
            Assert.That(tooltip, Is.Not.Null);
            var tile = tooltip!.Content;

            Assert.That(_shell.TryNavigate(SectionKey.Sync), Is.True);
            Settle();
            using (Assert.EnterMultipleScope())
            {
                Assert.That(view.IsVisible, Is.False);
                Assert.That(tooltip.IsOpen, Is.False);
                Assert.That(tooltip.Content, Is.Null);
            }

            Assert.That(_shell.TryNavigate(SectionKey.Scan), Is.True);
            Settle();
            using (Assert.EnterMultipleScope())
            {
                Assert.That(Descendants<ScanView>(_window).Single(), Is.SameAs(view));
                Assert.That(map.ShowTooltipForAutomation(point)?.Content, Is.SameAs(tile));
            }
        }
        finally
        {
            Descendant<TreemapView>(_window)?.HideTooltipForAutomation();
            scan.ViewMode = previousMode;
            _shell.TryNavigate(SectionKey.Scan);
            Settle();
        }
    }

    [TestCase(@"C:\")]
    [TestCase(@"\\host\share\")]
    public void Похожие_пути_видны_до_последней_папки_и_редактируются_целиком(string root)
    {
        var previous = SyncSetupViewModel.DirectoryExists;
        try
        {
            SyncSetupViewModel.DirectoryExists = static _ => true;
            CheckPathEditors(root);
        }
        finally
        {
            SyncSetupViewModel.DirectoryExists = previous;
        }
    }

    private void CheckPathEditors(string root)
    {
        var page = ActivatorUtilities.CreateInstance<SyncViewModel>(_services, new MemorySettings());
        var setup = page.Setup;
        setup.Preferences.SyncPathSuggest = false;
        var prefix = root + string.Concat(Enumerable.Repeat(@"общая папка\", 18));
        setup.LeftPath = prefix + @"архив\проект";
        setup.RightPath = prefix + @"копия\проект";
        setup.SelectedModeIndex = 0;
        var row = new SyncEndpointsRow { DataContext = page };
        using var host = VisualTestHost.Show(new() { Content = row }, 960, 240, keyboardFocus: true);
        var left = (TextBox)row.FindName("LeftPathBox");
        var right = (TextBox)row.FindName("RightPathBox");
        var leftPreview = Descendants<TextBlock>(row).Single(item => item.DataContext == left);
        var rightPreview = Descendants<TextBlock>(row).Single(item => item.DataContext == right);
        var direction = (Button)row.FindName("DirectionButton");
        Assert.That(direction.Focus(), Is.True);
        host.Settle();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(leftPreview.Text, Does.StartWith(root).And.EndWith(@"архив\проект"));
            Assert.That(rightPreview.Text, Does.StartWith(root).And.EndWith(@"копия\проект"));
            Assert.That(left.ToolTip, Is.EqualTo(setup.LeftPath));
            Assert.That(right.ToolTip, Is.EqualTo(setup.RightPath));
            Assert.That(AutomationProperties.GetName(left), Does.Contain("источник"));
            Assert.That(AutomationProperties.GetName(right), Does.Contain("приёмник"));
        }

        Assert.That(left.Focus(), Is.True);
        host.Settle();
        left.SelectAll();
        Assert.That(left.SelectedText, Is.EqualTo(setup.LeftPath));
        Assert.That(leftPreview.IsVisible, Is.False);
        left.SelectedText = prefix + @"правка\проект";
        setup.SelectedModeIndex = 1;
        Assert.That(right.Focus(), Is.True);
        host.Settle();
        Assert.That(setup.LeftPath, Is.EqualTo(prefix + @"правка\проект"));
        Assert.That(leftPreview.IsVisible, Is.True);
        Assert.That(leftPreview.Text, Does.EndWith(@"правка\проект"));
        Assert.That(AutomationProperties.GetName(left), Does.Contain("приёмник"));
        Assert.That(AutomationProperties.GetName(right), Does.Contain("источник"));
    }

    [Test]
    public void Метки_сторон_синхронизации_и_пакета_следуют_за_темой()
    {
        var endpoints = new SyncEndpointsRow { DataContext = _services.GetRequiredService<SyncViewModel>() };
        using var host = VisualTestHost.Show(new() { Content = endpoints }, 960, 240);
        using var dialog = new BatchCreateProfilesDialogViewModel(
            _services.GetRequiredService<ISettingsStore>(),
            _services.GetRequiredService<IFilePicker>(),
            _services.GetRequiredService<IUiDispatcher>());

        try
        {
            _ = _shell.Modal.ShowAsync(dialog);
            Settle();
            var batch = Descendant<BatchCreateProfilesDialogView>(_window)!;
            foreach (var theme in new[] { AppThemes.DarkKey, AppThemes.LightKey })
            {
                ThemeManager.Apply(theme);
                host.Settle();
                using (Assert.EnterMultipleScope())
                {
                    AssertMarker(endpoints, Strings.Sync_Endpoints_LeftChip, "Accent.Text");
                    AssertMarker(endpoints, Strings.Sync_Endpoints_RightChip, "State.InfoText");
                    AssertMarker(batch, Strings.Schedule_Batch_LeftChip, "Accent.Text");
                    AssertMarker(batch, Strings.Schedule_Batch_RightChip, "State.InfoText");
                }
            }
        }
        finally
        {
            _shell.Modal.RequestCancel();
            ThemeManager.Apply(AppThemes.LightKey);
            Settle();
        }

        static void AssertMarker(FrameworkElement view, string caption, string key)
        {
            var label = Descendants<TextBlock>(view).Single(block => block.Text == caption && block.Parent is Border);
            var border = (Border)label.Parent;
            Assert.That(label.Foreground, Is.SameAs(label.FindResource(key)), caption);
            Assert.That(border.BorderBrush, Is.SameAs(label.Foreground), caption);
        }
    }

    [TestCase(1000, false)]
    [TestCase(620, true)]
    public void Направление_синхронизации_остаётся_между_полями_при_переносе(double width, bool wraps)
    {
        var row = new SyncEndpointsRow
        {
            DataContext = _services.GetRequiredService<SyncViewModel>(),
        };

        using var host = VisualTestHost.Show(
            new()
            {
                Content = row,
            },
            width,
            240);

        var fields = Descendants<TextBox>(row).Where(static box => box.IsVisible).ToArray();
        Assert.That(fields, Has.Length.EqualTo(2));
        var left = fields.Single(static box => box.Name == "LeftPathBox");
        var right = fields.Single(static box => box.Name == "RightPathBox");
        var direction = Descendants<Button>(row)
            .Single(static button =>
                AutomationProperties.GetName(button)?.StartsWith("Направление:", StringComparison.Ordinal) == true);

        var leftBounds = left.TransformToAncestor(row).TransformBounds(new(left.RenderSize));
        var rightBounds = right.TransformToAncestor(row).TransformBounds(new(right.RenderSize));
        var directionBounds = direction.TransformToAncestor(row).TransformBounds(new(direction.RenderSize));

        using (Assert.EnterMultipleScope())
        {
            if (wraps)
            {
                Assert.That(directionBounds.Top, Is.GreaterThanOrEqualTo(leftBounds.Bottom));
                Assert.That(directionBounds.Bottom, Is.LessThanOrEqualTo(rightBounds.Top));
            }
            else
            {
                Assert.That(directionBounds.Left, Is.GreaterThanOrEqualTo(leftBounds.Right));
                Assert.That(directionBounds.Right, Is.LessThanOrEqualTo(rightBounds.Left));
                Assert.That(leftBounds.Top, Is.EqualTo(rightBounds.Top).Within(1));
            }

            var arrow = direction.RenderTransform.Value.Transform(new Vector(1, 0));
            Assert.That(arrow.X, Is.EqualTo(wraps ? 0 : 1).Within(0.01));
            Assert.That(arrow.Y, Is.EqualTo(wraps ? 1 : 0).Within(0.01));
            Assert.That(direction.IsEnabled, Is.True);
            Assert.That(_sink.Errors, Is.Empty, () => string.Join(Environment.NewLine, _sink.Errors));
        }
    }

    [Test]
    public void Обзор_при_ширине_1280_и_идущем_сравнении_переносит_кнопки_сводки_единой_группой()
    {
        var preferences = _services.GetRequiredService<ShellPreferences>();
        var (oldWidth, oldHeight, oldScale) = (_window.Width, _window.Height, preferences.FontScale);

        try
        {
            _window.Width = 1280;
            _window.Height = 800;
            preferences.FontScale = FontScaleManager.DefaultScale;

            Assert.That(_shell.TryNavigate(SectionKey.Overview), Is.True, "Страница «Все профили» не открылась.");
            VisualTestHost.Run(() => GalleryStates.ApplyPageAsync(SectionKey.Overview, GalleryStates.Busy, _services, _fixture));
            Settle();

            var view = Descendant<OverviewView>(_window) ?? throw new InvalidOperationException("Страница обзора не найдена.");
            var summaryPanel = Descendant<StretchWrapPanel>(view) ?? throw new InvalidOperationException("Сводка обзора не найдена.");
            var actionsPanel = Descendant<WrapPanel>(summaryPanel) ?? throw new InvalidOperationException("Группа кнопок сводки не найдена.");
            var buttons = Descendants<Button>(actionsPanel).Where(static button => button.IsVisible).ToArray();
            var bounds = buttons.Select(button => button.TransformToAncestor(view).TransformBounds(new(button.RenderSize))).ToArray();

            using (Assert.EnterMultipleScope())
            {
                Assert.That(buttons, Has.Length.EqualTo(5), "Во время сравнения в сводке должны быть видны все пять кнопок.");
                Assert.That(
                    bounds.Select(static rect => Math.Round(rect.Top)).Distinct().Count(),
                    Is.EqualTo(1),
                    "На ширине 1280 px кнопки сводки разъехались по строкам – «Синхронизировать всё» не должна отрываться от группы.");

                Assert.That(
                    bounds.Where(rect => rect.Left < -0.5 || rect.Right > (view.ActualWidth + 1)),
                    Is.Empty,
                    "Кнопка сводки выходит за ширину страницы обзора.");

                Assert.That(_sink.Errors, Is.Empty, () => string.Join(Environment.NewLine, _sink.Errors));
            }
        }
        finally
        {
            GalleryStates.ResetPage(SectionKey.Overview, GalleryStates.Busy, _services);
            preferences.FontScale = oldScale;
            _window.Width = oldWidth;
            _window.Height = oldHeight;
            Settle();
        }
    }

    [Test]
    public void Расписание_шапка_Профили_при_880x584_и_160_процентах_читается_и_не_обрезает_кнопки()
    {
        var preferences = _services.GetRequiredService<ShellPreferences>();
        var schedule = _services.GetRequiredService<ScheduleViewModel>();
        var (oldWidth, oldHeight, oldScale) = (_window.Width, _window.Height, preferences.FontScale);

        try
        {
            Assume.That(schedule.HasProfiles, Is.True, "В фикстуре расписания должны быть профили для отображения кнопки «Выбрать все».");
            Assert.That(_shell.TryNavigate(SectionKey.Schedule), Is.True, "Страница «Расписание» не открылась.");

            _window.Width = SmallWindowWidth;
            _window.Height = SmallWindowHeight;
            preferences.FontScale = FontScaleManager.MaxScale;
            Settle();

            var view = Descendant<ScheduleView>(_window) ?? throw new InvalidOperationException("Страница расписания не найдена.");
            var headerPanel = Descendant<StretchWrapPanel>(view) ?? throw new InvalidOperationException("Адаптивная шапка «Профили» не найдена.");
            var heading = Descendants<TextBlock>(headerPanel).First(static text => text.Text == "Профили");
            var actionsPanel = Descendant<WrapPanel>(headerPanel) ?? throw new InvalidOperationException("Группа кнопок шапки «Профили» не найдена.");
            var narrowButtons = Descendants<Button>(actionsPanel).Where(static button => button.IsVisible).ToArray();
            var narrowBounds = narrowButtons.Select(button => button.TransformToAncestor(view).TransformBounds(new(button.RenderSize))).ToArray();

            using (Assert.EnterMultipleScope())
            {
                Assert.That(narrowButtons, Has.Length.EqualTo(3), "В шапке «Профили» должны быть видны все три кнопки.");
                Assert.That(heading.ActualWidth, Is.GreaterThanOrEqualTo(80), "Заголовок «Профили» сжался в узком окне.");
                Assert.That(heading.ActualHeight, Is.LessThan(heading.FontSize * 2.0), "Заголовок «Профили» перенёсся на несколько строк.");
                Assert.That(
                    narrowBounds.Where(rect => rect.Left < -0.5 || rect.Right > (view.ActualWidth + 1)),
                    Is.Empty,
                    "Кнопка шапки «Профили» выходит за пределы страницы в окне 880x584 при 160 %.");
            }

            _window.Width = 1280;
            _window.Height = 800;
            preferences.FontScale = FontScaleManager.DefaultScale;
            Settle();

            var headingBounds = heading.TransformToAncestor(view).TransformBounds(new(heading.RenderSize));
            var wideButtons = Descendants<Button>(actionsPanel).Where(static button => button.IsVisible).ToArray();
            var wideBounds = wideButtons.Select(button => button.TransformToAncestor(view).TransformBounds(new(button.RenderSize))).ToArray();

            using (Assert.EnterMultipleScope())
            {
                Assert.That(
                    wideBounds.Select(static rect => Math.Round(rect.Top)).Distinct().Count(),
                    Is.EqualTo(1),
                    "На ширине 1280 px кнопки шапки «Профили» не должны переноситься на вторую строку.");

                Assert.That(
                    headingBounds.Right,
                    Is.LessThanOrEqualTo(wideBounds[0].Left + 1),
                    "На ширине 1280 px заголовок и кнопки шапки «Профили» должны стоять в одной строке.");

                Assert.That(_sink.Errors, Is.Empty, () => string.Join(Environment.NewLine, _sink.Errors));
            }
        }
        finally
        {
            preferences.FontScale = oldScale;
            _window.Width = oldWidth;
            _window.Height = oldHeight;
            Settle();
        }
    }

    [TestCase(1.0, false)]
    [TestCase(1.6, true)]
    public void Создание_профилей_оставляет_обе_кнопки_в_видимой_области(double scale, bool withFolders)
    {
        var preferences = _services.GetRequiredService<ShellPreferences>();
        var (width, height, previousScale) = (_window.Width, _window.Height, preferences.FontScale);
        using var dialog = new BatchCreateProfilesDialogViewModel(
            _services.GetRequiredService<ISettingsStore>(),
            _services.GetRequiredService<IFilePicker>(),
            _services.GetRequiredService<IUiDispatcher>());

        try
        {
            _window.Width = SmallWindowWidth;
            _window.Height = SmallWindowHeight;
            preferences.FontScale = scale;
            if (withFolders)
            {
                dialog.SourceParent = _fixture.Left;
                dialog.DestParent = _fixture.Right;
                VisualTestHost.Run(() => dialog.PendingRebuild);
                Assert.That(dialog.HasRows, Is.True);
            }

            _ = _shell.Modal.ShowAsync(dialog);
            Settle();
            var view = Descendant<BatchCreateProfilesDialogView>(_window)!;
            var buttons = Descendants<Button>(view).Where(static button => button.IsCancel || button.IsDefault).ToArray();
            Assert.That(buttons, Has.Length.EqualTo(2));

            foreach (var button in buttons)
            {
                var bounds = button.TransformToAncestor(_window).TransformBounds(new(button.RenderSize));
                Assert.That(button.IsVisible, Is.True);
                Assert.That(bounds.Height, Is.Positive);
                Assert.That(bounds.Bottom, Is.LessThan(_window.ActualHeight), button.Content?.ToString());
            }

            var fields = Descendants<TextBox>(view).Where(static field => field.IsVisible).ToArray();
            Assert.That(fields, Has.Length.EqualTo(3));
            foreach (var field in new[] { fields[^1], fields[0] })
            {
                field.BringIntoView();
                Settle();
                var bounds = field.TransformToAncestor(_window).TransformBounds(new(field.RenderSize));
                var footer = buttons[0].TranslatePoint(new(), _window);
                Assert.That(bounds.Top, Is.Positive);
                Assert.That(bounds.Bottom, Is.LessThan(footer.Y));
            }
        }
        finally
        {
            _shell.Modal.RequestCancel();
            preferences.FontScale = previousScale;
            _window.Width = width;
            _window.Height = height;
            Settle();
        }
    }

    [Test]
    public void Сегментированные_переключатели_вне_настроек_при_крупном_шрифте_в_узком_окне_не_уходят_за_край()
    {
        var preferences = _services.GetRequiredService<ShellPreferences>();
        var settings = _services.GetRequiredService<ISettingsStore>();
        var sync = _services.GetRequiredService<SyncViewModel>();
        var overview = _services.GetRequiredService<OverviewViewModel>();
        var schedule = _services.GetRequiredService<ScheduleViewModel>();
        var (oldWidth, oldHeight, oldScale) = (_window.Width, _window.Height, preferences.FontScale);
        var oldSyncMode = sync.Setup.SelectedModeIndex;
        var oldBatchMode = settings.GetInt(SettingsKeys.BatchMode, settings.GetInt(SettingsKeys.SyncMode));
        var overviewRow = overview.Rows.Rows[0];
        var oldOverviewMode = overviewRow.SelectedModeIndex;

        try
        {
            _window.Width = SmallWindowWidth;
            _window.Height = SmallWindowHeight;
            preferences.FontScale = FontScaleManager.MaxScale;

            Assert.That(_shell.TryNavigate(SectionKey.Scan), Is.True, "Страница «Сканирование» не открылась.");
            Settle();
            var scanView = Descendant<ScanView>(_window) ?? throw new InvalidOperationException("Страница скана не найдена.");
            AssertSegmentedWithin(scanView, 1, "Сканирование");

            Assert.That(_shell.TryNavigate(SectionKey.Sync), Is.True, "Страница «Синхронизация» не открылась.");
            sync.Setup.SelectedModeIndex = 2;
            Settle();
            var moreToggle = (ToggleButton)(ViewCapture.Find(_window, "MoreToggle") ?? throw new InvalidOperationException("Кнопка «Ещё» тулбара синхронизации не найдена."));
            moreToggle.IsChecked = true;
            Settle();

            try
            {
                var morePopup = (Popup)(moreToggle.FindName("MorePopup") ?? throw new InvalidOperationException("Всплывающая панель «Ещё» не найдена."));
                var moreContent = (FrameworkElement)(morePopup.Child ?? throw new InvalidOperationException("Содержимое панели «Ещё» не построено."));
                moreContent.UpdateLayout();
                Settle();
                AssertSegmentedWithin(moreContent, 3, "Синхронизация – Ещё");
            }
            finally
            {
                moreToggle.IsChecked = false;
                Settle();
            }

            Assert.That(_shell.TryNavigate(SectionKey.Overview), Is.True, "Страница «Все профили» не открылась.");
            overviewRow.SelectedModeIndex = 2;
            Settle();
            var overviewView = Descendant<OverviewView>(_window) ?? throw new InvalidOperationException("Страница обзора не найдена.");
            var rowView = Descendant<OverviewRow>(overviewView) ?? throw new InvalidOperationException("Строка профиля на обзоре не найдена.");
            var rowToggle = (ToggleButton)(rowView.FindName("RowMoreToggle") ?? throw new InvalidOperationException("Кнопка настроек строки профиля не найдена."));
            rowToggle.IsChecked = true;
            Settle();

            try
            {
                var rowPopup = Descendant<Popup>(rowView) ?? throw new InvalidOperationException("Всплывающая панель строки профиля не найдена.");
                var rowPopupContent = (FrameworkElement)(rowPopup.Child ?? throw new InvalidOperationException("Содержимое всплывающей панели строки профиля не построено."));
                rowPopupContent.UpdateLayout();
                Settle();
                AssertSegmentedWithin(rowPopupContent, 2, "Обзор – строка профиля");
            }
            finally
            {
                rowToggle.IsChecked = false;
                Settle();
            }

            Assert.That(_shell.TryNavigate(SectionKey.Cleanup), Is.True, "Страница «Очистка» не открылась.");
            VisualTestHost.Run(() => GalleryStates.ApplyPageAsync(SectionKey.Cleanup, GalleryStates.Idle, _services, _fixture));
            Settle();
            var cleanupView = Descendant<CleanupView>(_window) ?? throw new InvalidOperationException("Страница очистки не найдена.");
            AssertSegmentedWithin(cleanupView, 1, "Очистка – вкладки");

            VisualTestHost.Run(() => GalleryStates.ApplyPageAsync(SectionKey.Cleanup, GalleryStates.Development, _services, _fixture));
            Settle();
            AssertSegmentedWithin(cleanupView, 2, "Очистка – разработка");
            GalleryStates.ResetPage(SectionKey.Cleanup, GalleryStates.Development, _services);
            Settle();

            Assert.That(_shell.TryNavigate(SectionKey.Schedule), Is.True, "Страница «Расписание» не открылась.");
            Settle();
            Assume.That(schedule.Profiles.Count, Is.GreaterThanOrEqualTo(2), "В фикстуре расписания меньше двух профилей.");
            schedule.Profiles[0].EditCommand.Execute(null);
            schedule.Profiles[0].SelectedModeIndex = 2;
            schedule.Profiles[1].IsSelected = true;
            Settle();

            try
            {
                var scheduleView = Descendant<ScheduleView>(_window) ?? throw new InvalidOperationException("Страница расписания не найдена.");
                AssertSegmentedWithin(scheduleView, 6, "Расписание – пакетная панель и карточка профиля");
            }
            finally
            {
                schedule.Profiles[0].CancelCommand.Execute(null);
                schedule.Bulk.ClearSelectionCommand.Execute(null);
                Settle();
            }

            using var batchDialog = new BatchCreateProfilesDialogViewModel(
                settings,
                _services.GetRequiredService<IFilePicker>(),
                _services.GetRequiredService<IUiDispatcher>())
            {
                SelectedModeIndex = 2,
            };

            _ = _shell.Modal.ShowAsync(batchDialog);
            Settle();

            try
            {
                var batchView = Descendant<BatchCreateProfilesDialogView>(_window) ?? throw new InvalidOperationException("Диалог создания пачки профилей не показан.");
                var dialogBounds = batchView.TransformToAncestor(_window).TransformBounds(new(batchView.RenderSize));
                Assert.That(dialogBounds.Right, Is.LessThanOrEqualTo(_window.ActualWidth + 1), "Диалог пачки профилей выходит за правый край окна.");
                AssertSegmentedWithin(batchView, 2, "Диалог создания пачки профилей");
            }
            finally
            {
                _shell.Modal.RequestCancel();
                Settle();
            }

            Assert.That(_sink.Errors, Is.Empty, () => string.Join(Environment.NewLine, _sink.Errors));
        }
        finally
        {
            _shell.Modal.RequestCancel();
            GalleryStates.ResetPage(SectionKey.Cleanup, GalleryStates.Development, _services);
            sync.Setup.SelectedModeIndex = oldSyncMode;
            overviewRow.SelectedModeIndex = oldOverviewMode;
            settings.SetInt(SettingsKeys.BatchMode, oldBatchMode);
            preferences.FontScale = oldScale;
            _window.Width = oldWidth;
            _window.Height = oldHeight;
            Settle();
        }
    }

    [Test]
    public void Сегментированные_переключатели_настроек_помещаются_в_узком_окне_и_не_сбрасываются_в_null()
    {
        var preferences = _services.GetRequiredService<ShellPreferences>();
        var settings = _services.GetRequiredService<SettingsViewModel>();
        var (oldWidth, oldHeight, oldScale, oldSection) = (_window.Width, _window.Height, preferences.FontScale, settings.Sections.SelectedPath);

        try
        {
            _window.Width = SmallWindowWidth;
            _window.Height = SmallWindowHeight;
            preferences.FontScale = FontScaleManager.MaxScale;
            Assert.That(_shell.TryNavigate(SectionKey.Settings), Is.True, "Страница «Настройки» не открылась.");

            var sections = new (string Key, int ExpectedCount, string Scope, Func<FrameworkElement?> FindCard)[]
            {
                ("startup", 2, "Настройки – Запуск", () => Descendant<SettingsStartupCard>(_window)),
                ("sync", 1, "Настройки – Синхронизация", () => Descendant<SettingsExclusionsCard>(_window)),
                ("delete", 1, "Настройки – Удаление", () => Descendant<SettingsDeleteCard>(_window)),
                ("archive", 1, "Настройки – Архивация", () => Descendant<SettingsArchiveCard>(_window)),
            };

            foreach (var (key, expectedCount, scope, findCard) in sections)
            {
                settings.Sections.SelectCommand.Execute(settings.Sections[key]);
                Settle();
                var card = findCard() ?? throw new InvalidOperationException($"Карточка «{scope}» не показана.");
                AssertSegmentedWithin(card, expectedCount, scope);

                var segmentedStyle = (Style)card.FindResource("ListBox.Segmented");
                foreach (var listBox in Descendants<ListBox>(card).Where(lb => lb.IsVisible && ReferenceEquals(lb.Style, segmentedStyle)))
                {
                    var initial = listBox.SelectedItem;
                    listBox.SelectedItem = null;
                    Settle();

                    Assert.That(listBox.SelectedItem, Is.EqualTo(initial), $"Снятие выбора в «{AutomationProperties.GetName(listBox)}» оставило ListBox пустым.");
                    var container = (ListBoxItem?)listBox.ItemContainerGenerator.ContainerFromItem(initial);
                    Assert.That(container?.IsSelected, Is.True, $"Контейнер выбранного пункта «{AutomationProperties.GetName(listBox)}» потерял IsSelected.");
                }
            }

            var changed = new List<string>();
            settings.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName is not null)
                {
                    changed.Add(args.PropertyName);
                }
            };

            var expectedStartup = settings.SelectedStartupOption;
            var expectedAdmin = settings.SelectedStartupAdminOption;
            var expectedDelete = settings.SelectedDeleteModeOption;
            var expectedCompression = settings.SelectedCompressionOption;
            var expectedGit = settings.SelectedGitFolderOption;

            settings.SelectedStartupOption = null!;
            settings.SelectedStartupAdminOption = null!;
            settings.SelectedDeleteModeOption = null!;
            settings.SelectedCompressionOption = null!;
            settings.SelectedGitFolderOption = null!;

            using (Assert.EnterMultipleScope())
            {
                Assert.That(settings.SelectedStartupOption, Is.EqualTo(expectedStartup));
                Assert.That(settings.SelectedStartupAdminOption, Is.EqualTo(expectedAdmin));
                Assert.That(settings.SelectedDeleteModeOption, Is.EqualTo(expectedDelete));
                Assert.That(settings.SelectedCompressionOption, Is.EqualTo(expectedCompression));
                Assert.That(settings.SelectedGitFolderOption, Is.EqualTo(expectedGit));
                Assert.That(changed, Does.Contain(nameof(SettingsViewModel.SelectedStartupOption)));
                Assert.That(changed, Does.Contain(nameof(SettingsViewModel.SelectedStartupAdminOption)));
                Assert.That(changed, Does.Contain(nameof(SettingsViewModel.SelectedDeleteModeOption)));
                Assert.That(changed, Does.Contain(nameof(SettingsViewModel.SelectedCompressionOption)));
                Assert.That(changed, Does.Contain(nameof(SettingsViewModel.SelectedGitFolderOption)));
                Assert.That(_sink.Errors, Is.Empty, () => string.Join(Environment.NewLine, _sink.Errors));
            }
        }
        finally
        {
            settings.Sections.Restore(oldSection);
            preferences.FontScale = oldScale;
            _window.Width = oldWidth;
            _window.Height = oldHeight;
            Settle();
        }
    }

    private static void AssertSegmentedWithin(FrameworkElement container, int expectedCount, string scope)
    {
        var segmentedStyle = (Style)container.FindResource("ListBox.Segmented");
        var compactStyle = (Style)container.FindResource("ListBox.SegmentedCompact");
        var listBoxes = Descendants<ListBox>(container)
            .Where(listBox => listBox.IsVisible && (ReferenceEquals(listBox.Style, segmentedStyle) || ReferenceEquals(listBox.Style, compactStyle)))
            .ToArray();

        Assert.That(listBoxes, Has.Length.EqualTo(expectedCount), $"Неожиданное число сегментированных переключателей в области «{scope}».");

        foreach (var listBox in listBoxes)
        {
            var name = AutomationProperties.GetName(listBox);
            var label = string.IsNullOrEmpty(name) ? scope : $"{scope} ({name})";
            var bounds = listBox.TransformToAncestor(container).TransformBounds(new(listBox.RenderSize));

            using (Assert.EnterMultipleScope())
            {
                Assert.That(bounds.Left, Is.GreaterThanOrEqualTo(-0.5), $"Переключатель «{label}» уходит за левый край.");
                Assert.That(
                    bounds.Right,
                    Is.LessThanOrEqualTo(container.ActualWidth + 1),
                    $"Переключатель «{label}» выходит за правый край ({bounds.Right:F1} > {container.ActualWidth:F1}).");
            }

            var items = Descendants<ListBoxItem>(listBox).Where(static item => item.IsVisible).ToArray();
            Assert.That(items, Is.Not.Empty, $"У переключателя «{label}» не отрисованы сегменты.");

            foreach (var item in items)
            {
                var itemBounds = item.TransformToAncestor(container).TransformBounds(new(item.RenderSize));
                using (Assert.EnterMultipleScope())
                {
                    Assert.That(itemBounds.Left, Is.GreaterThanOrEqualTo(-0.5), $"Сегмент переключателя «{label}» уходит за левый край.");
                    Assert.That(
                        itemBounds.Right,
                        Is.LessThanOrEqualTo(container.ActualWidth + 1),
                        $"Сегмент переключателя «{label}» выходит за правый край ({itemBounds.Right:F1} > {container.ActualWidth:F1}).");
                }
            }
        }
    }
}
