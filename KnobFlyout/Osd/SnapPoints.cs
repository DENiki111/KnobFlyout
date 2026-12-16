using System.Text.Json;
using System.Windows;
using KnobFlyout.Config;

namespace KnobFlyout.Osd
{
    /// <summary>
    /// Gespeicherte Positionen, die per Kachel entstanden sind, werden immer frisch aus Kachel und Bildschirm berechnet.
    /// Hintergrund: Auch bei häufigen Auflösungswechseln sollen die Positionen stimmen. Umgerechnete Pixel waren nach
    /// mehreren Auflösungswechseln verschoben (Kachel „oben rechts“, Flyout erschien in der Mitte).
    /// Die Pixel in der Config sind für solche Teile nur ein Abbild des aktuellen Bildschirmaufbaus (Refresh); Teile ohne
    /// Kachel (eigene Position) bleiben Pixel und laufen weiter über PositionMemory.
    /// </summary>
    internal static class SnapPoints
    {
        public static bool IsTile(string? tile) => !string.IsNullOrEmpty(tile) && tile != "custom";

        public static bool HasTile(SnapPosition sp) => IsTile(sp.OsdTile) || IsTile(sp.MediaTile);

        /// <summary>„Zusammen“ und beide Teile auf derselben Kachel desselben Bildschirms: ein Block wie bei „Platz auf dem Bildschirm“.</summary>
        public static bool IsBlock(AppConfig cfg, SnapPosition sp) =>
            cfg.OsdLayout == "combined" && IsTile(sp.OsdTile) && sp.OsdTile == sp.MediaTile
            && (sp.OsdDevice ?? "") == (sp.MediaDevice ?? "");

        /// <summary>Höhe des Flyouts für die Berechnung (gemessen wie beim Anlegen, + Platz für die Quellen). Nur im UI-Thread.</summary>
        public static double MediaHeight(AppConfig cfg)
        {
            var probe = MediaOsd.CreateTest(cfg);
            try { return probe.MeasureHeight() + 32; }
            finally { probe.Close(); }
        }

        /// <summary>
        /// Wo OSD und Flyout dieser Position jetzt stehen: Teile mit Kachel aus Kachel + Bildschirm (wie beim Anlegen:
        /// Flyout bleibt in seiner Ecke, OSD weicht aus), Teile ohne Kachel aus den gespeicherten Pixeln.
        /// </summary>
        public static (Point Osd, Point? Media) Resolve(AppConfig cfg, SnapPosition sp, double mediaHeight)
        {
            var osd = new Point(sp.X, sp.Y);
            Point? media = sp.MediaX.HasValue && sp.MediaY.HasValue ? new Point(sp.MediaX.Value, sp.MediaY.Value) : null;
            if (!HasTile(sp)) return (osd, media);

            bool block = IsBlock(cfg, sp);
            var tmp = JsonSerializer.Deserialize<AppConfig>(JsonSerializer.Serialize(cfg)) ?? new AppConfig();
            if (!block) tmp.OsdLayout = "separate"; // jeder Teil an seiner eigenen Stelle
            SetPlace(tmp, sp, block);
            tmp.SnapIndependent = false;
            var (o, m) = Placement.Layout(tmp, mediaHeight, osdYields: true);
            return (block || IsTile(sp.OsdTile) ? o.TopLeft : osd, block || IsTile(sp.MediaTile) ? m.TopLeft : media);
        }

