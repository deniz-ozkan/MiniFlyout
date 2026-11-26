// MiniFlyout - a lightweight media flyout that sits next to the Windows volume indicator.
// Builds with the .NET Framework 4.x C# compiler that ships with Windows (C# 5 syntax).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;
using Windows.Media.Control;
using WinStreams = Windows.Storage.Streams;
using Wpf = System.Windows.Media;

namespace MiniFlyout
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            bool created;
            using (var mutex = new Mutex(true, "MiniFlyout_SingleInstance", out created))
            {
                if (!created)
                {
                    // Already running: launching again shows the existing flyout
                    IntPtr w = Native.FindWindow(null, FlyoutForm.WindowTitle);
                    if (w != IntPtr.Zero) Native.PostMessage(w, FlyoutForm.WM_SHOWFLYOUT, IntPtr.Zero, IntPtr.Zero);
                    return;
                }
                Native.SetProcessDPIAware();
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                var form = new FlyoutForm();
                Application.Run();
                GC.KeepAlive(form);
            }
        }
    }

    sealed class FlyoutForm : Form
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string SettingsKey = @"Software\MiniFlyout";
        const string AppName = "MiniFlyout";
        public const int WM_SHOWFLYOUT = 0x8001; // WM_APP + 1
        public const string WindowTitle = "MiniFlyout.FlyoutWindow";

        // Windows 11 volume indicator (measured on screen at 100% scale)
        const int OsdWidth = 192, OsdHeight = 48, OsdBottomMargin = 14, Gap = 8;
        const int OsdDurationMs = 2000;   // how long it stays on screen after the last volume key
        // Flyout layout
        const int Pad = 8, Thumb = 32, BtnSize = 32, TextGap = 10, Radius = 8;
        const int MinText = 60, MaxText = 200;

        // Colors (the background is the Windows acrylic material)
        readonly Color textMain = Color.FromArgb(255, 255, 255, 255);
        readonly Color textSub = Color.FromArgb(140, 255, 255, 255); // artist at ~55% opacity (FluentFlyout uses 50%; slightly higher reads better on acrylic)
        readonly Color textDim = Color.FromArgb(255, 160, 160, 160);
        readonly Color disabled = Color.FromArgb(110, 255, 255, 255);
        readonly Color hoverFill = Color.FromArgb(28, 255, 255, 255);

        readonly float s;   // DPI scale
        int W;              // width follows the text
        readonly int H;
        // Same as FluentFlyout: Segoe UI Variable, 14 px, Medium
        const int TextSize = 14;
        readonly Wpf.Typeface faceText, faceIcon;
        readonly Rectangle[] btn = new Rectangle[3];
        int hover = -1;

        // Media state
        GlobalSystemMediaTransportControlsSessionManager mgr;
        GlobalSystemMediaTransportControlsSession session;
        string title = "", artist = "", lastKey = "";
        Bitmap thumb;
        bool playing, canPrev, canNext, canPlay;
        int mediaVersion;

        // Plumbing
        readonly System.Windows.Forms.Timer hideTimer = new System.Windows.Forms.Timer();
        readonly System.Windows.Forms.Timer debounce = new System.Windows.Forms.Timer();
        readonly System.Windows.Forms.Timer osdTimer = new System.Windows.Forms.Timer();
        readonly System.Windows.Forms.Timer animTimer = new System.Windows.Forms.Timer();
        int osdUntil;       // Environment.TickCount; the volume indicator is visible until this moment
        int targetY;
        readonly NotifyIcon tray = new NotifyIcon();
        readonly Native.LowLevelKeyboardProc hookProc;
        IntPtr hook = IntPtr.Zero;
        bool showOnTrackChange;
        MenuItem miTrack, miStartup;

        public FlyoutForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            TopMost = true;
            Text = WindowTitle; // never shown; a second instance uses it to find this window

            using (var g = CreateGraphics()) s = g.DpiX / 96f;
            H = S(OsdHeight);

            string iconFamily = FontExists("Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";
            faceText = new Wpf.Typeface(new Wpf.FontFamily("Segoe UI Variable, Segoe UI"), System.Windows.FontStyles.Normal,
                System.Windows.FontWeights.Medium, System.Windows.FontStretches.Normal);
            faceIcon = new Wpf.Typeface(new Wpf.FontFamily(iconFamily), System.Windows.FontStyles.Normal,
                System.Windows.FontWeights.Normal, System.Windows.FontStretches.Normal);

            showOnTrackChange = ReadSetting("ShowOnTrackChange", 1) != 0;

            hideTimer.Interval = 3000;
            hideTimer.Tick += delegate { OnHideTick(); };
            debounce.Interval = 200;
            debounce.Tick += delegate { debounce.Stop(); RefreshMedia(true); };
            osdTimer.Tick += delegate { osdTimer.Stop(); if (Visible) PlaceWindow(true); };
            animTimer.Interval = 15;
            animTimer.Tick += delegate { AnimStep(); };

            SetupTray(iconFamily);

            var h = Handle; // create the window without showing it (needed for BeginInvoke)
            EnableBlur();
            UpdateLayout();

            hookProc = HookCallback;
            hook = Native.SetWindowsHookEx(13 /*WH_KEYBOARD_LL*/, hookProc, Native.GetModuleHandle(null), 0);

            InitMediaAsync();
        }

        int S(float v) { return (int)Math.Round(v * s); }

        static bool FontExists(string name)
        {
            try { using (var f = new FontFamily(name)) return true; }
            catch (ArgumentException) { return false; }
        }

        string ShownTitle()
        {
            return session == null ? "Nothing playing" : (title.Length > 0 ? title : "Unknown track");
        }

        int MeasureW(string text)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            return (int)Math.Ceiling(MakeText(text, faceText, S(TextSize)).WidthIncludingTrailingWhitespace);
        }

        // Size the flyout to the text so there is no empty space on the right
        void UpdateLayout()
        {
            int tw = Math.Max(MeasureW(ShownTitle()), MeasureW(artist));
            tw = Math.Max(S(MinText), Math.Min(S(MaxText), tw));
            int textX = S(Pad + Thumb + TextGap);
            int btnX = textX + tw + S(6);
            int newW = btnX + 3 * S(BtnSize) + S(Pad);
            for (int i = 0; i < 3; i++) btn[i] = new Rectangle(btnX + i * S(BtnSize), (H - S(BtnSize)) / 2, S(BtnSize), S(BtnSize));
            if (newW != W || Height != H)
            {
                W = newW;
                Size = new Size(W, H);
            }
        }

        // ---------- Window setup ----------

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x80 /*TOOLWINDOW*/ | 0x08000000 /*NOACTIVATE*/ | 0x8 /*TOPMOST*/;
                return cp;
            }
        }

        // Windows 11's own acrylic material (same as the volume indicator), dark theme, rounded corners
        void EnableBlur()
        {
            int v = 1; Native.DwmSetWindowAttribute(Handle, 20 /*USE_IMMERSIVE_DARK_MODE*/, ref v, 4);
            v = 2;     Native.DwmSetWindowAttribute(Handle, 33 /*WINDOW_CORNER_PREFERENCE: ROUND*/, ref v, 4);
            v = 3;     Native.DwmSetWindowAttribute(Handle, 38 /*SYSTEMBACKDROP_TYPE: TRANSIENTWINDOW (acrylic)*/, ref v, 4);
            var m = new Native.MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
            Native.DwmExtendFrameIntoClientArea(Handle, ref m);
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }

        // Content is drawn into a 32-bit bitmap with a transparent background and copied to the window; acrylic shows through transparent pixels
        protected override void OnPaint(PaintEventArgs e)
        {
            if (W <= 0) return;
            using (var bmp = new Bitmap(W, H, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(bmp)) DrawShapes(g);
                DrawTexts(bmp);
                IntPtr hdc = e.Graphics.GetHdc();
                try { Native.BlitBitmap(hdc, bmp); }
                finally { e.Graphics.ReleaseHdc(hdc); }
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x21 /*WM_MOUSEACTIVATE*/) { m.Result = (IntPtr)3 /*MA_NOACTIVATE*/; return; }
            // Draw the acrylic as an active window even though we never take focus (inactive windows fall back to a solid color)
            if (m.Msg == 0x86 /*WM_NCACTIVATE*/) { m.WParam = (IntPtr)1; base.WndProc(ref m); return; }
            if (m.Msg == WM_SHOWFLYOUT) { ShowFlyout(true); return; }
            base.WndProc(ref m);
        }

        // ---------- Tray ----------

        void SetupTray(string iconFamily)
        {
            tray.Icon = MakeTrayIcon(iconFamily);
            tray.Text = AppName;
            miTrack = new MenuItem("Show on track change", delegate
            {
                showOnTrackChange = !showOnTrackChange;
                miTrack.Checked = showOnTrackChange;
                WriteSetting("ShowOnTrackChange", showOnTrackChange ? 1 : 0);
            });
            miTrack.Checked = showOnTrackChange;
            miStartup = new MenuItem("Start with Windows", delegate { ToggleStartup(); });
            miStartup.Checked = IsStartupEnabled();
            tray.ContextMenu = new ContextMenu(new[]
            {
                new MenuItem("Show", delegate { ShowFlyout(true); }),
                miTrack,
                miStartup,
                new MenuItem("-"),
                new MenuItem("Exit", delegate { ExitApp(); })
            });
            tray.MouseClick += (o, e) => { if (e.Button == MouseButtons.Left) ShowFlyout(true); };
            tray.Visible = true;
        }

        static Icon MakeTrayIcon(string iconFamily)
        {
            int sz = SystemInformation.SmallIconSize.Width;
            bool light = false;
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                    if (k != null) light = Convert.ToInt32(k.GetValue("SystemUsesLightTheme", 0)) == 1;
            }
            catch { }
            using (var b = new Bitmap(sz, sz))
            {
                using (var g = Graphics.FromImage(b))
                using (var f = new Font(iconFamily, sz * 0.8f, GraphicsUnit.Pixel))
                using (var br = new SolidBrush(light ? Color.Black : Color.White))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    g.DrawString(((char)0xE8D6).ToString(), f, br, new RectangleF(0, 0, sz, sz), sf);
                }
                return Icon.FromHandle(b.GetHicon());
            }
        }

        bool IsStartupEnabled()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                return k != null && k.GetValue(AppName) != null;
        }

        void ToggleStartup()
        {
            using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (k.GetValue(AppName) != null) k.DeleteValue(AppName, false);
                else k.SetValue(AppName, "\"" + Application.ExecutablePath + "\"");
            }
            miStartup.Checked = IsStartupEnabled();
        }

        static int ReadSetting(string name, int def)
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(SettingsKey))
                    return k == null ? def : Convert.ToInt32(k.GetValue(name, def));
            }
            catch { return def; }
        }

        static void WriteSetting(string name, int value)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(SettingsKey)) k.SetValue(name, value, RegistryValueKind.DWord);
        }

        void ExitApp()
        {
            if (hook != IntPtr.Zero) { Native.UnhookWindowsHookEx(hook); hook = IntPtr.Zero; }
            tray.Visible = false;
            tray.Dispose();
            Application.Exit();
        }

        // ---------- Keyboard hook ----------

        IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0 && (wParam == (IntPtr)0x100 || wParam == (IntPtr)0x104)) // KEYDOWN / SYSKEYDOWN
            {
                int vk = Marshal.ReadInt32(lParam);
                if (vk >= 0xAD && vk <= 0xAF) BeginInvoke(new Action(OnVolumeKey));      // volume down/up/mute
                else if (vk >= 0xB0 && vk <= 0xB3) BeginInvoke(new Action(OnMediaKey));  // next/previous/stop/play-pause
            }
            return Native.CallNextHookEx(hook, nCode, wParam, lParam);
        }

        void OnVolumeKey()
        {
            // The Windows volume indicator just appeared: show above it, then slide into its place when it disappears
            osdUntil = Environment.TickCount + OsdDurationMs;
            osdTimer.Stop();
            osdTimer.Interval = OsdDurationMs + 50;
            osdTimer.Start();
            if (session != null) ShowFlyout();
        }

        void OnMediaKey()
        {
            if (session != null) ShowFlyout();
        }

        bool OsdVisible()
        {
            return unchecked(Environment.TickCount - osdUntil) < 0;
        }

        // ---------- Media session ----------

        async void InitMediaAsync()
        {
            try
            {
                mgr = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
                mgr.CurrentSessionChanged += OnCurrentSessionChanged;
                AttachSession();
                Native.SetProcessWorkingSetSize(Native.GetCurrentProcess(), (IntPtr)(-1), (IntPtr)(-1));
            }
            catch (Exception ex)
            {
                tray.ShowBalloonTip(5000, AppName, "Could not access media sessions: " + ex.Message, ToolTipIcon.Error);
            }
        }

        void Post(Action a)
        {
            if (IsHandleCreated && !IsDisposed) BeginInvoke(a);
        }

        void OnCurrentSessionChanged(GlobalSystemMediaTransportControlsSessionManager sender, CurrentSessionChangedEventArgs e)
        {
            Post(AttachSession);
        }

        void OnMediaPropertiesChanged(GlobalSystemMediaTransportControlsSession sender, MediaPropertiesChangedEventArgs e)
        {
            Post(delegate { debounce.Stop(); debounce.Start(); });
        }

        void OnPlaybackInfoChanged(GlobalSystemMediaTransportControlsSession sender, PlaybackInfoChangedEventArgs e)
        {
            Post(RefreshPlayback);
        }

        void AttachSession()
        {
            GlobalSystemMediaTransportControlsSession ns = null;
            try { ns = mgr.GetCurrentSession(); } catch { }

            if (session != null)
            {
                try
                {
                    session.MediaPropertiesChanged -= OnMediaPropertiesChanged;
                    session.PlaybackInfoChanged -= OnPlaybackInfoChanged;
                }
                catch { }
            }

            session = ns;
            if (session == null)
            {
                mediaVersion++;
                title = artist = lastKey = "";
                SetThumb(null);
                if (Visible) HideFlyout();
                return;
            }

            session.MediaPropertiesChanged += OnMediaPropertiesChanged;
            session.PlaybackInfoChanged += OnPlaybackInfoChanged;
            RefreshPlayback();
            RefreshMedia(false);
        }

        void RefreshPlayback()
        {
            var sess = session;
            if (sess == null) return;
            try
            {
                var info = sess.GetPlaybackInfo();
                playing = info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                var c = info.Controls;
                canPrev = c.IsPreviousEnabled;
                canNext = c.IsNextEnabled;
                canPlay = c.IsPlayPauseToggleEnabled || c.IsPlayEnabled || c.IsPauseEnabled;
            }
            catch { }
            if (Visible) Redraw();
        }

        async void RefreshMedia(bool fromEvent)
        {
            var sess = session;
            if (sess == null) return;
            int ver = ++mediaVersion;

            GlobalSystemMediaTransportControlsSessionMediaProperties p;
            try { p = await sess.TryGetMediaPropertiesAsync(); }
            catch { return; }
            if (ver != mediaVersion || sess != session || p == null) return;

            string t = p.Title ?? "";
            string a = p.Artist ?? "";
            if (a.Length == 0) a = p.AlbumArtist ?? "";
            string key = t + "\n" + a;
            bool changed = key != lastKey;

            if (changed || thumb == null)
            {
                Bitmap bmp = null;
                if (p.Thumbnail != null)
                {
                    try { bmp = await LoadThumb(p.Thumbnail, S(Thumb)); }
                    catch { bmp = null; }
                }
                if (ver != mediaVersion) { if (bmp != null) bmp.Dispose(); return; }
                SetThumb(bmp);
            }

            lastKey = key;
            title = t;
            artist = a;
            if (Visible) { UpdateLayout(); PlaceWindow(false); Redraw(); }
            if (fromEvent && changed && showOnTrackChange && t.Length > 0) ShowFlyout();
        }

        void SetThumb(Bitmap b)
        {
            if (thumb != null) thumb.Dispose();
            thumb = b;
        }

        static async Task<Bitmap> LoadThumb(WinStreams.IRandomAccessStreamReference r, int size)
        {
            using (var ras = await r.OpenReadAsync())
            using (var reader = new WinStreams.DataReader(ras))
            {
                uint len = (uint)Math.Min(ras.Size, 8u * 1024 * 1024);
                await reader.LoadAsync(len);
                var buf = new byte[reader.UnconsumedBufferLength];
                reader.ReadBytes(buf);
                using (var ms = new MemoryStream(buf))
                using (var src = Image.FromStream(ms))
                {
                    // Center-crop to a square and downscale; only the small copy stays in memory
                    int side = Math.Min(src.Width, src.Height);
                    var srcRect = new Rectangle((src.Width - side) / 2, (src.Height - side) / 2, side, side);
                    var dst = new Bitmap(size, size, PixelFormat.Format32bppArgb);
                    using (var g = Graphics.FromImage(dst))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.DrawImage(src, new Rectangle(0, 0, size, size), srcRect, GraphicsUnit.Pixel);
                    }
                    return dst;
                }
            }
        }

        // ---------- Show / hide / position ----------

        void ShowFlyout(bool force = false)
        {
            if (session == null && !force) return;
            UpdateLayout();
            PlaceWindow(Visible);
            Redraw();
            if (!Visible) Show();
            Native.SendMessage(Handle, 0x86 /*WM_NCACTIVATE*/, (IntPtr)1, IntPtr.Zero);
            Native.SetWindowPos(Handle, (IntPtr)(-1) /*HWND_TOPMOST*/, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 | 0x0040);
            hideTimer.Stop();
            hideTimer.Start();
        }

        // Right above the volume indicator while it is visible, otherwise in its place; centered horizontally
        void PlaceWindow(bool animate)
        {
            var wa = Screen.PrimaryScreen.WorkingArea;
            int osdTop = wa.Bottom - S(OsdBottomMargin) - S(OsdHeight);
            int x = wa.Left + (wa.Width - W) / 2;
            targetY = OsdVisible() ? osdTop - S(Gap) - H : osdTop;

            if ((animate && Visible) || animTimer.Enabled)
            {
                Left = x;
                if (Top != targetY) animTimer.Start();
            }
            else
            {
                Location = new Point(x, targetY);
            }
        }

        void AnimStep()
        {
            int dy = targetY - Top;
            if (Math.Abs(dy) <= 1) { Top = targetY; animTimer.Stop(); return; }
            Top += Math.Sign(dy) * Math.Max(1, (int)Math.Ceiling(Math.Abs(dy) * 0.3));
        }

        void OnHideTick()
        {
            if (Bounds.Contains(Cursor.Position)) return; // stay open while the mouse is over it
            HideFlyout();
        }

        void HideFlyout()
        {
            hideTimer.Stop();
            animTimer.Stop();
            hover = -1;
            Hide();
            // Trim the memory footprint while hidden
            GC.Collect();
            GC.WaitForPendingFinalizers();
            Native.SetProcessWorkingSetSize(Native.GetCurrentProcess(), (IntPtr)(-1), (IntPtr)(-1));
        }

        // ---------- Mouse ----------

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int h = -1;
            for (int i = 0; i < 3; i++) if (btn[i].Contains(e.Location)) h = i;
            if (h != hover) { hover = h; Redraw(); }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (hover != -1) { hover = -1; Redraw(); }
            hideTimer.Stop();
            hideTimer.Start();
        }

        protected override async void OnMouseClick(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right) { HideFlyout(); return; }
            var sess = session;
            if (sess == null || e.Button != MouseButtons.Left) return;
            hideTimer.Stop();
            hideTimer.Start();
            try
            {
                if (btn[0].Contains(e.Location) && canPrev) await sess.TrySkipPreviousAsync();
                else if (btn[1].Contains(e.Location) && canPlay) await sess.TryTogglePlayPauseAsync();
                else if (btn[2].Contains(e.Location) && canNext) await sess.TrySkipNextAsync();
            }
            catch { }
        }

        // ---------- Drawing ----------

        static GraphicsPath RoundRect(RectangleF r, float rad)
        {
            float d = rad * 2;
            var p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        void Redraw()
        {
            if (IsHandleCreated) Invalidate();
        }

        // Text/icon item: drawn in white with WPF (DirectWrite); its alpha channel is used as a mask, tinted and blended in
        struct TextItem
        {
            public string Text; public Wpf.Typeface Face; public double Size; public Rectangle Rect; public Color Color; public bool Center;
            public TextItem(string t, Wpf.Typeface f, double sz, Rectangle r, Color c, bool center)
            { Text = t; Face = f; Size = sz; Rect = r; Color = c; Center = center; }
        }

        // Shapes (album art, hover background) with GDI+
        void DrawShapes(Graphics g)
        {
            // Fully transparent background: the Windows acrylic material and border show through
            g.Clear(Color.Transparent);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.None;

            var tr = ThumbRect();
            using (var path = RoundRect(tr, S(4)))
            {
                if (thumb != null)
                {
                    using (var tb = new TextureBrush(thumb))
                    {
                        tb.TranslateTransform(tr.X, tr.Y);
                        g.FillPath(tb, path);
                    }
                }
                else
                {
                    using (var br = new SolidBrush(Color.FromArgb(40, 255, 255, 255))) g.FillPath(br, path);
                }
            }

            bool[] en = ButtonsEnabled();
            for (int i = 0; i < 3; i++)
                if (hover == i && en[i])
                    using (var path = RoundRect(btn[i], S(4)))
                    using (var br = new SolidBrush(hoverFill))
                        g.FillPath(br, path);
        }

        Rectangle ThumbRect() { return new Rectangle(S(Pad), (H - S(Thumb)) / 2, S(Thumb), S(Thumb)); }

        bool[] ButtonsEnabled()
        {
            bool has = session != null;
            return new[] { has && canPrev, has && canPlay, has && canNext };
        }

        List<TextItem> BuildTextItems()
        {
            var items = new List<TextItem>();
            if (thumb == null) items.Add(new TextItem(((char)0xE8D6).ToString(), faceIcon, S(16), ThumbRect(), textDim, true));

            int x = S(Pad + Thumb + TextGap), tw = btn[0].Left - S(6) - x;
            if (artist.Length > 0)
            {
                items.Add(new TextItem(ShownTitle(), faceText, S(TextSize), new Rectangle(x, S(4), tw, S(20)), textMain, false));
                items.Add(new TextItem(artist, faceText, S(TextSize), new Rectangle(x, S(24), tw, S(20)), textSub, false));
            }
            else
            {
                items.Add(new TextItem(ShownTitle(), faceText, S(TextSize), new Rectangle(x, 0, tw, H), textMain, false));
            }

            string[] glyphs = { ((char)0xE892).ToString(), ((char)(playing ? 0xE769 : 0xE768)).ToString(), ((char)0xE893).ToString() };
            bool[] en = ButtonsEnabled();
            for (int i = 0; i < 3; i++)
                items.Add(new TextItem(glyphs[i], faceIcon, S(14), btn[i], en[i] ? textMain : disabled, true));
            return items;
        }

        Wpf.FormattedText MakeText(string text, Wpf.Typeface face, double size)
        {
            return new Wpf.FormattedText(text, System.Globalization.CultureInfo.CurrentUICulture,
                System.Windows.FlowDirection.LeftToRight, face, size, Wpf.Brushes.White, 1.0);
        }

        // Draws the text in white into a transparent buffer with WPF/DirectWrite like FluentFlyout (Ideal mode,
        // glyph shapes kept intact); the alpha channel is then used as a mask to blend the colored text into the bitmap.
        void DrawTexts(Bitmap bmp)
        {
            var items = BuildTextItems();
            // FormattedText defaults to Ideal mode; a transparent buffer gets grayscale antialiasing
            var dv = new Wpf.DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                foreach (var it in items)
                {
                    var ft = MakeText(it.Text, it.Face, it.Size);
                    ft.MaxLineCount = 1;
                    ft.Trimming = System.Windows.TextTrimming.CharacterEllipsis;
                    if (!it.Center) ft.MaxTextWidth = Math.Max(1, it.Rect.Width);
                    double px = it.Center ? it.Rect.X + (it.Rect.Width - ft.WidthIncludingTrailingWhitespace) / 2 : it.Rect.X;
                    // Snap the baseline to a whole pixel so the text stays sharp vertically
                    double top = it.Rect.Y + (it.Rect.Height - ft.Height) / 2;
                    double baseline = Math.Round(top + ft.Baseline);
                    if (it.Center) px = Math.Round(px);
                    dc.DrawText(ft, new System.Windows.Point(px, baseline - ft.Baseline));
                }
            }
            var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(W, H, 96, 96, Wpf.PixelFormats.Pbgra32);
            rtb.Render(dv);
            int stride = W * 4;
            var mask = new byte[stride * H];
            rtb.CopyPixels(mask, stride, 0);
            BlendMask(bmp, mask, stride, items);
        }

        void BlendMask(Bitmap bmp, byte[] m, int mStride, List<TextItem> items)
        {
            var full = new Rectangle(0, 0, W, H);
            var bd = bmp.LockBits(full, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            try
            {
                var b = new byte[bd.Stride * H];
                Marshal.Copy(bd.Scan0, b, 0, b.Length);

                foreach (var it in items)
                {
                    var r = Rectangle.Intersect(it.Rect, full);
                    float ia = it.Color.A / 255f;
                    for (int y = r.Top; y < r.Bottom; y++)
                    {
                        for (int x = r.Left; x < r.Right; x++)
                        {
                            int cov = m[y * mStride + x * 4 + 3]; // alpha of the white text = coverage
                            if (cov == 0) continue;
                            float c = cov / 255f * ia;
                            int bi = y * bd.Stride + x * 4;
                            float da = b[bi + 3] / 255f;
                            float oa = c + da * (1 - c);
                            if (oa <= 0) continue;
                            b[bi + 0] = (byte)Math.Min(255, (it.Color.B * c + b[bi + 0] * da * (1 - c)) / oa + 0.5f);
                            b[bi + 1] = (byte)Math.Min(255, (it.Color.G * c + b[bi + 1] * da * (1 - c)) / oa + 0.5f);
                            b[bi + 2] = (byte)Math.Min(255, (it.Color.R * c + b[bi + 2] * da * (1 - c)) / oa + 0.5f);
                            b[bi + 3] = (byte)Math.Min(255, oa * 255f + 0.5f);
                        }
                    }
                }
                Marshal.Copy(b, 0, bd.Scan0, b.Length);
            }
            finally { bmp.UnlockBits(bd); }
        }
    }

    // The split .winmd files in System32 don't match .NET's built-in WinRT awaiter,
    // so here is a small awaiter of our own for IAsyncOperation.
    static class WinRtAsync
    {
        public static Task<T> AsTaskLite<T>(this Windows.Foundation.IAsyncOperation<T> op)
        {
            var tcs = new TaskCompletionSource<T>();
            op.Completed = (o, st) =>
            {
                try
                {
                    if (st == Windows.Foundation.AsyncStatus.Completed) tcs.TrySetResult(o.GetResults());
                    else if (st == Windows.Foundation.AsyncStatus.Error) tcs.TrySetException(o.ErrorCode ?? new Exception("WinRT error"));
                    else tcs.TrySetCanceled();
                }
                catch (Exception ex) { tcs.TrySetException(ex); }
            };
            return tcs.Task;
        }

        public static System.Runtime.CompilerServices.TaskAwaiter<T> GetAwaiter<T>(this Windows.Foundation.IAsyncOperation<T> op)
        {
            return op.AsTaskLite().GetAwaiter();
        }
    }

    static class Native
    {
        public delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        public struct AccentPolicy { public int AccentState; public int AccentFlags; public uint GradientColor; public int AnimationId; }

        [StructLayout(LayoutKind.Sequential)]
        public struct WindowCompositionAttribData { public int Attribute; public IntPtr Data; public int SizeOfData; }

        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] public struct SIZE { public int CX, CY; }
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr CreateFont(int h, int w, int esc, int orient, int weight, uint italic, uint underline,
            uint strike, uint charset, uint outPrec, uint clipPrec, uint quality, uint pitch, string face);
        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        public static extern bool GetTextExtentPoint32(IntPtr hdc, string s, int c, out SIZE size);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int DrawText(IntPtr hdc, string s, int n, ref RECT rc, int flags);
        [DllImport("gdi32.dll")] public static extern int SetBkMode(IntPtr hdc, int mode);
        [DllImport("gdi32.dll")] public static extern uint SetTextColor(IntPtr hdc, uint color);

        // GDI font with grayscale antialiasing (ANTIALIASED_QUALITY); px = em height in pixels
        public static IntPtr MakeFont(string face, int px, int weight)
        {
            return CreateFont(-px, 0, 0, 0, weight, 0, 0, 0, 1 /*DEFAULT_CHARSET*/, 0, 0, 4 /*ANTIALIASED_QUALITY*/, 0, face);
        }
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc fn, IntPtr hMod, uint threadId);
        [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(IntPtr hhk);
        [DllImport("user32.dll")] public static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32.dll")] public static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll")] public static extern bool SetProcessWorkingSetSize(IntPtr proc, IntPtr min, IntPtr max);
        [DllImport("user32.dll")]
        public static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string cls, string title);
        [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] public static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttribData data);
        [DllImport("user32.dll")] public static extern int SetWindowRgn(IntPtr hWnd, IntPtr hRgn, bool redraw);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateRoundRectRgn(int x1, int y1, int x2, int y2, int w, int h);

        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hWnd);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr hDC);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr hObject);
        [DllImport("user32.dll")]
        static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, IntPtr pptDst, ref SIZE psize,
            IntPtr hdcSrc, ref POINT pptSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);

        [StructLayout(LayoutKind.Sequential)]
        public struct MARGINS { public int Left, Right, Top, Bottom; }
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
        [DllImport("dwmapi.dll")] public static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref MARGINS m);
        [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr w, IntPtr l);
        [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr hdc, int x, int y, int cx, int cy, IntPtr hdcSrc, int x1, int y1, int rop);

        // Copies a 32-bit ARGB bitmap to the window including its alpha channel; DWM shows acrylic where it is transparent
        public static void BlitBitmap(IntPtr hdc, Bitmap bmp)
        {
            IntPtr memDc = CreateCompatibleDC(hdc);
            IntPtr hBmp = bmp.GetHbitmap(Color.FromArgb(0));
            IntPtr old = SelectObject(memDc, hBmp);
            try { BitBlt(hdc, 0, 0, bmp.Width, bmp.Height, memDc, 0, 0, 0x00CC0020 /*SRCCOPY*/); }
            finally
            {
                SelectObject(memDc, old);
                DeleteObject(hBmp);
                DeleteDC(memDc);
            }
        }
    }
}
