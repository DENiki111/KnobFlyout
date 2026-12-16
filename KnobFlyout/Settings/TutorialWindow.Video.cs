using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using KnobFlyout.Media;
using KnobFlyout.Osd;
using KnobFlyout.Profiles;
using static KnobFlyout.Loc;
using static KnobFlyout.Settings.UiHelpers;

namespace KnobFlyout.Settings
{
    /// <summary>
    /// Video-Tutorial (Wahl auf der Willkommen-Seite): eine Minute Animation über dem ganzen Fenster, gebaut aus den echten
    /// OSD-Karten und Flyouts, folgt also Sprache, hell/dunkel und dem gewählten Design. Jede Szene zeichnet sich allein aus
    /// ihrer Zeit; Pause, Springen und Ziehen in der Zeitleiste brauchen deshalb keinen Zustand. Am Ende kommt „Alles bereit“.
    /// </summary>
    public sealed partial class TutorialWindow
    {
        private sealed record VideoScene(string Hue, Func<string> Chapter, Func<string> Caption, double Duration,
            Func<List<Action>, (FrameworkElement Visual, Action<double> Render)> Build);

        private Grid _root = null!;
        private Grid? _video;                // Overlay, null = kein Video offen
        private List<VideoScene> _vScenes = new();
        private (FrameworkElement Visual, Action<double> Render)?[] _vBuilt = Array.Empty<(FrameworkElement, Action<double>)?>();
        private double[] _vStarts = Array.Empty<double>();
        private double _vTotal, _vTime, _vLast;
        private bool _vPlaying, _vSeeking;
        private int _vScene = -1;
        private readonly Stopwatch _vClock = new();
        private readonly List<Action> _vDispose = new();
        private ContentControl _vHost = null!;
        private TranslateTransform _vHostMove = null!;
        private TextBlock _vChapter = null!, _vCaption = null!, _vTimeText = null!, _vPlayGlyph = null!;
        private FrameworkElement _vCaptionBox = null!, _vPauseMark = null!;
        private ScaleTransform[] _vFills = Array.Empty<ScaleTransform>();
        private Grid[] _vTracks = Array.Empty<Grid>();
        private GradientStop _vTop = null!, _vBottom = null!, _vGlow = null!;

        // ── Ablauf ──────────────────────────────────────────────────────────

        private List<VideoScene> VideoScenes()
        {
            bool lite = Cfg().LiteMode;
            var list = new List<VideoScene>
            {
                new("#3b82f6", () => T("Willkommen", "Welcome"),
                    () => T("In einer Minute siehst du alles Wichtige.", "In one minute you'll see everything that matters."), 5, SceneIntro),
                new("#0ea5e9", () => T("Drehen und drücken", "Turn and press"),
                    () => lite
                        ? T("Drehen regelt die Windows-Lautstärke, Drücken schaltet stumm.", "Turn to control the Windows volume, press to mute.")
                        : T("Drehen macht lauter oder leiser, Drücken schaltet stumm.", "Turn for louder or quieter, press to mute."), 12, SceneKnob),
            };
            if (!lite)
                list.Add(new("#a855f7", () => T("Profile", "Profiles"),
                    () => T("Der Profil-Hotkey wechselt die Gruppe. Der Knopf regelt nur die aktive.", "The profile key switches the group. The knob only controls the active one."), 14, SceneProfiles));
            list.Add(new("#14b8a6", () => T("Media-Flyout", "Media flyout"),
                () => T("Bei jedem Titelwechsel zeigt das Flyout, was läuft. Seine Knöpfe steuern die Wiedergabe.", "On every track change the flyout shows what's playing. Its buttons control playback."), 12, SceneMedia));
            list.Add(new("#f97316", () => T("Look", "Look"),
                () => T("Ein Klick ändert den Look von OSD und Flyout. Oder du gestaltest alles selbst.", "One click changes the look of the OSD and flyout. Or you design it all yourself."), 9, SceneLook));
            list.Add(new("#6366f1", () => T("Position", "Position"),
                () => T("Per Kachel wählst du, wo beide erscheinen. Oder zieh sie einfach mit der Maus hin.", "Pick a tile for where both appear. Or just drag them there with the mouse."), 8, ScenePosition));
            list.Add(new("#22c55e", () => T("Fertig", "Done"),
                () => T("Auf der letzten Seite noch Autostart, dann kann es losgehen.", "On the last page, set up autostart and you're good to go."), 2.6, SceneDone));
            return list;
        }

        /// <summary>Wahl „Video“ auf der Willkommen-Seite: Overlay über das ganze Fenster und abspielen.</summary>
        private void StartVideo()
        {
            if (_video != null) return;
            StopPageTimer();
            _vScenes = VideoScenes();
            _vStarts = new double[_vScenes.Count];
            double t = 0;
            for (int i = 0; i < _vScenes.Count; i++)
            {
                _vStarts[i] = t;
                t += _vScenes[i].Duration;
            }
            _vTotal = t;
            _vBuilt = new (FrameworkElement, Action<double>)?[_vScenes.Count];
            _vTime = 0;
            _vScene = -1;

            _video = BuildVideoShell();
            Grid.SetColumnSpan(_video, 2);
            _root.Children.Add(_video);
            _next.IsDefault = false; // Enter und Esc gehören jetzt dem Video
            _skip.IsCancel = false;
            _video.Focus();
            RenderVideo();
            PlayVideo(true);
        }

        /// <summary>Video beenden; finished = bis zum Ende gesehen oder übersprungen (weiter zu „Alles bereit“), sonst zurück zur Seite.</summary>
        private void CloseVideo(bool finished)
        {
            if (_video == null) return;
            StopVideo();
            if (finished) ShowPage(_pages.Count - 1, 1);
            else RefreshPage();
        }

