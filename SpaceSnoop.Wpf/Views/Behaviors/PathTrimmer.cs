using System.Buffers;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Data;
using System.Windows.Media;

namespace SpaceSnoop.Wpf.Views.Behaviors;

public static class PathTrimmer
{
    private const string Ellipsis = "…";

    private static readonly char[] PathSeparators = [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar];
    private static readonly SearchValues<char> PathSeparatorSearch = SearchValues.Create(PathSeparators);
    private static readonly ConditionalWeakTable<TextBlock, TrimState> States = new();

    private static readonly DependencyProperty ObservedTrimmingProperty = DependencyProperty.RegisterAttached(
        "ObservedTrimming",
        typeof(TextTrimming),
        typeof(PathTrimmer),
        new(TextTrimming.None, static (target, _) => Apply((TextBlock)target)));

    public static readonly DependencyProperty FullPathProperty = DependencyProperty.RegisterAttached(
        "FullPath",
        typeof(string),
        typeof(PathTrimmer),
        new(string.Empty, OnFullPathChanged));

    public static string GetFullPath(DependencyObject element)
    {
        return (string)element.GetValue(FullPathProperty);
    }

    public static void SetFullPath(DependencyObject element, string value)
    {
        element.SetValue(FullPathProperty, value);
    }

    private static void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (sender is TextBlock textBlock)
        {
            Apply(textBlock);
        }
    }

    private static void OnLoaded(object sender, RoutedEventArgs e)
    {
        Apply((TextBlock)sender);
    }

    private static void OnFullPathChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock textBlock)
        {
            return;
        }

        if (string.IsNullOrEmpty(e.NewValue as string))
        {
            textBlock.SizeChanged -= OnSizeChanged;
            textBlock.Loaded -= OnLoaded;
            BindingOperations.ClearBinding(textBlock, ObservedTrimmingProperty);
            States.Remove(textBlock);
        }
        else if (string.IsNullOrEmpty(e.OldValue as string))
        {
            textBlock.SizeChanged += OnSizeChanged;
            textBlock.Loaded += OnLoaded;
            textBlock.SetBinding(
                ObservedTrimmingProperty,
                new Binding(nameof(TextBlock.TextTrimming))
                {
                    RelativeSource = RelativeSource.Self,
                    Mode = BindingMode.OneWay,
                });
        }

        Apply(textBlock);
    }

    private static void Apply(TextBlock textBlock)
    {
        var full = GetFullPath(textBlock) ?? string.Empty;

        if (string.IsNullOrEmpty(full))
        {
            SetTextIfChanged(textBlock, string.Empty);
            return;
        }

        if (textBlock.TextTrimming != TextTrimming.None && !full.AsSpan().ContainsAny(PathSeparatorSearch))
        {
            SetTextIfChanged(textBlock, full);
            return;
        }

        var available = textBlock.ActualWidth;

        if (available <= 1)
        {
            SetTextIfChanged(textBlock, full);
            return;
        }

        var fontFamily = textBlock.FontFamily;
        var fontStyle = textBlock.FontStyle;
        var fontWeight = textBlock.FontWeight;
        var fontStretch = textBlock.FontStretch;
        var fontSize = textBlock.FontSize;
        var flowDirection = textBlock.FlowDirection;
        var pixelsPerDip = VisualTreeHelper.GetDpi(textBlock).PixelsPerDip;

        var state = States.GetOrCreateValue(textBlock);

        if (state.Matches(
                full,
                available,
                fontFamily,
                fontStyle,
                fontWeight,
                fontStretch,
                fontSize,
                flowDirection,
                pixelsPerDip)
            && string.Equals(textBlock.Text, state.Result, StringComparison.Ordinal))
        {
            return;
        }

        var typeface = state.GetOrCreateTypeface(fontFamily, fontStyle, fontWeight, fontStretch);
        var result = new PathMeasure(typeface, fontSize, flowDirection, pixelsPerDip, available).Fit(full);

        state.Update(full, available, fontSize, flowDirection, pixelsPerDip, result);
        SetTextIfChanged(textBlock, result);
    }

    private static void SetTextIfChanged(TextBlock textBlock, string value)
    {
        if (!string.Equals(textBlock.Text, value, StringComparison.Ordinal))
        {
            textBlock.Text = value;
        }
    }

    private readonly struct PathMeasure(Typeface typeface, double fontSize, FlowDirection flowDirection, double pixelsPerDip, double available)
    {
        public string Fit(string path)
        {
            if (FitsPath(path))
            {
                return path;
            }

            var rootEnd = path.AsSpan().IndexOfAny(PathSeparatorSearch);
            if (rootEnd == 0 && path.StartsWith(@"\\", StringComparison.Ordinal))
            {
                rootEnd = Path.GetPathRoot(path.AsSpan()).Length;
            }

            var separator = Path.TrimEndingDirectorySeparator(path.AsSpan()).LastIndexOfAny(PathSeparatorSearch);

            if (separator <= rootEnd)
            {
                return TrimMiddle(path, path.Length);
            }

            var prefix = $"{path.AsSpan(0, rootEnd)}{Path.DirectorySeparatorChar}{Ellipsis}{Path.DirectorySeparatorChar}";
            var best = string.Concat(prefix, path.AsSpan(separator + 1));
            if (!Fits(best))
            {
                return TrimMiddle(path, best.Length);
            }

            while (separator > rootEnd)
            {
                separator = path.AsSpan(0, separator).LastIndexOfAny(PathSeparatorSearch);
                if (separator <= rootEnd)
                {
                    break;
                }

                var tail = path[(separator + 1)..].Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);
                var candidate = prefix + tail;
                if (!Fits(candidate))
                {
                    break;
                }

                best = candidate;
            }

            return best;
        }

        private bool FitsPath(string path)
        {
            var estimate = Math.Ceiling(2 * available / fontSize);
            while (estimate < path.Length)
            {
                var start = (int)estimate;
                var separator = path.AsSpan(start).IndexOfAny(PathSeparatorSearch);
                var end = start + separator + 1;
                if (separator < 0 || end == path.Length)
                {
                    break;
                }

                if (!Fits(path[..end]))
                {
                    return false;
                }

                estimate = end * 2d;
            }

            return Fits(path);
        }

        private string TrimMiddle(string text, int maxLength)
        {
            var low = 0;
            var high = maxLength;
            var result = Ellipsis;

            while (low <= high)
            {
                var keep = (low + high) / 2;
                var head = keep / 2;
                var tail = text.Length - (keep - head);
                if (head > 0 && char.IsSurrogatePair(text, head - 1))
                {
                    head--;
                }

                if (tail > 0 && char.IsSurrogatePair(text, tail - 1))
                {
                    tail++;
                }

                var candidate = string.Concat(text.AsSpan(0, head), Ellipsis, text.AsSpan(tail));
                if (Fits(candidate))
                {
                    result = candidate;
                    low = keep + 1;
                }
                else
                {
                    high = keep - 1;
                }
            }

            return result;
        }

        private bool Fits(string text)
        {
            var formatted = new FormattedText(
                text,
                CultureInfo.CurrentUICulture,
                flowDirection,
                typeface,
                fontSize,
                Brushes.Black,
                pixelsPerDip);

            return formatted.Width <= available;
        }
    }

    private sealed class TrimState
    {
        private FontFamily? _fontFamily;
        private FontStyle _fontStyle;
        private FontWeight _fontWeight;
        private FontStretch _fontStretch;
        private Typeface? _typeface;

        private string? _full;
        private double _available;
        private double _fontSize;
        private FlowDirection _flowDirection;
        private double _pixelsPerDip;

        public string? Result { get; private set; }

        public bool Matches(
            string full,
            double available,
            FontFamily fontFamily,
            FontStyle fontStyle,
            FontWeight fontWeight,
            FontStretch fontStretch,
            double fontSize,
            FlowDirection flowDirection,
            double pixelsPerDip)
        {
            return Result is not null
                && string.Equals(_full, full, StringComparison.Ordinal)
                && BitConverter.DoubleToInt64Bits(_available) == BitConverter.DoubleToInt64Bits(available)
                && BitConverter.DoubleToInt64Bits(_fontSize) == BitConverter.DoubleToInt64Bits(fontSize)
                && _flowDirection == flowDirection
                && BitConverter.DoubleToInt64Bits(_pixelsPerDip) == BitConverter.DoubleToInt64Bits(pixelsPerDip)
                && _fontStyle == fontStyle
                && _fontWeight == fontWeight
                && _fontStretch == fontStretch
                && Equals(_fontFamily, fontFamily);
        }

        public Typeface GetOrCreateTypeface(FontFamily fontFamily, FontStyle fontStyle, FontWeight fontWeight, FontStretch fontStretch)
        {
            if (_typeface is not null
                && _fontStyle == fontStyle
                && _fontWeight == fontWeight
                && _fontStretch == fontStretch
                && Equals(_fontFamily, fontFamily))
            {
                return _typeface;
            }

            _fontFamily = fontFamily;
            _fontStyle = fontStyle;
            _fontWeight = fontWeight;
            _fontStretch = fontStretch;
            _typeface = new(fontFamily, fontStyle, fontWeight, fontStretch);
            return _typeface;
        }

        public void Update(
            string full,
            double available,
            double fontSize,
            FlowDirection flowDirection,
            double pixelsPerDip,
            string result)
        {
            _full = full;
            _available = available;
            _fontSize = fontSize;
            _flowDirection = flowDirection;
            _pixelsPerDip = pixelsPerDip;
            Result = result;
        }
    }
}
