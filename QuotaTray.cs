using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace NowCodingQuotaTray
{
    internal static class Style
    {
        internal static readonly Color Background = Color.FromArgb(25, 27, 32);
        internal static readonly Color Card = Color.FromArgb(33, 37, 44);
        internal static readonly Color Ink = Color.FromArgb(242, 245, 249);
        internal static readonly Color Muted = Color.FromArgb(168, 181, 193);
        internal static readonly Color Track = Color.FromArgb(62, 69, 82);
        internal static readonly Color Mint = Color.FromArgb(79, 220, 170);
        internal static readonly Color Amber = Color.FromArgb(247, 195, 99);
        internal static readonly Color Low = Color.FromArgb(254, 125, 109);
        internal static Color Accent(Allowance allowance, bool weekly, bool stale)
        {
            return stale ? Muted : allowance.Ratio <= 0.15f ? Low : weekly ? Amber : Mint;
        }
        internal static string Money(decimal amount) { return "¥" + amount.ToString("#,0.##", CultureInfo.InvariantCulture); }
        internal static string When(DateTimeOffset time, string format) { return time.ToOffset(TimeSpan.FromHours(8)).ToString(format, CultureInfo.InvariantCulture); }
        internal static Label Label(string text, bool bold = false, Color? ink = null, float size = 9f)
        {
            return new Label { Text = text, ForeColor = ink ?? Ink, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font("Microsoft YaHei UI", size, bold ? FontStyle.Bold : FontStyle.Regular) };
        }
        internal static Button Button(string text, bool primary = false)
        {
            var button = new Button { Text = text, FlatStyle = FlatStyle.Flat, ForeColor = primary ? Color.FromArgb(18, 37, 30) : Ink,
                BackColor = primary ? Mint : Card, Margin = new Padding(0), Cursor = Cursors.Hand };
            button.FlatAppearance.BorderColor = primary ? Mint : Track;
            button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(122, 238, 194) : Track;
            return button;
        }
    }

    internal sealed class Strip : Control
    {
        private readonly float ratio;
        private readonly Color accent;

        internal Strip(float ratio, Color accent)
        {
            this.ratio = ratio; this.accent = accent;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        }
        protected override void OnPaint(PaintEventArgs args)
        {
            using (var track = new SolidBrush(Style.Track)) args.Graphics.FillRectangle(track, ClientRectangle);
            using (var fill = new SolidBrush(accent)) args.Graphics.FillRectangle(fill, 0, 0, Width * ratio, Height);
        }
    }

    internal sealed class QuotaWindow : Form
    {
        private readonly Label sub;
        private readonly Label status;
        private readonly FlowLayoutPanel body;
        private readonly Button details;
        private readonly Button action;
        private bool expanded;
        private bool increase;
        private Point? anchor;
        private const int PanelWidth = 456;
        private const int SectionWidth = PanelWidth - 45;

        internal QuotaWindow(Action refresh, Action bind, ContextMenuStrip menu)
        {
            Text = "Now Coding 订阅额度";
            Font = new Font("Microsoft YaHei UI", 9f);
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            AutoScaleMode = AutoScaleMode.Dpi;
            BackColor = Style.Background;
            Padding = new Padding(12);
            ClientSize = new Size(PanelWidth, 162);

            var head = new Panel { Dock = DockStyle.Top, Height = 51 };
            var title = Style.Label("Now Coding 订阅额度", true, null, 14f);
            title.SetBounds(0, 0, 365, 28);
            sub = Style.Label("", false, Style.Muted);
            sub.SetBounds(0, 29, 397, 18);
            var close = Style.Button("×");
            close.AccessibleName = "收起额度面板";
            close.SetBounds(407, 0, 25, 25);
            close.Click += delegate { Hide(); };
            head.Controls.AddRange(new Control[] { title, sub, close });

            body = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, FlowDirection = FlowDirection.TopDown,
                WrapContents = false, Padding = new Padding(0), Margin = new Padding(0) };

            var foot = new Panel { Dock = DockStyle.Bottom, Height = 43 };
            status = Style.Label("", false, Style.Muted, 8.5f);
            status.SetBounds(0, 23, 432, 20);
            details = Style.Button("套餐明细");
            details.SetBounds(0, 1, 91, 23);
            details.Click += delegate { expanded = !expanded; if (ToggleDetails != null) ToggleDetails(); };
            action = Style.Button("刷新", true);
            action.SetBounds(323, 1, 109, 23);
            action.Click += delegate { if (increase) bind(); else refresh(); };
            var options = Style.Button("设置 ▾");
            options.SetBounds(238, 1, 77, 23);
            options.Click += delegate { menu.Show(options, new Point(0, options.Height)); };
            foot.Controls.AddRange(new Control[] { details, options, action, status });

            Controls.Add(body);
            Controls.Add(foot);
            Controls.Add(head);
        }

        internal event Action ToggleDetails;

        protected override void OnFormClosing(FormClosingEventArgs args)
        {
            if (args.CloseReason == CloseReason.UserClosing) { args.Cancel = true; Hide(); }
            base.OnFormClosing(args);
        }

        internal void OpenAt(Point location)
        {
            anchor = location;
            Reposition();
            Show();
            Reposition();
            Activate();
        }

        private void Reposition()
        {
            if (!anchor.HasValue) return;
            var cursor = anchor.Value;
            var area = Screen.FromPoint(cursor).WorkingArea;
            int x = Math.Max(area.Left + 8, Math.Min(area.Right - Width - 8, cursor.X + 24 - Width));
            int y = cursor.Y < area.Top ? area.Top + 8 : Math.Max(area.Top + 8, Math.Min(area.Bottom - Height - 8, cursor.Y - Height - 8));
            Location = new Point(x, y);
        }

        internal void UpdateContent(Snapshot snapshot, bool configured, bool busy, bool demo, bool stale, int minutes, string problem)
        {
            increase = !configured && !demo;
            sub.Text = demo ? "示例数据 · 未连接 Now Coding" :
                (snapshot == null ? "仅显示订阅" : snapshot.Plans.Count + " 个生效套餐") + " · 每 " + minutes + " 分钟同步";
            details.Visible = snapshot != null && snapshot.Plans.Count > 0;
            details.Text = expanded ? "收起明细" : "套餐明细";
            action.Text = increase ? "绑定 Key" : busy ? "读取中…" : "立即刷新";
            action.Enabled = !busy;
            status.Text = problem ?? (busy ? "正在读取订阅…" : snapshot == null ? "只读查询 · 不调用模型" : (stale ? "历史数据 · " : "更新 ") + Style.When(snapshot.CapturedAt, "MM-dd HH:mm:ss") + "（北京时间）");
            status.ForeColor = problem != null ? Style.Amber : Style.Muted;

            body.SuspendLayout();
            foreach (Control old in body.Controls.Cast<Control>().ToArray()) old.Dispose();
            if (snapshot == null)
                AddNote(configured ? "还没有成功读取到订阅数据。" : "点「绑定 Key」，填入系统访问令牌和用户 ID。", 40);
            else if (snapshot.Plans.Count == 0)
                AddNote("此账号当前没有生效的 Now Coding 订阅。", 40);
            else
            {
                if (snapshot.Day != null) AddBar(body, SectionWidth, "日额度", snapshot.Day, false, stale, 0);
                if (snapshot.Week != null) AddBar(body, SectionWidth, "周额度", snapshot.Week, true, stale, 0);
                if (snapshot.Day == null && snapshot.Week == null) AddNote("生效套餐未设日限或周限。", 26);
                else if (snapshot.Week != null && snapshot.SomeWeeksUncapped) AddNote("周额度仅合计设有周限的套餐。", 21);
                if (snapshot.Day != null && snapshot.SomeDaysUncapped) AddNote("日额度仅合计设有日限的套餐。", 21);
                if (expanded)
                    foreach (Plan plan in snapshot.Plans) AddPlan(plan, stale);
            }
            body.ResumeLayout(true);
            int content = body.Controls.Cast<Control>().Sum(c => c.Height + c.Margin.Vertical);
            var screen = anchor.HasValue ? Screen.FromPoint(anchor.Value) : Screen.PrimaryScreen;
            int height = 51 + 43 + Padding.Vertical + 4 + Math.Max(38, content);
            ClientSize = new Size(PanelWidth, Math.Min(height, Math.Min(578, screen.WorkingArea.Height - 20)));
            Reposition();
        }

        private void AddNote(string text, int height)
        {
            var label = Style.Label(text, false, Style.Muted);
            label.SetBounds(0, 0, SectionWidth, height);
            label.Margin = new Padding(0, 0, 0, 2);
            body.Controls.Add(label);
        }

        private static int AddBar(Control parent, int width, string scope, Allowance value, bool weekly, bool stale, int y)
        {
            var row = new Panel { Width = width, Height = value.Reset.HasValue ? 48 : 32, Top = y,
                Margin = new Padding(0, 0, 0, 5), Padding = new Padding(0) };
            Color accent = Style.Accent(value, weekly, stale);
            var label = Style.Label(scope, true);
            label.SetBounds(0, 0, 77, 20);
            var amount = Style.Label("剩 " + Style.Money(value.Remaining) + " / " + Style.Money(value.Limit), true, accent);
            amount.TextAlign = ContentAlignment.MiddleRight;
            amount.SetBounds(79, 0, width - 79, 20);
            var bar = new Strip(value.Ratio, accent) { AccessibleName = scope + " " + amount.Text };
            bar.SetBounds(0, 23, width, 6);
            row.Controls.AddRange(new Control[] { label, amount, bar });
            if (value.Reset.HasValue)
            {
                var next = Style.Label("下次重置  " + Style.When(value.Reset.Value, "MM-dd HH:mm"), false, Style.Muted, 8.25f);
                next.SetBounds(0, 30, width, 18);
                row.Controls.Add(next);
            }
            parent.Controls.Add(row);
            return row.Height;
        }

        private void AddPlan(Plan plan, bool stale)
        {
            const int inset = 9;
            var card = new Panel { Width = SectionWidth, BackColor = Style.Card, Margin = new Padding(0, 3, 0, 4) };
            var label = Style.Label(plan.Name, true);
            label.SetBounds(inset, 4, 238, 21);
            var priority = Style.Label("优先级 " + plan.Priority.ToString(CultureInfo.InvariantCulture), false, Style.Muted, 8.25f);
            priority.TextAlign = ContentAlignment.MiddleRight;
            priority.SetBounds(245, 4, SectionWidth - 245 - inset, 21);
            card.Controls.AddRange(new Control[] { label, priority });
            var rows = new Panel { Left = inset, Top = 26, Width = SectionWidth - 2 * inset };
            int y = 0;
            if (plan.Day != null) y += AddBar(rows, rows.Width, "日额度", plan.Day, false, stale, y) + 2;
            if (plan.Week != null) y += AddBar(rows, rows.Width, "周额度", plan.Week, true, stale, y) + 2;
            if (y == 0)
            {
                var note = Style.Label("未设日限或周限", false, Style.Muted);
                note.SetBounds(0, 0, rows.Width, 20);
                rows.Controls.Add(note); y = 20;
            }
            if (plan.Expires.HasValue)
            {
                var expiry = Style.Label("到期  " + Style.When(plan.Expires.Value, "MM-dd HH:mm"), false, Style.Muted, 8.25f);
                expiry.SetBounds(0, y, rows.Width, 17);
                rows.Controls.Add(expiry); y += 17;
            }
            rows.Height = y;
            card.Height = y + rows.Top + 6;
            card.Controls.Add(rows);
            body.Controls.Add(card);
        }
    }

    internal sealed class BindWindow : Form
    {
        private readonly TextBox token;
        private readonly TextBox userId;
        private readonly Label status;
        private readonly Button save;
        private readonly Button cancel;
        private readonly Button pasteId;
        private readonly Button pasteToken;
        private readonly HttpClient client;
        private readonly Connection current;
        private bool testing;
        internal Connection Saved { get; private set; }
        internal Snapshot Initial { get; private set; }

        internal BindWindow(HttpClient client, Connection current)
        {
            this.client = client; this.current = current;
            Text = "连接 Now Coding";
            Font = new Font("Microsoft YaHei UI", 9f);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.Dpi;
            BackColor = Style.Background; ForeColor = Style.Ink;
            ClientSize = new Size(457, 318);

            var title = Style.Label("填入 Now Coding 后台查询凭证", true, null, 12f);
            title.SetBounds(15, 11, 419, 25);
            var link = Style.Button("快捷获取：打开个人设置 ↗");
            link.SetBounds(15, 40, 210, 27);
            link.Click += delegate {
                try { Process.Start(new ProcessStartInfo(SubscriptionReader.ProfileUrl) { UseShellExecute = true }); }
                catch { status.Text = "未能打开浏览器，请手动访问 Now Coding 的个人设置。"; }
            };
            var uidHelp = Style.Label("① 网页顶部「ID: …」是用户 ID，复制数字。", false, Style.Muted);
            uidHelp.SetBounds(15, 72, 425, 20);
            var keyHelp = Style.Label("② 「安全设置 → 系统访问令牌」，点击已有令牌即可复制。", false, Style.Muted);
            keyHelp.SetBounds(15, 93, 425, 20);
            var resetHelp = Style.Label("仅首次没有令牌时才生成；不要重新生成正在使用的令牌。", false, Style.Muted, 8.5f);
            resetHelp.SetBounds(15, 114, 425, 22);
            var uid = Style.Label("用户 ID"); uid.SetBounds(15, 145, 106, 24);
            var key = Style.Label("系统访问令牌"); key.SetBounds(15, 177, 106, 24);
            userId = new TextBox { AccessibleName = "用户 ID", Text = current == null ? "" : current.UserId, MaxLength = 18 };
            userId.SetBounds(122, 145, 240, 24);
            token = new TextBox { AccessibleName = "系统访问令牌", UseSystemPasswordChar = true, MaxLength = 270 };
            token.SetBounds(122, 177, 240, 24);
            pasteId = Style.Button("粘贴 ID"); pasteId.SetBounds(371, 145, 69, 24);
            pasteId.Click += delegate { Paste(true); };
            pasteToken = Style.Button("粘贴令牌"); pasteToken.SetBounds(371, 177, 69, 24);
            pasteToken.Click += delegate { Paste(false); };
            status = Style.Label(current == null ? "不是 sk- 开头的模型 Key；验证通过后仅在本机加密保存。" : "令牌留空可沿用本机已有凭证。", false, Style.Muted);
            status.SetBounds(15, 214, 425, 45);
            status.AutoEllipsis = false;
            cancel = Style.Button("取消"); cancel.SetBounds(233, 272, 83, 29);
            cancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            save = Style.Button("验证并保存", true); save.SetBounds(325, 272, 115, 29);
            save.Click += async delegate { await Save(); };
            AcceptButton = save; CancelButton = cancel;
            Controls.AddRange(new Control[] { title, link, uidHelp, keyHelp, resetHelp, uid, userId, pasteId, key, token, pasteToken, status, cancel, save });
        }

        private void Paste(bool id)
        {
            try
            {
                var value = Clipboard.GetText().Trim();
                if (id)
                {
                    var match = Regex.Match(value, @"\A(?:(?:用户\s*)?ID\s*[:：]\s*)?([1-9][0-9]{0,17})\z", RegexOptions.IgnoreCase);
                    if (!match.Success) throw new UserMessage("请从个人设置顶部复制用户 ID，例如 ID: 123。");
                    userId.Text = match.Groups[1].Value;
                }
                else
                {
                    if (value.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) value = value.Substring(7).Trim();
                    token.Text = new Connection("1", value).Token;
                }
                status.ForeColor = Style.Muted;
                status.Text = id ? "已填入用户 ID。接着粘贴系统访问令牌。" : "已填入令牌。请核对用户 ID 后验证。";
            }
            catch (UserMessage error) { status.ForeColor = Style.Amber; status.Text = error.Message; }
            catch (ExternalException) { status.ForeColor = Style.Amber; status.Text = "剪贴板暂不可用，请手动粘贴。"; }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (testing && e.CloseReason == CloseReason.UserClosing) e.Cancel = true;
            base.OnFormClosing(e);
        }

        private async Task Save()
        {
            if (testing) return;
            testing = true; save.Enabled = cancel.Enabled = userId.Enabled = token.Enabled = pasteId.Enabled = pasteToken.Enabled = false;
            status.ForeColor = Style.Muted; status.Text = "正在向 Now Coding 查询订阅…";
            try
            {
                string supplied = token.Text;
                if (current != null && userId.Text.Trim() == current.UserId && string.IsNullOrWhiteSpace(supplied)) supplied = current.Token;
                var candidate = new Connection(userId.Text, supplied);
                var snapshot = await SubscriptionReader.Fetch(client, candidate, CancellationToken.None);
                CredentialStore.Save(candidate);
                token.Clear();
                Saved = candidate; Initial = snapshot;
            }
            catch (Exception error) { status.ForeColor = Style.Amber; status.Text = TrayApplication.Explain(error); }
            finally { testing = false; save.Enabled = cancel.Enabled = userId.Enabled = token.Enabled = pasteId.Enabled = pasteToken.Enabled = true; }
            if (Saved != null) { DialogResult = DialogResult.OK; Close(); }
        }
    }

    internal sealed class TrayApplication : ApplicationContext
    {
        private readonly QuotaWindow window;
        private readonly TaskbarStrip strip;
        private readonly ContextMenuStrip menu;
        private readonly Timer timer, docking;
        private readonly HttpClient client;
        private readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        private readonly ToolStripItem rebind, refresh, settings, checkUpdate;
        private readonly bool demo, launchedAtLogin;
        private readonly int ownProcess;
        private readonly EventWaitHandle openRequested;
        private TaskbarPreferences preferences, preview;
        private TaskbarSpace taskbarSpace;
        private Snapshot snapshot;
        private Connection connection;
        private bool busy, setting, updating, exiting, locating, displayedStale;
        private string problem;

        internal TrayApplication(bool demo, bool launchedAtLogin, EventWaitHandle openRequested)
        {
            this.demo = demo;
            this.launchedAtLogin = launchedAtLogin;
            this.openRequested = openRequested;
            using (var process = Process.GetCurrentProcess()) ownProcess = process.Id;
            preferences = demo ? TaskbarPreferences.Default : TaskbarPreferences.Load();
            client = SubscriptionReader.NewHttpClient();
            if (demo) snapshot = Snapshot.Example(DateTimeOffset.UtcNow);
            else try { connection = CredentialStore.Load(); }
                catch (Exception) { problem = "无法读取本机凭证，请重新绑定。"; }

            menu = new ContextMenuStrip();
            menu.Items.Add("打开额度面板", null, (s, e) => OpenPanel());
            refresh = menu.Items.Add("立即刷新", null, async (s, e) => await Refresh());
            settings = menu.Items.Add("任务栏与刷新设置…", null, (s, e) => Configure());
            rebind = menu.Items.Add("设置 Key…", null, (s, e) => Bind());
            checkUpdate = menu.Items.Add("检查更新 · v" + GitHubUpdater.VersionText, null, async (s, e) => await CheckUpdate());
            checkUpdate.Visible = !demo;
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出", null, (s, e) => ExitThread());
            window = new QuotaWindow(async () => await Refresh(), Bind, menu);
            window.ToggleDetails += Present;
            strip = new TaskbarStrip { ContextMenuStrip = menu };
            strip.DetailsRequested += () => {
                if (!setting && !updating)
                { if (window.Visible) window.Hide(); else OpenPanel(); }
            };
            strip.RefreshRequested += async () => await Refresh();
            Present();

            timer = new Timer { Interval = preferences.Minutes * 60 * 1000 };
            timer.Tick += async (s, e) => { if (connection != null) await Refresh(); };
            if (!demo) timer.Start();
            docking = new Timer { Interval = 1200 };
            docking.Tick += async (s, e) => {
                if (openRequested.WaitOne(0)) OpenPanel();
                if (displayedStale != Stale) Present();
                await TrackTaskbar();
            };
            docking.Start();
            Application.Idle += FirstOpen;
        }

        private async void FirstOpen(object sender, EventArgs e)
        {
            Application.Idle -= FirstOpen;
            var position = TrackTaskbar();
            if (connection != null) await Refresh();
            else if (!launchedAtLogin) OpenPanel();
            await position;
        }

        private async Task TrackTaskbar()
        {
            if (exiting || locating) return;
            locating = true;
            try
            {
                // Explorer's UI Automation provider can be slow; stay off the WinForms UI thread.
                var space = await Task.Run(() => TaskbarDock.Read(ownProcess));
                if (!exiting) { taskbarSpace = space; PlaceStrip(); }
            }
            finally { locating = false; }
        }

        private void PlaceStrip()
        {
            if (!exiting) strip.PlaceAt(taskbarSpace == null ? null : taskbarSpace.Fit(preview ?? preferences));
        }

        internal static string Explain(Exception error)
        {
            var specific = error as UserMessage;
            if (specific != null) return specific.Message;
            if (error is OperationCanceledException) return "连接 Now Coding 超时，请检查网络或代理后重试。";
            if (error is HttpRequestException) return "无法连接 Now Coding，请检查网络或代理。";
            if (error is IOException || error is UnauthorizedAccessException || error is System.Security.Cryptography.CryptographicException)
                return "无法加密保存凭证，请检查本机用户目录权限。";
            return "读取订阅未完成，请稍后重试。";
        }

        private bool Stale { get { return !demo && snapshot != null && (problem != null ||
            DateTimeOffset.UtcNow - snapshot.CapturedAt > TimeSpan.FromMinutes(Math.Max(3, 2 * preferences.Minutes))); } }

        private void Present()
        {
            if (exiting) return;
            displayedStale = Stale;
            window.UpdateContent(snapshot, connection != null, busy, demo, displayedStale, preferences.Minutes, problem);
            strip.SetAppearance(preview ?? preferences);
            strip.SetData(snapshot, connection != null, busy, displayedStale, demo, preferences.Minutes, problem);
            rebind.Enabled = !demo && !busy && !setting && !updating;
            refresh.Enabled = !busy && !setting && !updating;
            settings.Enabled = !setting && !updating;
            checkUpdate.Enabled = !setting && !updating;
        }

        private void OpenPanel()
        {
            if (exiting || setting || updating) return;
            var bar = strip.Bounds;
            var area = Screen.PrimaryScreen.WorkingArea;
            window.OpenAt(strip.Visible ? new Point(bar.Right, bar.Top) : new Point(area.Right - 10, area.Bottom + 5));
        }

        private async Task Refresh()
        {
            if (exiting || busy || setting || updating) return;
            if (demo) { snapshot = Snapshot.Example(DateTimeOffset.UtcNow); Present(); return; }
            if (connection == null) { Bind(); return; }
            busy = true;
            Present();
            try { snapshot = await SubscriptionReader.Fetch(client, connection, lifetime.Token); problem = null; }
            catch (Exception error)
            {
                problem = (snapshot == null ? "" : "上次数据 · ") + Explain(error);
            }
            finally { busy = false; Present(); }
        }

        private void Bind()
        {
            if (demo || busy || setting || updating || exiting) return;
            setting = true;
            timer.Stop();
            window.Hide();
            try
            {
                using (var dialog = new BindWindow(client, connection))
                {
                    if (dialog.ShowDialog() == DialogResult.OK)
                    {
                        connection = dialog.Saved; snapshot = dialog.Initial; problem = null;
                    }
                }
            }
            finally
            {
                setting = false;
                if (!exiting) { timer.Start(); Present(); OpenPanel(); }
            }
        }

        private void Configure()
        {
            if (setting || updating || exiting) return;
            setting = true;
            Present();
            try
            {
                bool? startAtLogin = ReadStartupSetting();
                using (var dialog = new TaskbarSettingsWindow(preferences, startAtLogin, proposed => {
                    preview = proposed; strip.SetAppearance(proposed); PlaceStrip();
                }))
                {
                    if (dialog.ShowDialog() == DialogResult.OK)
                    {
                        var next = dialog.Selected;
                        if (!demo) next.Save();
                        preferences = next;
                        timer.Interval = preferences.Minutes * 60 * 1000;
                        // A checked and saved option also repairs the target if the EXE was moved.
                        if (startAtLogin.HasValue && (dialog.StartAtLogin || startAtLogin.Value)) SaveStartupSetting(dialog.StartAtLogin);
                    }
                }
            }
            catch (IOException) { MessageBox.Show("显示设置未保存，请检查本机用户目录。", "Now Coding 任务栏"); }
            catch (UnauthorizedAccessException) { MessageBox.Show("显示设置未保存，请检查本机用户目录权限。", "Now Coding 任务栏"); }
            finally { preview = null; setting = false; Present(); PlaceStrip(); }
        }

        private bool? ReadStartupSetting()
        {
            if (demo) return null;
            try { return StartupRegistration.CurrentUser.IsEnabled(); }
            catch (Exception error) { if (!StartupRegistration.IsAccessError(error)) throw; return null; }
        }

        private static void SaveStartupSetting(bool enabled)
        {
            try { StartupRegistration.CurrentUser.SetEnabled(enabled, Application.ExecutablePath); }
            catch (Exception error)
            {
                if (!(error is UserMessage) && !StartupRegistration.IsAccessError(error)) throw;
                MessageBox.Show(error is UserMessage ? error.Message : "开机自启设置未保存，请检查当前 Windows 用户的启动项权限。",
                    "Now Coding 任务栏", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private async Task CheckUpdate()
        {
            if (demo || setting || updating || exiting) return;
            updating = true;
            Present();
            try
            {
                var release = await GitHubUpdater.Check();
                if (exiting) return;
                const string title = "Now Coding · GitHub 更新";
                if (release == null) { MessageBox.Show("已是最新正式版 v" + GitHubUpdater.VersionText + "。", title); return; }
                if (MessageBox.Show("发现新版 v" + release.Number + "。\n从 GitHub 下载并重启？本机凭证和显示设置会保留。",
                    title, MessageBoxButtons.YesNo, MessageBoxIcon.Information, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                var next = await GitHubUpdater.Install(release);
                if (exiting) return;
                GitHubUpdater.Launch(next, ownProcess);
                try { StartupRegistration.CurrentUser.FollowUpdate(next); }
                catch (Exception error)
                {
                    // If retargeting is blocked the old EXE can still forward to the verified update.
                    if (!(error is UserMessage) && !StartupRegistration.IsAccessError(error)) throw;
                }
                ExitThread();
            }
            catch (Exception error)
            {
                if (!exiting) MessageBox.Show(error is UserMessage ? error.Message : "未能更新，请检查 GitHub 连接或本机目录权限。",
                    "Now Coding · GitHub 更新", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally { updating = false; Present(); }
        }

        protected override void ExitThreadCore()
        {
            if (exiting) return;
            exiting = true;
            Application.Idle -= FirstOpen;
            lifetime.Cancel();
            timer.Dispose();
            docking.Dispose();
            strip.ContextMenuStrip = null;
            strip.Dispose();
            menu.Dispose();
            window.Dispose();
            client.Dispose();
            lifetime.Dispose();
            base.ExitThreadCore();
        }
    }

    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            bool demo = args.Length == 1 && args[0] == "--demo";
            bool launchedAtLogin = args.Length == 1 && args[0] == StartupRegistration.LaunchArgument;
            if (!demo)
            {
                GitHubUpdater.WaitForPrevious(args);
                string next = GitHubUpdater.ActiveUpgrade();
                if (next != null)
                {
                    try { GitHubUpdater.Launch(next, 0, launchedAtLogin); return; }
                    catch (System.ComponentModel.Win32Exception) { }
                    catch (UserMessage) { }
                }
            }
            TaskbarDock.EnableDpi();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool first;
            string showEvent = demo ? @"Local\NowCodingTaskbar.OpenDemo" : @"Local\NowCodingTaskbar.Open";
            using (var gate = new Mutex(true, demo ? @"Local\NowCodingQuotaTray.Demo" : @"Local\NowCodingQuotaTray.Main", out first))
            {
                if (!first)
                {
                    if (launchedAtLogin) return;
                    EventWaitHandle existing;
                    if (EventWaitHandle.TryOpenExisting(showEvent, out existing)) { using (existing) existing.Set(); }
                    else MessageBox.Show("额度工具已在运行。如果是旧版，请先从通知区退出旧版，再启动此版本。", "Now Coding 订阅额度");
                    return;
                }
                try
                {
                    using (var signal = new EventWaitHandle(false, EventResetMode.AutoReset, showEvent))
                        Application.Run(new TrayApplication(demo, launchedAtLogin, signal));
                }
                finally { gate.ReleaseMutex(); }
            }
        }
    }
}
