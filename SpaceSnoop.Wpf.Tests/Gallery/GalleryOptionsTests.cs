using KeepShell.Bootstrap;
using KeepShell.Automation;
using KeepShell.Testing;
using SpaceSnoop.Wpf.Bootstrap;
using SpaceSnoop.Wpf.Bootstrap.Gallery;

namespace SpaceSnoop.Wpf.Tests;

[TestFixture]
public class GalleryOptionsTests
{
    private const string Default = @"C:\shots";

    [TestCase(GalleryCase.PageKind, SectionKey.About, false)]
    [TestCase(GalleryCase.PageKind, SectionKey.Settings, false)]
    [TestCase(GalleryCase.PageKind, SectionKey.Scan, true)]
    [TestCase(GalleryCase.PageKind, SectionKey.Sync, true)]
    [TestCase(GalleryHost.DialogKind, GalleryDialogs.Diff, true)]
    [TestCase(GalleryHost.TipKind, GalleryTips.TreemapCenter, true)]
    public void Подготовка_галереи_учитывает_все_запрошенные_кадры(string kind, string name, bool expected)
    {
        GalleryCase[] cases = [new(GalleryCase.PageKind, SectionKey.About), new(kind, name)];
        Assert.That(GalleryHost.NeedsWorkspace(cases), Is.EqualTo(expected));
    }

    [OneTimeSetUp]
    public void RegisterThemes()
    {
        PackScheme.Ensure();
        AppThemes.Register();
    }

    [Test]
    public void Без_аргументов_снимаются_все_страницы_в_двух_темах()
    {
        var options = GalleryOptions.Parse([], Default);

        Assert.Multiple(() =>
        {
            Assert.That(options.Directory, Is.EqualTo(Default));
            Assert.That(options.Pages, Is.EqualTo(SectionKey.All));
            Assert.That(options.Dialogs, Is.EqualTo(GalleryDialogs.All));
            Assert.That(options.Tips, Is.EqualTo(GalleryTips.All));
            Assert.That(options.State, Is.EqualTo(GalleryStates.Idle));
            Assert.That(
                options.Themes,
                Is.EqualTo(
                    new[]
                    {
                        AppThemes.LightKey, AppThemes.DarkKey,
                    }));

            Assert.That(options.Arguments.Unknown, Is.Empty);
        });
    }

