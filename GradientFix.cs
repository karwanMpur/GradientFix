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
    // Screen edges, clockwise: 0 = top, 1 = right, 2 = bottom, 3 = left.
    public static class Edges
    {
        public static readonly string[] Names = { "top", "right", "bottom", "left" };
        public static readonly string[] Rotations = { "normal", "rotated 90°", "rotated 180°", "rotated 270°" };
        public static int Opposite(int e) { return (e + 2) % 4; }
    }

    public class Settings
    {
        public const int MaxStrength = 80;
        public int Strength = 12;     // max darkening at the bright edge, percent
        public int Start = 30;        // where the fade begins, percent from the dim edge (0-90)
        public int Curve = 100;       // fade shape, gamma x100 (30-300)
        public int[] Edge = { 2, -1, -1, -1 }; // bright edge per screen rotation; -1 = work it out from the normal rotation
        public bool Enabled = true;
        public bool HideFromCapture = true;
        public string Screen = "";
        public bool FirstRun = false;

        public static string Dir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GradientFix"); }
        }
        static string FilePath { get { return Path.Combine(Dir, "settings.txt"); } }

        public void Clamp()
        {
            Strength = Math.Max(0, Math.Min(MaxStrength, Strength));
            Start = Math.Max(0, Math.Min(90, Start));
            Curve = Math.Max(30, Math.Min(300, Curve));
            if (Edge[0] < 0 || Edge[0] > 3) Edge[0] = 2;
            for (int i = 1; i < 4; i++) if (Edge[i] < -1 || Edge[i] > 3) Edge[i] = -1;
        }

        // The bright edge, in screen coordinates, for the given rotation (0-3).
        public int EdgeFor(int rotation)
        {
            rotation &= 3;
            if (Edge[rotation] >= 0) return Edge[rotation];
            // Windows rotates the picture clockwise by rotation*90 degrees on the panel, so the
            // panel's physical edge p shows up as screen edge (p - rotation).
            return (Edge[0] - rotation + 4) % 4;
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
                        case "Edge0": int.TryParse(v, out s.Edge[0]); break;
                        case "Edge1": int.TryParse(v, out s.Edge[1]); break;
                        case "Edge2": int.TryParse(v, out s.Edge[2]); break;
                        case "Edge3": int.TryParse(v, out s.Edge[3]); break;
                        case "Reverse": if (v == "1") s.Edge[0] = 0; break; // settings from version 1
                        case "Enabled": s.Enabled = v != "0"; break;
                        case "HideFromCapture": s.HideFromCapture = v != "0"; break;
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
                    "Edge0=" + Edge[0],
                    "Edge1=" + Edge[1],
                    "Edge2=" + Edge[2],
                    "Edge3=" + Edge[3],
                    "Enabled=" + (Enabled ? "1" : "0"),
                    "HideFromCapture=" + (HideFromCapture ? "1" : "0"),
                    "Screen=" + Screen
                });
            }
            catch { }
        }
    }

    static class Native
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
            public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
            public int dmFields;
            public int dmPositionX, dmPositionY;
            public int dmDisplayOrientation;
            public int dmDisplayFixedOutput;
            public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
            public short dmLogPixels;
            public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
            public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2;
            public int dmPanningWidth, dmPanningHeight;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern bool EnumDisplaySettings(string deviceName, int modeNum, ref DEVMODE devMode);
        [DllImport("user32.dll")]
        public static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint affinity);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern uint RegisterWindowMessage(string msg);

        // Current rotation of a display: 0 = normal, 1 = 90, 2 = 180, 3 = 270 degrees.
        public static int GetRotation(string deviceName)
        {
            try
            {
                DEVMODE dm = new DEVMODE();
                dm.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE));
                if (EnumDisplaySettings(deviceName, -1 /* ENUM_CURRENT_SETTINGS */, ref dm))
                    return dm.dmDisplayOrientation & 3;
            }
            catch { }
            return 0;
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
        bool hideFromCapture = true;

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

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyCaptureSetting();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x84) { m.Result = (IntPtr)(-1); return; } // WM_NCHITTEST -> HTTRANSPARENT
            base.WndProc(ref m);
        }

        // WDA_EXCLUDEFROMCAPTURE keeps the overlay out of screenshots, recordings and screen sharing
        // (Windows 10 version 2004 or newer); the user still sees it on the screen.
        public void SetHideFromCapture(bool hide)
        {
            hideFromCapture = hide;
            ApplyCaptureSetting();
        }

        void ApplyCaptureSetting()
        {
            if (!IsHandleCreated) return;
            try { Native.SetWindowDisplayAffinity(Handle, hideFromCapture ? 0x11u : 0u); } catch { }
        }

        public void KeepOnTop()
        {
            if (!Visible || !IsHandleCreated) return;
            // HWND_TOPMOST, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE
            SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x2 | 0x1 | 0x10);
        }

        // brightEdge: 0 top, 1 right, 2 bottom, 3 left (screen coordinates).
        public void Render(Rectangle bounds, Settings s, int brightEdge)
        {
            if (!Visible) Show();
            int w = Math.Max(1, bounds.Width), h = Math.Max(1, bounds.Height);
            float strength = s.Strength / 100f, start = s.Start / 100f, gamma = s.Curve / 100f;

            bool vertical = brightEdge == 0 || brightEdge == 2;
            int len = vertical ? h : w;
            float[] profile = new float[len];
            for (int i = 0; i < len; i++)
            {
                float pos = (i + 0.5f) / len;                 // 0 at top/left, 1 at bottom/right
                if (brightEdge == 0 || brightEdge == 3) pos = 1f - pos; // 1 at the bright edge
                float t = (pos - start) / (1f - start);
                if (t < 0f) t = 0f; else if (t > 1f) t = 1f;
                profile[i] = strength * (float)Math.Pow(t, gamma) * 255f;
            }

            using (Bitmap bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb))
            {
                BitmapData d = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                int[] row = new int[w];
                for (int y = 0; y < h; y++)
                {
                    int by = (y & 3) << 2;
                    for (int x = 0; x < w; x++)
                    {
                        float a255 = vertical ? profile[y] : profile[x];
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
            Activated += delegate { app.KeepOverlayOnTop(); };
            Shown += delegate { app.KeepOverlayOnTop(); };
            DoubleClick += delegate { Close(); };
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Settings s = app.Settings;
            int edge = app.CurrentEdge();
            Color ink = idx < 2 ? Color.FromArgb(120, 120, 120) : Color.FromArgb(215, 215, 215);

            // Dashed line where the fade begins.
            Rectangle r = ClientRectangle;
            float f = s.Start / 100f;
            using (Pen p = new Pen(ink, 1f))
            using (Font small = new Font("Segoe UI", 9f))
            using (Brush b = new SolidBrush(ink))
            {
                p.DashStyle = DashStyle.Dash;
                if (edge == 0 || edge == 2)
                {
                    int y = edge == 2 ? (int)(r.Height * f) : (int)(r.Height * (1f - f));
                    e.Graphics.DrawLine(p, 0, y, r.Width, y);
                    e.Graphics.DrawString("fade starts here", small, b, 12, edge == 2 ? y + 4 : y - 20);
                }
                else
                {
                    int x = edge == 1 ? (int)(r.Width * f) : (int)(r.Width * (1f - f));
                    e.Graphics.DrawLine(p, x, 0, x, r.Height);
                    e.Graphics.DrawString("fade starts here", small, b, x + 4, 12);
                }
            }

            string text = "Up/Down: darkening " + s.Strength + "%      Left/Right: move fade start (" + s.Start + "%)\n" +
                          "Space: change colour      Esc or double-click: close\n" +
                          "Adjust until the " + Edges.Names[edge] + " and " + Edges.Names[Edges.Opposite(edge)] + " look equally bright.";
            using (Font font = new Font("Segoe UI", 12f))
            using (Brush b = new SolidBrush(ink))
            {
                StringFormat sf = new StringFormat();
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                e.Graphics.DrawString(text, font, b, r, sf);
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

    // Small panel that opens when the tray icon is clicked.
    public class QuickPanel : Form
    {
        App app;
        CheckBox cOn;
        TrackBar tStrength;
        Label lStrength;
        bool loading;

        public QuickPanel(App app)
        {
            this.app = app;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            Font = SystemFonts.MessageBoxFont;
            BackColor = SystemColors.Window;
            ClientSize = new Size(300, 148);

            Label title = new Label();
            title.Text = "GradientFix";
            title.Font = new Font(Font.FontFamily, Font.Size + 2f, FontStyle.Bold);
            title.SetBounds(12, 10, 276, 24);
            Controls.Add(title);

            cOn = new CheckBox();
            cOn.Text = "On   (Ctrl+Alt+G)";
            cOn.SetBounds(14, 38, 274, 22);
            Controls.Add(cOn);

            lStrength = new Label();
            lStrength.SetBounds(12, 66, 276, 20);
            Controls.Add(lStrength);

            tStrength = new TrackBar();
            tStrength.Minimum = 0;
            tStrength.Maximum = Settings.MaxStrength;
            tStrength.TickStyle = TickStyle.None;
            tStrength.AutoSize = false;
            tStrength.SetBounds(6, 86, 288, 30);
            Controls.Add(tStrength);

            LinkLabel more = new LinkLabel();
            more.Text = "More settings...";
            more.SetBounds(12, 120, 140, 20);
            more.LinkClicked += delegate { Hide(); app.ShowSettings(); };
            Controls.Add(more);

            LinkLabel test = new LinkLabel();
            test.Text = "Test pattern";
            test.TextAlign = ContentAlignment.TopRight;
            test.SetBounds(160, 120, 128, 20);
            test.LinkClicked += delegate { Hide(); app.ShowTestPattern(); };
            Controls.Add(test);

            cOn.CheckedChanged += delegate
            {
                if (loading) return;
                app.Settings.Enabled = cOn.Checked;
                app.SettingsChanged();
            };
            tStrength.ValueChanged += delegate
            {
                if (loading) return;
                app.Settings.Strength = tStrength.Value;
                UpdateLabel();
                app.SettingsChanged();
            };
            Deactivate += delegate { Hide(); app.RefreshSettingsForm(); };
            KeyPreview = true;
            KeyDown += delegate(object o, KeyEventArgs e) { if (e.KeyCode == Keys.Escape) Hide(); };
        }

        void UpdateLabel()
        {
            lStrength.Text = "Darken the " + Edges.Names[app.CurrentEdge()] + ":  " + app.Settings.Strength + "%";
        }

        public void ShowNear(Point cursor)
        {
            loading = true;
            cOn.Checked = app.Settings.Enabled;
            tStrength.Value = app.Settings.Strength;
            loading = false;
            UpdateLabel();

            Rectangle wa = Screen.FromPoint(cursor).WorkingArea;
            int x = Math.Min(Math.Max(wa.Left + 8, cursor.X - Width / 2), wa.Right - Width - 8);
            int y = cursor.Y > wa.Top + wa.Height / 2 ? wa.Bottom - Height - 8 : wa.Top + 8;
            Location = new Point(x, y);
            Show();
            Activate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (Pen p = new Pen(SystemColors.ControlDark))
                e.Graphics.DrawRectangle(p, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
        }
    }

    public class SettingsForm : Form
    {
        App app;
        TrackBar tStrength, tStart, tCurve, tBright;
        Label lStrength, lStart, lCurve, lBright, lEdge;
        ComboBox cScreen, cEdge;
        CheckBox cEnabled, cCapture, cStartup;
        List<string> screenNames = new List<string>();
        static readonly int[] EdgeChoices = { 2, 0, 3, 1 }; // bottom, top, left, right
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
            Icon = app.TrayIconImage;

            int y = 12;
            Label intro = new Label();
            intro.Text = "Darkens the brighter part of the screen a little so it matches the dimmer part. " +
                         "Open the test pattern and adjust until the screen looks even.";
            intro.SetBounds(12, y, 416, 36);
            Controls.Add(intro);
            y += 44;

            lEdge = new Label();
            lEdge.SetBounds(12, y + 3, 250, 20);
            Controls.Add(lEdge);
            cEdge = new ComboBox();
            cEdge.DropDownStyle = ComboBoxStyle.DropDownList;
            cEdge.Items.AddRange(new object[] { "Bottom", "Top", "Left", "Right" });
            cEdge.SetBounds(268, y, 160, 24);
            Controls.Add(cEdge);
            y += 36;

            tStrength = AddSlider(ref y, 0, Settings.MaxStrength, out lStrength);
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
            cCapture = AddCheck(ref y, "Keep it out of screenshots and screen sharing");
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
                s.Strength = d.Strength; s.Start = d.Start; s.Curve = d.Curve;
                s.Edge = (int[])d.Edge.Clone();
                s.Enabled = true; s.HideFromCapture = true;
                app.SettingsChanged();
                LoadValues();
            };
            bClose.Click += delegate { Close(); };
            AcceptButton = bClose;
            CancelButton = bClose;
            y += 40;

            Label tip = new Label();
            tip.Text = "Closing this window keeps GradientFix running. Click its tray icon (near the clock) " +
                       "for quick controls, or right-click it to exit.";
            tip.ForeColor = SystemColors.GrayText;
            tip.SetBounds(12, y, 416, 36);
            Controls.Add(tip);

            ClientSize = new Size(440, y + 44);

            tStrength.ValueChanged += delegate { OnChanged(); };
            tStart.ValueChanged += delegate { OnChanged(); };
            tCurve.ValueChanged += delegate { OnChanged(); };
            cScreen.SelectedIndexChanged += delegate { OnChanged(); };
            cEnabled.CheckedChanged += delegate { OnChanged(); };
            cCapture.CheckedChanged += delegate { OnChanged(); };
            cEdge.SelectedIndexChanged += delegate
            {
                if (loading || cEdge.SelectedIndex < 0) return;
                app.Settings.Edge[app.CurrentRotation()] = EdgeChoices[cEdge.SelectedIndex];
                UpdateLabels();
                app.SettingsChanged();
            };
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
            cCapture.Checked = s.HideFromCapture;
            cStartup.Checked = App.GetStartup();
            cEdge.SelectedIndex = Array.IndexOf(EdgeChoices, app.CurrentEdge());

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
                ? "Screen brightness:  " + tBright.Value + "%   (raise it to make up for the darkening)"
                : "Screen brightness: can't be changed from here on this display";
        }

        void UpdateLabels()
        {
            Settings s = app.Settings;
            int edge = app.CurrentEdge();
            lEdge.Text = "Brighter edge (screen " + Edges.Rotations[app.CurrentRotation()] + "):";
            lStrength.Text = "How much to darken the " + Edges.Names[edge] + ":  " + s.Strength + "%";
            lStart.Text = "Fade starts at:  " + s.Start + "% in from the " + Edges.Names[Edges.Opposite(edge)];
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
            s.HideFromCapture = cCapture.Checked;
            if (cScreen.SelectedIndex >= 0 && cScreen.SelectedIndex < screenNames.Count)
                s.Screen = screenNames[cScreen.SelectedIndex];
            UpdateLabels();
            app.SettingsChanged();
        }
    }

    // Hidden window that receives the global hotkey and Explorer restarts.
    class MessageWindow : NativeWindow, IDisposable
    {
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        Action onHotkey, onTaskbarCreated;
        uint taskbarCreatedMsg;
        bool ok;

        public MessageWindow(Action onHotkey, Action onTaskbarCreated)
        {
            this.onHotkey = onHotkey;
            this.onTaskbarCreated = onTaskbarCreated;
            taskbarCreatedMsg = Native.RegisterWindowMessage("TaskbarCreated");
            CreateHandle(new CreateParams());
            ok = RegisterHotKey(Handle, 1, 0x2 | 0x1 | 0x4000, 0x47); // Ctrl+Alt+G, no repeat
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x312) onHotkey();
            else if (taskbarCreatedMsg != 0 && (uint)m.Msg == taskbarCreatedMsg) onTaskbarCreated();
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
        QuickPanel quickPanel;
        MessageWindow messages;
        System.Windows.Forms.Timer watchdog;
        string lastLayout = "";

        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        // Set by the PowerShell launcher so "start with Windows" runs the launcher instead of an .exe.
        public static string StartupCommand;

        public App()
        {
            Settings = Settings.Load();
            TrayIconImage = MakeIcon();
            overlay = new Overlay();
            quickPanel = new QuickPanel(this);

            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Items.Add("Settings...", null, delegate { ShowSettings(); });
            menu.Items.Add("Test pattern", null, delegate { ShowTestPattern(); });
            miEnabled = new ToolStripMenuItem("Enabled  (Ctrl+Alt+G)", null, delegate { Toggle(); });
            menu.Items.Add(miEnabled);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Exit", null, delegate { Quit(); });

            tray = new NotifyIcon();
            tray.Icon = TrayIconImage;
            tray.ContextMenuStrip = menu;
            tray.MouseUp += delegate(object o, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) quickPanel.ShowNear(Cursor.Position);
            };
            tray.Visible = true;

            messages = new MessageWindow(Toggle, delegate { tray.Visible = false; tray.Visible = true; });
            SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
            SystemEvents.PowerModeChanged += OnPowerChanged;

            // Re-check the screen layout every 2 seconds: catches rotation, docking, resolution
            // and scaling changes that don't always raise an event.
            watchdog = new System.Windows.Forms.Timer();
            watchdog.Interval = 2000;
            watchdog.Tick += delegate { if (Layout() != lastLayout) Apply(); };
            watchdog.Start();

            Apply();
            if (Settings.FirstRun) ShowSettings();
        }

        void OnDisplayChanged(object sender, EventArgs e) { Apply(); }

        void OnPowerChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Resume) { lastLayout = ""; Apply(); }
        }

        public static bool LooksBuiltIn(Screen sc)
        {
            // Surface screens use a 3:2 aspect ratio (e.g. 3240x2160, 3000x2000, 2736x1824), in either rotation.
            double r = (double)Math.Max(sc.Bounds.Width, sc.Bounds.Height) / Math.Max(1, Math.Min(sc.Bounds.Width, sc.Bounds.Height));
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

        public int CurrentRotation() { return Native.GetRotation(TargetScreen().DeviceName); }
        public int CurrentEdge() { return Settings.EdgeFor(CurrentRotation()); }

        string Layout()
        {
            Screen sc = TargetScreen();
            return sc.DeviceName + "|" + sc.Bounds + "|" + Native.GetRotation(sc.DeviceName);
        }

        public void Apply()
        {
            lastLayout = Layout();
            miEnabled.Checked = Settings.Enabled;
            overlay.SetHideFromCapture(Settings.HideFromCapture);
            if (Settings.Enabled && Settings.Strength > 0)
                overlay.Render(TargetScreen().Bounds, Settings, CurrentEdge());
            else
                overlay.Hide();
            string state = Settings.Enabled ? ("on, darkening the " + Edges.Names[CurrentEdge()] + " " + Settings.Strength + "%") : "off";
            tray.Text = "GradientFix - " + state;
        }

        public void SettingsChanged()
        {
            Settings.Save();
            Apply();
        }

        public void KeepOverlayOnTop() { overlay.KeepOnTop(); }

        public void RefreshSettingsForm()
        {
            if (settingsForm != null && !settingsForm.IsDisposed) settingsForm.LoadValues();
        }

        void Toggle()
        {
            Settings.Enabled = !Settings.Enabled;
            SettingsChanged();
            RefreshSettingsForm();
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
                RefreshSettingsForm();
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
            watchdog.Stop();
            SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
            SystemEvents.PowerModeChanged -= OnPowerChanged;
            messages.Dispose();
            tray.Visible = false;
            tray.Dispose();
            if (testForm != null) testForm.Close();
            if (settingsForm != null) settingsForm.Close();
            quickPanel.Close();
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
