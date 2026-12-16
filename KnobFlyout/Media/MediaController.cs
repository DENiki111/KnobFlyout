using System.Collections.Concurrent;
using System.IO;
using Windows.ApplicationModel;
using Windows.Media.Control;

namespace KnobFlyout.Media
{
    public sealed class MediaInfo
    {
        public string Title = "";
        public string Artist = "";
        public bool IsPlaying;
        public byte[]? Thumbnail;

        /// <summary>Lesbarer Name der aktiven Quelle (z.B. "Spotify", "Firefox") und, falls Windows eins liefert, deren Logo.</summary>
        public string AppName = "";
        public byte[]? AppLogo;

        // Zeitleiste (Fortschrittsbalken). Position gilt zum Zeitpunkt PositionStamp.
        public bool HasTimeline;
        public bool CanSeek;
        public TimeSpan Duration;
        public TimeSpan Position;
        public DateTimeOffset PositionStamp = DateTimeOffset.Now;

        // "..."-Menü
        public bool ShuffleEnabled;
        public bool ShuffleActive;
        public bool RepeatEnabled;
        public int RepeatMode; // 0 = aus, 1 = Titel, 2 = Liste
    }

    /// <summary>Leichtgewichtige Zeitleisten-Abfrage (ohne Cover/Titel), für das regelmäßige Nachsynchronisieren.</summary>
    public readonly record struct MediaTimeline(TimeSpan Duration, TimeSpan Position, DateTimeOffset Stamp);

    /// <summary>Eine auswählbare Quelle in der Quellen-Leiste (z.B. "Spotify", "Edge").</summary>
    public sealed class MediaSource
    {
        public required GlobalSystemMediaTransportControlsSession Session { get; init; }
        public required string Label { get; init; }
        public required string AppId { get; init; }
        public bool IsPlaying { get; init; }

        /// <summary>Video-Tab der Browser-Erweiterung (Schlüssel der Bridge); null = Windows-Media-Session. Nur in GetDisplaySources.</summary>
        public string? TabKey { get; init; }
    }

    /// <summary>
    /// Kapselt die Windows-GSMTC-API (GlobalSystemMediaTransportControlsSessionManager) –
    /// dieselbe Schnittstelle, über die ModernFlyouts sein Media-Flyout speist. Liefert
    /// Titel/Interpret/Cover der gerade aktiven Wiedergabe-App (Spotify, Browser, VLC, …) und
    /// erlaubt Play/Pause/Weiter/Zurück, unabhängig von der per-App-Lautstärke.
    /// </summary>
    public sealed class MediaController : IDisposable
    {
        private GlobalSystemMediaTransportControlsSessionManager? _manager;
        private GlobalSystemMediaTransportControlsSession? _session;
        private TimeSpan _timelineStart; // StartTime der Zeitleiste der aktuellen Session (meist 0)

        // Zuletzt von uns gesetzte Position (Sprung per Knopf/Hotkey/Leiste). Viele Quellen (z.B. Firefox)
        // melden nach einem Sprung KEINE neue Position - die Zeitleiste bliebe auf dem alten Stand, und der
        // nächste Sprung würde vom alten Stand aus gerechnet (hebt den ersten wieder auf: "geht nur einmal").
        // Deshalb gilt unsere Position, solange die Quelle nichts Neueres (spätere LastUpdatedTime) meldet.
        private (TimeSpan Pos, DateTimeOffset Stamp)? _manualPos;
        private string? _manualApp;
        // Zuletzt gültige Zeitleiste (für Quellen, die beim Puffern nach einem Sprung kurz Dauer 0 melden).
        private (string App, MediaTimeline Timeline, DateTimeOffset ReadAt)? _lastGood;

        /// <summary>Feuert bei Titel-/Wiedergabe-Wechsel. Läuft auf einem WinRT-Callback-Thread, Aufrufer muss ggf. auf den UI-Thread wechseln.</summary>
        public event Action? Changed;

        /// <summary>Ein Programm mit Media-Session kam dazu, ging, spielt oder pausiert (Daueranzeige). Läuft ebenfalls auf einem WinRT-Callback-Thread.</summary>
        public event Action? SourcesChanged;

        // Alle Sessions, nicht nur die gezeigte: Die Daueranzeige muss merken, wenn ein anderes Programm losspielt.
        private readonly List<GlobalSystemMediaTransportControlsSession> _watched = new();

        public async Task InitializeAsync()
        {
            try
            {
                _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
                // Nur automatisch auf eine andere App wechseln, wenn gerade keine gültige Auswahl besteht (Start,
                // oder die gewählte App wurde geschlossen). Eine manuelle Auswahl per SwitchTo() bleibt sonst bestehen,
                // auch wenn Windows kurz eine andere Session als "aktuell" meldet (z.B. weil ein Video kurz anspielt) -
                // das war der Grund, warum Umschalten in der Quellen-Leiste vorher sofort wieder rückgängig gemacht wurde.
                _manager.CurrentSessionChanged += (_, _) => Revalidate();
                _manager.SessionsChanged += (_, _) =>
                {
                    WatchSessions();
                    // Neue Objekte für die Sessions: erst den Tabs der Erweiterung zuordnen (Vorschau beim Überfahren erkennen)
                    if (_bridge == null) SessionsChangedNow();
                    else
                        _ = Task.Run(async () =>
                        {
                            try
                            {
                                foreach (var x in SafeSessions()) await BindSessionAsync(x);
                                SessionsChangedNow();
                            }
                            catch (Exception ex) { Logger.Error($"Media: {ex.Message}"); }
                        });
                };
                WatchSessions();
                NewlyPlaying(); // Stand beim Start: was schon spielt, zählt nicht als „spielt los“
                UpdateSkipKeys();
                Rehook();
            }
            catch (Exception ex)
            {
                Logger.Error($"Media init: {ex.Message}");
            }
        }

        private void SessionsChangedNow()
        {
            var started = NewlyPlaying(); // neue Session spielt gleich (z. B. erstes Video im Browser)
            Revalidate();
            foreach (var s in started) FollowStarted(s);
            UpdateSkipKeys();
            SourcesChanged?.Invoke();
        }

        private List<GlobalSystemMediaTransportControlsSession> SafeSessions()
        {
            try { return _manager?.GetSessions().ToList() ?? new(); }
            catch { return new(); }
        }

        private void WatchSessions()
        {
            lock (_watched)
            {
                UnwatchSessions();
                try
                {
                    var sessions = _manager?.GetSessions();
                    if (sessions == null) return;
                    foreach (var s in sessions)
                    {
                        s.PlaybackInfoChanged += OnAnyPlayback;
                        _watched.Add(s);
                    }
                }
                catch (Exception ex)
                {
                    Logger.Error($"Media watch: {ex.Message}");
                }
            }
        }

        // Spielt je App (AppId) bei der letzten Prüfung – je App, weil Windows nach SessionsChanged neue Objekte für dieselben Sessions liefert
        private Dictionary<string, bool> _appPlaying = new();

        /// <summary>Apps, die seit der letzten Prüfung neu spielen (je App die spielende Session). Merkt sich den neuen Stand.</summary>
        private List<GlobalSystemMediaTransportControlsSession> NewlyPlaying()
        {
            var started = new List<GlobalSystemMediaTransportControlsSession>();
            try
            {
                var sessions = _manager?.GetSessions();
                if (sessions == null) return started;
                var now = new Dictionary<string, GlobalSystemMediaTransportControlsSession?>();
                foreach (var s in sessions)
                {
                    if (SafeAppId(s) is not { } id) continue;
                    bool playing = IsPlaying(s);
                    if (!now.TryGetValue(id, out var cur) || (cur == null && playing)) now[id] = playing ? s : null;
                }
                lock (_watched)
                {
                    foreach (var (id, s) in now)
                        if (s != null && !_appPlaying.GetValueOrDefault(id)) started.Add(s);
                    _appPlaying = now.ToDictionary(kv => kv.Key, kv => kv.Value != null);
                }
            }
            catch { /* Session schon weg: beim nächsten Mal */ }
            return started;
        }

        /// <summary>
        /// Eine andere Quelle spielt neu los, die gezeigte spielt nicht und wurde nicht per „Quelle wechseln“ gewählt: Das Flyout
        /// zeigt die neue (z. B. nach dem Start mit pausiertem Spotify läuft ein Video an). Bei „Nur eine App steuern“ nur, wenn
        /// sie zur Ziel-App gehört (sonst zeigte das Flyout etwas anderes als das, was Knopf und Tasten steuern).
        /// </summary>
        private void FollowStarted(GlobalSystemMediaTransportControlsSession started)
        {
            try
            {
                if (UserPicked || _tab != null) return;
                var shown = _session;
                string? id = SafeAppId(started);
                if (shown == null || id == null || SafeAppId(shown) == id || IsPlaying(shown)) return; // dieselbe App: Revalidate
                if (PreferredTab?.Invoke() is { } tab)
                {
                    // Ziel ist ein Video-Tab: nur, wenn dessen Browser losspielt
                    if (_bridge?.FindTab(tab) is { } t && Audio.YouTubeBridge.BrowserOf(FriendlyAppName(id)) == t.Browser) ShowTab(tab);
                    return;
                }
                if (PreferredSource?.Invoke() is { } target && SafeAppId(target) != id) return; // gehört nicht zur Ziel-App
                lock (_hookLock)
                {
                    if (!ReferenceEquals(_session, shown) || _tab != null) return; // inzwischen umgehängt
                    Attach(started);
                }
                Logger.Info($"Quelle spielt los, Flyout zeigt sie: {FriendlyAppName(id)}"); // ohne Titel
                GsmtcChanged();
            }
            catch (Exception ex)
            {
                Logger.Error($"Media follow: {ex.Message}");
            }
        }

        private void UnwatchSessions()
        {
            foreach (var s in _watched)
            {
                try { s.PlaybackInfoChanged -= OnAnyPlayback; }
                catch { /* Session schon weg */ }
            }
            _watched.Clear();
        }

        private void OnAnyPlayback(GlobalSystemMediaTransportControlsSession sender, PlaybackInfoChangedEventArgs args) =>
            AfterPreviewCheck(sender, AnyPlayback);

        private void AnyPlayback()
        {
            try { TouchSources(SplitSources()); } catch { /* nur Reihenfolge der Pills */ }
            var started = NewlyPlaying();
            Revalidate(); // z.B. ein anderer Firefox-Tab spielt los: dessen Session vertritt jetzt die App
            foreach (var s in started) FollowStarted(s);
            UpdateSkipKeys();
            SourcesChanged?.Invoke();
        }

        // Die Spul-Tasten gehören KnobFlyout nur, solange etwas spielt, und noch kurz danach; sonst gehen sie an die App im Vordergrund (z. B. ein Spiel).
        private const int SkipKeysGraceMs = 10_000;
        private volatile bool _anyPlaying;
        private long _skipKeysUntil;

        /// <summary>Etwas spielt, oder die letzte Pause bzw. der letzte Sprung ist höchstens 10 s her. Der Tastatur-Hook fragt das bei jedem Druck ab.</summary>
        public bool SkipKeysActive => _anyPlaying || Environment.TickCount64 < System.Threading.Volatile.Read(ref _skipKeysUntil);

