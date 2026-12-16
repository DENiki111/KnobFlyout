using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using static KnobFlyout.Loc;
using static KnobFlyout.Settings.UiHelpers;

namespace KnobFlyout.Settings
{
    /// <summary>
    /// „Tour durch die Einstellungen“ (wählbar am Ende der Einführung): führt durch das echte Fenster, hebt je Schritt eine
    /// Einstellung hervor und erklärt sie in einer Sprechblase mit Zurück, Weiter und Beenden. Ändert nichts an den Einstellungen.
    /// </summary>
    public sealed partial class SettingsWindow
    {
        /// <summary>Rückgabe der Einführung, wenn dort „Tour durch die Einstellungen“ gewählt wurde.</summary>
        internal const string TourPage = "__tour";

        private sealed record TourStep(string Page, string Target, Func<string> Title, Func<string> Text);

        private List<TourStep>? _tour;
        private int _tourIndex;
        private Canvas? _tourLayer;             // Ebene über dem ganzen Fenster für die Sprechblase
        private FrameworkElement? _tourBubble;  // Sprechblase des offenen Schritts
        private TourHighlight? _tourHighlight;
        private Button? _saveButton;
        private EventHandler? _tourSettle;      // wartet, bis die Karte still steht
        private FrameworkElement? _tourTarget;  // Karte des offenen Schritts
        private FrameworkElement? _tourCard;    // Karte des Schritts schon während die Seite noch hereingleitet (Klicks darauf beenden die Tour nicht)
        private bool _tourAbove;                // Blase über der Karte (Speichern-Knopf)

        private List<TourStep> TourSteps() => new()
        {
            new("general", "Mit Windows starten|Start with Windows", () => T("Mit Windows starten", "Start with Windows"),
                () => T("KnobFlyout läuft dann im Hintergrund, sobald Windows startet.", "KnobFlyout then runs in the background as soon as Windows starts.")),
            new("volume", "Schrittweite|Step size", () => T("Schrittweite", "Step size"),
                () => T("Wie viel ein Klick am Knopf ändert.", "How much one notch of the knob changes.")),
            new("profiles", "Profil wechseln|Switch profile", () => T("Profil wechseln", "Switch profile"),
                () => T("Kurz drücken: nächstes Profil. Halten: nächste gespeicherte Position.", "Tap: next profile. Hold: next saved position.")),
            new("profiles", "Profile bearbeiten|Edit profiles", () => T("Profile", "Profiles"),
                () => T("Name, Logo, Farbe und Reihenfolge deiner Profile.", "Name, logo, color and order of your profiles.")),
            new("profiles", "Automatisch einsortieren|Sort automatically", () => T("Automatisch einsortieren", "Sort automatically"),
                () => T("Neue Apps landen von selbst im passenden Profil.", "New apps go to the right profile by themselves.")),
            new("profiles", "Ignorierte Apps|Ignored apps", () => T("Ignorierte Apps", "Ignored apps"),
                () => T("Diese Apps regelt der Knopf nie.", "The knob never controls these apps.")),
            new("osd", "Design anpassen|Customize the design", () => T("Design anpassen", "Customize the design"),
                () => T("Aufbau, Farben und Deckkraft des OSD, gespeichert als eigenes Design.", "Layout, colors and opacity of the OSD, saved as your own design.")),
            new("media", "Dauerhaft anzeigen|Keep on screen", () => T("Dauerhaft anzeigen", "Keep on screen"),
                () => T("Das Flyout bleibt stehen, solange z. B. Spotify spielt.", "The flyout stays while e.g. Spotify is playing.")),
            new("position", "OSD und Media-Flyout|OSD and media flyout", () => T("Platz auf dem Bildschirm", "Place on screen"),
                () => _cfg.OsdLayout == "combined"
                    ? T("Klick auf einen Platz setzt OSD und Flyout zusammen dorthin.", "Click a place to put the OSD and flyout there together.")
                    : T("Linksklick setzt das Flyout (gelb), Rechtsklick das OSD (blau).", "Left click sets the flyout (yellow), right click the OSD (blue).")),
            new("position", "Gespeicherte Positionen|Saved positions", () => T("Gespeicherte Positionen", "Saved positions"),
                () => T("Mehrere Plätze speichern und mit dem Profil-Hotkey (halten) wechseln.", "Save several places and switch by holding the profile key.")),
            new("design", "Beide Farben anpassen|Customize the colors of both", () => T("Beide Farben anpassen", "Customize the colors of both"),
                () => T("Farben von OSD und Flyout zusammen oder getrennt.", "Colors of the OSD and flyout, together or separately.")),
            new("hotkeys", "Skip vor|Skip forward", () => T("Hotkeys", "Shortcuts"),
                () => T("Alle Hotkeys an einem Ort, z. B. zum Skippen.", "All keys in one place, e.g. for skipping.")),
            new("spotify", "Über die Spotify-API steuern|Control via the Spotify API", () => "Spotify",
                () => T("Regelt die Lautstärke direkt in Spotify statt über Windows. Darunter steht, wie du es einmal verbindest.",
                    "Controls the volume right in Spotify instead of through Windows. Below it shows how to connect it once.")),
            new("youtube", "Lautstärke im Video-Player regeln|Control volume in the video player", () => "Browser-Addon",
                () => T("Mit dem Browser-Addon regelt der Knopf den Video-Player selbst, jede Webseite einzeln abschaltbar. Einrichten steht darunter.",
                    "With the browser add-on the knob controls the video player itself, each website can be switched off. Setup is shown below.")),
            new("", "#save", () => T("Speichern", "Save"),
                () => T("Änderungen gelten erst mit „Speichern“. ↶ daneben nimmt sie zurück.", "Changes apply with “Save”. ↶ next to it discards them.")),
        };

