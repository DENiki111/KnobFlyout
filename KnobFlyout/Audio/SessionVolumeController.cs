using System.Diagnostics;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using KnobFlyout.Config;

namespace KnobFlyout.Audio
{
    /// <summary>Eine einzelne Audio-Session, entspricht dem Tupel (name, state, control) aus get_sessions().</summary>
    public class AudioSessionInfo
    {
        public string ProcessName { get; }
        public AudioSessionState State { get; }
        public AudioSessionControl Control { get; }
        public int ProcessId { get; }

        public AudioSessionInfo(string processName, AudioSessionState state, AudioSessionControl control, int processId)
        {
            ProcessName = processName;
            ProcessId = processId;
            State = state;
            Control = control;
        }
    }

    /// <summary>
    /// Ersetzt den pycaw/ISimpleAudioVolume-Teil von knob_service.py durch NAudio (WASAPI).
    /// Session-Scan wird wie im Original 2s gecacht. Das Audio-Gerät bleibt so lange offen,
    /// wie seine Sessions im Cache liegen.
    /// </summary>
    public class SessionVolumeController : IDisposable
    {
        private const double CacheTtlSeconds = 2.0;

        private readonly object _cacheLock = new();
        private List<AudioSessionInfo> _cache = new();
        private DateTime _cacheTime = DateTime.MinValue;
        private MMDeviceEnumerator? _enumerator;
        private List<MMDevice> _devices = new();

        /// <summary>Entspricht "_sess_cache_time = 0.0".</summary>
        public void InvalidateCache()
        {
            lock (_cacheLock) { _cacheTime = DateTime.MinValue; }
        }

