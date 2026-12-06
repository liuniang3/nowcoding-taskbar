using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using System.Windows.Forms;
using Microsoft.Win32;

namespace NowCodingQuotaTray
{
    internal sealed class TaskbarPreferences
    {
        internal const int DefaultMinutes = 15;
        internal const int MinMinutes = 1, MaxMinutes = 1440, MinWidth = 158, MaxWidth = 660, MinHeight = 28, MaxHeight = 72;
        internal const int MinOpacity = 25, DefaultOpacity = 78;
        private static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NowCodingQuotaTray");
        private static readonly string PathName = Path.Combine(Folder, "taskbar-display.txt");
        internal readonly int Minutes, Width, Height, Position, Opacity;
        internal readonly bool ShowWeekly, ShowText;
        internal static TaskbarPreferences Default { get { return new TaskbarPreferences(DefaultMinutes, 300, 38, 100); } }

        internal TaskbarPreferences(int minutes, int width, int height, int position,
            int opacity = DefaultOpacity, bool showWeekly = true, bool showText = true)
        {
            Minutes = Math.Max(MinMinutes, Math.Min(MaxMinutes, minutes));
            Width = Math.Max(MinWidth, Math.Min(MaxWidth, width));
            Height = Math.Max(MinHeight, Math.Min(MaxHeight, height));
            Position = Math.Max(0, Math.Min(100, position));
            Opacity = Math.Max(MinOpacity, Math.Min(100, opacity));
            ShowWeekly = showWeekly;
            ShowText = showText;
        }

        internal static TaskbarPreferences Parse(string text)
        {
            var fields = text.Split(',');
            if (fields.Length != 4 && fields.Length != 7) return Default;
            var values = new int[fields.Length];
            for (int i = 0; i < fields.Length; i++)
                if (!int.TryParse(fields[i].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out values[i])) return Default;
            return fields.Length == 4 ? new TaskbarPreferences(values[0], values[1], values[2], values[3]) :
                new TaskbarPreferences(values[0], values[1], values[2], values[3], values[4], values[5] == 1, values[6] == 1);
        }

        internal string Serialize()
        {
            return string.Format(CultureInfo.InvariantCulture, "{0},{1},{2},{3},{4},{5},{6}",
                Minutes, Width, Height, Position, Opacity, ShowWeekly ? 1 : 0, ShowText ? 1 : 0);
        }

        internal static TaskbarPreferences Load()
        {
            try { if (File.Exists(PathName)) return Parse(File.ReadAllText(PathName)); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return Default;
        }

        internal void Save()
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(PathName, Serialize());
        }
    }

    internal sealed class TaskbarSettingsWindow : Form
    {
        private readonly NumericUpDown minutes;
        private readonly TrackBar position, width, height, opacity;
        private readonly CheckBox showWeekly, showText, startup;
        internal TaskbarPreferences Selected { get { return new TaskbarPreferences((int)minutes.Value, width.Value, height.Value,
            position.Value, opacity.Value, showWeekly.Checked, showText.Checked); } }
        internal bool StartAtLogin { get { return startup.Checked; } }