        private void UpdateSkipKeys()
        {
            bool playing;
            try { playing = _manager?.GetSessions().Any(IsPlaying) == true; }
            catch { return; }
            if (_anyPlaying && !playing) KeepSkipKeys();
            _anyPlaying = playing;
            if (_skipExcludeTimer != null) RefreshSkipExcluded();
        }

        // ── Apps ohne Skip (media_skip_exclude): ist das Ziel der Skip-Hotkeys eine dieser Apps, springen sie nicht ──
        /// <summary>Namen wie in der Quellen-Leiste (von App gesetzt).</summary>
        public Func<IReadOnlyList<string>>? SkipExcluded { get; set; }
        private volatile bool _skipExcludedNow;
        private System.Threading.Timer? _skipExcludeTimer;

        /// <summary>Letzter Stand für den Tastatur-Hook, der selbst nichts bei Windows abfragen soll: Ziel der Skip-Hotkeys ist eine App ohne Skip.</summary>
        public bool SkipExcludedNow => _skipExcludedNow;

        /// <summary>
        /// Liste übernommen: Mit Einträgen wird der Stand jede Sekunde nachgerechnet (das Ziel wechselt auch ohne Meldung,
        /// z. B. 10 s nach einer Pause zur spielenden Quelle), ohne Einträge läuft nichts.
        /// </summary>
        public void ApplySkipExclude()
        {
            bool any = SkipExcluded?.Invoke() is { Count: > 0 };
            if (any && _skipExcludeTimer == null)
                _skipExcludeTimer = new System.Threading.Timer(_ => RefreshSkipExcluded(), null, 0, 1000);
            else if (!any && _skipExcludeTimer != null)
            {
                _skipExcludeTimer.Dispose();
                _skipExcludeTimer = null;
                _skipExcludedNow = false;
            }
            else if (any) RefreshSkipExcluded();
        }

        /// <summary>Ist das Ziel der Skip-Hotkeys (Ziel-App bzw. SkipTarget) gerade eine App ohne Skip? Rechnet frisch und merkt es für den Hook.</summary>
        public bool RefreshSkipExcluded()
        {
            bool excluded = false;
            try
            {
                if (SkipExcluded?.Invoke() is { Count: > 0 } names)
                {
                    string? tab = PreferredTab?.Invoke();
                    if (tab != null)
                        excluded = _bridge?.FindTab(tab) is { } t && IsListed(t.Browser, t.Browser, names);
                    else if (SkipTarget() is { } session && SafeAppId(session) is { } id)
                        excluded = IsListed(FriendlyAppName(id), id, names);
                }
            }
            catch { /* Session gerade weg: wie ohne Liste */ }
            _skipExcludedNow = excluded;
            return excluded;
        }

        /// <summary>Skip-Hotkey bei einer App ohne Skip mit „Titel wechseln“: nächster bzw. voriger Titel im Ziel der Skip-Hotkeys.</summary>
        public void SkipTrack(int dir)
        {
            KeepSkipKeys();
            string? tab = PreferredTab?.Invoke();
            if (tab != null && _bridge != null)
            {
                if (tab != _tab) ShowTab(tab);
                _bridge.Command(tab, dir > 0 ? "next" : "prev");
                return;
            }
            var session = SkipTarget();
            if (session == null) return;
            if (!ReferenceEquals(session, _session))
            {
                ShowSource(session);
                Changed?.Invoke();
            }
            _ = SafeCall(() => (dir > 0 ? session.TrySkipNextAsync() : session.TrySkipPreviousAsync()).AsTask());
        }

        private void KeepSkipKeys() => System.Threading.Volatile.Write(ref _skipKeysUntil, Environment.TickCount64 + SkipKeysGraceMs);

        private readonly object _hookLock = new();

        private void Rehook()
        {
            try
            {
                lock (_hookLock)
                {
                    var sessions = _manager?.GetSessions()?.ToList() ?? new();
                    var current = _manager?.GetCurrentSession();
                    // Die aktuelle Session als Objekt aus der Liste nehmen (GetCurrentSession liefert ein anderes Objekt
                    // für dieselbe Session), sonst erkennt Revalidate sie nicht wieder.
                    var next = current != null ? AppSession(sessions, SafeAppId(current)) ?? current : null;
                    // Windows nennt oft eine pausierte Session als aktuell (z. B. beim Start Spotify), während eine andere
                    // spielt (Video im Browser): dann die spielende zeigen.
                    if (next == null || !IsPlaying(next)) next = sessions.FirstOrDefault(IsPlaying) ?? next;
                    // Windows meldet oft gar keine "aktuelle" Session mehr, sobald ALLES pausiert
                    // ist (z.B. Spotify pausiert, sonst läuft nichts) - dann die erste verfügbare
                    // Session nehmen, statt das Flyout komplett zu verstecken. Das war der Grund,
                    // warum das Flyout beim Pausieren verschwand.
                    next ??= sessions.FirstOrDefault();
                    Attach(next);
                    UserPicked = false; // gezeigte Quelle war weg (bzw. Start)
                }
                GsmtcChanged();
            }
            catch (Exception ex)
            {
                Logger.Error($"Media rehook: {ex.Message}");
            }
        }

