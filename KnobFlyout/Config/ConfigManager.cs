using System.IO;
using System.Text.Json;
using KnobFlyout.Profiles;

namespace KnobFlyout.Config
{
    /// <summary>
    /// Entspricht load_config()/save_config() aus knob_service.py: config.json liegt neben der exe,
    /// Zugriff ist per Lock abgesichert.
    ///
    /// Schutz vor Datenverlust: Ist die Datei gerade leer/defekt/gesperrt (z. B. weil sie
    /// kopiert oder im Editor gespeichert wird), wird die zuletzt gültige Config geliefert und
    /// NICHT auf Standardwerte zurückgefallen. Solange die Datei nicht lesbar ist, wird sie auch
    /// nicht überschrieben. Gespeichert wird atomar (temp-Datei + Austausch).
    /// </summary>
    public static class ConfigManager
    {
        private static readonly string ConfigFile = Path.Combine(AppContext.BaseDirectory, "config.json");
        private static readonly object Lock = new();

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = true,
        };

        private static string? _lastGoodJson;
        private static bool _diskUnreadable;
        private static string? _lastError;

        /// <summary>
        /// Hat sich config.json seit dem gemerkten Stand geändert (Zeitstempel + Größe)? Merkt sich den neuen Stand.
        /// Für regelmäßige Abfragen: Lesen und Parsen nur, wenn wirklich etwas gespeichert wurde.
        /// </summary>
        public static bool ChangedSince(ref long stamp)
        {
            long now;
            try
            {
                var fi = new FileInfo(ConfigFile);
                now = fi.Exists ? fi.LastWriteTimeUtc.Ticks ^ (fi.Length << 40) : 0;
            }
            catch { return true; } // im Zweifel neu lesen
            if (now == stamp && now != 0) return false;
            stamp = now;
            return true;
        }

