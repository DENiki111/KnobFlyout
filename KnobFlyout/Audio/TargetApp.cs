using System.Diagnostics;
using KnobFlyout.Config;
using KnobFlyout.Media;
using KnobFlyout.Profiles;

namespace KnobFlyout.Audio
{
    /// <summary>
    /// Auswahl im Lautstärke-OSD: geregelte Apps in Startreihenfolge, die gewählte (Index), wie man wählt (target_app_osd)
    /// und die Namen dazu (Video-Tabs: ihr Titel).
    /// </summary>
    public sealed record TargetSelection(IReadOnlyList<string> Apps, int Index, string Mode, IReadOnlyList<string>? Labels = null);

    /// <summary>
    /// Ziel-App (target_app, „Nur eine App steuern“): Regelt der Knopf gerade mehrere Apps des aktiven Profils, regelt er nur
    /// die gewählte. Seit einmal mehrere gleichzeitig liefen, gehen auch Flyout, Skip-Hotkeys und Play/Pause-Taste an ihre
    /// Media-Session, bis die App beendet ist oder das Profil wechselt. Gewählt wird per Hotkey, im OSD und im Flyout.
    /// Eine neu startende App wird Ziel (target_app_new "new") oder die Auswahl bleibt ("keep").
    /// Video-Tabs: Kennt die Browser-Erweiterung in einem Browser spielende Videos, zählt jedes als eigene App
    /// („firefox.exe#Verbindung:Tab“) – Windows kennt je Browser nur das zuletzt gestartete Video, die Erweiterung jeden Tab.
    /// Für so ein Ziel gehen Lautstärke (YouTubeBridge.PreferredTab), Play/Pause, Skip und Flyout (MediaController.ShowTab) an den Tab.
    /// </summary>
    public sealed class TargetAppTracker : IDisposable
    {
        private const int TickMs = 500;

        private readonly SessionVolumeController _audio;
        private readonly MediaController _media;
        private readonly YouTubeBridge? _bridge;
        private readonly object _lock = new();
        private readonly TargetAppState _state = new();
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private System.Threading.Timer? _timer;
        private AppConfig _cfg = new();
        private long _cfgStamp;
        private int _busy;
        private volatile bool _routesMedia;
        private volatile string? _snap; // Ziel ohne Lock (die Bridge fragt es unter ihrem eigenen Lock ab)

        /// <summary>Ziel hat gewechselt (App, true = von selbst: neu gestartete App bzw. alte beendet). Läuft auf einem Hintergrund-Thread.</summary>
        public event Action<string, bool>? Changed;

        public TargetAppTracker(SessionVolumeController audio, MediaController media, YouTubeBridge? bridge = null)
        {
            _audio = audio;
            _media = media;
            _bridge = bridge;
        }

        public static bool IsOn(AppConfig cfg) => cfg.TargetApp && !cfg.LiteMode;

        /// <summary>Eingeschaltet (für den Hotkey und die Quellen im Flyout; der Tastatur-Hook fragt das bei jedem Druck ab).</summary>
        public bool On => _on;
        private volatile bool _on;

        /// <summary>Play/Pause-Taste und Skip gehen gerade an die Ziel-App (der Tastatur-Hook fragt das bei jedem Druck ab).</summary>
        public bool RoutesMedia => _routesMedia;

        /// <summary>Video-Tab-Ziel: „firefox.exe#3:12“ → App „firefox.exe“, Tab „3:12“.</summary>
        public static string BaseApp(string key) => key.Split('#')[0];
        public static string? TabOf(string key) => key.IndexOf('#') is int i and >= 0 ? key[(i + 1)..] : null;

        /// <summary>Beim Start und nach jeder Config-Änderung: läuft nur, solange eingeschaltet (nicht im Lite-Modus).</summary>
        public void Apply(AppConfig cfg)
        {
            lock (_lock)
            {
                _cfg = cfg;
                _cfgStamp = 0;
                _on = IsOn(cfg);
                if (!_on)
                {
                    _timer?.Dispose();
                    _timer = null;
                    _state.Reset(null);
                    _routesMedia = false;
                    _snap = null;
                    return;
                }
                _timer ??= new System.Threading.Timer(_ => Tick(), null, 0, TickMs);
            }
        }

