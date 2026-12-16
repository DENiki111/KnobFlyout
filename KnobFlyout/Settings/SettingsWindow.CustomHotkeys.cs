using System.IO;
using System.Windows;
using System.Windows.Controls;
using KnobFlyout.Audio;
using KnobFlyout.Config;
using KnobFlyout.Input;
using KnobFlyout.Osd;
using static KnobFlyout.Loc;
using static KnobFlyout.Settings.UiHelpers;

namespace KnobFlyout.Settings
{
    /// <summary>
    /// „Eigene Hotkeys“ (Seite Hotkeys): beliebige Taste, wie oft drücken, beim letzten Mal halten, Abstand und Haltedauer,
    /// ob die Taste weiter normal wirkt, und die Aktion (Input.HotkeyActions). Gilt wie alles andere mit „Speichern“.
    /// </summary>
    public sealed partial class SettingsWindow
    {
        private StackPanel? _customHotkeyHost;
        private readonly HashSet<CustomHotkey> _customHotkeyOpen = new(); // aufgeklappte Karten (bleiben beim Neuaufbau offen)

        private void AddCustomHotkeys(StackPanel page)
        {
            page.Children.Add(SectionTitle(T("Eigene Hotkeys", "Custom hotkeys")));
            // Rückmeldung beim Auslösen: gilt für alle Hotkeys, die nichts Eigenes gewählt haben
            Border? card = null;
            var editor = FeedbackEditor(_cfg.HotkeyFeedback, () =>
            {
                if (card != null && CardHead(card).Description is { } d) d.Text = FeedbackSummary(_cfg.HotkeyFeedback);
            });
            card = ExpanderCard("\uE82F", T("Feedback beim Auslösen", "Feedback when triggered"), FeedbackSummary(_cfg.HotkeyFeedback), editor); // Lightbulb
            page.Children.Add(card);
            _customHotkeyHost = new StackPanel();
            page.Children.Add(_customHotkeyHost);
            RenderCustomHotkeys();
        }

        private void RenderCustomHotkeys()
        {
            if (_customHotkeyHost is not { } host) return;
            host.Children.Clear();
            foreach (var h in _cfg.CustomHotkeys.ToList()) host.Children.Add(CustomHotkeyCard(h));

            var add = Btn(T("+ Hotkey hinzufügen", "+ Add hotkey"));
            add.HorizontalAlignment = HorizontalAlignment.Left;
            add.Margin = new Thickness(0, 4, 0, 0);
            add.Click += (_, _) =>
            {
                var h = new CustomHotkey();
                _cfg.CustomHotkeys.Add(h);
                _customHotkeyOpen.Add(h);
                RenderCustomHotkeys();
            };
            host.Children.Add(add);
        }

        private Border CustomHotkeyCard(CustomHotkey h)
        {
            var body = new StackPanel();
            Action refresh = () => { };

            body.Children.Add(OptionRow(T("Taste", "Key"),
                HotkeyCapture(h.Key, v => { h.Key = v; refresh(); }, allowClear: false, emptyText: T("Taste wählen", "Choose a key"),
                    format: HotkeyText, width: 200, anyKey: true)));
            // Hinweis, wenn die Taste schon ein anderer KnobFlyout-Hotkey ist (z. B. Pos1 = Profil-Hotkey)
            var conflict = new TextBlock { Foreground = SubFg, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) };
            body.Children.Add(conflict);

            int actionIndex = Math.Max(0, Array.FindIndex(HotkeyActions.All, a => a.Key == h.Action));
            var actions = Combo(300, actionIndex, HotkeyActions.All.Select(a => T(a.De, a.En)).ToArray());
            actions.SelectionChanged += (_, _) =>
            {
                if (actions.SelectedIndex < 0) return;
                h.Action = HotkeyActions.All[actions.SelectedIndex].Key;
                refresh();
            };
            body.Children.Add(OptionRow(T("Aktion", "Action"), actions));

