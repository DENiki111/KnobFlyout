using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace KnobFlyout.Osd
{
    /// <summary>Aussehen eines Menüs im Flyout-Stil, abgeleitet vom gewählten Media-Design (MediaOsd.MenuLookFor).</summary>
    internal sealed record MenuLook(Brush Background, Brush Edge, Brush Fg, bool Light, double ContentOpacity, FontFamily? Font, double Radius);

    /// <summary>
    /// Menü im Stil des Media-Flyouts: das „…“-Menü und das Menü am Tray-Symbol. Farben, Deckkraft, Schrift und Ecken
    /// kommen vom Design. Build() liefert nur den Inhalt, das Öffnen und Schließen übernimmt der Aufrufer.
    /// </summary>
    internal sealed class FlyoutMenu
    {
        private static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");

        private readonly StackPanel _list = new() { Margin = new Thickness(4) };
        private readonly MenuLook _look;
        private readonly Action _close;
        private readonly Action? _afterClick;
        private readonly Brush _hover, _separator;

        /// <param name="close">Schließt das Menü, bevor die gewählte Aktion läuft.</param>
        /// <param name="afterClick">Läuft nach jeder gewählten Aktion.</param>
        public FlyoutMenu(MenuLook look, Action close, Action? afterClick = null)
        {
            _look = look;
            _close = close;
            _afterClick = afterClick;
            _hover = UiColor.Brush(look.Light ? "#14000000" : "#1AFFFFFF");
            _separator = UiColor.Brush(look.Light ? "#1F000000" : "#26FFFFFF");
        }

        public bool IsEmpty => _list.Children.Count == 0;

        /// <summary>Trennlinie nur zwischen Gruppen, nie am Anfang.</summary>
        public void Group()
        {
            if (!IsEmpty) _list.Children.Add(new Border { Height = 1, Background = _separator, Margin = new Thickness(8, 4, 8, 4) });
        }

        /// <summary>Eine Menüzeile: links Häkchen (aktiv) bzw. Symbol, daneben der Text.</summary>
        public void Row(string label, string? glyph, bool isChecked, bool enabled, Action onClick)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            string? icon = isChecked ? "\uE73E" : glyph; // CheckMark
            if (icon != null)
            {
                grid.Children.Add(new TextBlock
                {
                    Text = icon, FontFamily = IconFont, FontSize = 12, Foreground = _look.Fg,
                    VerticalAlignment = VerticalAlignment.Center,
                });
            }
            var text = new TextBlock { Text = label, FontSize = 13, Foreground = _look.Fg, VerticalAlignment = VerticalAlignment.Center };
            if (_look.Font != null) text.FontFamily = _look.Font;
            Grid.SetColumn(text, 1);
            grid.Children.Add(text);

            var row = new Border
            {
                Child = grid, Padding = new Thickness(10, 7, 16, 7), CornerRadius = new CornerRadius(Math.Min(_look.Radius, 4)),
                Background = Brushes.Transparent, Opacity = enabled ? 1.0 : 0.4,
                Cursor = enabled ? Cursors.Hand : Cursors.Arrow,
            };
            if (enabled)
            {
                row.MouseEnter += (_, _) => { row.Background = _hover; CloseSub(); };
                row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
                row.MouseLeftButtonUp += (_, e) =>
                {
                    e.Handled = true;
                    CloseSub();
                    _close();
                    onClick();
                    _afterClick?.Invoke();
                };
            }
            _list.Children.Add(row);
        }

        /// <summary>
        /// Zeile mit dem aktuellen Wert rechts (z. B. „Skip-Weite   10 s ›“): ein Klick schaltet zum nächsten Wert, das Menü bleibt
        /// offen, damit man weiterklicken kann.
        /// </summary>
        public void ValueRow(string label, string? glyph, Func<string> value, Action next)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            if (glyph != null)
            {
                grid.Children.Add(new TextBlock
                {
                    Text = glyph, FontFamily = IconFont, FontSize = 12, Foreground = _look.Fg, VerticalAlignment = VerticalAlignment.Center,
                });
            }
            var text = new TextBlock { Text = label, FontSize = 13, Foreground = _look.Fg, VerticalAlignment = VerticalAlignment.Center };
            var shown = new TextBlock
            {
                Text = value(), FontSize = 13, Foreground = _look.Fg, Opacity = 0.72, Margin = new Thickness(16, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            System.Windows.Documents.Typography.SetNumeralAlignment(shown, FontNumeralAlignment.Tabular);
            if (_look.Font != null) text.FontFamily = shown.FontFamily = _look.Font;
            var chevron = new TextBlock
            {
                Text = "", FontFamily = IconFont, FontSize = 10, Foreground = _look.Fg, Opacity = 0.72, // ChevronRight
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(text, 1);
            Grid.SetColumn(shown, 2);
            Grid.SetColumn(chevron, 3);
            grid.Children.Add(text);
            grid.Children.Add(shown);
            grid.Children.Add(chevron);

            var row = new Border
            {
                Child = grid, Padding = new Thickness(10, 7, 12, 7), CornerRadius = new CornerRadius(Math.Min(_look.Radius, 4)),
                Background = Brushes.Transparent, Cursor = Cursors.Hand,
                ToolTip = Loc.T("Klicken schaltet weiter", "Click for the next value"),
            };
            row.MouseEnter += (_, _) => { row.Background = _hover; CloseSub(); };
            row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
            row.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                next();
                shown.Text = value();
                _afterClick?.Invoke();
            };
            _list.Children.Add(row);
        }

        /// <summary>Schalter-Zeile (Häkchen = an): ein Klick schaltet um, das Menü bleibt offen (Tray-Menü).</summary>
        public void ToggleRow(string label, string glyph, Func<bool> isOn, Action toggle)
        {
            var mark = new TextBlock { FontFamily = IconFont, FontSize = 12, Foreground = _look.Fg, VerticalAlignment = VerticalAlignment.Center };
            void Show() => mark.Text = isOn() ? "\uE73E" : glyph; // CheckMark bzw. Symbol
            Show();
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.Children.Add(mark);
            var text = new TextBlock { Text = label, FontSize = 13, Foreground = _look.Fg, VerticalAlignment = VerticalAlignment.Center };
            if (_look.Font != null) text.FontFamily = _look.Font;
            Grid.SetColumn(text, 1);
            grid.Children.Add(text);
            var row = new Border
            {
                Child = grid, Padding = new Thickness(10, 7, 16, 7), CornerRadius = new CornerRadius(Math.Min(_look.Radius, 4)),
                Background = Brushes.Transparent, Cursor = Cursors.Hand,
            };
            row.MouseEnter += (_, _) => { row.Background = _hover; CloseSub(); };
            row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
            row.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                toggle();
                Show();
                _afterClick?.Invoke();
            };
            _list.Children.Add(row);
        }

        private Popup? _sub;

        /// <summary>Offenes Untermenü schließen (beim Überfahren einer anderen Zeile und wenn das Menü zugeht).</summary>
        public void CloseSub()
        {
            if (_sub != null) _sub.IsOpen = false;
            _sub = null;
        }

        /// <summary>
        /// Zeile mit Untermenü (Wert rechts, z. B. „5 von 6 ›“): Überfahren oder Klick öffnet daneben ein Menü im selben Stil,
        /// fill füllt es. Ändert sich dort etwas, wird der Wert neu angezeigt.
        /// </summary>
        public void SubmenuRow(string label, string? glyph, Func<string> value, Action<FlyoutMenu> fill)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            if (glyph != null)
                grid.Children.Add(new TextBlock { Text = glyph, FontFamily = IconFont, FontSize = 12, Foreground = _look.Fg, VerticalAlignment = VerticalAlignment.Center });
            var text = new TextBlock { Text = label, FontSize = 13, Foreground = _look.Fg, VerticalAlignment = VerticalAlignment.Center };
            var shown = new TextBlock { Text = value(), FontSize = 13, Foreground = _look.Fg, Opacity = 0.72, Margin = new Thickness(16, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
            if (_look.Font != null) text.FontFamily = shown.FontFamily = _look.Font;
            var chevron = new TextBlock { Text = "\uE76C", FontFamily = IconFont, FontSize = 10, Foreground = _look.Fg, Opacity = 0.72, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(text, 1);
            Grid.SetColumn(shown, 2);
            Grid.SetColumn(chevron, 3);
            grid.Children.Add(text);
            grid.Children.Add(shown);
            grid.Children.Add(chevron);
            var row = new Border
            {
                Child = grid, Padding = new Thickness(10, 7, 12, 7), CornerRadius = new CornerRadius(Math.Min(_look.Radius, 4)),
                Background = Brushes.Transparent, Cursor = Cursors.Hand,
            };
            void Open()
            {
                if (_sub?.IsOpen == true && _sub.PlacementTarget == row) return;
                CloseSub();
                var menu = new FlyoutMenu(_look, _close, () => { shown.Text = value(); _afterClick?.Invoke(); });
                fill(menu);
                _sub = new System.Windows.Controls.Primitives.Popup
                {
                    PlacementTarget = row, Placement = System.Windows.Controls.Primitives.PlacementMode.Right, HorizontalOffset = 4, VerticalOffset = -12,
                    AllowsTransparency = true, StaysOpen = true, Child = menu.Build(),
                };
                _sub.IsOpen = true;
            }
            row.MouseEnter += (_, _) => { row.Background = _hover; Open(); };
            row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
            row.MouseLeftButtonUp += (_, e) => { e.Handled = true; Open(); };
            _list.Children.Add(row);
        }

        public Border Build()
        {
            _list.Opacity = _look.ContentOpacity;
            return new Border
            {
                MinWidth = 210, CornerRadius = new CornerRadius(_look.Radius), Margin = new Thickness(8), // Rand = Platz für den Schatten
                Background = _look.Background,
                BorderBrush = _look.Edge, BorderThickness = new Thickness(1),
                Effect = new DropShadowEffect { BlurRadius = 16, ShadowDepth = 2, Direction = 270, Opacity = 0.35 },
                Child = _list,
            };
        }
    }
}