    [TestCase("--culture", "pl-PL", "pl-PL")]
    [TestCase("--language", "fr-ca", "fr-CA")]
    public void Галерея_принимает_произвольный_тег_культуры(string key, string tag, string expected)
    {
        var options = GalleryOptions.Parse([key, tag], Default);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(options.Arguments.Culture, Is.EqualTo(expected));
            Assert.That(GalleryOptions.ReadCulture(["--themes", "dark", key, tag]).Name, Is.EqualTo(expected));
            Assert.That(options.Arguments.Unknown, Is.Empty);
        }
    }

    [Test]
    public void Диалоги_разбираются_без_повторов_а_none_отключает_их_съёмку()
    {
        var picked = GalleryOptions.Parse(["--dialogs", "diff,confirm,diff"], Default);
        var off = GalleryOptions.Parse(["--dialogs", GalleryOptions.NoneValue], Default);

        Assert.Multiple(() =>
        {
            Assert.That(
                picked.Dialogs,
                Is.EqualTo(
                    new[]
                    {
                        GalleryDialogs.Diff, GalleryDialogs.Confirm,
                    }));

            Assert.That(off.Dialogs, Is.Empty);
            Assert.That(off.Arguments.Unknown, Is.Empty);
        });
    }

    [Test]
    public void Зарегистрированная_дополнительная_тема_снимается_по_ключу()
    {
        const string theme = "gallery-test-theme";
        ThemeManager.Register(
            ThemeManager.DefaultDark with
            {
                Key = theme,
            });

        Assert.Multiple(() =>
        {
            Assert.That(GalleryOptions.Parse([], Default).Themes, Does.Not.Contain(theme));
            Assert.That(
                GalleryOptions.Parse(["--themes", theme], Default).Themes,
                Is.EqualTo(
                    new[]
                    {
                        theme,
                    }));
        });
    }

    [Test]
    public void Незнакомая_страница_и_тема_докладываются_а_остальное_снимается()
    {
        var options = GalleryOptions.Parse(["--pages", "scan,тьма", "--themes", "light,неон"], Default);

        Assert.Multiple(() =>
        {
            Assert.That(
                options.Pages,
                Is.EqualTo(
                    new[]
                    {
                        SectionKey.Scan,
                    }));

            Assert.That(
                options.Themes,
                Is.EqualTo(
                    new[]
                    {
                        AppThemes.LightKey,
                    }));

            Assert.That(
                options.Arguments.Unknown,
                Is.EqualTo(
                    new[]
                    {
                        "неон", "тьма",
                    }));
        });
    }

    [Test]
    public void Незнакомое_состояние_докладывается_и_откатывается_к_покою()
    {
        var options = GalleryOptions.Parse(["--state", "работает"], Default);

        Assert.Multiple(() =>
        {
            Assert.That(options.State, Is.EqualTo(GalleryStates.Idle));
            Assert.That(
                options.Arguments.Unknown,
                Is.EqualTo(
                    new[]
                    {
                        "работает",
                    }));
        });
    }

    [Test]
    public void Незнакомый_диалог_докладывается_а_остальные_снимаются()
    {
        var options = GalleryOptions.Parse(["--dialogs", "diff,вьюха"], Default);

        Assert.Multiple(() =>
        {
            Assert.That(
                options.Dialogs,
                Is.EqualTo(
                    new[]
                    {
                        GalleryDialogs.Diff,
                    }));

            Assert.That(
                options.Arguments.Unknown,
                Is.EqualTo(
                    new[]
                    {
                        "вьюха",
                    }));
        });
    }

    [Test]
    public async Task Параллельные_запуски_галереи_используют_разные_деревья_для_сканирования_и_сравнения()
    {
        var first = Task.Run(GalleryFixtures.Create);
        var second = Task.Run(GalleryFixtures.Create);

        try
        {
            await Task.WhenAll(first, second);
            var firstFixture = await first;
            var secondFixture = await second;
            var probe = Guid.NewGuid().ToString("N");
            await File.WriteAllTextAsync(Path.Combine(firstFixture.Left, probe), "только в первом запуске");

            using (Assert.EnterMultipleScope())
            {
                Assert.That(firstFixture.Root, Is.Not.EqualTo(secondFixture.Root).IgnoreCase);
                Assert.That(Directory.Exists(secondFixture.Left), Is.True);
                Assert.That(File.Exists(Path.Combine(secondFixture.Left, probe)), Is.False);
                Assert.That(firstFixture.Right, Is.Not.EqualTo(secondFixture.Right).IgnoreCase);
                Assert.That(Directory.Exists(secondFixture.Right), Is.True);
                Assert.That(new FileInfo(Path.Combine(secondFixture.Right, "media", "cover.png")).Length, Is.EqualTo(512_000));
            }

            firstFixture.Dispose();
            using (Assert.EnterMultipleScope())
            {
                Assert.That(Directory.Exists(firstFixture.Root), Is.False);
                Assert.That(File.Exists(Path.Combine(secondFixture.Left, "docs", "plan.txt")), Is.True);
            }
        }
        finally
        {
            DisposeIfCreated(first);
            DisposeIfCreated(second);
        }
    }

    [Test]
    public void Новый_запуск_убирает_только_свободное_дерево_со_своим_маркером()
    {
        var temporary = Directory.CreateTempSubdirectory();
        try
        {
            using var active = new GalleryFixture(temporary.FullName);
            var parent = temporary.CreateSubdirectory(GalleryFixtures.FolderName);
            var unknown = parent.CreateSubdirectory($"run-{Guid.NewGuid():N}");
            var neighbor = Path.Combine(unknown.FullName, "keep.txt");
            File.WriteAllText(neighbor, "keep");
            File.WriteAllBytes(Path.Combine(unknown.FullName, ".lease"), Guid.NewGuid().ToByteArray());

            var previous = new GalleryFixture(temporary.FullName);
            var payload = Path.Combine(previous.Root, "locked.bin");
            using (File.Create(payload))
            {
                previous.Dispose();
                using var concurrent = new GalleryFixture(temporary.FullName);
                Assert.That(File.Exists(payload), Is.True);
            }

            using var next = new GalleryFixture(temporary.FullName);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(Directory.Exists(previous.Root), Is.False);
                Assert.That(Directory.Exists(active.Root), Is.True);
                Assert.That(File.ReadAllText(neighbor), Is.EqualTo("keep"));
            }
        }
        finally
        {
            temporary.Delete(true);
        }
    }

    [Test]
    public void Подсказки_разбираются_отдельно_от_диалогов()
    {
        var picked = GalleryOptions.Parse(["--tips", "treemap-corner,treemap-corner"], Default);
        var off = GalleryOptions.Parse(["--tips", GalleryOptions.NoneValue], Default);
        var unknown = GalleryOptions.Parse(["--tips", "treemap-center,всплывашка"], Default);

        Assert.Multiple(() =>
        {
            Assert.That(
                picked.Tips,
                Is.EqualTo(
                    new[]
                    {
                        GalleryTips.TreemapCorner,
                    }));

            Assert.That(picked.Dialogs, Is.EqualTo(GalleryDialogs.All));
            Assert.That(off.Tips, Is.Empty);
            Assert.That(
                unknown.Tips,
                Is.EqualTo(
                    new[]
                    {
                        GalleryTips.TreemapCenter,
                    }));

            Assert.That(
                unknown.Arguments.Unknown,
                Is.EqualTo(
                    new[]
                    {
                        "всплывашка",
                    }));
        });
    }

    [TestCase("busy", GalleryStates.Busy)]
    [TestCase("BUSY", GalleryStates.Busy)]
    [TestCase("done", GalleryStates.Done)]
    public void Состояние_разбирается_без_учёта_регистра(string value, string state)
    {
        var options = GalleryOptions.Parse(["--state", value], Default);

        Assert.Multiple(() =>
        {
            Assert.That(options.State, Is.EqualTo(state));
            Assert.That(options.Arguments.Unknown, Is.Empty);
        });
    }

    [Test]
    public void Страницы_и_темы_разбираются_без_повторов()
    {
        var options = GalleryOptions.Parse(["--pages", "sync,scan,sync", "--themes", "dark,dark,light"], Default);

        Assert.Multiple(() =>
        {
            Assert.That(
                options.Pages,
                Is.EqualTo(
                    new[]
                    {
                        SectionKey.Sync, SectionKey.Scan,
                    }));

            Assert.That(
                options.Themes,
                Is.EqualTo(
                    new[]
                    {
                        AppThemes.DarkKey, AppThemes.LightKey,
                    }));
        });
    }

    [Test]
    public void Целиком_незнакомый_список_откатывается_к_дефолту()
    {
        var options = GalleryOptions.Parse(["--pages", "неон", "--themes", "сепия"], Default);

        Assert.Multiple(() =>
        {
            Assert.That(options.Pages, Is.EqualTo(SectionKey.All));
            Assert.That(options.Themes, Is.EqualTo(GalleryOptions.DefaultThemes));
        });
    }

    private static void DisposeIfCreated(Task<GalleryFixture> fixture)
    {
        if (fixture.IsCompletedSuccessfully)
        {
            fixture.Result.Dispose();
        }
    }
}