        private void Tick()
        {
            if (Interlocked.Exchange(ref _busy, 1) == 1) return;
            try
            {
                AppConfig cfg;
                lock (_lock)
                {
                    if (_timer == null) return;
                    if (ConfigManager.ChangedSince(ref _cfgStamp)) _cfg = ConfigManager.Load();
                    cfg = _cfg;
                }
                if (!IsOn(cfg)) return;
                Observe(cfg, Candidates(cfg, _audio.GetTargets(cfg)));
                UpdateRoutes();
            }
            catch (Exception ex)
            {
                Logger.Error($"Ziel-App: {ex.Message}");
            }
            finally
            {
                Interlocked.Exchange(ref _busy, 0);
            }
        }

        private void UpdateRoutes() => _routesMedia = TabTarget() != null || MediaTarget() != null;

        private static List<string> Names(IEnumerable<AudioSessionInfo> sessions) => sessions.Select(s => s.ProcessName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        /// <summary>Geregelte Apps; ein Browser mit spielenden Videos (Browser-Erweiterung) zählt je Video-Tab einmal.</summary>
        private List<string> Candidates(AppConfig cfg, IEnumerable<AudioSessionInfo> sessions)
        {
            var names = Names(sessions);
            if (_bridge == null || !cfg.YoutubeBridge || !cfg.MediaSourcesTabs) return names; // „Browser-Videos einzeln“ aus: ein Eintrag je Browser
            var result = new List<string>();
            foreach (var name in names)
            {
                string? browser = YouTubeBridge.BrowserOf(name);
                var tabs = browser == null ? null : _bridge.Tabs(browser).Where(t => t.Playing && t.Controllable).ToList(); // Erweiterung ab 1.3
                if (tabs == null || tabs.Count == 0) result.Add(name);
                else result.AddRange(tabs.Select(t => name + "#" + t.Key));
            }
            return result;
        }

        /// <summary>Neuer Stand der geregelten Apps; meldet ein von selbst gewechseltes Ziel.</summary>
        private void Observe(AppConfig cfg, List<string> apps)
        {
            string? changed;
            lock (_lock)
            {
                if (_state.Profile != cfg.ActiveProfile) _state.Reset(cfg.ActiveProfile);
                changed = _state.Observe(_clock.Elapsed.TotalSeconds, apps, cfg.TargetAppNew != "keep", Alive);
                _snap = _state.Target;
            }
            if (changed != null)
            {
                Logger.Info($"Ziel-App: {Describe(changed)} (neu gestartet)");
                Changed?.Invoke(changed, true);
            }
        }

        /// <summary>Für das Protokoll: Video-Tabs ohne Titel (nur Seite), damit dort keine Videotitel landen.</summary>
        private string Describe(string key) => TabOf(key) is { } tab ? $"{BaseApp(key)}, Tab {tab} ({_bridge?.FindTab(tab)?.Site ?? "?"})" : key;

        /// <summary>Läuft die App noch (Audio-Session in beliebigem Zustand oder Media-Session) bzw. besteht der Video-Tab noch?</summary>
        private bool Alive(string app)
        {
            if (TabOf(app) is { } tab) return _bridge?.FindTab(tab) != null;
            if (_audio.GetSessions().Any(s => string.Equals(s.ProcessName, app, StringComparison.OrdinalIgnoreCase))) return true;
            return _media.GetSources().Any(s => AutoProfileWatcher.MediaMatches(s, app));
        }

        /// <summary>
        /// Knopf (SessionVolumeController): Regelt er gerade mehrere Apps (bzw. Video-Tabs) und ist eine davon das Ziel, nur deren
        /// Sessions (bei einem Tab die des Browsers; welcher Tab, sagt PreferredTab der Bridge). Sonst unverändert.
        /// </summary>
        public List<AudioSessionInfo> Narrow(AppConfig cfg, List<AudioSessionInfo> targets)
        {
            if (!IsOn(cfg)) return targets;
            var names = Candidates(cfg, targets);
            Observe(cfg, names);
            string? target;
            lock (_lock) target = _state.Target;
            // Video-Tab als Ziel, der Browser wird gerade ohne Tab gemeldet (Video kurz angehalten): dieselbe App
            bool present = target != null && (names.Contains(target, StringComparer.OrdinalIgnoreCase)
                || (TabOf(target) != null && names.Contains(BaseApp(target), StringComparer.OrdinalIgnoreCase)));
            if (names.Count < 2 || target == null || !present) return targets;
            string app = BaseApp(target);
            return targets.Where(t => string.Equals(t.ProcessName, app, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        /// <summary>Bridge: Tab, den der Knopf in diesem Browser regeln soll (nur bei einem Video-Tab als Ziel). Ohne Lock.</summary>
        public string? PreferredTab(string browser)
        {
            string? target = _snap;
            if (!_on || target == null || TabOf(target) is not { } tab) return null;
            return YouTubeBridge.BrowserOf(BaseApp(target)) == browser ? tab : null;
        }

        /// <summary>Für das OSD: mehrere geregelte Apps und eine davon ist das Ziel (sonst null).</summary>
        public TargetSelection? Selection(AppConfig cfg)
        {
            if (!IsOn(cfg)) return null;
            var names = Candidates(cfg, _audio.GetTargets(cfg));
            List<string> apps;
            int index;
            lock (_lock)
            {
                apps = _state.Ordered(names);
                index = _state.Target == null ? -1 : apps.FindIndex(a => string.Equals(a, _state.Target, StringComparison.OrdinalIgnoreCase));
            }
            if (apps.Count < 2 || index < 0) return null;
            return new TargetSelection(apps, index, cfg.TargetAppOsd, apps.Select(Label).ToList());
        }

        /// <summary>Name in Pills und im OSD: Video-Tab = sein Titel (sonst die Seite), App = Prozessname ohne „.exe“.</summary>
        private string Label(string key)
        {
            if (TabOf(key) is { } tab && _bridge?.FindTab(tab) is { } t) return t.Title.Trim().Length > 0 ? t.Title.Trim() : t.Site;
            string app = BaseApp(key);
            return app.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? app[..^4] : app;
        }

        public string? Target
        {
            get { lock (_lock) return _state.Target; }
        }

        /// <summary>Nächste (dir +1) bzw. vorige (−1) geregelte App wird Ziel; liefert das neue Ziel.</summary>
        public string? Cycle(AppConfig cfg, int dir)
        {
            if (!IsOn(cfg)) return null;
            var names = Candidates(cfg, _audio.GetTargets(cfg));
            Observe(cfg, names);
            string? target;
            lock (_lock)
            {
                target = _state.Cycle(names, dir);
                _snap = _state.Target;
            }
            if (target != null) Picked(target);
            return target;
        }

        /// <summary>Diese App bzw. dieser Video-Tab wird Ziel (Pill im OSD, Quelle im Flyout); nur, wenn sie noch läuft.</summary>
        public bool Select(AppConfig cfg, string app)
        {
            if (!IsOn(cfg)) return false;
            app = Canonical(cfg, app);
            if (!Alive(app)) return false;
            lock (_lock)
            {
                if (_state.Profile != cfg.ActiveProfile) _state.Reset(cfg.ActiveProfile);
                _state.Select(app);
                _snap = _state.Target;
            }
            Picked(app);
            return true;
        }

        /// <summary>Browser ohne Tab gewählt, die Erweiterung kennt aber spielende Videos dort: das zuletzt gestartete (so heißt der Eintrag in der Liste).</summary>
        private string Canonical(AppConfig cfg, string app)
        {
            if (TabOf(app) != null || _bridge == null || !cfg.YoutubeBridge || !cfg.MediaSourcesTabs || YouTubeBridge.BrowserOf(app) is not { } browser) return app;
            var latest = _bridge.Tabs(browser).Where(t => t.Playing && t.Controllable).OrderBy(t => t.PlayingSince).LastOrDefault();
            return latest == null ? app : app + "#" + latest.Key;
        }

        /// <summary>Quelle im Flyout gewählt: gehört sie zu einer laufenden App des Profils (bzw. ist ein Video-Tab davon), wird diese Ziel.</summary>
        public string? SelectSource(AppConfig cfg, MediaSource source)
        {
            if (!IsOn(cfg)) return null;
            var apps = ProfileApps(cfg);
            string? app;
            if (source.TabKey is { } tab)
            {
                var browser = _bridge?.FindTab(tab)?.Browser;
                app = apps.FirstOrDefault(a => browser != null && YouTubeBridge.BrowserOf(a) == browser) is { } proc ? proc + "#" + tab : null;
            }
            else app = apps.FirstOrDefault(a => AutoProfileWatcher.MediaMatches(source, a));
            return app != null && Select(cfg, app) ? Target : null;
        }

        private void Picked(string app)
        {
            UpdateRoutes();
            Logger.Info($"Ziel-App gewählt: {Describe(app)}");
        }

        /// <summary>Laufende Apps des aktiven Profils mit Audio-Session (egal ob sie gerade spielen).</summary>
        private List<string> ProfileApps(AppConfig cfg)
        {
            if (!cfg.Profiles.TryGetValue(cfg.ActiveProfile ?? "", out var assigned)) return new();
            var apps = assigned.Select(a => a.ToLowerInvariant()).Where(a => a.Length > 0).ToList();
            var exc = cfg.Exclude.Select(e => e.ToLowerInvariant()).ToList();
            return Names(_audio.GetSessions().Where(s => apps.Any(a => s.ProcessName.Contains(a)) && !exc.Any(e => s.ProcessName.Contains(e))));
        }

        /// <summary>Media-Session der Ziel-App, solange Flyout, Skip und Play/Pause ihr gehören (sonst null; bei einem Video-Tab ebenfalls null, siehe TabTarget).</summary>
        public MediaSource? MediaTarget()
        {
            string? target;
            lock (_lock)
            {
                if (_timer == null || !_state.Established) return null;
                target = _state.Target;
            }
            if (target == null || TabOf(target) != null) return null;
            return _media.GetSources().FirstOrDefault(s => AutoProfileWatcher.MediaMatches(s, target));
        }

        /// <summary>Video-Tab der Ziel-App (Schlüssel der Bridge), solange Flyout, Skip und Play/Pause ihm gehören und er besteht; sonst null.</summary>
        public string? TabTarget()
        {
            string? target;
            lock (_lock)
            {
                if (_timer == null || !_state.Established) return null;
                target = _state.Target;
            }
            return target != null && TabOf(target) is { } tab && _bridge?.FindTab(tab) != null ? tab : null;
        }

        public void Dispose()
        {
            lock (_lock)
            {
                _on = false;
                _snap = null;
                _timer?.Dispose();
                _timer = null;
            }
        }
    }

    /// <summary>
    /// Zustand der Ziel-App, rein rechnerisch (Zeit wird übergeben, damit testbar). Als neu gestartet gilt eine App, die vorher
    /// mindestens NewAfterSeconds nicht zu den geregelten gehörte (kurze Stopps wie Titelwechsel zählen nicht).
    /// </summary>
    public sealed class TargetAppState
    {
        public const double NewAfterSeconds = 10;

        private readonly Dictionary<string, double> _lastSeen = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _order = new(); // Startreihenfolge, zuletzt gestartete hinten
        private List<string> _current = new();
        private bool _primed;

        public string? Profile { get; private set; }
        public string? Target { get; private set; }

        /// <summary>Es liefen schon mehrere Apps gleichzeitig (oder es wurde gewählt): Das Ziel gilt auch für Flyout, Skip und Play/Pause.</summary>
        public bool Established { get; private set; }

        public void Reset(string? profile)
        {
            Profile = profile;
            Target = null;
            Established = false;
            _primed = false;
            _lastSeen.Clear();
            _order.Clear();
            _current = new();
        }

        private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        /// <summary>Apps in Startreihenfolge.</summary>
        public List<string> Ordered(IEnumerable<string> apps)
        {
            var list = apps.ToList();
            var ordered = _order.Where(o => list.Any(a => Same(a, o))).ToList();
            ordered.AddRange(list.Where(a => !ordered.Any(o => Same(a, o))));
            return ordered;
        }

        // „firefox.exe#1:2“ (Video-Tab) gehört zur App „firefox.exe“
        private static string Family(string key) => key.Split('#')[0];
        private static bool IsTab(string key) => key.Contains('#');
        private bool SeenRecently(string key, double now) => _lastSeen.TryGetValue(key, out var t) && now - t <= NewAfterSeconds;

        /// <summary>
        /// Dieselbe App, nur anders gemeldet: Browser ohne bzw. mit Video-Tab (Video kurz angehalten, Firefox gibt aber weiter Ton aus;
        /// oder die Erweiterung meldet das schon laufende Video erst jetzt). Das ist kein Neustart.
        /// Ein anderes Video desselben Browsers (Stream läuft, Tutorial startet) ist dagegen einer.
        /// </summary>
        private bool SameAppRenamed(string app, double now, IReadOnlyCollection<string> apps)
        {
            string family = Family(app);
            bool OtherTab(string key) => IsTab(key) && !Same(key, app) && Same(Family(key), family);
            if (!IsTab(app)) return _lastSeen.Any(kv => OtherTab(kv.Key) && now - kv.Value <= NewAfterSeconds);
            return SeenRecently(family, now) && !_lastSeen.Any(kv => OtherTab(kv.Key) && now - kv.Value <= NewAfterSeconds) && !apps.Any(OtherTab);
        }

        /// <summary>
        /// Ein Durchlauf mit den Apps, die der Knopf gerade regeln würde. Liefert das neue Ziel, wenn es sich dadurch geändert hat.
        /// alive: läuft die App noch (auch pausiert)? Ein pausiertes Ziel bleibt Ziel, bis die App beendet ist oder zwei andere spielen.
        /// Browser ↔ Video-Tab desselben Browsers zählt als dieselbe App: das Ziel wird still umbenannt, nichts wird gemeldet.
        /// </summary>
        public string? Observe(double now, IReadOnlyCollection<string> apps, bool newBecomesTarget, Func<string, bool>? alive)
        {
            string? started = null;
            foreach (var app in apps)
            {
                bool fresh = !_lastSeen.TryGetValue(app, out var seen) || now - seen > NewAfterSeconds;
                if (fresh)
                {
                    _order.RemoveAll(o => Same(o, app));
                    _order.Add(app);
                    if (_primed && !SameAppRenamed(app, now, apps)) started = app; // mehrere zugleich: die letzte
                }
                _lastSeen[app] = now;
            }
            foreach (var (app, seen) in _lastSeen.ToList())
            {
                if (now - seen <= NewAfterSeconds) continue;
                _lastSeen.Remove(app);
                _order.RemoveAll(o => Same(o, app));
            }
            _current = Ordered(apps);
            bool wasPrimed = _primed;
            _primed = true;
            string? before = Target;
            if (_current.Count >= 2) Established = true;

            // Ziel gilt als dabei, wenn es selbst oder (Video-Tab ↔ Browser) dieselbe App gerade geregelt wird
            bool InCurrent(string app) => _current.Any(c => Same(c, app) || (IsTab(app) && !IsTab(c) && Same(c, Family(app))));
            if (Target != null && !InCurrent(Target) && !_lastSeen.ContainsKey(Target) && alive?.Invoke(Target) != true)
            {
                Target = null; // App beendet
                Established = _current.Count >= 2;
            }
            if (started != null && newBecomesTarget && wasPrimed) Target = started;
            // Ziel „Browser“, die Erweiterung meldet jetzt seine Videos: das zuletzt gestartete davon (dieselbe App)
            if (Target != null && !IsTab(Target) && _current.LastOrDefault(c => IsTab(c) && Same(Family(c), Target)) is { } tab) Target = tab;
            if (Target == null || (_current.Count >= 2 && !InCurrent(Target)))
                Target = _current.Count == 0 ? Target : newBecomesTarget ? _current[^1] : _current[0];

            if (Target == null || (before != null && Same(before, Target))) return null;
            // nur umbenannt (Browser ↔ eins seiner Videos): kein Wechsel, das Flyout bleibt, wie es ist
            if (before != null && Same(Family(before), Family(Target)) && (!IsTab(before) || !IsTab(Target))) return null;
            return Target;
        }

        /// <summary>Nächste bzw. vorige der Apps wird Ziel.</summary>
        public string? Cycle(IReadOnlyCollection<string> apps, int dir)
        {
            var list = Ordered(apps);
            if (list.Count == 0) return null;
            int index = Target == null ? -1 : list.FindIndex(a => Same(a, Target));
            int next = index < 0 ? (dir >= 0 ? 0 : list.Count - 1) : ((index + dir) % list.Count + list.Count) % list.Count;
            Target = list[next];
            if (list.Count >= 2) Established = true;
            return Target;
        }

        public void Select(string app)
        {
            Target = app;
            Established = true;
        }
    }
}
