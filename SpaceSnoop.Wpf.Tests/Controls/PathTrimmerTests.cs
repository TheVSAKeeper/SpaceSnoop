using SpaceSnoop.Wpf.Views.Behaviors;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;

namespace SpaceSnoop.Wpf.Tests;

[TestFixture]
[Apartment(ApartmentState.STA)]
[NonParallelizable]
public class PathTrimmerTests
{
    [Test]
    public void PathTrimmer_освобождает_строку_для_которой_загрузку_отменили_до_показа()
    {
        var reference = CreateDetachedPath();

#pragma warning disable S1215
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
#pragma warning restore S1215

        Assert.That(reference.IsAlive, Is.False);
    }

    [TestCase(@"\\files\archive\Проекты\Резервные копии\Рабочие материалы\Документы")]
    [TestCase(@"C:\Проекты\Каталог для обмена\Исходные файлы")]
    public void PathTrimmer_в_узкой_колонке_сокращает_исходный_путь_один_раз(string path)
    {
        for (var width = 60; width <= 240; width += 10)
        {
            var block = new TextBlock { Width = width, FontSize = 18 };
            block.Measure(new(width, 30));
            block.Arrange(new(0, 0, width, 30));
            PathTrimmer.SetFullPath(block, path);

            Assert.That(block.Text.Count(c => c == '…'), Is.EqualTo(1), $"{width} — {block.Text}");
            Assert.That(PathTrimmer.GetFullPath(block), Is.EqualTo(path));
        }
    }

    [Test]
    public void PathTrimmer_при_сокращении_не_разрывает_суррогатную_пару_UTF16()
    {
        var path = @"D:\Data\Projects\" + string.Concat(Enumerable.Repeat("\U0001D49E", 32));
        var encoding = new UTF8Encoding(false, true);

        for (var width = 15; width <= 120; width += 5)
        {
            var block = new TextBlock
            {
                Width = width,
            };

            block.Measure(new(width, 30));
            block.Arrange(new(0, 0, width, 30));
            PathTrimmer.SetFullPath(block, path);

            Assert.That(block.Text, Does.Contain("…"));
            Assert.DoesNotThrow(() => encoding.GetByteCount(block.Text), $"Ширина {width}");
        }
    }

    [Test]
    public void PathTrimmer_пропускает_ручное_усечение_односегментного_имени_при_включённом_TextTrimming()
    {
        var veryLongName = new string('x', 200);
        var trimmedNative = new TextBlock
        {
            Width = 60,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };

        trimmedNative.Measure(new(60, 30));
        trimmedNative.Arrange(new(0, 0, 60, 30));
        PathTrimmer.SetFullPath(trimmedNative, veryLongName);

        Assert.That(trimmedNative.Text, Is.EqualTo(veryLongName));

        trimmedNative.TextTrimming = TextTrimming.None;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(trimmedNative.Text, Does.Contain("…"));
            Assert.That(trimmedNative.Text.Length, Is.LessThan(veryLongName.Length));
        }

        trimmedNative.TextTrimming = TextTrimming.CharacterEllipsis;
        Assert.That(trimmedNative.Text, Is.EqualTo(veryLongName));

        var manualTrim = new TextBlock
        {
            Width = 60,
            TextTrimming = TextTrimming.None,
        };

        manualTrim.Measure(new(60, 30));
        manualTrim.Arrange(new(0, 0, 60, 30));
        PathTrimmer.SetFullPath(manualTrim, veryLongName);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(manualTrim.Text, Does.Contain("…"));
            Assert.That(manualTrim.Text.Length, Is.LessThan(veryLongName.Length));
        }
    }

    [Test]
    public void PathTrimmer_сокращает_длинный_путь_посередине_и_расширяет_при_увеличении_ширины()
    {
        const string fullPath = @"C:\Users\Administrator\Documents\Projects\SpaceSnoop\SpaceSnoop.Wpf\Views\Scan\ScanTreeRowTemplate.xaml";

        var block = new TextBlock
        {
            Width = 180,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };

        block.Measure(new(180, 30));
        block.Arrange(new(0, 0, 180, 30));
        PathTrimmer.SetFullPath(block, fullPath);

        var narrowText = block.Text;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(narrowText, Does.StartWith(@"C:\…\"));
            Assert.That(narrowText, Does.EndWith("ScanTreeRowTemplate.xaml"));
        }

        block.Width = 2000;
        block.Measure(new(2000, 30));
        block.Arrange(new(0, 0, 2000, 30));
        block.UpdateLayout();

        Assert.That(block.Text, Is.EqualTo(fullPath));
    }

    [TestCase(@"D:\", @"D:\…\")]
    [TestCase(@"\\host\data\", @"\\host\data\…\")]
    [TestCase("projects/", @"projects\…\")]
    public void PathTrimmer_сохраняет_начало_и_конец_пути_из_тысяч_каталогов(string root, string prefix)
    {
        var block = new TextBlock
        {
            Width = 260,
        };

        block.Measure(new(260, 30));
        block.Arrange(new(0, 0, 260, 30));
        var path = root + string.Concat(Enumerable.Repeat(@"источники/проект\", 1500)) + "архив.zip";
        PathTrimmer.SetFullPath(block, path);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(block.Text, Does.StartWith(prefix));
            Assert.That(block.Text, Does.EndWith(@"проект\архив.zip"));
            Assert.That(PathTrimmer.GetFullPath(block), Is.EqualTo(path));
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference CreateDetachedPath()
    {
        var block = new TextBlock
        {
            TextTrimming = TextTrimming.CharacterEllipsis,
        };

        PathTrimmer.SetFullPath(block, @"D:\Data\Projects\file.txt");

        return new(block);
    }
}