        internal TaskbarSettingsWindow(TaskbarPreferences initial, bool? startAtLogin, Action<TaskbarPreferences> preview)
        {
            Text = "Now Coding · 任务栏与刷新设置";
            ClientSize = new Size(425, 397);
            Font = new Font("Microsoft YaHei UI", 9f);
            BackColor = Style.Background; ForeColor = Style.Ink;
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = ShowInTaskbar = false;
            AutoScaleMode = AutoScaleMode.Dpi;
            Put("位置", 16, 15, 75);
            position = new TrackBar { Minimum = 0, Maximum = 100, Value = initial.Position, TickFrequency = 25, AccessibleName = "在任务栏空位中的位置" };
            position.SetBounds(97, 11, 306, 37);
            Controls.Add(position);
            Put("靠应用按钮", 97, 49, 145);
            var nearTray = Put("靠通知区", 265, 49, 137);
            nearTray.TextAlign = ContentAlignment.MiddleRight;

            width = Slider("宽度", initial.Width, TaskbarPreferences.MinWidth, TaskbarPreferences.MaxWidth, 100, 87);
            height = Slider("高度", initial.Height, TaskbarPreferences.MinHeight, TaskbarPreferences.MaxHeight, 10, 120);
            var widthLabel = Put(initial.Width + " px", 356, 87, 53);
            var heightLabel = Put(initial.Height + " px", 356, 120, 53);
            minutes = Number("刷新间隔", initial.Minutes, TaskbarPreferences.MinMinutes, TaskbarPreferences.MaxMinutes, "分钟（1–1440）", 153);
            opacity = Slider("背景不透明度", initial.Opacity, TaskbarPreferences.MinOpacity, 100, 15, 193);
            var percent = Put(initial.Opacity + "%", 356, 193, 48);
            Put("显示内容", 16, 236, 80);
            showWeekly = new CheckBox { Text = "显示周额度", Checked = initial.ShowWeekly, AutoSize = true, Location = new Point(111, 239) };
            showText = new CheckBox { Text = "显示文字", Checked = initial.ShowText, AutoSize = true, Location = new Point(247, 239) };
            Controls.AddRange(new Control[] { showWeekly, showText });
            Put("启动", 16, 269, 80);
            startup = new CheckBox { Text = "开机自启（登录 Windows 后启动）", Checked = startAtLogin == true,
                Enabled = startAtLogin.HasValue, AutoSize = true, Location = new Point(111, 272) };
            Controls.Add(startup);
            var note = Put("横条只占任务栏空位；关闭文字后仍可悬停查看。", 16, 311, 387);
            note.ForeColor = Style.Muted;
            var reset = Style.Button("默认值"); reset.SetBounds(16, 352, 80, 29);
            reset.Click += delegate {
                var standard = TaskbarPreferences.Default;
                width.Value = standard.Width; height.Value = standard.Height; minutes.Value = standard.Minutes; position.Value = standard.Position;
                opacity.Value = standard.Opacity; showWeekly.Checked = standard.ShowWeekly; showText.Checked = standard.ShowText;
                startup.Checked = false;
            };
            var cancel = Style.Button("取消"); cancel.DialogResult = DialogResult.Cancel; cancel.SetBounds(231, 352, 77, 29);
            var save = Style.Button("保存", true); save.DialogResult = DialogResult.OK; save.SetBounds(317, 352, 84, 29);
            Controls.AddRange(new Control[] { reset, cancel, save });
            AcceptButton = save; CancelButton = cancel;
            position.ValueChanged += delegate { preview(Selected); };
            width.ValueChanged += delegate { widthLabel.Text = width.Value + " px"; preview(Selected); };
            height.ValueChanged += delegate { heightLabel.Text = height.Value + " px"; preview(Selected); };
            opacity.ValueChanged += delegate { percent.Text = opacity.Value + "%"; preview(Selected); };
            showWeekly.CheckedChanged += delegate { preview(Selected); };
            showText.CheckedChanged += delegate { preview(Selected); };
        }

        private Label Put(string name, int left, int top, int width)
        {
            var label = Style.Label(name);
            label.SetBounds(left, top, width, 24);
            Controls.Add(label); return label;
        }

        private NumericUpDown Number(string name, int value, int low, int high, string units, int top)
        {
            Put(name, 16, top, 79);
            var field = new NumericUpDown { AccessibleName = name, Minimum = low, Maximum = high, Value = value };
            field.SetBounds(98, top, 102, 24); Controls.Add(field);
            Put(units, 209, top, 185).ForeColor = Style.Muted;
            return field;
        }

