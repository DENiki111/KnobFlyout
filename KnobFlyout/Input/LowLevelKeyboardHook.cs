using System.Runtime.InteropServices;
using System.Windows.Threading;
using KnobFlyout.Config;
using static KnobFlyout.Input.NativeMethods;

namespace KnobFlyout.Input
{
    /// <summary>
    /// Entspricht _hook_callback()/_install_hook()/setup_hook() aus knob_service.py.
    /// Läuft auf dem WPF-Main-Thread (Dispatcher liefert die Message-Pump). Die Event-Handler
    /// müssen sofort zurückkehren (LowLevelHooksTimeout).
    ///
    /// Profil-Hotkey (aus config "profile_hotkey"): wird geblockt, Kurzdruck löst beim KeyUp
    /// den Profilwechsel aus. Langdruck (>= snap_hold_ms) löst stattdessen SnapCycleRequested aus
    /// (siehe StartLongPressWatch/_wait_long_press-Äquivalent), kein Profilwechsel in dem Fall.
    /// </summary>
    public class LowLevelKeyboardHook : IDisposable
    {
        private const int HookRefreshMs = 20000;
        private const int HotkeyCfgRefreshMs = 2000;

        private IntPtr _hookHandle = IntPtr.Zero;
        private LowLevelKeyboardProc? _procRef;
        private DispatcherTimer? _watchdog;
        private DispatcherTimer? _cfgTimer;
        private long _cfgStamp; // Stand der config.json beim letzten Nachladen
        private bool _loggedInstall;

        private readonly HashSet<int> _modsHeld = new();
        private readonly HashSet<int> _lockKeysDown = new(); // gedrückte Feststelltasten (Wiederholungen ignorieren)
        private HashSet<int> _targetMods = new();
        private int _targetMain;
        private int _holdMs = 600;
        private bool _repeatFast = true;
        private long _pressStart; // 0 = Hotkey nicht gedrückt
        private bool _longFired;
        private DispatcherTimer? _longPressTimer;

        // Globale Hotkeys für 10 s vor/zurück (leer = deaktiviert); feuern einmal pro Tastendruck.
        private HashSet<int> _skipFwdMods = new();
        private int _skipFwdMain;
        private bool _skipFwdDown;
        private HashSet<int> _skipBackMods = new();
        private int _skipBackMain;
        private bool _skipBackDown;
        private volatile bool _skipOnlyPlaying = true; // aus: Skip-Hotkeys gehören immer KnobFlyout, auch wenn nichts spielt

        // Eigene Hotkeys für Lauter/Leiser/Stumm (leer = keiner); wirken wie die Lautstärke-Tasten des Knopfs.
        // Lauter/Leiser wiederholen beim Halten wie die echten Tasten, Stumm einmal pro Druck.
        private HashSet<int> _volUpMods = new(), _volDownMods = new(), _volMuteMods = new();
        private int _volUpMain, _volDownMain, _volMuteMain;
        private bool _volUpDown, _volDownDown, _volMuteDown;

        // „Nur eine App steuern“: Hotkey für die nächste Ziel-App (einmal pro Druck) und Play/Pause an die Ziel-App.
        private HashSet<int> _pickMods = new();
        private int _pickMain;
        private bool _pickDown;
        // Maus-Modus ein/aus (mouse_mode_hotkey), einmal pro Druck
        private HashSet<int> _mouseMods = new();
        private int _mouseMain;
        private bool _mouseDown;
        private bool _playPauseDown;
        private bool _playPauseDeferred; // erst beim Loslassen auslösen (Play/Pause wird zum Halten-Wechseln gehalten)
        private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;

        /// <summary>
        /// Eine Medien-Aktion auf Taste + Geste. Taste = Medien-Play/Pause (wird NICHT geblockt, Windows
        /// spielt/pausiert weiter normal) oder ein eigener Hotkey (wird geblockt). Geste = lange halten
        /// (media_switch_hold_ms) oder zweimal schnell drücken (media_double_ms).
        /// </summary>
        private sealed class GestureBinding
        {
            public bool Enabled;
            public bool UsePlayPause = true;
            public HashSet<int> Mods = new();
            public int Main;
            public bool Double;
            public bool Down;        // Taste gerade gedrückt (Tasten-Wiederholung ignorieren)
            public bool FiredThisPress; // Halten hat bei diesem Druck schon ausgelöst
            public long LastPress;   // für "zweimal schnell"
            public DispatcherTimer? HoldTimer;
            public Action? Fire;
        }