        /// <summary>Overlay und alles, was die Szenen gebaut haben, abräumen (auch beim Schließen des Fensters).</summary>
        private void StopVideo()
        {
            CompositionTarget.Rendering -= VideoFrame;
            _vPlaying = false;
            _vSeeking = false;
            _vClock.Stop();
            if (_video != null) _root.Children.Remove(_video);
            _video = null;
            foreach (var dispose in _vDispose)
            {
                try { dispose(); } catch (Exception ex) { Logger.Error($"Video-Tutorial aufräumen: {ex.Message}"); }
            }
            _vDispose.Clear();
            _vBuilt = Array.Empty<(FrameworkElement, Action<double>)?>();
            if (_next != null) _next.IsDefault = true;
            if (_skip != null) _skip.IsCancel = true;
        }

        private void PlayVideo(bool play)
        {
            if (_video == null) return;
            if (play && _vTime >= _vTotal - 0.05) _vTime = 0; // am Ende: von vorn
            _vPlaying = play;
            _vPlayGlyph.Text = play ? "" : ""; // Pause : Play
            _vPauseMark.Opacity = play ? 0 : 1;
            CompositionTarget.Rendering -= VideoFrame;
            if (play)
            {
                _vClock.Restart();
                _vLast = 0;
                CompositionTarget.Rendering += VideoFrame;
            }
            RenderVideo();
        }

        private void SeekVideo(double t)
        {
            if (_video == null) return;
            _vTime = Math.Clamp(t, 0, Math.Max(0, _vTotal - 0.01));
            RenderVideo();
        }

        private void VideoFrame(object? sender, EventArgs e)
        {
            double now = _vClock.Elapsed.TotalSeconds;
            double dt = Math.Clamp(now - _vLast, 0, 0.1); // Ruckler (Szene wird gebaut) nicht überspringen
            _vLast = now;
            if (!_vPlaying || _vSeeking || _video == null) return;
            _vTime += dt;
            if (_vTime >= _vTotal)
            {
                _vTime = _vTotal;
                CloseVideo(true);
                return;
            }
            RenderVideo();
        }

        private (FrameworkElement Visual, Action<double> Render) VideoBuilt(int i)
        {
            if (_vBuilt[i] is { } built) return built;
            var made = _vScenes[i].Build(_vDispose);
            made.Visual.IsHitTestVisible = false; // ein Video: nichts darin ist anklickbar, ein Klick pausiert
            _vBuilt[i] = made;
            return made;
        }

        private void RenderVideo()
        {
            if (_video == null) return;
            int i = _vScenes.Count - 1;
            while (i > 0 && _vTime < _vStarts[i]) i--;
            var scene = _vScenes[i];
            var built = VideoBuilt(i);
            double local = _vTime - _vStarts[i];
            if (i != _vScene)
            {
                _vScene = i;
                _vHost.Content = built.Visual;
                _vChapter.Text = scene.Chapter();
                _vCaption.Text = scene.Caption();
                var hue = ((SolidColorBrush)FromHex(scene.Hue)).Color;
                _vChapter.Foreground = new SolidColorBrush(Light ? Mix(hue, Colors.Black, 0.18) : Mix(hue, Colors.White, 0.35));
                TintVideo(hue);
            }
            built.Render(local);

            bool last = i == _vScenes.Count - 1;
            double appear = Ease(Seg(local, 0, 0.45));
            double leave = last ? 1 : 1 - Seg(local, scene.Duration - 0.3, scene.Duration);
            _vHost.Opacity = Math.Min(appear, leave);
            _vHostMove.Y = (1 - appear) * 14;
            _vCaptionBox.Opacity = Math.Min(Ease(Seg(local, 0.15, 0.6)), leave);

            for (int j = 0; j < _vFills.Length; j++)
                _vFills[j].ScaleX = Math.Clamp((_vTime - _vStarts[j]) / _vScenes[j].Duration, 0, 1);
            _vTimeText.Text = $"{Clock(_vTime)} / {Clock(_vTotal)}";

            // Übrige Szenen nach und nach vorbauen (eine pro Bild), damit beim Szenenwechsel nichts hakt
            if (local > 1.2)
                for (int j = 0; j < _vBuilt.Length; j++)
                    if (_vBuilt[j] == null)
                    {
                        VideoBuilt(j);
                        break;
                    }
        }

        private static string Clock(double seconds)
        {
            int s = (int)Math.Floor(seconds + 0.001);
            return $"{s / 60}:{s % 60:00}";
        }

        private void TintVideo(Color hue)
        {
            var bg = Light ? Color.FromRgb(0xF1, 0xF2, 0xF5) : Color.FromRgb(0x17, 0x17, 0x1A);
            void To(GradientStop stop, Color color) => stop.BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(color, TimeSpan.FromMilliseconds(500)));
            To(_vTop, Mix(bg, hue, Light ? 0.16 : 0.22));
            To(_vBottom, Mix(bg, hue, Light ? 0.03 : 0.04));
            To(_vGlow, Color.FromArgb((byte)(Light ? 0x40 : 0x48), hue.R, hue.G, hue.B));
        }

        private void OnVideoKey(object sender, KeyEventArgs e)
        {
            if (_video == null) return;
            switch (e.Key)
            {
                case Key.Escape: CloseVideo(false); break;
                case Key.Space:
                case Key.Enter:
                case Key.K: PlayVideo(!_vPlaying); break;
                case Key.Left: SeekVideo(_vTime - 5); break;
                case Key.Right: SeekVideo(_vTime + 5); break;
                case Key.Home: SeekVideo(0); break;
                default: return;
            }
            e.Handled = true;
        }

        // ── Rahmen: Kopf, Bühne, Untertitel, Steuerleiste ───────────────────