        /// <summary>
        /// Gezeigte Session noch da? Firefox legt für einen neuen Tab (oder eine neue Seite) eine neue Session mit derselben
        /// AppId an und verwirft die alte: Dann auf die neue Session derselben App wechseln, sonst kämen von ihr keine
        /// Meldungen und das Flyout erschiene nicht mehr. Spielt eine andere Session derselben App, während die gezeigte
        /// nicht spielt, vertritt die spielende die App (wie in der Quellen-Leiste). Ist die App weg: aktuelle Session.
        /// </summary>
        private void Revalidate()
        {
            bool changed = false, rehook = false;
            try
            {
                lock (_hookLock)
                {
                    if (_session == null) rehook = true;
                    else
                    {
                        var sessions = _manager?.GetSessions()?.ToList() ?? new();
                        bool present = sessions.Any(x => ReferenceEquals(x, _session));
                        bool playing = present && IsPlaying(_session);
                        var same = playing ? _session : AppSession(sessions, SafeAppId(_session));
                        if (same == null) rehook = true;
                        else if (!ReferenceEquals(same, _session) && (!present || IsPlaying(same)))
                        {
                            Attach(same);
                            changed = true;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"Media revalidate: {ex.Message}");
                return;
            }
            if (rehook) Rehook();
            else if (changed) GsmtcChanged();
        }

        /// <summary>Session dieser App aus der Liste, die spielende zuerst; null, wenn die App keine mehr hat.</summary>
        private GlobalSystemMediaTransportControlsSession? AppSession(List<GlobalSystemMediaTransportControlsSession> sessions, string? appId)
        {
            if (appId == null) return null;
            var same = sessions.Where(x => SafeAppId(x) == appId).ToList();
            return same.FirstOrDefault(IsPlaying) ?? same.FirstOrDefault();
        }

        private static string? SafeAppId(GlobalSystemMediaTransportControlsSession s)
        {
            try { return s.SourceAppUserModelId; }
            catch { return null; } // Session schon weg
        }

        /// <summary>Meldungen ab jetzt von dieser Session (die vorige abmelden).</summary>
        private void Attach(GlobalSystemMediaTransportControlsSession? session)
        {
            if (_session != null)
            {
                try
                {
                    _session.MediaPropertiesChanged -= OnPropsChanged;
                    _session.PlaybackInfoChanged -= OnPlaybackChanged;
                }
                catch { /* Session schon weg */ }
            }
            _session = session;
            // Ein gezeigter Video-Tab gilt nur zusammen mit der Session seines Browsers (sonst stünde der Tab mit Name und Logo
            // einer anderen App im Flyout, z. B. nachdem der Browser seine Session abgemeldet hat)
            if (_tab is { } shownTab && !(_bridge?.FindTab(shownTab)?.Browser is { } tabBrowser && session != null && SafeAppId(session) is { } sid
                && Audio.YouTubeBridge.BrowserOf(FriendlyAppName(sid)) == tabBrowser))
            {
                _tab = null;
                _tabSeen = null;
            }
            _shownTitle = null;
            _timelineTab = null;
            _shownPlaying = session != null && IsPlaying(session);
            _shownStoppedAt = 0;
            if (_session != null)
            {
                _session.MediaPropertiesChanged += OnPropsChanged;
                _session.PlaybackInfoChanged += OnPlaybackChanged;
            }
        }

        private void OnPropsChanged(GlobalSystemMediaTransportControlsSession sender, MediaPropertiesChangedEventArgs args) => ShownChanged(sender);

        /// <summary>Meldung der gezeigten Session: weitergeben, außer es ist eine Vorschau beim Überfahren auf YouTube.</summary>
        private void ShownChanged(GlobalSystemMediaTransportControlsSession sender) =>
            AfterPreviewCheck(sender, () => { if (!IsPreview(sender)) GsmtcChanged(); });

        /// <summary>Meldung von Windows: weitergeben, außer das Flyout zeigt gerade einen Video-Tab (dessen Meldungen kommen von der Bridge).</summary>
        private void GsmtcChanged()
        {
            if (_tab == null) Changed?.Invoke();
        }

        private void OnPlaybackChanged(GlobalSystemMediaTransportControlsSession sender, PlaybackInfoChangedEventArgs args)
        {
            AfterPreviewCheck(sender, () =>
            {
                if (ReferenceEquals(sender, _session))
                {
                    bool playing = IsPlaying(sender);
                    if (_shownPlaying && !playing) _shownStoppedAt = Environment.TickCount64; // gerade pausiert: Skip bleibt noch kurz hier
                    _shownPlaying = playing;
                }
                if (!IsPreview(sender)) GsmtcChanged();
            });
        }

        // Gezeigte Session: spielt sie, und wann hat sie zuletzt aufgehört (Skip-Hotkeys, siehe SkipTarget)
        private volatile bool _shownPlaying;
        private long _shownStoppedAt;

        public bool HasSession => _session != null || _tab != null;

        /// <summary>
        /// Entspricht ModernFlyouts' Quellen-Leiste: alle Apps mit einer aktiven GSMTC-Session (z.B. Spotify + Edge/YouTube gleichzeitig).
        /// Ein Eintrag pro App: Firefox meldet z. B. mehrere Sessions mit derselben AppId (mehrere Tabs/Fenster
        /// mit Medien) - die wären als doppelte, gleichzeitig „aktive“ Pills erschienen. Die abspielende Session vertritt die App.
        /// </summary>
        public List<MediaSource> GetSources()
        {
            var result = new List<MediaSource>();
            try
            {
                var sessions = _manager?.GetSessions();
                if (sessions == null) return result;

                foreach (var s in sessions)
                {
                    try
                    {
                        string appId = s.SourceAppUserModelId ?? "";
                        bool playing = s.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                        int existing = result.FindIndex(r => r.AppId == appId);
                        if (existing >= 0 && (result[existing].IsPlaying || !playing)) continue;

                        var source = new MediaSource
                        {
                            Session = s,
                            AppId = appId,
                            Label = FriendlyAppName(appId),
                            IsPlaying = playing,
                        };
                        if (existing >= 0) result[existing] = source;
                        else result.Add(source);
                    }
                    catch { /* einzelne Session übersprungen */ }
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"Media GetSources: {ex.Message}");
            }
            return result;
        }

        /// <summary>Gehört die Quelle zu einem Programm der Liste? Name wie in der Quellen-Leiste, Groß-/Kleinschreibung und „.exe“ egal, Teilname reicht.</summary>
        public static bool IsListed(MediaSource source, IEnumerable<string> names) => IsListed(source.Label, source.AppId, names);

        public static bool IsListed(string label, string appId, IEnumerable<string> names) => names.Any(n =>
        {
            string name = n.Trim();
            if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
            return name.Length > 0 && (label.Contains(name, StringComparison.OrdinalIgnoreCase) || appId.Contains(name, StringComparison.OrdinalIgnoreCase));
        });

        /// <summary>
        /// Ermittelt einen lesbaren App-Namen zur AppUserModelId. Reihenfolge:
        /// 1. Windows' eigene Namensauflösung (AppInfo) - funktioniert für die meisten paketierten
        ///    Apps und viele moderne Browser-Installationen zuverlässig mit dem echten Anzeigenamen.
        /// 2. Ist die Id ein Dateipfad/.exe (klassische Win32-Apps), der Dateiname ohne Endung.
        /// 3. Bekannte Teilstrings (Fallback für Sonderfälle, die AppInfo nicht auflöst).
        /// 4. Rohe Id gekürzt, als letzter Ausweg - nie eine lange Zahlenfolge unbeschnitten zeigen.
        /// </summary>
        public static string FriendlyAppName(string appId)
        {
            if (string.IsNullOrWhiteSpace(appId)) return "App";

            var displayName = DisplayNameCache.GetOrAdd(appId, ResolveDisplayName);
            if (displayName != null) return displayName;

            if (appId.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                var fileName = System.IO.Path.GetFileNameWithoutExtension(appId);
                if (fileName.Length > 0) return char.ToUpper(fileName[0]) + fileName[1..];
            }

            var id = appId.ToLowerInvariant();
            if (id.Contains("308046b0af4a39cb")) return "Firefox"; // Firefox nutzt diese feste Hash-ID als AppUserModelId
            if (id.Contains("spotify")) return "Spotify";
            if (id.Contains("msedge") || id.Contains("microsoftedge")) return "Edge";
            if (id.Contains("chrome")) return "Chrome";
            if (id.Contains("firefox")) return "Firefox";
            if (id.Contains("vivaldi")) return "Vivaldi";
            if (id.Contains("brave")) return "Brave";
            if (id.Contains("opera")) return "Opera";
            if (id.Contains("vlc")) return "VLC";
            if (id.Contains("wmplayer") || id.Contains("zune") || id.Contains("groove") || id.Contains("media.player")) return "Media Player";
            if (id.Contains("discord")) return "Discord";

            // Firefox meldet als AppUserModelId einen 16-stelligen Hex-Hash (z.B. "308046B0AF4A39CB",
            // aus dem Installationspfad abgeleitet) - Windows kann dazu keinen Namen auflösen.
            if (System.Text.RegularExpressions.Regex.IsMatch(appId, "^[0-9A-Fa-f]{16}$")) return "Firefox";

            // Rein hexadezimale IDs (Hash-AppUserModelIds, wie sie manche Browser vergeben) sagen
            // nichts aus: Dann ist es sehr wahrscheinlich ein Browser - den laufenden nennen.
            if (LooksLikeHash(appId)) return GuessRunningBrowser() ?? "Browser";

            int cut = id.IndexOfAny(new[] { '.', '_', '!' });
            if (cut > 0) return char.ToUpper(appId[0]) + appId[1..cut];

            return appId.Length > 10 ? appId[..10] + "…" : appId;
        }

        // Ergebnis der AppInfo-Abfrage pro AppId (auch "kein Treffer"), da FriendlyAppName bei jeder
        // Flyout-Aktualisierung für jede Quelle läuft und AppInfo bei Win32-Apps meist per WinRT-Exception scheitert.
        private static readonly ConcurrentDictionary<string, string?> DisplayNameCache = new();

        private static string? ResolveDisplayName(string appId)
        {
            try
            {
                var name = AppInfo.GetFromAppUserModelId(appId)?.DisplayInfo?.DisplayName;
                return string.IsNullOrWhiteSpace(name) ? null : name;
            }
            catch
            {
                // Kein Treffer (z.B. normale Win32-exe ohne registrierte AUMID) - weiter mit Fallbacks.
                return null;
            }
        }

        /// <summary>
        /// Wechselt die angezeigte/gesteuerte Session (Quellen-Leiste). Die physische Medientaste
        /// (ein globaler, nicht an eine App gebundener Tastendruck) entscheidet komplett Windows
        /// selbst, welche App sie trifft - unabhängig von unserer Auswahl, und reines Pausieren der
        /// alten Quelle allein reicht offenbar nicht, um das zuverlässig umzulenken. Stattdessen:
        /// die alte Quelle pausieren UND die neue direkt per TryPlayAsync starten - derselbe
        /// zuverlässige Weg, den auch der Play/Pause-Button im Flyout selbst nutzt (eine gezielte,
        /// pro-Session-COM-Anfrage statt der mehrdeutigen globalen Taste). Entspricht also einem
        /// "virtuellen Druck" auf den Play-Button der neu gewählten Quelle.
        /// </summary>
        public void SwitchTo(GlobalSystemMediaTransportControlsSession session)
        {
            if (session == null) return; // Beispiel-Quelle der Vorschau
            if (_tab != null && Bridge != null) Bridge.Command(_tab, "pause"); // gezeigter Video-Tab
            bool wasTab = _tab != null;
            _tab = null;
            if (ReferenceEquals(session, _session))
            {
                if (wasTab) Changed?.Invoke();
                return;
            }

            var previous = _session;
            if (previous != null) _ = SafeCall(() => previous.TryPauseAsync().AsTask());
            lock (_hookLock) Attach(session);
            _ = SafeCall(() => session.TryPlayAsync().AsTask());
            Changed?.Invoke();
        }

        /// <summary>Zeigt und steuert ab jetzt diese Session, ohne etwas zu pausieren oder zu starten (anders als SwitchTo).</summary>
        public void ShowSource(GlobalSystemMediaTransportControlsSession session)
        {
            if (session == null) return; // Beispiel-Quelle der Vorschau
            _tab = null;
            if (ReferenceEquals(session, _session)) return;
            lock (_hookLock) Attach(session);
        }

        /// <summary>„Nur eine App steuern“ an (von App gesetzt): Ein Klick auf eine Quelle wählt sie nur aus, statt umzuschalten.</summary>
        public Func<bool>? PickOnly { get; set; }

        /// <summary>Quelle im Flyout gewählt, während PickOnly gilt (App macht sie zur Ziel-App).</summary>
        public event Action<MediaSource>? SourcePicked;

        /// <summary>
        /// Klick auf eine Quelle (Quellen im Flyout): umschalten wie bisher (alte pausieren, neue starten) oder bei „Nur eine App
        /// steuern“ nur anzeigen und als Ziel wählen. Video-Tabs gibt es nur bei „Nur eine App steuern“ (GetDisplaySources).
        /// </summary>
        public void Pick(MediaSource source)
        {
            if (source.TabKey is { } tab)
            {
                ShowTab(tab);
                SourcePicked?.Invoke(source);
                return;
            }
            var session = source.Session;
            if (session == null) return; // Beispiel-Quelle der Vorschau
            if (PickOnly?.Invoke() != true)
            {
                SwitchTo(session);
                return;
            }
            if (!ReferenceEquals(session, _session) || _tab != null)
            {
                ShowSource(session);
                Changed?.Invoke();
            }
            SourcePicked?.Invoke(source);
        }

        // ── Video-Tabs der Browser-Erweiterung („Nur eine App steuern“) ─────────────────────────
        // Windows kennt je Browser nur das zuletzt gestartete Video. Die Erweiterung kennt jeden Tab: Ist einer gewählt,
        // zeigt das Flyout ihn (Titel, Vorschaubild, Zeitleiste von der Bridge) und Knöpfe, Leiste und Skip wirken auf ihn.

        private Audio.YouTubeBridge? _bridge;
        private volatile string? _tab;                                    // gezeigter Video-Tab (Schlüssel der Bridge)
        private (string Title, bool Playing, string? Art)? _tabSeen;      // zuletzt gemeldeter Stand (Changed nur bei Änderung)

        /// <summary>Browser-Erweiterung (von App gesetzt).</summary>
        public Audio.YouTubeBridge? Bridge
        {
            get => _bridge;
            set
            {
                if (_bridge != null) _bridge.TabsChanged -= OnBridgeTabs;
                _bridge = value;
                if (value != null) value.TabsChanged += OnBridgeTabs;
            }
        }

        /// <summary>Video-Tabs als eigene Quellen zeigen (bei „Nur eine App steuern“, von App gesetzt).</summary>
        public Func<bool>? SplitTabs { get; set; }

        /// <summary>„Nur eine App steuern“: Video-Tab der Ziel-App, an den die Skip-Hotkeys gehen (null = keiner). Von App gesetzt.</summary>
        public Func<string?>? PreferredTab { get; set; }

        /// <summary>Gezeigter Video-Tab (null = Windows-Session).</summary>
        public string? CurrentTab => _tab;

        /// <summary>
        /// Kennung der gezeigten Quelle für die Quellen-Leiste (Video-Tab: AppId des Browsers + „#“ + Tab). Zeigt das Flyout die
        /// Windows-Session eines Browsers, dessen Videos einzeln in der Leiste stehen, gilt der Tab mit diesem Video als gezeigt.
        /// </summary>
        public string? ShownId
        {
            get
            {
                string? appId = CurrentAppId;
                if (_tab is { } tab) return appId + "#" + tab;
                return appId != null && ShownSessionTab(appId) is { } key ? appId + "#" + key : appId;
            }
        }

        // Titel der gezeigten Windows-Session (aus GetInfoAsync), damit ShownId den passenden Video-Tab findet
        private volatile string? _shownTitle;

        // Zeitleiste der gezeigten Browser-Session kommt aus diesem Video-Tab (Windows meldet keine): Sprünge gehen dorthin
        private volatile string? _timelineTab;

        /// <summary>Die Zeitleiste der gezeigten Browser-Session kommt gerade aus dem Video-Tab (Sprünge gehen über die Erweiterung).</summary>
        public bool TimelineFromTab => _timelineTab != null;

        /// <summary>Video-Tab, der zur gezeigten Windows-Session eines Browsers gehört – nur wenn die Leiste dessen Tabs einzeln zeigt (wie SplitSources).</summary>
        private string? ShownSessionTab(string appId)
        {
            if (_bridge == null || SplitTabs?.Invoke() != true || SourceOptions?.Invoke().Tabs == false) return null;
            string? browser = Audio.YouTubeBridge.BrowserOf(FriendlyAppName(appId));
            if (browser == null || _bridge.Tabs(browser).Count(t => t.Controllable) < 2) return null;
            var session = _session;
            return _bridge.TabFor(browser, _shownTitle, session != null && IsPlaying(session));
        }

        /// <summary>Diesen Video-Tab zeigen und steuern; die Windows-Session des Browsers bleibt dahinter angemeldet.</summary>
        public void ShowTab(string key)
        {
            var tab = _bridge?.FindTab(key);
            if (tab == null || key == _tab) return;
            var browserSource = GetSources().FirstOrDefault(s => Audio.YouTubeBridge.BrowserOf(s.Label) == tab.Browser);
            if (browserSource != null && !ReferenceEquals(browserSource.Session, _session))
                lock (_hookLock) Attach(browserSource.Session);
            _tab = key;
            _tabSeen = (tab.Title, tab.Playing, tab.Art);
            Changed?.Invoke();
        }

        // Spielende Tabs und Titel aller Tabs bei der letzten Meldung der Bridge (Zuordnung Session ↔ Tab, Nachzug, wenn Windows'
        // Meldung als Vorschau galt)
        private HashSet<string> _tabsPlaying = new();
        private string _tabTitles = "";
        private readonly object _tabsSeenLock = new();

        /// <summary>Bridge meldet etwas: gezeigter Tab weg → zurück zur Windows-Session; Titel, Wiedergabe oder Bild geändert → Changed.</summary>
        private void OnBridgeTabs()
        {
            try { TouchSources(SplitSources()); } catch { /* nur Reihenfolge der Pills */ }
            // Ein Tab spielt neu los (jede Seite) oder ein Titel hat sich geändert: Sessions neu zuordnen (jetzt haben Session und Tab
            // denselben Titel). Spielt einer neu los und galt Windows' Meldung davor als Vorschau (Erweiterung langsamer als
            // PreviewSettleMs), jetzt nachholen – „spielt los“ auswerten und das Flyout zeigen, wenn es die Session dieses Browsers zeigt
            var bridge = _bridge;
            if (bridge != null)
            {
                var tabs = Audio.YouTubeBridge.Browsers.SelectMany(b => bridge.Tabs(b)).ToList();
                var playing = tabs.Where(t => t.Playing).ToList();
                string titles = string.Join("\n", tabs.Select(t => t.Key + "\t" + t.Title));
                List<Audio.YouTubeBridge.BrowserTab> started;
                bool retitled;
                lock (_tabsSeenLock)
                {
                    started = playing.Where(t => !_tabsPlaying.Contains(t.Key)).ToList();
                    _tabsPlaying = playing.Select(t => t.Key).ToHashSet();
                    retitled = titles != _tabTitles;
                    _tabTitles = titles;
                }
                if (started.Count > 0 || retitled)
                {
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            foreach (var x in SafeSessions()) await BindSessionAsync(x);
                            if (started.Count == 0) return;
                            AnyPlayback();
                            if (_tab == null && _session is { } shown && SafeAppId(shown) is { } sid
                                && started.Any(t => Audio.YouTubeBridge.BrowserOf(FriendlyAppName(sid)) == t.Browser))
                                GsmtcChanged();
                        }
                        catch (Exception ex) { Logger.Error($"Media: {ex.Message}"); }
                    });
                }
            }
            var key = _tab;
            if (key == null) return;
            var tab = _bridge?.FindTab(key);
            if (tab == null)
            {
                _tab = null;
                _tabSeen = null;
                Changed?.Invoke();
                return;
            }
            var seen = (tab.Title, tab.Playing, tab.Art);
            if (_tabSeen == seen) return;
            _tabSeen = seen;
            Changed?.Invoke();
        }

