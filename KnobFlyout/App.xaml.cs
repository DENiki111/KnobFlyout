using System.Windows;
using KnobFlyout.Audio;
using KnobFlyout.Config;
using KnobFlyout.Input;
using KnobFlyout.Osd;
using KnobFlyout.Profiles;
using KnobFlyout.Tray;

namespace KnobFlyout
{
    /// <summary>
    /// Entspricht dem "__main__"-Block sowie _do_vol/_do_mute/_do_profile_cycle aus knob_service.py.
    /// Läuft ohne Admin-Rechte (app.manifest: asInvoker).
    /// </summary>
    public partial class App : Application
    {
        private static Mutex? _singleInstanceMutex;

        private readonly SessionVolumeController _audio = new();
        private readonly SpotifyController _spotify = new();
        private readonly YouTubeBridge _youtube = new();
        private readonly Media.MediaController _media = new();
        private Osd.MediaOsd? _mediaOsd;
        private readonly AudioWorker _worker = new();
        private readonly object _profileLock = new();
        private LowLevelKeyboardHook? _hook;
        private TrayIconManager? _tray;
        private OsdManager? _osd;
        private AutoProfileWatcher? _autoProfile;
        private TargetAppTracker? _targetApp;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            bool autostart = e.Args.Any(a => string.Equals(a, Autostart.Argument, StringComparison.OrdinalIgnoreCase));

            // Name bewusst vom alten Projektnamen: so laufen auch ältere Versionen nie gleichzeitig mit dieser.
            _singleInstanceMutex = new Mutex(true, "KnobEarTrumpet_SingleInstance", out bool createdNew);
            if (!createdNew)
            {
                if (!autostart) SignalRunningInstance();
                Shutdown();
                return;
            }

            var startCfg = ConfigManager.Load();
            Loc.Apply(startCfg);
            _osdFollowsMedia = startCfg.OsdFollowsMedia();
            _youtube.Apply(startCfg);

            _osd = new OsdManager();
            _osd.StackChanged += () =>
            {
                // Nur relevant, wenn das Media-Flyout am Lautstärke-Stapel hängt. Sonst hat ein
                // Stapel-Update nichts mit der eigenen Media-Position zu tun - ein laufendes Ziehen
                // dort würde sonst mitten im Drag auf die gespeicherte Position zurückgesetzt.
                if (_mediaOsd == null || !_mediaOsd.IsVisible) return; // Config nur lesen, wenn nötig
                var cfg = ConfigManager.Load();
                if (cfg.MediaFollowsOsd())
                    _mediaOsd.ApplyPosition(cfg, _osd);
                else
                    ResolveOverlap(); // unabhängige Positionen: Flyout darf den Stapel nicht überdecken
            };
            // Für "Stapel hängt am Media-Flyout": aktuelle Lage des Flyouts und Verschieben per Stapel-Drag.
            // (Eine Daueranzeige an eigener Stelle zählt nicht: das OSD bleibt dann, wo es ohne sie stünde.)
            _osd.MediaBounds = () => _mediaOsd != null && _mediaOsd.IsVisible && !_mediaOsd.KeepOwnPosition
                ? new Rect(_mediaOsd.Left, _mediaOsd.Top, _mediaOsd.ActualWidth, _mediaOsd.ActualHeight)
                : null;
            _osd.FixedMediaBounds = () => _mediaOsd != null && _mediaOsd.IsVisible && _mediaOsd.KeepVisible && (_mediaOsd.KeepOwnPosition || !IsCombinedLayout())
                ? new Rect(_mediaOsd.Left, _mediaOsd.Top, _mediaOsd.ActualWidth, _mediaOsd.ActualHeight)
                : null;
            // "Klick blendet aus": bei "Zusammen" verschwinden OSD und Media-Flyout gemeinsam.
            _osd.Dismissed += () =>
            {
                if (_mediaOsd != null && _mediaOsd.IsVisible && !_mediaOsd.KeepVisible && IsCombinedLayout()) _mediaOsd.HideNow();
            };
            _osd.TargetCycleRequested += dir => CycleTargetApp(dir);
            _osd.TargetPickRequested += app => PickTargetApp(app);
            _osd.MediaAnchorChanged += () =>
            {
                if (_mediaOsd != null && _mediaOsd.IsVisible) _mediaOsd.ApplyPosition(ConfigManager.Load(), _osd);
            };

            _tray = new TrayIconManager();
            _tray.SettingsRequested += OpenSettings;
            _tray.ConfigChanged += () => Dispatcher.BeginInvoke(new Action(OnSettingsConfigApplied)); // Schalter im Tray-Menü
            _tray.ExitRequested += () =>
            {
                IsExiting = true;
                Shutdown();
            };

            // Hook-Handler reihen nur ein (Hook-Callback muss sofort zurückkehren).
            _hook = new LowLevelKeyboardHook();
            _hook.VolumeUp += (_, _) => { ToTutorial(t => t.OnKnobKey()); _worker.EnqueueVolume(+1, ApplyVolume); };
            _hook.VolumeDown += (_, _) => { ToTutorial(t => t.OnKnobKey()); _worker.EnqueueVolume(-1, ApplyVolume); };
            _hook.MutePressed += (_, _) => { ToTutorial(t => t.OnKnobKey()); _worker.Enqueue(ApplyMute); };
            _hook.ProfileHotkeyPressed += (_, _) => Task.Run(() => { CycleProfile(); UpdateVolumeRouting(ConfigManager.Load()); ToTutorial(t => t.OnProfileHotkey()); });
            // Zuweisen-Taste im offenen Neue-App-Popup: angezeigte App diesem Profil zuweisen.
            _hook.ProfileAssignRequested += key => Dispatcher.BeginInvoke(new Action(() => _newAppOsd?.AssignTo(key)));
            _hook.LockKeyToggled += (name, on) => Dispatcher.BeginInvoke(new Action(() => { _osd?.ShowLockKey(name, on); _tutorial?.OnLockKey(name, on); }));
            _hook.SnapCycleRequested += (_, _) => Dispatcher.BeginInvoke(new Action(() => { CycleSnapPosition(); _tutorial?.OnSnapCycle(); }));
            _hook.MediaSourceSwitchRequested += (_, _) => Dispatcher.BeginInvoke(new Action(() =>
            {
                _media.CycleSource(ConfigManager.Load().MediaSwitchMode == "select"); // nur wählen: Play/Pause-Taste steuert danach die gewählte
                _tutorial?.OnMediaGesture("source");
            }));
            _hook.MediaNextRequested += (_, _) => Dispatcher.BeginInvoke(new Action(() => { _media.Next(); _tutorial?.OnMediaGesture("next"); }));
            _hook.SkipKeysAllowed = () => _media.SkipKeysActive;
            _hook.SkipKeysPassThrough = () => _skipExcludeMode != "track" && _media.SkipExcludedNow; // Apps ohne Skip: Taste durchlassen
            _hook.MediaSkipRequested += dir => Dispatcher.BeginInvoke(new Action(() =>
            {
                OnSkipPressed(dir);
                _tutorial?.OnSkipKey(dir);
            }));
            _hook.MediaSkipReleased += dir => Dispatcher.BeginInvoke(new Action(() => OnSkipReleased(dir)));
            _hook.CustomHotkeyFired += (action, feedback) => Dispatcher.BeginInvoke(new Action(() => RunHotkeyAction(action, feedback)));
            _skipHoldTimer.Tick += OnSkipHoldTick;
            UpdateVolumeRouting(ConfigManager.Load());
            Osd.NativeFlyout.Apply(ConfigManager.Load().HideWindowsFlyout);
            _hook.Install();

            StartNewAppDetection();
            _autoProfile = new AutoProfileWatcher(_audio, _media, AutoSwitchProfile);
            SetupMouseMode();
            SetupTargetApp();
            _ = InitializeMediaAsync();
            ScheduleTrim(TimeSpan.FromSeconds(20)); // Speicher vom Start zurückgeben

            // Auflösung/Monitore: beim Start mit dem gespeicherten Aufbau vergleichen, danach live verfolgen.
            OnDisplayChanged(startup: true);
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

            Autostart.EnsureArgument();
            ListenForOpenSettings();

            // Von Hand gestartet: gleich in die Einstellungen (davor die Einführung, solange sie nicht abgestellt ist). Mit Windows: nur im Hintergrund.
            if (!autostart) OpenSettings();
            else if (Settings.TutorialWindow.ShowOnStart(ConfigManager.Load())) ShowTutorial(false);
        }

        private const string OpenSettingsSignalName = "KnobFlyout_OpenSettings";
        private EventWaitHandle? _openSettingsSignal;
        private RegisteredWaitHandle? _openSettingsWait;