        private Grid BuildVideoShell()
        {
            var bgBase = Light ? Color.FromRgb(0xF1, 0xF2, 0xF5) : Color.FromRgb(0x17, 0x17, 0x1A);
            _vTop = new GradientStop(bgBase, 0);
            _vBottom = new GradientStop(bgBase, 1);
            _vGlow = new GradientStop(Colors.Transparent, 0);

            var shell = new Grid { Focusable = true, FocusVisualStyle = null, ClipToBounds = true };
            KeyboardNavigation.SetTabNavigation(shell, KeyboardNavigationMode.Cycle);
            shell.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            shell.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            shell.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            shell.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var bg = new Border { Background = new LinearGradientBrush(new GradientStopCollection { _vTop, _vBottom }, new Point(0, 0), new Point(0.4, 1)) };
            Grid.SetRowSpan(bg, 4);
            shell.Children.Add(bg);
            var glow = new Ellipse
            {
                Width = 980, Height = 760, IsHitTestVisible = false, Margin = new Thickness(0, -160, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Fill = new RadialGradientBrush(new GradientStopCollection { _vGlow, new GradientStop(Colors.Transparent, 1) }),
            };
            Grid.SetRowSpan(glow, 4);
            shell.Children.Add(glow);

            // Kopf: Absender links, Schließen rechts
            var top = new DockPanel { Margin = new Thickness(28, 18, 20, 0) };
            var close = VideoIconButton("", 34, T("Video schließen (Esc)", "Close video (Esc)"));
            close.MouseLeftButtonUp += (_, _) => CloseVideo(false);
            DockPanel.SetDock(close, Dock.Right);
            top.Children.Add(close);
            var brand = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            brand.Children.Add(new Image { Source = Tray.AppIcon.Render(32), Width = 20, Height = 20, VerticalAlignment = VerticalAlignment.Center });
            brand.Children.Add(new TextBlock
            {
                Text = "KnobFlyout", FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Fg,
                Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
            });
            brand.Children.Add(new TextBlock
            {
                Text = "  ·  " + T("Video-Tutorial", "Video introduction"), FontSize = 13, Foreground = SubFg, VerticalAlignment = VerticalAlignment.Center,
            });
            top.Children.Add(brand);
            shell.Children.Add(top);

            // Bühne: Klick pausiert bzw. spielt weiter
            _vHostMove = new TranslateTransform();
            _vHost = new ContentControl
            {
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Focusable = false, RenderTransform = _vHostMove,
            };
            var area = new Grid { Background = Brushes.Transparent, Cursor = Cursors.Hand, Margin = new Thickness(24, 8, 24, 0) };
            area.Children.Add(_vHost);
            _vPauseMark = new Border
            {
                Width = 76, Height = 76, CornerRadius = new CornerRadius(38), Opacity = 0, IsHitTestVisible = false,
                Background = UiColor.Brush("#99000000"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = "", FontFamily = IconFont, FontSize = 30, Foreground = Brushes.White, Margin = new Thickness(4, 0, 0, 0), // Play
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                },
            };
            area.Children.Add(_vPauseMark);
            area.MouseLeftButtonUp += (_, _) => PlayVideo(!_vPlaying);
            Grid.SetRow(area, 1);
            shell.Children.Add(area);

            // Untertitel: Kapitel und ein Satz (Platz für zwei Zeilen, damit nichts springt)
            var caption = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(60, 6, 60, 14) };
            _vChapter = new TextBlock { FontSize = 13, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 4) };
            _vCaption = new TextBlock
            {
                FontSize = 19, LineHeight = 26, Foreground = Fg, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap,
                MaxWidth = 700, Height = 52, HorizontalAlignment = HorizontalAlignment.Center,
            };
            caption.Children.Add(_vChapter);
            caption.Children.Add(_vCaption);
            _vCaptionBox = caption;
            Grid.SetRow(caption, 2);
            shell.Children.Add(caption);

            // Steuerleiste: Abspielen, Zeitleiste mit Kapiteln, Zeit, Überspringen
            var bar = new Grid { Margin = new Thickness(32, 0, 32, 22) };
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _vPlayGlyph = new TextBlock
            {
                FontFamily = IconFont, FontSize = 15, Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            };
            var play = new Border
            {
                Width = 42, Height = 42, CornerRadius = new CornerRadius(21), Background = Accent, Cursor = Cursors.Hand, Child = _vPlayGlyph,
                ToolTip = T("Abspielen / Pause (Leertaste)", "Play / pause (Space)"),
            };
            play.MouseEnter += (_, _) => play.Opacity = 0.88;
            play.MouseLeave += (_, _) => play.Opacity = 1;
            play.MouseLeftButtonUp += (_, _) => PlayVideo(!_vPlaying);
            bar.Children.Add(play);

            var line = BuildVideoTimeline();
            line.Margin = new Thickness(18, 0, 16, 0);
            Grid.SetColumn(line, 1);
            bar.Children.Add(line);

            _vTimeText = new TextBlock
            {
                FontSize = 12, Foreground = SubFg, MinWidth = 70, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
            };
            System.Windows.Documents.Typography.SetNumeralAlignment(_vTimeText, FontNumeralAlignment.Tabular);
            Grid.SetColumn(_vTimeText, 2);
            bar.Children.Add(_vTimeText);

            var skip = Btn(T("Überspringen", "Skip"));
            skip.Margin = new Thickness(16, 0, 0, 0);
            skip.Padding = new Thickness(14, 7, 14, 7);
            skip.Focusable = false;
            skip.ToolTip = T("Weiter zu „Alles bereit“", "Go to “You're all set”");
            skip.Click += (_, _) => CloseVideo(true);
            Grid.SetColumn(skip, 3);
            bar.Children.Add(skip);

