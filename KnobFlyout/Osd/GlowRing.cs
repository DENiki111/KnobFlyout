using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using KnobFlyout.Config;

namespace KnobFlyout.Osd
{
    /// <summary>
    /// Leuchtender Rand, der um eine Karte läuft (wie bei Gemini): ein heller Lichtstreifen umrundet den Umriss, die Farben
    /// fließen mit, der ganze Rand glimmt leicht und blendet am Ende aus. Rückmeldung der eigenen Hotkeys (HotkeyFeedback).
    /// Liegt als Adorner über der Karte, verändert sie also nicht; ein neuer Ring ersetzt einen noch laufenden.
    /// </summary>
    internal sealed class GlowRing : Adorner
    {
        private const double Core = 3.2;   // Dicke des Lichtstreifens
        private const double Haze = 10;    // Dicke des Leuchtens darunter
        private const double Laps = 1.5;   // Umrundungen während der Dauer
        private const double Share = 0.36; // Anteil des Umrisses, den der Streifen bedeckt

        private readonly Grid _host = new() { IsHitTestVisible = false };

        private GlowRing(UIElement adorned) : base(adorned)
        {
            IsHitTestVisible = false;
            AddVisualChild(_host);
        }

        protected override int VisualChildrenCount => 1;
        protected override Visual GetVisualChild(int index) => _host;

        protected override Size MeasureOverride(Size constraint)
        {
            _host.Measure(AdornedElement.RenderSize);
            return AdornedElement.RenderSize;
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            _host.Arrange(new Rect(finalSize));
            return finalSize;
        }

        /// <summary>Farben des Rands (Verlauf, letzte = erste, damit er nahtlos rotiert). off = die Aktion hat etwas ausgeschaltet.</summary>
        public static Color[] ColorsFor(HotkeyFeedback fb, Color? cover, bool off = false)
        {
            static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);
            static Color[] Around(Color c) => new[] { c, Mix(c, Colors.White, 0.55), c, Mix(c, Colors.Black, 0.2), c };
            bool own = off && fb.OffColors != "same";
            string colors = own ? fb.OffColors : fb.Colors;
            string custom = own ? fb.OffColor : fb.Color;
            switch (colors)
            {
                case "purple": return new[] { C("#7C3AED"), C("#C084FC"), C("#A855F7"), C("#E9D5FF"), C("#7C3AED") };
                case "rgb": return new[] { C("#FF3B30"), C("#FFCC00"), C("#34C759"), C("#00C7FF"), C("#3B5BFF"), C("#D93BFF"), C("#FF3B30") };
                case "red": return new[] { C("#DC2626"), C("#F87171"), C("#EF4444"), C("#FCA5A5"), C("#DC2626") };
                case "gray": return new[] { C("#6B7280"), C("#D1D5DB"), C("#9CA3AF"), C("#F3F4F6"), C("#6B7280") };
                case "cover": return Around(cover ?? C("#3B82F6"));
                case "custom":
                    try { return Around(C(custom)); }
                    catch { return Around(C(own ? "#EF4444" : "#A855F7")); }
                default: return new[] { C("#4F8BF9"), C("#9B6BF2"), C("#E063A6"), C("#F7A35C"), C("#4F8BF9") }; // Gemini
            }
        }

        /// <summary>Läuft dieser Ring andersherum (Rückmeldung „Aus“)? Für Tests.</summary>
        internal bool Reverse { get; private set; }

        private static Color Mix(Color a, Color b, double t) => Color.FromRgb(
            (byte)Math.Round(a.R + (b.R - a.R) * t), (byte)Math.Round(a.G + (b.G - a.G) * t), (byte)Math.Round(a.B + (b.B - a.B) * t));

        /// <summary>Gerundetes Rechteck (radius) als Umriss, um inset nach innen versetzt.</summary>
        public static Func<Size, double, Geometry> Rounded(double radius) => (size, inset) =>
            new RectangleGeometry(new Rect(inset, inset, Math.Max(0, size.Width - 2 * inset), Math.Max(0, size.Height - 2 * inset)),
                Math.Max(0, radius - inset), Math.Max(0, radius - inset));

