using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using static KnobFlyout.Settings.UiHelpers;

namespace KnobFlyout.Settings
{
    /// <summary>
    /// Reiter einer langen Einstellungsseite: oben die Namen mit Unterstrich, darunter nur der Inhalt des gewählten Reiters.
    /// Die Seite setzt beim Aufbau eine <see cref="Mark"/> an den Anfang jedes Reiters, <see cref="Apply"/> verteilt danach alles.
    /// Alle Inhalte bleiben im Baum (ausgeblendet), so finden Suche und Tour über <see cref="Items"/> Karten auch in anderen Reitern
    /// und schalten dorthin um.
    /// </summary>
    internal sealed class PageTabs : StackPanel
    {
        /// <summary>Anfang eines Reiters in der Seite (unsichtbar, <see cref="Apply"/> ersetzt sie).</summary>
        internal sealed class Mark : FrameworkElement
        {
            public string Title { get; }
            public Mark(string title) { Title = title; Visibility = Visibility.Collapsed; }
        }

        public IReadOnlyList<string> Titles => _titles;
        public IReadOnlyList<StackPanel> Bodies => _bodies;
        public int Selected { get; private set; } = -1;

        /// <summary>Anderer Reiter gewählt (per Klick, Taste oder <see cref="Select"/>).</summary>
        public event Action<int>? SelectedChanged;

        private readonly List<string> _titles = new();
        private readonly List<StackPanel> _bodies = new();
        private readonly List<Border> _heads = new();
        private readonly List<Border> _lines = new();

        /// <summary>
        /// Marken der Seite in Reiter umwandeln; ohne Marke bleibt die Seite, wie sie ist. Reiter ohne sichtbare Karte (z. B. im
        /// Lite-Modus) sind ausgeblendet und erscheinen, sobald eine ihrer Karten sichtbar wird; ist nur einer zu sehen, gibt es keine
        /// Reiterleiste (beim Aufbau: gar keine Reiter). Ein einzelner oder gleichnamiger Abschnittstitel am Anfang eines Reiters
        /// entfällt, er stünde doppelt zum Namen des Reiters. selected = Name des zuletzt gewählten Reiters (null = der erste).
        /// </summary>
        public static PageTabs? Apply(StackPanel page, string? selected)
        {
            var children = page.Children.Cast<UIElement>().ToList();
            int first = children.FindIndex(c => c is Mark);
            if (first < 0) return null;
            var tabs = new List<(string Title, List<UIElement> Items)>();
            foreach (var c in children.Skip(first))
            {
                if (c is Mark m) tabs.Add((m.Title, new List<UIElement>()));
                else tabs[^1].Items.Add(c);
            }
            page.Children.RemoveRange(first, children.Count - first);
            if (tabs.Count(t => HasVisible(t.Items)) <= 1)
            {
                foreach (var c in tabs.SelectMany(t => t.Items)) page.Children.Add(c); // ausgeblendete Karten bleiben auf der Seite
                return null;
            }
            foreach (var (title, items) in tabs)
            {
                if (items.Count == 0 || !IsSectionTitle(items[0])) continue;
                if (items.Count(IsSectionTitle) == 1 || ((TextBlock)items[0]).Text == title) items.RemoveAt(0);
                else if (items[0] is FrameworkElement head) head.Margin = new Thickness(head.Margin.Left, 2, head.Margin.Right, head.Margin.Bottom);
            }
            var pt = new PageTabs(tabs, selected);
            page.Children.Add(pt);
            return pt;
        }

        /// <summary>Zwischenüberschrift (<see cref="UiHelpers.SectionTitle"/>): Schrift 13, halbfett.</summary>
        public static bool IsSectionTitle(object e) => e is TextBlock { FontSize: 13 } t && t.FontWeight == FontWeights.SemiBold;

        /// <summary>Mindestens eine sichtbare Karte (Abschnittstitel zählen nicht).</summary>
        private static bool HasVisible(IEnumerable<UIElement> items) => items.Any(c => !IsSectionTitle(c) && c.Visibility == Visibility.Visible);

        /// <summary>Reiter, der gerade Karten zeigt (sein Name steht in der Leiste).</summary>
        public bool IsTabShown(int index) => index >= 0 && index < _heads.Count && _heads[index].Visibility == Visibility.Visible;

        /// <summary>
        /// Oberste Elemente der Seite, die Inhalte der Reiter einzeln (mit Reiter-Nummer, sonst −1).
        /// </summary>
        public static IEnumerable<(UIElement Item, PageTabs? Tabs, int Tab)> Items(Panel page)
        {
            foreach (UIElement child in page.Children)
            {
                if (child is PageTabs pt)
                {
                    for (int i = 0; i < pt._bodies.Count; i++)
                        foreach (UIElement item in pt._bodies[i].Children) yield return (item, pt, i);
                }
                else yield return (child, null, -1);
            }
        }