        /// <summary>Tour starten (Fenster muss sichtbar sein).</summary>
        public void StartTour()
        {
            EndTour();
            _tour = TourSteps();
            _tourIndex = 0;
            // Sprechblase liegt im Fenster selbst (kein Popup): ein Popup ist ein eigenes Fenster, das beim Öffnen kurz an der
            // alten Stelle steht und beim Scrollen nicht mitläuft. So greifen auch die Theme-Stile der Knöpfe.
            if (Content is Grid root)
            {
                _tourLayer = new Canvas();
                Grid.SetColumnSpan(_tourLayer, Math.Max(1, root.ColumnDefinitions.Count));
                Grid.SetRowSpan(_tourLayer, Math.Max(1, root.RowDefinitions.Count));
                Panel.SetZIndex(_tourLayer, 1000);
                root.Children.Add(_tourLayer);
            }
            PreviewKeyDown += TourKeyDown;
            PreviewMouseDown += TourMouseDown;
            LayoutUpdated += TourFollow;
            if (_pageScroll != null) _pageScroll.ScrollChanged += TourFollow;
            ShowTourStep();
        }

        /// <summary>
        /// Klick woanders beendet die Tour (wie eine Hinweisblase). Erlaubt: die Sprechblase selbst und die gerade erklärte Karte
        /// (die darf man ausprobieren). Der Klick wirkt danach ganz normal (z. B. Seite wechseln).
        /// </summary>
        private void TourMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (_tour == null || e.OriginalSource is not DependencyObject hit) return;
            if (IsInside(hit, _tourLayer) || IsInside(hit, _tourTarget ?? _tourCard)) return;
            EndTour();
        }

        private static bool IsInside(DependencyObject? d, DependencyObject? root)
        {
            if (root == null) return false;
            while (d != null)
            {
                if (ReferenceEquals(d, root)) return true;
                d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            }
            return false;
        }

        private void TourKeyDown(object sender, KeyEventArgs e)
        {
            if (_tour == null || e.Key != Key.Escape) return;
            e.Handled = true;
            EndTour();
        }

        /// <summary>
        /// Blase bleibt an der Karte, wenn die Seite scrollt, das Fenster die Größe ändert oder sich darüber etwas verschiebt.
        /// Ist die Karte aus dem sichtbaren Bereich gescrollt, verschwindet die Blase, bis sie wieder zu sehen ist.
        /// </summary>
        private void TourFollow(object? sender, EventArgs e)
        {
            if (_tourBubble == null || _tourTarget == null || _tourSettle != null || PresentationSource.FromVisual(_tourTarget) == null) return;
            var vis = TourTargetVisible(_tourTarget) ? Visibility.Visible : Visibility.Collapsed;
            if (_tourBubble.Visibility != vis) _tourBubble.Visibility = vis;
            if (vis == Visibility.Visible) PositionTourBubble();
        }

        /// <summary>Karte im sichtbaren Teil der Seite (Speichern-Knopf und Karten außerhalb der Seite gelten immer als sichtbar).</summary>
        private bool TourTargetVisible(FrameworkElement target)
        {
            if (_pageScroll == null || !_pageScroll.IsAncestorOf(target)) return true;
            var r = target.TransformToAncestor(_pageScroll).TransformBounds(new Rect(target.RenderSize));
            return r.Bottom > 8 && r.Top < _pageScroll.ViewportHeight - 8;
        }

