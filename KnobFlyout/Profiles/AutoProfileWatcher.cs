using System.Diagnostics;
using KnobFlyout.Audio;
using KnobFlyout.Config;
using KnobFlyout.Media;

namespace KnobFlyout.Profiles
{
    /// <summary>
    /// Automatischer Profilwechsel (auto_profile): Spielt eine zugewiesene App neu los, wird ihr Profil aktiv.
    /// Die zuletzt gestartete App gewinnt, endet die Wiedergabe, bleibt das Profil. Ein Wechsel per Profil-Hotkey
    /// hält also, bis wieder eine App neu losspielt. Was beim Einschalten schon spielt, löst nichts aus.
    /// Auslöser "sound": Pegel der Audio-Sessions (kurze Töne wie Benachrichtigungen zählen nicht),
    /// "media": Windows-Media-Sessions (wie im Media-Flyout),
    /// "priority" (Medien-Priorität): Medien haben Vorrang vor einem startenden Spiel; ist die Medienquelle länger als
    /// auto_profile_inactive_s pausiert, wechselt es zum laufenden Spiel, spielt sie wieder, zurück (auto_profile_return).
    /// </summary>
    public sealed class AutoProfileWatcher : IDisposable
    {
        private const int TickMs = 250;
        private const float Audible = 0.001f;          // Pegel ab ca. −60 dB zählt als Ton
        private const double SoundStartSeconds = 1.5;   // so lange hörbar, bis die App als „spielt“ zählt
        private const double MediaStartSeconds = 0.5;
        private const double GapSeconds = 1.0;          // kürzere Lücken unterbrechen das nicht (Sprache, Schnitte)
        private const double SoundStopSeconds = 10;     // so lange still = gestoppt (ruhige Stellen, Pausen zwischen Titeln)
        private const double MediaStopSeconds = 3;      // Titelwechsel, Werbung, kurzes Puffern

        private readonly SessionVolumeController _audio;
        private readonly MediaController _media;
        private readonly Action<string, string> _switch; // (Profil, App)
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly object _lock = new();
        private readonly AutoProfileState _state = new();
        private readonly MediaPriorityState _priority = new();
        private System.Threading.Timer? _timer;
        private AppConfig? _cfg;
        private long _cfgStamp;
        private int _busy;

        public AutoProfileWatcher(SessionVolumeController audio, MediaController media, Action<string, string> switchTo)
        {
            _audio = audio;
            _media = media;
            _switch = switchTo;
        }

        /// <summary>Beim Start und nach jeder Config-Änderung: läuft nur, solange eingeschaltet (nicht im Lite-Modus).</summary>
        public void Apply(AppConfig cfg)
        {
            bool on = cfg.AutoProfile && !cfg.LiteMode;
            lock (_lock)
            {
                if (!on)
                {
                    _timer?.Dispose();
                    _timer = null;
                    _state.Reset(null);
                    return;
                }
                _cfg = cfg;
                _cfgStamp = 0; // beim nächsten Durchlauf frisch lesen
                if (_state.Mode != cfg.AutoProfileSource) _state.Reset(cfg.AutoProfileSource);
                _timer ??= new System.Threading.Timer(_ => Tick(), null, TickMs, TickMs);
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
                    cfg = _cfg!;
                }
                if (!cfg.AutoProfile || cfg.LiteMode) return;
                if (cfg.AutoProfileSource == "priority")
                {
                    var playing = PlayingMedia(cfg);
                    var games = Games(cfg);
                    MediaPriorityState.Start? pick;
                    lock (_lock)
                    {
                        if (_state.Mode != cfg.AutoProfileSource) { _state.Reset(cfg.AutoProfileSource); _priority.Reset(); }
                        pick = _priority.Step(_clock.Elapsed.TotalSeconds, playing, games,
                            Math.Clamp(cfg.AutoProfileInactiveSeconds, 1, 600), cfg.AutoProfileReturn);
                    }
                    if (pick != null)
                    {
                        Logger.Info($"Medien-Priorität: {(pick.Value.IsMedia ? "Medienquelle" : "Spiel")} {pick.Value.App} → Profil {pick.Value.Profile}");
                        if (pick.Value.Profile != cfg.ActiveProfile) _switch(pick.Value.Profile, pick.Value.App);
                    }
                    return;
                }
                bool media = cfg.AutoProfileSource == "media";
                var heard = media ? PlayingMedia(cfg) : AudibleApps(cfg);
                AutoProfileState.Start? start;
                lock (_lock)
                {
                    if (_state.Mode != cfg.AutoProfileSource) _state.Reset(cfg.AutoProfileSource);
                    start = _state.Step(_clock.Elapsed.TotalSeconds, heard,
                        media ? MediaStartSeconds : SoundStartSeconds, media ? MediaStopSeconds : SoundStopSeconds, GapSeconds);
                }
                if (start != null && start.Value.Profile != cfg.ActiveProfile) _switch(start.Value.Profile, start.Value.App);
            }
            catch (Exception ex)
            {
                Logger.Error($"AutoProfile: {ex.Message}");
            }
            finally
            {
                Interlocked.Exchange(ref _busy, 0);
            }
        }

