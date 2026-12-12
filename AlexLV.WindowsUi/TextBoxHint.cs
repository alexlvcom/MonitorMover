using System.Windows;
using System.Windows.Controls;

namespace AlexLV.WindowsUi;

/// <summary>
/// Positions a muted hint at the caret origin of an empty text box.
/// <para>
/// Why: where typed text starts depends on the box's template, border, padding, font and UI scale, never just on its
/// Padding. A hint placed with a hand-picked margin (Margin = 9, Margin = "12,0,0,0") lands a few pixels off, so the caret
/// shows after the hint's first letter ("S|earch"). Here the hint's position is measured from the box itself with
/// <see cref="TextBox.GetRectFromCharacterIndex(int)"/>, the caret's own rectangle at index 0, and measured again whenever
/// the box is shown, resized or rescaled.
/// </para>
/// </summary>
internal static class TextBoxHint
{
    /// <summary>Puts <paramref name="box"/> and a new hint in a grid that takes over the box's margin. Use the grid in place of the box.</summary>
    /// <param name="fontSize">The hint's size; by default the box's own, so the hint lines up with typed text.</param>
    public static Grid Wrap(TextBox box, string hint, double? fontSize = null)
    {
        var text = new TextBlock { Text = hint };
        var grid = new Grid { Margin = box.Margin };
        box.Margin = new Thickness(0);
        grid.Children.Add(box); grid.Children.Add(text);
        Attach(box, text, fontSize: fontSize);
        return grid;
    }

    /// <summary>
    /// Makes an existing <paramref name="hint"/> (for example a TextBlock declared in XAML) the box's hint. It must share a
    /// Grid cell with the box and have no margin of its own; this class sets its margin, alignment, color and visibility.
    /// </summary>
    /// <param name="shown">When the hint shows; by default while the box is empty. Call the returned action when it may have changed.</param>
    /// <returns>Re-checks the hint's visibility and position.</returns>
    public static Action Attach(TextBox box, TextBlock hint, Func<bool>? shown = null, double? fontSize = null)
    {
        hint.IsHitTestVisible = false;
        hint.TextTrimming = TextTrimming.CharacterEllipsis;
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        if (fontSize is { } size) hint.FontSize = size;
        else hint.SetBinding(TextBlock.FontSizeProperty, new System.Windows.Data.Binding(nameof(TextBox.FontSize)) { Source = box });
        hint.SetBinding(TextBlock.FontFamilyProperty, new System.Windows.Data.Binding(nameof(TextBox.FontFamily)) { Source = box });
        var multiline = box.AcceptsReturn || box.TextWrapping != TextWrapping.NoWrap;
        hint.TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap;
        hint.HorizontalAlignment = HorizontalAlignment.Stretch;
        hint.VerticalAlignment = multiline ? VerticalAlignment.Top : VerticalAlignment.Center;
        void Update()
        {
            hint.Visibility = (shown?.Invoke() ?? box.Text.Length == 0) ? Visibility.Visible : Visibility.Collapsed;
            if (hint.Visibility != Visibility.Visible || !box.IsVisible || box.ActualWidth <= 0) return;
            // The caret's rectangle before the first character: exactly where typed text starts, in the box's coordinates.
            var start = box.GetRectFromCharacterIndex(0);
            if (start.IsEmpty || !double.IsFinite(start.Left) || !double.IsFinite(start.Top) || start.Left < 0) return;
            var right = box.Padding.Right + box.BorderThickness.Right + 2;
            var margin = new Thickness(start.Left, multiline ? start.Top : 0, right, 0);
            if (!SameThickness(hint.Margin, margin)) hint.Margin = margin;
        }
        box.TextChanged += (_, _) => Update();
        box.LayoutUpdated += (_, _) => Update();
        box.IsVisibleChanged += (_, _) => box.Dispatcher.BeginInvoke(Update, System.Windows.Threading.DispatcherPriority.Loaded);
        box.Loaded += (_, _) => box.Dispatcher.BeginInvoke(Update, System.Windows.Threading.DispatcherPriority.Loaded);
        Update();
        return Update;
    }

    private static bool SameThickness(Thickness a, Thickness b) =>
        Math.Abs(a.Left - b.Left) < 0.5 && Math.Abs(a.Top - b.Top) < 0.5 && Math.Abs(a.Right - b.Right) < 0.5;
}