        /// <summary>
        /// Quellen für die Quellen-Leiste im Flyout: wie GetSources, bei „Nur eine App steuern“ aber ein Browser mit mehreren
        /// Video-Tabs (Erweiterung) als ein Eintrag je Tab (Name = Titel des Videos).
        /// </summary>
        public List<MediaSource> GetDisplaySources() => Limit(SplitSources());

        /// <summary>
        /// Anzahl (2–4), „Browser-Videos einzeln“, Minuten bis zum Ausblenden inaktiver Quellen und ob das nur für Browser-Tabs gilt
        /// (media_sources_max/_tabs/_idle/_idle_tabs, von App gesetzt).
        /// </summary>
        public Func<(int Max, bool Tabs, int IdleMinutes, bool IdleTabsOnly)>? SourceOptions { get; set; }

        /// <summary>
        /// Feste Quellen (media_sources_fixed, App-Namen wie in der Quellen-Leiste, von App gesetzt): stehen immer zum Wechseln
        /// da, zusätzlich zu „Höchstens“ und nie als inaktiv ausgeblendet (solange die App eine Media-Session hat).
        /// </summary>
        public Func<IReadOnlyList<string>>? FixedSources { get; set; }

        /// <summary>Quelle gehört zu einer festen Quelle (auch jeder Video-Tab eines festen Browsers).</summary>
        private bool IsFixed(MediaSource s, IReadOnlyList<string> fixedNames)
        {
            if (fixedNames.Count == 0) return false;
            if (IsListed(s, fixedNames)) return true;
            string app = FriendlyAppName(s.AppId.Split('#')[0]);
            return fixedNames.Any(f => f.Trim().Length > 0 && app.Contains(f.Trim().Replace(".exe", "", StringComparison.OrdinalIgnoreCase), StringComparison.OrdinalIgnoreCase));
        }

        // Je Quelle (AppId bzw. AppId#Tab): zuerst gesehen (eindeutig, bestimmt die Reihenfolge der Pills), zuletzt gespielt (Zeitpunkt,
        // an dem sie zuletzt spielte bzw. aufhörte), spielt gerade, seit wann sie spielt (unter mehreren spielenden gewinnt die zuletzt gestartete)
        private readonly Dictionary<string, (long First, long Last, bool Playing, long Started)> _seen = new();
        private readonly Dictionary<string, long> _gone = new(); // seit wann eine Quelle fehlt
        private long _lastFirst;
        // Kurz fehlende Quellen behalten ihren Platz (Firefox tauscht beim Video-Wechsel seine Session, Tabs laden neu)
        private const long GoneKeepMs = 30_000;

        /// <summary>Stand „zuletzt gespielt“ nachführen (bei jeder Wiedergabe-Meldung von Windows und der Bridge); Geschlossene fallen raus.</summary>
        private void TouchSources(List<MediaSource> sources)
        {
            long now = Environment.TickCount64;
            lock (_seen)
            {
                foreach (var s in sources)
                {
                    if (!_seen.TryGetValue(s.AppId, out var e))
                    {
                        // Neu: zuerst gesehen eindeutig in Listenreihenfolge (gleichzeitig aufgetauchte, z. B. zwei Tabs, tauschen sonst ihre Plätze)
                        _lastFirst = Math.Max(now, _lastFirst + 1);
                        e = (_lastFirst, 0L, false, 0L);
                    }
                    if (s.IsPlaying || e.Playing) e.Last = now; // spielt bzw. hat gerade aufgehört
                    if (s.IsPlaying && !e.Playing) e.Started = now;
                    e.Playing = s.IsPlaying;
                    _seen[s.AppId] = e;
                    _gone.Remove(s.AppId);
                }
                foreach (var key in _seen.Keys.Where(k => !sources.Any(s => s.AppId == k)).ToList())
                {
                    if (!_gone.TryGetValue(key, out long since))
                    {
                        _gone[key] = now;
                        var e = _seen[key];
                        if (e.Playing) e.Last = now;
                        e.Playing = false;
                        _seen[key] = e;
                    }
                    else if (now - since > GoneKeepMs)
                    {
                        _seen.Remove(key);
                        _gone.Remove(key);
                    }
                }
            }
        }