        private readonly WrapPanel _strip;

        private PageTabs(List<(string Title, List<UIElement> Items)> tabs, string? selected)
        {
            Margin = new Thickness(0, 6, 0, 0);
            var strip = _strip = new WrapPanel { Margin = new Thickness(-12, 0, 0, 10) }; // Schrift bündig mit dem Seitentitel
            var host = new Grid();
            for (int i = 0; i < tabs.Count; i++)
            {
                int index = i;
                var (title, items) = tabs[i];
                var label = new TextBlock { Text = title, FontSize = 14, Foreground = Fg };
                var line = new Border
                {
                    Height = 2, CornerRadius = new CornerRadius(1), Background = Accent, VerticalAlignment = VerticalAlignment.Bottom,
                    Visibility = Visibility.Hidden, RenderTransformOrigin = new Point(0, 0.5),
                };
                var grid = new Grid();
                grid.Children.Add(new Border { Padding = new Thickness(12, 6, 12, 8), Child = label });
                grid.Children.Add(line);
                var head = new Border
                {
                    Child = grid, Background = Brushes.Transparent, CornerRadius = new CornerRadius(4), Margin = new Thickness(0, 0, 6, 0),
                    Cursor = Cursors.Hand, Focusable = true,
                };
                AutomationProperties.SetName(head, title);
                head.MouseEnter += (_, _) => Motion.Fade(head, HoverBg);
                head.MouseLeave += (_, _) => Motion.Fade(head, Brushes.Transparent);
                head.MouseLeftButtonUp += (_, _) => Select(index);
                head.KeyDown += (_, e) =>
                {
                    int step = e.Key switch { Key.Left => -1, Key.Right => 1, _ => 0 };
                    if (step == 0 && e.Key is not (Key.Enter or Key.Space)) return;
                    int to = index;
                    if (step != 0)
                        do to += step; while (to >= 0 && to < _heads.Count && !IsTabShown(to)); // ausgeblendete Reiter überspringen
                    if (to < 0 || to >= _heads.Count) return;
                    e.Handled = true;
                    Select(to);
                    _heads[to].Focus();
                };
                strip.Children.Add(head);

                var body = new StackPanel { Visibility = Visibility.Collapsed };
                foreach (var item in items) body.Children.Add(item);
                host.Children.Add(body);

                _titles.Add(title);
                _heads.Add(head);
                _lines.Add(line);
                _bodies.Add(body);
            }
            Children.Add(strip);
            Children.Add(host);
            RefreshHeads(select: false);
            int wanted = selected == null ? -1 : _titles.IndexOf(selected);
            Select(IsTabShown(wanted) ? wanted : FirstShown(), animate: false);
            // Karten werden später ein- oder ausgeblendet (z. B. abhängig von einer Einstellung): Reiter nachführen
            LayoutUpdated += (_, _) => RefreshHeads(select: true);
        }

        private int FirstShown()
        {
            for (int i = 0; i < _heads.Count; i++) if (IsTabShown(i)) return i;
            return 0;
        }

        /// <summary>Reiter ohne sichtbare Karte ausblenden, Leiste nur bei mindestens zwei; select: ist der gewählte leer, den ersten zeigen.</summary>
        private void RefreshHeads(bool select)
        {
            int shown = 0;
            for (int i = 0; i < _bodies.Count; i++)
            {
                bool has = HasVisible(_bodies[i].Children.Cast<UIElement>());
                var vis = has ? Visibility.Visible : Visibility.Collapsed;
                if (_heads[i].Visibility != vis) _heads[i].Visibility = vis;
                if (has) shown++;
            }
            var stripVis = shown >= 2 ? Visibility.Visible : Visibility.Collapsed;
            if (_strip.Visibility != stripVis) _strip.Visibility = stripVis;
            if (select && Selected >= 0 && !IsTabShown(Selected) && shown > 0) Select(FirstShown(), animate: false);
        }

        /// <summary>Reiter zeigen: Unterstrich gleitet hinüber, Inhalt gleitet herein (mit Animationen aus: sofort).</summary>
        public void Select(int index, bool animate = true)
        {
            if (index == Selected || index < 0 || index >= _bodies.Count) return;
            int old = Selected;
            Selected = index;
            for (int i = 0; i < _bodies.Count; i++)
            {
                _bodies[i].Visibility = i == index ? Visibility.Visible : Visibility.Collapsed;
                _lines[i].Visibility = i == index ? Visibility.Visible : Visibility.Hidden;
                AutomationProperties.SetItemStatus(_heads[i], i == index ? "selected" : "");
            }
            if (animate && old >= 0)
            {
                Motion.SlideAcross(_lines[index], _lines[old], this);
                Motion.PageIn(_bodies[index]);
            }
            SelectedChanged?.Invoke(index);
        }
    }
}