        private TrackBar Slider(string name, int value, int low, int high, int ticks, int top)
        {
            Put(name, 16, top, 94);
            var field = new TrackBar { Minimum = low, Maximum = high, Value = value, TickFrequency = ticks,
                SmallChange = 1, LargeChange = Math.Max(1, ticks / 2), AccessibleName = name };
            field.SetBounds(111, top - 5, 233, 34);
            Controls.Add(field);
            return field;
        }
    }

    internal sealed class TaskbarSlot
    {
        internal readonly Rectangle Bounds;
        internal readonly int Dpi;
        internal readonly IntPtr Shell;
        internal TaskbarSlot(Rectangle bounds, int dpi, IntPtr shell) { Bounds = bounds; Dpi = dpi; Shell = shell; }
    }

    internal sealed class TaskbarSpace
    {
        private readonly Rectangle bar, screen;
        private readonly int leftOccupied, notificationStart, dpi;
        private readonly IntPtr shell;

        internal TaskbarSpace(Rectangle bar, Rectangle screen, int leftOccupied, int notificationStart, int dpi, IntPtr shell)
        {
            this.bar = bar; this.screen = screen; this.leftOccupied = leftOccupied;
            this.notificationStart = notificationStart; this.dpi = dpi; this.shell = shell;
        }

        internal TaskbarSlot Fit(TaskbarPreferences desired)
        {
            var bounds = TaskbarDock.Position(bar, screen, leftOccupied, notificationStart, dpi, desired);
            return bounds.IsEmpty ? null : new TaskbarSlot(bounds, dpi, shell);
        }
    }

