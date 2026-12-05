// GradientFix - evens out a screen whose backlight is brighter at one end.
// It puts a click-through, always-on-top gradient over the chosen display that
// slightly darkens the brighter part so it matches the dimmer part.
// GradientFix.ps1 compiles and runs this file with PowerShell's Add-Type, using the
// .NET Framework that ships with Windows. No separate build step or .exe is needed.
// Released under the MIT License - see LICENSE.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace GradientFix
{
    public class Settings
    {
        public int Strength = 12;   // max darkening at the bright edge, percent (0-60)
        public int Start = 30;      // where the fade begins, percent from the dim edge (0-90)
        public int Curve = 100;     // fade shape, gamma x100 (30-300)
        public bool Reverse = false; // false: darken bottom (top is dimmer). true: darken top.
        public bool Enabled = true;
        public string Screen = "";
        public bool FirstRun = false;

        static string Dir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GradientFix"); }
        }
        static string FilePath { get { return Path.Combine(Dir, "settings.txt"); } }

        public void Clamp()
        {
            Strength = Math.Max(0, Math.Min(60, Strength));
            Start = Math.Max(0, Math.Min(90, Start));
            Curve = Math.Max(30, Math.Min(300, Curve));
        }

        public static Settings Load()
        {
            Settings s = new Settings();
            try
            {
                if (!File.Exists(FilePath)) { s.FirstRun = true; return s; }
                foreach (string line in File.ReadAllLines(FilePath))
                {
                    int i = line.IndexOf('=');
                    if (i < 0) continue;
                    string k = line.Substring(0, i).Trim();
                    string v = line.Substring(i + 1).Trim();
                    switch (k)
                    {
                        case "Strength": int.TryParse(v, out s.Strength); break;
                        case "Start": int.TryParse(v, out s.Start); break;
                        case "Curve": int.TryParse(v, out s.Curve); break;
                        case "Reverse": s.Reverse = v == "1"; break;
                        case "Enabled": s.Enabled = v != "0"; break;
                        case "Screen": s.Screen = v; break;
                    }
                }
            }
            catch { }
            s.Clamp();
            return s;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                File.WriteAllLines(FilePath, new string[] {
                    "Strength=" + Strength,
                    "Start=" + Start,
                    "Curve=" + Curve,
                    "Reverse=" + (Reverse ? "1" : "0"),
                    "Enabled=" + (Enabled ? "1" : "0"),
                    "Screen=" + Screen
                });
            }
            catch { }
        }
    }

    // Transparent, click-through, always-on-top window that shows the gradient.
    public class Overlay : Form
    {
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int x, y; public POINT(int x, int y) { this.x = x; this.y = y; } }
        [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; public SIZE(int cx, int cy) { this.cx = cx; this.cy = cy; } }
        [StructLayout(LayoutKind.Sequential, Pack = 1)] struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize,
            IntPtr hdcSrc, ref POINT pprSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hWnd);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hDC);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr hObject);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

        static readonly float[] Bayer = BuildBayer();
        static float[] BuildBayer()
        {
            int[] m = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };
            float[] r = new float[16];
            for (int i = 0; i < 16; i++) r[i] = (m[i] + 0.5f) / 16f;
            return r;
        }

        System.Windows.Forms.Timer topTimer;

        public Overlay()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            Text = "GradientFix overlay";
            topTimer = new System.Windows.Forms.Timer();
            topTimer.Interval = 1000;
            topTimer.Tick += delegate { KeepOnTop(); };
            topTimer.Start();
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                // LAYERED | TRANSPARENT (click-through) | TOOLWINDOW (no Alt+Tab) | NOACTIVATE | TOPMOST
                cp.ExStyle |= 0x80000 | 0x20 | 0x80 | 0x8000000 | 0x8;
                return cp;
            }
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x84) { m.Result = (IntPtr)(-1); return; } // WM_NCHITTEST -> HTTRANSPARENT
            base.WndProc(ref m);
        }

        public void KeepOnTop()
        {
            if (!Visible || !IsHandleCreated) return;
            // HWND_TOPMOST, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE
            SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x2 | 0x1 | 0x10);
        }

        public void Render(Rectangle bounds, Settings s)
        {
            if (!Visible) Show();
            int w = Math.Max(1, bounds.Width), h = Math.Max(1, bounds.Height);
            float strength = s.Strength / 100f, start = s.Start / 100f, gamma = s.Curve / 100f;

            using (Bitmap bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb))
            {
                BitmapData d = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                int[] row = new int[w];
                for (int y = 0; y < h; y++)
                {
                    float pos = (y + 0.5f) / h;
                    if (s.Reverse) pos = 1f - pos;
                    float t = (pos - start) / (1f - start);
                    if (t < 0f) t = 0f; else if (t > 1f) t = 1f;
                    float a255 = strength * (float)Math.Pow(t, gamma) * 255f;
                    int by = (y & 3) << 2;
                    for (int x = 0; x < w; x++)
                    {
                        int a = (int)(a255 + Bayer[by | (x & 3)]); // ordered dither avoids visible bands
                        if (a > 255) a = 255;
                        row[x] = a << 24; // black with alpha
                    }
                    Marshal.Copy(row, 0, IntPtr.Add(d.Scan0, y * d.Stride), w);
                }
                bmp.UnlockBits(d);
                Push(bmp, bounds);
            }
            KeepOnTop();
        }

        void Push(Bitmap bmp, Rectangle bounds)
        {
            IntPtr screenDc = GetDC(IntPtr.Zero);
            IntPtr memDc = CreateCompatibleDC(screenDc);
            IntPtr hBmp = bmp.GetHbitmap(Color.FromArgb(0));
            IntPtr old = SelectObject(memDc, hBmp);
            try
            {
                POINT dst = new POINT(bounds.Left, bounds.Top);
                SIZE size = new SIZE(bmp.Width, bmp.Height);
                POINT src = new POINT(0, 0);
                BLENDFUNCTION blend = new BLENDFUNCTION();
                blend.BlendOp = 0;              // AC_SRC_OVER
                blend.SourceConstantAlpha = 255;
                blend.AlphaFormat = 1;          // AC_SRC_ALPHA
                UpdateLayeredWindow(Handle, screenDc, ref dst, ref size, memDc, ref src, 0, ref blend, 2 /* ULW_ALPHA */);
            }
            finally
            {
                SelectObject(memDc, old);
                DeleteObject(hBmp);
                DeleteDC(memDc);
                ReleaseDC(IntPtr.Zero, screenDc);
            }
        }
    }

    // Full-screen plain colour to judge the result. Arrow keys adjust, Space changes colour, Esc closes.
    public class TestPattern : Form
    {
        App app;
        int idx = 0;
        Color[] colors = { Color.White, Color.FromArgb(200, 200, 200), Color.FromArgb(128, 128, 128), Color.FromArgb(60, 60, 60) };

        public TestPattern(App app, Rectangle bounds)
        {
            this.app = app;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = bounds;
            TopMost = true;
            ShowInTaskbar = false;
            BackColor = colors[0];
            DoubleBuffered = true;
            KeyPreview = true;
            Cursor = Cursors.Hand;
            Activated += delegate { app.KeepOverlayOnTop(); };
            Shown += delegate { app.KeepOverlayOnTop(); };
            DoubleClick += delegate { Close(); };
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Settings s = app.Settings;
            string text = "Up/Down: darkening " + s.Strength + "%      Left/Right: fade starts at " + s.Start + "%\n" +
                          "Space: change colour      Esc or double-click: close";
            using (Font f = new Font("Segoe UI", 12f))
            using (Brush b = new SolidBrush(idx < 2 ? Color.FromArgb(110, 110, 110) : Color.FromArgb(220, 220, 220)))
            {
                StringFormat sf = new StringFormat();
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                e.Graphics.DrawString(text, f, b, ClientRectangle, sf);
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            Settings s = app.Settings;
            switch (e.KeyCode)
            {
                case Keys.Escape: Close(); return;
                case Keys.Space: idx = (idx + 1) % colors.Length; BackColor = colors[idx]; break;
                case Keys.Up: s.Strength++; break;
                case Keys.Down: s.Strength--; break;
                case Keys.Right: s.Start++; break;
                case Keys.Left: s.Start--; break;
                default: return;
            }
            s.Clamp();
            app.SettingsChanged();
            Invalidate();
        }
    }

    public class SettingsForm : Form
    {
        App app;
        TrackBar tStrength, tStart, tCurve, tBright;
        Label lStrength, lStart, lCurve, lBright;
        ComboBox cScreen;
        CheckBox cEnabled, cReverse, cStartup;
        List<string> screenNames = new List<string>();
        bool loading;

        public SettingsForm(App app)
        {
            this.app = app;
            Text = "GradientFix - screen brightness balancer";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = true;
            StartPosition = FormStartPosition.CenterScreen;
            Font = SystemFonts.MessageBoxFont;
            AutoScaleMode = AutoScaleMode.Font;
            ClientSize = new Size(440, 470);
            Icon = app.TrayIconImage;

            int y = 12;
            Label intro = new Label();
            intro.Text = "Darkens the brighter part of the screen a little so it matches the dimmer part. " +
                         "Open the test pattern and adjust until the screen looks even.";
            intro.SetBounds(12, y, 416, 36);
            Controls.Add(intro);
            y += 44;

            tStrength = AddSlider(ref y, 0, 60, out lStrength);
            tStart = AddSlider(ref y, 0, 90, out lStart);
            tCurve = AddSlider(ref y, 30, 300, out lCurve);
            tBright = AddSlider(ref y, 0, 100, out lBright);

            Label ls = new Label();
            ls.Text = "Display:";
            ls.SetBounds(12, y + 3, 60, 20);
            Controls.Add(ls);
            cScreen = new ComboBox();
            cScreen.DropDownStyle = ComboBoxStyle.DropDownList;
            cScreen.SetBounds(76, y, 352, 24);
            Controls.Add(cScreen);
            y += 36;

            cEnabled = AddCheck(ref y, "Enabled  (shortcut: Ctrl+Alt+G)");
            cReverse = AddCheck(ref y, "Darken the top instead (use if the top is the brighter part)");
            cStartup = AddCheck(ref y, "Start automatically when I sign in to Windows");
            y += 8;

            Button bTest = AddButton(12, y, 130, "Test pattern");
            Button bReset = AddButton(150, y, 100, "Reset");
            Button bClose = AddButton(328, y, 100, "Close");
            bTest.Click += delegate { app.ShowTestPattern(); };
            bReset.Click += delegate
            {
                Settings d = new Settings();
                Settings s = app.Settings;
                s.Strength = d.Strength; s.Start = d.Start; s.Curve = d.Curve; s.Reverse = d.Reverse; s.Enabled = true;
                LoadValues();
                app.SettingsChanged();
            };
            bClose.Click += delegate { Close(); };
            AcceptButton = bClose;
            CancelButton = bClose;
            y += 40;

            Label tip = new Label();
            tip.Text = "Closing this window keeps GradientFix running in the tray (near the clock). " +
                       "Right-click its tray icon to exit.";
            tip.ForeColor = SystemColors.GrayText;
            tip.SetBounds(12, y, 416, 36);
            Controls.Add(tip);

            ClientSize = new Size(440, y + 44);

            tStrength.ValueChanged += delegate { OnChanged(); };
            tStart.ValueChanged += delegate { OnChanged(); };
            tCurve.ValueChanged += delegate { OnChanged(); };
            cScreen.SelectedIndexChanged += delegate { OnChanged(); };
            cEnabled.CheckedChanged += delegate { OnChanged(); };
            cReverse.CheckedChanged += delegate { OnChanged(); };
            cStartup.CheckedChanged += delegate { if (!loading) App.SetStartup(cStartup.Checked); };
            tBright.ValueChanged += delegate
            {
                if (loading) return;
                App.SetBrightness(tBright.Value);
                UpdateBrightLabel();
            };
            // Brightness may have been changed with the keyboard keys; refresh when the window is focused.
            Activated += delegate { LoadBrightness(); };

            LoadValues();
        }

        TrackBar AddSlider(ref int y, int min, int max, out Label label)
        {
            label = new Label();
            label.SetBounds(12, y, 416, 20);
            Controls.Add(label);
            TrackBar t = new TrackBar();
            t.Minimum = min; t.Maximum = max;
            t.TickStyle = TickStyle.None;
            t.AutoSize = false;
            t.SetBounds(6, y + 26, 428, 30);
            Controls.Add(t);
            y += 64;
            return t;
        }

        CheckBox AddCheck(ref int y, string text)
        {
            CheckBox c = new CheckBox();
            c.Text = text;
            c.SetBounds(12, y, 416, 22);
            Controls.Add(c);
            y += 26;
            return c;
        }

        Button AddButton(int x, int y, int w, string text)
        {
            Button b = new Button();
            b.Text = text;
            b.SetBounds(x, y, w, 30);
            Controls.Add(b);
            return b;
        }

        public void LoadValues()
        {
            loading = true;
            Settings s = app.Settings;
            tStrength.Value = s.Strength;
            tStart.Value = s.Start;
            tCurve.Value = s.Curve;
            cEnabled.Checked = s.Enabled;
            cReverse.Checked = s.Reverse;
            cStartup.Checked = App.GetStartup();

            cScreen.Items.Clear();
            screenNames.Clear();
            Screen current = app.TargetScreen();
            int sel = 0;
            Screen[] all = Screen.AllScreens;
            for (int i = 0; i < all.Length; i++)
            {
                Screen sc = all[i];
                string label = "Display " + (i + 1) + "  -  " + sc.Bounds.Width + " x " + sc.Bounds.Height;
                if (App.LooksBuiltIn(sc)) label += "  (looks like the Surface screen)";
                if (sc.Primary) label += "  [main]";
                cScreen.Items.Add(label);
                screenNames.Add(sc.DeviceName);
                if (sc.DeviceName == current.DeviceName) sel = i;
            }
            cScreen.SelectedIndex = sel;
            loading = false;
            UpdateLabels();
            LoadBrightness();
        }

        void LoadBrightness()
        {
            bool was = loading;
            loading = true;
            int b = App.GetBrightness();
            tBright.Enabled = b >= 0;
            if (b >= 0) tBright.Value = Math.Max(0, Math.Min(100, b));
            loading = was;
            UpdateBrightLabel();
        }

        void UpdateBrightLabel()
        {
            lBright.Text = tBright.Enabled
                ? "Screen brightness (whole screen):  " + tBright.Value + "%   - raise it to make up for the darkening"
                : "Screen brightness: can't be changed from here on this display";
        }

        void UpdateLabels()
        {
            Settings s = app.Settings;
            string edge = s.Reverse ? "top" : "bottom";
            string dimEdge = s.Reverse ? "bottom" : "top";
            lStrength.Text = "How much to darken the " + edge + ":  " + s.Strength + "%";
            lStart.Text = "Fade starts at:  " + s.Start + "% down from the " + dimEdge;
            lCurve.Text = "Fade shape:  " + (s.Curve / 100.0).ToString("0.00") + "   (left = gradual, right = mostly near the edge)";
        }

        void OnChanged()
        {
            if (loading) return;
            Settings s = app.Settings;
            s.Strength = tStrength.Value;
            s.Start = tStart.Value;
            s.Curve = tCurve.Value;
            s.Enabled = cEnabled.Checked;
            s.Reverse = cReverse.Checked;
            if (cScreen.SelectedIndex >= 0 && cScreen.SelectedIndex < screenNames.Count)
                s.Screen = screenNames[cScreen.SelectedIndex];
            UpdateLabels();
            app.SettingsChanged();
        }
    }

    class HotkeyWindow : NativeWindow, IDisposable
    {
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        Action onHotkey;
        bool ok;

        public HotkeyWindow(Action onHotkey)
        {
            this.onHotkey = onHotkey;
            CreateHandle(new CreateParams());
            ok = RegisterHotKey(Handle, 1, 0x2 | 0x1 | 0x4000, 0x47); // Ctrl+Alt+G, no repeat
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x312) onHotkey();
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            if (ok) UnregisterHotKey(Handle, 1);
            DestroyHandle();
        }
    }

    public class App : ApplicationContext
    {
        public Settings Settings;
        public Icon TrayIconImage;
        NotifyIcon tray;
        ToolStripMenuItem miEnabled;
        Overlay overlay;
        SettingsForm settingsForm;
        TestPattern testForm;
        HotkeyWindow hotkey;

        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        // Set by the PowerShell launcher so "start with Windows" runs the launcher instead of an .exe.
        public static string StartupCommand;

        public App()
        {
            Settings = Settings.Load();
            TrayIconImage = MakeIcon();
            overlay = new Overlay();

            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Items.Add("Settings...", null, delegate { ShowSettings(); });
            menu.Items.Add("Test pattern", null, delegate { ShowTestPattern(); });
            miEnabled = new ToolStripMenuItem("Enabled  (Ctrl+Alt+G)", null, delegate { Toggle(); });
            menu.Items.Add(miEnabled);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Exit", null, delegate { Quit(); });

            tray = new NotifyIcon();
            tray.Icon = TrayIconImage;
            tray.Text = "GradientFix - screen brightness balancer";
            tray.ContextMenuStrip = menu;
            tray.DoubleClick += delegate { ShowSettings(); };
            tray.Visible = true;

            hotkey = new HotkeyWindow(Toggle);
            SystemEvents.DisplaySettingsChanged += OnDisplayChanged;

            Apply();
            if (Settings.FirstRun) ShowSettings();
        }

        void OnDisplayChanged(object sender, EventArgs e) { Apply(); }

        public static bool LooksBuiltIn(Screen sc)
        {
            // Surface screens use a 3:2 aspect ratio (e.g. 3240x2160, 3000x2000, 2736x1824).
            double r = (double)sc.Bounds.Width / Math.Max(1, sc.Bounds.Height);
            return Math.Abs(r - 1.5) < 0.01;
        }

        public Screen TargetScreen()
        {
            foreach (Screen sc in Screen.AllScreens)
                if (sc.DeviceName == Settings.Screen) return sc;
            foreach (Screen sc in Screen.AllScreens)
                if (LooksBuiltIn(sc)) return sc;
            return Screen.PrimaryScreen;
        }

        public void Apply()
        {
            miEnabled.Checked = Settings.Enabled;
            if (Settings.Enabled && Settings.Strength > 0)
                overlay.Render(TargetScreen().Bounds, Settings);
            else
                overlay.Hide();
        }

        public void SettingsChanged()
        {
            Settings.Save();
            Apply();
        }

        public void KeepOverlayOnTop() { overlay.KeepOnTop(); }

        void Toggle()
        {
            Settings.Enabled = !Settings.Enabled;
            SettingsChanged();
            if (settingsForm != null) settingsForm.LoadValues();
        }

        public void ShowSettings()
        {
            if (settingsForm == null || settingsForm.IsDisposed)
            {
                settingsForm = new SettingsForm(this);
                settingsForm.FormClosed += delegate { settingsForm = null; };
                settingsForm.Show();
            }
            if (settingsForm.WindowState == FormWindowState.Minimized) settingsForm.WindowState = FormWindowState.Normal;
            settingsForm.Activate();
        }

        public void ShowTestPattern()
        {
            if (testForm != null && !testForm.IsDisposed) { testForm.Activate(); return; }
            testForm = new TestPattern(this, TargetScreen().Bounds);
            testForm.FormClosed += delegate
            {
                testForm = null;
                if (settingsForm != null) settingsForm.LoadValues();
            };
            testForm.Show();
            testForm.Activate();
            overlay.KeepOnTop();
        }

        // Built-in laptop screen brightness (backlight), via Windows' WMI interface.
        public static int GetBrightness()
        {
            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher("root\\WMI", "SELECT CurrentBrightness FROM WmiMonitorBrightness"))
                    foreach (ManagementObject o in s.Get())
                        return Convert.ToInt32(o["CurrentBrightness"]);
            }
            catch { }
            return -1;
        }

        public static void SetBrightness(int value)
        {
            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher("root\\WMI", "SELECT * FROM WmiMonitorBrightnessMethods"))
                    foreach (ManagementObject o in s.Get())
                        o.InvokeMethod("WmiSetBrightness", new object[] { (uint)1, (byte)Math.Max(0, Math.Min(100, value)) });
            }
            catch { }
        }

        public static bool GetStartup()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey))
                    return k != null && k.GetValue("GradientFix") != null;
            }
            catch { return false; }
        }

        public static void SetStartup(bool on)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey, true))
                {
                    if (k == null) return;
                    if (on) k.SetValue("GradientFix", StartupCommand ?? ("\"" + Application.ExecutablePath + "\""));
                    else k.DeleteValue("GradientFix", false);
                }
            }
            catch { }
        }

        static Icon MakeIcon()
        {
            Bitmap b = new Bitmap(32, 32);
            using (Graphics g = Graphics.FromImage(b))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Rectangle r = new Rectangle(2, 4, 28, 20);
                using (LinearGradientBrush br = new LinearGradientBrush(r, Color.FromArgb(255, 255, 214), Color.FromArgb(40, 60, 110), 90f))
                    g.FillRectangle(br, r);
                using (Pen p = new Pen(Color.FromArgb(30, 30, 30), 2f))
                {
                    g.DrawRectangle(p, r);
                    g.DrawLine(p, 16, 25, 16, 28);
                    g.DrawLine(p, 10, 29, 22, 29);
                }
            }
            return Icon.FromHandle(b.GetHicon());
        }

        void Quit()
        {
            SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
            hotkey.Dispose();
            tray.Visible = false;
            tray.Dispose();
            if (testForm != null) testForm.Close();
            if (settingsForm != null) settingsForm.Close();
            overlay.Close();
            ExitThread();
        }

        [STAThread]
        public static void Main()
        {
            bool created;
            using (Mutex m = new Mutex(true, "GradientFix_SingleInstance", out created))
            {
                if (!created)
                {
                    MessageBox.Show("GradientFix is already running. Look for its icon in the tray near the clock.",
                        "GradientFix", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                Application.EnableVisualStyles();
                try { Application.SetCompatibleTextRenderingDefault(false); } catch { }
                Application.Run(new App());
            }
        }
    }
}