        /// <summary>
        /// Zuweisen-Taste eines Profils (profile_list[].assign_hotkey): wirkt nur, solange das Neue-App-Popup
        /// offen ist (AssignPopupOpen), feuert einmal pro Tastendruck und wird dann geblockt; sonst geht sie normal weiter.
        /// </summary>
        private sealed class ProfileBinding
        {
            public string Key = "";
            public HashSet<int> Mods = new();
            public int Main;
            public bool Down; // Taste gerade gedrückt (Tasten-Wiederholung ignorieren)
        }

        private List<ProfileBinding> _profileBindings = new();

        /// <summary>Ein Auslöser eines eigenen Hotkeys: so oft drücken, beim letzten Mal halten (oder nicht), dann die Aktion.</summary>
        private sealed record PatternBinding(int Presses, bool Hold, int HoldMs, string Action, HotkeyFeedback? Feedback);

        /// <summary>
        /// Eigene Hotkeys auf derselben Taste (+ Modifiern) teilen sich eine Zählung: Jeder Druck innerhalb von Gap nach dem
        /// letzten Loslassen zählt weiter. Halten feuert beim Erreichen der Haltedauer, Tippen beim Loslassen – gibt es auf der
        /// Taste noch ein Muster mit mehr Drücken, erst wenn Gap ohne weiteren Druck vergangen ist. Eine andere Taste
        /// dazwischen bricht ab (Strg+C zählt nicht als Strg).
        /// </summary>
        private sealed class KeySequence
        {
            public int Main;
            public HashSet<int> Mods = new();
            public readonly List<PatternBinding> Bindings = new();
            public int Gap = 400;
            public bool Block;        // mindestens ein Muster fängt die Taste ab
            public int Count;
            public bool Down, Fired, Spoiled, BlockedDown;
            public long LastUp;
            public DispatcherTimer? Timer;

            public void StopTimer() => Timer?.Stop();

            public void Start(int ms, Action tick)
            {
                StopTimer();
                Timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Math.Max(50, ms)) };
                Timer.Tick += (_, _) => { Timer?.Stop(); tick(); };
                Timer.Start();
            }