    // This positions an independent, non-activating window in unused taskbar space.
    // It does not add a shell band, reparent anything to Explorer, or modify taskbar settings.
    internal static class TaskbarDock
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect
        {
            internal int Left, Top, Right, Bottom;
            internal Rectangle Rectangle { get { return System.Drawing.Rectangle.FromLTRB(Left, Top, Right, Bottom); } }
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string className, string windowName);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, string title);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out NativeRect bounds);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
        [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr window);
        [DllImport("user32.dll")] private static extern bool SetProcessDpiAwarenessContext(IntPtr context);
        [DllImport("user32.dll")] private static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point point);
        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, uint type);

        private static readonly IntPtr TopMost = new IntPtr(-1);
        private const uint PlaceWithoutActivation = 0x0010 | 0x0200;
        private const uint NoMoveOrResize = 0x0001 | 0x0002;

        internal static void EnableDpi()
        {
            try { if (SetProcessDpiAwarenessContext(new IntPtr(-4))) return; }
            catch (EntryPointNotFoundException) { }
            SetProcessDPIAware();
        }

        internal static int Px(double size, int dpi) { return (int)Math.Round(size * dpi / 96.0); }

        internal static Rectangle Position(Rectangle bar, Rectangle screen, int leftOccupied, int rightOccupied, int dpi, TaskbarPreferences desired)
        {
            var visible = Rectangle.Intersect(bar, screen);
            if (visible.Width <= visible.Height || visible.Height < Px(28, dpi) || visible.Height < bar.Height - Px(4, dpi) ||
                leftOccupied <= bar.Left || rightOccupied > bar.Right || rightOccupied <= leftOccupied) return Rectangle.Empty;

            int gap = Px(6, dpi);
            int free = rightOccupied - leftOccupied - gap * 2;
            int width = Math.Min(Px(desired.Width, dpi), free);
            if (width < Px(TaskbarPreferences.MinWidth, dpi)) return Rectangle.Empty;
            int height = Math.Min(Px(desired.Height, dpi), visible.Height - Px(6, dpi));
            int left = leftOccupied + gap + (int)Math.Round((free - width) * desired.Position / 100.0);
            return new Rectangle(left, visible.Top + (visible.Height - height) / 2, width, height);
        }

        internal static TaskbarSpace Read(int ownProcess)
        {
            try
            {
                var shell = FindWindow("Shell_TrayWnd", null);
                if (shell == IntPtr.Zero || !IsWindowVisible(shell)) return null;
                var notify = FindWindowEx(shell, IntPtr.Zero, "TrayNotifyWnd", null);
                NativeRect barRect, notifyRect;
                if (notify == IntPtr.Zero || !GetWindowRect(shell, out barRect) || !GetWindowRect(notify, out notifyRect)) return null;
                var bar = barRect.Rectangle;
                var screen = Screen.FromRectangle(bar).Bounds;
                var visible = Rectangle.Intersect(bar, screen);
                if (visible.Height < 24 || visible.Height < bar.Height - 5 || notifyRect.Left <= bar.Left || notifyRect.Top >= bar.Bottom) return null;
                if (FullScreenCovers(shell, screen, ownProcess)) return null;

                int dpi = (int)GetDpiForWindow(shell);
                if (dpi <= 0) dpi = 96;
                var root = AutomationElement.FromHandle(shell);
                var frame = root.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "TaskbarFrame"));
                if (frame == null) return null;
                var cache = new CacheRequest { AutomationElementMode = AutomationElementMode.None, TreeScope = TreeScope.Element };
                cache.Add(AutomationElement.BoundingRectangleProperty);
                cache.Add(AutomationElement.IsOffscreenProperty);
                int occupied = bar.Left;
                using (cache.Activate())
                {
                    var buttons = frame.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));
                    foreach (AutomationElement button in buttons)
                    {
                        var bounds = button.Cached.BoundingRectangle;
                        if (button.Cached.IsOffscreen || bounds.IsEmpty || bounds.Width < 1 || bounds.Height < 1 ||
                            bounds.Top >= bar.Bottom || bounds.Bottom <= bar.Top || bounds.Right <= bar.Left) continue;
                        occupied = Math.Max(occupied, (int)Math.Ceiling(Math.Min(bar.Right, bounds.Right)));
                    }
                }

                return new TaskbarSpace(bar, screen, occupied, notifyRect.Left, dpi, shell);
            }
            catch (ElementNotAvailableException) { return null; } // Explorer may have rebuilt the XAML taskbar.
            catch (COMException) { return null; }
            catch (InvalidOperationException) { return null; }
            catch (ArgumentException) { return null; }
        }

        private static bool FullScreenCovers(IntPtr shell, Rectangle screen, int ownProcess)
        {
            var foreground = GetForegroundWindow();
            if (foreground == IntPtr.Zero || foreground == shell) return false;
            uint process;
            GetWindowThreadProcessId(foreground, out process);
            if (process == ownProcess) return false;
            NativeRect bounds;
            if (!GetWindowRect(foreground, out bounds)) return false;
            const int tolerance = 2;
            return bounds.Left <= screen.Left + tolerance && bounds.Right >= screen.Right - tolerance &&
                bounds.Top <= screen.Top + tolerance && bounds.Bottom >= screen.Bottom - tolerance;
        }

        internal static void Place(Form strip, TaskbarSlot slot)
        {
            if (slot == null) { if (strip.Visible) strip.Hide(); return; }
            var bounds = slot.Bounds;
            if (!strip.Visible)
            {
                strip.Bounds = bounds;
                strip.Show();
                SetWindowPos(strip.Handle, TopMost, bounds.X, bounds.Y, bounds.Width, bounds.Height, PlaceWithoutActivation);
            }
            else if (strip.Bounds != bounds)
                SetWindowPos(strip.Handle, TopMost, bounds.X, bounds.Y, bounds.Width, bounds.Height, PlaceWithoutActivation);
            else
            {
                // Raise only when the shell itself has moved in front. Do not interrupt menus or full-screen apps.
                var over = WindowFromPoint(new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2));
                if (over == slot.Shell || (over != IntPtr.Zero && GetAncestor(over, 2) == slot.Shell))
                    SetWindowPos(strip.Handle, TopMost, 0, 0, 0, 0, NoMoveOrResize | PlaceWithoutActivation);
            }
        }

        internal static bool LightTheme()
        {
            try
            {
                return Convert.ToInt32(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 1)) != 0;
            }
            catch { return true; }
        }
    }

    internal sealed class TaskbarStrip : Form
    {
        private readonly Font strong = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold);
        private readonly Font regular = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Regular);
        private readonly ToolTip hint = new ToolTip { InitialDelay = 350, AutoPopDelay = 7000 };
        private readonly Timer singleClick = new Timer();
        private TaskbarPreferences preferences = TaskbarPreferences.Default;
        private Snapshot value;
        private bool stale, configured, busy, light, perPixelAlpha;
        private int dpi = 96;

        internal event Action DetailsRequested, RefreshRequested;

        internal TaskbarStrip()
        {
            Text = "Now Coding 任务栏进度条";
            AccessibleName = Text;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            AutoScaleMode = AutoScaleMode.None;
            TopMost = true;
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw |
                ControlStyles.StandardClick | ControlStyles.StandardDoubleClick, true);
            singleClick.Tick += (s, e) => ShowDetails();
            MouseDown += (s, e) => { if (e.Button != MouseButtons.Left || e.Clicks == 2) singleClick.Stop(); };
            MouseClick += (s, e) => {
                if (e.Button != MouseButtons.Left || e.Clicks != 1) return;
                // Windows delivers the first click of a double-click as a single click.
                // Only open details once the system double-click window has passed.
                if (singleClick.Enabled) ShowDetails(); // two separate clicks outside the double-click area
                singleClick.Interval = Math.Max(1, SystemInformation.DoubleClickTime);
                singleClick.Start();
            };
            MouseDoubleClick += (s, e) => {
                if (e.Button != MouseButtons.Left) return;
                singleClick.Stop();
                if (RefreshRequested != null) RefreshRequested();
            };
            light = TaskbarDock.LightTheme();
        }

        private void ShowDetails()
        {
            singleClick.Stop();
            if (Visible && DetailsRequested != null) DetailsRequested();
        }

        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            get { var result = base.CreateParams; result.ExStyle |= 0x08000000 | 0x00000080; return result; } // no activate, tool window
        }
        protected override void WndProc(ref Message message)
        {
            if (message.Msg == 0x0021) { message.Result = new IntPtr(3); return; } // MA_NOACTIVATE
            base.WndProc(ref message);
        }

        protected override void OnHandleCreated(EventArgs args)
        {
            base.OnHandleCreated(args);
            perPixelAlpha = TaskbarGlass.TryEnable(Handle);
            ResizeRegion();
            ApplyOpacity();
        }

        protected override void OnSizeChanged(EventArgs args)
        {
            base.OnSizeChanged(args);
            ResizeRegion();
        }

        private void ResizeRegion()
        {
            if (!IsHandleCreated || Width <= 0 || Height <= 0) return;
            using (var outline = Rounded(new RectangleF(0, 0, Width, Height), P(9)))
            {
                var old = Region;
                Region = new Region(outline);
                if (old != null) old.Dispose();
            }
        }

        internal void PlaceAt(TaskbarSlot slot)
        {
            if (slot != null && dpi != slot.Dpi) { dpi = slot.Dpi; ResizeRegion(); Invalidate(); }
            TaskbarDock.Place(this, slot);
        }

        internal void SetAppearance(TaskbarPreferences desired)
        {
            if (desired == preferences) return;
            preferences = desired;
            if (IsHandleCreated) ApplyOpacity();
            Invalidate();
        }

        private void ApplyOpacity() { Opacity = perPixelAlpha ? 1.0 : preferences.Opacity / 100.0; }

        internal void SetData(Snapshot snapshot, bool bound, bool loading, bool old, bool example, int minutes, string error)
        {
            value = snapshot; stale = old; configured = bound; busy = loading;
            light = TaskbarDock.LightTheme();
            string description = example ? "Now Coding · 示例数据" : "Now Coding 订阅额度";
            if (value != null)
            {
                if (value.Day != null) description += "\n日剩 " + TotalText(value.Day);
                if (value.Week != null) description += "\n周剩 " + TotalText(value.Week);
                if (value.Week != null && value.SomeWeeksUncapped) description += "\n周额度仅合计有周限的套餐。";
                if (!example) description += "\n" + (stale ? "上次成功 " : "已更新 ") + Style.When(value.CapturedAt, "MM-dd HH:mm");
            }
            if (error != null) description += "\n" + error;
            description += "\n单击查看 · 双击刷新";
            if (!example) description += "\n每 " + minutes + " 分钟刷新 · 右键可修改";
            AccessibleDescription = description;
            hint.SetToolTip(this, description);
            Invalidate();
        }

        private int P(double n) { return TaskbarDock.Px(n, dpi); }
        private static string TotalText(Allowance allowance) { return Style.Money(allowance.Remaining) + " / " + Style.Money(allowance.Limit); }
        private Color TextColor { get { return light ? Color.FromArgb(29, 50, 71) : Style.Ink; } }
        private Color TrackColor { get { return light ? Color.FromArgb(175, 199, 218) : Color.FromArgb(83, 102, 118); } }
        private Color Accent(Allowance a, bool week)
        {
            if (!light) return Style.Accent(a, week, stale);
            return stale ? Color.FromArgb(100, 119, 139) : a.Ratio <= .15f ? Color.FromArgb(172, 48, 38)
                : week ? Color.FromArgb(145, 87, 17) : Color.FromArgb(7, 115, 85);
        }

        protected override void OnPaintBackground(PaintEventArgs args) { } // Draw one premultiplied surface.

        protected override void OnPaint(PaintEventArgs args)
        {
            if (Width <= 0 || Height <= 0) return;
            if (perPixelAlpha)
            {
                using (var frame = new Bitmap(Width, Height, PixelFormat.Format32bppPArgb))
                {
                    frame.SetResolution(dpi, dpi);
                    using (var painter = Graphics.FromImage(frame)) PaintStrip(painter, (int)Math.Round(2.55 * preferences.Opacity));
                    if (TaskbarGlass.CopyPixels(args.Graphics, frame)) return;
                }
            }
            PaintStrip(args.Graphics, 255);
        }

        private void PaintStrip(Graphics g, int opacity)
        {
            var panel = light ? Color.FromArgb(233, 244, 251) : Color.FromArgb(28, 38, 49);
            g.Clear(Color.Transparent);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            // Outside the rounded path remains fully transparent, not a second window backdrop.
            var edge = light ? Color.FromArgb(95, 135, 167, 190) : Color.FromArgb(91, 119, 158, 182);
            using (var card = Rounded(new RectangleF(.5f, .5f, Width - 1, Height - 1), P(9)))
            using (var tint = new SolidBrush(Color.FromArgb(opacity, panel)))
            using (var pen = new Pen(edge))
            {
                g.FillPath(tint, card);
                g.DrawPath(pen, card);
            }
            var day = value == null ? null : value.Day;
            var week = value == null || !preferences.ShowWeekly ? null : value.Week;
            if (day == null && week == null)
            {
                if (preferences.ShowText)
                {
                    var label = value == null ? (busy ? "Now Coding · 正在读取…" : configured ? "Now Coding · 点此查看状态" : "Now Coding · 点击绑定")
                        : value.Plans.Count == 0 ? "Now Coding · 无生效订阅" : preferences.ShowWeekly ? "Now Coding · 套餐未设日／周上限" : "Now Coding · 套餐未设日限";
                    Draw(g, label, strong, Rectangle.Inflate(ClientRectangle, -P(8), 0), TextColor, StringAlignment.Center);
                }
                else Bar(g, new RectangleF(P(10), (Height - P(7)) / 2f, Width - P(20), P(7)), 0, TrackColor);
            }
            else if (day != null && week != null)
            {
                int middle = Height / 2;
                Row(g, day, false, P(2), middle - P(2));
                Row(g, week, true, middle, Height - middle - P(2));
            }
            else Row(g, day ?? week, day == null, P(2), Height - P(4));
        }

        private void Row(Graphics g, Allowance allowance, bool weekly, int top, int height)
        {
            int left = P(10), labelWidth = P(31), amountRight = Width - P(10), barStart = left + labelWidth + P(3);
            var color = Accent(allowance, weekly);
            int thickness = Math.Max(4, Math.Min(P(height >= P(24) ? 10 : 7), height - P(3)));
            var barY = top + (height - thickness) / 2f;
            if (!preferences.ShowText)
            {
                Bar(g, new RectangleF(left, barY, amountRight - left, thickness), allowance.Ratio, color);
                return;
            }
            // Keep the horizontal bar dominant: only the remaining amount goes on the strip.
            // The exact remaining / total pair is always available on hover and in details.
            var maxAmountWidth = Math.Min(P(90), Width / 4);
            var text = Style.Money(allowance.Remaining);
            int measure = MeasureAmount(g, text);
            if (measure > maxAmountWidth)
            {
                decimal remaining = allowance.Remaining;
                text = remaining >= 10000m ? "¥" + (remaining / 10000m).ToString("0.#", CultureInfo.InvariantCulture) + "万"
                    : "¥" + remaining.ToString("0.#", CultureInfo.InvariantCulture);
                measure = MeasureAmount(g, text);
            }
            int amountWidth = Math.Min(measure, maxAmountWidth);
            int amountStart = amountRight - amountWidth;
            int barWidth = Math.Max(1, amountStart - barStart - P(7));
            Draw(g, weekly ? "周剩" : "日剩", strong, new Rectangle(left, top, labelWidth, height), TextColor, StringAlignment.Near);
            Bar(g, new RectangleF(barStart, barY, barWidth, thickness), allowance.Ratio, color);
            Draw(g, text, regular, new Rectangle(amountStart, top, amountWidth, height), color, StringAlignment.Far);
        }

        private int MeasureAmount(Graphics g, string text)
        {
            return (int)Math.Ceiling(g.MeasureString(text, regular, 2000, StringFormat.GenericTypographic).Width) + P(5);
        }

        private void Bar(Graphics g, RectangleF bounds, float ratio, Color color)
        {
            using (var track = Rounded(bounds, bounds.Height / 2))
            using (var brush = new SolidBrush(Color.FromArgb(light ? 155 : 178, TrackColor))) g.FillPath(brush, track);
            float w = bounds.Width * ratio;
            if (w < 1) return;
            var fill = new RectangleF(bounds.X, bounds.Y, w, bounds.Height);
            var highlight = Color.FromArgb((color.R * 5 + 255) / 6, (color.G * 5 + 255) / 6, (color.B * 5 + 255) / 6);
            using (var tip = Rounded(fill, fill.Height / 2))
            using (var brush = new LinearGradientBrush(fill, highlight, color, LinearGradientMode.Vertical)) g.FillPath(brush, tip);
        }

        private static GraphicsPath Rounded(RectangleF box, float radius)
        {
            var path = new GraphicsPath();
            var d = Math.Min(Math.Min(radius * 2, box.Width), box.Height);
            if (d < 1) { path.AddRectangle(box); return path; }
            path.AddArc(box.Left, box.Top, d, d, 180, 90);
            path.AddArc(box.Right - d, box.Top, d, d, 270, 90);
            path.AddArc(box.Right - d, box.Bottom - d, d, d, 0, 90);
            path.AddArc(box.Left, box.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        private static void Draw(Graphics g, string text, Font font, Rectangle bounds, Color color, StringAlignment align)
        {
            using (var brush = new SolidBrush(color))
            using (var format = new StringFormat(StringFormat.GenericTypographic) { Alignment = align, LineAlignment = StringAlignment.Center,
                Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                g.DrawString(text, font, brush, bounds, format);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { singleClick.Dispose(); strong.Dispose(); regular.Dispose(); hint.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