            body.Children.Add(OptionRow(T("Wie oft drücken", "Presses"),
                Segments(Enumerable.Range(1, CustomHotkey.MaxPresses).Select(n => (n.ToString(), $"{n}×")).ToArray(),
                    Math.Clamp(h.Presses, 1, CustomHotkey.MaxPresses).ToString(), v => { h.Presses = int.Parse(v); refresh(); })));
            var gapRow = OptionRow(T("Höchstens so lange zwischen den Drücken", "At most this long between presses"),
                SliderControl(150, 1500, Math.Clamp(h.GapMs, 150, 1500), "0' ms'", v => h.GapMs = (int)v, tick: 25));
            body.Children.Add(gapRow);

            body.Children.Add(OptionRow(T("Beim letzten Druck halten", "Hold on the last press"), Toggle(h.Hold, v => { h.Hold = v; refresh(); })));
            var holdRow = OptionRow(T("Haltedauer", "Hold time"),
                SliderControl(200, 3000, Math.Clamp(h.HoldMs, 200, 3000), "0' ms'", v => h.HoldMs = (int)v, tick: 50));
            body.Children.Add(holdRow);

            body.Children.Add(OptionRow(T("Taste wirkt weiter normal", "Key keeps working as usual"), Toggle(h.Pass, v => { h.Pass = v; refresh(); })));

            // Rückmeldung: wie unter „Feedback beim Auslösen“, eigene (erst bei Wahl angelegt) oder keine
            var ownHost = new Border { Margin = new Thickness(16, 2, 0, 4) };
            void ShowOwn()
            {
                ownHost.Visibility = h.Feedback == "own" ? Visibility.Visible : Visibility.Collapsed;
                if (h.Feedback == "own" && ownHost.Child == null)
                    ownHost.Child = FeedbackEditor(h.OwnFeedback ??= _cfg.HotkeyFeedback.Clone(), () => refresh());
            }
            body.Children.Add(OptionRow(T("Feedback", "Feedback"),
                Segments(new[] { ("global", T("Wie eingestellt", "As set")), ("own", T("Eigenes", "Own")), ("off", T("Aus", "Off")) },
                    h.Feedback is "own" or "off" ? h.Feedback : "global", v => { h.Feedback = v; ShowOwn(); refresh(); })));
            body.Children.Add(ownHost);
            ShowOwn();

            var remove = Btn(T("Entfernen", "Remove"));
            remove.HorizontalAlignment = HorizontalAlignment.Left;
            remove.Margin = new Thickness(0, 8, 0, 0);
            remove.Click += (_, _) =>
            {
                _cfg.CustomHotkeys.Remove(h);
                _customHotkeyOpen.Remove(h);
                RenderCustomHotkeys();
            };
            body.Children.Add(remove);

            var item = HotkeyActions.Find(h.Action) ?? HotkeyActions.All[0];
            var card = ExpanderCard(item.Glyph, T(item.De, item.En), HotkeySummary(h), body, expanded: _customHotkeyOpen.Contains(h),
                headerControl: Toggle(h.Enabled, v => h.Enabled = v),
                onExpandedChanged: open => { if (open) _customHotkeyOpen.Add(h); else _customHotkeyOpen.Remove(h); });
            var (icon, title, desc) = CardHead(card);
            refresh = () =>
            {
                var it = HotkeyActions.Find(h.Action) ?? HotkeyActions.All[0];
                if (icon != null) icon.Text = it.Glyph;
                if (title != null) title.Text = T(it.De, it.En);
                if (desc != null) desc.Text = HotkeySummary(h);
                gapRow.Visibility = h.Presses > 1 ? Visibility.Visible : Visibility.Collapsed;
                holdRow.Visibility = h.Hold ? Visibility.Visible : Visibility.Collapsed;
                string? other = HotkeyConflict(h.Key);
                conflict.Text = other == null ? "" : h.Pass
                    ? T($"{HotkeyText(h.Key)} ist auch {other}: Weil die Taste weiter normal wirkt, löst jeder Druck das zusätzlich aus.",
                        $"{HotkeyText(h.Key)} is also {other}: since the key keeps working as usual, every press triggers that too.")
                    : T($"{HotkeyText(h.Key)} ist auch {other}: Abgefangen wirkt sie dafür nicht mehr.",
                        $"{HotkeyText(h.Key)} is also {other}: captured, it no longer does that.");
                conflict.Visibility = other == null ? Visibility.Collapsed : Visibility.Visible;
            };
            refresh();
            return card;
        }

