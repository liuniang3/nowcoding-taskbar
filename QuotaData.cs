using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace NowCodingQuotaTray
{
    internal sealed class Connection
    {
        internal readonly string UserId;
        internal readonly string Token;

        internal Connection(string userId, string token)
        {
            UserId = (userId ?? "").Trim();
            Token = (token ?? "").Trim();
            if (Token.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) Token = Token.Substring(7).Trim();
            if (Token.StartsWith("sk-", StringComparison.OrdinalIgnoreCase))
                throw new UserMessage("请填 Now Coding 的「系统访问令牌」，不是 sk- 开头的模型调用 Key。");
            if (!Regex.IsMatch(UserId, @"\A[1-9][0-9]{0,17}\z")) throw new UserMessage("用户 ID 应是个人设置里显示的数字。");
            if (!Regex.IsMatch(Token, @"\A[A-Za-z0-9._~+/-]{8,256}={0,2}\z")) throw new UserMessage("请填有效的系统访问令牌。");
        }
    }

    internal sealed class UserMessage : Exception
    {
        internal UserMessage(string message) : base(message) { }
    }

    internal static class CredentialStore
    {
        private static readonly byte[] Purpose = Encoding.UTF8.GetBytes("NowCodingQuotaTray/v1");
        private static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NowCodingQuotaTray");
        private static readonly string FileName = Path.Combine(Folder, "connection.bin");

        internal static byte[] Protect(Connection value)
        {
            byte[] clear = Encoding.UTF8.GetBytes(value.UserId + "\n" + value.Token);
            try { return ProtectedData.Protect(clear, Purpose, DataProtectionScope.CurrentUser); }
            finally { Array.Clear(clear, 0, clear.Length); }
        }

        internal static Connection Unprotect(byte[] data)
        {
            byte[] clear = ProtectedData.Unprotect(data, Purpose, DataProtectionScope.CurrentUser);
            try
            {
                string[] parts = Encoding.UTF8.GetString(clear).Split('\n');
                if (parts.Length != 2) throw new FormatException();
                return new Connection(parts[0], parts[1]);
            }
            finally { Array.Clear(clear, 0, clear.Length); }
        }

        internal static Connection Load()
        {
            return File.Exists(FileName) ? Unprotect(File.ReadAllBytes(FileName)) : null;
        }

        internal static void Save(Connection value)
        {
            Directory.CreateDirectory(Folder);
            string temporary = Path.Combine(Folder, Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.WriteAllBytes(temporary, Protect(value));
                if (File.Exists(FileName)) File.Replace(temporary, FileName, null);
                else File.Move(temporary, FileName);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
    }

    internal sealed class Allowance
    {
        internal readonly decimal Limit;
        internal readonly decimal Remaining;
        internal readonly DateTimeOffset? Reset;
        internal float Ratio { get { return Limit > 0m ? (float)Math.Max(0m, Math.Min(1m, Remaining / Limit)) : 0f; } }

        internal Allowance(decimal limit, decimal remaining, DateTimeOffset? reset)
        {
            Limit = limit;
            Remaining = remaining;
            Reset = reset;
        }
    }

    internal sealed class Plan
    {
        internal string Name;
        internal decimal Priority;
        internal DateTimeOffset? Expires;
        internal Allowance Day;
        internal Allowance Week;
    }

    internal sealed class Snapshot
    {
        internal readonly DateTimeOffset CapturedAt;
        internal readonly List<Plan> Plans;
        internal readonly Allowance Day;
        internal readonly Allowance Week;
        internal readonly bool SomeDaysUncapped;
        internal readonly bool SomeWeeksUncapped;

        internal Snapshot(DateTimeOffset capturedAt, IEnumerable<Plan> plans)
        {
            CapturedAt = capturedAt;
            Plans = plans.OrderByDescending(p => p.Priority).ToList();
            Day = Combine(Plans.Select(p => p.Day));
            Week = Combine(Plans.Select(p => p.Week));
            SomeDaysUncapped = Plans.Any(p => p.Day == null);
            SomeWeeksUncapped = Plans.Any(p => p.Week == null);
        }

        private static Allowance Combine(IEnumerable<Allowance> windows)
        {
            var items = windows.Where(a => a != null).ToArray();
            if (items.Length == 0) return null;
            return new Allowance(items.Sum(a => a.Limit), items.Sum(a => a.Remaining), null);
        }

        internal static Snapshot Example(DateTimeOffset now)
        {
            return new Snapshot(now, new[] {
                new Plan { Name = "示例套餐 A", Priority = 100, Expires = now.AddDays(15),
                    Day = new Allowance(220m, 148.60m, now.AddHours(3)), Week = new Allowance(900m, 365.80m, now.AddDays(3)) },
                new Plan { Name = "示例套餐 B", Priority = 50, Expires = now.AddDays(23),
                    Day = new Allowance(80m, 46.35m, now.AddHours(3)) },
            });
        }
    }

    internal static class SubscriptionReader
    {
        internal const string Origin = "https://nowcoding.ai";
        internal const string SubscriptionUrl = Origin + "/api/subscription/self";
        internal const string ProfileUrl = Origin + "/console/personal";
        // The portal /api/status currently reports quota_per_unit=500000 and CNY at 1:1.
        private const decimal QuotaScale = 500000m;
        private static readonly DateTimeOffset Epoch = new DateTimeOffset(1970, 1, 1, 0, 0, 0, TimeSpan.Zero);

        internal static HttpClient NewHttpClient()
        {
            // The inbox compiler targets the legacy framework API surface; its SChannel
            // compatibility mode rejects the automatic protocol value. The portal supports TLS 1.2.
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            return new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) {
                Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 2 * 1024 * 1024
            };
        }

        internal static async Task<Snapshot> Fetch(HttpClient client, Connection auth, CancellationToken cancellation)
        {
            using (var request = new HttpRequestMessage(HttpMethod.Get, SubscriptionUrl))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);
                request.Headers.Add("New-Api-User", auth.UserId);
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true, NoStore = true };
                using (var reply = await client.SendAsync(request, cancellation).ConfigureAwait(false))
                {
                    if (reply.StatusCode == HttpStatusCode.Unauthorized || reply.StatusCode == HttpStatusCode.Forbidden)
                        throw new UserMessage("Now Coding 未授权。请核对系统访问令牌和该账号的用户 ID。");
                    if ((int)reply.StatusCode == 429) throw new UserMessage("Now Coding 暂时限制了查询频率，请稍后重试。");
                    if (!reply.IsSuccessStatusCode)
                        throw new UserMessage("订阅查询未成功（HTTP " + (int)reply.StatusCode + "）。");
                    return Parse(await reply.Content.ReadAsStringAsync().ConfigureAwait(false), DateTimeOffset.UtcNow);
                }
            }
        }

        private static IDictionary<string, object> Row(object value) { return value as IDictionary<string, object>; }
        private static object Get(IDictionary<string, object> row, string key)
        {
            object value;
            return row != null && row.TryGetValue(key, out value) ? value : null;
        }

        private static decimal? Num(object value)
        {
            decimal result;
            return value != null && !(value is bool) && decimal.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture),
                NumberStyles.Float, CultureInfo.InvariantCulture, out result) ? result : (decimal?)null;
        }

        private static string Text(object value) { return Convert.ToString(value, CultureInfo.InvariantCulture).Trim(); }

        private static DateTimeOffset? Time(object value)
        {
            var number = Num(value);
            DateTimeOffset instant;
            if (number.HasValue)
            {
                if (number <= 0) return null;
                try { instant = number > 100000000000m ? Epoch.AddMilliseconds((double)number.Value) : Epoch.AddSeconds((double)number.Value); }
                catch (ArgumentOutOfRangeException) { return null; }
            }
            else if (!DateTimeOffset.TryParse(Text(value), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out instant)) return null;
            return instant.Year > 2000 ? instant : (DateTimeOffset?)null;
        }

        private static Allowance Window(Func<string, object> pick, string prefix, string reset)
        {
            var raw = pick(prefix + "amount_total");
            decimal? limit = Num(raw), used = Num(pick(prefix + "amount_used"));
            if (limit == null && (raw != null || prefix.Length == 0)) throw BadShape();
            if (limit.GetValueOrDefault() <= 0m) return null;
            if (!used.HasValue || used < 0m) throw BadShape();
            return new Allowance(limit.Value / QuotaScale, Math.Max(0m, limit.Value - used.Value) / QuotaScale, Time(pick(reset)));
        }

        private static UserMessage BadShape() { return new UserMessage("Now Coding 未返回可核实的订阅额度，未将缺失数据当成零。"); }

        internal static Snapshot Parse(string json, DateTimeOffset now)
        {
            IDictionary<string, object> root;
            try { root = Row(new JavaScriptSerializer { MaxJsonLength = 2 * 1024 * 1024, RecursionLimit = 40 }.DeserializeObject(json)); }
            catch (ArgumentException) { throw BadShape(); }
            catch (InvalidOperationException) { throw BadShape(); }
            var success = Get(root, "success");
            if (success is bool && !(bool)success)
                throw new UserMessage("Now Coding 未接受查询。请核对授权，或稍后重试。");
            if (!(success is bool) || (bool)success == false) throw BadShape();

            var data = Get(root, "data");
            var map = Row(data);
            var items = data as object[];
            if (map != null && map.ContainsKey("subscriptions"))
                items = map["subscriptions"] == null ? new object[0] : map["subscriptions"] as object[];
            if (items == null) throw BadShape();

            var plans = new List<Plan>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var value in items)
            {
                var outer = Row(value);
                if (outer == null) throw BadShape();
                var sub = Row(Get(outer, "subscription")) ?? outer;
                Func<string, object> pick = key => Get(sub, key) ?? Get(outer, key);
                var status = Text(pick("status"));
                if (status.Length != 0 && !status.Equals("active", StringComparison.OrdinalIgnoreCase)) continue;
                var expires = Time(pick("end_time"));
                if (expires.HasValue && expires <= now) continue;
                var begins = Time(pick("start_time"));
                if (begins.HasValue && begins > now) continue;
                var id = Text(pick("id"));
                if (id.Length > 0 && !ids.Add(id)) continue;
                var name = Text(pick("plan_title"));
                if (name.Length == 0) name = Text(Get(Row(Get(outer, "plan")), "title"));
                if (name.Length == 0) name = "未命名套餐";
                name = Regex.Replace(name, @"[\r\n\t]", " ");
                plans.Add(new Plan { Name = name, Priority = Num(pick("priority")) ?? 0m, Expires = expires,
                    Day = Window(pick, "", "next_reset_time"), Week = Window(pick, "weekly_", "weekly_next_reset_time") });
            }
            return new Snapshot(now, plans);
        }
    }
}