        /// <summary>Zugewiesene Apps, die gerade hörbar Ton ausgeben (je Prozessname, mehrere Sessions zählen zusammen).</summary>
        private List<(string App, string Profile)> AudibleApps(AppConfig cfg)
        {
            var result = new List<(string App, string Profile)>();
            var exc = cfg.Exclude.Select(e => e.ToLowerInvariant()).ToList();
            foreach (var s in _audio.GetSessions())
            {
                string name = s.ProcessName;
                if (result.Any(r => r.App == name) || exc.Any(e => name.Contains(e))) continue;
                float peak;
                try { peak = s.Control.AudioMeterInformation.MasterPeakValue; }
                catch { continue; }
                if (peak < Audible) continue;
                var profile = ProfileOf(cfg, p => name.Contains(p));
                if (profile != null) result.Add((name, profile));
            }
            return result;
        }

        /// <summary>
        /// Zugewiesene Spiele, die hörbar Ton ausgeben (Art „games“ laut AppClassifier: Namenslisten, Spiele-Ordner, Spieleliste von
        /// Windows). Apps mit Media-Session (Browser, Musik) zählen nicht, sie sind die Medienquellen.
        /// </summary>
        private List<(string App, string Profile)> Games(AppConfig cfg)
        {
            var result = new List<(string App, string Profile)>();
            var exc = cfg.Exclude.Select(e => e.ToLowerInvariant()).ToList();
            var sources = _media.GetSources();
            foreach (var s in _audio.GetSessions())
            {
                string name = s.ProcessName;
                if (result.Any(r => r.App == name) || exc.Any(e => name.Contains(e))) continue;
                if (sources.Any(src => MediaMatches(src, name))) continue;
                float peak;
                try { peak = s.Control.AudioMeterInformation.MasterPeakValue; }
                catch { continue; }
                if (peak < Audible) continue;
                if (AppClassifier.Classify(name, AppClassifier.ExePath(s.ProcessId)) != "games") continue;
                var profile = ProfileOf(cfg, p => name.Contains(p));
                if (profile != null) result.Add((name, profile));
            }
            return result;
        }

        /// <summary>Zugewiesene Apps mit spielender Windows-Media-Session (Name wie in der Quellen-Leiste oder AppId).</summary>
        private List<(string App, string Profile)> PlayingMedia(AppConfig cfg)
        {
            var result = new List<(string App, string Profile)>();
            foreach (var source in _media.GetSources())
            {
                if (!source.IsPlaying) continue;
                string? app = null;
                var profile = ProfileOf(cfg, p => { if (!MediaMatches(source, p)) return false; app = p; return true; });
                if (profile != null && app != null && !result.Any(r => r.App == app)) result.Add((app, profile));
            }
            return result;
        }

        /// <summary>Profil (in Wechsel-Reihenfolge), dem eine passende App zugewiesen ist.</summary>
        private static string? ProfileOf(AppConfig cfg, Func<string, bool> matches)
        {
            foreach (var key in ProfileDefinitions.Keys(cfg))
            {
                if (!cfg.Profiles.TryGetValue(key, out var apps)) continue;
                if (apps.Any(a => a.Length > 0 && matches(a.ToLowerInvariant()))) return key;
            }
            return null;
        }

