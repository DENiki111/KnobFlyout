using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace KnobFlyout.Audio
{
    /// <summary>
    /// Version der verbundenen Browser-Erweiterung, ohne dass sie sie selbst meldet (geht auch mit allen schon veröffentlichten
    /// Versionen): Die Origin der Verbindung nennt die Erweiterung (Chrome/Opera: ID, Firefox: zufällige UUID je Installation),
    /// gesucht wird damit im Browserprofil. Chrome/Opera: Profil\Extensions\ID\Version_0\manifest.json bzw. bei entpackt geladenen
    /// der Pfad aus (Secure) Preferences; Firefox: prefs.js (extensions.webextensions.uuids: Add-on-ID → UUID) → extensions.json.
    /// Profile: die üblichen Orte und die der laufenden Browser (--user-data-dir bzw. -profile). Gelesen wird nur, nichts geändert.
    /// </summary>
    internal static class ExtensionVersion
    {
        /// <summary>Version (z. B. "1.3.3") oder null, wenn nicht zu finden.</summary>
        public static string? Find(string browser, string origin)
        {
            try
            {
                int sep = origin.IndexOf("://", StringComparison.Ordinal);
                if (sep < 0) return null;
                string id = origin[(sep + 3)..].Trim().TrimEnd('/');
                if (id.Length == 0) return null;
                return browser == YouTubeBridge.Firefox ? FindFirefox(id) : FindChromium(browser, id);
            }
            catch (Exception ex)
            {
                Logger.Error($"Version der Browser-Erweiterung: {ex.Message}");
                return null;
            }
        }

        // ── Chrome / Opera ──────────────────────────────────────────────────

        private static string? FindChromium(string browser, string id)
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var roots = new List<string>();
            if (browser == YouTubeBridge.Opera)
            {
                foreach (var name in new[] { "Opera Stable", "Opera GX Stable", "Opera Beta", "Opera GX Beta", "Opera Developer" })
                    roots.Add(Path.Combine(roaming, "Opera Software", name));
                roots.AddRange(ProcessArgs("opera", UserDataDir));
            }
            else
            {
                foreach (var name in new[] { @"Google\Chrome", @"Google\Chrome Beta", @"Google\Chrome SxS", "Chromium" })
                    roots.Add(Path.Combine(local, name, "User Data"));
                roots.AddRange(ProcessArgs("chrome", UserDataDir));
            }
            var found = new List<Version>();
            foreach (var profile in ChromiumProfiles(roots))
                if (Safe(() => ChromiumVersion(profile, id)) is { } v) found.Add(v);
            return found.Count == 0 ? null : Format(found.Max()!);
        }

        /// <summary>Profilordner unter den Wurzeln: die Wurzel selbst (Opera) und Unterordner mit Preferences (Default, Profile 1 …, Opera-Seitenprofile).</summary>
        private static IEnumerable<string> ChromiumProfiles(IEnumerable<string> roots)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var root in roots)
            {
                if (!Directory.Exists(root)) continue;
                var dirs = new List<string> { root };
                dirs.AddRange(Directory.EnumerateDirectories(root));
                string side = Path.Combine(root, "_side_profiles");
                if (Directory.Exists(side)) dirs.AddRange(Directory.EnumerateDirectories(side));
                foreach (var d in dirs)
                    if ((File.Exists(Path.Combine(d, "Preferences")) || File.Exists(Path.Combine(d, "Secure Preferences"))) && seen.Add(Path.GetFullPath(d)))
                        yield return d;
            }
        }

        private static Version? ChromiumVersion(string profile, string id)
        {
            // Aus dem Store bzw. als .crx installiert: eigener Ordner je Version
            string dir = Path.Combine(profile, "Extensions", id);
            if (Directory.Exists(dir))
            {
                var versions = Directory.EnumerateDirectories(dir).Select(d => Safe(() => ManifestVersion(Path.Combine(d, "manifest.json")))).Where(v => v != null).ToList();
                if (versions.Count > 0) return versions.Max();
            }
            // Entpackt geladen: Pfad (bzw. das Manifest) steht in den Einstellungen des Profils
            foreach (var file in new[] { "Secure Preferences", "Preferences" })
            {
                string path = Path.Combine(profile, file);
                if (!File.Exists(path)) continue;
                using var doc = JsonDocument.Parse(ReadShared(path));
                if (Child(doc.RootElement, "extensions") is not { } ext || Child(ext, "settings") is not { } settings || Child(settings, id) is not { } entry) continue;
                if (Child(entry, "manifest") is { } man && Child(man, "version") is { ValueKind: JsonValueKind.String } mv && Parse(mv.GetString()) is { } fromPrefs)
                    return fromPrefs;
                if (Child(entry, "path") is { ValueKind: JsonValueKind.String } p && p.GetString() is { Length: > 0 } extPath)
                {
                    string full = Path.IsPathRooted(extPath) ? extPath : Path.Combine(profile, "Extensions", extPath);
                    if (ManifestVersion(Path.Combine(full, "manifest.json")) is { } v) return v;
                }
            }
            return null;
        }

        private static readonly Regex UserDataDirRx = new("--user-data-dir=(?:\"([^\"]+)\"|(\\S+))", RegexOptions.IgnoreCase);
        private static IEnumerable<string> UserDataDir(string cmd)
        {
            foreach (Match m in UserDataDirRx.Matches(cmd)) yield return m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
        }

        // ── Firefox ─────────────────────────────────────────────────────────

        private static string? FindFirefox(string uuid)
        {
            string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var profiles = new List<string>();
            string baseDir = Path.Combine(roaming, "Mozilla", "Firefox");
            string profilesDir = Path.Combine(baseDir, "Profiles");
            if (Directory.Exists(profilesDir)) profiles.AddRange(Directory.EnumerateDirectories(profilesDir));
            // Profile an anderen Orten (profiles.ini: IsRelative=0)
            string ini = Path.Combine(baseDir, "profiles.ini");
            if (File.Exists(ini))
                foreach (var line in File.ReadAllLines(ini))
                    if (line.StartsWith("Path=", StringComparison.OrdinalIgnoreCase))
                    {
                        string p = line[5..].Trim().Replace('/', '\\');
                        profiles.Add(Path.IsPathRooted(p) ? p : Path.Combine(baseDir, p));
                    }
            profiles.AddRange(ProcessArgs("firefox", FirefoxProfile));

            var found = new List<Version>();
            foreach (var profile in profiles.Where(Directory.Exists).Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase))
                if (Safe(() => FirefoxVersion(profile, uuid)) is { } v) found.Add(v);
            return found.Count == 0 ? null : Format(found.Max()!);
        }

        private static readonly Regex UuidPrefRx = new("user_pref\\(\"extensions\\.webextensions\\.uuids\",\\s*\"((?:[^\"\\\\]|\\\\.)*)\"\\);");

        private static Version? FirefoxVersion(string profile, string uuid)
        {
            string prefs = Path.Combine(profile, "prefs.js");
            string addons = Path.Combine(profile, "extensions.json");
            if (!File.Exists(prefs) || !File.Exists(addons)) return null;
            var m = UuidPrefRx.Match(ReadShared(prefs));
            if (!m.Success) return null;
            // Wert ist ein JSON-Objekt als JS-String: erst den String auflösen, dann das Objekt lesen
            string json = JsonSerializer.Deserialize<string>("\"" + m.Groups[1].Value + "\"") ?? "";
            using var map = JsonDocument.Parse(json);
            if (map.RootElement.ValueKind != JsonValueKind.Object) return null;
            string? addonId = null;
            foreach (var p in map.RootElement.EnumerateObject())
                if (p.Value.ValueKind == JsonValueKind.String && string.Equals(p.Value.GetString(), uuid, StringComparison.OrdinalIgnoreCase)) addonId = p.Name;
            if (addonId == null) return null;
            using var db = JsonDocument.Parse(ReadShared(addons));
            if (db.RootElement.ValueKind != JsonValueKind.Object || !db.RootElement.TryGetProperty("addons", out var list) || list.ValueKind != JsonValueKind.Array) return null;
            foreach (var a in list.EnumerateArray())
                if (a.ValueKind == JsonValueKind.Object && a.TryGetProperty("id", out var aid) && aid.ValueKind == JsonValueKind.String && aid.GetString() == addonId
                    && a.TryGetProperty("version", out var ver) && ver.ValueKind == JsonValueKind.String)
                    return Parse(ver.GetString());
            return null;
        }

        private static readonly Regex FirefoxProfileRx = new("(?:^|\\s)--?profile\\s+(?:\"([^\"]+)\"|(\\S+))", RegexOptions.IgnoreCase);
        private static IEnumerable<string> FirefoxProfile(string cmd)
        {
            foreach (Match m in FirefoxProfileRx.Matches(cmd)) yield return m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
        }

        // ── Gemeinsam ───────────────────────────────────────────────────────

        private static Version? ManifestVersion(string manifest)
        {
            if (!File.Exists(manifest)) return null;
            using var doc = JsonDocument.Parse(ReadShared(manifest), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            return Child(doc.RootElement, "version") is { ValueKind: JsonValueKind.String } v ? Parse(v.GetString()) : null;
        }

        /// <summary>Eigenschaft eines JSON-Objekts (null, wenn es kein Objekt ist oder sie fehlt).</summary>
        private static JsonElement? Child(JsonElement e, string name) =>
            e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var c) ? c : null;

        /// <summary>Ein Profil lesen; kaputte oder gesperrte Dateien überspringen statt die ganze Suche abzubrechen.</summary>
        private static Version? Safe(Func<Version?> read)
        {
            try { return read(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or FormatException) { return null; }
        }

        private static Version? Parse(string? s) => Version.TryParse(s, out var v) ? v : null;

        private static string Format(Version v) => v.Revision > 0 ? v.ToString(4) : v.Build >= 0 ? v.ToString(3) : v.ToString(2);

        /// <summary>Datei lesen, auch wenn der Browser sie offen hält.</summary>
        private static string ReadShared(string path)
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var sr = new StreamReader(fs);
            return sr.ReadToEnd();
        }

        /// <summary>Werte aus den Befehlszeilen laufender Prozesse dieses Namens (z. B. eigener Profilordner).</summary>
        private static IEnumerable<string> ProcessArgs(string processName, Func<string, IEnumerable<string>> pick)
        {
            var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in Process.GetProcessesByName(processName))
            {
                using (p)
                {
                    string? cmd = CommandLine(p.Id);
                    if (cmd == null) continue;
                    foreach (var v in pick(cmd)) result.Add(v.Trim());
                }
            }
            return result;
        }

        private const int ProcessCommandLineInformation = 60;
        private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

        [DllImport("ntdll.dll")]
        private static extern int NtQueryInformationProcess(IntPtr process, int infoClass, IntPtr info, int length, out int returnLength);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);

        /// <summary>Befehlszeile eines Prozesses (Windows 8.1+, ohne Adminrechte für eigene Prozesse); null = geht nicht.</summary>
        private static string? CommandLine(int pid)
        {
            IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (h == IntPtr.Zero) return null;
            try
            {
                NtQueryInformationProcess(h, ProcessCommandLineInformation, IntPtr.Zero, 0, out int len);
                if (len <= 0 || len > 1 << 20) return null;
                IntPtr buf = Marshal.AllocHGlobal(len);
                try
                {
                    if (NtQueryInformationProcess(h, ProcessCommandLineInformation, buf, len, out _) != 0) return null;
                    int chars = (ushort)Marshal.ReadInt16(buf) / 2; // UNICODE_STRING.Length in Bytes
                    IntPtr text = Marshal.ReadIntPtr(buf, IntPtr.Size); // UNICODE_STRING.Buffer (nach Length/MaximumLength und Ausrichtung)
                    return chars > 0 ? Marshal.PtrToStringUni(text, chars) : null;
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
            finally { CloseHandle(h); }
        }
    }
}