        /// <summary>
        /// Position als aktuellen Platz übernehmen (Halten des Profil-Hotkeys). Teile mit Kachel werden zur Kachel-Auswahl
        /// (bleibt bei jedem Auflösungswechsel richtig), Teile ohne Kachel zur eigenen Position. „Zusammen“ mit zwei
        /// verschiedenen Stellen: beide genau an ihrer Stelle (snap_independent), Pixel frisch berechnet.
        /// </summary>
        public static void ApplyTo(AppConfig c, SnapPosition sp, Func<double> mediaHeight)
        {
            c.SnapIndependent = false;
            if (IsBlock(c, sp) || c.OsdLayout != "combined")
            {
                SetPlace(c, sp, IsBlock(c, sp));
                return;
            }

            var (osd, media) = Resolve(c, sp, HasTile(sp) ? mediaHeight() : 0);
            c.OsdX = (int)Math.Round(osd.X);
            c.OsdY = (int)Math.Round(osd.Y);
            c.OsdCornerPreset = "custom";
            if (media is { } mp)
            {
                c.MediaOsdX = (int)Math.Round(mp.X);
                c.MediaOsdY = (int)Math.Round(mp.Y);
                c.MediaCornerPreset = "custom";
                c.SnapIndependent = true; // sonst klebt eins der beiden am anderen
            }
            else if (c.OsdFollowsMedia())
            {
                // Nur eine Stelle im Punkt: sie gilt für den Anker (hier das Flyout)
                c.MediaOsdX = c.OsdX;
                c.MediaOsdY = c.OsdY;
                c.MediaCornerPreset = "custom";
            }
        }

        /// <summary>Kachel bzw. Pixel je Teil als Platz in die Config schreiben.</summary>
        private static void SetPlace(AppConfig c, SnapPosition sp, bool block)
        {
            if (block)
            {
                c.OsdCornerPreset = c.MediaCornerPreset = sp.OsdTile!;
                c.OsdMonitor = c.MediaMonitor = sp.OsdDevice ?? "";
                c.CombinedAnchor = Placement.CombinedAnchorFor(c.MediaCombinedSide, sp.OsdTile!);
                return;
            }
            if (IsTile(sp.OsdTile))
            {
                c.OsdCornerPreset = sp.OsdTile!;
                c.OsdMonitor = sp.OsdDevice ?? "";
            }
            else
            {
                c.OsdCornerPreset = "custom";
                c.OsdX = sp.X;
                c.OsdY = sp.Y;
            }
            if (IsTile(sp.MediaTile))
            {
                c.MediaCornerPreset = sp.MediaTile!;
                c.MediaMonitor = sp.MediaDevice ?? "";
            }
            else if (sp.MediaX.HasValue && sp.MediaY.HasValue)
            {
                c.MediaCornerPreset = "custom";
                c.MediaOsdX = sp.MediaX;
                c.MediaOsdY = sp.MediaY;
            }
        }

        /// <summary>
        /// Pixel aller Positionen mit Kachel an den aktuellen Bildschirmaufbau angleichen (Start und jeder Auflösungswechsel),
        /// damit auch alles, was Pixel liest (Einrasten beim Ziehen, Tooltip), stimmt. Änderungen stehen im Protokoll.
        /// </summary>
        public static void Refresh(AppConfig c, double mediaHeight)
        {
            for (int i = 0; i < c.SnapPositions.Count; i++)
            {
                var sp = c.SnapPositions[i];
                if (!HasTile(sp)) continue;
                var (osd, media) = Resolve(c, sp, mediaHeight);
                bool block = IsBlock(c, sp);
                if (block || IsTile(sp.OsdTile))
                {
                    int x = (int)Math.Round(osd.X), y = (int)Math.Round(osd.Y);
                    if (x != sp.X || y != sp.Y) Logger.Info($"  Position {i + 1} (OSD): {sp.X},{sp.Y} → {x},{y} aus Kachel {sp.OsdTile} berechnet");
                    (sp.X, sp.Y) = (x, y);
                }
                if ((block || IsTile(sp.MediaTile)) && media is { } mp)
                {
                    int x = (int)Math.Round(mp.X), y = (int)Math.Round(mp.Y);
                    if (x != sp.MediaX || y != sp.MediaY) Logger.Info($"  Position {i + 1} (Flyout): {sp.MediaX},{sp.MediaY} → {x},{y} aus Kachel {sp.MediaTile ?? sp.OsdTile} berechnet");
                    (sp.MediaX, sp.MediaY) = (x, y);
                }
            }
        }
    }
}
