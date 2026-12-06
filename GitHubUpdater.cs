using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

[assembly: AssemblyTitle("Now Coding Taskbar")]
[assembly: AssemblyProduct("Now Coding Taskbar")]
[assembly: AssemblyVersion("1.1.4.0")]
[assembly: AssemblyFileVersion("1.1.4.0")]

namespace NowCodingQuotaTray
{
    internal static class GitHubUpdater
    {
        internal const string Repository = "liuniang3/nowcoding-taskbar";
        internal const string VersionText = "1.1.4";
        internal const string AssetName = "NowCodingTaskbar.exe";
        private const string RepoApi = "https://api.github.com/repos/" + Repository + "/releases/";
        private const string LatestApi = RepoApi + "latest";
        private const string AssetApi = RepoApi + "assets/";
        private const string AssetMediaType = "application/octet-stream";
        private const string ApiVersion = "2022-11-28";
        private const int MaxSize = 32 * 1024 * 1024;
        private static readonly Version Installed = new Version(VersionText);
        private static readonly Regex TagPattern = new Regex(@"\Av([0-9]+\.[0-9]+\.[0-9]+)\z", RegexOptions.CultureInvariant);
        private static readonly Regex HashPattern = new Regex(@"\A[0-9a-fA-F]{64}\z", RegexOptions.CultureInvariant);
        private static readonly string State = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NowCodingQuotaTray");
        private static readonly string EnabledVersion = Path.Combine(State, "release-version.txt");

        internal sealed class Release
        {
            internal readonly Version Number;
            internal readonly Uri Url;
            internal readonly string Hash;
            internal readonly int Size;
            internal Release(Version number, Uri url, string hash, int size) { Number = number; Url = url; Hash = hash; Size = size; }
        }

        private static HttpClient Client()
        {
            var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) {
                Timeout = TimeSpan.FromSeconds(45), MaxResponseContentBufferSize = 1024 * 1024
            };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("NowCodingTaskbar/" + VersionText);
            return client;
        }

        internal static async Task<Release> Check()
        {
            using (var client = Client())
            using (var request = new HttpRequestMessage(HttpMethod.Get, LatestApi))
            {
                request.Headers.Accept.ParseAdd("application/vnd.github+json");
                request.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", ApiVersion);
                using (var response = await client.SendAsync(request).ConfigureAwait(false))
                {
                    if (!response.IsSuccessStatusCode) throw new UserMessage("GitHub 暂时无法返回发布信息（HTTP " + (int)response.StatusCode + "）。");
                    return Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
                }
            }
        }

        internal static Release Parse(string json)
        {
            var envelope = new JavaScriptSerializer { MaxJsonLength = 1024 * 1024 }.DeserializeObject(json) as IDictionary<string, object>;
            var tag = Get(envelope, "tag_name") as string;
            var match = TagPattern.Match(tag ?? "");
            Version version;
            if (!match.Success || !Version.TryParse(match.Groups[1].Value, out version)) throw new UserMessage("未识别到 GitHub 正式版版本号。");
            if (version <= Installed) return null;
            var assets = Get(envelope, "assets") as object[];
            if (assets != null)
            {
                foreach (object value in assets)
                {
                    var row = value as IDictionary<string, object>;
                    if (!string.Equals(Get(row, "name") as string, AssetName, StringComparison.Ordinal)) continue;
                    var browserUrl = "https://github.com/" + Repository + "/releases/download/" + tag + "/" + AssetName;
                    var hash = Get(row, "digest") as string;
                    int size; long id;
                    if (!string.Equals(Get(row, "browser_download_url") as string, browserUrl, StringComparison.Ordinal) ||
                        !long.TryParse(Convert.ToString(Get(row, "id"), CultureInfo.InvariantCulture), out id) || id <= 0 ||
                        hash == null || !hash.StartsWith("sha256:", StringComparison.Ordinal) || !HashPattern.IsMatch(hash.Substring(7)) ||
                        !int.TryParse(Convert.ToString(Get(row, "size"), CultureInfo.InvariantCulture), out size) || size <= 0 || size > MaxSize) break;
                    var assetUrl = AssetApi + id.ToString(CultureInfo.InvariantCulture);
                    if (!string.Equals(Get(row, "url") as string, assetUrl, StringComparison.Ordinal)) break;
                    // Download through the anonymous Releases API with an octet-stream Accept header.
                    return new Release(version, new Uri(assetUrl + "?download=1"), hash.Substring(7), size);
                }
            }
            throw new UserMessage("新版没有可校验的 Windows 程序，未进行更新。");
        }

        private static object Get(IDictionary<string, object> row, string key)
        {
            object value; return row != null && row.TryGetValue(key, out value) ? value : null;
        }

        internal static bool IsReleaseDownload(Uri uri)
        {
            if (!uri.IsAbsoluteUri || uri.Scheme != "https" || !uri.IsDefaultPort || uri.UserInfo.Length != 0) return false;
            if (uri.Host == "api.github.com")
            {
                var path = "/repos/" + Repository + "/releases/assets/";
                long id;
                return uri.AbsolutePath.StartsWith(path, StringComparison.Ordinal) && uri.Query == "?download=1" &&
                    long.TryParse(uri.AbsolutePath.Substring(path.Length), NumberStyles.None, CultureInfo.InvariantCulture, out id) && id > 0;
            }
            return uri.Host == "release-assets.githubusercontent.com" || uri.Host == "objects.githubusercontent.com" ||
                 uri.Host == "github-releases.githubusercontent.com" || (uri.Host == "github.com" &&
                    uri.AbsolutePath.StartsWith("/" + Repository + "/releases/download/", StringComparison.Ordinal));
        }

