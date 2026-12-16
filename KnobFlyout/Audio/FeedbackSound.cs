using System.IO;
using System.Windows.Media;

namespace KnobFlyout.Audio
{
    /// <summary>
    /// Ton der Rückmeldung eigener Hotkeys (HotkeyFeedback.Sound): eine Datei aus Windows\Media (nur der Dateiname gespeichert)
    /// oder eine eigene Datei (voller Pfad; .wav, .mp3 …). Nur auf dem UI-Thread aufrufen (MediaPlayer).
    /// </summary>
    internal static class FeedbackSound
    {
        private static MediaPlayer? _player;

        public static string MediaFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media");

        /// <summary>Töne aus Windows\Media (Dateinamen), alphabetisch.</summary>
        public static List<string> WindowsSounds()
        {
            try
            {
                return Directory.GetFiles(MediaFolder, "*.wav").Select(Path.GetFileName).OfType<string>()
                    .OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList();
            }
            catch
            {
                return new List<string>();
            }
        }

        /// <summary>Voller Pfad zum gespeicherten Ton, null = kein Ton.</summary>
        public static string? PathOf(string? sound) =>
            string.IsNullOrWhiteSpace(sound) ? null : Path.IsPathRooted(sound) ? sound : Path.Combine(MediaFolder, sound);

        /// <summary>Anzeigename: Windows-Ton ohne „.wav“, eigene Datei mit ihrem Namen.</summary>
        public static string NameOf(string sound) => Path.GetFileNameWithoutExtension(sound);

        public static void Play(string? sound)
        {
            try
            {
                if (PathOf(sound) is not { } path || !File.Exists(path)) return;
                _player?.Close();
                _player = new MediaPlayer { Volume = 1 };
                _player.Open(new Uri(path));
                _player.Play();
            }
            catch (Exception ex)
            {
                Logger.Error($"Feedback-Ton: {ex.Message}");
            }
        }
    }
}