        /// <summary>Entspricht get_sessions().</summary>
        public List<AudioSessionInfo> GetSessions()
        {
            lock (_cacheLock)
            {
                if ((DateTime.UtcNow - _cacheTime).TotalSeconds < CacheTtlSeconds && _cache.Count > 0)
                    return new List<AudioSessionInfo>(_cache);
            }

            var result = new List<AudioSessionInfo>();
            MMDeviceEnumerator? enumerator = null;
            var devices = new List<MMDevice>();
            try
            {
                enumerator = new MMDeviceEnumerator();
                // Alle aktiven Wiedergabegeräte, das Standardgerät zuerst: Apps können auf einem anderen Gerät ausgeben (eigene
                // Geräteauswahl im Spiel, Windows „App-Lautstärke und Geräteeinstellungen“) – dort fand der Knopf sie sonst nicht
                string? defaultId = null;
                try
                {
                    var def = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                    defaultId = def.ID;
                    devices.Add(def);
                }
                catch { /* kein Standardgerät */ }
                foreach (var d in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
                {
                    if (d.ID == defaultId) d.Dispose();
                    else devices.Add(d);
                }

                foreach (var device in devices)
                {
                var sessions = device.AudioSessionManager.Sessions;
                for (int i = 0; i < sessions.Count; i++)
                {
                    try
                    {
                        var session = sessions[i];
                        int pid = (int)session.GetProcessID;
                        if (pid == 0 || pid == Environment.ProcessId) continue; // eigener Ton (Feedback der eigenen Hotkeys) ist keine App

                        string name;
                        try
                        {
                            using var proc = Process.GetProcessById(pid);
                            name = proc.ProcessName.ToLowerInvariant() + ".exe";
                        }
                        catch
                        {
                            continue;
                        }

                        result.Add(new AudioSessionInfo(name, session.State, session, pid));
                    }
                    catch
                    {
                        // Einzelne Session übersprungen (wie "except: pass" im Original)
                    }
                }
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"GetSessions: {ex.Message}");
                foreach (var d in devices) DisposeQuietly(d);
                DisposeQuietly(enumerator);
                devices = new List<MMDevice>();
                enumerator = null;
                result.Clear();
            }

            MMDeviceEnumerator? oldEnumerator;
            List<MMDevice> oldDevices;
            lock (_cacheLock)
            {
                oldEnumerator = _enumerator;
                oldDevices = _devices;
                _enumerator = enumerator;
                _devices = devices;
                _cache = result;
                _cacheTime = DateTime.UtcNow;
            }
            foreach (var d in oldDevices) DisposeQuietly(d);
            DisposeQuietly(oldEnumerator);

            return new List<AudioSessionInfo>(result);
        }

        /// <summary>Entspricht get_targets() (ohne _session_exclude, das kommt mit den Assign-Karten).</summary>
        public List<AudioSessionInfo> GetTargets(AppConfig cfg)
        {
            var sess = GetSessions();
            var exc = cfg.Exclude.Select(e => e.ToLowerInvariant()).ToList();
            bool Ok(string n) => !exc.Any(e => n.Contains(e));

            var pa = ProfileApps(cfg, cfg.ActiveProfile);

            if (cfg.ProfileMode == "assigned")
            {
                // Alle zugewiesenen Apps des aktiven Profils – egal ob sie gerade Sound abspielen
                return sess.Where(s => Ok(s.ProcessName) && (pa.Count == 0 || pa.Any(p => s.ProcessName.Contains(p)))).ToList();
            }

            // "active": nur Apps, die gerade aktiv Sound abspielen
            if (pa.Count == 0) return new List<AudioSessionInfo>();
            return sess.Where(s => s.State == AudioSessionState.AudioSessionStateActive
                                   && Ok(s.ProcessName)
                                   && pa.Any(p => s.ProcessName.Contains(p))).ToList();
        }

        /// <summary>Ziel-App (TargetAppTracker.Narrow): engt die Apps ein, die der Knopf regelt (null = alle aus GetTargets).</summary>
        public Func<AppConfig, List<AudioSessionInfo>, List<AudioSessionInfo>>? Narrow { get; set; }

        /// <summary>Apps, die der Knopf regelt: GetTargets, bei „Nur eine App steuern“ nur die Ziel-App.</summary>
        private List<AudioSessionInfo> ControlTargets(AppConfig cfg)
        {
            var targets = GetTargets(cfg);
            return Narrow?.Invoke(cfg, targets) ?? targets;
        }

        /// <summary>Entspricht _profile_has_active().</summary>
        public bool ProfileHasActive(string key, AppConfig cfg, List<AudioSessionInfo> sess)
        {
            var pa = ProfileApps(cfg, key);
            if (pa.Count == 0) return false;
            var exc = cfg.Exclude.Select(e => e.ToLowerInvariant()).ToList();
            return sess.Any(s => s.State == AudioSessionState.AudioSessionStateActive
                                 && !exc.Any(e => s.ProcessName.Contains(e))
                                 && pa.Any(p => s.ProcessName.Contains(p)));
        }

        /// <summary>
        /// Entspricht change_volume(delta_sign). "steps" = akkumulierte Drehungen (±1 pro Rast).
        /// Sessions, deren Name "spotify" enthält, laufen bei aktiver Spotify-API über deren
        /// eigenen Lautstärke-Regler (step_spotify statt step) statt über WASAPI – 1:1 wie im
        /// Python-Original (change_volume()).
        /// Firefox-/Chrome-Sessions laufen bei aktiver YT-Bridge und spielendem YouTube-Video in diesem
        /// Browser über den YouTube-Player (Schrittweite step); ein Browser kann mehrere Sessions melden → je Browser nur einmal.
        /// </summary>
        public List<(string Name, int Value)> ChangeVolume(AppConfig cfg, int steps, SpotifyController? spotify = null, YouTubeBridge? youtube = null,
            List<AudioSessionInfo>? only = null)
        {
            var results = new List<(string Name, int Value)>();
            var youtubeDone = new HashSet<string>();
            var spotifyDone = false;
            var wasapiNext = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase); // je App ein Wert für alle ihre Sessions
            var targets = only ?? ControlTargets(cfg); // only: bestimmte App (Maus-Modus)
            if (only == null) LogTargets(cfg, targets);
            foreach (var t in targets)
            {
                if (spotify != null && t.ProcessName.Contains("spotify", StringComparison.OrdinalIgnoreCase) && spotify.IsActive(cfg))
                {
                    if (spotifyDone) continue; // mehrere Sessions (z. B. auf zwei Geräten): über die API nur einmal
                    spotifyDone = true;
                    var nv = spotify.ChangeVolume(steps * cfg.StepFor(t.ProcessName));
                    results.Add((t.ProcessName, nv ?? SafeReadPercent(t)));
                    continue;
                }

                string? browser = youtube == null ? null : YouTubeBridge.BrowserOf(t.ProcessName);
                if (browser != null && youtube!.IsActive(cfg, browser))
                {
                    if (youtubeDone.Contains(browser)) continue;
                    var yv = youtube.ChangeVolume(browser, steps * cfg.StepFor(t.ProcessName));
                    if (yv.HasValue)
                    {
                        youtubeDone.Add(browser);
                        results.Add((youtube.PlayingName(browser) ?? "YouTube", yv.Value));
                        continue;
                    }
                }

                try
                {
                    var vol = t.Control.SimpleAudioVolume;
                    if (!wasapiNext.TryGetValue(t.ProcessName, out float next))
                    {
                        // erste Session der App bestimmt den neuen Wert, weitere Sessions (andere Geräte) bekommen denselben
                        next = Math.Clamp(vol.Volume + steps * cfg.StepFor(t.ProcessName) / 100f, 0f, 1f);
                        wasapiNext[t.ProcessName] = next;
                        results.Add((t.ProcessName, (int)Math.Round(next * 100)));
                    }
                    vol.Volume = next;
                }
                catch (Exception ex)
                {
                    Logger.Error($"ChangeVolume {t.ProcessName}: {ex.Message}");
                }
            }
            return results;
        }

