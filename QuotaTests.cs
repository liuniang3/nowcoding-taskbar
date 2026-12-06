using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace NowCodingQuotaTray
{
    internal static class QuotaTests
    {
        private const string Active = @"{""success"":true,""data"":{""subscriptions"":[
          {""plan_title"":""B"",""priority"":1,""subscription"":{""id"":1,""status"":""active"",""amount_total"":40000000,""amount_used"":10000000,""weekly_amount_total"":0,""weekly_next_reset_time"":0}},
          {""subscription"":{""id"":2,""status"":""active"",""plan_title"":""A"",""priority"":90,""amount_total"":110000000,""amount_used"":""71000000"",""weekly_amount_total"":450000000,""weekly_amount_used"":280000000,""next_reset_time"":""2026-12-07T08:15:00+08:00"",""weekly_next_reset_time"":1796764800000}},
          {""id"":3,""status"":""cancelled""},
          {""id"":4,""status"":""active"",""end_time"":""2026-12-06T06:59:59+08:00""},
          {""id"":2,""status"":""active""}
        ]}}";
        private const string Empty = @"{""success"":true,""data"":{""subscriptions"":[]}}";

        [STAThread]
        private static int Main(string[] args)
        {
            try
            {
                if (args.Length == 1 && args[0] == "--verify-local")
                {
                    var supplied = CredentialStore.Load();
                    if (supplied == null) throw new UserMessage("No local credentials are configured.");
                    using (var client = SubscriptionReader.NewHttpClient())
                    {
                        var loaded = SubscriptionReader.Fetch(client, supplied, CancellationToken.None).GetAwaiter().GetResult();
                        Console.WriteLine("Validated native GET; activePlans={0}; withWeeklyLimit={1}.", loaded.Plans.Count, loaded.Plans.Count(p => p.Week != null));
                    }
                    return 0;
                }
                var now = DateTimeOffset.Parse("2026-12-06T07:00:00+08:00");
                var value = SubscriptionReader.Parse(Active, now);
                Check(value.Plans.Select(p => p.Name).SequenceEqual(new[] { "A", "B" }), "active, sorted, deduplicated plans");
                Check(value.Day.Limit == 300m && value.Day.Remaining == 138m, "daily remaining sum");
                Check(value.Week.Limit == 900m && value.Week.Remaining == 340m && value.SomeWeeksUncapped, "only finite weekly quotas in total");
                Check(value.Plans[0].Day.Reset.Value.Hour == 8 && value.Plans[1].Week == null, "reset dates and missing weekly bars");
                Check(SubscriptionReader.Parse(Empty, now).Plans.Count == 0, "empty account");
                Check(SubscriptionReader.Parse(Empty.Replace("[]", "null"), now).Plans.Count == 0, "nil Go list");
                Reject(() => SubscriptionReader.Parse("{}", now), "unexpected response");
                Reject(() => SubscriptionReader.Parse(Active.Replace("10000000", "null"), now), "missing counter does not become zero");
                Reject(() => new Connection("789", "sk-testonly_0123456789"), "model key is not the system access token");
                Reject(() => new Connection("x789", "example_developer_token"), "invalid user ID");
                var connection = new Connection("789", " Bearer example_developer_token ");
                byte[] encrypted = CredentialStore.Protect(connection);
                Check(!Encoding.UTF8.GetString(encrypted).Contains(connection.Token), "DPAPI excludes cleartext");
                Check(CredentialStore.Unprotect(encrypted).Token == connection.Token, "DPAPI round trip");
                using (var client = new HttpClient(new FakeNetwork(HttpStatusCode.OK, Empty)))
                    Check(SubscriptionReader.Fetch(client, connection, CancellationToken.None).GetAwaiter().GetResult().Plans.Count == 0, "subscription GET and auth headers");
                using (var client = new HttpClient(new FakeNetwork(HttpStatusCode.Unauthorized, "not printed")))
                    Reject(() => SubscriptionReader.Fetch(client, connection, CancellationToken.None).GetAwaiter().GetResult(), "401 handled");
                TestTaskbar();
                TestStartup();
                TestUpdate();
                if (args.Length == 2 && args[0] == "--preview") Render(args[1]);
                return 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error.GetType().Name + ": " + error.Message);
                for (var inner = error.InnerException; inner != null; inner = inner.InnerException)
                {
                    var network = inner as WebException;
                    var socket = inner as System.Net.Sockets.SocketException;
                    var argument = inner as ArgumentException;
                    Console.Error.WriteLine("Cause=" + inner.GetType().Name + (network == null ? "" : ", WebStatus=" + network.Status) +
                        (socket == null ? "" : ", SocketError=" + socket.SocketErrorCode) +
                        (argument == null ? "" : ", Parameter=" + argument.ParamName) + ", Method=" + (inner.TargetSite == null ? "" : inner.TargetSite.Name));
                }
                return 1;
            }
        }

        private static void Check(bool value, string label)
        {
            if (!value) throw new Exception(label);
            Console.WriteLine("PASS " + label);
        }

        private static void Reject(Action run, string label)
        {
            try { run(); }
            catch (UserMessage) { Console.WriteLine("PASS " + label); return; }
            throw new Exception(label + " did not fail as expected");
        }

        private static void TestTaskbar()
        {
            var standard = TaskbarPreferences.Default;
            var valid = TaskbarPreferences.Parse("5, 240, 30, 28");
            Check(valid.Minutes == 5 && valid.Width == 240 && valid.Height == 30 && valid.Position == 28 &&
                valid.ShowWeekly && valid.ShowText && valid.Opacity == TaskbarPreferences.DefaultOpacity, "old preferences keep their placement and default the new appearance");
            var selected = new TaskbarPreferences(5, 240, 30, 28, 46, false, false);
            var restored = TaskbarPreferences.Parse(selected.Serialize());
            Check(restored.Minutes == 5 && restored.Width == 240 && restored.Height == 30 && restored.Position == 28 &&
                restored.Opacity == 46 && !restored.ShowWeekly && !restored.ShowText, "opacity and both taskbar display switches persist");
            var clamped = TaskbarPreferences.Parse("0, 900, 5, -1");
            Check(clamped.Minutes == TaskbarPreferences.MinMinutes && clamped.Width == TaskbarPreferences.MaxWidth &&
                clamped.Height == TaskbarPreferences.MinHeight && clamped.Position == 0, "preferences are clamped to supported ranges");
            Check(TaskbarPreferences.Parse("invalid").Minutes == standard.Minutes, "invalid display preferences fall back to defaults");
            Check(TaskbarPreferences.Parse("15,300,38,100,0,0,1").Opacity == TaskbarPreferences.MinOpacity &&
                TaskbarPreferences.Parse("15,300,38,100,140,1,0").Opacity == 100, "opacity clamps to the visible range");
            var screen = new Rectangle(0, 0, 1920, 1080);
            var bar = new Rectangle(0, 1032, 1920, 48);
            Check(TaskbarDock.Position(bar, screen, 1080, 1600, 96, standard) == new Rectangle(1294, 1037, 300, 38), "default strip hugs notification area");
            Check(TaskbarDock.Position(bar, screen, 1080, 1600, 96, new TaskbarPreferences(5, 210, 34, 0)) ==
                new Rectangle(1086, 1039, 210, 34), "position and size can be changed");
            Check(TaskbarDock.Position(bar, screen, 1230, 1600, 120, standard) ==
                new Rectangle(1238, 1036, 354, 40), "scaled widget clamps to available space and height");
            Check(TaskbarDock.Position(bar, screen, 1480, 1600, 96, standard).IsEmpty, "no overlap with crowded taskbar");
            Check(TaskbarDock.Position(new Rectangle(0, 1078, 1920, 48), screen, 1080, 1600, 96, standard).IsEmpty, "hide with auto-hidden taskbar");
        }

        private static void TestStartup()
        {
            var sandbox = @"Software\NowCodingTaskbar.Tests-" + Guid.NewGuid().ToString("N");
            const string exe = @"C:\Sample Apps\Now Coding\NowCodingTaskbar.exe";
            const string updated = @"C:\Sample Apps\Now Coding\versions\99.1.0\NowCodingTaskbar.exe";
            try
            {
                using (var root = Registry.CurrentUser.CreateSubKey(sandbox))
                {
                    var settings = new StartupRegistration(root, "TestRun");
                    Check(!settings.IsEnabled(), "startup defaults to disabled");
                    settings.FollowUpdate(updated);
                    Check(!settings.IsEnabled() && root.GetSubKeyNames().Length == 0, "updating does not opt in to startup");
                    using (var key = root.CreateSubKey("TestRun")) key.SetValue("AnotherApp", "unchanged");
                    settings.SetEnabled(true, exe);
                    Check(settings.IsEnabled(), "explicitly opting in enables startup");
                    using (var key = root.OpenSubKey("TestRun"))
                        Check((string)key.GetValue(StartupRegistration.ValueName) == "\"" + exe + "\" --autostart" &&
                            key.GetValueKind(StartupRegistration.ValueName) == RegistryValueKind.String, "startup command uses a quoted direct executable path");
                    settings.FollowUpdate(updated);
                    using (var key = root.OpenSubKey("TestRun"))
                        Check((string)key.GetValue(StartupRegistration.ValueName) == "\"" + updated + "\" --autostart", "enabled startup follows updates");
                    settings.SetEnabled(false, null);
                    settings.SetEnabled(false, null);
                    using (var key = root.OpenSubKey("TestRun"))
                        Check(!settings.IsEnabled() && (string)key.GetValue("AnotherApp") == "unchanged", "opt-out removes only this app's entry");
                }
            }
            finally { Registry.CurrentUser.DeleteSubKeyTree(sandbox, false); }
        }

        private static void TestUpdate()
        {
            const string digest = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";
            const string tag = "v99.1.0";
            string path = "https://github.com/" + GitHubUpdater.Repository + "/releases/download/" + tag + "/" + GitHubUpdater.AssetName;
            string asset = "https://api.github.com/repos/" + GitHubUpdater.Repository + "/releases/assets/42";
            string payload = "{\"tag_name\":\"" + tag + "\",\"assets\":[{\"name\":\"" + GitHubUpdater.AssetName + "\",\"id\":42,\"size\":3," +
                "\"digest\":\"sha256:" + digest + "\",\"url\":\"" + asset + "\",\"browser_download_url\":\"" + path + "\"}]}";
            var release = GitHubUpdater.Parse(payload);
            Check(release.Number.ToString(3) == tag.Substring(1) && release.Size == 3 && release.Hash == digest, "new release and exact asset parsed");
            Check(GitHubUpdater.Parse(payload.Replace(tag, "v" + GitHubUpdater.VersionText)) == null, "current release does not update");
            Reject(() => GitHubUpdater.Parse(payload.Replace("github.com", "example.invalid")), "unexpected release URL rejected");
            Reject(() => GitHubUpdater.Parse(payload.Replace(digest, "invalid")), "missing digest rejected");
            Check(release.Url.AbsoluteUri == asset + "?download=1" && GitHubUpdater.IsReleaseDownload(release.Url), "update downloads use the exact public GitHub asset API");
            Reject(() => GitHubUpdater.Parse(payload.Replace("/assets/42", "/assets/43")), "release asset ID mismatch rejected");
            Check(GitHubUpdater.IsReleaseDownload(new Uri("https://release-assets.githubusercontent.com/example")) &&
                !GitHubUpdater.IsReleaseDownload(new Uri("https://github.com/example/another-repo/releases/download/v1/app.exe")) &&
                !GitHubUpdater.IsReleaseDownload(new Uri("http://release-assets.githubusercontent.com/example")), "redirects limited to HTTPS release hosts");
            string file = Path.GetTempFileName();
            try
            {
                File.WriteAllBytes(file, new byte[] { 97, 98, 99 });
                Check(GitHubUpdater.VerifyFile(file, digest), "matching binary digest passes");
                Check(!GitHubUpdater.VerifyFile(file, new string('0', 64)), "mismatched binary digest fails");
            }
            finally { File.Delete(file); }
        }

        private static void Render(string output)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using (var menu = new ContextMenuStrip())
            using (var quota = new QuotaWindow(() => {}, () => {}, menu))
            using (var client = SubscriptionReader.NewHttpClient())
            using (var bind = new BindWindow(client, null))
            using (var strip = new TaskbarStrip())
            using (var settings = new TaskbarSettingsWindow(TaskbarPreferences.Default, false, p => {}))
            {
                var sample = Snapshot.Example(DateTimeOffset.UtcNow);
                quota.UpdateContent(sample, false, false, true, false, 15, null);
                Capture(quota, Path.Combine(output, "QuotaPreview.png"));
                Capture(bind, Path.Combine(output, "SetupPreview.png"));
                strip.Size = new Size(300, 38);
                strip.SetData(sample, false, false, false, true, 15, null);
                Capture(strip, Path.Combine(output, "TaskbarPreview.png"));
                Capture(settings, Path.Combine(output, "DisplaySettingsPreview.png"));
            }
            Console.WriteLine("PASS offline WinForms rendering");
        }

        private static void Capture(Form form, string file)
        {
            form.StartPosition = FormStartPosition.Manual;
            form.Location = new Point(-30000, -30000);
            form.Show(); // realizes child HWNDs off-screen, without putting a window on the taskbar
            try
            {
                Application.DoEvents();
                using (var bitmap = new Bitmap(form.Width, form.Height))
                {
                    form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                    bitmap.Save(file, ImageFormat.Png);
                }
            }
            finally { form.Hide(); }
        }

        private sealed class FakeNetwork : HttpMessageHandler
        {
            private readonly HttpStatusCode status;
            private readonly string body;
            internal FakeNetwork(HttpStatusCode status, string body) { this.status = status; this.body = body; }
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
            {
                if (request.RequestUri.AbsoluteUri != "https://nowcoding.ai/api/subscription/self" || request.Method != HttpMethod.Get ||
                    request.Headers.Authorization.Scheme != "Bearer" || request.Headers.Authorization.Parameter != "example_developer_token" ||
                    request.Headers.GetValues("New-Api-User").Single() != "789" || request.Content != null)
                    throw new Exception("request contract mismatch");
                return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
            }
        }
    }
}