        /// <summary>Wird die exe noch einmal gestartet, meldet sie sich hier und beendet sich; diese Instanz öffnet dann die Einstellungen.</summary>
        private void ListenForOpenSettings()
        {
            _openSettingsSignal = new EventWaitHandle(false, EventResetMode.AutoReset, OpenSettingsSignalName);
            _openSettingsWait = ThreadPool.RegisterWaitForSingleObject(_openSettingsSignal,
                (_, _) => Dispatcher.BeginInvoke(new Action(OpenSettings)), null, Timeout.Infinite, false);
        }

        private static void SignalRunningInstance()
        {
            try
            {
                AllowSetForegroundWindow(-1); // die laufende Instanz darf ihr Fenster nach vorn holen
                using var signal = EventWaitHandle.OpenExisting(OpenSettingsSignalName);
                signal.Set();
            }
            catch
            {
                // Läuft eine ältere Version ohne dieses Signal: nur beenden wie bisher.
            }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool AllowSetForegroundWindow(int processId);

        private void OnDisplaySettingsChanged(object? sender, EventArgs e) =>
            Dispatcher.BeginInvoke(new Action(() => OnDisplayChanged(startup: false)));

        /// <summary>
        /// Bildschirmaufbau hat sich geändert (oder erster Start): eigene Positionen (OSD, Media-Flyout,
        /// Snap-Punkte) vom alten auf den neuen Aufbau umrechnen, sodass sie wieder an derselben Stelle
        /// sitzen; Ecken-Voreinstellungen passen sich ohnehin selbst an. Danach Sichtbares neu ausrichten.
        /// </summary>
        private void OnDisplayChanged(bool startup)
        {
            try
            {
                var current = Placement.Monitors();
                var currentRefs = Placement.ToRefs(current);
                var check = ConfigManager.Load();
                bool tiles = check.SnapPositions.Any(SnapPoints.HasTile);
                if (check.ScreenLayout.Count > 0 && Placement.SameLayout(check.ScreenLayout, currentRefs)
                    && check.SnapPositions.All(s => s.Id.Length > 0) && !(startup && tiles)) return;

                // Gespeicherte Positionen mit Kachel: Pixel frisch aus Kachel + Bildschirm (auch beim Start, falls ältere
                // Umrechnungen sie verschoben haben); Höhe des Flyouts vorher messen, nicht unter der Config-Sperre
                double mediaHeight = tiles ? SnapPoints.MediaHeight(check) : 0;
                var cfg = ConfigManager.Update(c =>
                {
                    c.EnsureSnapIds();
                    if (c.ScreenLayout.Count > 0 && !Placement.SameLayout(c.ScreenLayout, currentRefs)) PositionMemory.Remap(c, current, currentRefs);
                    c.ScreenLayout = currentRefs;
                    if (tiles) SnapPoints.Refresh(c, mediaHeight);
                });

                _osd?.Reposition();
                if (_mediaOsd != null && _mediaOsd.IsVisible) _mediaOsd.ApplyPosition(cfg, _osd!);
                ResolveOverlap();
            }
            catch (Exception ex)
            {
                Logger.Error($"Bildschirmwechsel: {ex.Message}");
            }
        }

        /// <summary>
        /// Bei unabhängigen Positionen (Getrennt bzw. "Zusammen" ohne modernes Design) darf das Media-
        /// Flyout den sichtbaren Lautstärke-Stapel nicht überdecken: es wird direkt daneben geschoben
        /// (nur angezeigt, die gespeicherte Position bleibt).
        /// </summary>
        private void ResolveOverlap()
        {
            if (_osd == null || _mediaOsd == null || !_mediaOsd.IsVisible || _mediaOsd.IsDragging) return;
            if (_mediaOsd.KeepVisible) return; // Daueranzeige bleibt stehen, der Stapel weicht aus (OsdManager.FixedMediaBounds)
            var stack = _osd.StackBounds;
            if (stack == null) return;
            var cfg = ConfigManager.Load();
            if (cfg.MediaFollowsOsd() || cfg.OsdFollowsMedia()) return; // hängen ohnehin aneinander
            var media = new Rect(_mediaOsd.Left, _mediaOsd.Top, _mediaOsd.ActualWidth, _mediaOsd.ActualHeight);
            if (!Placement.Overlaps(media, stack.Value)) return;
            var p = Placement.AvoidOverlap(media, stack.Value);
            _mediaOsd.Left = p.X;
            _mediaOsd.Top = p.Y;
        }

        /// <summary>Entspricht dem ModernFlyouts-Media-Flyout (GSMTC): zeigt sich bei Titel-/Wiedergabewechsel.</summary>
        private async Task InitializeMediaAsync()
        {
            try
            {
                await _media.InitializeAsync();
                _media.Changed += () => Dispatcher.BeginInvoke(new Action(async () =>
                {
                    try { await ShowMediaAsync(); }
                    catch (Exception ex) { Logger.Error($"Media: {ex.Message}"); }
                }));
                _media.SourcesChanged += () => Dispatcher.BeginInvoke(new Action(RefreshKeep));
                // Skip im Browser-Video zuerst über die Browser-Erweiterung, sonst über Windows
                _media.BrowserSkip = (browser, seconds, title, playing) => _youtube.SeekAsync(browser, seconds, title, playing);
                _keepRecheck.Tick += (_, _) =>
                {
                    _keepRecheck.Stop();
                    RefreshKeep();
                };
                _ = Dispatcher.BeginInvoke(new Action(RefreshKeep)); // Programm läuft vielleicht schon beim Start
            }
            catch (Exception ex)
            {
                Logger.Error($"Media init: {ex.Message}");
            }
            _autoProfile?.Apply(ConfigManager.Load()); // erst jetzt: was beim Start schon spielt, löst keinen Wechsel aus
        }

        private int _mediaRequest;

        // Daueranzeige (media_keep_*)
        private bool _keepActive;     // Flyout bleibt gerade stehen
        private bool _keepSuspended;  // ein anderes Programm spielt: Daueranzeige ruht, bis es fertig ist
        private bool _keepSeen;       // Startzustand schon erfasst
        private HashSet<string> _playingApps = new();
        private readonly Dictionary<string, DateTime> _stoppedAt = new();
        private readonly System.Windows.Threading.DispatcherTimer _keepRecheck = new() { Interval = TimeSpan.FromSeconds(2.1) };
        private const double KeepFlipSeconds = 2; // kürzere Pausen (nächster Titel, Werbung) zählen nicht als Stopp

        /// <summary>Programm aus media_keep_apps spielt, pausiert, startet oder endet bzw. Liste geändert: Flyout anzeigen oder normal auslaufen lassen.</summary>
        private async void RefreshKeep()
        {
            try
            {
                var cfg = ConfigManager.Load();
                if (cfg.MediaKeepApps.Count == 0 && !_keepActive) return;
                bool wasActive = _keepActive;
                bool otherStarted = EvaluateKeep(cfg);
                if (_keepActive || wasActive || otherStarted) await ShowMediaAsync();
            }
            catch (Exception ex)
            {
                Logger.Error($"Daueranzeige: {ex.Message}");
            }
        }

        /// <summary>
        /// Neu bewerten, ob das Flyout stehen bleibt. Spielt ein Programm außerhalb der Liste los, zeigt das Flyout einmal
        /// dieses und läuft dann normal aus; die Daueranzeige ruht, bis es nicht mehr spielt oder ein Programm der Liste
        /// neu losspielt. Liefert true, wenn gerade so ein anderes Programm losgespielt hat.
        /// </summary>
        private bool EvaluateKeep(AppConfig cfg)
        {
            var names = cfg.MediaKeepApps;
            if (!cfg.MediaEnabled || names.Count == 0)
            {
                _keepActive = _keepSuspended = _keepSeen = false;
                _playingApps.Clear();
                return false;
            }

            bool Listed(Media.MediaSource s) => Media.MediaController.IsListed(s, names);
            var now = DateTime.UtcNow;
            var sources = _media.GetSources();
            var playing = sources.Where(s => s.IsPlaying).ToList();
            var started = playing.Where(s => !_playingApps.Contains(s.AppId)
                && (!_stoppedAt.TryGetValue(s.AppId, out var at) || (now - at).TotalSeconds > KeepFlipSeconds)).ToList();
            foreach (var id in _playingApps)
                if (!playing.Any(s => s.AppId == id)) _stoppedAt[id] = now;
            _playingApps = playing.Select(s => s.AppId).ToHashSet();

            var otherStarted = _keepSeen ? started.FirstOrDefault(s => !Listed(s)) : null;
            bool otherPlaying = playing.Any(s => !Listed(s));
            if (!_keepSeen) _keepSuspended = otherPlaying && !playing.Any(Listed);
            else if (otherStarted != null) _keepSuspended = true;
            else if (started.Any(Listed)) _keepSuspended = false;
            else if (_keepSuspended && !otherPlaying)
            {
                bool justStopped = sources.Any(s => !Listed(s) && _stoppedAt.TryGetValue(s.AppId, out var at) && (now - at).TotalSeconds <= KeepFlipSeconds);
                if (justStopped) _keepRecheck.Start();
                else _keepSuspended = false;
            }
            _keepSeen = true;

            var listed = sources.Where(s => Listed(s) && (cfg.MediaKeepMode == "open" || s.IsPlaying)).ToList();
            var keep = _keepSuspended ? null
                : listed.FirstOrDefault(s => s.AppId == _media.CurrentAppId) ?? listed.FirstOrDefault(s => s.IsPlaying) ?? listed.FirstOrDefault();
            bool wasActive = _keepActive;
            _keepActive = keep != null;
            if (otherStarted != null) _media.ShowSource(otherStarted.Session);
            else if (keep != null && !wasActive && keep.AppId != _media.CurrentAppId) _media.ShowSource(keep.Session);
            return otherStarted != null;
        }

        /// <summary>Flyout mit der aktuellen Quelle anzeigen bzw. aktualisieren.</summary>
        private async Task ShowMediaAsync()
        {
            var cfg = ConfigManager.Load();
            EvaluateKeep(cfg);

            if (!cfg.MediaEnabled) { _mediaOsd?.Hide(); return; }
            if (!_media.HasSession) { _mediaOsd?.Hide(); return; }
            // Abfragen überlappen sich (das Cover zu laden dauert): Eine ältere darf die neuere nicht überschreiben,
            // sonst steht nach einem Quellenwechsel noch der Titel der vorigen Quelle da.
            int request = ++_mediaRequest;
            var info = await _media.GetInfoAsync();
            if (info == null || request != _mediaRequest) return;

            // Position NUR beim allerersten Erscheinen setzen - nicht bei jeder
            // Metadaten-Aktualisierung (Titelwechsel, Play/Pause, ...), sonst würde ein
            // laufendes Ziehen des Fensters durch diese Zeile wieder zurückgerissen.
            if (_mediaOsd != null && _mediaOsd.StyleChanged)
            {
                // Farbschema oder Media-Design wurde geändert: Fenster neu aufbauen.
                _mediaOsd.Close();
                _mediaOsd = null;
            }

            // Beim ersten UND bei jedem erneuten Erscheinen (war ausgeblendet) an die aktuelle
            // Position setzen - sonst käme es nach einem Snap-Punkt-Wechsel an der alten Stelle
            // zurück. Solange es sichtbar ist, nicht (laufendes Ziehen bleibt unberührt).
            bool appearing = _mediaOsd == null || !_mediaOsd.IsVisible;
            _mediaOsd ??= CreateMediaOsd();
            // Endet die Daueranzeige (Pause, anderes Programm), läuft das sichtbare Flyout an seiner Stelle aus.
            bool ownPlace = _keepActive ? cfg.MediaKeepOwnPosition : !appearing && _mediaOsd.KeepOwnPosition;
            bool moved = _mediaOsd.SetKeep(_keepActive, ownPlace);
            if (appearing || moved) _mediaOsd.ApplyPosition(ConfigManager.Load(), _osd!);
            _mediaOsd.UpdateFrom(info);
            if (moved) _osd?.Reposition();
        }

        private bool _osdFollowsMedia;

        /// <summary>
        /// Neues Media-Flyout. Hängt der Lautstärke-Stapel daran (cfg.OsdFollowsMedia), zieht jede
        /// Bewegung/Größenänderung/jedes Erscheinen des Flyouts den sichtbaren Stapel mit.
        /// </summary>
        private Osd.MediaOsd CreateMediaOsd()
        {
            var m = new Osd.MediaOsd(_media);
            void Follow() { if (_osdFollowsMedia) _osd?.Reposition(); }
            // Hängt das Flyout am Stapel, nach jeder Größenänderung neu anhängen (Seite neu prüfen): sonst
            // schiebt KeepOnScreen ein gewachsenes Flyout über den Stapel. Dort ist es nicht ziehbar, also gefahrlos.
            void Reattach()
            {
                if (!m.IsVisible || _osd == null) return;
                var cfg = ConfigManager.Load();
                if (cfg.MediaFollowsOsd()) m.ApplyPosition(cfg, _osd);
            }
            m.LocationChanged += (_, _) => Follow();
            m.SizeChanged += (_, _) => { Follow(); Reattach(); ResolveOverlap(); };
            m.IsVisibleChanged += (_, e) => { if (e.NewValue is true) { Follow(); ResolveOverlap(); } };
            m.DragFinished += ResolveOverlap;
            m.SettingsRequested += OpenSettings;
            m.ConfigChanged += () =>
            {
                var cfg = ConfigManager.Load();
                _hook?.ReloadConfig();
                _youtube.Apply(cfg); // „…“-Menü: Browser-Erweiterung an oder aus
                UpdateMediaKeys(cfg); // „…“-Menü: Browser-Videos einzeln, Quelle wechseln, Höchstens
                RefreshKeep(); // „…“-Menü: Daueranzeige an oder aus; Flyout zeigt den neuen Stand (Quellen, Anzeigedauer)
            };
            m.MenuActionRequested += OnMediaMenuAction;
            m.DismissRequested += () => { if (!m.KeepOwnPosition && IsCombinedLayout()) _osd?.HideNow(); };
            return m;
        }

        private static bool IsCombinedLayout()
        {
            var cfg = ConfigManager.Load();
            return cfg.MediaFollowsOsd() || cfg.OsdFollowsMedia();
        }

        /// <summary>Positions-Aktionen aus dem "…"-Menü des Media-Flyouts.</summary>
        private void OnMediaMenuAction(string action)
        {
            try
            {
                switch (action)
                {
                    case "save_position":
                    {
                        var cfg = ConfigManager.Load();
                        cfg.SnapPositions.Add(OsdManager.CurrentSnapPoint(cfg));
                        ConfigManager.Save(cfg);
                        _snapIdx = cfg.SnapPositions.Count - 1;
                        _osd?.ShowSnapMove(_snapIdx, cfg.SnapPositions.Count); // Rückmeldung: "Position n/n"
                        break;
                    }
                    case "next_position":
                        CycleSnapPosition();
                        break;
                    case "reset_position":
                    {
                        var cfg = ConfigManager.Load();
                        cfg.OsdX = cfg.OsdY = null;
                        cfg.MediaOsdX = cfg.MediaOsdY = null;
                        cfg.OsdCornerPreset = cfg.MediaCornerPreset = "custom";
                        cfg.SnapIndependent = false;
                        ConfigManager.Save(cfg);
                        OnSettingsConfigApplied();
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"Media-Menü {action}: {ex.Message}");
            }
        }

        /// <summary>Eigener Hotkey (custom_hotkeys) hat ausgelöst: Aktion aus Input.HotkeyActions, danach die Rückmeldung (feedback, null = keine).</summary>
        private async void RunHotkeyAction(string action, Config.HotkeyFeedback? feedback)
        {
            try
            {
                var cfg = ConfigManager.Load();
                bool? state = null;  // An/Aus für die OSD-Karte der Rückmeldung (null = ohne)
                string? detail = null;
                switch (action)
                {
                    case "flyout_toggle":
                        if (_mediaOsd?.IsVisible == true)
                        {
                            bool ownPlace = _mediaOsd.KeepOwnPosition;
                            _mediaOsd.HideNow();
                            if (!ownPlace && IsCombinedLayout()) _osd?.HideNow(); // wie Wegklicken: zusammen verschwinden beide
                        }
                        else await ShowMediaAsync();
                        state = _mediaOsd?.IsVisible == true;
                        break;
                    case "flyout_show":
                        await ShowMediaAsync();
                        break;
                    case "pin":
                    {
                        bool wasPinned = _mediaOsd?.IsVisible == true && _mediaOsd.Pinned;
                        await ShowMediaAsync();
                        if (_mediaOsd?.IsVisible == true) _mediaOsd.Pinned = !wasPinned;
                        state = _mediaOsd?.Pinned == true;
                        break;
                    }
                    case "keep":
                    {
                        // die App, die gerade spielt (sonst die gezeigte), in „Dauerhaft anzeigen“ aufnehmen bzw. herausnehmen
                        var sources = _media.GetSources();
                        var source = sources.FirstOrDefault(x => x.AppId == _media.CurrentAppId && x.IsPlaying)
                            ?? sources.FirstOrDefault(x => x.IsPlaying) ?? sources.FirstOrDefault(x => x.AppId == _media.CurrentAppId);
                        if (source == null) break;
                        bool wasVisible = _mediaOsd?.IsVisible == true;
                        bool kept = false;
                        ConfigManager.Update(c =>
                        {
                            kept = Media.MediaController.IsListed(source, c.MediaKeepApps);
                            if (kept) c.MediaKeepApps.RemoveAll(name => Media.MediaController.IsListed(source, new[] { name }));
                            else c.MediaKeepApps.Add(source.Label);
                        });
                        Logger.Info($"Dauerhaft anzeigen per Hotkey: {source.Label} {(kept ? "aus" : "an")}");
                        if (!ReferenceEquals(source.Session, null) && source.AppId != _media.CurrentAppId) _media.ShowSource(source.Session);
                        RefreshKeep();
                        if (!kept || wasVisible) await ShowMediaAsync(); // an: Flyout zeigt die App; aus: nur auffrischen, falls sichtbar (blendet danach aus)
                        state = !kept;
                        detail = source.Label;
                        break;
                    }
                    case "play_pause":
                        if (_media.HasSession) _media.TogglePlayPause(); else _media.TogglePlayPauseCurrent();
                        break;
                    case "next":
                        _media.Next();
                        break;
                    case "prev":
                        _media.Previous();
                        break;
                    case "skip_fwd":
                    case "skip_back":
                        _media.SkipBy(TimeSpan.FromSeconds(cfg.SkipSeconds() * (action == "skip_fwd" ? 1 : -1)), playingSource: true);
                        detail = cfg.SkipSeconds().ToString();
                        break;
                    case "switch_source":
                        _media.CycleSource(cfg.MediaSwitchMode == "select");
                        break;
                    case "shuffle":
                    {
                        var info = await _media.GetInfoAsync();
                        if (info?.ShuffleEnabled == true)
                        {
                            _media.SetShuffle(!info.ShuffleActive);
                            state = !info.ShuffleActive;
                        }
                        break;
                    }
                    case "repeat":
                    {
                        var info = await _media.GetInfoAsync();
                        if (info?.RepeatEnabled == true)
                        {
                            int mode = (info.RepeatMode + 1) % 3;
                            _media.SetRepeat(mode);
                            detail = mode switch { 1 => Loc.T("Titel wiederholen", "Repeat track"), 2 => Loc.T("Liste wiederholen", "Repeat list"), _ => Loc.T("Wiederholen", "Repeat") };
                            state = mode != 0;
                        }
                        break;
                    }
                    case "next_position":
                    case "save_position":
                    case "reset_position":
                        OnMediaMenuAction(action);
                        break;
                    case "settings":
                        OpenSettings();
                        break;
                }
                Logger.Info($"Eigener Hotkey: {action}{(state is bool on ? on ? " → an" : " → aus" : "")}"); // ohne App-Namen/Titel
                bool glowOnFlyout = feedback != null && ShowHotkeyFeedback(action, feedback, state, detail);
                // „Dauerhaft anzeigen“ bzw. „Anheften“ ausgeschaltet: Flyout blendet aus – nach dem Leuchtrand, wenn er daran läuft
                if (state == false && action is "keep" or "pin") _mediaOsd?.HideSoon(glowOnFlyout ? feedback!.DurationMs : 300);
            }
            catch (Exception ex)
            {
                Logger.Error($"Eigener Hotkey {action}: {ex.Message}");
            }
        }

        /// <summary>
        /// Rückmeldung eines eigenen Hotkeys: Ton, Leuchtrand um das sichtbare Flyout und/oder um eine kurze OSD-Karte mit der Aktion.
        /// Soll der Rand ans Flyout, das aber nicht (mehr) sichtbar ist (z. B. gerade ausgeblendet), läuft er an der OSD-Karte.
        /// Zeigt die Aktion selbst eine OSD-Karte (nächste/gespeicherte Position), läuft der Rand an dieser.
        /// Hat die Aktion etwas ausgeschaltet (state false), gilt die Einstellung für „Aus“: andersherum, eigene Farben, eigener Ton.
        /// </summary>
        /// <returns>true, wenn der Rand am Flyout läuft.</returns>
        private bool ShowHotkeyFeedback(string action, Config.HotkeyFeedback fb, bool? state, string? detail)
        {
            bool off = state == false;
            Audio.FeedbackSound.Play(fb.SoundFor(off));
            if (fb.Where == "none" || Input.HotkeyActions.Find(action) is not { } item) return false;
            bool atFlyout = fb.Where is "flyout" or "both", atOsd = fb.Where is "osd" or "both";
            bool onFlyout = atFlyout && _mediaOsd?.IsVisible == true;
            if (onFlyout) _mediaOsd!.PlayGlow(fb, off);
            else if (atFlyout) atOsd = true;
            if (!atOsd || _osd == null) return onFlyout;
            System.Windows.Media.Color? cover = fb.Colors == "cover" ? _mediaOsd?.GlowSeed() : null;
            if (action is "next_position" or "save_position")
            {
                // die Positions-Karte erscheint erst gleich (über den Dispatcher)
                Dispatcher.BeginInvoke(new Action(() => _osd.TopCard?.PlayGlow(fb, cover, off)), System.Windows.Threading.DispatcherPriority.Background);
                return onFlyout;
            }
            _osd.ShowAction(item.Glyph, Input.HotkeyActions.Short(action, detail), state, fb.DurationMs + 300)?.PlayGlow(fb, cover, off);
            return onFlyout;
        }

        // „Quelle wechseln“ wählt nur (media_switch_mode "select") bzw. die Geste ist an – für den Play/Pause-Abgriff im Hook
        private volatile bool _selectMode, _switchGesture;
        // Play/Pause-Taste steuert immer die Quelle im Flyout (media_playpause_shown)
        private volatile bool _playPauseShown;
        // Quellen im Flyout: höchstens so viele, Browser-Videos einzeln (MediaController.SourceOptions)
        private volatile int _sourcesMax = 4, _sourcesIdle;
        private volatile bool _sourcesTabs = true, _sourcesIdleTabs;
        private volatile IReadOnlyList<string> _sourcesFixed = Array.Empty<string>(); // feste Quellen (media_sources_fixed)
        private volatile IReadOnlyList<string> _skipExcluded = Array.Empty<string>(); // Apps ohne Skip (media_skip_exclude)
        private volatile string _skipExcludeMode = "pass"; // pass = Taste durchlassen, track = Titel wechseln

        // Skip-Hotkey gehalten (media_skip_hold): weiter skippen bzw. vorspulen
        private const int SkipRepeatDelayMs = 450, SkipRepeatMs = 300, SkipFfDelayMs = 350;
        private readonly System.Windows.Threading.DispatcherTimer _skipHoldTimer = new();
        private int _skipHoldDir;       // gehaltene Richtung (0 = keine)
        private bool _skipTapPending;   // Vorspulen: kurz gedrückt = beim Loslassen einmal skippen
        private bool _skipFfWaiting;    // Timer wartet aufs Vorspulen (sonst: wiederholen)
        private bool _skipFfActive;
        private bool _skipLiveCheck;    // „Skip vor“ gehalten: Livestream hinter Live → zu Live, auf Live → vorspulen (media_skip_live)
        private bool _skipOnce;         // Modus „Einmal skippen“: Timer läuft nur für den Livestream
        private int _skipPress;         // Zähler der Drücke: nach einem await gilt das Ergebnis nur für denselben Druck

        private void DoSkip(int dir) => _media.SkipBy(TimeSpan.FromSeconds(ConfigManager.Load().SkipSeconds() * dir), playingSource: true);

        /// <summary>
        /// Skip-Hotkey gedrückt: einmal skippen; bei „Weiter skippen“ (bzw. zurück beim Vorspulen) nach kurzer Zeit wiederholen; bei
        /// „Vorspulen“ (vor) erst beim Loslassen oder nach SkipFfDelayMs entscheiden. „Skip vor“ gehalten springt bei einem Livestream
        /// hinter Live zu Live und spult auf Live vor (media_skip_live, in jedem Modus); sonst geht es weiter wie eingestellt.
        /// </summary>
        private void OnSkipPressed(int dir)
        {
            var cfg = ConfigManager.Load();
            _skipHoldTimer.Stop();
            if (_skipFfActive) { _skipFfActive = false; _media.StopFastForward(); }
            if (_skipExcluded.Count > 0 && _media.RefreshSkipExcluded())
            {
                // App ohne Skip: „Titel wechseln“ = ein Titel weiter bzw. zurück, kein Halten; „Taste durchlassen“ erledigt der
                // Hook (hier nur, wenn sich das Ziel gerade erst geändert hat: dieser Druck bewirkt nichts)
                _skipHoldDir = 0;
                _skipTapPending = false;
                if (cfg.MediaSkipExcludeMode == "track")
                {
                    _media.SkipTrack(dir);
                    Logger.Info($"Skip-Hotkey bei App ohne Skip: {(dir > 0 ? "nächster" : "voriger")} Titel");
                }
                return;
            }
            _skipHoldDir = dir;
            _skipPress++;
            _skipTapPending = false;
            _skipLiveCheck = dir > 0 && cfg.MediaSkipLive;
            _skipOnce = false;
            if (cfg.MediaSkipHold == "ff" && dir > 0)
            {
                _skipTapPending = true;   // nur getippt: Skip beim Loslassen
                _skipFfWaiting = true;
                StartSkipTimer(SkipFfDelayMs);
                return;
            }
            DoSkip(dir);
            _skipFfWaiting = false;
            if (cfg.MediaSkipHold is "repeat" or "ff") StartSkipTimer(SkipRepeatDelayMs);
            else if (_skipLiveCheck)
            {
                _skipOnce = true;
                StartSkipTimer(SkipRepeatDelayMs);
            }
        }

        private void StartSkipTimer(int ms)
        {
            _skipHoldTimer.Interval = TimeSpan.FromMilliseconds(ms);
            _skipHoldTimer.Start();
        }

        private async void OnSkipHoldTick(object? sender, EventArgs e)
        {
            // async void am Timer: ein Fehler (z. B. Session gerade weg) darf die App nicht beenden
            try { await SkipHoldTickAsync(); }
            catch (Exception ex) { Logger.Error($"Skip halten: {ex.Message}"); }
        }

        private async Task SkipHoldTickAsync()
        {
            int dir = _skipHoldDir, press = _skipPress;
            if (dir == 0) { _skipHoldTimer.Stop(); return; }
            if (_skipLiveCheck)
            {
                // Gehalten: Livestream hinter Live → zu Live springen, dann nichts weiter bis zum Loslassen; schon auf Live → vorspulen
                // bis zum Loslassen (die Erweiterung geht auf normales Tempo, wenn der Puffer leer ist)
                _skipLiveCheck = false;
                _skipHoldTimer.Stop();
                _skipTapPending = false;
                bool wentLive = await _media.GoLiveAsync();
                if (wentLive) Logger.Info("Skip gehalten: zu Live gesprungen");
                if (press != _skipPress) return; // inzwischen neu gedrückt
                if (wentLive) { _skipFfWaiting = false; return; }
                if (_skipHoldDir != dir) return; // losgelassen
                var lc = ConfigManager.Load();
                bool liveFf = await _media.StartFastForwardAsync(lc.MediaSkipFfSpeed is 4 or 8 ? lc.MediaSkipFfSpeed : 2, liveOnly: true);
                if (press != _skipPress || _skipHoldDir != dir) // inzwischen losgelassen bzw. neu gedrückt
                {
                    if (liveFf) _media.StopFastForward();
                    return;
                }
                if (liveFf) { _skipFfWaiting = false; _skipFfActive = true; return; }
                if (_skipOnce) return; // „Einmal skippen“
                if (!_skipFfWaiting)
                {
                    DoSkip(dir); // weiter skippen
                    StartSkipTimer(SkipRepeatMs);
                    return;
                }
            }
            if (!_skipFfWaiting)
            {
                _skipHoldTimer.Interval = TimeSpan.FromMilliseconds(SkipRepeatMs);
                DoSkip(dir); // weiter skippen
                return;
            }
            // gehalten: vorspulen; geht das nicht (andere App, Livestream …), weiter skippen
            _skipHoldTimer.Stop();
            _skipFfWaiting = false;
            _skipTapPending = false;
            var cfg = ConfigManager.Load();
            double speed = cfg.MediaSkipFfSpeed is 4 or 8 ? cfg.MediaSkipFfSpeed : 2;
            bool started = await _media.StartFastForwardAsync(speed);
            if (_skipHoldDir != dir || press != _skipPress) // inzwischen losgelassen
            {
                if (started) _media.StopFastForward();
                return;
            }
            if (started)
            {
                _skipFfActive = true;
                return;
            }
            DoSkip(dir);
            StartSkipTimer(SkipRepeatMs);
        }

        private void OnSkipReleased(int dir)
        {
            if (dir != _skipHoldDir) return;
            _skipHoldTimer.Stop();
            _skipHoldDir = 0;
            if (_skipTapPending)
            {
                _skipTapPending = false;
                DoSkip(dir);
            }
            if (_skipFfActive)
            {
                _skipFfActive = false;
                _media.StopFastForward();
            }
        }

        /// <summary>Werte für den Play/Pause-Abgriff im Hook (Start und nach jeder Config-Änderung).</summary>
        private void UpdateMediaKeys(AppConfig cfg)
        {
            _selectMode = cfg.MediaSwitchMode == "select";
            _switchGesture = cfg.MediaSwitchEnabled;
            _playPauseShown = cfg.MediaPlayPauseShown;
            _sourcesMax = cfg.MediaSourcesMax;
            _sourcesTabs = cfg.MediaSourcesTabs;
            _sourcesIdle = cfg.MediaSourcesIdle;
            _sourcesIdleTabs = cfg.MediaSourcesIdleTabs;
            _media.SourceOptions ??= () => (_sourcesMax, _sourcesTabs, _sourcesIdle, _sourcesIdleTabs);
            _sourcesFixed = cfg.MediaSourcesFixed.ToList();
            _media.FixedSources ??= () => _sourcesFixed;
            _skipExcluded = cfg.MediaSkipExclude.ToList();
            _skipExcludeMode = cfg.MediaSkipExcludeMode;
            _media.SkipExcluded ??= () => _skipExcluded;
            _media.ApplySkipExclude();
        }

        // ── Maus-Modus: Mausrad über dem Fenster einer App mit Ton regelt deren Lautstärke ──
        private Input.MouseWheelVolume? _mouseWheel;
        private System.Windows.Threading.DispatcherTimer? _audioNamesTimer;
        private volatile HashSet<string> _audioNames = new(); // Apps mit Audio-Session (für den Maus-Hook, ohne COM im Hook)

        private void SetupMouseMode()
        {
            _mouseWheel = new Input.MouseWheelVolume { HasAudio = name => _audioNames.Contains(name) };
            _mouseWheel.Wheel += OnMouseWheelVolume;
            if (_hook != null) _hook.MouseModeHotkeyPressed += () => Dispatcher.BeginInvoke(new Action(() => SetMouseMode(!(_mouseWheel?.IsOn ?? false), true)));
            SetMouseMode(ConfigManager.Load().MouseMode, false);
        }

        /// <summary>Maus-Modus ein- oder ausschalten (Hotkey, Tray, Start); feedback = kurze OSD-Karte.</summary>
        public void SetMouseMode(bool on, bool feedback)
        {
            if (_mouseWheel == null) return;
            if (on)
            {
                RefreshAudioNames();
                _audioNamesTimer ??= new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
                _audioNamesTimer.Tick -= OnAudioNamesTick;
                _audioNamesTimer.Tick += OnAudioNamesTick;
                _audioNamesTimer.Start();
            }
            else _audioNamesTimer?.Stop();
            bool was = _mouseWheel.IsOn;
            _mouseWheel.Set(on);
            if (ConfigManager.Load().MouseMode != on) ConfigManager.Update(c => c.MouseMode = on);
            if (was != on) Logger.Info($"Maus-Modus {(on ? "an" : "aus")}");
            if (feedback) _osd?.ShowAction("\uE962", Loc.T("Maus-Modus", "Mouse mode"), on, 1500); // Mouse
        }

        private void OnAudioNamesTick(object? sender, EventArgs e) => RefreshAudioNames();

        private void RefreshAudioNames()
        {
            try { _audioNames = _audio.GetSessions().Select(s => s.ProcessName).ToHashSet(StringComparer.OrdinalIgnoreCase); }
            catch { /* beim nächsten Mal */ }
        }

        private void OnMouseWheelVolume(string app, int notches)
        {
            try
            {
                var cfg = ConfigManager.Load();
                var sessions = _audio.GetSessions().Where(s => string.Equals(s.ProcessName, app, StringComparison.OrdinalIgnoreCase)).ToList();
                if (sessions.Count == 0) return;
                var results = _audio.ChangeVolume(cfg, notches, _spotify, _youtube, sessions);
                if (results.Count > 0) _osd?.Show(results, false);
            }
            catch (Exception ex)
            {
                Logger.Error($"Maus-Modus: {ex.Message}");
            }
        }

        /// <summary>Profil „Windows-Lautstärke über Windows“: Lautstärke-Tasten gehen an Windows durch.</summary>
        private void UpdateVolumeRouting(AppConfig cfg)
        {
            UpdateMediaKeys(cfg);
            if (_hook != null) _hook.PassVolumeKeys = cfg.VolumeRoute() == "windows";
        }

        /// <summary>Entspricht _exec() in _do_vol().</summary>
        private void ApplyVolume(int steps)
        {
            var cfg = ConfigManager.Load();
            if (cfg.VolumeRoute() == "master")
            {
                // Lite-Modus bzw. Profil „Windows-Lautstärke über KnobFlyout“
                var master = new List<(string Name, int Value)> { ("Windows", SessionVolumeController.ChangeMaster(steps * cfg.Step)) };
                _osd?.Show(master, false);
                ToTutorial(t => t.OnVolumeResult(master, steps));
                ToSettings(w => w.OnVolumeResult(master));
                return;
            }
            var results = _audio.ChangeVolume(cfg, steps, _spotify, _youtube);
            if (results.Count > 0) _osd?.Show(results, false, _targetApp?.Selection(cfg));
            ToTutorial(t => t.OnVolumeResult(results, steps));
            ToSettings(w => w.OnVolumeResult(results));
        }

        /// <summary>Entspricht _exec() in _do_mute().</summary>
        private void ApplyMute()
        {
            var cfg = ConfigManager.Load();
            if (cfg.VolumeRoute() == "master")
            {
                bool muted = SessionVolumeController.ToggleMasterMute();
                var m = new List<(string Name, bool Muted)> { ("Windows", muted) };
                ToTutorial(t => t.OnMuteResult(m));
                ToSettings(w => w.OnMuteResult(m));
                _osd?.Show(new List<(string, int)> { ("Windows", SessionVolumeController.ReadMaster()) }, muted);
                return;
            }
            var r = _audio.ToggleMute(cfg, _spotify, _youtube);
            ToTutorial(t => t.OnMuteResult(r));
            ToSettings(w => w.OnMuteResult(r));
            if (r.Count == 0) return;
            _osd?.Show(r.Select(x => (x.Name, 0)).ToList(), r[0].Muted, _targetApp?.Selection(cfg));
        }

        /// <summary>Entspricht _do_profile_cycle()/_do_profile_cycle_impl() inkl. Skip-Modus.</summary>
        private void CycleProfile()
        {
            if (ConfigManager.Load().LiteMode) return; // Lite-Modus: keine Profile
            if (!Monitor.TryEnter(_profileLock)) return; // läuft schon ein Wechsel → ignorieren
            try
            {
                var cfg = ConfigManager.Load();
                var keys = ProfileDefinitions.Keys(cfg);
                string current = keys.Contains(cfg.ActiveProfile) ? cfg.ActiveProfile : keys[0];

                if (!cfg.SkipEmptyProfiles)
                {
                    int i = Array.IndexOf(keys, current);
                    cfg.ActiveProfile = keys[(i + 1) % keys.Length];
                    SaveActiveProfile(cfg.ActiveProfile);
                    _audio.InvalidateCache();
                    _osd?.ShowProfileSwitch();
                    return;
                }

                _audio.InvalidateCache();
                var sess = _audio.GetSessions();
                // Profile mit Windows-Lautstärke haben keine Apps, sind aber immer „belegt“
                var active = keys.Where(k => cfg.ProfileList.Any(p => p.Key == k && p.SystemVolume.Length > 0) || _audio.ProfileHasActive(k, cfg, sess)).ToList();

                if (active.Count == 0)
                {
                    _osd?.ShowProfileSwitch();
                    return;
                }

                if (active.Count == 1)
                {
                    cfg.ActiveProfile = active[0];
                    SaveActiveProfile(cfg.ActiveProfile);
                    _audio.InvalidateCache();
                    _osd?.ShowProfileSwitch();
                    return;
                }

                int idx = Array.IndexOf(keys, current);
                for (int step = 1; step <= keys.Length; step++)
                {
                    string next = keys[(idx + step) % keys.Length];
                    if (!active.Contains(next)) continue;
                    cfg.ActiveProfile = next;
                    SaveActiveProfile(next);
                    _audio.InvalidateCache();
                    _osd?.ShowProfileSwitch();
                    return;
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"CycleProfile: {ex.Message}");
            }
            finally
            {
                Monitor.Exit(_profileLock);
            }
        }

        /// <summary>Nur das aktive Profil speichern, alles andere bleibt wie auf der Platte (siehe ConfigManager.Update).</summary>
        private static void SaveActiveProfile(string key) => ConfigManager.Update(c => c.ActiveProfile = key);

        /// <summary>
        /// „Nur eine App steuern“ (TargetAppTracker): Knopf über SessionVolumeController.Narrow, Skip über MediaController.PreferredSource,
        /// Play/Pause-Taste und Hotkey über den Hook, Quellen im Flyout wählen nur aus (MediaController.PickOnly).
        /// </summary>
        private void SetupTargetApp()
        {
            var t = _targetApp = new TargetAppTracker(_audio, _media, _youtube);
            _audio.Narrow = t.Narrow;
            _youtube.PreferredTab = t.PreferredTab; // Knopf: gewählter Video-Tab statt des zuletzt gestarteten
            t.Changed += (_, _) => Dispatcher.BeginInvoke(new Action(OnTargetAppChanged));
            _media.PreferredSource = () => t.MediaTarget()?.Session;
            _media.PreferredTab = () => t.TabTarget();
            _media.Bridge = _youtube;
            _media.SplitTabs = () => t.On;
            _media.PickOnly = () => t.On;
            _media.SourcePicked += source => Dispatcher.BeginInvoke(new Action(() =>
            {
                var cfg = ConfigManager.Load();
                if (t.SelectSource(cfg, source) != null) ShowTargetOsd(cfg);
            }));
            if (_hook != null)
            {
                _hook.TargetHotkeyActive = () => t.On;
                // Play/Pause gehört KnobFlyout: Quelle im Flyout (Einstellung), Ziel-App, oder „Quelle wechseln“ wählt nur
                // (dann steuert die Taste die gewählte Quelle)
                _hook.PlayPauseToTarget = () => (_playPauseShown && _media.HasSession) || t.RoutesMedia
                    || (_selectMode && (_switchGesture || _media.UserPicked));
                _hook.TargetAppHotkeyPressed += () => Dispatcher.BeginInvoke(new Action(() => CycleTargetApp(+1)));
                _hook.PlayPausePressed += () => Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (_playPauseShown && _media.HasSession) { _media.TogglePlayPause(); return; } // Quelle bzw. Video-Tab im Flyout
                    if (t.TabTarget() is { } tab && _youtube.Command(tab, "toggle")) return; // Video-Tab
                    var source = t.MediaTarget();
                    if (source != null) _media.TogglePlayPause(source.Session);
                    else if (_media.UserPicked) _media.TogglePlayPause();    // per „Quelle wechseln“ gewählte (auch Video-Tab)
                    else _media.TogglePlayPauseCurrent();                    // wie Windows: aktuelle Session
                }));
            }
            t.Apply(ConfigManager.Load());
        }

        /// <summary>Ziel von selbst gewechselt (neu gestartete App wird Ziel, das alte Ziel wurde beendet): Flyout zeigt jetzt dessen Wiedergabe.</summary>
        private async void OnTargetAppChanged()
        {
            try
            {
                if (_targetApp?.TabTarget() is { } tab)
                {
                    if (tab == _media.CurrentTab) return;
                    _media.ShowTab(tab); // Changed → Flyout zeigt den Tab
                    return;
                }
                var source = _targetApp?.MediaTarget();
                if (source == null || (source.AppId == _media.CurrentAppId && _media.CurrentTab == null)) return;
                _media.ShowSource(source.Session);
                await ShowMediaAsync();
            }
            catch (Exception ex)
            {
                Logger.Error($"Ziel-App: {ex.Message}");
            }
        }

        /// <summary>Hotkey bzw. Klick/Mausrad im OSD: nächste (dir +1) oder vorige App wird Ziel.</summary>
        private void CycleTargetApp(int dir)
        {
            var cfg = ConfigManager.Load();
            if (_targetApp?.Cycle(cfg, dir) == null) return;
            AfterTargetPicked(cfg);
        }

        /// <summary>Pill im OSD: diese App wird Ziel.</summary>
        private void PickTargetApp(string app)
        {
            var cfg = ConfigManager.Load();
            if (_targetApp?.Select(cfg, app) != true) return;
            AfterTargetPicked(cfg);
        }

        /// <summary>Neues Ziel von Hand gewählt: OSD zeigt es, das Flyout wechselt zu seiner Wiedergabe (taucht dafür nicht extra auf).</summary>
        private async void AfterTargetPicked(AppConfig cfg)
        {
            try
            {
                ShowTargetOsd(cfg);
                if (_targetApp?.TabTarget() is { } tab)
                {
                    // ShowTab meldet Changed → Flyout erscheint; von Hand gewählt soll es nur wechseln, wenn es schon zu sehen ist
                    if (tab != _media.CurrentTab && _mediaOsd != null && _mediaOsd.IsVisible) _media.ShowTab(tab);
                    return;
                }
                var source = _targetApp?.MediaTarget();
                if (source == null || (source.AppId == _media.CurrentAppId && _media.CurrentTab == null)) return;
                _media.ShowSource(source.Session);
                if (_mediaOsd != null && _mediaOsd.IsVisible) await ShowMediaAsync();
            }
            catch (Exception ex)
            {
                Logger.Error($"Ziel-App: {ex.Message}");
            }
        }

        /// <summary>Lautstärke-OSD der Ziel-App mit Auswahl (ohne etwas zu ändern).</summary>
        private void ShowTargetOsd(AppConfig cfg)
        {
            if (cfg.VolumeRoute() != "apps") return;
            var states = _audio.ReadControlled(cfg, _spotify, _youtube);
            if (states.Count == 0) return;
            _osd?.Show(states.Select(x => (x.Name, x.Value)).ToList(), states[0].Muted, _targetApp?.Selection(cfg));
        }

        /// <summary>Automatisch wechseln: eine zugewiesene App hat neu losgespielt → ihr Profil aktiv.</summary>
        private void AutoSwitchProfile(string profile, string app)
        {
            if (!Monitor.TryEnter(_profileLock)) return; // Wechsel per Hotkey läuft gerade
            try
            {
                var cfg = ConfigManager.Load();
                if (!cfg.AutoProfile || cfg.LiteMode || cfg.ActiveProfile == profile || !ProfileDefinitions.Keys(cfg).Contains(profile)) return;
                cfg.ActiveProfile = profile;
                SaveActiveProfile(profile);
                _audio.InvalidateCache();
                Logger.Info($"Profil automatisch gewechselt: {profile} ({app} spielt)");
                if (cfg.AutoProfileOsd) _osd?.ShowProfileSwitch();
                UpdateVolumeRouting(cfg);
            }
            catch (Exception ex)
            {
                Logger.Error($"AutoSwitchProfile: {ex.Message}");
            }
            finally
            {
                Monitor.Exit(_profileLock);
            }
        }

        private Settings.SettingsWindow? _settingsWindow;

        private System.Windows.Threading.DispatcherTimer? _newAppTimer;
        private Osd.NewAppOsd? _newAppOsd;
        private string? _newAppShown; // App des gerade sichtbaren Popups (steht nicht mehr in der Warteschlange)
        private readonly System.Collections.Generic.Queue<string> _newAppQueue = new();

        /// <summary>
        /// Entspricht der "OSD-Popup"-Zuweisung aus dem Python-Original: prüft alle 3s, ob eine
        /// Session mit aktivem Sound auftaucht, die noch keinem Profil zugewiesen, nicht
        /// ausgeschlossen und noch nicht "gesehen" wurde, und zeigt dafür ein klickbares
        /// Zuweisungs-OSD (siehe Osd/NewAppOsd.cs). Läuft nur ein Popup gleichzeitig; weitere
        /// neue Apps werden angehängt und danach nacheinander gezeigt.
        /// </summary>
        private void StartNewAppDetection()
        {
            _newAppTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _newAppTimer.Tick += (_, _) => CheckForNewApps();
            _newAppTimer.Start();
        }

        private void CheckForNewApps()
        {
            try
            {
                var cfg = ConfigManager.Load();
                if (cfg.LiteMode) return; // Lite-Modus: keine Profile, also auch nichts einzusortieren
                var seen = cfg.SeenApps.Select(a => a.ToLowerInvariant()).ToHashSet();
                var excluded = cfg.Exclude.Select(a => a.ToLowerInvariant()).ToHashSet();
                var assigned = cfg.Profiles.Values.SelectMany(v => v).Select(a => a.ToLowerInvariant()).ToHashSet();
                var autoAssigned = new System.Collections.Generic.List<(string Process, string Profile)>();
                if (!cfg.NewAppPopup) _newAppOsd?.Close(); // gerade abgeschaltet

                foreach (var s in _audio.GetSessions())
                {
                    if (s.State != NAudio.CoreAudioApi.Interfaces.AudioSessionState.AudioSessionStateActive) continue;
                    var key = s.ProcessName.ToLowerInvariant();
                    if (seen.Contains(key) || excluded.Contains(key) || assigned.Contains(key)) continue;
                    // Gerade angezeigt oder schon eingereiht: nicht erneut einreihen (sonst kommt das
                    // Popup derselben App nach dem Zuweisen gleich noch einmal).
                    if (string.Equals(_newAppShown, s.ProcessName, StringComparison.OrdinalIgnoreCase)) continue;

                    // Erkannte Art von App (Spiel, Browser, Musik, Kommunikation): ohne Popup ins passende Profil
                    var target = cfg.AutoAssign ? AppClassifier.TargetProfile(cfg, s.ProcessName, AppClassifier.ExePath(s.ProcessId)) : null;
                    if (target != null)
                    {
                        Settings.AppRow.Assign(cfg, s.ProcessName, target);
                        autoAssigned.Add((s.ProcessName, target));
                        assigned.Add(key);
                        seen.Add(key);
                        continue;
                    }

                    if (!cfg.NewAppPopup) continue; // nicht als gesehen gemerkt: Eingeschaltet fragt das Popup wieder
                    if (_newAppQueue.Any(q => string.Equals(q, s.ProcessName, StringComparison.OrdinalIgnoreCase))) continue;

                    _newAppQueue.Enqueue(s.ProcessName);
                    seen.Add(key); // im selben Durchlauf nicht zweimal einreihen
                }

                if (autoAssigned.Count > 0)
                {
                    // nur die Zuweisungen schreiben (dazwischen wurden Sessions und Pfade gelesen, die Config kann sich geändert haben)
                    ConfigManager.Update(c => { foreach (var (process, profile) in autoAssigned) Settings.AppRow.Assign(c, process, profile); });
                    _audio.InvalidateCache();
                    foreach (var (process, profile) in autoAssigned) Logger.Info($"Automatisch einsortiert: {process} → {profile}");
                    ToTutorial(t => t.OnAppsAutoAssigned(autoAssigned));
                }

                ShowNextNewAppPopup();
            }
            catch (Exception ex)
            {
                Logger.Error($"CheckForNewApps: {ex.Message}");
            }
        }

        private void ShowNextNewAppPopup()
        {
            // Während der Einführung kein Popup: Die App bleibt eingereiht und kommt beim nächsten Durchlauf danach.
            if (_newAppOsd != null || _tutorial != null) return;
            if (_newAppQueue.Count > 0 && !ConfigManager.Load().NewAppPopup) _newAppQueue.Clear();
            while (_newAppQueue.Count > 0)
            {
                var proc = _newAppQueue.Dequeue();
                if (IsKnownApp(ConfigManager.Load(), proc)) continue; // inzwischen zugewiesen/ausgeschlossen (z. B. in den Einstellungen)

                _newAppShown = proc;
                _newAppOsd = new Osd.NewAppOsd(proc);
                _newAppOsd.Closed += (_, _) =>
                {
                    _newAppOsd = null;
                    _newAppShown = null;
                    if (_hook != null) _hook.AssignPopupOpen = false;
                    ShowNextNewAppPopup();
                };
                _newAppOsd.Show();
                if (_hook != null) _hook.AssignPopupOpen = true; // Zuweisen-Tasten wirken nur jetzt
                return;
            }
        }

        private static bool IsKnownApp(AppConfig cfg, string proc)
        {
            var key = proc.ToLowerInvariant();
            return cfg.SeenApps.Any(a => a.ToLowerInvariant() == key)
                || cfg.Exclude.Any(a => a.ToLowerInvariant() == key)
                || cfg.Profiles.Values.Any(v => v.Any(a => a.ToLowerInvariant() == key));
        }

        private int _snapIdx = -1;

        /// <summary>Entspricht show_snap_move(): zyklt bei gehaltenem Profil-Hotkey durch cfg.snap_positions.</summary>
        private void CycleSnapPosition()
        {
            try
            {
                if (ConfigManager.Load().SnapPositions.Count == 0) return; // keine Position gespeichert → Halten macht nichts (kein Profilwechsel). „Mit der Maus verschieben“ gilt nur fürs Ziehen
                SnapPosition? pos = null;
                double? mediaHeight = null; // nur messen, wenn nötig (Fenster bauen kostet)
                var probeCfg = ConfigManager.Load();
                var cfg = ConfigManager.Update(c =>
                {
                    if (c.SnapPositions.Count == 0) return;

                    _snapIdx = (_snapIdx + 1) % c.SnapPositions.Count;
                    pos = c.SnapPositions[_snapIdx];
                    // Teile mit Kachel werden zur Kachel-Auswahl (stimmen nach jedem Auflösungswechsel), Teile ohne Kachel
                    // zur eigenen Position; „Zusammen“ mit zwei Stellen setzt das Anhängen aus (SnapPoints.ApplyTo)
                    SnapPoints.ApplyTo(c, pos, () => mediaHeight ??= SnapPoints.MediaHeight(probeCfg));
                });
                if (pos == null) return;
                // Protokoll: welche Position, wohin, und ob sie auf einem Bildschirm liegt (Meldung: „Fenster wird nicht verschoben“)
                var mons = Placement.Monitors();
                string Part(string? tile, string? device, int? x, int? y) => SnapPoints.IsTile(tile)
                    ? $"Kachel {tile} auf {(string.IsNullOrEmpty(device) ? "Hauptbildschirm" : device)}" : $"{x},{y}";
                Logger.Info($"Position {_snapIdx + 1}/{cfg.SnapPositions.Count}: OSD {Part(pos.OsdTile, pos.OsdDevice, pos.X, pos.Y)}"
                    + (pos.MediaX.HasValue || SnapPoints.IsTile(pos.MediaTile) ? $", Flyout {Part(pos.MediaTile, pos.MediaDevice, pos.MediaX, pos.MediaY)}" : "")
                    + (SnapPoints.IsTile(pos.OsdTile) || Placement.OnAnyMonitor(pos.X, pos.Y, mons) ? "" : " – liegt auf keinem Bildschirm")
                    + $" ({Placement.Describe(Placement.ToRefs(mons))})");
                _osdFollowsMedia = cfg.OsdFollowsMedia();

                _osd?.ShowSnapMove(_snapIdx, cfg.SnapPositions.Count);
                // ApplyPosition liest cfg.MediaOsdX/Y bzw. folgt dem Lautstärke-Anker - deckt alle Fälle ab.
                // Ist das Flyout gerade unsichtbar, setzt es sich beim nächsten Erscheinen selbst richtig.
                if (_mediaOsd != null && _mediaOsd.IsVisible)
                    _mediaOsd.ApplyPosition(cfg, _osd!);
            }
            catch (Exception ex)
            {
                Logger.Error($"CycleSnapPosition: {ex.Message}");
            }
        }

        private void OpenSettings()
        {
            if (_tutorial != null)
            {
                if (_settingsWindow == null) _settingsAfterTutorial = true;
                BringToFront(_tutorial);
                return;
            }
            if (_settingsWindow != null)
            {
                BringToFront(_settingsWindow);
                return;
            }

            // Einführung kommt beim Öffnen der Einstellungen, bis sie per Häkchen abgestellt ist.
            if (Settings.TutorialWindow.ShowWithSettings(ConfigManager.Load())) ShowTutorial(true);
            else OpenSettingsWindow("general");
        }

        private static void BringToFront(Window window)
        {
            if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
            window.Activate();
        }

        private Settings.TutorialWindow? _tutorial;
        private bool _settingsAfterTutorial; // Einführung schließen → Einstellungen öffnen

        /// <summary>Einführung ohne Besitzer (Programmstart oder vor den Einstellungen).</summary>
        private void ShowTutorial(bool thenSettings)
        {
            _settingsAfterTutorial = thenSettings;
            var t = NewTutorial();
            t.Closed += (_, _) =>
            {
                _tutorial = null;
                bool open = _settingsAfterTutorial || t.RequestedSettingsPage != null || t.RequestedTour;
                _settingsAfterTutorial = false;
                if (!open) { ScheduleTrim(TimeSpan.FromSeconds(2)); return; }
                var window = OpenSettingsWindow(t.RequestedSettingsPage ?? "general");
                if (t.RequestedTour) window.Dispatcher.BeginInvoke(new Action(window.StartTour), System.Windows.Threading.DispatcherPriority.ContextIdle);
            };
            _tutorial = t;
            t.Show();
            t.Activate();
        }

        /// <summary>Einführung aus den Einstellungen heraus (Allgemein → Einführung): Dialog über dem Fenster.</summary>
        private string? ShowTutorialDialog(Window owner)
        {
            var t = NewTutorial();
            t.Owner = owner;
            _tutorial = t;
            t.ShowDialog();
            _tutorial = null;
            return t.RequestedTour ? Settings.SettingsWindow.TourPage : t.RequestedSettingsPage;
        }

        private Settings.TutorialWindow NewTutorial()
        {
            var t = new Settings.TutorialWindow(_media);
            t.ConfigChanged += OnSettingsConfigApplied; // Taste, Sprache usw. wirken sofort
            // Knöpfe unter der Vorschau wirken wie der echte Knopf
            t.VolumeRequested += sign => _worker.EnqueueVolume(sign, ApplyVolume);
            t.MuteRequested += () => _worker.Enqueue(ApplyMute);
            t.ProfileOsdRequested += () => _osd?.ShowProfileSwitch();
            t.AutoAssignRequested += CheckForNewApps; // Automatik eingeschaltet: laufende Apps gleich einsortieren
            return t;
        }

        /// <summary>Tasten-Ereignis (Hook-Thread) an die offene Einführung weiterreichen, damit „Probier es aus“ reagiert.</summary>
        private void ToTutorial(Action<Settings.TutorialWindow> action)
        {
            if (_tutorial == null) return;
            Dispatcher.BeginInvoke(new Action(() => { if (_tutorial != null) action(_tutorial); }));
        }

        /// <summary>Wirkung des Knopfs an die offenen Einstellungen (Live-OSD in „Design anpassen“).</summary>
        private void ToSettings(Action<Settings.SettingsWindow> action)
        {
            if (_settingsWindow == null) return;
            Dispatcher.BeginInvoke(new Action(() => { if (_settingsWindow != null) action(_settingsWindow); }));
        }

        private Settings.SettingsWindow OpenSettingsWindow(string page)
        {
            var window = new Settings.SettingsWindow(_spotify, _youtube, null, page, _media);
            AttachSettings(window);
            window.Show();
            window.Activate();
            return window;
        }

        /// <summary>
        /// Merkt sich das aktuelle Settings-Fenster. Bei einem Farbschema-Wechsel ersetzt sich das
        /// Fenster durch ein neues (Replaced) - dann zeigt _settingsWindow auf das neue, und das
        /// Schließen des alten setzt den Verweis nicht fälschlich auf null.
        /// </summary>
        private void AttachSettings(Settings.SettingsWindow window)
        {
            _settingsWindow = window;
            window.Closed += (_, _) =>
            {
                if (ReferenceEquals(_settingsWindow, window)) _settingsWindow = null;
                ScheduleTrim(TimeSpan.FromSeconds(2));
            };
            window.Replaced += AttachSettings;
            window.ConfigApplied += OnSettingsConfigApplied;
            window.TutorialRequested += ShowTutorialDialog;
        }

        private System.Windows.Threading.DispatcherTimer? _trimTimer;

        /// <summary>Speicher freigeben, sobald Einstellungen und Einführung zu sind (Hintergrundbetrieb bleibt schlank).</summary>
        private void ScheduleTrim(TimeSpan delay)
        {
            if (_trimTimer == null)
            {
                _trimTimer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                _trimTimer.Tick += (_, _) =>
                {
                    _trimTimer.Stop();
                    if (_settingsWindow != null || _tutorial != null) return;
                    MemoryTrim.Run();
                };
            }
            _trimTimer.Stop();
            _trimTimer.Interval = delay;
            _trimTimer.Start();
        }

        /// <summary>Settings hat gespeichert, Positionen zurückgesetzt oder die Config neu geladen: Sprache übernehmen, Flyouts neu ausrichten.</summary>
        private void OnSettingsConfigApplied()
        {
            var cfg = ConfigManager.Load();
            UpdateVolumeRouting(cfg);
            Osd.NativeFlyout.Apply(cfg.HideWindowsFlyout);
            Loc.Apply(cfg);
            _hook?.ReloadConfig();
            _osdFollowsMedia = cfg.OsdFollowsMedia();
            _audio.InvalidateCache();
            _youtube.Apply(cfg);
            _autoProfile?.Apply(cfg);
            _targetApp?.Apply(cfg);
            if (_mouseWheel != null && _mouseWheel.IsOn != cfg.MouseMode) SetMouseMode(cfg.MouseMode, false);
            if (_mediaOsd != null && _mediaOsd.IsVisible)
                _mediaOsd.ApplyPosition(cfg, _osd!);
            _osd?.Reposition();
            RefreshKeep();
        }

        /// <summary>Das Programm wird beendet: Fenster fragen nicht mehr nach ungespeicherten Änderungen.</summary>
        public bool IsExiting { get; private set; }

        protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
        {
            IsExiting = true;
            base.OnSessionEnding(e);
        }

        protected override void OnExit(ExitEventArgs e)
        {
            IsExiting = true;
            Osd.NativeFlyout.Apply(false); // Windows-Flyout nach dem Beenden wieder normal
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            _newAppTimer?.Stop();
            _newAppOsd?.Close();
            _settingsAfterTutorial = false;
            _tutorial?.Close();
            _settingsWindow?.Close();
            _hook?.Dispose();
            _tray?.Dispose();
            _worker.Dispose();
            _autoProfile?.Dispose();
            _mouseWheel?.Dispose();
            _audioNamesTimer?.Stop();
            _targetApp?.Dispose();
            _audio.Dispose();
            _spotify.Dispose();
            _youtube.Dispose();
            _media.Dispose();
            _mediaOsd?.Close();
            _openSettingsWait?.Unregister(null);
            _openSettingsSignal?.Dispose();
            _singleInstanceMutex?.Dispose();
            base.OnExit(e);
        }
    }
}
