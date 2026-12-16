using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using KnobFlyout.Audio;
using KnobFlyout.Config;

namespace KnobFlyout.Osd
{
    /// <summary>
    /// „Nur eine App steuern“ (TargetAppTracker): Regelt der Knopf mehrere Apps, zeigt die Lautstärke-Karte die Auswahl.
    /// Klick bzw. Mausrad: kleines Schild „1/2“ hinter dem App-Namen, Klick/Mausrad wechselt die App. Pills: eine Zeile mit
    /// allen Apps unter dem Inhalt des Designs (Karte wird dafür höher), Klick auf eine wählt sie. Gilt in allen Designs.
    /// </summary>
    internal sealed partial class OsdCard
    {
        private const double PillRowExtra = 28; // zusätzliche Höhe der Karte für die Pills
        private const double PillHeight = 22;

        private TargetSelection? _target;
        private StackPanel? _pillRow;

        /// <summary>Karte mit Auswahl der Ziel-App: empfängt Maus-Ereignisse und bleibt, solange die Maus darauf ist.</summary>
        public bool SelectsTarget => _target != null;

        /// <summary>Klick (+1) bzw. Mausrad (+1 runter, −1 hoch) auf der Karte: andere App als Ziel.</summary>
        public event Action<int>? TargetCycleRequested;

        /// <summary>Pill einer App angeklickt.</summary>
        public event Action<string>? TargetPickRequested;

        /// <summary>Beispiel-Auswahl für die Vorschau in „Design anpassen“, solange „Nur eine App steuern“ an ist.</summary>
        public static TargetSelection? SampleTarget(AppConfig cfg) =>
            cfg.TargetApp && !cfg.LiteMode ? new TargetSelection(new[] { "spotify.exe", "firefox.exe" }, 0, cfg.TargetAppOsd) : null;

        /// <summary>Neue Auswahl (gleiche Art); Schild bzw. Pills folgen sofort.</summary>
        public void SetTarget(TargetSelection target)
        {
            _target = target;
            if (_pillRow != null) RenderPills();
            ApplyTargetTag();
        }

        private static string AppLabel(string app)
        {
            string clean = app.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? app[..^4] : app;
            return clean.Length > 16 ? clean[..15] + "…" : clean;
        }

        private FontFamily TargetFont => _spec?.Font ?? UiFont;

        /// <summary>Ecken je Design: Kapsel bei den runden Designs, eckig beim Gaming-HUD, leicht gerundet sonst.</summary>
        private double TargetRadius(double height) =>
            IsHud ? 0 : IsHardware ? 3 : IsMaterial ? 8 : _spec != null ? height / 2 : 4; // Island, macOS, Drehknopf: Kapsel

        /// <summary>Schrift auf der Akzentfläche: schwarz oder weiß, je nachdem, was besser lesbar ist.</summary>
        private static Brush OnAccent(SolidColorBrush accent)
        {
            var c = accent.Color;
            double Lin(byte v)
            {
                double x = v / 255.0;
                return x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4);
            }
            double l = 0.2126 * Lin(c.R) + 0.7152 * Lin(c.G) + 0.0722 * Lin(c.B);
            return (l + 0.05) / 0.05 >= 1.05 / (l + 0.05) ? Brushes.Black : Brushes.White;
        }

        /// <summary>Klick/Mausrad: Schild „n/N“ hinter dem App-Namen (nach jeder Aktualisierung neu, die Designs setzen den Namen als Text).</summary>
        private void ApplyTargetTag()
        {
            if (_lapp == null || _target == null || _target.Mode == "pills") return;
            string text = _lapp.Text;
            if (text.Length > 14) text = text[..13].TrimEnd() + "…"; // Schild soll sichtbar bleiben
            var tag = new Border
            {
                Background = _trackBrush,
                CornerRadius = new CornerRadius(TargetRadius(14)),
                Padding = new Thickness(5, 0, 5, 1),
                Margin = new Thickness(6, 0, 0, 0),
                Child = new TextBlock
                {
                    Text = $"{_target.Index + 1}/{_target.Apps.Count}",
                    FontFamily = _lapp.FontFamily,
                    FontSize = Math.Max(9, Math.Round(_lapp.FontSize * 0.8)),
                    FontWeight = FontWeights.SemiBold,
                    Foreground = _fg,
                },
            };
            Typography.SetNumeralAlignment(tag.Child, FontNumeralAlignment.Tabular);
            _lapp.Inlines.Clear();
            _lapp.Inlines.Add(new Run(text));
            _lapp.Inlines.Add(new InlineUIContainer(tag) { BaselineAlignment = BaselineAlignment.Center });
        }

        /// <summary>Pills: Zeile unter dem Inhalt, so breit wie der Innenraum des Designs.</summary>
        private void BuildTargetPills()
        {
            var (padLeft, padRight) = CustomPad();
            _pillRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Width = _w - 2 - padLeft - padRight,
                Height = PillHeight,
                ClipToBounds = true,
            };
            Place(_pillRow, padLeft, _h - 6);
            RenderPills();
        }

        private void RenderPills()
        {
            if (_pillRow == null || _target == null) return;
            _pillRow.Children.Clear();
            for (int i = 0; i < _target.Apps.Count; i++)
            {
                string app = _target.Apps[i];
                bool on = i == _target.Index;
                string label = AppLabel(_target.Labels is { } labels && i < labels.Count ? labels[i] : app); // Video-Tab: Titel
                if (IsHud || IsHardware) label = HudParts.Caps(label);
                var pill = new Border
                {
                    Height = PillHeight,
                    CornerRadius = new CornerRadius(TargetRadius(PillHeight)),
                    Padding = new Thickness(10, 0, 10, 0),
                    Margin = new Thickness(i == 0 ? 0 : 6, 0, 0, 0),
                    Background = on ? _accent : _trackBrush,
                    Cursor = System.Windows.Input.Cursors.Hand,
                    Child = new TextBlock
                    {
                        Text = label,
                        FontFamily = TargetFont,
                        FontSize = 12,
                        FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal,
                        Foreground = on ? OnAccent(_accent) : _fg,
                        VerticalAlignment = VerticalAlignment.Center,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                    },
                };
                // Schon beim Drücken als erledigt markieren: sonst startet die Karte ein Ziehen (DragMove) und schluckt den Klick
                pill.MouseLeftButtonDown += (_, e) =>
                {
                    e.Handled = true;
                    TargetPickRequested?.Invoke(app);
                };
                _pillRow.Children.Add(pill);
            }
        }
    }
}