        /// <summary>
        /// Blase unter die Karte (Speichern-Knopf: darüber, rechtsbündig), immer ganz im Fenster: unten kein Platz → über der Karte.
        /// Setzt die Lage nur, wenn sie sich geändert hat (sonst liefe jedes Layout erneut hierher).
        /// </summary>
        private void PositionTourBubble()
        {
            if (_tourBubble == null || _tourLayer == null || _tourTarget == null) return;
            Rect r;
            try { r = _tourTarget.TransformToVisual(_tourLayer).TransformBounds(new Rect(_tourTarget.RenderSize)); }
            catch (InvalidOperationException) { return; }
            _tourBubble.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double w = _tourBubble.DesiredSize.Width, h = _tourBubble.DesiredSize.Height;
            double W = _tourLayer.ActualWidth, H = _tourLayer.ActualHeight;
            const double Gap = 10, Edge = 8;
            double x = _tourAbove ? r.Right - w : r.Left;
            double y = _tourAbove ? r.Top - Gap - h : r.Bottom + Gap;
            if (!_tourAbove && y + h > H - Edge && r.Top - Gap - h >= Edge) y = r.Top - Gap - h;
            x = Math.Max(Edge, Math.Min(x, W - w - Edge));
            y = Math.Max(Edge, Math.Min(y, H - h - Edge));
            if (!(Math.Abs(Canvas.GetLeft(_tourBubble) - x) < 0.5)) Canvas.SetLeft(_tourBubble, x);
            if (!(Math.Abs(Canvas.GetTop(_tourBubble) - y) < 0.5)) Canvas.SetTop(_tourBubble, y);
        }

        /// <summary>Blase und Rahmen sofort weg (beim Schrittwechsel, damit nichts kurz an der alten Stelle steht).</summary>
        private void HideTourBubble()
        {
            StopTourSettle();
            _tourLayer?.Children.Clear();
            _tourBubble = null;
            _tourTarget = null;
            RemoveTourHighlight();
        }

        private void StopTourSettle()
        {
            if (_tourSettle == null) return;
            CompositionTarget.Rendering -= _tourSettle;
            _tourSettle = null;
        }

        /// <summary>
        /// Erst ausrichten, wenn die Karte still steht: Eine neue Seite gleitet herein, BringIntoView scrollt – Rahmen und Blase
        /// würden sonst an der Stelle vom Anfang der Bewegung hängen bleiben.
        /// </summary>
        private void WhenTourTargetSettled(FrameworkElement target, Action place)
        {
            StopTourSettle();
            Point? last = null;
            int still = 0;
            var started = DateTime.UtcNow;
            _tourSettle = (_, _) =>
            {
                if (_tour == null || PresentationSource.FromVisual(target) == null) { StopTourSettle(); return; }
                Point p;
                try { p = target.TranslatePoint(new Point(), this); }
                catch (InvalidOperationException) { StopTourSettle(); return; }
                still = last is { } l && (p - l).Length < 0.01 ? still + 1 : 0;
                last = p;
                if (still < 2 && (DateTime.UtcNow - started).TotalMilliseconds < 800) return;
                StopTourSettle();
                place();
            };
            CompositionTarget.Rendering += _tourSettle;
        }

        private void EndTour()
        {
            HideTourBubble();
            if (_tourLayer?.Parent is Panel p) p.Children.Remove(_tourLayer);
            _tourLayer = null;
            if (_tour == null) return;
            _tour = null;
            _tourCard = null;
            PreviewKeyDown -= TourKeyDown;
            PreviewMouseDown -= TourMouseDown;
            LayoutUpdated -= TourFollow;
            if (_pageScroll != null) _pageScroll.ScrollChanged -= TourFollow;
        }

        private void RemoveTourHighlight()
        {
            if (_tourHighlight == null) return;
            AdornerLayer.GetAdornerLayer(_tourHighlight.AdornedElement)?.Remove(_tourHighlight);
            _tourHighlight = null;
        }

        /// <summary>Karte auf der aktuellen Seite, deren Titel einer der Texte ist (Deutsch|Englisch).</summary>
        private FrameworkElement? FindTourTarget(string target)
        {
            if (target == "#save") return _saveButton;
            if (_pageScroll?.Content is not Panel page) return null;
            var names = target.Split('|');
            foreach (var (child, tabs, tab) in PageTabs.Items(page))
                if (child is FrameworkElement card && (LogicalTexts(card).Any(names.Contains) || Descendants(card).OfType<TextBlock>().Any(t => names.Contains(t.Text))))
                {
                    if (tabs != null && tabs.Selected != tab) { tabs.Select(tab, animate: false); UpdateLayout(); } // Karte steht in einem anderen Reiter
                    return card;
                }
            return null;
        }

        /// <summary>Texte über den logischen Baum (auch in Reitern, die noch nie angezeigt wurden).</summary>
        private static IEnumerable<string> LogicalTexts(DependencyObject root)
        {
            if (root is TextBlock tb) yield return tb.Text;
            foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
                foreach (var t in LogicalTexts(child)) yield return t;
        }

