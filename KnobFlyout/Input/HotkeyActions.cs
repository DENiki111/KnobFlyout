namespace KnobFlyout.Input
{
    /// <summary>Was ein eigener Hotkey (custom_hotkeys) tun kann. Ausgeführt in App.RunHotkeyAction, gewählt in den Einstellungen.</summary>
    internal static class HotkeyActions
    {
        public sealed record Item(string Key, string Glyph, string De, string En);

        public static readonly Item[] All =
        {
            new("flyout_toggle", "", "Media-Flyout ein-/ausblenden", "Show/hide the media flyout"),       // OpenInNewWindow
            new("flyout_show", "", "Media-Flyout anzeigen", "Show the media flyout"),                       // RedEye
            new("pin", "", "Flyout angeheftet lassen (an/aus)", "Keep the flyout pinned (on/off)"),        // Pin
            new("keep", "", "Spielende App dauerhaft anzeigen (an/aus)", "Keep the playing app on screen (on/off)"), // Pinned
            new("play_pause", "", "Play/Pause (Quelle im Flyout)", "Play/Pause (source in the flyout)"),
            new("next", "", "Nächster Titel", "Next track"),
            new("prev", "", "Vorheriger Titel", "Previous track"),
            new("skip_fwd", "", "Skip vor", "Skip forward"),
            new("skip_back", "", "Skip zurück", "Skip back"),
            new("switch_source", "", "Nächste Quelle", "Next source"),
            new("shuffle", "", "Zufallswiedergabe an/aus", "Shuffle on/off"),
            new("repeat", "", "Wiederholen umschalten", "Cycle repeat"),
            new("next_position", "", "Nächste gespeicherte Position", "Next saved position"),
            new("save_position", "", "Position speichern", "Save position"),
            new("reset_position", "", "Position zurücksetzen", "Reset position"),
            new("settings", "", "Einstellungen öffnen", "Open settings"),
        };

        public static Item? Find(string? key) => Array.Find(All, a => a.Key == key);

        /// <summary>Kurzer Text für die OSD-Karte der Rückmeldung (passt in die Kartenbreite). detail = z. B. Name der App bzw. Skip-Weite.</summary>
        public static string Short(string key, string? detail) => key switch
        {
            "flyout_toggle" or "flyout_show" => Loc.T("Media-Flyout", "Media flyout"),
            "pin" => Loc.T("Anheften", "Pin"),
            "keep" => detail != null ? Loc.T($"{detail} dauerhaft", $"Keep {detail}") : Loc.T("Dauerhaft anzeigen", "Keep on screen"),
            "play_pause" => "Play/Pause",
            "next" => Loc.T("Nächster Titel", "Next track"),
            "prev" => Loc.T("Vorheriger Titel", "Previous track"),
            "skip_fwd" => $"Skip +{detail} s",
            "skip_back" => $"Skip −{detail} s",
            "switch_source" => Loc.T("Nächste Quelle", "Next source"),
            "shuffle" => Loc.T("Zufallswiedergabe", "Shuffle"),
            "repeat" => detail ?? Loc.T("Wiederholen", "Repeat"),
            "reset_position" => Loc.T("Position zurückgesetzt", "Position reset"),
            "settings" => Loc.T("Einstellungen", "Settings"),
            _ => Find(key) is { } a ? Loc.T(a.De, a.En) : key,
        };

        public static bool IsKnown(string? key) => Find(key) != null;
    }
}
