using System.Drawing;
using System.Windows.Controls;
using Hardcodet.Wpf.TaskbarNotification;
using KnobFlyout.Config;
using Microsoft.Win32;

namespace KnobFlyout.Tray
{
    /// <summary>Ersetzt start_tray()/_make_icon() (pystray + PIL) aus knob_service.py.</summary>
    public class TrayIconManager : IDisposable
    {
        private readonly TaskbarIcon _icon;
        private readonly ContextMenu _menu;
        private readonly MenuItem _host;
        private bool _lightTaskbar;

        public event Action? SettingsRequested;
        public event Action? ExitRequested;
        /// <summary>Ein Schalter im Tray-Menü hat die Config geändert (App übernimmt sie wie nach dem Speichern).</summary>
        public event Action? ConfigChanged;

        public TrayIconManager()
        {
            _lightTaskbar = ThemeHelper.TaskbarIsLight();
            _icon = new TaskbarIcon
            {
                ToolTipText = "KnobFlyout",
                Icon = CreateIcon(_lightTaskbar),
            };
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

            // Menü im Stil des „…“-Menüs: ContextMenu nur als Hülle (Maus und Esc wie gewohnt), Inhalt bei jedem Öffnen frisch nach Design.
            _menu = new ContextMenu
            {
                HasDropShadow = false, Background = System.Windows.Media.Brushes.Transparent, BorderThickness = new System.Windows.Thickness(0), Padding = new System.Windows.Thickness(0),
                Template = Template("ContextMenu", "<ItemsPresenter/>"),
            };
            _host = new MenuItem { Template = Template("MenuItem", "<ContentPresenter ContentSource=\"Header\"/>"), StaysOpenOnClick = true };
            _menu.Items.Add(_host);
            _icon.ContextMenu = _menu;
            _icon.PreviewTrayContextMenuOpen += (_, _) => _host.Header = BuildMenu();
            _menu.Closed += (_, _) => _current?.CloseSub(); // Untermenü „Einzelne Hotkeys“ mit schließen
            _icon.TrayLeftMouseUp += (_, _) => SettingsRequested?.Invoke();
        }

        private static ControlTemplate Template(string type, string content) => (ControlTemplate)System.Windows.Markup.XamlReader.Parse(
            $"<ControlTemplate xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" TargetType=\"{type}\">{content}</ControlTemplate>");

        private Osd.FlyoutMenu? _current;

        /// <summary>Schalter aus dem Tray-Menü sofort speichern und der App melden.</summary>
        private void Change(Action<AppConfig> set)
        {
            ConfigManager.Update(set);
            ConfigChanged?.Invoke();
        }

