using NLog;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace XboxGamingBarHelper.Services
{
    /// <summary>
    /// Finds and installs newer releases of GoTweaks from GitHub.
    ///
    /// An update is the normal setup (GoTweaksSetup_*.exe), so it does everything a manual
    /// install does. The setup closes the helper and its task, which can take a child process
    /// with it, so it runs from a scheduled task of its own. It gets admin rights that way
    /// without a prompt, so it is only started when it is signed with the key of the
    /// installed version (<see cref="UpdateSignature"/>).
    /// </summary>
    internal static class GoTweaksUpdateService
    {
        // The number of the repository. Unlike its name, nobody else can ever get it.
        // GitHub leaves drafts and pre-releases (betas) out of "latest".
        private const string LatestReleaseUrl = "https://api.github.com/repositories/1511826062/releases/latest";
        private const string UpdateTaskName = "GoTweaks\\GoTweaksUpdate";
        private const long MaxSetupSize = 300L * 1024 * 1024;
        private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(6);
        private static readonly TimeSpan DownloadTimeout = TimeSpan.FromMinutes(10);
        // The setup closes the helper after a few seconds. Still being here means it failed.
        private static readonly TimeSpan SetupTimeout = TimeSpan.FromMinutes(3);

        private static readonly Logger Logger = LogManager.GetCurrentClassLogger();
        private static readonly HttpClient _http = CreateHttpClient();
        private static readonly SemaphoreSlim _checkLock = new SemaphoreSlim(1, 1);
        private static int _installing;
        private static DateTime _lastCheckUtc;
        private static GoTweaksUpdateResult _lastResult;

        // The folder of the setup's own files. Only administrators can write to it.
        private static readonly string InstallFolder =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "GoTweaks");
        private static readonly string UpdateFolder = Path.Combine(InstallFolder, "Update");
        private static readonly string CertificatePath = Path.Combine(InstallFolder, "GoTweaks.cer");

        private static HttpClient CreateHttpClient()
        {
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                ServicePointManager.SecurityProtocol |= (SecurityProtocolType)12288; // Tls13
            }
            catch { }
            var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            // GitHub API requires a UA header on every request.
            client.DefaultRequestHeaders.Add("User-Agent", "GoTweaks-UpdateCheck/1.0");
            client.DefaultRequestHeaders.Add("Accept", "application/vnd.github+json");
            return client;
        }

        /// <summary>
        /// Looks for a newer release. Answers from the last check if that is recent enough,
        /// unless <paramref name="force"/> is set.
        /// </summary>
        public static async Task<GoTweaksUpdateResult> CheckAsync(string currentVersion, bool force)
        {
            await _checkLock.WaitAsync();
            try
            {
                var last = _lastResult;
                bool recent = last != null && !last.CheckFailed && DateTime.UtcNow - _lastCheckUtc < CheckInterval;
                if (_installing != 0 || (recent && !force)) return last;

                var result = new GoTweaksUpdateResult { CurrentVersion = currentVersion ?? "" };
                try
                {
                    using (var response = await _http.GetAsync(LatestReleaseUrl))
                    {
                        if (response.IsSuccessStatusCode)
                        {
                            ReadRelease(await response.Content.ReadAsStringAsync(), result);
                        }
                        else if (response.StatusCode != HttpStatusCode.NotFound) // nothing released yet
                        {
                            result.CheckFailed = true;
                            Logger.Warn($"Update check: GitHub answered HTTP {(int)response.StatusCode}");
                        }
                    }
                }
                catch (Exception ex)
                {
                    result.CheckFailed = true;
                    Logger.Warn($"Update check failed: {ex.Message}");
                }

                Logger.Info($"Update check: current={result.CurrentVersion}, latest={result.LatestVersion}, update={result.IsUpdateAvailable}, failed={result.CheckFailed}");
                _lastCheckUtc = DateTime.UtcNow;
                _lastResult = result;
                return result;
            }
            finally
            {
                _checkLock.Release();
            }
        }

        /// <summary>
        /// Fills in the version and the setup of a release as GitHub describes it.
        /// </summary>
        internal static void ReadRelease(string json, GoTweaksUpdateResult result)
        {
            using (var doc = JsonDocument.Parse(json))
            {
                var release = doc.RootElement;
                string tag = release.GetProperty("tag_name").GetString() ?? "";
                result.LatestVersion = tag.Trim().TrimStart('v', 'V');
                if (!IsNewer(result.LatestVersion, result.CurrentVersion)) return;

                foreach (var asset in release.GetProperty("assets").EnumerateArray())
                {
                    string name = asset.GetProperty("name").GetString() ?? "";
                    if (!name.StartsWith("GoTweaksSetup_", StringComparison.OrdinalIgnoreCase)
                        || !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;

                    result.DownloadUrl = asset.GetProperty("browser_download_url").GetString();
                    result.DownloadSize = asset.GetProperty("size").GetInt64();
                    result.IsUpdateAvailable = true;
                    return;
                }
                Logger.Warn($"Release {tag} has no GoTweaksSetup_*.exe");
            }
        }

        /// <summary>
        /// Downloads the update found by the last check and starts its setup, which then closes
        /// this helper. <paramref name="changed"/> gets every new state for the widget.
        /// </summary>
        public static async Task InstallAsync(Action<GoTweaksUpdateResult> changed)
        {
            var update = _lastResult;
            if (update == null || !update.IsUpdateAvailable) return;
            if (Interlocked.Exchange(ref _installing, 1) != 0) return;

            void Report(string state, string error = "")
            {
                update.State = state;
                update.Error = error;
                changed(update);
            }

            string setup = Path.Combine(UpdateFolder, "GoTweaksSetup.exe");
            try
            {
                Report("downloading");
                if (!File.Exists(CertificatePath))
                    throw new UpdateException("Please install this version with the setup from the Releases page.");
                Directory.CreateDirectory(UpdateFolder);
                await DownloadAsync(update.DownloadUrl, update.DownloadSize, setup);
                CheckSetup(setup, CertificatePath, update.CurrentVersion);

                Report("installing");
                RunInOwnTask(setup, "/SILENT /NORESTART /UPDATE=1");
                await Task.Delay(SetupTimeout);
                throw new UpdateException("The setup didn't finish. Details are in %TEMP%\\GoTweaks-Setup.log.");
            }
            catch (Exception ex)
            {
                Logger.Error($"Update to {update.LatestVersion} failed: {ex}");
                try { File.Delete(setup); } catch { }
                Interlocked.Exchange(ref _installing, 0);
                Report("", ex is UpdateException ? ex.Message : $"Update failed: {ex.Message}");
            }
        }

        private static async Task DownloadAsync(string url, long size, string target)
        {
            var uri = new Uri(url);
            if (uri.Scheme != "https" || uri.Host != "github.com" || size <= 0 || size > MaxSetupSize)
                throw new UpdateException("The release has an unexpected download.");

            Logger.Info($"Downloading {url} ({size} bytes)");
            using (var timeout = new CancellationTokenSource(DownloadTimeout))
            using (var response = await _http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, timeout.Token))
            // .NET Framework only gives up a read that hangs when its connection is closed.
            using (timeout.Token.Register(response.Dispose))
            {
                response.EnsureSuccessStatusCode();
                try
                {
                    using (var source = await response.Content.ReadAsStreamAsync())
                    using (var file = File.Create(target))
                    {
                        var buffer = new byte[81920];
                        int read;
                        while ((read = await source.ReadAsync(buffer, 0, buffer.Length)) > 0)
                        {
                            if (file.Length + read > size) throw new UpdateException("The download has the wrong size.");
                            file.Write(buffer, 0, read);
                        }
                        if (file.Length != size) throw new UpdateException("The download is incomplete.");
                    }
                }
                catch (Exception) when (timeout.IsCancellationRequested)
                {
                    throw new UpdateException("The download took too long.");
                }
            }
        }

        /// <summary>
        /// Throws unless the setup is unchanged, comes from whoever made the installed version
        /// and is newer than that.
        /// </summary>
        internal static void CheckSetup(string setup, string certificatePath, string currentVersion)
        {
            string signer = UpdateSignature.GetTrustedSigner(setup);
            string expected = UpdateSignature.GetThumbprint(certificatePath);
            if (signer == null || !string.Equals(signer, expected, StringComparison.OrdinalIgnoreCase))
            {
                Logger.Error($"Setup is signed by {signer ?? "nobody trusted"}, expected {expected}");
                throw new UpdateException("The download isn't signed by GoTweaks, so it wasn't installed.");
            }

            // Of the signed file, not of the release: an old setup could be offered as a new one.
            string version = FileVersionInfo.GetVersionInfo(setup).FileVersion?.Trim();
            if (!IsNewer(version, currentVersion))
                throw new UpdateException($"The download is version {version}, which isn't newer.");
            Logger.Info($"Setup {version} is signed by {signer}");
        }

        /// <summary>
        /// Runs the setup or the uninstaller from a one-time task. Made from XML, because a task
        /// made with schtasks parameters doesn't start on battery.
        /// </summary>
        internal static void RunInOwnTask(string program, string arguments)
        {
            string user = WindowsIdentity.GetCurrent().User.Value;
            string xml = $@"<?xml version=""1.0"" encoding=""UTF-16""?>
<Task version=""1.2"" xmlns=""http://schemas.microsoft.com/windows/2004/02/mit/task"">
  <Principals>
    <Principal id=""Author"">
      <UserId>{user}</UserId>
      <LogonType>InteractiveToken</LogonType>
      <RunLevel>HighestAvailable</RunLevel>
    </Principal>
  </Principals>
  <Settings>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <ExecutionTimeLimit>PT30M</ExecutionTimeLimit>
    <Priority>5</Priority>
  </Settings>
  <Actions Context=""Author"">
    <Exec>
      <Command>{System.Security.SecurityElement.Escape(program)}</Command>
      <Arguments>{System.Security.SecurityElement.Escape(arguments)}</Arguments>
    </Exec>
  </Actions>
</Task>";
            Directory.CreateDirectory(UpdateFolder);
            string xmlPath = Path.Combine(UpdateFolder, "task.xml");
            File.WriteAllText(xmlPath, xml, Encoding.Unicode);
            RunSchtasks($"/Create /TN \"{UpdateTaskName}\" /XML \"{xmlPath}\" /F");
            RunSchtasks($"/Run /TN \"{UpdateTaskName}\"");
            Logger.Info($"Started {program} {arguments}");
        }

        private static void RunSchtasks(string arguments)
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = arguments,
                UseShellExecute = false,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            using (var process = Process.Start(startInfo))
            {
                string error = process.StandardError.ReadToEnd();
                process.WaitForExit();
                if (process.ExitCode != 0) throw new InvalidOperationException($"schtasks {arguments}: {error.Trim()}");
            }
        }

        /// <summary>
        /// Removes what the last update left behind. The setup starts the new helper while it is
        /// still running itself, so this waits until it is done.
        /// </summary>
        public static async Task CleanUpAsync()
        {
            if (!Directory.Exists(UpdateFolder)) return;
            await Task.Delay(TimeSpan.FromMinutes(2));
            if (_installing != 0) return;
            try
            {
                Directory.Delete(UpdateFolder, true);
                RunSchtasks($"/Delete /TN \"{UpdateTaskName}\" /F");
                Logger.Info("Files of the last update removed");
            }
            catch (Exception ex)
            {
                Logger.Warn($"Could not remove the files of the last update: {ex.Message}");
            }
        }

        /// <summary>
        /// Compares dotted version numbers. False if one of them can't be read.
        /// </summary>
        internal static bool IsNewer(string candidate, string current)
        {
            var c = ParseVersion(candidate);
            var i = ParseVersion(current);
            if (c == null || i == null) return false;
            int len = Math.Max(c.Length, i.Length);
            for (int k = 0; k < len; k++)
            {
                long a = k < c.Length ? c[k] : 0;
                long b = k < i.Length ? i[k] : 0;
                if (a != b) return a > b;
            }
            return false;
        }

        private static long[] ParseVersion(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            var parts = s.Trim().Split('.');
            var numbers = new long[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                if (!parts[i].All(char.IsDigit) || !long.TryParse(parts[i], out numbers[i])) return null;
            }
            return numbers;
        }

        // Its message is meant for the user.
        internal sealed class UpdateException : Exception
        {
            public UpdateException(string message) : base(message) { }
        }
    }

    internal sealed class GoTweaksUpdateResult
    {
        public bool IsUpdateAvailable { get; set; }
        public bool CheckFailed { get; set; }
        public string CurrentVersion { get; set; } = "";
        public string LatestVersion { get; set; } = "";
        public string State { get; set; } = ""; // "downloading", "installing" or empty
        public string Error { get; set; } = ""; // of the last try to install

        [System.Text.Json.Serialization.JsonIgnore]
        public string DownloadUrl { get; set; }
        [System.Text.Json.Serialization.JsonIgnore]
        public long DownloadSize { get; set; }

        public string ToJson()
        {
            return JsonSerializer.Serialize(this, new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            });
        }
    }
}
