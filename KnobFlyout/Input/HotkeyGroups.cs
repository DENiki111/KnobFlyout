namespace KnobFlyout.Input
{
    /// <summary>
    /// Gruppen von Hotkeys, die sich im Tray-Menü einzeln abschalten lassen (hotkeys_off), und die Einträge des Tray-Menüs
    /// (tray_items). „Alle Hotkeys“ (hotkeys_enabled) schaltet zusätzlich auch den Maus-Modus-Hotkey ab; der Knopf regelt immer.
    /// </summary>
    public static class HotkeyGroups
    {
        public const string Profile = "profile", Skip = "skip", Volume = "volume", Gestures = "gestures", Target = "target", Custom = "custom";

        /// <summary>Gruppe, Symbol, Name (in der Reihenfolge des Untermenüs).</summary>
        public static (string Key, string Glyph, string Label)[] All() => new[]
        {
            (Profile, "", Loc.T("Profil-Hotkey", "Profile hotkey")),
            (Skip, "", Loc.T("Skip-Hotkeys", "Skip keys")),
            (Volume, "", Loc.T("Lautstärke-Hotkeys", "Volume hotkeys")),
            (Gestures, "", Loc.T("Mediengesten", "Media gestures")),
            (Target, "", Loc.T("Ziel-App-Hotkey", "Target app hotkey")),
            (Custom, "", Loc.T("Eigene Hotkeys", "Custom hotkeys")),
        };

        /// <summary>Einträge des Tray-Menüs: „hotkeys“ = Hauptschalter, „hk_…“ = Hotkey im Untermenü, sonst Schalter.</summary>
        public const string TrayHotkeys = "hotkeys", TrayMode = "mode", TrayMouse = "mouse", TrayTarget = "target_app", TrayAuto = "auto_profile",
            TrayBridge = "bridge", TrayOsd = "osd";

        public static string TrayKey(string group) => "hk_" + group;

        /// <summary>Standard: Hauptschalter, alle Hotkeys einzeln, Modus und Maus-Modus.</summary>
        public static List<string> DefaultTrayItems() =>
            new[] { TrayHotkeys }.Concat(All().Select(g => TrayKey(g.Key))).Concat(new[] { TrayMode, TrayMouse }).ToList();
    }
}