            public void Cancel()
            {
                Count = 0;
                StopTimer();
                if (Down) Spoiled = true; // wird gerade gehalten: beim Loslassen nichts auslösen
            }
        }

        private List<KeySequence> _sequences = new();

        /// <summary>Eigener Hotkey (custom_hotkeys) hat ausgelöst: Aktion (HotkeyActions) und Rückmeldung (null = keine). Läuft über den Dispatcher, nicht im Hook-Aufruf.</summary>
        public event Action<string, HotkeyFeedback?>? CustomHotkeyFired;

        /// <summary>
        /// Hotkey-Aufnahme in den Einstellungen läuft (UiHelpers.HotkeyCapture): Der Hook lässt alle Tasten durch, damit das Feld
        /// auch KnobFlyouts eigene Tasten sieht; Lautstärke-Tasten (Knopf) gehen stattdessen an diese Funktion (VK-Code).
        /// </summary>
        public static Action<int>? KeyCapture
        {
            get => _keyCapture;
            set { _keyCaptureAt = Environment.TickCount64; _keyCapture = value; }
        }
        private static volatile Action<int>? _keyCapture;
        private static long _keyCaptureAt;
        private const int KeyCaptureMaxMs = 60_000; // Sicherung: eine liegen gebliebene Aufnahme legt den Knopf nicht dauerhaft still

        private readonly GestureBinding _switchGesture = new();
        private readonly GestureBinding _nextGesture = new();
        private readonly GestureBinding[] _gestures;
        private int _mediaHoldMs = 600;
        private int _mediaDoubleMs = 400;

        public LowLevelKeyboardHook()
        {
            _switchGesture.Fire = () => MediaSourceSwitchRequested?.Invoke(this, EventArgs.Empty);
            _nextGesture.Fire = () => MediaNextRequested?.Invoke(this, EventArgs.Empty);
            _gestures = new[] { _switchGesture, _nextGesture };
        }

        /// <summary>Lautstärke-Tasten nicht abfangen (Profil „Windows-Lautstärke über Windows“): Windows regelt und zeigt sein OSD.</summary>
        public volatile bool PassVolumeKeys;

        public event EventHandler? VolumeUp;
        public event EventHandler? VolumeDown;
        public event EventHandler? MutePressed;
        public event EventHandler? ProfileHotkeyPressed;

        /// <summary>Entspricht osd_snap_move(): feuert beim Erreichen von snap_hold_ms und danach – solange der Hotkey gehalten wird – alle snap_hold_ms/2 (snap_repeat_fast) bzw. snap_hold_ms.</summary>
        public event EventHandler? SnapCycleRequested;

        /// <summary>Feuert NACH dem Umschalten (nicht blockierend), name = "CapsLock"/"NumLock"/"ScrollLock".</summary>
        public event Action<string, bool>? LockKeyToggled;

        /// <summary>Geste für "Quelle wechseln" erkannt (media_switch_enabled/_key/_gesture).</summary>
        public event EventHandler? MediaSourceSwitchRequested;

        /// <summary>Geste für "Nächster Titel" erkannt (media_next_enabled/_key/_gesture).</summary>
        public event EventHandler? MediaNextRequested;

        /// <summary>Feuert bei einem der Skip-Hotkeys: +1 = 10 s vor, -1 = 10 s zurück. Die Taste wird geblockt, solange SkipKeysAllowed zustimmt (oder media_skip_only_playing aus ist); sonst geht sie an die App im Vordergrund.</summary>
        public event Action<int>? MediaSkipRequested;

        /// <summary>Skip-Hotkey losgelassen (+1 vor, −1 zurück) – für „gedrückt halten“ (weiter skippen, vorspulen).</summary>
        public event Action<int>? MediaSkipReleased;

        public Func<bool>? SkipKeysAllowed { get; set; }

        /// <summary>Apps ohne Skip mit „Taste durchlassen“: true = die Skip-Hotkeys gehen normal durch (Windows bzw. Programm im Vordergrund).</summary>
        public Func<bool>? SkipKeysPassThrough { get; set; }

        /// <summary>Hotkey „Nächste Ziel-App“ (target_app_hotkey) gedrückt. Die Taste wird nur geblockt, solange TargetHotkeyActive zustimmt.</summary>
        public event Action? TargetAppHotkeyPressed;

        /// <summary>Hotkey „Maus-Modus ein/aus“ (mouse_mode_hotkey) gedrückt (einmal pro Druck, die Taste wird geblockt).</summary>
        public event Action? MouseModeHotkeyPressed;

        /// <summary>„Nur eine App steuern“ ist an (von App.xaml.cs gesetzt); sonst geht der Hotkey normal weiter.</summary>
        public Func<bool>? TargetHotkeyActive { get; set; }

        /// <summary>Play/Pause-Taste gehört gerade der Ziel-App (von App.xaml.cs gesetzt): Sie wird geblockt und PlayPausePressed ausgelöst.</summary>
        public Func<bool>? PlayPauseToTarget { get; set; }

        /// <summary>Play/Pause-Taste gedrückt, während PlayPauseToTarget zustimmt (einmal pro Druck).</summary>
        public event Action? PlayPausePressed;

        /// <summary>Zuweisen-Taste eines Profils im offenen Neue-App-Popup gedrückt (Argument = Profil-Key). Die Taste wird geblockt.</summary>
        public event Action<string>? ProfileAssignRequested;

        /// <summary>Neue-App-Popup gerade sichtbar: nur dann wirken die Zuweisen-Tasten (von App.xaml.cs gesetzt).</summary>
        public bool AssignPopupOpen { get; set; }

        public void Install()
        {
            RefreshHotkeyTarget();
            InstallHook();

            _watchdog = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(HookRefreshMs) };
            _watchdog.Tick += (_, _) => InstallHook();
            _watchdog.Start();

            // Hotkey-Config regelmäßig außerhalb des Hook-Callbacks nachladen: Datei-I/O im Callback
            // kann LowLevelHooksTimeout überschreiten, dann entfernt Windows den Hook stillschweigend.
            _cfgTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(HotkeyCfgRefreshMs) };
            _cfgTimer.Tick += (_, _) => { if (Config.ConfigManager.ChangedSince(ref _cfgStamp)) RefreshHotkeyTarget(); };
            _cfgTimer.Start();
        }

        private void InstallHook()
        {
            if (_hookHandle != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_hookHandle);
                _hookHandle = IntPtr.Zero;
            }

            _procRef = HookCallback;
            _hookHandle = SetWindowsHookEx(WH_KEYBOARD_LL, _procRef, GetModuleHandle(null), 0);

            if (_hookHandle == IntPtr.Zero)
                Logger.Error("Keyboard-Hook (neu) fehlgeschlagen");
            else if (!_loggedInstall)
            {
                _loggedInstall = true;
                Logger.Info("Keyboard-Hook installiert");
            }
        }

        /// <summary>Hotkey-Einstellungen sofort neu einlesen (z.B. nach "Speichern" oder dem "…"-Menü).</summary>
        public void ReloadConfig() => RefreshHotkeyTarget();

        private void RefreshHotkeyTarget()
        {
            try
            {
                var cfg = ConfigManager.Load();
                // Tray-Menü: alle Hotkeys aus (hotkeys_enabled) bzw. einzelne Gruppen aus (hotkeys_off) – wie „kein Hotkey“,
                // die Tasten bleiben gespeichert. Der Knopf selbst (Lautstärke-Tasten) regelt immer.
                bool On(string group) => cfg.HotkeysEnabled && !cfg.HotkeysOff.Contains(group);
                (_targetMods, _targetMain) = HotkeyParser.Parse(On(HotkeyGroups.Profile) ? cfg.ProfileHotkey : "");
                _holdMs = cfg.SnapHoldMs;
                _repeatFast = cfg.SnapRepeatFast;
                // Abgeschaltet: wie "kein Hotkey" behandeln (Main = 0), die Tasten bleiben gespeichert.
                bool skip = cfg.MediaSkipHotkeysEnabled && On(HotkeyGroups.Skip);
                (_skipFwdMods, _skipFwdMain) = HotkeyParser.Parse(skip ? cfg.MediaSkipForwardHotkey : "");
                (_skipBackMods, _skipBackMain) = HotkeyParser.Parse(skip ? cfg.MediaSkipBackHotkey : "");
                _skipOnlyPlaying = cfg.MediaSkipOnlyPlaying;
                bool vol = On(HotkeyGroups.Volume);
                (_volUpMods, _volUpMain) = HotkeyParser.Parse(vol ? cfg.VolumeUpHotkey : "");
                (_volDownMods, _volDownMain) = HotkeyParser.Parse(vol ? cfg.VolumeDownHotkey : "");
                (_volMuteMods, _volMuteMain) = HotkeyParser.Parse(vol ? cfg.VolumeMuteHotkey : "");
                (_pickMods, _pickMain) = HotkeyParser.Parse(On(HotkeyGroups.Target) ? cfg.TargetAppHotkey : "");
                (_mouseMods, _mouseMain) = HotkeyParser.Parse(cfg.HotkeysEnabled ? cfg.MouseModeHotkey : "");
                bool gestures = On(HotkeyGroups.Gestures);
                Configure(_switchGesture, cfg.MediaSwitchEnabled && gestures, cfg.MediaSwitchKey, cfg.MediaSwitchGesture);
                Configure(_nextGesture, cfg.MediaNextEnabled && gestures, cfg.MediaNextKey, cfg.MediaNextGesture);
                _mediaHoldMs = cfg.MediaSwitchHoldMs;
                _mediaDoubleMs = cfg.MediaDoubleMs;
                LoadSequences(cfg, On(HotkeyGroups.Custom));

                // Zuweisen-Tasten je Profil; „gedrückt“-Zustand übernehmen, sonst feuert eine gehaltene Taste nach dem Nachladen erneut.
                var old = _profileBindings;
                var bindings = new List<ProfileBinding>();
                foreach (var p in cfg.ProfileList)
                {
                    if (string.IsNullOrWhiteSpace(p.AssignHotkey)) continue;
                    var (mods, main) = HotkeyParser.Parse(p.AssignHotkey);
                    if (main == 0) continue; // ungültig → ignorieren
                    bindings.Add(new ProfileBinding
                    {
                        Key = p.Key, Mods = mods, Main = main,
                        Down = old.Exists(o => o.Key == p.Key && o.Main == main && o.Down),
                    });
                }
                _profileBindings = bindings;
            }
            catch (Exception ex)
            {
                Logger.Error($"Hotkey-Config: {ex.Message}");
            }
        }

        private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            string? lockKeyName = null;
            int lockKeyVk = 0;

            try
            {
                if (nCode >= 0)
                {
                    var kb = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                    int vk = (int)kb.vkCode;
                    int vkNorm = HotkeyParser.Normalize(vk);
                    long msg = wParam.ToInt64();
                    bool down = msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN;

                    if (_keyCapture is { } capture && Environment.TickCount64 - _keyCaptureAt < KeyCaptureMaxMs)
                    {
                        // Aufnahme läuft: nichts auslösen, Lautstärke-Tasten ans Aufnahmefeld
                        if (vk == VK_VOLUME_UP || vk == VK_VOLUME_DOWN || vk == VK_VOLUME_MUTE)
                        {
                            if (down) _dispatcher.BeginInvoke(new Action(() => capture(vk)));
                            return (IntPtr)1;
                        }
                        if (HotkeyParser.IsModifier(vk)) { if (down) _modsHeld.Add(vkNorm); else _modsHeld.Remove(vkNorm); }
                        return CallNextHookEx(_hookHandle, nCode, wParam, lParam);
                    }

                    // Eigene Hotkeys zuerst (jede Taste möglich); wirkt die Taste weiter normal, laufen die übrigen Prüfungen danach
                    if (_sequences.Count > 0 && (down ? SequenceDown(vkNorm) : SequenceUp(vkNorm)))
                    {
                        if (!down) _modsHeld.Remove(vkNorm);
                        return (IntPtr)1;
                    }

                    if (down)
                    {
                        if (HotkeyParser.IsModifier(vk))
                        {
                            _modsHeld.Add(vkNorm);
                        }
                        else if (vk == VK_VOLUME_UP && !PassVolumeKeys)
                        {
                            VolumeUp?.Invoke(this, EventArgs.Empty);
                            return (IntPtr)1;
                        }
                        else if (vk == VK_VOLUME_DOWN && !PassVolumeKeys)
                        {
                            VolumeDown?.Invoke(this, EventArgs.Empty);
                            return (IntPtr)1;
                        }
                        else if (vk == VK_VOLUME_MUTE && !PassVolumeKeys)
                        {
                            MutePressed?.Invoke(this, EventArgs.Empty);
                            return (IntPtr)1;
                        }
                        else if ((vk == VK_CAPITAL || vk == VK_NUMLOCK || vk == VK_SCROLL) && _lockKeysDown.Add(vk))
                        {
                            // Nicht blocken - Windows schaltet selbst um. Nur der erste KeyDown zählt
                            // (gehaltene Taste sendet Wiederholungen, schaltet aber nicht erneut um).
                            lockKeyVk = vk;
                            lockKeyName = vk == VK_CAPITAL ? "CapsLock" : vk == VK_NUMLOCK ? "NumLock" : "ScrollLock";
                        }

                        // Medien-Gesten (Nächster Titel / Quelle wechseln). Play/Pause läuft trotzdem an
                        // Windows weiter, ein eigener Hotkey wird geblockt.
                        bool blockGesture = false;
                        foreach (var g in _gestures)
                        {
                            if (!g.Enabled) continue;
                            bool hit = g.UsePlayPause ? vk == VK_MEDIA_PLAY_PAUSE : vk == g.Main && g.Mods.IsSubsetOf(_modsHeld);
                            if (!hit) continue;
                            GestureDown(g);
                            if (!g.UsePlayPause) blockGesture = true;
                        }
                        if (blockGesture) return (IntPtr)1;

                        // Ziel-App: Play/Pause an deren Media-Session statt an die, die Windows wählt (Gesten oben laufen trotzdem)
                        if (vk == VK_MEDIA_PLAY_PAUSE && (_playPauseDown || PlayPauseToTarget?.Invoke() == true))
                        {
                            if (!_playPauseDown)
                            {
                                _playPauseDown = true;
                                // Wird Play/Pause zum Quelle-Wechseln gehalten: erst beim Loslassen (und nur ohne Halten) Play/Pause
                                _playPauseDeferred = Array.Exists(_gestures, g => g.Enabled && g.UsePlayPause && !g.Double);
                                if (!_playPauseDeferred) PlayPausePressed?.Invoke();
                            }
                            return (IntPtr)1;
                        }

                        if (_pickMain != 0 && vk == _pickMain && _pickMods.IsSubsetOf(_modsHeld) && (_pickDown || TargetHotkeyActive?.Invoke() == true))
                        {
                            if (!_pickDown) { _pickDown = true; TargetAppHotkeyPressed?.Invoke(); }
                            return (IntPtr)1;
                        }

                        if (_mouseMain != 0 && vk == _mouseMain && _mouseMods.IsSubsetOf(_modsHeld))
                        {
                            if (!_mouseDown) { _mouseDown = true; MouseModeHotkeyPressed?.Invoke(); }
                            return (IntPtr)1;
                        }

                        if (_skipFwdMain != 0 && vk == _skipFwdMain && _skipFwdMods.IsSubsetOf(_modsHeld) && (_skipFwdDown || !_skipOnlyPlaying || SkipKeysAllowed?.Invoke() != false)
                            && (_skipFwdDown || SkipKeysPassThrough?.Invoke() != true))
                        {
                            if (!_skipFwdDown) { _skipFwdDown = true; MediaSkipRequested?.Invoke(+1); }
                            return (IntPtr)1;
                        }

                        if (_skipBackMain != 0 && vk == _skipBackMain && _skipBackMods.IsSubsetOf(_modsHeld) && (_skipBackDown || !_skipOnlyPlaying || SkipKeysAllowed?.Invoke() != false)
                            && (_skipBackDown || SkipKeysPassThrough?.Invoke() != true))
                        {
                            if (!_skipBackDown) { _skipBackDown = true; MediaSkipRequested?.Invoke(-1); }
                            return (IntPtr)1;
                        }

                        if (_volUpMain != 0 && vk == _volUpMain && _volUpMods.IsSubsetOf(_modsHeld))
                        {
                            _volUpDown = true;
                            VolumeHotkey(VK_VOLUME_UP);
                            return (IntPtr)1;
                        }
                        if (_volDownMain != 0 && vk == _volDownMain && _volDownMods.IsSubsetOf(_modsHeld))
                        {
                            _volDownDown = true;
                            VolumeHotkey(VK_VOLUME_DOWN);
                            return (IntPtr)1;
                        }
                        if (_volMuteMain != 0 && vk == _volMuteMain && _volMuteMods.IsSubsetOf(_modsHeld))
                        {
                            if (!_volMuteDown) { _volMuteDown = true; VolumeHotkey(VK_VOLUME_MUTE); }
                            return (IntPtr)1;
                        }

                        if (AssignPopupOpen)
                        {
                            foreach (var b in _profileBindings)
                            {
                                if (vk != b.Main || !b.Mods.IsSubsetOf(_modsHeld)) continue;
                                if (!b.Down) { b.Down = true; ProfileAssignRequested?.Invoke(b.Key); }
                                return (IntPtr)1;
                            }
                        }

                        if (_targetMain != 0 && vk == _targetMain && _targetMods.IsSubsetOf(_modsHeld))
                        {
                            if (_pressStart == 0) // erstes KeyDown (kein Repeat)
                            {
                                _pressStart = Environment.TickCount64;
                                _longFired = false;
                                StartLongPressWatch();
                            }
                            return (IntPtr)1;
                        }
                    }
                    else if (msg == WM_KEYUP || msg == WM_SYSKEYUP)
                    {
                        _lockKeysDown.Remove(vk);
                        if (_skipFwdMain != 0 && vk == _skipFwdMain && _skipFwdDown) { _skipFwdDown = false; MediaSkipReleased?.Invoke(+1); return (IntPtr)1; }
                        if (_skipBackMain != 0 && vk == _skipBackMain && _skipBackDown) { _skipBackDown = false; MediaSkipReleased?.Invoke(-1); return (IntPtr)1; }
                        if (_volUpDown && vk == _volUpMain) { _volUpDown = false; return (IntPtr)1; }
                        if (_volDownDown && vk == _volDownMain) { _volDownDown = false; return (IntPtr)1; }
                        if (_volMuteDown && vk == _volMuteMain) { _volMuteDown = false; return (IntPtr)1; }
                        foreach (var b in _profileBindings)
                            if (b.Down && vk == b.Main) { b.Down = false; return (IntPtr)1; }

                        if (_pickDown && vk == _pickMain) { _pickDown = false; return (IntPtr)1; }
                        if (_mouseDown && vk == _mouseMain) { _mouseDown = false; return (IntPtr)1; }

                        bool blockGestureUp = false;
                        foreach (var g in _gestures)
                        {
                            if (!g.Down || vk != (g.UsePlayPause ? VK_MEDIA_PLAY_PAUSE : g.Main)) continue;
                            g.Down = false;
                            g.HoldTimer?.Stop();
                            if (!g.UsePlayPause) blockGestureUp = true;
                        }
                        if (_playPauseDown && vk == VK_MEDIA_PLAY_PAUSE)
                        {
                            _playPauseDown = false;
                            if (_playPauseDeferred && !Array.Exists(_gestures, g => g.UsePlayPause && g.FiredThisPress)) PlayPausePressed?.Invoke();
                            _playPauseDeferred = false;
                            blockGestureUp = true;
                        }
                        if (blockGestureUp) return (IntPtr)1;

                        if (_targetMain != 0 && vk == _targetMain && _pressStart != 0)
                        {
                            _pressStart = 0;
                            _longPressTimer?.Stop();
                            if (!_longFired)
                                ProfileHotkeyPressed?.Invoke(this, EventArgs.Empty);
                            return (IntPtr)1;
                        }
                        _modsHeld.Remove(vkNorm);
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"hook callback: {ex.Message}");
            }

            var result = CallNextHookEx(_hookHandle, nCode, wParam, lParam);

            if (lockKeyName != null)
            {
                // Im Hook liefert GetKeyState noch den Zustand VOR dem Umschalten (Windows schaltet erst
                // nach der Hook-Kette um) - der neue Zustand ist also das Gegenteil.
                bool on = (GetKeyState(lockKeyVk) & 1) == 0;
                LockKeyToggled?.Invoke(lockKeyName, on);
            }

            return result;
        }

        /// <summary>
        /// Eigener Lautstärke-Hotkey: wie die Lautstärke-Taste des Knopfs. Gehen die Lautstärke-Tasten gerade an Windows
        /// (PassVolumeKeys), wird die echte Taste nachgeschickt (außerhalb des Hook-Aufrufs) – Windows regelt und zeigt sein OSD.
        /// </summary>
        private void VolumeHotkey(int volumeVk)
        {
            if (PassVolumeKeys)
            {
                _dispatcher.BeginInvoke(new Action(() =>
                {
                    keybd_event((byte)volumeVk, 0, KEYEVENTF_EXTENDEDKEY, UIntPtr.Zero);
                    keybd_event((byte)volumeVk, 0, KEYEVENTF_EXTENDEDKEY | KEYEVENTF_KEYUP, UIntPtr.Zero);
                }));
                return;
            }
            if (volumeVk == VK_VOLUME_UP) VolumeUp?.Invoke(this, EventArgs.Empty);
            else if (volumeVk == VK_VOLUME_DOWN) VolumeDown?.Invoke(this, EventArgs.Empty);
            else MutePressed?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// Entspricht _wait_long_press(): Timer statt Python-Thread-Polling-Schleife. Löst nach
        /// snap_hold_ms SnapCycleRequested aus (falls Taste noch gehalten) und danach erneut alle
        /// snap_hold_ms/2 (snap_repeat_fast, mind. 150 ms) bzw. snap_hold_ms, bis die Taste losgelassen wird.
        /// </summary>
        private void StartLongPressWatch()
        {
            _longPressTimer?.Stop();
            _longPressTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Math.Max(50, _holdMs)) };
            _longPressTimer.Tick += FirstLongPressTick;
            _longPressTimer.Start();
        }

        private void FirstLongPressTick(object? sender, EventArgs e)
        {
            _longPressTimer!.Stop();
            if (_pressStart == 0) return; // in der Zwischenzeit losgelassen → Kurzdruck

            _longFired = true;
            SnapCycleRequested?.Invoke(this, EventArgs.Empty);

            int cycleMs = _repeatFast ? Math.Max(150, _holdMs / 2) : Math.Max(50, _holdMs);
            _longPressTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(cycleMs) };
            _longPressTimer.Tick += RepeatLongPressTick;
            _longPressTimer.Start();
        }

        private void RepeatLongPressTick(object? sender, EventArgs e)
        {
            if (_pressStart == 0) { _longPressTimer?.Stop(); return; }
            SnapCycleRequested?.Invoke(this, EventArgs.Empty);
        }

        private static void Configure(GestureBinding g, bool enabled, string key, string gesture)
        {
            g.UsePlayPause = string.IsNullOrWhiteSpace(key);
            (g.Mods, g.Main) = g.UsePlayPause ? (new HashSet<int>(), 0) : HotkeyParser.Parse(key);
            g.Enabled = enabled && (g.UsePlayPause || g.Main != 0); // ungültiger Hotkey → aus
            g.Double = gesture == "double";
        }

        /// <summary>
        /// Taste gedrückt: "zweimal schnell" feuert beim zweiten Druck innerhalb von media_double_ms,
        /// "lange halten" einmal nach media_switch_hold_ms, falls die Taste dann noch gehalten wird.
        /// </summary>
        private void GestureDown(GestureBinding g)
        {
            if (g.Down) return; // Tasten-Wiederholung
            g.Down = true;
            g.FiredThisPress = false;

            if (g.Double)
            {
                long now = Environment.TickCount64;
                if (g.LastPress != 0 && now - g.LastPress <= _mediaDoubleMs)
                {
                    g.LastPress = 0;
                    g.Fire?.Invoke();
                }
                else g.LastPress = now;
                return;
            }

            g.HoldTimer?.Stop();
            g.HoldTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Math.Max(50, _mediaHoldMs)) };
            g.HoldTimer.Tick += (_, _) =>
            {
                g.HoldTimer!.Stop();
                if (!g.Down) return; // in der Zwischenzeit losgelassen → nichts
                g.FiredThisPress = true;
                g.Fire?.Invoke();
            };
            g.HoldTimer.Start();
        }

        /// <summary>Eigene Hotkeys aus der Config: je Taste (+ Modifier) eine Zählung; ungültige Taste oder unbekannte Aktion → übergangen.</summary>
        private void LoadSequences(AppConfig cfg, bool enabled = true)
        {
            foreach (var old in _sequences) old.StopTimer();
            var list = new List<KeySequence>();
            foreach (var h in enabled ? cfg.CustomHotkeys : new List<CustomHotkey>())
            {
                if (h == null || !h.Enabled || !HotkeyActions.IsKnown(h.Action)) continue;
                var (mods, main) = HotkeyParser.ParseAny(h.Key);
                if (main == 0) continue;
                main = HotkeyParser.Normalize(main);
                var seq = list.Find(x => x.Main == main && x.Mods.SetEquals(mods));
                if (seq == null) list.Add(seq = new KeySequence { Main = main, Mods = mods, Gap = 0 });
                seq.Bindings.Add(new PatternBinding(Math.Clamp(h.Presses, 1, CustomHotkey.MaxPresses), h.Hold, Math.Clamp(h.HoldMs, 150, 5000), h.Action, h.FeedbackFor(cfg)?.Clone()));
                seq.Gap = Math.Max(seq.Gap, Math.Clamp(h.GapMs, 100, 2000));
                seq.Block |= !h.Pass;
            }
            // gerade gehaltene Taste: Zustand übernehmen, sonst geht ihr Loslassen ungeblockt durch
            foreach (var seq in list)
                if (_sequences.Find(o => o.Main == seq.Main && o.Down) is { } was) { seq.Down = true; seq.Spoiled = true; seq.BlockedDown = was.BlockedDown; }
            _sequences = list;
        }

        /// <summary>Taste gedrückt: zählen bzw. andere Muster abbrechen. true = abfangen.</summary>
        private bool SequenceDown(int vkNorm)
        {
            bool block = false;
            long now = Environment.TickCount64;
            foreach (var s in _sequences)
            {
                bool hit = vkNorm == s.Main && s.Mods.IsSubsetOf(_modsHeld);
                if (!hit)
                {
                    if (!s.Mods.Contains(vkNorm) && (s.Count > 0 || s.Down)) s.Cancel(); // andere Taste dazwischen
                    continue;
                }
                if (s.Block) { block = true; s.BlockedDown = true; }
                if (s.Down) continue; // Tasten-Wiederholung beim Halten
                s.Down = true;
                s.Fired = s.Spoiled = false;
                s.StopTimer();
                if (s.Count > 0 && now - s.LastUp > s.Gap) s.Count = 0; // zu lange Pause: neue Zählung
                s.Count++;
                var seq = s;
                int count = s.Count;
                var holds = s.Bindings.Where(b => b.Hold && b.Presses == count).ToList();
                if (holds.Count > 0)
                    s.Start(holds.Min(b => b.HoldMs), () =>
                    {
                        if (!seq.Down || seq.Spoiled || seq.Count != count) return;
                        seq.Fired = true;
                        seq.Count = 0;
                        foreach (var b in holds) FirePattern(b);
                    });
            }
            return block;
        }

        /// <summary>Taste losgelassen: Tippen auslösen (sofort oder nach Gap, wenn ein längeres Muster möglich ist). true = abfangen.</summary>
        private bool SequenceUp(int vkNorm)
        {
            bool block = false;
            foreach (var s in _sequences)
            {
                if (vkNorm != s.Main) continue;
                if (s.BlockedDown) { block = true; s.BlockedDown = false; }
                if (!s.Down) continue;
                s.Down = false;
                s.LastUp = Environment.TickCount64;
                s.StopTimer();
                if (s.Fired || s.Spoiled) { s.Count = 0; s.Fired = s.Spoiled = false; continue; }
                int count = s.Count;
                var taps = s.Bindings.Where(b => !b.Hold && b.Presses == count).ToList();
                bool more = s.Bindings.Exists(b => b.Presses > count);
                if (!more)
                {
                    s.Count = 0;
                    foreach (var b in taps) FirePattern(b);
                }
                else
                {
                    var seq = s;
                    s.Start(s.Gap, () =>
                    {
                        if (seq.Down || seq.Count != count) return; // inzwischen weiter gedrückt
                        seq.Count = 0;
                        foreach (var b in taps) FirePattern(b);
                    });
                }
            }
            return block;
        }

        private void FirePattern(PatternBinding b) => _dispatcher.BeginInvoke(new Action(() => CustomHotkeyFired?.Invoke(b.Action, b.Feedback)));

        public void Dispose()
        {
            _watchdog?.Stop();
            _cfgTimer?.Stop();
            _longPressTimer?.Stop();
            foreach (var g in _gestures) g.HoldTimer?.Stop();
            foreach (var s in _sequences) s.StopTimer();
            if (_hookHandle != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_hookHandle);
                _hookHandle = IntPtr.Zero;
            }
        }
    }
}