        /// <summary>
        /// Ring um target laufen lassen. shape(Größe, Einzug) liefert den Umriss in Koordinaten des Elements. Tut nichts, solange
        /// das Element keine Größe oder keine Adorner-Ebene hat (z. B. noch nicht angezeigt). reverse = andersherum (Rückmeldung „Aus“).
        /// </summary>
        public static void Play(FrameworkElement target, Func<Size, double, Geometry> shape, Color[] colors, int durationMs, bool reverse = false)
        {
            var layer = AdornerLayer.GetAdornerLayer(target);
            var size = target.RenderSize;
            if (layer == null || size.Width < 8 || size.Height < 8) return;
            foreach (var old in layer.GetAdorners(target)?.OfType<GlowRing>().ToList() ?? new List<GlowRing>()) layer.Remove(old);

            var duration = TimeSpan.FromMilliseconds(Math.Clamp(durationMs, 400, 5000));
            var geo = shape(size, Core / 2 + 0.5);
            double perimeter = Length(geo);
            if (perimeter < 10) return;

            var brush = new LinearGradientBrush { StartPoint = new Point(0, 0.5), EndPoint = new Point(1, 0.5) };
            for (int i = 0; i < colors.Length; i++) brush.GradientStops.Add(new GradientStop(colors[i], colors.Length == 1 ? 0 : i / (double)(colors.Length - 1)));
            var turn = new RotateTransform(0, 0.5, 0.5);
            brush.RelativeTransform = turn;

            // Der Streifen beginnt oben in der Mitte (12 Uhr) und läuft von dort nach rechts (im Uhrzeigersinn) bzw. bei „Aus“
            // nach links – so sieht man die Richtung sofort (vom Anfang des Umrisses aus liefen beide oben bzw. unten nach rechts).
            double seg = perimeter * Share;
            double start = DistanceTo(geo, new Point(size.Width / 2, 0)) - seg / 2; // Anfang des Streifens entlang des Umrisses
            Path Stroke(double thickness, bool dashed)
            {
                var path = new Path { Data = geo, Stroke = brush, StrokeThickness = thickness, IsHitTestVisible = false };
                if (!dashed) return path;
                path.StrokeDashArray = new DoubleCollection { seg / thickness, (perimeter - seg) / thickness }; // in Vielfachen der Dicke
                path.StrokeDashCap = PenLineCap.Round;
                double from = -start / thickness; // Versatz: der Strich beginnt bei −Versatz × Dicke
                var run = new DoubleAnimation(from, from + (reverse ? 1 : -1) * perimeter / thickness * Laps, duration); // kleiner = im Uhrzeigersinn
                path.BeginAnimation(Shape.StrokeDashOffsetProperty, run);
                return path;
            }

            var ring = new GlowRing(target) { Opacity = 0, Reverse = reverse };
            var glimmer = Stroke(1.4, false);
            glimmer.Opacity = 0.6;
            var haze = Stroke(Haze, true);
            haze.Effect = new BlurEffect { Radius = 10 };
            ring._host.Children.Add(glimmer);
            ring._host.Children.Add(haze);
            ring._host.Children.Add(Stroke(Core, true));
            layer.Add(ring);

            turn.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, reverse ? -360 : 360, duration));
            var fade = new DoubleAnimationUsingKeyFrames { Duration = duration };
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromPercent(0.1)));
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromPercent(0.62)));
            fade.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromPercent(1), new CubicEase { EasingMode = EasingMode.EaseIn }));
            fade.Completed += (_, _) => { try { layer.Remove(ring); } catch { /* Fenster schon zu */ } };
            ring.BeginAnimation(OpacityProperty, fade);
        }

        /// <summary>Strecke entlang des Umrisses bis zu dessen Punkt, der p am nächsten liegt.</summary>
        internal static double DistanceTo(Geometry geo, Point p)
        {
            double best = double.MaxValue, at = 0, walked = 0;
            foreach (var (a, b) in Segments(geo))
            {
                var ab = b - a;
                double len = ab.Length;
                double f = len < 1e-9 ? 0 : Math.Clamp(Vector.Multiply(p - a, ab) / (len * len), 0, 1);
                double d = (a + ab * f - p).Length;
                if (d < best) { best = d; at = walked + f * len; }
                walked += len;
            }
            return at;
        }

        /// <summary>Punkt nach distance entlang des Umrisses (für Tests: wo der Streifen gerade ist).</summary>
        internal static Point PointAt(Geometry geo, double distance)
        {
            double total = Length(geo);
            if (total <= 0) return new Point();
            distance = ((distance % total) + total) % total;
            foreach (var (a, b) in Segments(geo))
            {
                double len = (b - a).Length;
                if (distance <= len) return a + (b - a) * (len < 1e-9 ? 0 : distance / len);
                distance -= len;
            }
            return new Point();
        }

        /// <summary>Die Strecken des abgeflachten Umrisses in Reihenfolge (geschlossene Figuren mit Rückweg zum Anfang).</summary>
        private static IEnumerable<(Point A, Point B)> Segments(Geometry geo)
        {
            foreach (var fig in geo.GetFlattenedPathGeometry(0.25, ToleranceType.Absolute).Figures)
            {
                var start = fig.StartPoint;
                var last = start;
                foreach (var seg in fig.Segments)
                {
                    IEnumerable<Point> pts = seg switch
                    {
                        LineSegment l => new[] { l.Point },
                        PolyLineSegment pl => pl.Points,
                        _ => Array.Empty<Point>(),
                    };
                    foreach (var p in pts) { yield return (last, p); last = p; }
                }
                if (fig.IsClosed) yield return (last, start);
            }
        }

        /// <summary>Länge eines Umrisses (über die abgeflachte Form).</summary>
        internal static double Length(Geometry geo) => Segments(geo).Sum(s => (s.B - s.A).Length);
    }
}
