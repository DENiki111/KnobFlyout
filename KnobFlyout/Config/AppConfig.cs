using System.Text.Json.Serialization;

namespace KnobFlyout.Config
{
    /// <summary>
    /// Eine gespeicherte Snap-Position. X/Y = Lautstärke-Anker. MediaX/MediaY (optional) = zugehörige
    /// Media-Flyout-Position im "separate"-Layout, damit ein Klick auf "Position übernehmen" bzw.
    /// ein Hotkey-Zyklus beide Flyouts zusammen an ihre jeweils gespeicherte Stelle bewegt.
    /// </summary>
    public class SnapPosition
    {
        /// <summary>Feste Kennung (Positionsgedächtnis je Bildschirmaufbau, Protokoll); ältere Punkte bekommen sie beim Laden.</summary>
        [JsonPropertyName("id")] public string Id { get; set; } = "";
        [JsonPropertyName("x")] public int X { get; set; }
        [JsonPropertyName("y")] public int Y { get; set; }
        [JsonPropertyName("media_x")] public int? MediaX { get; set; }
        [JsonPropertyName("media_y")] public int? MediaY { get; set; }
        // Kachel und Bildschirm, aus denen der Punkt per Auswahl entstand (für die Anzeige in den Kacheln); fehlt bei älteren Punkten
        [JsonPropertyName("osd_tile"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? OsdTile { get; set; }
        [JsonPropertyName("osd_device"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? OsdDevice { get; set; }
        [JsonPropertyName("media_tile"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? MediaTile { get; set; }
        [JsonPropertyName("media_device"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? MediaDevice { get; set; }
    }

    /// <summary>
    /// Positionen je Bildschirmaufbau (Schlüssel = Placement.LayoutKey): wie sie beim Verlassen des Aufbaus waren (Left) und wie
    /// sie beim Betreten umgerechnet wurden (Entered). Kehrt der Aufbau zurück (Vollbild-Spiel beendet, Monitor wieder da), gelten
    /// unveränderte Positionen wieder genau wie vorher, statt ein zweites Mal ungenau umgerechnet zu werden.
    /// </summary>
    public class LayoutMemory
    {
        [JsonPropertyName("left")] public Dictionary<string, int[]> Left { get; set; } = new();
        [JsonPropertyName("entered")] public Dictionary<string, int[]> Entered { get; set; } = new();
        [JsonPropertyName("at")] public DateTime At { get; set; }
    }

    /// <summary>Gespeicherter Arbeitsbereich eines Bildschirms (WPF-Einheiten), um Auflösungswechsel zu erkennen.</summary>
    public class ScreenRef
    {
        [JsonPropertyName("device")] public string Device { get; set; } = "";
        [JsonPropertyName("x")] public double X { get; set; }
        [JsonPropertyName("y")] public double Y { get; set; }
        [JsonPropertyName("w")] public double W { get; set; }
        [JsonPropertyName("h")] public double H { get; set; }
        [JsonPropertyName("primary")] public bool Primary { get; set; }
    }

    /// <summary>
    /// 1:1-Abbild von DEFAULT_CONFIG aus knob_service.py. JSON-Keys bleiben identisch
    /// (snake_case), damit eine vorhandene config.json kompatibel bleibt.
    /// </summary>
    public class AppConfig
    {
        [JsonPropertyName("apps")] public List<string> Apps { get; set; } = new();
        [JsonPropertyName("exclude")] public List<string> Exclude { get; set; } = new();
        [JsonPropertyName("mode")] public string Mode { get; set; } = "active";
        [JsonPropertyName("step")] public int Step { get; set; } = 2;
        [JsonPropertyName("step_spotify")] public int StepSpotify { get; set; } = 4;
        /// <summary>Maus-Modus an: Mausrad über dem Fenster einer App mit Ton regelt deren Lautstärke (umschalten per mouse_mode_hotkey/Tray).</summary>
        [JsonPropertyName("mouse_mode")] public bool MouseMode { get; set; } = false;
        [JsonPropertyName("mouse_mode_hotkey")] public string MouseModeHotkey { get; set; } = "";
        /// <summary>Tray-Menü: alle KnobFlyout-Hotkeys an/aus (der Knopf regelt immer).</summary>
        [JsonPropertyName("hotkeys_enabled")] public bool HotkeysEnabled { get; set; } = true;
        /// <summary>Tray-Menü: einzeln abgeschaltete Hotkey-Gruppen (Input.HotkeyGroups).</summary>
        [JsonPropertyName("hotkeys_off")] public List<string> HotkeysOff { get; set; } = new();
        /// <summary>Einträge des Tray-Menüs (Input.HotkeyGroups.Tray*, „hk_“ + Gruppe); null = Standard.</summary>
        [JsonPropertyName("tray_items")] public List<string>? TrayItems { get; set; }
        public List<string> TrayItemsOrDefault() => TrayItems ?? Input.HotkeyGroups.DefaultTrayItems();

        /// <summary>Schrittweite je App (Prozessname wie „game.exe“ → Prozentpunkte je Klick); fehlt = step bzw. step_spotify.</summary>
        [JsonPropertyName("app_steps")] public Dictionary<string, int> AppSteps { get; set; } = new();

        /// <summary>Schrittweite für diese App: eigene, sonst Spotify-Schrittweite bei Spotify, sonst die allgemeine.</summary>
        public int StepFor(string processName)
        {
            string name = processName.ToLowerInvariant();
            if (!name.EndsWith(".exe")) name += ".exe";
            if (AppSteps.TryGetValue(name, out int own) && own > 0) return Math.Clamp(own, 1, 50);
            return name.Contains("spotify") ? StepSpotify : Step;
        }
        [JsonPropertyName("osd")] public bool Osd { get; set; } = true;
        [JsonPropertyName("osd_duration")] public int OsdDuration { get; set; } = 2500;
        /// <summary>OSD für Feststell-, Num- und Rollen-Taste anzeigen.</summary>
        [JsonPropertyName("lock_keys_osd")] public bool LockKeysOsd { get; set; } = true;
        /// <summary>Lautstärke-/Media-Flyout von Windows 10 ausblenden (Osd/NativeFlyout).</summary>
        [JsonPropertyName("hide_windows_flyout")] public bool HideWindowsFlyout { get; set; } = false;
        /// <summary>Animationen in Einstellungen und Tutorial (Überblenden, Klick, Seitenwechsel, Schalter, Aufklappen).</summary>
        [JsonPropertyName("settings_animations")] public bool SettingsAnimations { get; set; } = true;

        /// <summary>Aussehen der Einstellungen (und des Tutorials): "classic" (Windows-11-Grau), "midnight" (Verlauf aus zwei
        /// eigenen Farben, die obere ist auch Akzent), "tiles" (Farbkacheln, statisch, hell/dunkel nach Theme).</summary>
        [JsonPropertyName("settings_design")] public string SettingsDesign { get; set; } = "classic";
        public const string DefaultFadeTop = "#5B8CFF", DefaultFadeBottom = "#0D1220";
        [JsonPropertyName("settings_fade_top")] public string SettingsFadeTop { get; set; } = DefaultFadeTop;
        [JsonPropertyName("settings_fade_bottom")] public string SettingsFadeBottom { get; set; } = DefaultFadeBottom;
        /// <summary>Eigener Text je Feststelltaste im OSD (CapsLock/NumLock/ScrollLock → Name); fehlt/leer = Standardname.</summary>
        [JsonPropertyName("lock_key_names")] public Dictionary<string, string> LockKeyNames { get; set; } = new();
        [JsonPropertyName("osd_x")] public int? OsdX { get; set; }
        [JsonPropertyName("osd_y")] public int? OsdY { get; set; }

        [JsonPropertyName("spotify_use_api")] public bool SpotifyUseApi { get; set; } = false;
        [JsonPropertyName("spotify_client_id")] public string SpotifyClientId { get; set; } = "";
        [JsonPropertyName("spotify_client_secret")] public string SpotifyClientSecret { get; set; } = "";

        /// <summary>YT-Bridge: spielt in Firefox/Chrome ein YouTube-Video, regelt der Knopf den YouTube-Player statt der Browser-Session (braucht die Erweiterung aus Browser/firefox bzw. Browser/chrome).</summary>
        [JsonPropertyName("youtube_bridge")] public bool YoutubeBridge { get; set; } = false;
        /// <summary>Browser-Addon: Webseiten, deren Player der Knopf NICHT regeln soll (Namen wie in YouTubeBridge.Sites) – dort regelt er wie ohne Addon den Browser.</summary>
        [JsonPropertyName("bridge_sites_off")] public List<string> BridgeSitesOff { get; set; } = new();

        /// <summary>Einführung: Häkchen „Nicht mehr anzeigen“ – ohne es erscheint sie bei jedem Öffnen der Einstellungen.</summary>
        [JsonPropertyName("tutorial_hidden")] public bool TutorialHidden { get; set; } = false;
        /// <summary>Einführung wurde schon einmal gezeigt (sonst erscheint sie beim Programmstart).</summary>
        [JsonPropertyName("tutorial_started")] public bool TutorialStarted { get; set; } = false;

        [JsonPropertyName("active_profile")] public string ActiveProfile { get; set; } = "music";
        [JsonPropertyName("profile_hotkey")] public string ProfileHotkey { get; set; } = "ctrl+shift+p";

        [JsonPropertyName("profiles")]
        public Dictionary<string, List<string>> Profiles { get; set; } = new()
        {
            ["gaming"] = new(),
            ["communication"] = new(),
            ["music"] = new(),
            ["video"] = new(),
        };

        [JsonPropertyName("seen_apps")] public List<string> SeenApps { get; set; } = new();

        /// <summary>Zuweisungs-OSD: Popup, das bei einer neuen App nach dem Profil fragt. Aus: Die App bleibt ohne Profil, automatisch einsortieren läuft weiter.</summary>
        [JsonPropertyName("new_app_popup")] public bool NewAppPopup { get; set; } = true;

        /// <summary>Neue Apps ohne Rückfrage einsortieren (Profiles/AppClassifier.cs); nicht Erkanntes fragt weiter das Popup.</summary>
        [JsonPropertyName("auto_assign")] public bool AutoAssign { get; set; } = true;

        /// <summary>Art der App (games, browsers, music, comms) → Profil; "" = nachfragen, fehlt = Standard-Profil der Art.</summary>
        [JsonPropertyName("auto_assign_map")] public Dictionary<string, string> AutoAssignMap { get; set; } = new();

        /// <summary>"active" = nur spielende Apps | "assigned" = alle zugewiesenen Apps des Profils.</summary>
        [JsonPropertyName("profile_mode")] public string ProfileMode { get; set; } = "active";
        [JsonPropertyName("skip_empty_profiles")] public bool SkipEmptyProfiles { get; set; } = false;

        /// <summary>Automatisch wechseln: Spielt eine zugewiesene App neu los, wird ihr Profil aktiv (die zuletzt gestartete gewinnt, danach bleibt es).</summary>
        [JsonPropertyName("auto_profile")] public bool AutoProfile { get; set; } = false;
        /// <summary>"sound" = jeder hörbare Ton (Pegel der Audio-Session) | "media" = nur Medien-Wiedergabe (Windows-Media-Sessions).</summary>
        [JsonPropertyName("auto_profile_source")] public string AutoProfileSource { get; set; } = "sound";
        /// <summary>Profil-OSD beim automatischen Wechsel zeigen.</summary>
        [JsonPropertyName("auto_profile_osd")] public bool AutoProfileOsd { get; set; } = true;
        /// <summary>Auslöser „priority“ (Medien-Priorität): so lange pausiert gilt eine Medienquelle als inaktiv, dann wechselt es zum Spiel (Sekunden).</summary>
        [JsonPropertyName("auto_profile_inactive_s")] public int AutoProfileInactiveSeconds { get; set; } = 10;
        /// <summary>Auslöser „priority“: spielt die Medienquelle wieder, zurück zu ihrem Profil (sonst erst, wenn kein Spiel mehr läuft).</summary>
        [JsonPropertyName("auto_profile_return")] public bool AutoProfileReturn { get; set; } = true;

        /// <summary>Nur eine App steuern: Spielen mehrere Apps des aktiven Profils, gehen Knopf, Flyout, Skip und Play/Pause nur an die gewählte (Ziel-App).</summary>
        [JsonPropertyName("target_app")] public bool TargetApp { get; set; } = false;
        /// <summary>"new" = eine neu startende App wird Ziel | "keep" = die Auswahl bleibt.</summary>
        [JsonPropertyName("target_app_new")] public string TargetAppNew { get; set; } = "new";
        /// <summary>Auswahl im Lautstärke-OSD: "click" = Klick wechselt (mit „1/2“) | "pills" = App-Pills | "wheel" = Mausrad.</summary>
        [JsonPropertyName("target_app_osd")] public string TargetAppOsd { get; set; } = "click";
        /// <summary>Hotkey: nächste App als Ziel (leer = keiner).</summary>
        [JsonPropertyName("target_app_hotkey")] public string TargetAppHotkey { get; set; } = "";

        /// <summary>Farbschema für Einstellungen, moderne OSD-Karten und Media-Flyout: "system" | "light" | "dark".</summary>
        [JsonPropertyName("theme")] public string Theme { get; set; } = "system";

        /// <summary>"dark" = eigenes Design | "modern"/"windows" = ModernFlyouts-Look (Standard) | "win11" = Windows-11-Look.</summary>
        [JsonPropertyName("osd_design")] public string OsdDesign { get; set; } = "modern";
        [JsonPropertyName("color_profiles")] public Dictionary<string, Dictionary<string, string>> ColorProfiles { get; set; } = new();
        [JsonPropertyName("win_alpha")] public double WinAlpha { get; set; } = 0.88;

        /// <summary>Deckkraft von Text, Symbolen, Leisten und Knöpfen der OSD-Karten und des Neue-App-Popups in % (20–100; Hintergrund: win_alpha).</summary>
        [JsonPropertyName("osd_content_opacity")] public int OsdContentOpacity { get; set; } = 100;

        /// <summary>
        /// Profile (max. 6, Reihenfolge = Wechsel-Reihenfolge): Schlüssel für profiles/active_profile, Name,
        /// Logo und Farbe. Leer = die 4 Standard-Profile (ConfigManager füllt beim Laden auf, Farben aus
        /// profile_color_*). Alle Profile sind frei änderbar und löschbar (mindestens eins bleibt).
        /// </summary>
        [JsonPropertyName("profile_list")] public List<ProfileEntry> ProfileList { get; set; } = new();

        // Farben der 4 Standard-Profile vor profile_list – nur noch Startwerte beim Anlegen der Liste.
        [JsonPropertyName("profile_color_gaming")] public string ProfileColorGaming { get; set; } = "#a855f7";
        [JsonPropertyName("profile_color_communication")] public string ProfileColorCommunication { get; set; } = "#3b82f6";
        [JsonPropertyName("profile_color_music")] public string ProfileColorMusic { get; set; } = "#4ade80";
        [JsonPropertyName("profile_color_video")] public string ProfileColorVideo { get; set; } = "#f97316";

        [JsonPropertyName("snap_positions")] public List<SnapPosition> SnapPositions { get; set; } = new();
        [JsonPropertyName("snap_enabled")] public bool SnapEnabled { get; set; } = false;
        [JsonPropertyName("snap_hold_ms")] public int SnapHoldMs { get; set; } = 600;

        /// <summary>"combined" = Media-Flyout hängt direkt am Lautstärke-Stapel (ModernFlyouts-Look) |
        /// "separate" = beide unabhängig frei positionierbar. "combined" wirkt nur bei osd_design "modern"/"windows"/"win11".</summary>
        [JsonPropertyName("osd_layout")] public string OsdLayout { get; set; } = "combined";

        /// <summary>Nur bei "combined": "below" = Media-Flyout unter dem Lautstärke-Stapel | "above" = darüber.
        /// Standard zusammen mit combined_anchor "media": OSD hängt unter dem Media-Flyout.</summary>
        [JsonPropertyName("media_combined_side")] public string MediaCombinedSide { get; set; } = "above";

        /// <summary>Nur bei "combined": "osd" = Media-Flyout hängt am Lautstärke-Stapel | "media" = Stapel hängt am Media-Flyout.
        /// Die Einstellungen setzen ihn passend zum gewählten Platz (Placement.CombinedAnchorFor).</summary>
        [JsonPropertyName("combined_anchor")] public string CombinedAnchor { get; set; } = "media";

        /// <summary>Sprache der Oberfläche: "de" | "en".</summary>
        [JsonPropertyName("language")] public string Language { get; set; } = "de";

        /// <summary>Design des Media-Flyouts, unabhängig vom OSD: "modernflyouts" | "win11" | "custom" (eigenes, media_custom_*).</summary>
        [JsonPropertyName("media_design")] public string MediaDesign { get; set; } = "modernflyouts";

        /// <summary>Aufbau des Flyouts je Design (Reihenfolge, was zu sehen ist, Cover, Knöpfe), siehe MediaLayout.</summary>
        [JsonPropertyName("media_layouts")] public Dictionary<string, MediaLayout> MediaLayouts { get; set; } = new();

        /// <summary>Unter einem Namen gespeicherte Flyout-Designs.</summary>
        [JsonPropertyName("media_saved_designs")] public List<SavedMediaDesign> MediaSavedDesigns { get; set; } = new();

        /// <summary>Name des gerade gewählten gespeicherten Designs ("" = keins).</summary>
        [JsonPropertyName("media_saved_active")] public string MediaSavedActive { get; set; } = "";

        /// <summary>Anpassungen aus Versionen, die sie in der Voreinstellung speicherten, sind in eigene Designs umgezogen.</summary>
        [JsonPropertyName("media_designs_split")] public bool MediaDesignsSplit { get; set; }

        /// <summary>Eigene OSD-Farben je Design (Design → MediaLayout.Color* → Hex); was fehlt, bleibt wie im Design. Das Design „Eigenes“ hat dafür color_*.</summary>
        [JsonPropertyName("osd_colors")] public Dictionary<string, Dictionary<string, string>> OsdColors { get; set; } = new();

        /// <summary>Unter einem Namen gespeicherte OSD-Designs und das gerade gewählte.</summary>
        [JsonPropertyName("osd_saved_designs")] public List<SavedOsdDesign> OsdSavedDesigns { get; set; } = new();
        [JsonPropertyName("osd_saved_active")] public string OsdSavedActive { get; set; } = "";

        /// <summary>Ein Farbprofil gilt beim Auswählen für OSD und Media-Flyout zugleich.</summary>
        [JsonPropertyName("color_profile_both")] public bool ColorProfileBoth { get; set; } = false;

        private string OsdColorKey => OsdDesign == "windows" ? "modern" : OsdDesign;

        private SavedOsdDesign? ActiveOsdDesign => OsdSavedActive.Length > 0 ? OsdSavedDesigns.Find(s => s.Name == OsdSavedActive && s.Design == OsdDesign) : null;

        /// <summary>Eigene Farben des gewählten OSD-Designs (bei einem eigenen Design dessen), nur zum Lesen (Änderungen über SetOsdColor).</summary>
        public MediaLayout OsdColorSet() => ActiveOsdDesign is { } own ? new() { Colors = own.Colors }
            : new() { Colors = OsdColors.TryGetValue(OsdColorKey, out var colors) ? colors : null };

        public void SetOsdColor(string key, string? hex)
        {
            var set = OsdColorSet();
            set.SetColor(key, hex);
            if (ActiveOsdDesign is { } own) own.Colors = set.Colors;
            else if (set.Colors == null) OsdColors.Remove(OsdColorKey);
            else OsdColors[OsdColorKey] = set.Colors;
        }

        public void ClearOsdColors()
        {
            if (ActiveOsdDesign is { } own) own.Colors = null;
            else OsdColors.Remove(OsdColorKey);
        }

        /// <summary>Kein eigenes OSD-Design mehr: wieder die Standardfarben des gewählten Designs (wie SelectMediaPreset beim Flyout).</summary>
        public void SelectOsdPreset()
        {
            OsdSavedActive = "";
            ClearOsdColors();
            OsdLayouts.Remove(OsdColorKey);
            if (OsdDesign == "dark") SavedOsdDesign.ResetCustom(this);
        }

        /// <summary>Aufbau der OSD-Karten je Design (Design → Aufbau); in der Praxis nur im Entwurf von „Design anpassen“ belegt, gespeichert wird als eigenes Design.</summary>
        [JsonPropertyName("osd_layouts")] public Dictionary<string, OsdCardLayout> OsdLayouts { get; set; } = new();

        /// <summary>Aufbau der OSD-Karten des gewählten Designs (bei einem eigenen Design dessen); Änderungen über SetCardLayout.</summary>
        public OsdCardLayout CardLayout() => ActiveOsdDesign is { } own ? own.Layout?.Clone() ?? new OsdCardLayout()
            : OsdLayouts.TryGetValue(OsdColorKey, out var layout) ? layout.Clone() : new OsdCardLayout();

        public void SetCardLayout(OsdCardLayout layout)
        {
            var value = layout.IsEmpty ? null : layout;
            if (ActiveOsdDesign is { } own) own.Layout = value;
            else if (value == null) OsdLayouts.Remove(OsdColorKey);
            else OsdLayouts[OsdColorKey] = value;
        }

        // Bis 1.3 gab es den Aufbau nur für „Eigenes“, Zeitleiste/±10 s/„…“ galten für alle Designs: werden beim Laden in
        // media_layouts übernommen (EnsureLayouts) und danach nicht mehr geschrieben.
        [JsonPropertyName("media_custom_order"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<string>? OldCustomOrder { get; set; }
        [JsonPropertyName("media_custom_show_app"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? OldCustomShowApp { get; set; }
        [JsonPropertyName("media_custom_show_times"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? OldCustomShowTimes { get; set; }
        [JsonPropertyName("media_custom_cover"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? OldCustomCover { get; set; }
        [JsonPropertyName("media_custom_cover_size"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? OldCustomCoverSize { get; set; }
        [JsonPropertyName("media_custom_buttons"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? OldCustomButtons { get; set; }
        [JsonPropertyName("media_custom_buttons_align"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? OldCustomButtonsAlign { get; set; }
        [JsonPropertyName("media_custom_button_size"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? OldCustomButtonSize { get; set; }
        [JsonPropertyName("media_custom_more_pos"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? OldCustomMorePos { get; set; }
        [JsonPropertyName("media_custom_title_size"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? OldCustomTitleSize { get; set; }
        [JsonPropertyName("media_custom_show_title"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? OldCustomShowTitle { get; set; }
        [JsonPropertyName("media_custom_show_artist"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? OldCustomShowArtist { get; set; }
        [JsonPropertyName("media_custom_show_sources"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? OldCustomShowSources { get; set; }
        [JsonPropertyName("media_custom_show_prev"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? OldCustomShowPrev { get; set; }
        [JsonPropertyName("media_custom_show_play"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? OldCustomShowPlay { get; set; }
        [JsonPropertyName("media_custom_show_next"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? OldCustomShowNext { get; set; }
        [JsonPropertyName("media_skip_buttons"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? OldSkipButtons { get; set; }
        [JsonPropertyName("media_show_progress"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? OldShowProgress { get; set; }
        [JsonPropertyName("media_show_more"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? OldShowMore { get; set; }

        /// <summary>Eigene Farben des Designs „Eigenes“.</summary>
        [JsonPropertyName("media_custom_bg")] public string MediaCustomBg { get; set; } = "#222222";
        [JsonPropertyName("media_custom_fg")] public string MediaCustomFg { get; set; } = "#ffffff";
        [JsonPropertyName("media_custom_sub")] public string MediaCustomSub { get; set; } = "#a0a0a6";
        [JsonPropertyName("media_custom_accent")] public string MediaCustomAccent { get; set; } = "#3b82f6";
        [JsonPropertyName("media_custom_button_bg")] public string MediaCustomButtonBg { get; set; } = "#3a3a3a";
        [JsonPropertyName("media_custom_track")] public string MediaCustomTrack { get; set; } = "#5a5a5a";

        /// <summary>
        /// Einträge im "…"-Menü des Media-Flyouts (Reihenfolge egal): "shuffle", "repeat", "switch_source",
        /// "keep", "bridge", "skip_hotkeys", "skip_playing", "pin", "save_position", "next_position", "reset_position", "settings", "close",
        /// dazu die Einstellungen aus MoreMenuSettingKeys.
        /// </summary>
        [JsonPropertyName("media_more_items")] public List<string> MediaMoreItems { get; set; } = new() { "shuffle", "repeat", "keep" };

        /// <summary>„Dauerhaft anzeigen“ wurde einmalig ins „…“-Menü aufgenommen (danach bleibt es die Wahl des Nutzers).</summary>
        [JsonPropertyName("media_more_keep_added")] public bool MediaMoreKeepAdded { get; set; }

        /// <summary>„Browser-Erweiterung an/aus“ wurde einmalig ins „…“-Menü aufgenommen.</summary>
        [JsonPropertyName("media_more_bridge_added")] public bool MediaMoreBridgeAdded { get; set; }

        /// <summary>„Skip nur bei Wiedergabe“ wurde einmalig ins „…“-Menü aufgenommen.</summary>
        [JsonPropertyName("media_more_skip_playing_added")] public bool MediaMoreSkipPlayingAdded { get; set; }

        /// <summary>Einstellungen im „…“-Menü (Browser-Videos einzeln, Quelle wechseln, Höchstens, Skip-Weite, Skip-Hotkey halten,
        /// Tempo beim Vorspulen, Anzeigedauer, Mit der Maus verschieben) wurden einmalig aufgenommen.</summary>
        [JsonPropertyName("media_more_settings_added")] public bool MediaMoreSettingsAdded { get; set; }

        /// <summary>Diese Einstellungen stehen von sich aus im „…“-Menü (MediaMoreSettingsAdded).</summary>
        public static readonly string[] MoreMenuSettingKeys = { "sources_tabs", "switch_mode", "sources_max", "skip_seconds", "skip_hold", "ff_speed", "duration", "snap" };

        /// <summary>Rechtsklick aufs Media-Flyout öffnet das „…“-Menü an der Maus.</summary>
        [JsonPropertyName("media_right_click_menu")] public bool MediaRightClickMenu { get; set; } = false;
        /// <summary>„…“-/Rechtsklick-Menü des Flyouts schließt, wenn die Maus so lange nicht darüber ist (ms, 0 = nie).</summary>
        [JsonPropertyName("media_menu_autohide_ms")] public int MediaMenuAutoHideMs { get; set; } = 5000;

        /// <summary>Lite-Modus: Der Knopf regelt nur die Windows-Lautstärke (KnobFlyout-OSD nach osd_enabled), dazu das Media-Flyout; keine Profile.</summary>
        [JsonPropertyName("lite_mode")] public bool LiteMode { get; set; } = false;

        /// <summary>Wie der Knopf gerade regelt: "apps" (Apps des aktiven Profils), "master" (Windows-Lautstärke über KnobFlyout) oder "windows" (Tasten an Windows).
        /// Windows-Lautstärke bei ausgeschaltetem OSD geht an Windows durch, damit die normale Windows-Anzeige erscheint.</summary>
        public string VolumeRoute()
        {
            string route;
            if (LiteMode) route = "master";
            else
            {
                var entry = ProfileList.FirstOrDefault(p => p.Key == ActiveProfile) ?? ProfileList.FirstOrDefault();
                route = entry?.SystemVolume switch
                {
                    "knobflyout" => "master",
                    "windows" => "windows",
                    _ => "apps",
                };
            }
            return route == "master" && !Osd ? "windows" : route;
        }

        /// <summary>Hotkeys für ±10 s aktiv (per "…"-Menü schnell umschaltbar, ohne die Tasten zu löschen).</summary>
        [JsonPropertyName("media_skip_hotkeys_enabled")] public bool MediaSkipHotkeysEnabled { get; set; } = true;

        /// <summary>Skip-Hotkeys nur, solange etwas spielt (und bis 10 s nach Pause/Skip); sonst geht die Taste an die App im Vordergrund. Aus = immer KnobFlyout.</summary>
        [JsonPropertyName("media_skip_only_playing")] public bool MediaSkipOnlyPlaying { get; set; } = true;

        /// <summary>Skip-Weite in Sekunden für die Skip-Hotkeys und die ±-Knöpfe im Flyout (Einstellung 5–60).</summary>
        [JsonPropertyName("media_skip_seconds")] public int MediaSkipSeconds { get; set; } = 10;

        /// <summary>Skip-Weite, auf 1–600 s begrenzt (falls in der config.json von Hand Unsinn steht).</summary>
        public int SkipSeconds() => Math.Clamp(MediaSkipSeconds, 1, 600);

        /// <summary>Skip-Hotkey gedrückt halten: "once" (ein Sprung je Druck) | "repeat" (weiter skippen) | "ff" (vor: vorspulen über die Browser-Erweiterung; zurück und wo das nicht geht: weiter skippen).</summary>
        [JsonPropertyName("media_skip_hold")] public string MediaSkipHold { get; set; } = "once";
        /// <summary>Tempo beim Vorspulen: 2, 4 oder 8.</summary>
        [JsonPropertyName("media_skip_ff_speed")] public int MediaSkipFfSpeed { get; set; } = 2;
        /// <summary>„Skip vor“ gehalten bei einem Livestream: hinter Live zu Live springen, schon auf Live vorspulen im Tempo media_skip_ff_speed (Browser-Erweiterung ab 1.3.5, in jedem Halten-Modus).</summary>
        [JsonPropertyName("media_skip_live")] public bool MediaSkipLive { get; set; } = true;

        /// <summary>Eckenradius in px (0 = eckig) der OSD-Karten/Neue-App-Popup bzw. des Media-Flyouts.</summary>
        [JsonPropertyName("osd_corner_radius")] public int OsdCornerRadius { get; set; } = 8;
        [JsonPropertyName("media_corner_radius")] public int MediaCornerRadius { get; set; } = 8;

        /// <summary>Klick auf OSD-Karte oder Media-Flyout (nicht auf einen Knopf) blendet es sofort aus.</summary>
        [JsonPropertyName("click_to_dismiss")] public bool ClickToDismiss { get; set; } = false;

        /// <summary>Deckkraft des Media-Flyout-Hintergrunds in % (0–100; Inhalt: media_content_opacity).</summary>
        [JsonPropertyName("media_opacity")] public int MediaOpacity { get; set; } = 97;

        /// <summary>Deckkraft von Text, Symbolen, Cover, Leiste und Knöpfen des Media-Flyouts in % (20–100).</summary>
        [JsonPropertyName("media_content_opacity")] public int MediaContentOpacity { get; set; } = 100;

        /// <summary>Cover-Hintergrund des Media-Flyouts: Unschärfe-Radius (0–60) und Abdunkelung/Aufhellung darüber (0–100 %).</summary>
        [JsonPropertyName("media_art_blur")] public int MediaArtBlur { get; set; } = 28;
        [JsonPropertyName("media_art_dim")] public int MediaArtDim { get; set; } = 75;

        /// <summary>
        /// Medien-Gesten: "Nächster Titel" und "Quelle wechseln" (media_switch_*) je mit eigener Taste
        /// ("" = Medien-Play/Pause-Taste, sonst Hotkey wie "ctrl+alt+n") und Geste "hold" (lange halten,
        /// media_switch_hold_ms) oder "double" (zweimal schnell drücken, media_double_ms).
        /// </summary>
        [JsonPropertyName("media_next_enabled")] public bool MediaNextEnabled { get; set; } = false;
        [JsonPropertyName("media_next_key")] public string MediaNextKey { get; set; } = "";
        [JsonPropertyName("media_next_gesture")] public string MediaNextGesture { get; set; } = "double";
        [JsonPropertyName("media_switch_key")] public string MediaSwitchKey { get; set; } = "";
        [JsonPropertyName("media_switch_gesture")] public string MediaSwitchGesture { get; set; } = "hold";
        /// <summary>„Quelle wechseln“: "switch" = alte Quelle pausieren, neue starten | "select" = nur wählen, die Play/Pause-Taste steuert danach die gewählte.</summary>
        [JsonPropertyName("media_switch_mode")] public string MediaSwitchMode { get; set; } = "switch";

        /// <summary>Play/Pause-Taste spielt bzw. pausiert immer die Quelle, die das Flyout zeigt (auch einen Video-Tab), statt der, die Windows als aktuell meldet.</summary>
        [JsonPropertyName("media_playpause_shown")] public bool MediaPlayPauseShown { get; set; } = false;

        /// <summary>Quellen im Flyout (Pills) und für „Quelle wechseln“: höchstens so viele (2–4), die zuletzt gespielten; die gezeigte bleibt immer dabei.</summary>
        [JsonPropertyName("media_sources_max")] public int MediaSourcesMax { get; set; } = 4;
        /// <summary>Mehrere Videos eines Browsers einzeln zeigen (Browser-Erweiterung, bei „Nur eine App steuern“); aus = ein Eintrag je Browser.</summary>
        [JsonPropertyName("media_sources_tabs")] public bool MediaSourcesTabs { get; set; } = true;
        /// <summary>Quelle, die so viele Minuten nicht mehr gespielt hat, verschwindet aus den Quellen im Flyout (0 = nie; die gezeigte bleibt).</summary>
        [JsonPropertyName("media_sources_idle")] public int MediaSourcesIdle { get; set; } = 0;
        /// <summary>Ausblenden nach media_sources_idle nur für Browser-Tabs (Video-Tabs und Browser); andere Apps bleiben.</summary>
        [JsonPropertyName("media_sources_idle_tabs")] public bool MediaSourcesIdleTabs { get; set; } = false;
        /// <summary>Feste Quellen: App-Namen wie in der Quellen-Leiste, stehen immer zum Wechseln da (zusätzlich zu „Höchstens“, nie ausgeblendet).</summary>
        [JsonPropertyName("media_sources_fixed")] public List<string> MediaSourcesFixed { get; set; } = new();
        /// <summary>Apps ohne Skip: Namen wie in der Quellen-Leiste (z. B. Spotify); ist eine davon das Ziel der Skip-Hotkeys, springen sie nicht (die ±-Knöpfe im Flyout schon).</summary>
        [JsonPropertyName("media_skip_exclude")] public List<string> MediaSkipExclude { get; set; } = new();
        /// <summary>Skip-Hotkey bei diesen Apps: pass = Taste geht normal durch (an Windows bzw. das Programm im Vordergrund), track = nächster/voriger Titel.</summary>
        [JsonPropertyName("media_skip_exclude_mode")] public string MediaSkipExcludeMode { get; set; } = "pass";
        [JsonPropertyName("media_double_ms")] public int MediaDoubleMs { get; set; } = 400;

        /// <summary>Snap-Zyklus: weiter gehalten → jeder weitere Wechsel nach halber Haltedauer (sonst nach voller).</summary>
        [JsonPropertyName("snap_repeat_fast")] public bool SnapRepeatFast { get; set; } = true;
        [JsonPropertyName("media_osd_x")] public int? MediaOsdX { get; set; }
        [JsonPropertyName("media_osd_y")] public int? MediaOsdY { get; set; }

        /// <summary>
        /// Platz-Voreinstellung (passt sich jeder Auflösung an): "custom" (osd_x/osd_y bzw. media_osd_x/y,
        /// leer = oben rechts bzw. oben mittig) | 3×3-Plätze "top_left" | "top_center" | "top_right" | "middle_left"
        /// | "center" | "middle_right" | "bottom_left" | "bottom_center" | "bottom_right" (Kacheln in den Einstellungen).
        /// Verschieben per Maus/Snap-Punkt setzt wieder "custom".
        /// </summary>
        [JsonPropertyName("osd_corner_preset")] public string OsdCornerPreset { get; set; } = "custom";
        [JsonPropertyName("media_corner_preset")] public string MediaCornerPreset { get; set; } = "custom";

        /// <summary>Bildschirm für die Ecken-Voreinstellungen (Gerätename wie "\\.\DISPLAY2", leer = Hauptbildschirm).</summary>
        [JsonPropertyName("osd_monitor")] public string OsdMonitor { get; set; } = "";
        [JsonPropertyName("media_monitor")] public string MediaMonitor { get; set; } = "";

        /// <summary>Bildschirmaufbau beim letzten Speichern der Positionen (für Auflösungswechsel).</summary>
        [JsonPropertyName("screen_layout")] public List<ScreenRef> ScreenLayout { get; set; } = new();

        /// <summary>Positionsgedächtnis je Bildschirmaufbau (siehe LayoutMemory), höchstens MaxLayoutMemory Einträge.</summary>
        [JsonPropertyName("layout_memory")] public Dictionary<string, LayoutMemory> LayoutMemory { get; set; } = new();
        public const int MaxLayoutMemory = 8;

        /// <summary>Gespeicherte Positionen ohne Kennung bekommen eine (beim Laden).</summary>
        public void EnsureSnapIds()
        {
            foreach (var sp in SnapPositions)
                if (string.IsNullOrEmpty(sp.Id)) sp.Id = Guid.NewGuid().ToString("N")[..8];
        }

        /// <summary>
        /// Ein aktiver Snap-Punkt mit eigener OSD- UND Flyout-Position setzt das Anhängen ("Zusammen")
        /// aus, damit beide genau dort stehen. Endet bei Zurücksetzen oder Änderung von Anordnung/Ecke.
        /// </summary>
        [JsonPropertyName("snap_independent")] public bool SnapIndependent { get; set; } = false;

        /// <summary>Album-Cover als weichgezeichneter Hintergrund des Media-Flyouts (wie im Original-ModernFlyouts als Option).</summary>
        [JsonPropertyName("media_art_background")] public bool MediaArtBackground { get; set; } = false;

        /// <summary>Media-Flyout überhaupt anzeigen (aus = erscheint nie, Quellenwechsel per Taste funktioniert trotzdem).</summary>
        [JsonPropertyName("media_enabled")] public bool MediaEnabled { get; set; } = true;

        /// <summary>Wie lange das Media-Flyout sichtbar bleibt (ms), gerechnet ab der letzten Aktualisierung/Bedienung.</summary>
        [JsonPropertyName("media_duration_ms")] public int MediaDurationMs { get; set; } = 6000;

        /// <summary>
        /// Daueranzeige: Solange eines dieser Programme eine Media-Session hat (Name wie in der Quellen-Leiste, z. B. "Spotify"),
        /// bleibt das Flyout stehen, statt nach media_duration_ms auszublenden.
        /// </summary>
        [JsonPropertyName("media_keep_apps")] public List<string> MediaKeepApps { get; set; } = new();

        /// <summary>Wann die Daueranzeige steht: "playing" = nur während das Programm abspielt, "open" = solange es geöffnet ist (auch pausiert).</summary>
        [JsonPropertyName("media_keep_mode")] public string MediaKeepMode { get; set; } = "playing";

        /// <summary>Daueranzeige an eigener Stelle statt an der normalen Flyout-Position: Platz wie media_corner_preset ("custom" = media_keep_x/y), Bildschirm wie media_monitor.</summary>
        [JsonPropertyName("media_keep_own_position")] public bool MediaKeepOwnPosition { get; set; } = false;
        [JsonPropertyName("media_keep_preset")] public string MediaKeepPreset { get; set; } = "bottom_right";
        [JsonPropertyName("media_keep_monitor")] public string MediaKeepMonitor { get; set; } = "";
        [JsonPropertyName("media_keep_x")] public int? MediaKeepX { get; set; }
        [JsonPropertyName("media_keep_y")] public int? MediaKeepY { get; set; }

        /// <summary>±10-Sekunden-Knöpfe im gewählten Design (Teil des Aufbaus).</summary>
        [JsonIgnore] public bool MediaSkipButtons { get => Layout().Shows(MediaLayout.Skip); set => Layout().Set(MediaLayout.Skip, value); }

        /// <summary>Globale Hotkeys für 10 Sekunden vor / zurück (leer = deaktiviert), z.B. "ctrl+alt+right".</summary>
        [JsonPropertyName("media_skip_forward_hotkey")] public string MediaSkipForwardHotkey { get; set; } = "";
        [JsonPropertyName("media_skip_back_hotkey")] public string MediaSkipBackHotkey { get; set; } = "";

        /// <summary>Eigene Hotkeys für Lauter / Leiser / Stumm (leer = keiner), wirken wie die Lautstärke-Tasten des Drehknopfs.</summary>
        [JsonPropertyName("volume_up_hotkey")] public string VolumeUpHotkey { get; set; } = "";
        [JsonPropertyName("volume_down_hotkey")] public string VolumeDownHotkey { get; set; } = "";
        [JsonPropertyName("volume_mute_hotkey")] public string VolumeMuteHotkey { get; set; } = "";

        /// <summary>Eigene Hotkeys: beliebige Taste, Muster (mehrmals drücken, halten) und Aktion (Input.HotkeyActions).</summary>
        [JsonPropertyName("custom_hotkeys")] public List<CustomHotkey> CustomHotkeys { get; set; } = new();

        /// <summary>Rückmeldung, wenn ein eigener Hotkey auslöst (gilt für alle; ein Hotkey kann eine eigene wählen).</summary>
        [JsonPropertyName("hotkey_feedback")] public HotkeyFeedback HotkeyFeedback { get; set; } = new();

        /// <summary>Fortschrittsleiste im gewählten Design (Teil des Aufbaus).</summary>
        [JsonIgnore] public bool MediaShowProgress { get => Layout().Shows(MediaLayout.Progress); set => Layout().Set(MediaLayout.Progress, value); }

        /// <summary>"…"-Knopf im gewählten Design (Teil des Aufbaus).</summary>
        [JsonIgnore] public bool MediaShowMore { get => Layout().Shows(MediaLayout.More); set => Layout().Set(MediaLayout.More, value); }

        /// <summary>„Design anpassen“: Vorschau als echtes Flyout mit dem, was gerade läuft, statt mit dem Beispiel.</summary>
        [JsonPropertyName("media_preview_live")] public bool MediaPreviewLive { get; set; } = false;
        [JsonPropertyName("osd_preview_live")] public bool OsdPreviewLive { get; set; } = false;          // „Design anpassen“: OSD-Vorschau folgt dem echten Knopf
        [JsonPropertyName("design_preview_screen")] public bool DesignPreviewScreen { get; set; } = false; // „Design anpassen“: Entwurf echt auf dem Bildschirm

        /// <summary>Quellen-Leiste im gewählten Design (Teil des Aufbaus).</summary>
        [JsonIgnore] public bool MediaShowSources { get => Layout().Shows(MediaLayout.Sources); set => Layout().Set(MediaLayout.Sources, value); }

        /// <summary>Pause-Zeichen neben spielenden Quellen im gewählten Design (Teil des Aufbaus).</summary>
        [JsonIgnore] public bool MediaShowSourcePause { get => Layout().Shows(MediaLayout.SourcePause); set => Layout().Set(MediaLayout.SourcePause, value); }

        /// <summary>Medien-Wiedergabe-/Pause-Taste lange gedrückt halten wechselt die Medienquelle (statt nur Play/Pause).</summary>
        [JsonPropertyName("media_switch_enabled")] public bool MediaSwitchEnabled { get; set; } = false;
        [JsonPropertyName("media_switch_hold_ms")] public int MediaSwitchHoldMs { get; set; } = 600;

        // ── OSD-Farben ───────────────────────────────────────────────
        [JsonPropertyName("color_bg")] public string ColorBg { get; set; } = "#0d0d1c";
        [JsonPropertyName("color_vol_border")] public string ColorVolBorder { get; set; } = "#252540";
        [JsonPropertyName("color_vol_text")] public string ColorVolText { get; set; } = "#aaaadd";
        [JsonPropertyName("color_vol_pct")] public string ColorVolPct { get; set; } = "#ffffff";
        [JsonPropertyName("color_vol_icon")] public string ColorVolIcon { get; set; } = "#aaaadd";
        [JsonPropertyName("color_bar_bg")] public string ColorBarBg { get; set; } = "#1a1a30";
        [JsonPropertyName("color_bar_hi")] public string ColorBarHi { get; set; } = "#4ade80";
        [JsonPropertyName("color_bar_mid")] public string ColorBarMid { get; set; } = "#facc15";
        [JsonPropertyName("color_bar_lo")] public string ColorBarLo { get; set; } = "#f87171";
        [JsonPropertyName("color_prof_border")] public string ColorProfBorder { get; set; } = "#a855f7";
        [JsonPropertyName("color_prof_text")] public string ColorProfText { get; set; } = "#a855f7";
        [JsonPropertyName("color_snap_border")] public string ColorSnapBorder { get; set; } = "#facc15";
        [JsonPropertyName("color_snap_text")] public string ColorSnapText { get; set; } = "#facc15";

        // "Zusammen" wirkt nur beim modernen OSD-Design; sonst verhalten sich beide wie "Getrennt".
        // (Methoden statt Properties, damit sie nicht in die config.json serialisiert werden.)
        private bool CombinedModern() =>
            OsdLayout == "combined" && !SnapIndependent && (OsdDesign == "modern" || OsdDesign == "windows" || OsdDesign == "win11"
                || global::KnobFlyout.Osd.Designs.Get(OsdDesign) != null);

        /// <summary>Media-Flyout hängt am Lautstärke-Stapel (über oder unter ihm).</summary>
        public bool MediaFollowsOsd() => CombinedModern() && CombinedAnchor != "media";

        /// <summary>Lautstärke-Stapel hängt am Media-Flyout (über oder unter ihm).</summary>
        public bool OsdFollowsMedia() => CombinedModern() && CombinedAnchor == "media";

        /// <summary>Aufbau des Flyouts für dieses Design (null = das gewählte).</summary>
        public MediaLayout Layout(string? design = null)
        {
            string key = design ?? MediaDesign;
            return key == MediaDesign && ActiveMediaDesign is { } own ? own.Layout : PresetLayout(key);
        }

        private SavedMediaDesign? ActiveMediaDesign => MediaSavedActive.Length > 0 ? MediaSavedDesigns.Find(s => s.Name == MediaSavedActive && s.Design == MediaDesign) : null;

        private MediaLayout PresetLayout(string key)
        {
            if (!MediaLayouts.TryGetValue(key, out var layout)) MediaLayouts[key] = layout = new MediaLayout();
            return layout;
        }

        /// <summary>Aufbau des gewählten Designs ersetzen (Vorlage): beim eigenen Design dessen, sonst den der Voreinstellung.</summary>
        public void SetLayout(MediaLayout layout)
        {
            if (ActiveMediaDesign is { } own) own.Layout = layout;
            else MediaLayouts[MediaDesign] = layout;
        }

        /// <summary>
        /// Voreinstellung wählen: kein eigenes Design mehr aktiv; „Eigenes“ beginnt mit den Standardfarben (seine Farben stehen in den eigenen Designs).
        /// Cover als Hintergrund gehört zu „Design anpassen“ und damit zu den eigenen Designs: die Voreinstellung zeigt es wie im Standard.
        /// </summary>
        public void SelectMediaPreset(string design)
        {
            MediaDesign = design;
            MediaSavedActive = "";
            var d = new AppConfig();
            MediaArtBackground = d.MediaArtBackground;
            MediaArtBlur = d.MediaArtBlur;
            MediaArtDim = d.MediaArtDim;
            if (design == "custom") ResetCustomColors();
        }

        private void ResetCustomColors()
        {
            var d = new AppConfig();
            MediaCustomBg = d.MediaCustomBg;
            MediaCustomFg = d.MediaCustomFg;
            MediaCustomSub = d.MediaCustomSub;
            MediaCustomAccent = d.MediaCustomAccent;
            MediaCustomButtonBg = d.MediaCustomButtonBg;
            MediaCustomTrack = d.MediaCustomTrack;
        }

        /// <summary>Einmalig: Anpassungen, die frühere Versionen in der Voreinstellung speicherten, werden zu eigenen Designs. Das Aussehen bleibt gleich.</summary>
        private void SplitOwnDesigns(IEnumerable<string> designs)
        {
            if (MediaDesignsSplit) return;
            MediaDesignsSplit = true;
            var d = new AppConfig();
            bool customColors = MediaCustomBg != d.MediaCustomBg || MediaCustomFg != d.MediaCustomFg || MediaCustomSub != d.MediaCustomSub
                || MediaCustomAccent != d.MediaCustomAccent || MediaCustomButtonBg != d.MediaCustomButtonBg || MediaCustomTrack != d.MediaCustomTrack;
            foreach (var key in designs)
            {
                var layout = PresetLayout(key);
                bool flats = key == "custom" && customColors;
                if (layout.OnlyContent && !flats) continue;
                if (key == MediaDesign && ActiveMediaDesign is { } active)
                    active.Layout = layout.Clone(); // zuletzt galt, was hier stand
                else
                {
                    string shown = key switch
                    {
                        "modernflyouts" => "ModernFlyouts",
                        "win11" => "Windows 11",
                        "custom" => Loc.T("Eigenes", "Custom"),
                        _ => global::KnobFlyout.Osd.Designs.Get(key)?.Name ?? key,
                    };
                    string name = shown + Loc.T(" (bisher)", " (before)");
                    if (!MediaSavedDesigns.Any(s => s.Name == name)) MediaSavedDesigns.Add(SavedMediaDesign.From(this, name, key, layout));
                    if (key == MediaDesign && ActiveMediaDesign == null) MediaSavedActive = name;
                }
                MediaLayouts[key] = layout.ContentOnly();
                if (key == "custom" && !(MediaDesign == "custom" && ActiveMediaDesign != null)) ResetCustomColors();
            }
        }

        /// <summary>Beim Laden: je Design ein Aufbau; Werte aus älteren Versionen übernehmen.</summary>
        public void EnsureLayouts()
        {
            var designs = new[] { "modernflyouts", "win11", "custom" }.Concat(global::KnobFlyout.Osd.Designs.All.Select(d => d.Key)).ToList();
            foreach (var key in designs) PresetLayout(key);

            var custom = PresetLayout("custom");
            if (OldCustomOrder != null && !OldCustomOrder.SequenceEqual(new[] { "app", "info", "progress", "sources", "controls" })) custom.Order = OldCustomOrder;
            if (OldCustomShowApp == false) custom.Set(MediaLayout.App, false);
            if (OldCustomShowTimes == false) custom.Set(MediaLayout.Times, false);
            if (OldCustomShowTitle == false) custom.Set(MediaLayout.Title, false);
            if (OldCustomShowArtist == false) custom.Set(MediaLayout.Artist, false);
            if (OldCustomShowSources == false) custom.Set(MediaLayout.Sources, false);
            if (OldCustomShowPrev == false) custom.Set(MediaLayout.Prev, false);
            if (OldCustomShowPlay == false) custom.Set(MediaLayout.Play, false);
            if (OldCustomShowNext == false) custom.Set(MediaLayout.Next, false);
            if (OldCustomCover != null && OldCustomCover != "right") custom.Cover = OldCustomCover;
            if (OldCustomCoverSize is { } coverSize && coverSize != 64) custom.CoverSize = coverSize;
            if (OldCustomButtons == "flat") custom.Buttons = "flat";
            if (OldCustomButtonsAlign != null && OldCustomButtonsAlign != "center") custom.ButtonsAlign = OldCustomButtonsAlign;
            if (OldCustomButtonSize is { } buttonSize && buttonSize != 100) custom.ButtonSize = buttonSize;
            if (OldCustomMorePos == "top") custom.MorePos = "top";
            if (OldCustomTitleSize is { } titleSize && titleSize != 14) custom.TitleSize = titleSize;
            foreach (var key in designs)
            {
                var layout = PresetLayout(key);
                if (OldShowProgress == false) layout.Set(MediaLayout.Progress, false);
                if (OldSkipButtons == false) layout.Set(MediaLayout.Skip, false);
                if (OldShowMore == false) layout.Set(MediaLayout.More, false);
            }
            OldCustomOrder = null;
            OldCustomShowApp = OldCustomShowTimes = OldCustomShowTitle = OldCustomShowArtist = OldCustomShowSources = OldCustomShowPrev = OldCustomShowPlay = OldCustomShowNext = null;
            OldCustomCover = OldCustomButtons = OldCustomButtonsAlign = OldCustomMorePos = null;
            OldCustomCoverSize = OldCustomButtonSize = OldCustomTitleSize = null;
            OldShowProgress = OldSkipButtons = OldShowMore = null;
            SplitOwnDesigns(designs);
            if (!MediaMoreKeepAdded)
            {
                MediaMoreKeepAdded = true;
                if (!MediaMoreItems.Contains("keep")) MediaMoreItems.Add("keep");
            }
            if (!MediaMoreBridgeAdded)
            {
                MediaMoreBridgeAdded = true;
                if (!MediaMoreItems.Contains("bridge")) MediaMoreItems.Add("bridge");
            }
            if (!MediaMoreSkipPlayingAdded)
            {
                MediaMoreSkipPlayingAdded = true;
                if (!MediaMoreItems.Contains("skip_playing")) MediaMoreItems.Add("skip_playing");
            }
            if (!MediaMoreSettingsAdded)
            {
                MediaMoreSettingsAdded = true;
                foreach (var key in MoreMenuSettingKeys)
                    if (!MediaMoreItems.Contains(key)) MediaMoreItems.Add(key);
            }
        }
    }

    /// <summary>Ein Eintrag in cfg.profile_list (siehe ProfileDefinitions).</summary>
    /// <summary>
    /// Eigener Hotkey: Taste oder Kombination (auch eine Modifier-Taste allein, Medien- und Lautstärke-Tasten), wie oft sie
    /// hintereinander gedrückt wird (höchstens GapMs Abstand), ob beim letzten Druck gehalten wird (HoldMs), ob sie dabei normal
    /// weiterwirkt (Pass, sonst fängt KnobFlyout sie ab) und welche Aktion auslöst.
    /// </summary>
    public sealed class CustomHotkey
    {
        public const int MaxPresses = 5;
        [JsonPropertyName("enabled")] public bool Enabled { get; set; } = true;
        [JsonPropertyName("key")] public string Key { get; set; } = "";
        [JsonPropertyName("presses")] public int Presses { get; set; } = 1;
        [JsonPropertyName("hold")] public bool Hold { get; set; }
        [JsonPropertyName("hold_ms")] public int HoldMs { get; set; } = 600;
        [JsonPropertyName("gap_ms")] public int GapMs { get; set; } = 400;
        [JsonPropertyName("pass")] public bool Pass { get; set; } = true;
        [JsonPropertyName("action")] public string Action { get; set; } = "flyout_toggle";
        /// <summary>Rückmeldung: "global" = wie unter „Feedback beim Auslösen“ eingestellt, "own" = OwnFeedback, "off" = keine.</summary>
        [JsonPropertyName("feedback")] public string Feedback { get; set; } = "global";
        [JsonPropertyName("own_feedback")] public HotkeyFeedback? OwnFeedback { get; set; }

        /// <summary>Welche Rückmeldung dieser Hotkey gibt (null = keine).</summary>
        public HotkeyFeedback? FeedbackFor(AppConfig cfg) => Feedback switch
        {
            "off" => null,
            "own" => OwnFeedback ?? cfg.HotkeyFeedback,
            _ => cfg.HotkeyFeedback,
        };
    }

    /// <summary>
    /// Rückmeldung eines eigenen Hotkeys: Leuchtrand, der um das Media-Flyout und/oder eine kurze OSD-Karte läuft (wie bei
    /// Gemini), in wählbaren Farben, und/oder ein Ton (Datei aus Windows\Media oder eigene Datei).
    /// </summary>
    public sealed class HotkeyFeedback
    {
        /// <summary>Wo der Rand läuft: "flyout" | "osd" | "both" | "none".</summary>
        [JsonPropertyName("where")] public string Where { get; set; } = "flyout";
        /// <summary>Farben: "gemini" | "purple" | "rgb" | "cover" (Cover- bzw. Design-Farbe) | "custom" (Color).</summary>
        [JsonPropertyName("colors")] public string Colors { get; set; } = "gemini";
        [JsonPropertyName("color")] public string Color { get; set; } = "#A855F7";
        [JsonPropertyName("duration_ms")] public int DurationMs { get; set; } = 1400;
        /// <summary>Ton: "" = keiner, Dateiname aus Windows\Media (z. B. „Windows Ding.wav“) oder voller Pfad einer eigenen Datei.</summary>
        [JsonPropertyName("sound")] public string Sound { get; set; } = "";

        // Schaltet die Aktion etwas aus (Anheften, Dauerhaft anzeigen, Flyout, Zufall, Wiederholen): so erkennt man „Aus“.
        /// <summary>Bei „Aus“ läuft der Streifen andersherum.</summary>
        [JsonPropertyName("off_reverse")] public bool OffReverse { get; set; } = true;
        /// <summary>Farben bei „Aus“: "same" = wie bei An, sonst wie Colors plus "red" | "gray"; "custom" = OffColor.</summary>
        [JsonPropertyName("off_colors")] public string OffColors { get; set; } = "same";
        [JsonPropertyName("off_color")] public string OffColor { get; set; } = "#EF4444";
        /// <summary>Ton bei „Aus“: null = wie bei An, "" = keiner, sonst wie Sound.</summary>
        [JsonPropertyName("off_sound")] public string? OffSound { get; set; }

        /// <summary>Ton für An bzw. Aus.</summary>
        public string SoundFor(bool off) => off && OffSound != null ? OffSound : Sound;

        public HotkeyFeedback Clone() => (HotkeyFeedback)MemberwiseClone();
    }

    public sealed class ProfileEntry
    {
        [JsonPropertyName("key")] public string Key { get; set; } = "";
        /// <summary>Leer = Standardname (bei den 4 Standard-Profilen in der eingestellten Sprache).</summary>
        [JsonPropertyName("name")] public string Name { get; set; } = "";
        /// <summary>Windows-Symbol (Segoe Fluent Icons) als Logo.</summary>
        [JsonPropertyName("glyph")] public string Glyph { get; set; } = "";
        /// <summary>Emoji der unveränderten Standard-Profile (Design „Eigenes“); leer, sobald das Logo geändert wurde.</summary>
        [JsonPropertyName("emoji")] public string Emoji { get; set; } = "";
        /// <summary>Eigenes Logo als Base64-PNG (64×64); hat Vorrang vor glyph.</summary>
        [JsonPropertyName("image")] public string Image { get; set; } = "";
        [JsonPropertyName("color")] public string Color { get; set; } = "#3b82f6";
        /// <summary>Zuweisen-Taste: weist im Neue-App-Popup die angezeigte App diesem Profil zu (leer = keine), z. B. "ctrl+alt+1".</summary>
        [JsonPropertyName("assign_hotkey")] public string AssignHotkey { get; set; } = "";
        /// <summary>
        /// Was das Profil regelt: "" = seine Apps; "knobflyout" = die Windows-Lautstärke über KnobFlyout (KnobFlyout-OSD);
        /// "windows" = die Lautstärke-Tasten gehen an Windows durch (Windows regelt und zeigt sein OSD).
        /// </summary>
        [JsonPropertyName("system_volume")] public string SystemVolume { get; set; } = "";
    }
}
