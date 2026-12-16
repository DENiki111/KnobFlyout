using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace KnobFlyout.Input
{
    /// <summary>
    /// Maus-Modus: Mausrad über dem Fenster einer App mit Ton regelt deren Lautstärke statt zu scrollen. Läuft nur, solange
    /// eingeschaltet (Hotkey bzw. Tray): dann hängt ein Low-Level-Maus-Hook (WH_MOUSE_LL) im UI-Thread. Das Fenster unter
    /// dem Mauszeiger bestimmt Windows (WindowFromPoint → Hauptfenster → Prozess); ob die App Ton hat, entscheidet der
    /// Aufrufer (HasAudio, über den Prozessnamen, weil Browser ihren Ton aus Unterprozessen ausgeben). Ohne Ton geht das
    /// Rad normal weiter.
    /// </summary>
    public sealed class MouseWheelVolume : IDisposable
    {
        /// <summary>Hat diese App (Prozessname wie „spotify.exe“) eine Audio-Session? Muss schnell sein (Hook-Aufruf).</summary>
        public Func<string, bool>? HasAudio { get; set; }

        /// <summary>Rad über einer App mit Ton: (Prozessname, Klicks: + lauter / − leiser). Läuft über den Dispatcher.</summary>
        public event Action<string, int>? Wheel;

        public bool IsOn => _hook != IntPtr.Zero;

        private IntPtr _hook;
        private readonly LowLevelMouseProc _proc;
        private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
        private readonly Dictionary<uint, (string Name, long At)> _names = new(); // Prozess-ID → Name (kurz gemerkt)

        public MouseWheelVolume() => _proc = HookCallback;

        /// <summary>Ein- bzw. ausschalten (Hook anlegen bzw. entfernen).</summary>
        public void Set(bool on)
        {
            if (on == IsOn) return;
            if (on)
            {
                using var module = Process.GetCurrentProcess().MainModule;
                _hook = SetWindowsHookEx(WH_MOUSE_LL, _proc, GetModuleHandle(module?.ModuleName), 0);
                if (_hook == IntPtr.Zero) Logger.Error($"Maus-Modus: Hook nicht angelegt ({Marshal.GetLastWin32Error()})");
            }
            else
            {
                UnhookWindowsHookEx(_hook);
                _hook = IntPtr.Zero;
            }
        }

        private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (nCode >= 0 && wParam.ToInt32() == WM_MOUSEWHEEL)
                {
                    var data = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                    string? name = AppAt(data.pt);
                    if (name != null && HasAudio?.Invoke(name) == true)
                    {
                        short delta = (short)(data.mouseData >> 16);
                        int notches = delta / 120;
                        if (notches == 0) notches = delta > 0 ? 1 : -1; // feine Räder (Touchpad)
                        _dispatcher.BeginInvoke(new Action(() => Wheel?.Invoke(name, notches)));
                        return (IntPtr)1; // nicht scrollen
                    }
                }
            }
            catch
            {
                // im Zweifel normal scrollen
            }
            return CallNextHookEx(_hook, nCode, wParam, lParam);
        }

        /// <summary>Prozessname der App, deren Fenster unter dem Punkt liegt (Hauptfenster), z. B. „firefox.exe“.</summary>
        private string? AppAt(POINT pt)
        {
            IntPtr hwnd = WindowFromPoint(pt);
            if (hwnd == IntPtr.Zero) return null;
            IntPtr root = GetAncestor(hwnd, GA_ROOT);
            if (root != IntPtr.Zero) hwnd = root;
            GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0 || pid == (uint)Environment.ProcessId) return null;
            long now = Environment.TickCount64;
            if (_names.TryGetValue(pid, out var known) && now - known.At < 10_000) return known.Name;
            string name;
            try
            {
                using var p = Process.GetProcessById((int)pid);
                name = p.ProcessName.ToLowerInvariant() + ".exe";
            }
            catch { return null; }
            if (_names.Count > 64) _names.Clear();
            _names[pid] = (name, now);
            return name;
        }

        public void Dispose() => Set(false);

        // ── Win32 ─────────────────────────────────────────────────────────────
        private const int WH_MOUSE_LL = 14;
        private const int WM_MOUSEWHEEL = 0x020A;
        private const uint GA_ROOT = 2;

        private delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X, Y; }

        [StructLayout(LayoutKind.Sequential)]
        private struct MSLLHOOKSTRUCT
        {
            public POINT pt;
            public uint mouseData, flags, time;
            public IntPtr dwExtraInfo;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);
        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandle(string? lpModuleName);
        [DllImport("user32.dll")]
        private static extern IntPtr WindowFromPoint(POINT pt);
        [DllImport("user32.dll")]
        private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    }
}
