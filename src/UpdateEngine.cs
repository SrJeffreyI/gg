using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace VeloxOptimizer
{
    public static class UpdateEngine
    {
        public const string GitHubOwner = "SrJeffreyI";
        public const string GitHubRepo = "gg";
        public const string GitHubSiteUrl = "https://srjeffreyi.github.io/gg/";
        public const string GitHubRepoUrl = "https://github.com/SrJeffreyI/gg";
        private const string GitHubLatestApi = "https://api.github.com/repos/SrJeffreyI/gg/releases/latest";

        private static readonly object _lock = new object();
        private static DateTime _lastQuickCheck = DateTime.MinValue;
        private static DateTime _lastGitHubCheck = DateTime.MinValue;
        private static bool _cachedAvailable = false;
        private static string _cachedSummary = "";
        private static string _cachedMode = "none"; // "github", "source", "staged", "none"

        private static string _remoteVersion = "";
        private static string _remoteDownloadUrl = "";
        private static string _remoteReleaseUrl = GitHubRepoUrl + "/releases";
        private static string _remoteNotes = "";
        private static string _remoteError = "";

        private static string BaseDir { get { return AppDomain.CurrentDomain.BaseDirectory; } }

        private static string StagingDir
        {
            get
            {
                string dir = Path.Combine(Path.Combine(BaseDir, "data"), "staging");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                return dir;
            }
        }

        private static string StagedExePath { get { return Path.Combine(StagingDir, "gg_new.exe"); } }
        private static string StagedLoudMaxPath { get { return Path.Combine(StagingDir, "LoudMax64.dll"); } }

        private static string UpdateConfigPath
        {
            get
            {
                string dir = Path.Combine(BaseDir, "data");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                return Path.Combine(dir, "update_config.json");
            }
        }

        public static string GetCurrentExePath()
        {
            try { return Process.GetCurrentProcess().MainModule.FileName; }
            catch { return Path.Combine(BaseDir, "gg.exe"); }
        }

        public static string GetCurrentVersion()
        {
            try
            {
                Version v = Assembly.GetExecutingAssembly().GetName().Version;
                if (v != null) return string.Format("{0}.{1}.{2}", v.Major, v.Minor, v.Build);
            }
            catch { }
            return "3.3.0";
        }

        public static string GetSavedUpdateUrl()
        {
            try
            {
                if (!File.Exists(UpdateConfigPath)) return "";
                Dictionary<string, object> d = JsonHelper.Deserialize<Dictionary<string, object>>(File.ReadAllText(UpdateConfigPath, Encoding.UTF8));
                if (d != null && d.ContainsKey("updateUrl") && d["updateUrl"] != null)
                    return d["updateUrl"].ToString().Trim();
            }
            catch { }
            return "";
        }

        public static ActionResult SaveUpdateUrl(string url)
        {
            try
            {
                string clean = (url ?? "").Trim();
                if (!string.IsNullOrEmpty(clean) && !clean.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !clean.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                    return ActionResult.Fail("A URL de atualização deve começar com https:// ou http://");

                Dictionary<string, object> d = new Dictionary<string, object>();
                d["updateUrl"] = clean;
                File.WriteAllText(UpdateConfigPath, JsonHelper.Serialize(d), Encoding.UTF8);
                AuditLogger.Log("UPDATE_URL", "UpdateEngine", string.IsNullOrEmpty(clean) ? "URL customizada removida (usando GitHub oficial)" : clean, true);
                return ActionResult.Ok(string.IsNullOrEmpty(clean) ? "Voltou a usar o GitHub Releases oficial (SrJeffreyI/gg)." : "URL customizada salva com sucesso!");
            }
            catch (Exception ex)
            {
                return ActionResult.Fail("Erro ao salvar URL: " + ex.Message);
            }
        }

        public static bool HasLocalSourceTree()
        {
            return File.Exists(Path.Combine(BaseDir, "build.ps1")) &&
                   Directory.Exists(Path.Combine(BaseDir, "src")) &&
                   Directory.Exists(Path.Combine(BaseDir, "ui"));
        }

        public static void QuickCheck(out bool available, out string summary)
        {
            bool needGh = false;
            lock (_lock)
            {
                if ((DateTime.UtcNow - _lastGitHubCheck).TotalMinutes >= 15)
                {
                    needGh = true;
                    _lastGitHubCheck = DateTime.UtcNow; // prevent parallel stampede
                }
            }
            if (needGh)
            {
                ThreadPool.QueueUserWorkItem(delegate { CheckGitHubReleaseSilent(); EvaluateUpdateState(); });
            }

            lock (_lock)
            {
                if ((DateTime.UtcNow - _lastQuickCheck).TotalSeconds < 4.5)
                {
                    available = _cachedAvailable;
                    summary = _cachedSummary;
                    return;
                }
            }
            EvaluateUpdateState();
            lock (_lock)
            {
                available = _cachedAvailable;
                summary = _cachedSummary;
            }
        }

        public static void CheckGitHubReleaseSilent()
        {
            try
            {
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; // TLS 1.2
                using (WebClient wc = new WebClient())
                {
                    wc.Encoding = Encoding.UTF8;
                    wc.Headers.Add("User-Agent", "gg-ControlPanel/" + GetCurrentVersion());
                    wc.Headers.Add("Accept", "application/vnd.github+json");
                    string json = wc.DownloadString(GitHubLatestApi);
                    Dictionary<string, object> rel = JsonHelper.Deserialize<Dictionary<string, object>>(json);
                    if (rel == null) return;

                    string tag = rel.ContainsKey("tag_name") && rel["tag_name"] != null ? rel["tag_name"].ToString().Trim() : "";
                    string htmlUrl = rel.ContainsKey("html_url") && rel["html_url"] != null ? rel["html_url"].ToString().Trim() : (GitHubRepoUrl + "/releases");
                    string body = rel.ContainsKey("body") && rel["body"] != null ? rel["body"].ToString().Trim() : "";

                    string zipUrl = "";
                    string exeUrl = "";
                    if (rel.ContainsKey("assets") && rel["assets"] is System.Collections.IEnumerable)
                    {
                        foreach (object item in (System.Collections.IEnumerable)rel["assets"])
                        {
                            Dictionary<string, object> a = item as Dictionary<string, object>;
                            if (a == null) continue;
                            string aname = a.ContainsKey("name") && a["name"] != null ? a["name"].ToString() : "";
                            string dl = a.ContainsKey("browser_download_url") && a["browser_download_url"] != null ? a["browser_download_url"].ToString() : "";
                            if (aname.Equals("gg_Portable.zip", StringComparison.OrdinalIgnoreCase)) zipUrl = dl;
                            else if (aname.Equals("gg.exe", StringComparison.OrdinalIgnoreCase)) exeUrl = dl;
                        }
                    }

                    lock (_lock)
                    {
                        _remoteVersion = CleanVersionTag(tag);
                        _remoteDownloadUrl = !string.IsNullOrEmpty(zipUrl) ? zipUrl : exeUrl;
                        _remoteReleaseUrl = htmlUrl;
                        _remoteNotes = body.Length > 600 ? body.Substring(0, 600) + "..." : body;
                        _remoteError = "";
                        _lastGitHubCheck = DateTime.UtcNow;
                    }
                }
            }
            catch (Exception ex)
            {
                lock (_lock)
                {
                    _remoteError = ex.Message;
                    _lastGitHubCheck = DateTime.UtcNow;
                }
            }
        }

        private static string CleanVersionTag(string tag)
        {
            if (string.IsNullOrWhiteSpace(tag)) return "";
            Match m = Regex.Match(tag, @"\d+(\.\d+){1,3}");
            return m.Success ? m.Value : tag.TrimStart('v', 'V').Trim();
        }

        private static bool IsNewerVersion(string remoteVer, string currentVer)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(remoteVer)) return false;
                Version r = NormalizeVersion(remoteVer);
                Version c = NormalizeVersion(currentVer);
                return r > c;
            }
            catch { return false; }
        }

        private static Version NormalizeVersion(string s)
        {
            string clean = CleanVersionTag(s);
            string[] parts = clean.Split('.');
            int maj = parts.Length > 0 ? int.Parse(parts[0]) : 0;
            int min = parts.Length > 1 ? int.Parse(parts[1]) : 0;
            int bld = parts.Length > 2 ? int.Parse(parts[2]) : 0;
            int rev = parts.Length > 3 ? int.Parse(parts[3]) : 0;
            return new Version(maj, min, bld, rev);
        }

        private static void EvaluateUpdateState()
        {
            bool avail = false;
            string sum = "Você está na versão mais recente (GitHub SrJeffreyI/gg).";
            string mode = "none";

            try
            {
                string curVer = GetCurrentVersion();
                string remVer, remDl;
                lock (_lock) { remVer = _remoteVersion; remDl = _remoteDownloadUrl; }

                string exePath = GetCurrentExePath();
                DateTime exeTime = File.Exists(exePath) ? File.GetLastWriteTimeUtc(exePath) : DateTime.MinValue;

                // 1. Staged binary ready
                if (File.Exists(StagedExePath) && new FileInfo(StagedExePath).Length > 100000)
                {
                    avail = true;
                    mode = "staged";
                    sum = "Nova versão pronta em staging — clique para aplicar agora sem fechar a janela!";
                }
                // 2. Newer GitHub Release available (works on ANY PC — Windows 10 & 11!)
                else if (!string.IsNullOrEmpty(remVer) && !string.IsNullOrEmpty(remDl) && IsNewerVersion(remVer, curVer))
                {
                    avail = true;
                    mode = "github";
                    sum = string.Format("Nova versão v{0} disponível no GitHub Releases! Clique para baixar e aplicar automaticamente.", remVer);
                }
                // 3. Local dev source tree newer than running gg.exe
                else if (HasLocalSourceTree())
                {
                    DateTime newestSrc = GetNewestLocalSourceUtc();
                    if (newestSrc > exeTime.AddSeconds(3))
                    {
                        avail = true;
                        mode = "source";
                        sum = "Alterações locais detectadas em src/ ou ui/ — clique para recompilar e aplicar automaticamente!";
                    }
                }
            }
            catch { }

            lock (_lock)
            {
                _lastQuickCheck = DateTime.UtcNow;
                _cachedAvailable = avail;
                _cachedSummary = sum;
                _cachedMode = mode;
            }
        }

        private static DateTime GetNewestLocalSourceUtc()
        {
            DateTime max = DateTime.MinValue;
            try
            {
                string srcDir = Path.Combine(BaseDir, "src");
                if (Directory.Exists(srcDir))
                {
                    foreach (string f in Directory.GetFiles(srcDir, "*.cs"))
                    {
                        DateTime t = File.GetLastWriteTimeUtc(f);
                        if (t > max) max = t;
                    }
                }
                string uiDir = Path.Combine(BaseDir, "ui");
                if (Directory.Exists(uiDir))
                {
                    foreach (string f in Directory.GetFiles(uiDir))
                    {
                        DateTime t = File.GetLastWriteTimeUtc(f);
                        if (t > max) max = t;
                    }
                }
            }
            catch { }
            return max;
        }

        public static UpdateStatusInfo GetStatus(bool forceGitHubCheck)
        {
            if (forceGitHubCheck || string.IsNullOrEmpty(_remoteVersion))
            {
                CheckGitHubReleaseSilent();
            }
            EvaluateUpdateState();
            UpdateStatusInfo info = new UpdateStatusInfo();
            info.CurrentVersion = GetCurrentVersion();
            info.BuildTimestamp = File.Exists(GetCurrentExePath())
                ? File.GetLastWriteTime(GetCurrentExePath()).ToString("dd/MM/yyyy HH:mm:ss")
                : "";
            info.HasLocalSource = HasLocalSourceTree();
            info.UpdateUrl = GetSavedUpdateUrl();
            info.SiteUrl = GitHubSiteUrl;
            info.RepoUrl = GitHubRepoUrl;
            lock (_lock)
            {
                info.UpdateAvailable = _cachedAvailable;
                info.Summary = _cachedSummary;
                info.UpdateMode = _cachedMode;
                info.LatestRemoteVersion = _remoteVersion;
                info.ReleaseUrl = _remoteReleaseUrl;
                info.ReleaseNotes = _remoteNotes;
            }
            return info;
        }

        public static ActionResult BuildAndApplyUpdate(int currentPort, string currentBootId)
        {
            try
            {
                CheckGitHubReleaseSilent();
                EvaluateUpdateState();
                string mode;
                string remDl;
                lock (_lock) { mode = _cachedMode; remDl = _remoteDownloadUrl; }

                // 1. Staged local binary ready
                if (File.Exists(StagedExePath) && new FileInfo(StagedExePath).Length > 100000)
                {
                    return LaunchAtomicSwapAndRestart(StagedExePath, currentPort, currentBootId);
                }

                // 2. Newer GitHub Release available -> download & apply automatically!
                if (mode == "github" && !string.IsNullOrEmpty(remDl))
                {
                    return DownloadFromUrlAndApply(remDl, currentPort, currentBootId);
                }

                // 3. Local source tree rebuild (development PC)
                if (HasLocalSourceTree())
                {
                    string buildScript = Path.Combine(BaseDir, "build.ps1");
                    string output;
                    int ec = CommandRunner.RunWithExitCode("powershell.exe",
                        string.Format("-NoProfile -ExecutionPolicy Bypass -File \"{0}\" -OutPath \"{1}\"", buildScript, StagedExePath),
                        45000, out output);

                    if (ec != 0 || !File.Exists(StagedExePath))
                    {
                        string errDetail = string.IsNullOrWhiteSpace(output) ? ("Código " + ec) : output.Trim();
                        SupportEngine.LogError("ERROR", "UpdateEngine.Build", "Falha ao compilar atualização local", errDetail);
                        return ActionResult.Fail("Falha ao compilar atualização: " + (errDetail.Length > 260 ? errDetail.Substring(0, 260) : errDetail));
                    }
                    return LaunchAtomicSwapAndRestart(StagedExePath, currentPort, currentBootId);
                }

                // 4. Fallback: if user explicitly clicked "Aplicar" on another PC and GitHub has a release download URL, reinstall latest from GitHub!
                if (!string.IsNullOrEmpty(remDl))
                {
                    return DownloadFromUrlAndApply(remDl, currentPort, currentBootId);
                }

                return ActionResult.Fail("Nenhuma atualização disponível no momento no GitHub (SrJeffreyI/gg).");
            }
            catch (Exception ex)
            {
                SupportEngine.LogError("ERROR", "UpdateEngine.BuildAndApply", ex.Message, ex.ToString());
                return ActionResult.Fail("Erro ao aplicar atualização: " + ex.Message);
            }
        }

        public static ActionResult StageUploadedBytesAndApply(string fileName, byte[] data, int currentPort, string currentBootId)
        {
            try
            {
                if (data == null || data.Length < 50000)
                    return ActionResult.Fail("Arquivo de atualização muito pequeno ou inválido.");
                if (data.Length > 25 * 1024 * 1024)
                    return ActionResult.Fail("Arquivo excede o limite de 25 MB.");

                string ext = Path.GetExtension(fileName ?? "").ToLowerInvariant();
                if (ext == ".exe")
                {
                    if (data[0] != 0x4D || data[1] != 0x5A)
                        return ActionResult.Fail("O arquivo .exe selecionado não é um executável Windows válido.");
                    File.WriteAllBytes(StagedExePath, data);
                }
                else if (ext == ".zip")
                {
                    if (data[0] != 0x50 || data[1] != 0x4B)
                        return ActionResult.Fail("O arquivo .zip selecionado está corrompido ou inválido.");

                    string zipTmp = Path.Combine(StagingDir, "upload_pkg.zip");
                    string unzipDir = Path.Combine(StagingDir, "unzipped");
                    if (Directory.Exists(unzipDir)) Directory.Delete(unzipDir, true);
                    File.WriteAllBytes(zipTmp, data);

                    string outTxt;
                    int ec = CommandRunner.RunWithExitCode("powershell.exe",
                        string.Format("-NoProfile -Command \"Expand-Archive -Path '{0}' -DestinationPath '{1}' -Force\"", zipTmp.Replace("'", "''"), unzipDir.Replace("'", "''")),
                        25000, out outTxt);
                    try { File.Delete(zipTmp); } catch { }

                    if (ec != 0)
                        return ActionResult.Fail("Falha ao extrair pacote ZIP: " + outTxt);

                    string[] foundExes = Directory.GetFiles(unzipDir, "gg.exe", SearchOption.AllDirectories);
                    if (foundExes.Length == 0)
                        return ActionResult.Fail("Nenhum 'gg.exe' foi encontrado dentro deste arquivo ZIP.");

                    File.Copy(foundExes[0], StagedExePath, true);

                    string[] foundDlls = Directory.GetFiles(unzipDir, "LoudMax64.dll", SearchOption.AllDirectories);
                    if (foundDlls.Length > 0)
                        File.Copy(foundDlls[0], StagedLoudMaxPath, true);

                    try { Directory.Delete(unzipDir, true); } catch { }
                }
                else
                {
                    return ActionResult.Fail("Envie um arquivo 'gg.exe' ou 'gg_Portable.zip'.");
                }

                return LaunchAtomicSwapAndRestart(StagedExePath, currentPort, currentBootId);
            }
            catch (Exception ex)
            {
                SupportEngine.LogError("ERROR", "UpdateEngine.Upload", ex.Message, ex.ToString());
                return ActionResult.Fail("Erro ao processar arquivo de atualização: " + ex.Message);
            }
        }

        public static ActionResult DownloadFromUrlAndApply(string url, int currentPort, string currentBootId)
        {
            string targetUrl = string.IsNullOrWhiteSpace(url) ? GetSavedUpdateUrl() : url.Trim();
            if (string.IsNullOrWhiteSpace(targetUrl))
            {
                CheckGitHubReleaseSilent();
                lock (_lock) { targetUrl = _remoteDownloadUrl; }
            }
            if (string.IsNullOrWhiteSpace(targetUrl))
                return ActionResult.Fail("Nenhum link de atualização disponível no GitHub ou na URL customizada.");

            try
            {
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; // TLS 1.2
                using (WebClient wc = new WebClient())
                {
                    wc.Headers.Add("User-Agent", "gg-ControlPanel-Updater/" + GetCurrentVersion());
                    byte[] bytes = wc.DownloadData(targetUrl);
                    string guessName = (bytes.Length >= 2 && bytes[0] == 0x50 && bytes[1] == 0x4B) ? "gg_Portable.zip" : "gg.exe";
                    return StageUploadedBytesAndApply(guessName, bytes, currentPort, currentBootId);
                }
            }
            catch (Exception ex)
            {
                SupportEngine.LogError("ERROR", "UpdateEngine.DownloadUrl", ex.Message, ex.ToString());
                return ActionResult.Fail("Falha ao baixar atualização: " + ex.Message);
            }
        }

        private static ActionResult LaunchAtomicSwapAndRestart(string stagedExe, int currentPort, string currentBootId)
        {
            if (!File.Exists(stagedExe))
                return ActionResult.Fail("Binário staged não encontrado em: " + stagedExe);

            string currentExe = GetCurrentExePath();
            int currentPid = Process.GetCurrentProcess().Id;
            string swapScript = Path.Combine(StagingDir, "apply_update.ps1");
            string assetsDir = Path.Combine(BaseDir, "assets");

            StringBuilder ps = new StringBuilder();
            ps.AppendLine("$ErrorActionPreference = 'SilentlyContinue'");
            ps.AppendLine("try { Wait-Process -Id " + currentPid + " -Timeout 8 } catch {}");
            ps.AppendLine("Start-Sleep -Milliseconds 250");
            ps.AppendLine("$src = '" + stagedExe.Replace("'", "''") + "'");
            ps.AppendLine("$dst = '" + currentExe.Replace("'", "''") + "'");
            ps.AppendLine("$swapped = $false");
            ps.AppendLine("for ($i = 0; $i -lt 20; $i++) {");
            ps.AppendLine("  try {");
            ps.AppendLine("    Copy-Item -Path $src -Destination $dst -Force -ErrorAction Stop");
            ps.AppendLine("    $swapped = $true");
            ps.AppendLine("    break");
            ps.AppendLine("  } catch { Start-Sleep -Milliseconds 250 }");
            ps.AppendLine("}");
            ps.AppendLine("if ($swapped) { Remove-Item -Path $src -Force -ErrorAction SilentlyContinue }");
            ps.AppendLine("$dllSrc = '" + StagedLoudMaxPath.Replace("'", "''") + "'");
            ps.AppendLine("$assetsDir = '" + assetsDir.Replace("'", "''") + "'");
            ps.AppendLine("if (Test-Path $dllSrc) {");
            ps.AppendLine("  if (-not (Test-Path $assetsDir)) { New-Item -ItemType Directory -Path $assetsDir -Force | Out-Null }");
            ps.AppendLine("  Copy-Item -Path $dllSrc -Destination (Join-Path $assetsDir 'LoudMax64.dll') -Force");
            ps.AppendLine("  Remove-Item -Path $dllSrc -Force -ErrorAction SilentlyContinue");
            ps.AppendLine("}");
            ps.AppendLine("Start-Process -FilePath $dst -ArgumentList '--port=" + currentPort + "','--restarting' -WorkingDirectory '" + BaseDir.TrimEnd('\\').Replace("'", "''") + "'");
            File.WriteAllText(swapScript, ps.ToString(), new UTF8Encoding(false));

            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = "powershell.exe";
            psi.Arguments = string.Format("-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{0}\"", swapScript);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            Process.Start(psi);

            AuditLogger.Log("UPDATE_APPLY", "gg.exe", "Hot-swap atômico iniciado na porta " + currentPort, true);

            Dictionary<string, object> data = new Dictionary<string, object>();
            data["restarting"] = true;
            data["oldBootId"] = currentBootId;
            data["port"] = currentPort;

            Program.RequestGracefulShutdownForRestart();

            return ActionResult.Ok("Aplicando atualização... O painel vai reconectar automaticamente nesta mesma janela em ~2 segundos!", data);
        }
    }
}