        /// <summary>Video-Tab oder Browser (für „Inaktive ausblenden: nur Browser-Tabs“).</summary>
        private static bool IsBrowserSource(MediaSource s) =>
            s.TabKey != null || BrowserNames.Any(b => s.Label.Contains(b, StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// Höchstens Max Quellen: spielende zuerst, dann die zuletzt gespielten; die gezeigte bleibt immer dabei.
        /// Angezeigt in der Reihenfolge, in der sie auftauchten (die Pills springen nicht herum).
        /// </summary>
        private List<MediaSource> Limit(List<MediaSource> sources)
        {
            TouchSources(sources);
            var options = SourceOptions?.Invoke();
            int max = Math.Clamp(options?.Max ?? 4, 2, 4);
            Dictionary<string, (long First, long Last, bool Playing, long Started)> seen;
            lock (_seen) seen = new(_seen);
            (long First, long Last, bool Playing, long Started) Of(MediaSource s) => seen.TryGetValue(s.AppId, out var e) ? e : (0, 0, false, 0);
            string? shownId = ShownId;
            IReadOnlyList<string> fixedNames = FixedSources?.Invoke() ?? Array.Empty<string>();
            var fixedOnes = sources.Where(s => IsFixed(s, fixedNames)).ToList(); // feste Quellen: immer dabei, zusätzlich
            // Lange nicht mehr gespielt (media_sources_idle): ausblenden, außer der gezeigten; bei „nur Browser-Tabs“ nur Tabs und Browser
            if (options?.IdleMinutes is int idle and > 0)
            {
                long now = Environment.TickCount64, limit = idle * 60_000L;
                bool tabsOnly = options.Value.IdleTabsOnly;
                sources = sources.Where(s => s.IsPlaying || s.AppId == shownId || fixedOnes.Contains(s) || (tabsOnly && !IsBrowserSource(s))
                    || now - (Of(s).Last > 0 ? Of(s).Last : Of(s).First) <= limit).ToList();
            }
            var ordered = sources.OrderBy(s => Of(s).First).ToList();
            var others = sources.Where(s => !fixedOnes.Contains(s)).ToList();
            if (others.Count <= max) return ordered;
            // spielende zuerst (zuletzt gestartete vorn), dann die zuletzt gespielten
            var keep = others.OrderByDescending(s => s.IsPlaying).ThenByDescending(s => s.IsPlaying ? Of(s).Started : Of(s).Last)
                .ThenByDescending(s => Of(s).First).Take(max).ToList();
            string? shown = shownId;
            if (shown != null && !keep.Any(s => s.AppId == shown) && others.FirstOrDefault(s => s.AppId == shown) is { } current)
                keep[^1] = current;
            keep.AddRange(fixedOnes);
            return ordered.Where(keep.Contains).ToList();
        }

        /// <summary>Wie GetSources; bei „Nur eine App steuern“ und „Browser-Videos einzeln“ ein Browser mit mehreren Video-Tabs als ein Eintrag je Tab.</summary>
        private List<MediaSource> SplitSources()
        {
            var sources = GetSources();
            if (_bridge == null || SplitTabs?.Invoke() != true || SourceOptions?.Invoke().Tabs == false) return sources;
            var result = new List<MediaSource>();
            foreach (var s in sources)
            {
                string? browser = Audio.YouTubeBridge.BrowserOf(s.Label);
                var tabs = browser == null ? null : _bridge.Tabs(browser).Where(t => t.Controllable).ToList(); // Erweiterung ab 1.3
                if (tabs == null || tabs.Count < 2)
                {
                    result.Add(s);
                    continue;
                }
                foreach (var t in tabs)
                {
                    string title = t.Title.Trim().Length > 0 ? t.Title.Trim() : t.Site;
                    result.Add(new MediaSource
                    {
                        Session = s.Session, AppId = s.AppId + "#" + t.Key, IsPlaying = t.Playing, TabKey = t.Key,
                        Label = title.Length > 18 ? title[..17].TrimEnd() + "…" : title,
                    });
                }
            }
            return result;
        }

        /// <summary>Pause-Punkt an einer Quelle der Leiste (auch Video-Tabs).</summary>
        public void PauseSource(MediaSource source)
        {
            if (source.TabKey is { } tab) _bridge?.Command(tab, "pause");
            else PauseSource(source.Session);
        }

        private static readonly System.Net.Http.HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(4) };
        private const int MaxArtBytes = 4_000_000;
        private static readonly TimeSpan ArtTimeout = TimeSpan.FromSeconds(4);
        private readonly Dictionary<string, byte[]?> _artCache = new();

        /// <summary>
        /// Vorschaubild eines Video-Tabs (Adresse von der Seite, z. B. YouTube-Vorschaubild oder das Standbild bei Jellyfin),
        /// zwischengespeichert; http(s) – ein eigener Jellyfin-Server läuft oft ohne https im Heimnetz. Nur Bilder, höchstens
        /// MaxArtBytes und ArtTimeout (auch fürs Lesen): Die Adresse kommt von der Webseite.
        /// </summary>
        private async Task<byte[]?> TabArtAsync(string? url)
        {
            if (url == null || !(url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("http://", StringComparison.OrdinalIgnoreCase))) return null;
            lock (_artCache) if (_artCache.TryGetValue(url, out var cached)) return cached;
            byte[]? data = null;
            try
            {
                using var cts = new System.Threading.CancellationTokenSource(ArtTimeout);
                using var response = await Http.GetAsync(url, System.Net.Http.HttpCompletionOption.ResponseHeadersRead, cts.Token);
                string? type = response.Content.Headers.ContentType?.MediaType;
                if (response.IsSuccessStatusCode && (type == null || type.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
                    && (response.Content.Headers.ContentLength ?? 0) <= MaxArtBytes)
                {
                    // selbst lesen und abbrechen, sobald es zu groß wird (ohne Längenangabe lädt ReadAsByteArrayAsync sonst alles)
                    await using var stream = await response.Content.ReadAsStreamAsync(cts.Token);
                    using var ms = new MemoryStream();
                    var buf = new byte[81920];
                    int n;
                    while ((n = await stream.ReadAsync(buf, cts.Token)) > 0)
                    {
                        if (ms.Length + n > MaxArtBytes) { ms.SetLength(0); break; }
                        ms.Write(buf, 0, n);
                    }
                    if (ms.Length > 0) data = ms.ToArray();
                }
            }
            catch (Exception ex)
            {
                Logger.Info($"Vorschaubild des Video-Tabs nicht geladen: {ex.Message}");
            }
            lock (_artCache)
            {
                if (_artCache.Count > 30) _artCache.Clear();
                _artCache[url] = data;
            }
            return data;
        }

        private async Task<MediaInfo?> TabInfoAsync(string key)
        {
            var tab = _bridge?.FindTab(key);
            if (tab == null) return null;
            var session = _session;
            string? appId = null;
            try { appId = session?.SourceAppUserModelId; } catch { /* Session schon weg */ }
            var info = new MediaInfo
            {
                Title = tab.Title.Trim().Length > 0 ? tab.Title : tab.Site,
                Artist = tab.Artist.Trim().Length > 0 ? tab.Artist : tab.Site,
                IsPlaying = tab.Playing,
                AppName = appId != null ? FriendlyAppName(appId) : Audio.YouTubeBridge.DisplayName(tab.Browser),
                HasTimeline = !tab.Live && tab.Dur > 0,
                CanSeek = !tab.Live && tab.Dur > 0,
                Duration = TimeSpan.FromSeconds(Math.Max(0, tab.Dur)),
                Position = TimeSpan.FromSeconds(tab.PositionNow),
                PositionStamp = DateTimeOffset.Now,
            };
            info.AppLogo = await TryGetAppLogoAsync(appId);
            info.Thumbnail = await TabArtAsync(tab.Art);
            return info;
        }

        private (Audio.YouTubeBridge Bridge, string Tab)? _ff; // Tab, der gerade vorspult

        /// <summary>
        /// Skip-Hotkey gehalten („Vorspulen“): das Video, in das die Skip-Hotkeys gerade springen würden, mit speed abspielen
        /// (Browser-Erweiterung ab 1.3). false = geht dort nicht (andere App, Livestream, pausiert, ältere Erweiterung) –
        /// dann skippt die App stattdessen weiter.
        /// </summary>
        /// <summary>
        /// „Skip vor“ gehalten (media_skip_live): Livestream im Tab der Skip-Hotkeys zu Live springen lassen, wenn er gerade hinter Live
        /// liegt. true = gesprungen (Flyout wird danach aktualisiert); false = kein Livestream, schon auf Live oder geht nicht.
        /// </summary>
        public async Task<bool> GoLiveAsync()
        {
            if (await HoldTargetAsync() is not { } target) return false;
            if (target.Bridge.FindTab(target.Tab) is not { Live: true }) return false;
            if (!await target.Bridge.GoLiveTabAsync(target.Tab)) return false;
            KeepSkipKeys();
            _ = Task.Run(async () =>
            {
                await Task.Delay(400);
                Changed?.Invoke();
            });
            return true;
        }

        /// <param name="liveOnly">nur bei einem Livestream (media_skip_live: in jedem Halten-Modus); sonst false ohne Befehl</param>
        public async Task<bool> StartFastForwardAsync(double speed, bool liveOnly = false)
        {
            if (await HoldTargetAsync() is not { } target) return false;
            if (liveOnly && target.Bridge.FindTab(target.Tab) is not { Live: true }) return false;
            if (!await target.Bridge.RateTabAsync(target.Tab, speed)) return false;
            _ff = target;
            KeepSkipKeys();
            return true;
        }

        /// <summary>
        /// Video-Tab für gehaltene Skip-Hotkeys (Vorspulen, zu Live): Ziel wie bei den Skip-Hotkeys (gewählter Tab, sonst SkipTarget und
        /// dessen Tab). Das Flyout zeigt danach diese Quelle. null = kein Browser-Video mit Erweiterung ab 1.3.
        /// </summary>
        private async Task<(Audio.YouTubeBridge Bridge, string Tab)?> HoldTargetAsync()
        {
            var bridge = _bridge;
            if (bridge == null) return null;
            string? tab = PreferredTab?.Invoke();
            if (tab == null)
            {
                var session = SkipTarget();
                if (session == null) return null;
                string? browser = SafeAppId(session) is { } appId ? Audio.YouTubeBridge.BrowserOf(FriendlyAppName(appId)) : null; // Session schon weg: null
                if (browser == null) return null;
                string? title = null;
                try { title = (await session.TryGetMediaPropertiesAsync())?.Title; } catch { /* ohne Titel: spielender Tab */ }
                tab = bridge.TabFor(browser, title, IsPlaying(session));
                if (tab == null) return null;
                if (!ReferenceEquals(session, _session) && _tab == null)
                {
                    ShowSource(session);
                    Changed?.Invoke();
                }
            }
            else if (tab != _tab) ShowTab(tab);
            return (bridge, tab);
        }

        /// <summary>Taste losgelassen: wieder normales Tempo.</summary>
        public void StopFastForward()
        {
            if (_ff is not { } ff) return;
            _ff = null;
            _ = ff.Bridge.RateTabAsync(ff.Tab, 0);
            KeepSkipKeys();
            _ = Task.Run(async () =>
            {
                await Task.Delay(400);
                Changed?.Invoke();
            });
        }

        /// <summary>Sprung im Video-Tab (relativ), danach das Flyout aktualisieren.</summary>
        private async Task SkipTabAsync(string key, TimeSpan delta)
        {
            var bridge = _bridge;
            if (bridge == null) return;
            KeepSkipKeys();
            await bridge.SeekTabAsync(key, "seek", delta.TotalSeconds);
            _ = Task.Run(async () =>
            {
                await Task.Delay(400);
                Changed?.Invoke();
            });
        }

        private static bool LooksLikeHash(string appId)
        {
            int hex = 0;
            foreach (char c in appId)
            {
                if (Uri.IsHexDigit(c)) hex++;
                else if (c is ';' or '-' or '{' or '}') continue;
                else return false;
            }
            return hex >= 12;
        }

        /// <summary>Nennt den Browser, wenn genau eine bekannte Browser-Familie läuft (sonst null).</summary>
        private static string? GuessRunningBrowser()
        {
            var known = new (string Process, string Name)[]
            {
                ("firefox", "Firefox"), ("chrome", "Chrome"), ("msedge", "Edge"),
                ("brave", "Brave"), ("opera", "Opera"), ("vivaldi", "Vivaldi"),
            };

            string? found = null;
            foreach (var (process, name) in known)
            {
                try
                {
                    var procs = System.Diagnostics.Process.GetProcessesByName(process);
                    bool running = procs.Length > 0;
                    foreach (var pr in procs) pr.Dispose();
                    if (!running) continue;
                    if (found != null) return null; // mehrere Browser laufen - nicht raten
                    found = name;
                }
                catch
                {
                    // Prozess nicht lesbar - ignorieren.
                }
            }
            return found;
        }

        /// <summary>
        /// Wechselt reihum zur nächsten Medienquelle („Quelle wechseln“, „…“-Menü). selectOnly (media_switch_mode "select"):
        /// nur anzeigen und steuern, nichts pausieren oder starten (Video-Tabs bei „Nur eine App steuern“ zählen einzeln);
        /// die Play/Pause-Taste steuert danach die gewählte (UserPicked). Sonst wie bisher: alte pausieren, neue starten.
        /// </summary>
        public void CycleSource(bool selectOnly = false)
        {
            var sources = GetDisplaySources(); // dieselben wie in den Pills (begrenzt, Video-Tabs einzeln)
            if (sources.Count < 2) return;

            string? shownId = ShownId;
            int idx = sources.FindIndex(s => s.AppId == shownId);
            var next = sources[(idx + 1) % sources.Count];
            if (!selectOnly)
            {
                if (next.TabKey is { } nextTab && _bridge != null)
                {
                    // Video-Tab: gezeigte Quelle pausieren, Tab zeigen und starten
                    if (_tab is { } oldTab) _bridge.Command(oldTab, "pause");
                    else if (_session is { } old) _ = SafeCall(() => old.TryPauseAsync().AsTask());
                    ShowTab(nextTab);
                    _bridge.Command(nextTab, "play");
                }
                else SwitchTo(next.Session);
                return;
            }
            if (next.TabKey != null) ShowTab(next.TabKey);
            else
            {
                ShowSource(next.Session);
                Changed?.Invoke();
            }
            UserPicked = true;
            Logger.Info($"Quelle gewählt: {FriendlyAppName(next.AppId.Split('#')[0])}{(next.TabKey != null ? " (Video-Tab)" : "")}"); // ohne Titel
            SourcePicked?.Invoke(next);
        }

        /// <summary>Quelle wurde per „Quelle wechseln“ (nur wählen) gewählt: die Play/Pause-Taste gehört ihr, bis sie verschwindet.</summary>
        public bool UserPicked { get; private set; }

        /// <summary>Play/Pause wie Windows es macht: die Session, die Windows als aktuell meldet (sonst die gezeigte).</summary>
        public void TogglePlayPauseCurrent()
        {
            GlobalSystemMediaTransportControlsSession? current = null;
            try { current = _manager?.GetCurrentSession(); } catch { /* keine */ }
            if (current != null) _ = SafeCall(() => current.TryTogglePlayPauseAsync().AsTask());
            else TogglePlayPause();
        }

        /// <summary>Pausiert eine beliebige Quelle direkt, ohne zu ihr zu wechseln (z.B. Spotify stummschalten, während YouTube aktiv bleibt).</summary>
        public void PauseSource(GlobalSystemMediaTransportControlsSession session)
        {
            if (session != null) _ = SafeCall(() => session.TryPauseAsync().AsTask());
        }

        /// <summary>Entspricht GetAppId() - aktuell aktive Quelle, für den Vergleich in der Quellen-Leiste.</summary>
        public string? CurrentAppId => _session?.SourceAppUserModelId;

        public async Task<MediaInfo?> GetInfoAsync()
        {
            if (_tab is { } tabKey)
            {
                var tabInfo = await TabInfoAsync(tabKey);
                if (tabInfo != null) return tabInfo;
                _tab = null; // Tab inzwischen weg: wieder die Windows-Session
            }
            var session = _session;
            if (session == null) return null;
            try
            {
                var props = await session.TryGetMediaPropertiesAsync();
                if (ReferenceEquals(session, _session)) _shownTitle = props.Title;
                var playback = session.GetPlaybackInfo();
                var info = new MediaInfo
                {
                    Title = props.Title ?? "",
                    Artist = props.Artist ?? "",
                    IsPlaying = playback?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing,
                    AppName = FriendlyAppName(session.SourceAppUserModelId ?? ""),
                };

                if (playback != null)
                {
                    info.CanSeek = playback.Controls.IsPlaybackPositionEnabled;
                    info.ShuffleEnabled = playback.Controls.IsShuffleEnabled;
                    info.ShuffleActive = playback.IsShuffleActive == true;
                    info.RepeatEnabled = playback.Controls.IsRepeatEnabled;
                    var rm = playback.AutoRepeatMode;
                    info.RepeatMode = rm == Windows.Media.MediaPlaybackAutoRepeatMode.Track ? 1
                                    : rm == Windows.Media.MediaPlaybackAutoRepeatMode.List ? 2 : 0;
                }

                var tl = ReadTimeline(session);
                if (tl != null) _timelineTab = null;
                else if (BrowserTabTimeline(session, info.Title, info.IsPlaying) is { } tabTl)
                {
                    tl = tabTl;
                    info.CanSeek = true; // Sprünge über die Erweiterung (SeekTo)
                }
                if (tl != null)
                {
                    info.HasTimeline = true;
                    info.Duration = tl.Value.Duration;
                    info.Position = tl.Value.Position;
                    info.PositionStamp = tl.Value.Stamp;
                }

                info.AppLogo = await TryGetAppLogoAsync(session.SourceAppUserModelId);

                if (props.Thumbnail != null)
                {
                    using var stream = await props.Thumbnail.OpenReadAsync();
                    using var ms = new MemoryStream();
                    await stream.AsStreamForRead().CopyToAsync(ms);
                    if (ms.Length > 0) info.Thumbnail = ms.ToArray();
                }
                FilterStaleThumbnail(info, session.SourceAppUserModelId ?? "");
                info.Thumbnail ??= await BrowserTabArtAsync(info);
                return info;
            }
            catch (Exception ex)
            {
                Logger.Error($"Media info: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Browser ohne (eigenes) Cover bei Windows: Bild des passenden Video-Tabs von der Browser-Erweiterung – z. B. Jellyfin,
        /// das bei Videos keine Media Session meldet (die Erweiterung nimmt dort das Standbild des Videos).
        /// </summary>
        private async Task<byte[]?> BrowserTabArtAsync(MediaInfo info)
        {
            var bridge = _bridge;
            if (bridge == null || Audio.YouTubeBridge.BrowserOf(info.AppName) is not { } browser) return null;
            string? key = bridge.TabFor(browser, info.Title, info.IsPlaying && NoTitle(info.Title)); // anderer Titel: nicht das Bild eines fremden Tabs
            return key != null && bridge.FindTab(key)?.Art is { } art ? await TabArtAsync(art) : null;
        }

        // Titel, zu dem das zuletzt gesehene Cover eines Browsers gehört (App, Titel, Interpret, Bild)
        private (string App, string Title, string Artist, byte[] Thumb)? _thumbOwner;

        private static readonly string[] BrowserNames = { "Firefox", "Chrome", "Edge", "Opera", "Brave", "Vivaldi" };

        /// <summary>
        /// Browser behalten das Cover des vorigen Titels, wenn eine Seite kein eigenes Bild meldet (z. B. Jellyfin).
        /// Kommt beim Browser ein anderer Titel von einem anderen Interpreten mit genau demselben Bild, ist es das alte:
        /// dann kein Cover (das Flyout zeigt den Platzhalter), bis ein eigenes Bild kommt.
        /// Gleicher (nicht leerer) Interpret mit gleichem Bild (Album) bleibt erlaubt.
        /// </summary>
        internal void FilterStaleThumbnail(MediaInfo info, string appId)
        {
            // Name kann „Google Chrome“, „Opera GX“ o. Ä. lauten
            if (info.Thumbnail == null || !BrowserNames.Any(b => info.AppName.Contains(b, StringComparison.OrdinalIgnoreCase))) return;
            if (_thumbOwner is { } owner && owner.App == appId && owner.Thumb.AsSpan().SequenceEqual(info.Thumbnail))
            {
                bool album = info.Artist.Length > 0 && owner.Artist == info.Artist;
                if (owner.Title != info.Title && !album) info.Thumbnail = null; // gehört zum vorigen Titel
                return;
            }
            _thumbOwner = (appId, info.Title, info.Artist, info.Thumbnail);
        }

        /// <summary>Liest die Zeitleiste einer Session; null, wenn keine (z.B. Livestream ohne Dauer).</summary>
        private MediaTimeline? ReadTimeline(GlobalSystemMediaTransportControlsSession session)
        {
            try
            {
                var tl = session.GetTimelineProperties();
                if (tl == null) return null;

                var app = session.SourceAppUserModelId;
                var manual = _manualPos;
                bool manualHere = manual != null && _manualApp == app;

                var duration = tl.EndTime - tl.StartTime;
                if (duration <= TimeSpan.Zero)
                {
                    // Firefox/YouTube meldet nach einem Sprung (beim Puffern) mehrere Sekunden lang Dauer 0.
                    // Dann mit der letzten gültigen Zeitleiste (bzw. der gemerkten Sprungposition) weiterrechnen.
                    var last = _lastGood;
                    if (last == null || last.Value.App != app) return null;
                    if (manualHere && DateTimeOffset.Now - manual!.Value.Stamp < ManualPosTimeout)
                        return new MediaTimeline(last.Value.Timeline.Duration, manual.Value.Pos, manual.Value.Stamp);
                    if (DateTimeOffset.Now - last.Value.ReadAt < LastGoodTimeout)
                        return last.Value.Timeline;
                    return null;
                }

                var result = ReadValidTimeline(session, tl, duration, manualHere ? manual : null);
                _lastGood = (app, result, DateTimeOffset.Now);
                return result;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>Zeitleiste mit gültiger Dauer; die gemerkte Sprungposition (falls vorhanden) hat Vorrang, solange die Quelle sie nicht bestätigt.</summary>
        private MediaTimeline ReadValidTimeline(GlobalSystemMediaTransportControlsSession session,
            GlobalSystemMediaTransportControlsSessionTimelineProperties tl, TimeSpan duration,
            (TimeSpan Pos, DateTimeOffset Stamp)? manual)
        {
            _timelineStart = tl.StartTime;
            var stamp = tl.LastUpdatedTime;
            if (stamp.Year < 2000) stamp = DateTimeOffset.Now; // nie aktualisiert gemeldet
            if (manual != null)
            {
                var m = manual.Value;
                if (m.Stamp > stamp)
                    return new MediaTimeline(duration, m.Pos, m.Stamp);

                // Browser (YouTube) melden kurz nach dem Sprung oft einen neuen Zeitstempel, aber noch
                // die ALTE Position. Die gemerkte Position gilt deshalb weiter, bis die gemeldete dazu
                // passt - spätestens nach ManualPosTimeout (dann gewinnt die Quelle, z.B. eigener Sprung im Browser).
                var reported = tl.Position - tl.StartTime;
                var expected = m.Pos;
                if (IsPlaying(session)) expected += stamp - m.Stamp;
                bool matches = (reported - expected).Duration() <= ManualPosTolerance;
                if (!matches && DateTimeOffset.Now - m.Stamp < ManualPosTimeout)
                    return new MediaTimeline(duration, m.Pos, m.Stamp);
                _manualPos = null; // die Quelle hat inzwischen selbst aktualisiert
            }

            return new MediaTimeline(duration, tl.Position - tl.StartTime, stamp);
        }

        private static readonly TimeSpan ManualPosTolerance = TimeSpan.FromSeconds(2);
        private static readonly TimeSpan ManualPosTimeout = TimeSpan.FromSeconds(5);
        private static readonly TimeSpan LastGoodTimeout = TimeSpan.FromSeconds(10);

        /// <summary>Spielt laut Windows und ist keine Vorschau beim Überfahren auf YouTube (<see cref="IsPreview"/>).</summary>
        private bool IsPlaying(GlobalSystemMediaTransportControlsSession session)
        {
            try { return session.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing && !IsPreview(session); }
            catch { return false; }
        }

        // ── Vorschau beim Überfahren (YouTube-Startseite, Suche) ──
        // Lief im Tab vorher ein Video, meldet der Browser Windows beim Überfahren eines Vorschaubilds „spielt“ mit dem Titel der
        // stummen Vorschau (YouTube setzt die Media Session der Seite) und beim Wegfahren wieder „pausiert“. Die Erweiterung zählt
        // nur das Hauptvideo und kennt den Tab weiter als pausiert. Den Titel meldet sie bis zu 2 s später als Windows, deshalb
        // zählt nicht der Titel, sondern zu welchem Tab die Session gehört: zugeordnet, solange beide denselben Titel haben (beim
        // Abspielen des Hauptvideos), und gemerkt, solange es dieselbe Session gibt. Passt der Titel der Session länger als
        // PreviewMismatchMs zu keinem Tab, spielt dort etwas anderes (andere Seite im selben Browser): dann keine Vorschau mehr.

        /// <summary>Zuordnung einer Windows-Session zu einem Tab der Erweiterung.</summary>
        private sealed class SessionBinding
        {
            public string? Tab;          // Schlüssel „Verbindung:Tab“ (null = keiner bekannt)
            public long MismatchSince;   // seit wann der aktuelle Titel der Session zu keinem Tab passt (0 = passt)
            public string? MismatchTitle; // dieser Titel (ein neuer startet die Frist neu, z. B. die nächste Vorschau)
        }

        /// <summary>Video-Tab der Erweiterung, zu dem eine Windows-Session gehört.</summary>
        private readonly System.Runtime.CompilerServices.ConditionalWeakTable<GlobalSystemMediaTransportControlsSession, SessionBinding> _sessionTab = new();
        /// <summary>So lange hat die Erweiterung Zeit, ein echtes Losspielen des Hauptvideos zu melden.</summary>
        private const int PreviewSettleMs = 400;
        /// <summary>Gerade pausiert ist keine Vorschau (die Pause des Hauptvideos soll das Flyout zeigen).</summary>
        private static readonly TimeSpan PreviewPausedFor = TimeSpan.FromSeconds(2);
        /// <summary>So lange darf der Titel der Session zu keinem Tab passen (die Erweiterung meldet den Titel einer Vorschau bis zu 2 s später).</summary>
        private const int PreviewMismatchMs = 5000;

        /// <summary>Tab der Erweiterung zu dieser Session (null = keiner bekannt).</summary>
        private Audio.YouTubeBridge.BrowserTab? SessionTab(GlobalSystemMediaTransportControlsSession s) =>
            _bridge is { } bridge && _sessionTab.TryGetValue(s, out var b) && b.Tab is { } key ? bridge.FindTab(key) : null;

        /// <summary>
        /// Vorschau: Die Session gehört zu einem YouTube-Tab, dessen Hauptvideo schon länger pausiert, und ihr Titel passt nicht schon
        /// länger als PreviewMismatchMs zu keinem Tab (sonst spielt im Browser etwas anderes, z. B. eine andere Seite).
        /// </summary>
        private bool IsPreview(GlobalSystemMediaTransportControlsSession s)
        {
            if (SessionTab(s) is not { Site: "YouTube", Playing: false } t || DateTime.UtcNow - t.PausedAt <= PreviewPausedFor) return false;
            long since = MismatchSince(s);
            return since == 0 || Environment.TickCount64 - since < PreviewMismatchMs;
        }

        private long MismatchSince(GlobalSystemMediaTransportControlsSession s) =>
            _sessionTab.TryGetValue(s, out var b) ? System.Threading.Interlocked.Read(ref b.MismatchSince) : 0;

        /// <summary>
        /// Titel der Session lesen und sie dem Tab ihres Browsers mit demselben Titel zuordnen. Ohne passenden Tab bleibt die alte
        /// Zuordnung, gemerkt wird aber, seit wann der Titel nicht passt (siehe IsPreview).
        /// </summary>
        private async Task BindSessionAsync(GlobalSystemMediaTransportControlsSession s)
        {
            var bridge = _bridge;
            if (bridge == null || SafeAppId(s) is not { } id || Audio.YouTubeBridge.BrowserOf(FriendlyAppName(id)) is not { } browser) return;
            string title;
            try { title = (await s.TryGetMediaPropertiesAsync())?.Title ?? ""; }
            catch { return; }
            if (title.Length == 0) return;
            bool playing;
            try { playing = s.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing; }
            catch { return; }
            var tab = bridge.Tabs(browser).FirstOrDefault(t => t.Title == title);
            if (tab == null && !_sessionTab.TryGetValue(s, out _)) return; // nie zugeordnet: nichts zu merken
            var b = _sessionTab.GetValue(s, _ => new SessionBinding());
            lock (b)
            {
                if (tab != null || !playing)
                {
                    // passt (bzw. spielt nicht): Frist zurücksetzen – sie zählt nur, solange die Session mit fremdem Titel spielt
                    if (tab != null) b.Tab = tab.Key;
                    b.MismatchTitle = null;
                    System.Threading.Interlocked.Exchange(ref b.MismatchSince, 0);
                }
                else if (b.MismatchTitle != title)
                {
                    // spielt mit einem Titel ohne Tab (Vorschau, deren Titel die Erweiterung gleich nachmeldet, oder eine andere Seite):
                    // Frist beginnt jetzt, bei jedem Losspielen und jedem neuen Titel neu
                    b.MismatchTitle = title;
                    System.Threading.Interlocked.Exchange(ref b.MismatchSince, Environment.TickCount64);
                }
            }
        }

        /// <summary>
        /// Meldung einer Browser-Session: erst zuordnen; gehört sie zu einem YouTube-Tab, dessen Hauptvideo schon länger pausiert,
        /// der Erweiterung kurz Zeit geben, ein echtes Losspielen zu melden. Danach weiter wie sonst (IsPlaying/IsPreview sehen dann
        /// den richtigen Stand). Andere Apps sofort.
        /// </summary>
        private void AfterPreviewCheck(GlobalSystemMediaTransportControlsSession s, Action then)
        {
            if (_bridge == null || SafeAppId(s) is not { } id || Audio.YouTubeBridge.BrowserOf(FriendlyAppName(id)) == null)
            {
                then();
                return;
            }
            _ = Task.Run(async () =>
            {
                try
                {
                    await BindSessionAsync(s);
                    for (int waited = 0; IsPreview(s) && waited < PreviewSettleMs; waited += 100) await Task.Delay(100);
                    then();
                    // Titel passt zu keinem Tab: nach Ablauf der Frist noch einmal auswerten – war es keine Vorschau, sondern etwas
                    // anderes im selben Browser, zählt die Meldung jetzt doch (Flyout, „spielt los“)
                    if (IsPreview(s) && MismatchSince(s) is long since and > 0)
                    {
                        long wait = PreviewMismatchMs - (Environment.TickCount64 - since) + 100;
                        if (wait > 0) await Task.Delay((int)Math.Min(wait, PreviewMismatchMs + 100));
                        await BindSessionAsync(s);
                        if (!IsPreview(s)) then();
                    }
                }
                catch (Exception ex) { Logger.Error($"Media: {ex.Message}"); }
            });
        }

        /// <summary>Rohwerte der Zeitleiste fürs Log (Position/Dauer/Alter des letzten Updates, Status).</summary>
        private static string DescribeRawTimeline(GlobalSystemMediaTransportControlsSession session)
        {
            try
            {
                var tl = session.GetTimelineProperties();
                string status = session.GetPlaybackInfo()?.PlaybackStatus.ToString() ?? "?";
                if (tl == null) return $"keine Timeline, Status={status}";
                var age = DateTimeOffset.Now - tl.LastUpdatedTime;
                return $"Pos={tl.Position - tl.StartTime:m\\:ss} Dauer={tl.EndTime - tl.StartTime:m\\:ss} " +
                       $"Update vor {age.TotalSeconds:0.0}s, Status={status}";
            }
            catch (Exception ex)
            {
                return $"Fehler: {ex.Message}";
            }
        }

        /// <summary>Aktuelle Zeitleiste der gewählten Session (leichtgewichtig, ohne Cover/Titel).</summary>
        public MediaTimeline? GetTimeline()
        {
            if (_tab is { } key && _bridge?.FindTab(key) is { } tab)
                return TabTimeline(tab);
            var session = _session;
            if (session == null) return null;
            if (ReadTimeline(session) is { } tl) { _timelineTab = null; return tl; }
            return BrowserTabTimeline(session, _shownTitle, IsPlaying(session));
        }

        /// <summary>
        /// Browser-Session, die Windows keine Zeitleiste meldet (manche Seiten setzen keine Position, Firefox nach einem
        /// Titelwechsel oft erst Sekunden später): Zeitleiste des passenden Video-Tabs von der Browser-Erweiterung.
        /// Merkt sich den Tab, damit Sprünge in der Leiste dorthin gehen.
        /// </summary>
        private MediaTimeline? BrowserTabTimeline(GlobalSystemMediaTransportControlsSession session, string? title, bool playing)
        {
            string app;
            try { app = FriendlyAppName(session.SourceAppUserModelId ?? ""); }
            catch { return null; } // Session schon weg
            if (TabTimelineFor(app, title, playing) is not { } r) return null;
            if (ReferenceEquals(session, _session)) _timelineTab = r.Key;
            return r.Timeline;
        }

        /// <summary>
        /// Zeitleiste des Video-Tabs, der zu dieser Browser-Wiedergabe gehört (App-Name wie in der Quellen-Leiste); null = keiner bzw.
        /// ohne Dauer. Der spielende Tab gilt nur, wenn Windows keinen Titel nennt – bei einem anderen Titel spielt dort etwas, das die
        /// Erweiterung nicht kennt, und Zeitleiste und Sprünge gehörten sonst zu einem fremden Video.
        /// </summary>
        internal (string Key, MediaTimeline Timeline)? TabTimelineFor(string appName, string? title, bool playing)
        {
            var bridge = _bridge;
            if (bridge == null || Audio.YouTubeBridge.BrowserOf(appName) is not { } browser) return null;
            if (bridge.TabFor(browser, title, playing && NoTitle(title)) is not { } key || bridge.FindTab(key) is not { } tab) return null;
            return TabTimeline(tab) is { } tl ? (key, tl) : null;
        }

        /// <summary>Kein brauchbarer Titel (wie in der Bridge: unter 3 Zeichen zählt nicht).</summary>
        private static bool NoTitle(string? title) => string.IsNullOrWhiteSpace(title) || title.Trim().Length < 3;

        private static MediaTimeline? TabTimeline(Audio.YouTubeBridge.BrowserTab tab) =>
            tab.Live || tab.Dur <= 0 ? null
                : new MediaTimeline(TimeSpan.FromSeconds(tab.Dur), TimeSpan.FromSeconds(tab.PositionNow), DateTimeOffset.Now);

        /// <summary>
        /// Sprung im Browser-Video über die Browser-Erweiterung (von App gesetzt): Browser ("firefox"/"chrome"/"opera"),
        /// Sekunden, Titel und „spielt“ laut Windows → neue Position und Dauer, oder null, wenn es dort nicht ging.
        /// </summary>
        public Func<string, double, string?, bool, Task<(double Pos, double Dur)?>>? BrowserSkip { get; set; }

        /// <summary>„Nur eine App steuern“: Session der Ziel-App, an die die Skip-Hotkeys gehen (null = wie sonst, siehe SkipTarget). Von App gesetzt.</summary>
        public Func<GlobalSystemMediaTransportControlsSession?>? PreferredSource { get; set; }

        /// <summary>
        /// Quelle für die Skip-Hotkeys: die gezeigte, wenn sie spielt oder erst vor höchstens 10 s pausiert wurde bzw. dort
        /// zuletzt gesprungen wurde (Video anhalten, dann zurückspringen); sonst die spielende (bei mehreren die, die Windows
        /// als aktuell meldet); spielt nichts, die gezeigte. Die gezeigte Session bleibt sonst bei einer pausierten App
        /// stehen, auch wenn längst eine andere spielt.
        /// </summary>
        private GlobalSystemMediaTransportControlsSession? SkipTarget()
        {
            try
            {
                if (PreferredSource?.Invoke() is { } preferred) return preferred; // Ziel-App
            }
            catch { /* Session schon weg: wie ohne Ziel-App */ }
            var shown = _session;
            if (shown != null && (IsPlaying(shown) || Environment.TickCount64 - System.Threading.Interlocked.Read(ref _shownStoppedAt) < SkipKeysGraceMs))
                return shown;
            try
            {
                var playing = _manager?.GetSessions()?.Where(IsPlaying).ToList();
                if (playing == null || playing.Count == 0) return shown;
                var current = _manager?.GetCurrentSession();
                string? currentId = current != null ? SafeAppId(current) : null;
                return playing.FirstOrDefault(s => currentId != null && SafeAppId(s) == currentId) ?? playing[0];
            }
            catch
            {
                return shown;
            }
        }

        /// <summary>
        /// Springt relativ zur aktuellen Stelle (z.B. +10 s / -10 s). Die Position wird aus der
        /// Zeitleiste hochgerechnet (Position + seit dem letzten Update vergangene Zeit, falls
        /// gerade gespielt wird) und auf 0..Dauer begrenzt. Zeigt danach das Flyout kurz erneut.
        /// playingSource (Skip-Hotkeys): in der Quelle, die gerade spielt (SkipTarget), das Flyout zeigt danach diese;
        /// sonst (Knöpfe im Flyout) in der gezeigten.
        /// </summary>
        public async void SkipBy(TimeSpan delta, bool playingSource = false)
        {
            string? tab = playingSource ? PreferredTab?.Invoke() : _tab;
            if (tab != null)
            {
                if (tab != _tab) ShowTab(tab); // Flyout zeigt danach diesen Tab
                await SkipTabAsync(tab, delta);
                return;
            }
            var session = playingSource ? SkipTarget() : _session;
            if (session == null) return;
            KeepSkipKeys();
            if (!ReferenceEquals(session, _session))
            {
                ShowSource(session);
                Changed?.Invoke();
            }
            else if (!IsPlaying(session))
                System.Threading.Interlocked.Exchange(ref _shownStoppedAt, Environment.TickCount64); // weitere Skips bleiben hier

            // Browser: zuerst über die Erweiterung direkt im Video (klappt auch, wenn der Browser Windows keine
            // Zeitleiste meldet); geht es dort nicht, wie bisher über Windows
            if (await SkipInBrowserAsync(session, delta)) return;
            if (_session != session) return; // inzwischen andere Quelle

            var tl = ReadTimeline(session);
            if (tl == null)
            {
                Logger.Info($"Media-Skip ignoriert: keine Zeitleiste ({session.SourceAppUserModelId}, {DescribeRawTimeline(session)})");
                return;
            }

            var pos = tl.Value.Position;
            try
            {
                if (session.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                    pos += DateTimeOffset.Now - tl.Value.Stamp;
            }
            catch { /* ohne Status einfach vom gemeldeten Stand ausgehen */ }

            var target = pos + delta;
            if (target < TimeSpan.Zero) target = TimeSpan.Zero;
            if (target > tl.Value.Duration) target = tl.Value.Duration;
            SeekTo(target);

            // Die Quelle meldet die neue Position erst kurz nach dem Sprung - dann Flyout aktualisieren.
            _ = Task.Run(async () =>
            {
                await Task.Delay(400);
                Changed?.Invoke();
            });
        }

        private async Task<bool> SkipInBrowserAsync(GlobalSystemMediaTransportControlsSession session, TimeSpan delta)
        {
            var skip = BrowserSkip;
            if (skip == null) return false;
            string app = session.SourceAppUserModelId;
            var browser = Audio.YouTubeBridge.BrowserOf(FriendlyAppName(app));
            if (browser == null) return false;
            try
            {
                string? title = null;
                try { title = (await session.TryGetMediaPropertiesAsync())?.Title; } catch { /* ohne Titel: spielender Tab */ }
                bool playing = IsPlaying(session);
                var r = await skip(browser, delta.TotalSeconds, title, playing);
                if (r == null) return false;
                // Position merken, bis der Browser sie selbst meldet (Firefox meldet manchmal gar keine)
                _manualPos = (TimeSpan.FromSeconds(r.Value.Pos), DateTimeOffset.Now);
                _manualApp = app;
                _ = Task.Run(async () =>
                {
                    await Task.Delay(400);
                    Changed?.Invoke();
                });
                return true;
            }
            catch (Exception ex)
            {
                Logger.Error($"Skip über Browser-Erweiterung: {ex.Message}");
                return false;
            }
        }

        /// <summary>Springt an eine Stelle (relativ zum Anfang) – nur sinnvoll, wenn die Quelle das erlaubt (CanSeek).</summary>
        public void SeekTo(TimeSpan position)
        {
            if ((_tab ?? _timelineTab) is { } tab && _bridge != null)
            {
                _ = _bridge.SeekTabAsync(tab, "seekto", position.TotalSeconds); // Video-Tab bzw. Zeitleiste aus dem Tab
                return;
            }
            var session = _session;
            if (session == null) return;

            // Optimistisch sofort merken (auch für schnell aufeinanderfolgende Sprünge); lehnt die
            // Quelle den Sprung ab, wird die Merkung wieder verworfen.
            _manualPos = (position, DateTimeOffset.Now);
            _manualApp = session.SourceAppUserModelId;

            long ticks = (_timelineStart + position).Ticks;
            _ = SafeCall(async () =>
            {
                bool ok = await session.TryChangePlaybackPositionAsync(ticks).AsTask();
                if (!ok)
                {
                    _manualPos = null;
                    Logger.Info($"Media-Seek von Quelle abgelehnt: {session.SourceAppUserModelId} -> {position:m\\:ss}");
                }
            });
        }

        public void SetShuffle(bool on) =>
            _ = SafeCall(() => _tab != null ? null : _session?.TryChangeShuffleActiveAsync(on).AsTask());

        /// <summary>0 = aus, 1 = Titel wiederholen, 2 = Liste wiederholen.</summary>
        public void SetRepeat(int mode) =>
            _ = SafeCall(() => _tab != null ? null : _session?.TryChangeAutoRepeatModeAsync(
                mode == 1 ? Windows.Media.MediaPlaybackAutoRepeatMode.Track
                : mode == 2 ? Windows.Media.MediaPlaybackAutoRepeatMode.List
                : Windows.Media.MediaPlaybackAutoRepeatMode.None).AsTask());

        private readonly Dictionary<string, byte[]> _logoCache = new();

        /// <summary>
        /// Logo der Quell-App fürs Flyout. Reihenfolge:
        /// 1. Das Icon der laufenden Programmdatei (klappt auch für Browser wie Firefox, deren
        ///    Mediensession nur eine Hash-ID liefert, und zeigt das echte Programm-Logo statt eines
        ///    Store-Kachel-Logos).
        /// 2. Windows' eigenes App-Logo (paketierte Apps), falls kein Prozess/Icon gefunden wurde.
        /// Erfolgreiche Treffer werden pro AppId zwischengespeichert.
        /// </summary>
        private async Task<byte[]?> TryGetAppLogoAsync(string? appId)
        {
            if (string.IsNullOrWhiteSpace(appId)) return null;
            if (_logoCache.TryGetValue(appId, out var cached)) return cached;

            byte[]? logo = TryGetProcessIcon(appId) ?? await TryGetPackagedLogoAsync(appId);
            if (logo != null) _logoCache[appId] = logo;
            return logo;
        }

        private static byte[]? TryGetProcessIcon(string appId)
        {
            try
            {
                foreach (var name in CandidateProcessNames(appId))
                {
                    System.Diagnostics.Process[] procs;
                    try { procs = System.Diagnostics.Process.GetProcessesByName(name); }
                    catch { continue; }

                    try
                    {
                        foreach (var proc in procs)
                        {
                            string? path = null;
                            try { path = proc.MainModule?.FileName; }
                            catch { /* kein Zugriff auf diesen Prozess - nächsten versuchen */ }
                            if (string.IsNullOrEmpty(path)) continue;

                            try
                            {
                                using var icon = System.Drawing.Icon.ExtractAssociatedIcon(path);
                                if (icon == null) continue;
                                using var bmp = icon.ToBitmap();
                                using var ms = new MemoryStream();
                                bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                                if (ms.Length > 0) return ms.ToArray();
                            }
                            catch { /* Icon nicht lesbar - nächsten Prozess versuchen */ }
                        }
                    }
                    finally
                    {
                        foreach (var proc in procs) proc.Dispose();
                    }
                }
            }
            catch
            {
                // Nur Zierde - ohne Logo bleibt das Standard-Symbol.
            }
            return null;
        }

        /// <summary>Mögliche Prozessnamen zur Quelle: .exe-Name, bekannter Name zum Anzeigenamen, Teile der AppId.</summary>
        private static IEnumerable<string> CandidateProcessNames(string appId)
        {
            var names = new List<string>();
            void Add(string? n)
            {
                if (!string.IsNullOrWhiteSpace(n) && !names.Contains(n, StringComparer.OrdinalIgnoreCase)) names.Add(n);
            }

            if (appId.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                Add(Path.GetFileNameWithoutExtension(appId));

            switch (FriendlyAppName(appId))
            {
                case "Firefox": Add("firefox"); break;
                case "Chrome": Add("chrome"); break;
                case "Edge": Add("msedge"); break;
                case "Brave": Add("brave"); break;
                case "Opera": Add("opera"); break;
                case "Vivaldi": Add("vivaldi"); break;
                case "Spotify": Add("Spotify"); break;
                case "VLC": Add("vlc"); break;
                case "Discord": Add("Discord"); break;
            }

            foreach (var part in appId.Split('.', '_', '!', ';', ' '))
            {
                if (part.Length >= 3 && !LooksLikeHash(part)) Add(part);
            }
            return names;
        }

        /// <summary>Logo einer paketierten App (Microsoft Store) über Windows' App-Infos; sonst null.</summary>
        private static async Task<byte[]?> TryGetPackagedLogoAsync(string appId)
        {
            try
            {
                var info = AppInfo.GetFromAppUserModelId(appId);
                var logoRef = info?.DisplayInfo?.GetLogo(new Windows.Foundation.Size(64, 64));
                if (logoRef == null) return null;

                using var stream = await logoRef.OpenReadAsync();
                using var ms = new MemoryStream();
                await stream.AsStreamForRead().CopyToAsync(ms);
                return ms.Length > 0 ? ms.ToArray() : null;
            }
            catch
            {
                return null;
            }
        }

        public void TogglePlayPause()
        {
            if (_tab is { } tab && _bridge != null) _bridge.Command(tab, "toggle");
            else _ = SafeCall(() => _session?.TryTogglePlayPauseAsync().AsTask());
        }

        /// <summary>Play/Pause einer bestimmten Session (Play/Pause-Taste bei „Nur eine App steuern“).</summary>
        public void TogglePlayPause(GlobalSystemMediaTransportControlsSession session) => _ = SafeCall(() => session.TryTogglePlayPauseAsync().AsTask());
        public void Next()
        {
            if (_tab is { } tab && _bridge != null) _bridge.Command(tab, "next");
            else _ = SafeCall(() => _session?.TrySkipNextAsync().AsTask());
        }

        public void Previous()
        {
            if (_tab is { } tab && _bridge != null) _bridge.Command(tab, "prev");
            else _ = SafeCall(() => _session?.TrySkipPreviousAsync().AsTask());
        }

        private static async Task SafeCall(Func<Task?> action)
        {
            try
            {
                var t = action();
                if (t != null) await t;
            }
            catch (Exception ex)
            {
                Logger.Error($"Media control: {ex.Message}");
            }
        }

        public void Dispose()
        {
            lock (_watched) UnwatchSessions();
            if (_session != null)
            {
                _session.MediaPropertiesChanged -= OnPropsChanged;
                _session.PlaybackInfoChanged -= OnPlaybackChanged;
            }
        }
    }
}