        private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
        {
            int n = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < n; i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                yield return child;
                foreach (var d in Descendants(child)) yield return d;
            }
        }

        private void ShowTourStep()
        {
            if (_tour == null) return;
            HideTourBubble();
            var step = _tour[_tourIndex];
            if (step.Page.Length > 0 && !IsPageShown(step.Page))
            {
                if (_tourIndex < _tour.Count - 1) { _tourIndex++; ShowTourStep(); }
                else EndTour();
                return;
            }
            if (step.Page.Length > 0 && _currentPage != step.Page)
            {
                SelectPage(step.Page);
                if (_currentPage != step.Page) // Seite nicht verlassen (z. B. ungespeichertes Design): Tour endet
                {
                    EndTour();
                    return;
                }
            }
            UpdateLayout();
            var target = FindTourTarget(step.Target);
            if (target == null)
            {
                // Karte gibt es hier nicht (z. B. andere Anordnung): Schritt überspringen
                if (_tourIndex < _tour.Count - 1) { _tourIndex++; ShowTourStep(); }
                else EndTour();
                return;
            }
            _tourCard = target;
            target.BringIntoView();
            WhenTourTargetSettled(target, () => PlaceTourBubble(target, step));
        }

        private void PlaceTourBubble(FrameworkElement target, TourStep step)
        {
            if (_tour == null) return;
            RemoveTourHighlight();
            if (AdornerLayer.GetAdornerLayer(target) is { } layer)
            {
                _tourHighlight = new TourHighlight(target);
                layer.Add(_tourHighlight);
            }

            var count = new TextBlock { Text = $"{_tourIndex + 1} / {_tour.Count}", FontSize = 12, Foreground = SubFg, VerticalAlignment = VerticalAlignment.Center };
            var close = FlatIconButton("", T("Tour beenden", "End tour"), EndTour); // Cancel
            close.Width = close.Height = 26;
            close.FontSize = 10;
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            DockPanel.SetDock(close, Dock.Right);
            head.Children.Add(close);
            head.Children.Add(count);

            var panel = new StackPanel();
            panel.Children.Add(head);
            panel.Children.Add(new TextBlock { Text = step.Title(), FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Fg, TextWrapping = TextWrapping.Wrap });
            panel.Children.Add(new TextBlock { Text = step.Text(), FontSize = 13, Foreground = SubFg, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 12) });

            bool last = _tourIndex == _tour.Count - 1;
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            if (_tourIndex > 0)
            {
                var back = Btn(T("Zurück", "Back"), 80);
                back.Margin = new Thickness(0, 0, 8, 0);
                back.Click += (_, _) =>
                {
                    _tourIndex--;
                    ShowTourStep();
                };
                buttons.Children.Add(back);
            }
            var next = AccentBtn(last ? T("Fertig", "Done") : T("Weiter", "Next"), 80);
            next.Margin = new Thickness(0);
            next.Click += (_, _) =>
            {
                if (last) EndTour();
                else
                {
                    _tourIndex++;
                    ShowTourStep();
                }
            };
            buttons.Children.Add(next);
            panel.Children.Add(buttons);

            var card = new Border
            {
                Width = 300, Background = CardBg, BorderBrush = Accent, BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(10),
                Padding = new Thickness(16, 10, 12, 14), Child = panel,
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 3, Opacity = 0.35 },
            };

            _tourLayer?.Children.Clear();
            _tourBubble = card;
            _tourTarget = target;
            _tourAbove = step.Target == "#save"; // Speichern-Knopf unten rechts: Blase darüber, rechtsbündig
            _tourLayer?.Children.Add(card);
            PositionTourBubble();
            if (Motion.Enabled) // weich einblenden, die Stelle steht schon fest
                card.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)));
            next.Focus();
        }

        /// <summary>Rahmen in Akzentfarbe um die erklärte Einstellung.</summary>
        private sealed class TourHighlight : Adorner
        {
            public TourHighlight(UIElement adorned) : base(adorned)
            {
                IsHitTestVisible = false;
                // Karte wird größer (z. B. aufgeklappt): Rahmen mitziehen
                if (adorned is FrameworkElement fe) fe.SizeChanged += (_, _) => InvalidateVisual();
            }

            protected override void OnRender(DrawingContext dc)
            {
                var size = ((FrameworkElement)AdornedElement).RenderSize;
                var pen = new Pen(Accent, 2.5);
                dc.DrawRoundedRectangle(null, pen, new Rect(-3, -3, size.Width + 6, size.Height + 6), 10, 10);
            }
        }
    }
}