        /// <summary>Gesamtlautstärke von Windows (Standard-Wiedergabegerät) um delta Prozentpunkte ändern; liefert den neuen Wert.</summary>
        public static int ChangeMaster(int delta)
        {
            try
            {
                using var enumerator = new MMDeviceEnumerator();
                using var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                var vol = device.AudioEndpointVolume;
                float next = Math.Clamp(vol.MasterVolumeLevelScalar + delta / 100f, 0f, 1f);
                vol.MasterVolumeLevelScalar = next;
                if (delta > 0 && vol.Mute) vol.Mute = false; // lauter drehen hebt Stumm auf, wie bei Windows
                return (int)Math.Round(next * 100);
            }
            catch (Exception ex)
            {
                Logger.Error($"ChangeMaster: {ex.Message}");
                return 0;
            }
        }

        /// <summary>Windows-Lautstärke stumm/laut; liefert den neuen Zustand (true = stumm).</summary>
        public static bool ToggleMasterMute()
        {
            try
            {
                using var enumerator = new MMDeviceEnumerator();
                using var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                var vol = device.AudioEndpointVolume;
                vol.Mute = !vol.Mute;
                return vol.Mute;
            }
            catch (Exception ex)
            {
                Logger.Error($"ToggleMasterMute: {ex.Message}");
                return false;
            }
        }

        /// <summary>Aktuelle Windows-Lautstärke in Prozent (nur lesen).</summary>
        public static int ReadMaster()
        {
            try
            {
                using var enumerator = new MMDeviceEnumerator();
                using var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                return (int)Math.Round(device.AudioEndpointVolume.MasterVolumeLevelScalar * 100);
            }
            catch
            {
                return 0;
            }
        }

        /// <summary>Aktuelle Lautstärke der Apps, die der Knopf gerade regeln würde (nur lesen).</summary>
        public List<(string Name, int Value)> ReadVolumes(AppConfig cfg) =>
            ControlTargets(cfg).Select(t => (t.ProcessName, SafeReadPercent(t))).ToList();

        /// <summary>
        /// Lautstärke und Stumm der Apps, die der Knopf gerade regeln würde, so wie er sie regelt (Spotify über die API,
        /// Browser mit spielendem Video über die Browser-Erweiterung); nur lesen. Fürs OSD nach dem Wechsel der Ziel-App.
        /// </summary>
        public List<(string Name, int Value, bool Muted)> ReadControlled(AppConfig cfg, SpotifyController? spotify = null, YouTubeBridge? youtube = null)
        {
            var results = new List<(string Name, int Value, bool Muted)>();
            var youtubeDone = new HashSet<string>();
            foreach (var t in ControlTargets(cfg))
            {
                if (spotify != null && t.ProcessName.Contains("spotify", StringComparison.OrdinalIgnoreCase) && spotify.IsActive(cfg)
                    && spotify.CurrentVolume is int sv)
                {
                    results.Add((t.ProcessName, sv, sv == 0));
                    continue;
                }
                string? browser = youtube == null ? null : YouTubeBridge.BrowserOf(t.ProcessName);
                if (browser != null && youtube!.IsActive(cfg, browser))
                {
                    if (youtubeDone.Contains(browser)) continue;
                    if (youtube.Current(browser) is { } yt)
                    {
                        youtubeDone.Add(browser);
                        results.Add((youtube.PlayingName(browser) ?? "YouTube", yt.Volume, yt.Muted));
                        continue;
                    }
                }
                bool muted;
                try { muted = t.Control.SimpleAudioVolume.Mute; }
                catch { muted = false; }
                results.Add((t.ProcessName, SafeReadPercent(t), muted));
            }
            return results;
        }