        public static AppConfig Load()
        {
            lock (Lock)
            {
                if (!File.Exists(ConfigFile))
                {
                    _diskUnreadable = false;
                    return FromLastGoodOrDefault();
                }

                string json;
                try
                {
                    using var fs = new FileStream(ConfigFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    using var sr = new StreamReader(fs);
                    json = sr.ReadToEnd();
                }
                catch (Exception ex)
                {
                    return Fail($"load_config (lesen): {ex.Message}");
                }

                if (string.IsNullOrWhiteSpace(json))
                    return Fail("load_config: Datei ist leer (wird vermutlich gerade geschrieben)");

                try
                {
                    var cfg = Parse(json);
                    _lastKeep = string.Join("|", cfg.MediaKeepApps);
                    // Kennungen der gespeicherten Positionen (ältere ohne Kennung bekommen sie beim nächsten Speichern: dann kein Vergleich)
                    _lastSnaps = cfg.SnapPositions.All(s => s.Id.Length > 0) ? cfg.SnapPositions.Select(s => s.Id).ToList() : null;
                    _lastGoodJson = json;
                    _diskUnreadable = false;
                    _lastError = null;
                    return cfg;
                }
                catch (Exception ex)
                {
                    BackupBroken(json);
                    return Fail($"load_config (JSON): {ex.Message}");
                }
            }
        }

        public static void Save(AppConfig cfg)
        {
            lock (Lock)
            {
                if (_diskUnreadable)
                {
                    Logger.Error("save_config übersprungen: config.json ist gerade nicht lesbar (wird nicht überschrieben)");
                    return;
                }

                try
                {
                    // Diagnose: wer ändert die Liste der Daueranzeige? (Meldung 18.11.: per Hotkey entfernt, danach wieder drin)
                    string keep = string.Join("|", cfg.MediaKeepApps);
                    if (_lastKeep != null && keep != _lastKeep) Logger.Info($"Daueranzeige-Liste gespeichert: [{keep.Replace("|", ", ")}] von {Caller()}");
                    _lastKeep = keep;
                    // Diagnose: gespeicherte Positionen dazugekommen oder verschwunden? (Meldung: „werden manchmal gelöscht“)
                    cfg.EnsureSnapIds();
                    var snaps = cfg.SnapPositions.Select(s => s.Id).ToList();
                    if (_lastSnaps != null && !snaps.SequenceEqual(_lastSnaps))
                    {
                        var gone = _lastSnaps.Where(id => !snaps.Contains(id)).Select(id => _lastSnaps.IndexOf(id) + 1).ToList();
                        int added = snaps.Count(id => !_lastSnaps.Contains(id));
                        Logger.Info($"Gespeicherte Positionen: {_lastSnaps.Count} → {snaps.Count}"
                            + (gone.Count > 0 ? $", entfernt: Nr. {string.Join(", ", gone)}" : "") + (added > 0 ? $", neu: {added}" : "")
                            + $" von {Caller()}");
                    }
                    _lastSnaps = snaps;
                    var json = JsonSerializer.Serialize(cfg, JsonOptions);
                    var tmp = ConfigFile + ".tmp";
                    File.WriteAllText(tmp, json);
                    File.Move(tmp, ConfigFile, true);
                    _lastGoodJson = json;
                }
                catch (Exception ex)
                {
                    Logger.Error($"save_config: {ex.Message}");
                }
            }
        }

        /// <summary>
        /// Lesen, ändern und speichern in einem Zug (unter derselben Sperre wie Load/Save): Wer so nur seine Felder ändert,
        /// überschreibt keine Änderung, die eine andere Stelle zwischen dessen Laden und Speichern gemacht hat. Beispiel: Der
        /// Profil-Hotkey lud die Config, der eigene Hotkey auf derselben Taste schaltete die Daueranzeige um, dann speicherte
        /// der Profilwechsel seinen alten Stand – die Daueranzeige war wieder an.
        /// </summary>
        public static AppConfig Update(Action<AppConfig> change)
        {
            lock (Lock)
            {
                var cfg = Load();
                change(cfg);
                Save(cfg);
                return cfg;
            }
        }

        private static string? _lastKeep; // Daueranzeige-Liste beim letzten Laden/Speichern (Diagnose)
        private static List<string>? _lastSnaps; // Kennungen der gespeicherten Positionen beim letzten Laden/Speichern (Diagnose)

        /// <summary>Wer gespeichert hat: die ersten Aufrufer außerhalb von ConfigManager (ohne Async-Hüllen), z. B. „App.RunHotkeyAction“.</summary>
        private static string Caller()
        {
            var names = new List<string>();
            foreach (var f in new System.Diagnostics.StackTrace(2, false).GetFrames() ?? Array.Empty<System.Diagnostics.StackFrame>())
            {
                var m = f.GetMethod();
                var type = m?.DeclaringType;
                if (m == null || type == null || type == typeof(ConfigManager)) continue;
                string owner = type.DeclaringType != null && type.Name.StartsWith('<') ? type.DeclaringType.Name : type.Name; // Async/Lambda → äußere Klasse
                string name = type.Name.StartsWith('<') && type.Name.IndexOf('>') > 1 ? type.Name[1..type.Name.IndexOf('>')] : m.Name;
                if (name is "MoveNext" or "Start" || owner.StartsWith("AsyncTaskMethodBuilder") || owner.StartsWith("Dispatcher")) continue;
                names.Add($"{owner}.{name}");
                if (names.Count == 3) break;
            }
            return names.Count > 0 ? string.Join(" < ", names) : "?";
        }

        private static AppConfig Parse(string json)
        {
            var cfg = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions) ?? new AppConfig();
            ProfileDefinitions.EnsureList(cfg); // Profil-Liste anlegen + je Profil eine App-Liste
            cfg.EnsureLayouts(); // je Design ein Aufbau, Werte älterer Versionen übernehmen
            return cfg;
        }

        /// <summary>Liefert immer eine frische Kopie (Aufrufer verändern die Config).</summary>
        private static AppConfig FromLastGoodOrDefault()
        {
            if (_lastGoodJson != null)
            {
                try { return Parse(_lastGoodJson); }
                catch { /* fällt auf Default zurück */ }
            }
            var fresh = new AppConfig();
            fresh.EnsureLayouts();
            return fresh;
        }

        private static AppConfig Fail(string message)
        {
            _diskUnreadable = true;
            if (message != _lastError)
            {
                _lastError = message;
                Logger.Error(message);
            }
            return FromLastGoodOrDefault();
        }

        private static void BackupBroken(string json)
        {
            try { File.WriteAllText(ConfigFile + ".broken", json); }
            catch { }
        }
    }
}