        private static string VersionFile(Version version)
        {
            return Path.Combine(State, "versions", version.ToString(3), AssetName);
        }

        internal static string ActiveUpgrade()
        {
            try
            {
                if (!File.Exists(EnabledVersion)) return null;
                var lines = File.ReadAllLines(EnabledVersion);
                Version version;
                if (lines.Length != 2 || !TagPattern.IsMatch("v" + lines[0]) || !Version.TryParse(lines[0], out version) || version <= Installed) return null;
                var file = VersionFile(version);
                return File.Exists(file) && VerifyFile(file, lines[1]) && IsExpectedProduct(file, version) ? file : null;
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (ArgumentException) { return null; }
        }

        internal static async Task<string> Install(Release release)
        {
            string target = VersionFile(release.Number), folder = Path.GetDirectoryName(target);
            Directory.CreateDirectory(folder);
            if (!File.Exists(target))
            {
                string draft = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".download");
                try
                {
                    await Download(release, draft).ConfigureAwait(false);
                    if (!IsExpectedProduct(draft, release.Number)) throw new UserMessage("下载程序与发布版本不符，未切换版本。");
                    File.Move(draft, target);
                }
                finally { if (File.Exists(draft)) File.Delete(draft); }
            }
            if (!VerifyFile(target, release.Hash) || !IsExpectedProduct(target, release.Number))
                throw new UserMessage("本机已存在不匹配的版本文件，未覆盖或启动该文件。");
            // Store only the chosen public release, independently of the account credential file.
            File.WriteAllLines(EnabledVersion, new[] { release.Number.ToString(3), release.Hash });
            return target;
        }

        private static async Task Download(Release release, string path)
        {
            using (var client = Client())
            {
                var uri = release.Url;
                for (int redirects = 0; redirects <= 4; redirects++)
                {
                    if (!IsReleaseDownload(uri)) throw new UserMessage("下载地址不属于配置的 GitHub 发布渠道。");
                    using (var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2)))
                    using (var request = new HttpRequestMessage(HttpMethod.Get, uri))
                    {
                        request.Headers.Accept.ParseAdd(AssetMediaType);
                        if (uri.Host == "api.github.com") request.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", ApiVersion);
                        using (var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false))
                        {
                            if ((int)response.StatusCode >= 300 && (int)response.StatusCode < 400 && response.Headers.Location != null)
                            { uri = new Uri(uri, response.Headers.Location); continue; }
                            if (!response.IsSuccessStatusCode) throw new UserMessage("GitHub 下载未完成，请重试。");
                            if (response.Content.Headers.ContentType != null && response.Content.Headers.ContentType.MediaType.IndexOf("json", StringComparison.OrdinalIgnoreCase) >= 0)
                                throw new UserMessage("GitHub 返回了发布信息而非程序文件，未进行更新。");
                            using (var input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                            using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                            {
                                var buffer = new byte[65536];
                                int count, total = 0;
                                while ((count = await input.ReadAsync(buffer, 0, buffer.Length, timeout.Token).ConfigureAwait(false)) > 0)
                                {
                                    total += count;
                                    if (total > release.Size) throw new UserMessage("下载大小不符，未进行更新。");
                                    await output.WriteAsync(buffer, 0, count, timeout.Token).ConfigureAwait(false);
                                }
                                if (total != release.Size) throw new UserMessage("下载的文件不完整，未进行更新。");
                            }
                            if (!VerifyFile(path, release.Hash)) throw new UserMessage("SHA-256 校验失败，未进行更新。");
                            return;
                        }
                    }
                }
            }
            throw new UserMessage("GitHub 下载跳转次数过多，未进行更新。");
        }

        internal static bool VerifyFile(string path, string wanted)
        {
            if (!HashPattern.IsMatch(wanted ?? "")) return false;
            using (var file = File.OpenRead(path))
            using (var sha = SHA256.Create())
                return string.Equals(BitConverter.ToString(sha.ComputeHash(file)).Replace("-", ""), wanted, StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsExpectedProduct(string file, Version version)
        {
            var info = FileVersionInfo.GetVersionInfo(file);
            return info.ProductName == "Now Coding Taskbar" && info.FileMajorPart == version.Major &&
                info.FileMinorPart == version.Minor && info.FileBuildPart == version.Build;
        }

        internal static void Launch(string path, int waitForPid, bool launchedAtLogin = false)
        {
            var args = waitForPid != 0 ? "--wait-for " + waitForPid.ToString(CultureInfo.InvariantCulture) :
                launchedAtLogin ? StartupRegistration.LaunchArgument : "";
            using (var started = Process.Start(new ProcessStartInfo(path) { UseShellExecute = false, CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(path), Arguments = args }))
            { if (started == null) throw new UserMessage("新版未能启动。可退出后重新双击程序。"); }
        }

        internal static void WaitForPrevious(string[] args)
        {
            int pid;
            if (args.Length != 2 || args[0] != "--wait-for" || !int.TryParse(args[1], out pid) || pid <= 0) return;
            try { using (var previous = Process.GetProcessById(pid)) previous.WaitForExit(12000); }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
        }
    }
}