        private static int SafeReadPercent(AudioSessionInfo t)
        {
            try { return (int)Math.Round(t.Control.SimpleAudioVolume.Volume * 100); }
            catch { return 0; }
        }

        /// <summary>Entspricht do_toggle_mute(): jede Ziel-Session wird einzeln umgeschaltet, Spotify-Sessions über die API, Firefox/Chrome mit spielendem YouTube über den Player.</summary>
        public List<(string Name, bool Muted)> ToggleMute(AppConfig cfg, SpotifyController? spotify = null, YouTubeBridge? youtube = null)
        {
            var results = new List<(string Name, bool Muted)>();
            var youtubeDone = new HashSet<string>();
            var spotifyDone = false;
            var wasapiMute = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase); // je App ein Zustand für alle ihre Sessions
            foreach (var t in ControlTargets(cfg))
            {
                if (spotify != null && t.ProcessName.Contains("spotify", StringComparison.OrdinalIgnoreCase) && spotify.IsActive(cfg))
                {
                    if (spotifyDone) continue; // über die API nur einmal umschalten
                    spotifyDone = true;
                    var m = spotify.ToggleMute();
                    if (m.HasValue) { results.Add((t.ProcessName, m.Value)); continue; }
                }

                string? browser = youtube == null ? null : YouTubeBridge.BrowserOf(t.ProcessName);
                if (browser != null && youtube!.IsActive(cfg, browser))
                {
                    if (youtubeDone.Contains(browser)) continue;
                    var m = youtube.ToggleMute(browser);
                    if (m.HasValue)
                    {
                        youtubeDone.Add(browser);
                        results.Add((youtube.PlayingName(browser) ?? "YouTube", m.Value));
                        continue;
                    }
                }

                try
                {
                    var vol = t.Control.SimpleAudioVolume;
                    if (!wasapiMute.TryGetValue(t.ProcessName, out bool mute))
                    {
                        mute = !vol.Mute; // erste Session der App bestimmt, weitere bekommen denselben Zustand
                        wasapiMute[t.ProcessName] = mute;
                        results.Add((t.ProcessName, mute));
                    }
                    vol.Mute = mute;
                }
                catch (Exception ex)
                {
                    Logger.Error($"ToggleMute {t.ProcessName}: {ex.Message}");
                }
            }
            return results;
        }

        private string _lastTargets = "";

        /// <summary>Protokoll: welche Apps der Knopf regelt (nur bei einer Änderung), z. B. um zu sehen, warum ein Spiel nicht geregelt wird.</summary>
        private void LogTargets(AppConfig cfg, List<AudioSessionInfo> targets)
        {
            string now = $"Profil {cfg.ActiveProfile}: " + (targets.Count == 0 ? "keine App"
                : string.Join(", ", targets.GroupBy(t => t.ProcessName).Select(g => g.Count() > 1 ? $"{g.Key} ({g.Count()} Sessions)" : g.Key)));
            if (now == _lastTargets) return;
            _lastTargets = now;
            Logger.Info($"Knopf regelt – {now}");
        }

        private static List<string> ProfileApps(AppConfig cfg, string? key)
        {
            if (key != null && cfg.Profiles.TryGetValue(key, out var apps))
                return apps.Select(a => a.ToLowerInvariant()).ToList();
            return new List<string>();
        }

        private static void DisposeQuietly(IDisposable? d)
        {
            try { d?.Dispose(); } catch { }
        }

        public void Dispose()
        {
            lock (_cacheLock)
            {
                foreach (var d in _devices) DisposeQuietly(d);
                DisposeQuietly(_enumerator);
                _devices = new List<MMDevice>();
                _enumerator = null;
                _cache = new List<AudioSessionInfo>();
            }
        }
    }
}