        /// <summary>Gehört die Media-Session zur zugewiesenen App (Prozessname)? „firefox.exe“ ↔ „Firefox“, „msedge.exe“ ↔ AppId „MSEdge“, „microsoft.media.player.exe“ ↔ „Media Player“.</summary>
        public static bool MediaMatches(MediaSource source, string app)
        {
            string name = app.Trim().ToLowerInvariant();
            if (name.EndsWith(".exe")) name = name[..^4];
            if (name.Length == 0) return false;
            string label = source.Label.ToLowerInvariant(), id = source.AppId.ToLowerInvariant();
            if (label.Contains(name) || id.Contains(name)) return true;
            static string Compact(string s) => new(s.Where(char.IsLetterOrDigit).ToArray());
            string compactLabel = Compact(label);
            return compactLabel.Length >= 3 && Compact(name).Contains(compactLabel);
        }

        public void Dispose()
        {
            lock (_lock)
            {
                _timer?.Dispose();
                _timer = null;
            }
        }
    }

    /// <summary>
    /// Zustand je App: hörbar seit (mit Lücken bis GapSeconds), „spielt“ ab startSeconds, gestoppt nach stopSeconds Stille.
    /// Der erste Durchlauf übernimmt, was schon spielt, ohne zu wechseln. Rein rechnerisch (Zeit wird übergeben), damit testbar.
    /// </summary>
    public sealed class AutoProfileState
    {
        public readonly record struct Start(string App, string Profile);

        private sealed class App
        {
            public double RunStart, LastHeard;
            public bool Playing;
        }

        private readonly Dictionary<string, App> _apps = new(StringComparer.OrdinalIgnoreCase);
        private bool _primed;

        public string? Mode { get; private set; }

        public void Reset(string? mode)
        {
            Mode = mode;
            _apps.Clear();
            _primed = false;
        }

        /// <summary>Ein Durchlauf: liefert die App, die gerade neu losgespielt hat (mehrere zugleich: die letzte), sonst null.</summary>
        public Start? Step(double now, IReadOnlyCollection<(string App, string Profile)> heard, double startSeconds, double stopSeconds, double gapSeconds)
        {
            Start? started = null;
            foreach (var (name, profile) in heard)
            {
                if (!_apps.TryGetValue(name, out var app))
                {
                    app = new App { RunStart = now, LastHeard = double.NegativeInfinity };
                    _apps[name] = app;
                }
                if (now - app.LastHeard > gapSeconds) app.RunStart = now;
                app.LastHeard = now;
                if (!_primed)
                {
                    app.Playing = true; // spielt schon beim Einschalten: kein Wechsel
                    continue;
                }
                if (!app.Playing && now - app.RunStart >= startSeconds)
                {
                    app.Playing = true;
                    started = new Start(name, profile);
                }
            }
            _primed = true;

            foreach (var (name, app) in _apps.ToList())
                if (now - app.LastHeard > stopSeconds) _apps.Remove(name); // gestoppt: nächstes Losspielen zählt neu
            return started;
        }
    }

    /// <summary>
    /// Medien-Priorität (auto_profile_source "priority"), rein rechnerisch (Zeit wird übergeben, damit testbar):
    /// Spielt eine Medienquelle, bleibt ihr Profil, auch wenn ein Spiel startet. Ist sie länger als inactiveSeconds pausiert,
    /// wechselt es zum laufenden Spiel (zuletzt gestartetes). Spielt sie wieder (mindestens MediaStartSeconds), zurück zu ihr,
    /// wenn returnToMedia an ist oder kein Spiel mehr läuft. Gewechselt wird nur, wenn sich das Ziel ändert (kein Hin und Her:
    /// kurze Lücken zählen nicht, Spiele zählen erst nach GameStartSeconds und enden nach GameStopSeconds Stille).
    /// Der erste Durchlauf übernimmt den Stand ohne Wechsel.
    /// </summary>
    public sealed class MediaPriorityState
    {
        public readonly record struct Start(string App, string Profile, bool IsMedia);

        public const double MediaStartSeconds = 0.5;
        public const double GameStartSeconds = 1.5;
        public const double GameStopSeconds = 10;
        public const double GapSeconds = 1.0;

        private sealed class Run
        {
            public string Profile = "";
            public double RunStart, Last;
        }

        private readonly Dictionary<string, Run> _media = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Run> _games = new(StringComparer.OrdinalIgnoreCase);
        private (string App, string Profile, bool IsMedia)? _target;
        private bool _primed;

        public void Reset()
        {
            _media.Clear();
            _games.Clear();
            _target = null;
            _primed = false;
        }

        private void Track(Dictionary<string, Run> runs, double now, IReadOnlyCollection<(string App, string Profile)> heard)
        {
            foreach (var (app, profile) in heard)
            {
                // beim ersten Durchlauf läuft es schon „lange“: zählt sofort, ohne Wechsel
                if (!runs.TryGetValue(app, out var r))
                    runs[app] = r = _primed ? new Run { RunStart = now, Last = double.NegativeInfinity } : new Run { RunStart = now - 3600, Last = now };
                if (now - r.Last > GapSeconds) r.RunStart = now;
                r.Last = now;
                r.Profile = profile;
            }
        }

        public Start? Step(double now, IReadOnlyCollection<(string App, string Profile)> media, IReadOnlyCollection<(string App, string Profile)> games,
            double inactiveSeconds, bool returnToMedia)
        {
            Track(_media, now, media);
            Track(_games, now, games);
            foreach (var key in _media.Where(kv => now - kv.Value.Last > inactiveSeconds).Select(kv => kv.Key).ToList()) _media.Remove(key);
            foreach (var key in _games.Where(kv => now - kv.Value.Last > GameStopSeconds).Select(kv => kv.Key).ToList()) _games.Remove(key);

            // spielt gerade (lückenlos seit mindestens MediaStartSeconds) bzw. noch nicht länger als inactiveSeconds pausiert
            var playingNow = _media.Where(kv => now - kv.Value.Last <= GapSeconds && now - kv.Value.RunStart >= MediaStartSeconds)
                .OrderByDescending(kv => kv.Value.RunStart).Select(kv => (kv.Key, kv.Value.Profile)).FirstOrDefault();
            var activeMedia = _media.OrderByDescending(kv => kv.Value.RunStart).Select(kv => (kv.Key, kv.Value.Profile)).FirstOrDefault();
            var game = _games.Where(kv => now - kv.Value.RunStart >= GameStartSeconds)
                .OrderByDescending(kv => kv.Value.RunStart).Select(kv => (kv.Key, kv.Value.Profile)).FirstOrDefault();

            (string App, string Profile, bool IsMedia)? desired = null;
            if (_target is { IsMedia: true } t)
            {
                if (activeMedia.Key != null) desired = playingNow.Key != null ? (playingNow.Key, playingNow.Profile, true) : (t.App, t.Profile, true);
                else if (game.Key != null) desired = (game.Key, game.Profile, false);
            }
            else if (_target is { IsMedia: false } g)
            {
                bool gameRunning = game.Key != null;
                if (playingNow.Key != null && (returnToMedia || !gameRunning)) desired = (playingNow.Key, playingNow.Profile, true);
                else if (gameRunning) desired = (game.Key!, game.Profile, false);
            }
            else if (playingNow.Key != null) desired = (playingNow.Key, playingNow.Profile, true);
            else if (game.Key != null) desired = (game.Key, game.Profile, false);

            if (!_primed)
            {
                _primed = true;
                _target = desired; // was beim Einschalten schon läuft: kein Wechsel
                return null;
            }
            if (desired == null || (_target is { } cur && cur.App == desired.Value.App && cur.IsMedia == desired.Value.IsMedia)) return null;
            _target = desired;
            return new Start(desired.Value.App, desired.Value.Profile, desired.Value.IsMedia);
        }
    }
}
