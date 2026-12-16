using System.Windows;
using KnobFlyout.Config;

namespace KnobFlyout.Osd
{
    /// <summary>
    /// Positionen (OSD, Media-Flyout, Daueranzeige, gespeicherte Positionen) bei einem neuen Bildschirmaufbau übertragen.
    /// Die Umrechnung (Placement.Remap) ist nicht umkehrbar: Ein Vollbild-Spiel mit eigener Auflösung oder ein kurz
    /// abgemeldeter Monitor ließ Positionen hin und zurück wandern (z. B. auf den Hauptbildschirm). Deshalb merkt sich
    /// AppConfig.LayoutMemory je Aufbau die Werte beim Verlassen (Left) und nach dem Betreten (Entered): Kommt ein bekannter
    /// Aufbau zurück und wurde eine Position seitdem nicht verändert, gilt wieder genau der Wert von damals.
    /// Jede Übertragung steht im Protokoll.
    /// </summary>
    internal static class PositionMemory
    {
        /// <summary>Alle Positionen der Config: Schlüssel → [x, y].</summary>
        public static Dictionary<string, int[]> Read(AppConfig c)
        {
            var d = new Dictionary<string, int[]>();
            void Add(string key, int? x, int? y) { if (x != null && y != null) d[key] = new[] { x.Value, y.Value }; }
            Add("osd", c.OsdX, c.OsdY);
            Add("media", c.MediaOsdX, c.MediaOsdY);
            Add("keep", c.MediaKeepX, c.MediaKeepY);
            foreach (var sp in c.SnapPositions)
            {
                // Teile mit Kachel werden nicht umgerechnet, sondern aus Kachel + Bildschirm berechnet (SnapPoints.Refresh)
                if (!SnapPoints.IsTile(sp.OsdTile)) Add("snap:" + sp.Id, sp.X, sp.Y);
                if (!SnapPoints.IsTile(sp.MediaTile)) Add("snapmedia:" + sp.Id, sp.MediaX, sp.MediaY);
            }
            return d;
        }

        private static void Write(AppConfig c, Dictionary<string, int[]> d)
        {
            if (d.TryGetValue("osd", out var o)) (c.OsdX, c.OsdY) = (o[0], o[1]);
            if (d.TryGetValue("media", out var m)) (c.MediaOsdX, c.MediaOsdY) = (m[0], m[1]);
            if (d.TryGetValue("keep", out var k)) (c.MediaKeepX, c.MediaKeepY) = (k[0], k[1]);
            foreach (var sp in c.SnapPositions)
            {
                if (d.TryGetValue("snap:" + sp.Id, out var s)) (sp.X, sp.Y) = (s[0], s[1]);
                if (d.TryGetValue("snapmedia:" + sp.Id, out var sm)) (sp.MediaX, sp.MediaY) = (sm[0], sm[1]);
            }
        }

        /// <summary>Name fürs Protokoll: „OSD“, „Flyout“, „Daueranzeige“, „Position 2 (OSD)“ …</summary>
        private static string Label(AppConfig c, string key)
        {
            if (key == "osd") return "OSD";
            if (key == "media") return "Flyout";
            if (key == "keep") return "Daueranzeige";
            int colon = key.IndexOf(':');
            int index = c.SnapPositions.FindIndex(s => s.Id == key[(colon + 1)..]) + 1;
            return $"Position {index} ({(key.StartsWith("snapmedia:") ? "Flyout" : "OSD")})";
        }

        /// <summary>Positionen vom Aufbau c.ScreenLayout auf currentRefs übertragen (ScreenLayout setzt der Aufrufer).</summary>
        public static void Remap(AppConfig c, List<MonitorArea> current, List<ScreenRef> currentRefs)
        {
            string oldKey = Placement.LayoutKey(c.ScreenLayout), newKey = Placement.LayoutKey(currentRefs);
            var old = Placement.FromRefs(c.ScreenLayout);
            var before = Read(c);
            c.LayoutMemory.TryGetValue(oldKey, out var oldMem);
            c.LayoutMemory.TryGetValue(newKey, out var newMem);
            Logger.Info($"Bildschirmaufbau geändert: {Placement.Describe(c.ScreenLayout)} → {Placement.Describe(currentRefs)}"
                + (newMem != null ? " (schon bekannt)" : ""));

            var after = new Dictionary<string, int[]>();
            foreach (var (key, v) in before)
            {
                // seit dem Betreten des alten Aufbaus unverändert (also nicht von Hand verschoben) und der neue Aufbau ist bekannt
                bool untouched = oldMem != null && oldMem.Entered.TryGetValue(key, out var entered) && entered[0] == v[0] && entered[1] == v[1];
                string how;
                if (untouched && newMem != null && newMem.Left.TryGetValue(key, out var back))
                {
                    after[key] = back;
                    how = "wiederhergestellt";
                }
                else
                {
                    var p = Placement.Remap(new Point(v[0], v[1]), old, current);
                    after[key] = new[] { (int)Math.Round(p.X), (int)Math.Round(p.Y) };
                    how = "umgerechnet";
                }
                var n = after[key];
                Logger.Info($"  {Label(c, key)}: {v[0]},{v[1]} → {n[0]},{n[1]} {how}"
                    + (Placement.OnAnyMonitor(n[0], n[1], current) ? "" : " – liegt auf keinem Bildschirm"));
            }

            var now = DateTime.UtcNow;
            var leaving = oldMem ?? new LayoutMemory();
            leaving.Left = before;
            leaving.At = now;
            c.LayoutMemory[oldKey] = leaving;
            var entering = newMem ?? new LayoutMemory();
            entering.Entered = after;
            entering.At = now;
            c.LayoutMemory[newKey] = entering;
            foreach (var stale in c.LayoutMemory.OrderByDescending(kv => kv.Value.At).Skip(AppConfig.MaxLayoutMemory).Select(kv => kv.Key).ToList())
                c.LayoutMemory.Remove(stale);

            Write(c, after);
        }
    }
}