            Grid.SetRow(bar, 3);
            shell.Children.Add(bar);
            return shell;
        }

        /// <summary>Zeitleiste in Kapitelstücken (Breite nach Länge): Klick oder Ziehen springt dorthin.</summary>
        private FrameworkElement BuildVideoTimeline()
        {
            int n = _vScenes.Count;
            var grid = new Grid { Background = Brushes.Transparent, Height = 26, Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center };
            _vFills = new ScaleTransform[n];
            _vTracks = new Grid[n];
            var trackBg = Light ? UiColor.Brush("#24000000") : UiColor.Brush("#33FFFFFF");
            for (int i = 0; i < n; i++)
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(_vScenes[i].Duration, GridUnitType.Star) });
                var track = new Grid { Height = 4, VerticalAlignment = VerticalAlignment.Center };
                track.Children.Add(new Border { CornerRadius = new CornerRadius(2), Background = trackBg });
                _vFills[i] = new ScaleTransform(0, 1);
                track.Children.Add(new Border { CornerRadius = new CornerRadius(2), Background = Accent, RenderTransform = _vFills[i], RenderTransformOrigin = new Point(0, 0.5) });
                _vTracks[i] = track;
                var hit = new Border
                {
                    Background = Brushes.Transparent, Padding = new Thickness(i == 0 ? 0 : 2, 0, i == n - 1 ? 0 : 2, 0),
                    Child = track, ToolTip = _vScenes[i].Chapter(),
                };
                Grid.SetColumn(hit, i);
                grid.Children.Add(hit);
            }
            void Thick(bool on)
            {
                foreach (var t in _vTracks) t.Height = on ? 6 : 4;
            }
            void SeekAt(MouseEventArgs e)
            {
                for (int i = 0; i < n; i++)
                {
                    var track = _vTracks[i];
                    double x = e.GetPosition(track).X, w = Math.Max(1, track.ActualWidth);
                    if (x <= w || i == n - 1)
                    {
                        SeekVideo(_vStarts[i] + Math.Clamp(x / w, 0, 1) * _vScenes[i].Duration);
                        return;
                    }
                }
            }
            grid.MouseEnter += (_, _) => Thick(true);
            grid.MouseLeave += (_, _) => { if (!_vSeeking) Thick(false); };
            grid.MouseLeftButtonDown += (_, e) =>
            {
                _vSeeking = true;
                grid.CaptureMouse();
                SeekAt(e);
                e.Handled = true;
            };
            grid.MouseMove += (_, e) => { if (_vSeeking) SeekAt(e); };
            grid.MouseLeftButtonUp += (_, e) =>
            {
                if (!_vSeeking) return;
                grid.ReleaseMouseCapture();
                e.Handled = true;
            };
            grid.LostMouseCapture += (_, _) =>
            {
                _vSeeking = false;
                if (!grid.IsMouseOver) Thick(false);
            };
            return grid;
        }

        private static Border VideoIconButton(string glyph, double size, string tip)
        {
            var b = new Border
            {
                Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = tip,
                Child = new TextBlock
                {
                    Text = glyph, FontFamily = IconFont, FontSize = 13, Foreground = Fg,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                },
            };
            b.MouseEnter += (_, _) => Motion.Fade(b, HoverBg);
            b.MouseLeave += (_, _) => Motion.Fade(b, Brushes.Transparent);
            return b;
        }

        // ── Zeit-Hilfen ─────────────────────────────────────────────────────

        /// <summary>Anteil 0–1 von t zwischen a und b.</summary>
        private static double Seg(double t, double a, double b) => b <= a ? (t >= b ? 1 : 0) : Math.Clamp((t - a) / (b - a), 0, 1);

        private static double Ease(double x) => x < 0.5 ? 4 * x * x * x : 1 - Math.Pow(-2 * x + 2, 3) / 2;

        /// <summary>Weich mit kleinem Überschwingen (Auftauchen).</summary>
        private static double EaseBack(double x)
        {
            const double c1 = 1.70158, c3 = c1 + 1;
            return 1 + c3 * Math.Pow(x - 1, 3) + c1 * Math.Pow(x - 1, 2);
        }

        /// <summary>Bogen 0 → 1 → 0 zwischen at und at + len (kurzes Eindrücken).</summary>
        private static double Pulse(double t, double at, double len) => t < at || t > at + len ? 0 : Math.Sin(Math.PI * (t - at) / len);

        /// <summary>Wert aus Stützpunkten (Zeit, Wert), weich verbunden.</summary>
        private static double Keys(double t, params (double T, double V)[] keys)
        {
            if (t <= keys[0].T) return keys[0].V;
            for (int i = 1; i < keys.Length; i++)
                if (t <= keys[i].T) return keys[i - 1].V + (keys[i].V - keys[i - 1].V) * Ease(Seg(t, keys[i - 1].T, keys[i].T));
            return keys[^1].V;
        }

        /// <summary>Kleine Anzeige wie eine eingeblendete Taste: Symbol + Text.</summary>
        private static (Border Pill, Action<string, string> Set) ActionPill()
        {
            var glyph = new TextBlock { FontFamily = IconFont, FontSize = 13, Foreground = Fg, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            var text = new TextBlock { FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Fg, VerticalAlignment = VerticalAlignment.Center };
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(glyph);
            row.Children.Add(text);
            var pill = new Border
            {
                Background = Surface, BorderBrush = SurfaceEdge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16),
                Padding = new Thickness(14, 6, 16, 6), HorizontalAlignment = HorizontalAlignment.Center, Child = row,
            };
            return (pill, (g, s) =>
            {
                if (text.Text == s) return;
                glyph.Text = g;
                text.Text = s;
            });
        }

        // ── Szenen ──────────────────────────────────────────────────────────

        private (FrameworkElement, Action<double>) SceneIntro(List<Action> dispose)
        {
            bool lite = Cfg().LiteMode;
            var iconScale = new ScaleTransform(1, 1);
            var icon = new Image
            {
                Source = Tray.AppIcon.Render(256), Width = 116, Height = 116, HorizontalAlignment = HorizontalAlignment.Center,
                RenderTransform = iconScale, RenderTransformOrigin = new Point(0.5, 0.5), Effect = Soft(),
            };
            var nameMove = new TranslateTransform();
            var name = new TextBlock
            {
                Text = "KnobFlyout", FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI"), FontSize = 46, FontWeight = FontWeights.SemiBold,
                Foreground = Fg, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 26, 0, 0), RenderTransform = nameMove,
            };
            var lineMove = new TranslateTransform();
            var line = new TextBlock
            {
                Text = lite ? T("Ein Knopf für die Lautstärke. Ein Flyout für die Musik.", "One knob for the volume. One flyout for the music.")
                            : T("Ein Knopf. Jede App so laut, wie du willst.", "One knob. Every app as loud as you want."),
                FontSize = 19, Foreground = SubFg, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0), RenderTransform = lineMove,
            };
            var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            panel.Children.Add(icon);
            panel.Children.Add(name);
            panel.Children.Add(line);
            return (panel, t =>
            {
                double a = Seg(t, 0, 0.7);
                icon.Opacity = Seg(t, 0, 0.3);
                iconScale.ScaleX = iconScale.ScaleY = 0.55 + 0.45 * EaseBack(a) + 0.015 * Math.Sin(t * 1.6); // danach leichtes Atmen
                double b = Ease(Seg(t, 0.35, 1.1));
                name.Opacity = b;
                nameMove.Y = (1 - b) * 16;
                double c = Ease(Seg(t, 0.75, 1.5));
                line.Opacity = c;
                lineMove.Y = (1 - c) * 16;
            });
        }

        private (FrameworkElement, Action<double>) SceneKnob(List<Action> dispose)
        {
            var cfg = Cfg();
            string name = cfg.LiteMode ? "Windows" : "Spotify";
            var knob = new KnobView(HardwareParts.Colors(Light), UiColor.Brush("#3b82f6"), UiColor.Brush("#ef4444"), 64);
            var press = new ScaleTransform(1, 1);
            var knobBox = new Viewbox { Width = 190, Height = 190, Child = knob, RenderTransform = press, RenderTransformOrigin = new Point(0.5, 0.5) };
            var ringScale = new ScaleTransform(1, 1);
            var ring = new Ellipse
            {
                Width = 178, Height = 178, Stroke = Accent, StrokeThickness = 3, Opacity = 0,
                RenderTransform = ringScale, RenderTransformOrigin = new Point(0.5, 0.5),
            };
            var knobGrid = new Grid { Width = 210, Height = 210 };
            knobGrid.Children.Add(ring);
            knobGrid.Children.Add(knobBox);
            var (pill, setPill) = ActionPill();
            pill.Margin = new Thickness(0, 18, 0, 0);
            var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            left.Children.Add(knobGrid);
            left.Children.Add(pill);

            var card = OsdCard.CreateLiveVolumePreview(cfg, name, 40, false, out var update);
            card.Effect = Soft();
            card.VerticalAlignment = VerticalAlignment.Center;
            card.Margin = new Thickness(64, 0, 0, 30);

            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(left);
            row.Children.Add(card);

            int lastPct = -1;
            bool lastMuted = false;
            const double Mute1 = 7.0, Mute2 = 9.4;
            return (row, t =>
            {
                int pct = (int)Math.Round(Keys(t, (1.0, 40), (3.6, 78), (4.3, 78), (6.3, 30), (9.8, 30), (11.6, 58)));
                bool muted = t >= Mute1 && t < Mute2;
                knob.Set(pct, muted, false);
                if (pct != lastPct || muted != lastMuted)
                {
                    update(name, pct, muted);
                    lastPct = pct;
                    lastMuted = muted;
                }
                press.ScaleX = press.ScaleY = 1 - 0.07 * (Pulse(t, Mute1 - 0.15, 0.3) + Pulse(t, Mute2 - 0.15, 0.3));
                double r = t >= Mute2 ? Seg(t, Mute2, Mute2 + 0.7) : Seg(t, Mute1, Mute1 + 0.7);
                ring.Opacity = t >= Mute1 && r < 1 ? (1 - r) * 0.8 : 0;
                ringScale.ScaleX = ringScale.ScaleY = 1 + 0.28 * r;
                if (t >= Mute1 - 0.2 && t < Mute2 - 0.2) setPill("", T("Drücken: stumm", "Press: mute"));
                else if (t >= Mute2 - 0.2 && t < Mute2 + 1.2) setPill("", T("Nochmal: wieder an", "Again: unmuted"));
                else setPill("", T("Drehen", "Turn"));
            });
        }

        private (FrameworkElement, Action<double>) SceneProfiles(List<Action> dispose)
        {
            var cfg = Cfg();
            var source = cfg;
            var defs = ProfileDefinitions.For(cfg).Take(3).ToList();
            if (defs.Count < 2) // mit nur einem Profil gibt es nichts zu wechseln: die Standard-Profile zeigen
            {
                source = Clone(cfg);
                source.ProfileList = ProfileDefinitions.DefaultEntries(source);
                defs = ProfileDefinitions.For(source).Take(3).ToList();
            }
            int n = defs.Count;
            int first = Math.Max(0, defs.FindIndex(d => d.Key == cfg.ActiveProfile));

            // Wechsel per Hotkey (Zeitpunkte), danach dreht der Knopf das neue Profil (Änderung des Pegels)
            double[] switches = { 3.6, 7.8, 11.8 };
            (double From, double To, double Delta)[] turns = { (1.0, 3.2, +32), (4.3, 6.6, -34), (8.5, 10.8, +30) };
            int ActiveAt(double t)
            {
                int k = switches.Count(s => t >= s);
                return (first + k) % n;
            }

            var cards = new Grid();
            var cardList = new List<FrameworkElement>();
            foreach (var d in defs)
            {
                var c = Clone(source);
                c.ActiveProfile = d.Key;
                var card = OsdCard.CreatePreview(c, "profile");
                card.Effect = Soft();
                card.HorizontalAlignment = HorizontalAlignment.Center;
                card.VerticalAlignment = VerticalAlignment.Center;
                cards.Children.Add(card);
                cardList.Add(card);
            }
            var keyMove = new TranslateTransform();
            var keys = KeyCaps(cfg.ProfileHotkey);
            keys.RenderTransform = keyMove;
            var keyBox = new Border
            {
                Background = Surface, BorderBrush = SurfaceEdge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12),
                Padding = new Thickness(14, 10, 14, 10), Child = keys, VerticalAlignment = VerticalAlignment.Center, Effect = Soft(),
            };
            var arrow = new TextBlock
            {
                Text = "", FontFamily = IconFont, FontSize = 16, Foreground = SubFg, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20, 0, 20, 0),
            };
            var topRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            topRow.Children.Add(keyBox);
            topRow.Children.Add(arrow);
            topRow.Children.Add(cards);

            var knob = new KnobView(HardwareParts.Colors(Light), UiColor.Brush("#3b82f6"), UiColor.Brush("#ef4444"), 64);
            var knobBox = new Viewbox { Width = 118, Height = 118, Child = knob, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 36, 0) };
            var rows = new StackPanel { Width = 360, VerticalAlignment = VerticalAlignment.Center };
            var rowBorders = new List<Border>();
            var fills = new List<ScaleTransform>();
            var pcts = new List<TextBlock>();
            foreach (var d in defs)
            {
                var color = UiColor.Brush(d.Color);
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });
                var logo = d.CreateLogo(16, color);
                logo.HorizontalAlignment = HorizontalAlignment.Left;
                grid.Children.Add(logo);
                var label = new TextBlock { Text = d.Name, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Fg, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
                Grid.SetColumn(label, 1);
                grid.Children.Add(label);
                var fill = new ScaleTransform(0.5, 1);
                var bar = new Grid { Height = 6, VerticalAlignment = VerticalAlignment.Center };
                bar.Children.Add(new Border { CornerRadius = new CornerRadius(3), Background = Light ? UiColor.Brush("#1F000000") : UiColor.Brush("#2EFFFFFF") });
                bar.Children.Add(new Border { CornerRadius = new CornerRadius(3), Background = color, RenderTransform = fill, RenderTransformOrigin = new Point(0, 0.5) });
                Grid.SetColumn(bar, 2);
                grid.Children.Add(bar);
                var pct = new TextBlock { FontSize = 12, Foreground = SubFg, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
                System.Windows.Documents.Typography.SetNumeralAlignment(pct, FontNumeralAlignment.Tabular);
                Grid.SetColumn(pct, 3);
                grid.Children.Add(pct);
                var border = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(0, 0, 0, 6), Child = grid };
                rows.Children.Add(border);
                rowBorders.Add(border);
                fills.Add(fill);
                pcts.Add(pct);
            }
            var bottomRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 40, 0, 0) };
            bottomRow.Children.Add(knobBox);
            bottomRow.Children.Add(rows);

            var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            panel.Children.Add(topRow);
            panel.Children.Add(bottomRow);

            int shownActive = -1;
            double[] start = { 50, 64, 45 };
            return (panel, t =>
            {
                // Pegel: jedes Drehen ändert nur das Profil, das in dem Moment aktiv ist
                var v = Enumerable.Range(0, n).Select(i => start[i % start.Length]).ToArray();
                for (int k = 0; k < turns.Length; k++)
                {
                    var (from, to, delta) = turns[k];
                    if (t < from) break;
                    int who = (first + k) % n;
                    double target = Math.Clamp(v[who] + delta, 5, 95);
                    v[who] += (target - v[who]) * Ease(Seg(t, from, to));
                }
                int active = ActiveAt(t);
                for (int i = 0; i < n; i++)
                {
                    fills[i].ScaleX = v[i] / 100.0;
                    string text = Math.Round(v[i]) + " %";
                    if (pcts[i].Text != text) pcts[i].Text = text;
                }
                knob.Set((int)Math.Round(v[active]), false, false);

                if (active != shownActive)
                {
                    shownActive = active;
                    for (int i = 0; i < n; i++)
                    {
                        var hue = ((SolidColorBrush)FromHex(defs[i].Color)).Color;
                        bool on = i == active;
                        rowBorders[i].Background = on ? new SolidColorBrush(Color.FromArgb((byte)(Light ? 0x22 : 0x30), hue.R, hue.G, hue.B)) : Brushes.Transparent;
                        rowBorders[i].BorderBrush = on ? new SolidColorBrush(Color.FromArgb(0x90, hue.R, hue.G, hue.B)) : Brushes.Transparent;
                        rowBorders[i].Opacity = on ? 1 : 0.55;
                    }
                }

                // Profil-Karte überblenden, Tasten drücken sich kurz ein
                int previous = (active - 1 + n) % n;
                double last = switches.LastOrDefault(s => t >= s, double.NegativeInfinity);
                double f = double.IsNegativeInfinity(last) ? 1 : Ease(Seg(t, last, last + 0.3));
                for (int i = 0; i < n; i++)
                    cardList[i].Opacity = i == active ? f : i == previous && f < 1 ? 1 - f : 0;
                keyMove.Y = 3 * switches.Sum(s => Pulse(t, s - 0.2, 0.3));
            });
        }

        private (FrameworkElement, Action<double>) SceneMedia(List<Action> dispose)
        {
            var cfg = Cfg();
            var flyout = MediaOsd.CreateVideo(cfg, VideoTrack(0, 42, true), out var update, out var close);
            dispose.Add(close);
            flyout.Effect = Soft();
            var move = new TranslateTransform();
            var pulse = new ScaleTransform(1, 1);
            var host = new Border
            {
                Child = flyout, HorizontalAlignment = HorizontalAlignment.Center, RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = new TransformGroup { Children = { pulse, move } },
                LayoutTransform = new ScaleTransform(1.25, 1.25), // allein auf der Bühne wirkt es sonst verloren
            };
            var (pill, setPill) = ActionPill();
            pill.Margin = new Thickness(0, 26, 0, 0);
            var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            panel.Children.Add(host);
            panel.Children.Add(pill);

            const double PauseAt = 4.8, PlayAt = 6.4, NextAt = 8.0;
            return (panel, t =>
            {
                double a = Ease(Seg(t, 0, 0.5));
                host.Opacity = a;
                move.Y = (1 - a) * -22;
                pulse.ScaleX = pulse.ScaleY = 1 - 0.035 * Pulse(t, NextAt, 0.4);
                bool playing = !(t >= PauseAt && t < PlayAt);
                MediaInfo info = t < NextAt
                    ? VideoTrack(0, 42 + Math.Min(t, PauseAt) + Math.Max(0, t - PlayAt), playing)
                    : VideoTrack(1, t - NextAt, true);
                update(info);
                if (t < PauseAt - 0.1) setPill("", T("Titel läuft", "Track playing"));
                else if (t < PlayAt - 0.1) setPill("", T("Pause", "Pause"));
                else if (t < NextAt - 0.1) setPill("", T("Weiter", "Play"));
                else setPill("", T("Nächster Titel", "Next track"));
            });
        }

        private (FrameworkElement, Action<double>) SceneLook(List<Action> dispose)
        {
            var cfg = Cfg();
            var looks = Looks().ToList();
            var stack = new Grid();
            var pairs = new List<(FrameworkElement Pair, ScaleTransform Scale)>();
            foreach (var look in looks)
            {
                var sample = Clone(cfg);
                sample.OsdDesign = look.Osd;
                sample.SelectMediaPreset(look.Media);
                sample.OsdSavedActive = "";
                var flyout = MediaOsd.CreateVideo(sample, VideoTrack(0, 70, true), out _, out var close);
                dispose.Add(close);
                flyout.Effect = Soft();
                var card = OsdCard.CreateLiveVolumePreview(sample, "Spotify", 64, false, out _);
                card.Effect = Soft();
                card.HorizontalAlignment = HorizontalAlignment.Center;
                card.Margin = new Thickness(0, 16, 0, 0);
                var pair = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Opacity = 0 };
                pair.Children.Add(flyout);
                pair.Children.Add(card);
                var scale = new ScaleTransform(1, 1);
                pair.RenderTransform = scale;
                pair.RenderTransformOrigin = new Point(0.5, 0.5);
                stack.Children.Add(pair);
                pairs.Add((pair, scale));
            }
            var (pill, setPill) = ActionPill();
            pill.Margin = new Thickness(0, 0, 0, 22);
            var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            panel.Children.Add(pill);
            panel.Children.Add(new Viewbox { MaxHeight = 360, StretchDirection = StretchDirection.DownOnly, Child = stack });

            double per = 8.6 / looks.Count;
            return (panel, t =>
            {
                int idx = Math.Clamp((int)(t / per), 0, looks.Count - 1);
                double f = Ease(Seg(t - idx * per, 0, 0.3));
                for (int i = 0; i < pairs.Count; i++)
                {
                    var (pair, scale) = pairs[i];
                    pair.Opacity = i == idx ? f : i == idx - 1 && f < 1 ? 1 - f : 0;
                    scale.ScaleX = scale.ScaleY = i == idx ? 0.96 + 0.04 * f : 1;
                }
                setPill("", looks[idx].Name);
            });
        }

        private (FrameworkElement, Action<double>) ScenePosition(List<Action> dispose)
        {
            var cfg = Cfg();
            const double SW = 500, SH = 282, Bar = 20, Gap = 10;
            var hue = ((SolidColorBrush)FromHex("#6366f1")).Color;
            var wall = new LinearGradientBrush(
                Light ? Mix(Color.FromRgb(0xE8, 0xEA, 0xF2), hue, 0.25) : Mix(Color.FromRgb(0x1E, 0x1F, 0x2A), hue, 0.35),
                Light ? Color.FromRgb(0xF6, 0xF7, 0xFB) : Color.FromRgb(0x12, 0x12, 0x18), new Point(0, 0), new Point(1, 1));
            var screen = new Grid { Width = SW, Height = SH, ClipToBounds = true, Background = wall };
            var taskbar = new Border { Height = Bar, VerticalAlignment = VerticalAlignment.Bottom, Background = Light ? UiColor.Brush("#E6F4F4F6") : UiColor.Brush("#E61C1C20") };
            var icons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            foreach (var c in new[] { "#3b82f6", "#f59e0b", "#22c55e", "#ef4444", "#a855f7" })
                icons.Children.Add(new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(3), Background = UiColor.Brush(c), Margin = new Thickness(3, 0, 3, 0) });
            taskbar.Child = icons;
            var canvas = new Canvas();
            screen.Children.Add(canvas);
            screen.Children.Add(taskbar);

            // OSD und Flyout als kleiner Block
            var flyout = MediaOsd.CreateVideo(cfg, VideoTrack(0, 70, true), out _, out var close);
            dispose.Add(close);
            var card = OsdCard.CreateLiveVolumePreview(cfg, "Spotify", 64, false, out _);
            card.HorizontalAlignment = HorizontalAlignment.Center;
            card.Margin = new Thickness(0, 12, 0, 0);
            var pair = new StackPanel();
            pair.Children.Add(flyout);
            pair.Children.Add(card);
            var block = new Viewbox { Width = 112, Child = pair, Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 12, ShadowDepth = 3, Direction = 270, Opacity = 0.35 } };
            block.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double bw = 112, bh = Math.Max(40, block.DesiredSize.Height);
            canvas.Children.Add(block);

            var bezel = new Border
            {
                Background = UiColor.Brush(Light ? "#2A2A2E" : "#0B0B0D"), CornerRadius = new CornerRadius(14), Padding = new Thickness(9),
                Child = new Border { CornerRadius = new CornerRadius(6), ClipToBounds = true, Child = screen }, Effect = Soft(),
            };
            var monitor = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            monitor.Children.Add(bezel);
            monitor.Children.Add(new Border { Width = 70, Height = 26, Background = UiColor.Brush(Light ? "#3A3A40" : "#1A1A1E"), HorizontalAlignment = HorizontalAlignment.Center });
            monitor.Children.Add(new Border { Width = 170, Height = 7, CornerRadius = new CornerRadius(3.5), Background = UiColor.Brush(Light ? "#3A3A40" : "#1A1A1E"), HorizontalAlignment = HorizontalAlignment.Center });

            // Kachelwahl daneben: die Kachel des Platzes leuchtet, beim Wechsel drückt sie sich kurz ein
            var tiles = new Border[3, 3];
            var tilePress = new ScaleTransform[3, 3];
            var tileGrid = new Grid { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(48, 0, 0, 40) };
            for (int r = 0; r < 3; r++)
            {
                tileGrid.RowDefinitions.Add(new RowDefinition());
                tileGrid.ColumnDefinitions.Add(new ColumnDefinition());
            }
            for (int r = 0; r < 3; r++)
                for (int c = 0; c < 3; c++)
                {
                    tilePress[r, c] = new ScaleTransform(1, 1);
                    tiles[r, c] = new Border
                    {
                        Width = 46, Height = 30, CornerRadius = new CornerRadius(6), Margin = new Thickness(3), BorderThickness = new Thickness(1),
                        Background = CardBg, BorderBrush = CardBorder, RenderTransform = tilePress[r, c], RenderTransformOrigin = new Point(0.5, 0.5),
                    };
                    Grid.SetRow(tiles[r, c], r);
                    Grid.SetColumn(tiles[r, c], c);
                    tileGrid.Children.Add(tiles[r, c]);
                }

            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(monitor);
            row.Children.Add(tileGrid);

            Point At(int r, int c) => new(
                c == 0 ? Gap : c == 2 ? SW - bw - Gap : (SW - bw) / 2,
                r == 0 ? Gap : r == 2 ? SH - Bar - bh - Gap : (SH - Bar - bh) / 2);
            // Plätze nacheinander: oben rechts, unten rechts, oben links, unten Mitte
            (double At, int R, int C)[] stops = { (0, 0, 2), (2.0, 2, 2), (4.0, 0, 0), (6.0, 2, 1) };
            (int R, int C) shownTile = (-1, -1);
            return (row, t =>
            {
                int k = stops.Count(s => t >= s.At) - 1;
                var cur = stops[Math.Max(0, k)];
                var prev = stops[Math.Max(0, k - 1)];
                double f = k <= 0 ? 1 : Ease(Seg(t, cur.At + 0.15, cur.At + 0.75));
                Point a = At(prev.R, prev.C), b = At(cur.R, cur.C);
                Canvas.SetLeft(block, a.X + (b.X - a.X) * f);
                Canvas.SetTop(block, a.Y + (b.Y - a.Y) * f);
                if ((cur.R, cur.C) != shownTile)
                {
                    shownTile = (cur.R, cur.C);
                    for (int r = 0; r < 3; r++)
                        for (int c = 0; c < 3; c++)
                        {
                            bool on = r == cur.R && c == cur.C;
                            tiles[r, c].Background = on ? Accent : CardBg;
                            tiles[r, c].BorderBrush = on ? Accent : CardBorder;
                        }
                }
                for (int r = 0; r < 3; r++)
                    for (int c = 0; c < 3; c++)
                        tilePress[r, c].ScaleX = tilePress[r, c].ScaleY = 1;
                if (k > 0) tilePress[cur.R, cur.C].ScaleX = tilePress[cur.R, cur.C].ScaleY = 1 - 0.12 * Pulse(t, cur.At - 0.05, 0.3);
            });
        }

        private (FrameworkElement, Action<double>) SceneDone(List<Action> dispose)
        {
            var scale = new ScaleTransform(1, 1);
            var circle = new Border
            {
                Width = 104, Height = 104, CornerRadius = new CornerRadius(52), Background = UiColor.Brush("#22c55e"), Effect = Soft(),
                HorizontalAlignment = HorizontalAlignment.Center, RenderTransform = scale, RenderTransformOrigin = new Point(0.5, 0.5),
                Child = new TextBlock
                {
                    Text = "", FontFamily = IconFont, FontSize = 46, Foreground = Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                },
            };
            var textMove = new TranslateTransform();
            var text = new TextBlock
            {
                Text = T("Alles bereit", "You're all set"), FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI"), FontSize = 36,
                FontWeight = FontWeights.SemiBold, Foreground = Fg, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 24, 0, 0), RenderTransform = textMove,
            };
            var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            panel.Children.Add(circle);
            panel.Children.Add(text);
            return (panel, t =>
            {
                double a = Seg(t, 0.05, 0.6);
                circle.Opacity = Seg(t, 0.05, 0.25);
                scale.ScaleX = scale.ScaleY = 0.4 + 0.6 * EaseBack(a);
                double b = Ease(Seg(t, 0.35, 0.9));
                text.Opacity = b;
                textMove.Y = (1 - b) * 14;
            });
        }

        // ── Beispiel-Wiedergabe ─────────────────────────────────────────────

        private static byte[]? _coverA, _coverB;

        /// <summary>Titel des Videos: zwei erfundene Lieder mit gemalten Covern (gleiches Array je Lied, damit das Flyout nicht neu dekodiert).</summary>
        private static MediaInfo VideoTrack(int track, double position, bool playing)
        {
            _coverA ??= PaintCover("#F97316", "#DB2777");
            _coverB ??= PaintCover("#0EA5E9", "#14B8A6");
            bool first = track == 0;
            return new MediaInfo
            {
                Title = first ? T("Nachtfahrt", "Night Drive") : T("Sommerregen", "Summer Rain"),
                Artist = first ? "Neon Avenue" : "Lumen",
                AppName = "Spotify",
                IsPlaying = playing,
                HasTimeline = true,
                CanSeek = true,
                Duration = TimeSpan.FromSeconds(first ? 204 : 187),
                Position = TimeSpan.FromSeconds(position),
                PositionStamp = DateTimeOffset.Now,
                Thumbnail = first ? _coverA : _coverB,
            };
        }

        /// <summary>Cover als PNG: Verlauf mit zwei hellen Kreisen.</summary>
        private static byte[]? PaintCover(string from, string to)
        {
            try
            {
                var a = (Color)ColorConverter.ConvertFromString(from);
                var b = (Color)ColorConverter.ConvertFromString(to);
                var visual = new DrawingVisual();
                using (var dc = visual.RenderOpen())
                {
                    dc.DrawRectangle(new LinearGradientBrush(a, b, 45), null, new Rect(0, 0, 160, 160));
                    dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)), null, new Point(112, 50), 32, 32);
                    dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(38, 255, 255, 255)), null, new Point(38, 128), 58, 58);
                }
                var bitmap = new RenderTargetBitmap(160, 160, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(visual);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var stream = new MemoryStream();
                encoder.Save(stream);
                return stream.ToArray();
            }
            catch (Exception ex)
            {
                Logger.Error($"Video-Tutorial, Cover: {ex.Message}");
                return null;
            }
        }
    }
}