        /// <summary>Kurzbeschreibung im Kartenkopf, z. B. „Strg · 4× drücken“ oder „Knopf drücken · 2× drücken, beim letzten Mal halten“.</summary>
        internal static string HotkeySummary(CustomHotkey h)
        {
            string key = string.IsNullOrWhiteSpace(h.Key) ? T("Keine Taste gewählt", "No key chosen") : HotkeyText(h.Key);
            int n = Math.Clamp(h.Presses, 1, CustomHotkey.MaxPresses);
            string how = !h.Hold ? T($"{n}× drücken", $"press {n}×")
                : n == 1 ? T("halten", "hold")
                : T($"{n}× drücken, beim letzten Mal halten", $"press {n}×, hold the last");
            if (!h.Pass) how += T(" · Taste abgefangen", " · key captured");
            if (h.Feedback == "off") how += T(" · ohne Feedback", " · no feedback");
            else if (h.Feedback == "own") how += T(" · eigenes Feedback", " · own feedback");
            return $"{key} · {how}";
        }

        /// <summary>
        /// Einstellungen einer Rückmeldung: Leuchtrand (Flyout/OSD/beides/aus), Farben (Gemini, Lila, RGB, Cover-Farbe, eigene),
        /// Dauer, Ton (Windows-Töne, eigene Datei) und „Testen“. changed läuft nach jeder Änderung.
        /// </summary>
        private StackPanel FeedbackEditor(HotkeyFeedback fb, Action changed)
        {
            var panel = new StackPanel();
            FrameworkElement colorsRow = null!, customRow = null!, durationRow = null!, reverseRow = null!, offColorsRow = null!, offCustomRow = null!;
            void Update()
            {
                bool ring = fb.Where != "none";
                colorsRow.Visibility = durationRow.Visibility = reverseRow.Visibility = offColorsRow.Visibility = ring ? Visibility.Visible : Visibility.Collapsed;
                customRow.Visibility = ring && fb.Colors == "custom" ? Visibility.Visible : Visibility.Collapsed;
                offCustomRow.Visibility = ring && fb.OffColors == "custom" ? Visibility.Visible : Visibility.Collapsed;
                changed();
            }
            Button Listen(Func<string?> sound)
            {
                var listen = Btn("\uE768", 36); // Play
                listen.FontFamily = IconFont;
                listen.ToolTip = T("Anhören", "Listen");
                listen.Click += (_, _) => FeedbackSound.Play(sound());
                return listen;
            }

            panel.Children.Add(OptionRow(T("Leuchtrand", "Glowing edge"),
                Segments(new[] { ("flyout", "Flyout"), ("osd", "OSD"), ("both", T("Beides", "Both")), ("none", T("Aus", "Off")) },
                    fb.Where is "osd" or "both" or "none" ? fb.Where : "flyout", v => { fb.Where = v; Update(); })));
            panel.Children.Add(colorsRow = OptionRow(T("Farben", "Colors"),
                Segments(new[] { ("gemini", "Gemini"), ("purple", T("Lila", "Purple")), ("rgb", "RGB"), ("cover", T("Cover-Farbe", "Cover color")), ("custom", T("Eigene", "Custom")) },
                    fb.Colors is "purple" or "rgb" or "cover" or "custom" ? fb.Colors : "gemini", v => { fb.Colors = v; Update(); })));
            panel.Children.Add(customRow = MediaDesignEditor.ColorRow(T("Eigene Farbe", "Custom color"), fb.Color, "#A855F7", v => { fb.Color = v; changed(); }, hexField: true));
            panel.Children.Add(durationRow = OptionRow(T("Dauer", "Duration"),
                SliderControl(600, 3000, Math.Clamp(fb.DurationMs, 600, 3000), "0' ms'", v => fb.DurationMs = (int)v, tick: 100)));

            panel.Children.Add(OptionRow(T("Ton", "Sound"), Inline(SoundCombo(() => fb.Sound, v => fb.Sound = v ?? "", changed, sameOption: false), Listen(() => fb.Sound))));

            // Schaltet die Aktion etwas aus (Anheften, Dauerhaft anzeigen, Flyout, Zufall, Wiederholen): daran erkennt man „Aus“
            panel.Children.Add(new TextBlock { Text = T("Bei „Aus“", "When “off”"), Foreground = Fg, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 0) });
            panel.Children.Add(new TextBlock
            {
                Text = T("Wenn der Hotkey etwas ausschaltet, z. B. Anheften oder Zufall", "When the hotkey turns something off, e.g. pin or shuffle"),
                Foreground = SubFg, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4),
            });
            panel.Children.Add(reverseRow = OptionRow(T("Andersherum laufen", "Run the other way"), Toggle(fb.OffReverse, v => { fb.OffReverse = v; changed(); })));
            (string Key, string Label)[] offKeys =
            {
                ("same", T("Wie bei An", "Same as on")), ("red", T("Rot", "Red")), ("gray", T("Grau", "Gray")), ("gemini", "Gemini"),
                ("purple", T("Lila", "Purple")), ("rgb", "RGB"), ("cover", T("Cover-Farbe", "Cover color")), ("custom", T("Eigene", "Custom")),
            };
            var offColors = Combo(200, Math.Max(0, Array.FindIndex(offKeys, k => k.Key == fb.OffColors)), offKeys.Select(k => k.Label).ToArray());
            offColors.SelectionChanged += (_, _) =>
            {
                if (offColors.SelectedIndex < 0) return;
                fb.OffColors = offKeys[offColors.SelectedIndex].Key;
                Update();
            };
            panel.Children.Add(offColorsRow = OptionRow(T("Farben", "Colors"), offColors));
            panel.Children.Add(offCustomRow = MediaDesignEditor.ColorRow(T("Eigene Farbe", "Custom color"), fb.OffColor, "#EF4444", v => { fb.OffColor = v; changed(); }, hexField: true));
            panel.Children.Add(OptionRow(T("Ton", "Sound"),
                Inline(SoundCombo(() => fb.OffSound, v => fb.OffSound = v, changed, sameOption: true), Listen(() => fb.SoundFor(true)))));

            var testOn = Btn(T("Testen: An", "Test: on"));
            testOn.Click += (_, _) => RunFeedbackTest(fb, off: false);
            var testOff = Btn(T("Testen: Aus", "Test: off"));
            testOff.Click += (_, _) => RunFeedbackTest(fb, off: true);
            var tests = Inline(testOn, testOff);
            tests.HorizontalAlignment = HorizontalAlignment.Left;
            tests.Margin = new Thickness(0, 10, 0, 0);
            panel.Children.Add(tests);
            Update();
            return panel;
        }

        /// <summary>
        /// Auswahl des Tons: (sameOption: „Wie bei An“ = null), kein Ton, die Töne aus Windows\Media, eine eigene Datei (öffnet die
        /// Dateiauswahl). get/set lesen und schreiben den gespeicherten Wert.
        /// </summary>
        private ComboBox SoundCombo(Func<string?> get, Action<string?> set, Action changed, bool sameOption)
        {
            const string Pick = "\u0001pick", Same = "\u0001same";
            var combo = new ComboBox { Width = 240 };
            var keys = new List<string>();
            bool filling = false;
            void Fill()
            {
                filling = true;
                combo.Items.Clear();
                keys.Clear();
                void Add(string key, string label) { keys.Add(key); combo.Items.Add(label); }
                string? value = get();
                if (sameOption) Add(Same, T("Wie bei An", "Same as on"));
                Add("", T("Kein Ton", "No sound"));
                foreach (var name in FeedbackSound.WindowsSounds()) Add(name, FeedbackSound.NameOf(name));
                if (value != null && Path.IsPathRooted(value)) Add(value, FeedbackSound.NameOf(value) + T(" (eigene Datei)", " (own file)"));
                Add(Pick, T("Eigene Datei …", "Own file …"));
                int index = value == null && sameOption ? 0 : keys.FindIndex(k => string.Equals(k, value ?? "", StringComparison.OrdinalIgnoreCase));
                combo.SelectedIndex = index >= 0 ? index : 0;
                filling = false;
            }
            Fill();
            combo.SelectionChanged += (_, _) =>
            {
                if (filling || combo.SelectedIndex < 0) return;
                string key = keys[combo.SelectedIndex];
                if (key == Pick)
                {
                    var dialog = new Microsoft.Win32.OpenFileDialog
                    {
                        Title = T("Ton auswählen", "Choose a sound"),
                        Filter = T("Tondateien", "Sound files") + " (*.wav;*.mp3;*.wma;*.m4a)|*.wav;*.mp3;*.wma;*.m4a",
                    };
                    if (dialog.ShowDialog(this) == true) set(dialog.FileName);
                    Fill(); // gewählte Datei steht jetzt in der Liste (oder die alte Wahl bleibt)
                }
                else set(key == Same ? null : key);
                if (get() is { } chosen) FeedbackSound.Play(chosen); // gleich hören, was gewählt ist
                changed();
            };
            return combo;
        }

        /// <summary>Welcher andere KnobFlyout-Hotkey dieselbe Taste (mit denselben Modifiern) hat, z. B. „der Profil-Hotkey“; null = keiner.</summary>
        private string? HotkeyConflict(string key)
        {
            var (mods, main) = HotkeyParser.ParseAny(key);
            if (main == 0) return null;
            main = HotkeyParser.Normalize(main);
            bool Same(string? other)
            {
                if (string.IsNullOrWhiteSpace(other)) return false;
                var (m2, k2) = HotkeyParser.ParseAny(other);
                return k2 != 0 && HotkeyParser.Normalize(k2) == main && m2.SetEquals(mods);
            }
            if (Same(_cfg.ProfileHotkey)) return T("dein Profil-Hotkey", "your profile hotkey");
            if (_cfg.MediaSkipHotkeysEnabled && Same(_cfg.MediaSkipForwardHotkey)) return T("dein Hotkey „Skip vor“", "your “Skip forward” hotkey");
            if (_cfg.MediaSkipHotkeysEnabled && Same(_cfg.MediaSkipBackHotkey)) return T("dein Hotkey „Skip zurück“", "your “Skip back” hotkey");
            if (Same(_cfg.VolumeUpHotkey)) return T("dein Hotkey „Lauter“", "your “Volume up” hotkey");
            if (Same(_cfg.VolumeDownHotkey)) return T("dein Hotkey „Leiser“", "your “Volume down” hotkey");
            if (Same(_cfg.VolumeMuteHotkey)) return T("dein Hotkey „Stumm“", "your “Mute” hotkey");
            if (Same(_cfg.TargetAppHotkey)) return T("dein Hotkey „Nächste App wählen“", "your “Choose next app” hotkey");
            if (_cfg.MediaNextEnabled && Same(_cfg.MediaNextKey)) return T("die Taste der Geste „Nächster Titel“", "the key of the “Next track” gesture");
            if (_cfg.MediaSwitchEnabled && Same(_cfg.MediaSwitchKey)) return T("die Taste der Geste „Quelle wechseln“", "the key of the “Switch source” gesture");
            return null;
        }

        /// <summary>Kurzbeschreibung im Kopf von „Feedback beim Auslösen“, z. B. „Rand am Flyout · Gemini · kein Ton“.</summary>
        private static string FeedbackSummary(HotkeyFeedback fb)
        {
            string where = fb.Where switch
            {
                "osd" => T("Rand am OSD", "Edge on the OSD"),
                "both" => T("Rand an Flyout und OSD", "Edge on flyout and OSD"),
                "none" => T("Kein Rand", "No edge"),
                _ => T("Rand am Flyout", "Edge on the flyout"),
            };
            string colors = fb.Where == "none" ? "" : " · " + fb.Colors switch
            {
                "purple" => T("Lila", "Purple"),
                "rgb" => "RGB",
                "cover" => T("Cover-Farbe", "Cover color"),
                "custom" => T("eigene Farbe", "custom color"),
                _ => "Gemini",
            };
            string sound = string.IsNullOrWhiteSpace(fb.Sound) ? T("kein Ton", "no sound") : T("Ton: ", "Sound: ") + FeedbackSound.NameOf(fb.Sound);
            return $"{where}{colors} · {sound}";
        }

        /// <summary>„Testen“: Ton und Leuchtrand (off = wie bei „Aus“) an einem Test-Flyout bzw. einer Test-Karte an ihrer echten Stelle.</summary>
        private void RunFeedbackTest(HotkeyFeedback fb, bool off = false)
        {
            try
            {
                FeedbackSound.Play(fb.SoundFor(off));
                foreach (var old in _testWindows)
                    try { old.Close(); } catch { }
                _testWindows.Clear();
                if (fb.Where == "none") return;
                int ms = Math.Clamp(fb.DurationMs, 600, 3000) + 900;
                var media = MediaOsd.CreateTest(_cfg);
                var (osd, flyout) = Placement.Layout(_cfg, media.MeasureHeight(), null, null);
                if (fb.Where is "osd" or "both")
                {
                    var card = OsdCard.ShowTest(_cfg, osd.TopLeft, ms);
                    _testWindows.Add(card);
                    card.PlayGlow(fb, media.GlowSeed(), off);
                }
                if (fb.Where is "flyout" or "both")
                {
                    media.ShowTestAt(flyout.TopLeft, ms);
                    _testWindows.Add(media);
                    media.PlayGlow(fb, off);
                }
                else media.Close();
            }
            catch (Exception ex)
            {
                Logger.Error($"Feedback testen: {ex.Message}");
            }
        }

        /// <summary>Gespeicherte Taste lesbar: „ctrl+shift+f13“ → „Strg + Umschalt + F13“, „volumemute“ → „Knopf drücken“.</summary>
        internal static string HotkeyText(string combo) => string.Join(" + ", combo.Split('+').Select(part => part.Trim().ToLowerInvariant() switch
        {
            "ctrl" => T("Strg", "Ctrl"),
            "shift" => T("Umschalt", "Shift"),
            "alt" => "Alt",
            "win" => "Win",
            "volumemute" => T("Knopf drücken", "Knob press"),
            "volumeup" => T("Knopf rechts", "Knob right"),
            "volumedown" => T("Knopf links", "Knob left"),
            "mediaplaypause" => "Play/Pause",
            "medianexttrack" => T("Weiter-Taste", "Next key"),
            "mediaprevioustrack" => T("Zurück-Taste", "Previous key"),
            "mediastop" => T("Stopp-Taste", "Stop key"),
            "space" => T("Leertaste", "Space"),
            "home" => T("Pos1", "Home"),
            "end" => T("Ende", "End"),
            "pageup" => T("Bild ↑", "Page Up"),
            "pagedown" => T("Bild ↓", "Page Down"),
            "insert" => T("Einfg", "Insert"),
            "delete" => T("Entf", "Delete"),
            "backspace" => T("Rücktaste", "Backspace"),
            "enter" => "Enter",
            "esc" => "Esc",
            "tab" => "Tab",
            "left" => "←",
            "right" => "→",
            "up" => "↑",
            "down" => "↓",
            var p when p.Length == 1 => p.ToUpperInvariant(),
            var p when p.StartsWith('f') && int.TryParse(p[1..], out _) => p.ToUpperInvariant(),
            var p => p.Length > 0 ? char.ToUpperInvariant(p[0]) + p[1..] : p,
        }));
    }
}