        /// <summary>
        /// Tray-Menü: Einstellungen · Hotkeys aktiv (alle) und „Einzelne Hotkeys ›“ als Untermenü · gewählte Schalter · Beenden.
        /// Welche Einträge dastehen, wählt man in den Einstellungen (tray_items). Schalter lassen das Menü offen.
        /// </summary>
        private System.Windows.UIElement BuildMenu()
        {
            var cfg = ConfigManager.Load();
            var items = cfg.TrayItemsOrDefault();
            var menu = _current = new Osd.FlyoutMenu(Osd.MediaOsd.MenuLookFor(cfg), () => _menu.IsOpen = false);
            menu.Row(Loc.T("Einstellungen", "Settings"), "\uE713", false, true, () => SettingsRequested?.Invoke());

            // Hotkeys: Hauptschalter und einzelne im Untermenü
            var groups = Input.HotkeyGroups.All().Where(g => items.Contains(Input.HotkeyGroups.TrayKey(g.Key))).ToList();
            if (items.Contains(Input.HotkeyGroups.TrayHotkeys) || groups.Count > 0) menu.Group();
            if (items.Contains(Input.HotkeyGroups.TrayHotkeys))
                menu.ToggleRow(Loc.T("Hotkeys aktiv", "Hotkeys on"), "\uE765", () => ConfigManager.Load().HotkeysEnabled,
                    () => Change(c => c.HotkeysEnabled = !c.HotkeysEnabled));
            if (groups.Count > 0)
                menu.SubmenuRow(Loc.T("Einzelne Hotkeys", "Single hotkeys"), "\uE8FD",
                    () => { var off = ConfigManager.Load().HotkeysOff; return Loc.T($"{groups.Count(g => !off.Contains(g.Key))} von {groups.Count}", $"{groups.Count(g => !off.Contains(g.Key))} of {groups.Count}"); },
                    sub =>
                    {
                        foreach (var (key, glyph, label) in groups)
                            sub.ToggleRow(label, glyph, () => !ConfigManager.Load().HotkeysOff.Contains(key), () => Change(c =>
                            {
                                if (!c.HotkeysOff.Remove(key)) c.HotkeysOff.Add(key);
                            }));
                    });

            // weitere Schalter
            var switches = new List<Action>();
            if (items.Contains(Input.HotkeyGroups.TrayMode))
                switches.Add(() => menu.ValueRow(Loc.T("Modus", "Mode"), "\uE945", () => ConfigManager.Load().LiteMode ? "Lite" : Loc.T("Voll", "Full"),
                    () => Change(c => c.LiteMode = !c.LiteMode)));
            void Toggle(string key, string label, string glyph, Func<AppConfig, bool> get, Action<AppConfig> flip)
            {
                if (items.Contains(key)) switches.Add(() => menu.ToggleRow(label, glyph, () => get(ConfigManager.Load()), () => Change(flip)));
            }
            Toggle(Input.HotkeyGroups.TrayMouse, Loc.T("Maus-Modus", "Mouse mode"), "\uE962", c => c.MouseMode, c => c.MouseMode = !c.MouseMode);
            Toggle(Input.HotkeyGroups.TrayTarget, Loc.T("Nur eine App steuern", "Control only one app"), "\uE73A", c => c.TargetApp, c => c.TargetApp = !c.TargetApp);
            Toggle(Input.HotkeyGroups.TrayAuto, Loc.T("Automatisch wechseln", "Switch automatically"), "\uE8B1", c => c.AutoProfile, c => c.AutoProfile = !c.AutoProfile);
            Toggle(Input.HotkeyGroups.TrayBridge, Loc.T("Browser-Erweiterung", "Browser extension"), "\uE774", c => c.YoutubeBridge, c => c.YoutubeBridge = !c.YoutubeBridge);
            Toggle(Input.HotkeyGroups.TrayOsd, Loc.T("OSD anzeigen", "Show OSD"), "\uE7F4", c => c.Osd, c => c.Osd = !c.Osd);
            if (switches.Count > 0)
            {
                menu.Group();
                foreach (var add in switches) add();
            }

            menu.Group();
            menu.Row(Loc.T("Beenden", "Exit"), "\uE7E8", false, true, () => ExitRequested?.Invoke());
            return menu.Build();
        }

        /// <summary>Knopf ohne Hintergrund (siehe AppIcon.RenderTray) in der echten Größe des Infobereichs.</summary>
        private static Icon CreateIcon(bool lightTaskbar) => AppIcon.CreateTrayIcon(AppIcon.TraySize, lightTaskbar);

        /// <summary>Taskleiste hell/dunkel umgestellt → Symbolfarbe anpassen.</summary>
        private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
        {
            if (e.Category != UserPreferenceCategory.General) return;
            _icon.Dispatcher.BeginInvoke(() =>
            {
                bool light = ThemeHelper.TaskbarIsLight();
                if (light == _lightTaskbar) return;
                _lightTaskbar = light;
                var old = _icon.Icon;
                _icon.Icon = CreateIcon(light);
                old?.Dispose();
            });
        }

        public void Dispose()
        {
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
            _icon.Dispose();
        }
    }
}
