// TarkovClock - shows Escape from Tarkov in-game time next to the Windows taskbar clock.
// Time calculation ported from https://github.com/adamburgess/tarkov-time/blob/master/src/time.ts
// Written for C# 5 so it compiles with the csc.exe built into .NET Framework 4 (no SDK needed).
using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace TarkovClock
{
    static class TarkovTime
    {
        // 1 real-world second = 7 seconds in Tarkov
        const long Ratio = 7;
        const long Hour = 60L * 60 * 1000;
        const long Day = 24 * Hour;

        // left = the "left" time (as on tarkov-time.adam.id.au), right is +12h
        public static TimeSpan Get(DateTime utcNow, bool left)
        {
            long unixMs = (long)(utcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
            long offset = 3 * Hour + (left ? 0 : 12 * Hour);   // +3h = MSK
            long ms = (offset + (unixMs % Day) * Ratio) % Day;  // same as (offset + t*7) % day, without overflow
            return TimeSpan.FromMilliseconds(ms);
        }

        public static string Format(TimeSpan t, bool seconds)
        {
            return seconds
                ? string.Format("{0:00}:{1:00}:{2:00}", t.Hours, t.Minutes, t.Seconds)
                : string.Format("{0:00}:{1:00}", t.Hours, t.Minutes);
        }
    }

    static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string cls, string title);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hwnd, out RECT r);
        [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern IntPtr SetParent(IntPtr child, IntPtr parent);
        [DllImport("user32.dll")] public static extern IntPtr GetParent(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr hwnd, int index, int value);
        [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr hwnd, int x, int y, int w, int h, bool repaint);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
        [DllImport("gdi32.dll")] public static extern uint GetPixel(IntPtr dc, int x, int y);
        [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr h);

        public const int GWL_STYLE = -16, GWL_EXSTYLE = -20;
        public const int WS_CHILD = 0x40000000, WS_POPUP = unchecked((int)0x80000000), WS_CLIPSIBLINGS = 0x04000000;
        public static readonly IntPtr HWND_TOP = IntPtr.Zero;
        public const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40;

        public static Color ScreenPixel(int x, int y)
        {
            IntPtr dc = GetDC(IntPtr.Zero);
            try
            {
                uint c = GetPixel(dc, x, y);
                if (c == 0xFFFFFFFF) return Color.Empty;
                return Color.FromArgb((int)(c & 0xFF), (int)((c >> 8) & 0xFF), (int)((c >> 16) & 0xFF));
            }
            finally { ReleaseDC(IntPtr.Zero, dc); }
        }
    }

    class Settings
    {
        public bool Seconds = false;
        public bool Visible = false; // box embedded in the taskbar
        public bool Icons = true;    // time drawn in the tray icons
        public bool Symbol = true;   // sun/moon symbol in the icon next to the time
        public bool OneLine = false; // icon shows 11:08 on one line instead of hours/minutes on two lines
        public int OffsetX = 0; // manual nudge left(-)/right(+) in pixels, if needed

        static string FilePath
        {
            get
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TarkovClock");
                Directory.CreateDirectory(dir);
                return Path.Combine(dir, "settings.txt");
            }
        }

        public static Settings Load()
        {
            Settings s = new Settings();
            try
            {
                foreach (string line in File.ReadAllLines(FilePath))
                {
                    string[] kv = line.Split('=');
                    if (kv.Length != 2) continue;
                    string k = kv[0].Trim(), v = kv[1].Trim();
                    if (k == "Seconds") s.Seconds = v == "1";
                    else if (k == "Widget") s.Visible = v == "1";
                    else if (k == "Icons") s.Icons = v == "1";
                    else if (k == "OneLine") s.OneLine = v == "1";
                    else if (k == "Symbol") s.Symbol = v == "1";
                    else if (k == "OffsetX") s.OffsetX = int.Parse(v);
                }
            }
            catch { }
            return s;
        }

        public void Save()
        {
            try
            {
                File.WriteAllLines(FilePath, new string[] {
                    "Seconds=" + (Seconds ? "1" : "0"),
                    "Widget=" + (Visible ? "1" : "0"),
                    "Icons=" + (Icons ? "1" : "0"),
                    "OneLine=" + (OneLine ? "1" : "0"),
                    "Symbol=" + (Symbol ? "1" : "0"),
                    "OffsetX=" + OffsetX });
            }
            catch { }
        }
    }

    // Window embedded directly in the Windows taskbar (child of Shell_TrayWnd), left of the tray and clock.
    class ClockForm : Form
    {
        readonly Settings settings;
        readonly Timer timer = new Timer();
        readonly NotifyIcon tray = new NotifyIcon();   // ☀ (or the logo when time icons are off)
        readonly NotifyIcon tray2 = new NotifyIcon();  // ☾
        Icon logo; IntPtr hIcon1 = IntPtr.Zero, hIcon2 = IntPtr.Zero; string iconKey = "";
        ToolStripMenuItem miIcons, miOneLine, miSymbol;
        readonly ContextMenuStrip menu = new ContextMenuStrip();
        Font font;
        ToolStripMenuItem miShow, miSeconds, miAutostart;
        Color fg, bg;
        string line1 = "", line2 = "";
        IntPtr taskbar = IntPtr.Zero;
        Rectangle lastBounds = Rectangle.Empty;
        int tickCount;

        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string AppName = "TarkovClock";

        public ClockForm()
        {
            settings = Settings.Load();

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            DoubleBuffered = true;
            Text = "Tarkov Clock";
            fg = Color.White; bg = Color.FromArgb(28, 28, 28);

            BuildMenu();
            ContextMenuStrip = menu;

            logo = MakeIcon();
            tray.Text = "Tarkov Clock";
            tray.ContextMenuStrip = menu;
            tray.Icon = logo;
            tray2.Text = "Tarkov Clock";
            tray2.ContextMenuStrip = menu;
            tray2.Icon = logo;
            UpdateText();
            UpdateIcons();
            tray.Visible = true;
            tray2.Visible = settings.Icons;

            UpdateText();

            timer.Interval = 250;
            timer.Tick += delegate { Tick(); };
            timer.Start();
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x80;        // WS_EX_TOOLWINDOW
                cp.ExStyle |= 0x08000000;  // WS_EX_NOACTIVATE
                return cp;
            }
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override void SetVisibleCore(bool value)
        {
            if (!IsHandleCreated) CreateHandle();
            base.SetVisibleCore(value && settings.Visible);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Attach();
        }

        // Embed the window into the taskbar
        void Attach()
        {
            taskbar = Native.FindWindow("Shell_TrayWnd", null);
            if (taskbar == IntPtr.Zero) return;
            int style = Native.GetWindowLong(Handle, Native.GWL_STYLE);
            style = (style & ~Native.WS_POPUP) | Native.WS_CHILD | Native.WS_CLIPSIBLINGS;
            Native.SetWindowLong(Handle, Native.GWL_STYLE, style);
            Native.SetParent(Handle, taskbar);
            lastBounds = Rectangle.Empty;
            Reposition();
        }

        // Compute position: left of TrayNotifyWnd (icons + clock), full taskbar height
        void Reposition()
        {
            if (taskbar == IntPtr.Zero) return;
            Native.RECT tr;
            if (!Native.GetWindowRect(taskbar, out tr)) return;
            int barW = tr.Right - tr.Left, barH = tr.Bottom - tr.Top;
            if (barW <= 0 || barH <= 0) return;

            int fontPx = Math.Max(11, Math.Min(barH / 3, 20));
            if (font == null || Math.Abs(font.Height - fontPx) > 1)
            {
                if (font != null) font.Dispose();
                font = new Font("Segoe UI", fontPx, FontStyle.Regular, GraphicsUnit.Pixel);
            }
            string widest = "☀ " + (settings.Seconds ? "88:88:88" : "88:88");
            Size ts = TextRenderer.MeasureText(widest, font, Size.Empty, TextFormatFlags.NoPadding);
            int w = ts.Width + ts.Height; // some side padding

            int trayLeft = tr.Right - (int)(barH * 5.5); // rough guess if the tray is not found
            IntPtr notify = Native.FindWindowEx(taskbar, IntPtr.Zero, "TrayNotifyWnd", null);
            Native.RECT nr;
            if (notify != IntPtr.Zero && Native.GetWindowRect(notify, out nr) && nr.Right > nr.Left && (nr.Right - nr.Left) < barW / 2)
                trayLeft = nr.Left;

            int x = trayLeft - tr.Left - w - 2 + settings.OffsetX;
            Rectangle b = new Rectangle(x, 0, w, barH);
            if (b != lastBounds)
            {
                lastBounds = b;
                Native.MoveWindow(Handle, b.X, b.Y, b.Width, b.Height, true);
                SampleBackground();
            }
        }

        // Sample the taskbar colour just left of us so we blend in
        void SampleBackground()
        {
            Native.RECT tr;
            if (taskbar == IntPtr.Zero || !Native.GetWindowRect(taskbar, out tr)) return;
            int sx = tr.Left + lastBounds.Left - 6;
            int sy = tr.Top + Math.Max(3, (tr.Bottom - tr.Top) / 8);
            Color c = Native.ScreenPixel(sx, sy);
            if (c.IsEmpty) return;
            bg = c;
            BackColor = c;
            int lum = (c.R * 299 + c.G * 587 + c.B * 114) / 1000;
            fg = lum > 140 ? Color.FromArgb(20, 20, 20) : Color.FromArgb(240, 240, 240);
            Invalidate();
        }

        void BuildMenu()
        {
            miIcons = new ToolStripMenuItem("Show time in tray icons", null, delegate
            {
                settings.Icons = !settings.Icons; miIcons.Checked = settings.Icons; settings.Save();
                iconKey = ""; UpdateIcons(); tray2.Visible = settings.Icons;
            });
            miIcons.Checked = settings.Icons;
            miOneLine = new ToolStripMenuItem("Single-line icon (11:08)", null, delegate
            {
                settings.OneLine = !settings.OneLine; miOneLine.Checked = settings.OneLine; settings.Save();
                iconKey = ""; UpdateIcons();
            });
            miOneLine.Checked = settings.OneLine;
            miSymbol = new ToolStripMenuItem("Show sun/moon in icon", null, delegate
            {
                settings.Symbol = !settings.Symbol; miSymbol.Checked = settings.Symbol; settings.Save();
                iconKey = ""; UpdateIcons();
            });
            miSymbol.Checked = settings.Symbol;
            miShow = new ToolStripMenuItem("Show time box in taskbar", null, delegate { ToggleVisible(); });
            miShow.Checked = settings.Visible;
            miSeconds = new ToolStripMenuItem("Show seconds", null, delegate
            {
                settings.Seconds = !settings.Seconds; miSeconds.Checked = settings.Seconds;
                settings.Save(); UpdateText(); lastBounds = Rectangle.Empty; Reposition(); Invalidate();
            });
            miSeconds.Checked = settings.Seconds;
            miAutostart = new ToolStripMenuItem("Start with Windows", null, delegate { SetAutostart(!IsAutostart()); });
            miAutostart.Checked = IsAutostart();

            menu.Items.Add(miIcons);
            menu.Items.Add(miOneLine);
            menu.Items.Add(miSymbol);
            menu.Items.Add(miShow);
            menu.Items.Add(miSeconds);
            menu.Items.Add(miAutostart);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("Exit", null, delegate { Close(); }));
        }

        void ToggleVisible()
        {
            settings.Visible = !settings.Visible;
            miShow.Checked = settings.Visible;
            settings.Save();
            Visible = settings.Visible;
        }

        bool IsAutostart()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey))
                    return k != null && k.GetValue(AppName) != null;
            }
            catch { return false; }
        }

        void SetAutostart(bool on)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (on) k.SetValue(AppName, "\"" + Application.ExecutablePath + "\"");
                    else k.DeleteValue(AppName, false);
                }
            }
            catch { }
            miAutostart.Checked = IsAutostart();
        }

        void UpdateText()
        {
            DateTime now = DateTime.UtcNow;
            line1 = "☀ " + TarkovTime.Format(TarkovTime.Get(now, true), settings.Seconds);
            line2 = "☾ " + TarkovTime.Format(TarkovTime.Get(now, false), settings.Seconds);
        }

        void Tick()
        {
            UpdateText();
            UpdateIcons();

            // explorer restarted -> new taskbar, re-attach
            if (taskbar == IntPtr.Zero || !Native.IsWindow(taskbar) || Native.GetParent(Handle) != taskbar)
                Attach();

            Reposition();
            if (++tickCount % 20 == 0) SampleBackground(); // every ~5s (theme, transparency)
            if (Visible)
                Native.SetWindowPos(Handle, Native.HWND_TOP, 0, 0, 0, 0,
                    Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(bg);
            if (font == null) return;
            Rectangle r = ClientRectangle;
            int lh = font.Height;
            int top = Math.Max(0, (r.Height - lh * 2) / 2);
            TextFormatFlags f = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;
            TextRenderer.DrawText(e.Graphics, line1, font, new Rectangle(0, top, r.Width, lh), fg, bg, f);
            TextRenderer.DrawText(e.Graphics, line2, font, new Rectangle(0, top + lh, r.Width, lh), fg, bg, f);
        }

        // ---- time drawn inside the tray icon with a pixel font (crisp at 16x16) ----
        static readonly string[] Font5x7 = {
            "01110100011001110101110011000101110", "00100011000010000100001000010001110",
            "01110100010000100010001000100011111", "11111000100010000010000011000101110",
            "00010001100101010010111110001000010", "11111100001111000001000011000101110",
            "00110010001000011110100011000101110", "11111000010001000100010000100001000",
            "01110100011000101110100011000101110", "01110100011000101111000010001001100" };
        static readonly string[] Font3x5 = {
            "111101101101111", "010110010010111", "111001111100111", "111001111001111", "101101111001001",
            "111100111001111", "111100111101111", "111001010010010", "111101111101111", "111101111001111" };

        static void Glyph(Bitmap b, string bits, int w, int h, int x0, int y0, int k, Color c)
        {
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    if (bits[y * w + x] == '1')
                        for (int dy = 0; dy < k; dy++)
                            for (int dx = 0; dx < k; dx++)
                            {
                                int px = x0 + x * k + dx, py = y0 + y * k + dy;
                                if (px >= 0 && py >= 0 && px < b.Width && py < b.Height) b.SetPixel(px, py, c);
                            }
        }

        static bool LightTaskbar()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    if (k == null) return false;
                    object v = k.GetValue("SystemUsesLightTheme");
                    return v is int && (int)v == 1;
                }
            }
            catch { return false; }
        }

        static readonly string Sun7 = "0001000" + "0100010" + "0011100" + "1011101" + "0011100" + "0100010" + "0001000";
        static readonly string Moon7 = "0011100" + "0110000" + "1100000" + "1100000" + "1100000" + "0110000" + "0011100";
        static readonly string Sun5 = "10101" + "01110" + "11111" + "01110" + "10101";
        static readonly string Moon5 = "01110" + "11000" + "11000" + "11000" + "01110";

        IntPtr DrawTimeIcon(TimeSpan t, Color c, bool sun)
        {
            int size = Math.Max(16, SystemInformation.SmallIconSize.Width);
            int k = Math.Max(1, size / 16);
            using (Bitmap b = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(b)) g.Clear(Color.Transparent);
                string hh = t.Hours.ToString("00"), mm = t.Minutes.ToString("00");
                if (settings.Symbol && settings.OneLine)
                {
                    // 7x7 symbol on top, 11:08 (3x5) below
                    int y = (size - 13 * k) / 2;
                    Glyph(b, sun ? Sun7 : Moon7, 7, 7, (size - 7 * k) / 2, y, k, c);
                    int x = (size - 15 * k) / 2; y += 8 * k;
                    Glyph(b, Font3x5[hh[0] - '0'], 3, 5, x, y, k, c); x += 4 * k;
                    Glyph(b, Font3x5[hh[1] - '0'], 3, 5, x, y, k, c); x += 3 * k;
                    Glyph(b, "01010", 1, 5, x, y, k, c); x += 1 * k;
                    Glyph(b, Font3x5[mm[0] - '0'], 3, 5, x, y, k, c); x += 4 * k;
                    Glyph(b, Font3x5[mm[1] - '0'], 3, 5, x, y, k, c);
                }
                else if (settings.Symbol)
                {
                    // 5x5 symbol on the left, hours on top and minutes below (3x5) on the right
                    int x = (size - 13 * k) / 2, y = (size - 11 * k) / 2;
                    Glyph(b, sun ? Sun5 : Moon5, 5, 5, x, (size - 5 * k) / 2, k, c);
                    x += 6 * k;
                    Glyph(b, Font3x5[hh[0] - '0'], 3, 5, x, y, k, c);
                    Glyph(b, Font3x5[hh[1] - '0'], 3, 5, x + 4 * k, y, k, c);
                    Glyph(b, Font3x5[mm[0] - '0'], 3, 5, x, y + 6 * k, k, c);
                    Glyph(b, Font3x5[mm[1] - '0'], 3, 5, x + 4 * k, y + 6 * k, k, c);
                }
                else if (settings.OneLine)
                {
                    // 11:08 -> 3x5 digits: 3+1+3 +1 +1(:) +1 + 3+1+3 = 17 -> no gaps around ':' = 15
                    int w = 15 * k, x = (size - w) / 2, y = (size - 5 * k) / 2;
                    Glyph(b, Font3x5[hh[0] - '0'], 3, 5, x, y, k, c); x += 4 * k;
                    Glyph(b, Font3x5[hh[1] - '0'], 3, 5, x, y, k, c); x += 3 * k;
                    Glyph(b, "01010", 1, 5, x, y, k, c); x += 1 * k;
                    Glyph(b, Font3x5[mm[0] - '0'], 3, 5, x, y, k, c); x += 4 * k;
                    Glyph(b, Font3x5[mm[1] - '0'], 3, 5, x, y, k, c);
                }
                else
                {
                    // hours on top, minutes below: 5x7 digits, 7+1+7 = 15 px tall
                    int w = 11 * k, x = (size - w) / 2, y = (size - 15 * k) / 2;
                    Glyph(b, Font5x7[hh[0] - '0'], 5, 7, x, y, k, c);
                    Glyph(b, Font5x7[hh[1] - '0'], 5, 7, x + 6 * k, y, k, c);
                    Glyph(b, Font5x7[mm[0] - '0'], 5, 7, x, y + 8 * k, k, c);
                    Glyph(b, Font5x7[mm[1] - '0'], 5, 7, x + 6 * k, y + 8 * k, k, c);
                }
                return b.GetHicon();
            }
        }

        void UpdateIcons()
        {
            DateTime now = DateTime.UtcNow;
            TimeSpan a = TarkovTime.Get(now, true), b = TarkovTime.Get(now, false);
            tray.Text = "Tarkov ☀ " + TarkovTime.Format(a, false) + "   ☾ " + TarkovTime.Format(b, false);
            tray2.Text = tray.Text;
            if (!settings.Icons)
            {
                if (iconKey != "logo") { tray.Icon = logo; iconKey = "logo"; }
                return;
            }
            string key = a.Hours + ":" + a.Minutes + (settings.OneLine ? "L" : "") + (settings.Symbol ? "S" : "") + (LightTaskbar() ? "w" : "d");
            if (key == iconKey) return;
            iconKey = key;
            bool light = LightTaskbar();
            Color sun = light ? Color.FromArgb(150, 90, 0) : Color.FromArgb(255, 214, 110);
            Color moon = light ? Color.FromArgb(20, 70, 160) : Color.FromArgb(150, 200, 255);
            IntPtr h1 = DrawTimeIcon(a, sun, true), h2 = DrawTimeIcon(b, moon, false);
            tray.Icon = Icon.FromHandle(h1);
            tray2.Icon = Icon.FromHandle(h2);
            if (hIcon1 != IntPtr.Zero) Native.DestroyIcon(hIcon1);
            if (hIcon2 != IntPtr.Zero) Native.DestroyIcon(hIcon2);
            hIcon1 = h1; hIcon2 = h2;
        }

        static Icon MakeIcon()
        {
            using (Bitmap b = new Bitmap(32, 32))
            {
                using (Graphics g = Graphics.FromImage(b))
                {
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);
                    using (Brush br = new SolidBrush(Color.FromArgb(154, 136, 102)))
                        g.FillEllipse(br, 1, 1, 30, 30);
                    using (Pen p = new Pen(Color.FromArgb(24, 24, 24), 3))
                    {
                        g.DrawLine(p, 16, 16, 16, 6);
                        g.DrawLine(p, 16, 16, 24, 20);
                    }
                }
                IntPtr h = b.GetHicon();
                Icon ico = (Icon)Icon.FromHandle(h).Clone();
                Native.DestroyIcon(h);
                return ico;
            }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            timer.Stop();
            tray.Visible = false; tray2.Visible = false;
            tray.Dispose(); tray2.Dispose();
            if (hIcon1 != IntPtr.Zero) Native.DestroyIcon(hIcon1);
            if (hIcon2 != IntPtr.Zero) Native.DestroyIcon(hIcon2);
            base.OnFormClosed(e);
        }
    }

    static class Program
    {
        static void LogError(object ex)
        {
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TarkovClock");
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "error.txt"), DateTime.Now + "\r\n" + ex + "\r\n\r\n");
                MessageBox.Show("TarkovClock error:\n" + ex, "TarkovClock");
            }
            catch { }
        }

        [STAThread]
        static void Main()
        {
            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e) { LogError(e.ExceptionObject); };
            Application.ThreadException += delegate(object s, System.Threading.ThreadExceptionEventArgs e) { LogError(e.Exception); };
            bool created;
            using (System.Threading.Mutex m = new System.Threading.Mutex(true, "TarkovClock_SingleInstance", out created))
            {
                if (!created) return; // already running
                try { Native.SetProcessDPIAware(); } catch { }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new ClockForm());
            }
        }
    }
}
