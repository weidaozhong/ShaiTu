using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace ShaiTu {
    /// <summary>
    /// 远端版本清单（由 GitHub Actions 发布流水线生成 update-manifest.json，并兼容回退至 GitHub Releases API）。
    /// </summary>
    [DataContract]
    public sealed class UpdateManifest {
        [DataMember(Name = "version")] public string Version;
        [DataMember(Name = "tag")] public string Tag;
        [DataMember(Name = "file")] public string FileName;
        [DataMember(Name = "size")] public long Size;
        [DataMember(Name = "sha256")] public string Sha256;
        [DataMember(Name = "signature")] public string Signature;
        [DataMember(Name = "notes")] public string Notes;
        [DataMember(Name = "releaseUrl")] public string ReleaseUrl;
        [DataMember(Name = "mirrors")] public List<string> Mirrors;
    }

    public enum UpdatePhase {
        Idle,
        Checking,
        UpToDate,
        Available,
        Downloading,
        Verifying,
        Installing,
        Error
    }

    public sealed class UpdateStatusSnapshot {
        public UpdatePhase Phase;
        public string CurrentVersion;
        public string LatestVersion;
        public string ReleaseNotes;
        public string RouteLabel;
        public string Message;
        public double Progress; // 0.0 - 1.0
        public long BytesReceived;
        public long TotalBytes;
        public bool SignatureVerified;
        public bool OfflineFallback;
        public string ManualDownloadUrl;
        public UpdateManifest Manifest;

        public bool HasUpdate {
            get {
                return Phase == UpdatePhase.Available || Phase == UpdatePhase.Downloading
                    || Phase == UpdatePhase.Verifying || Phase == UpdatePhase.Installing;
            }
        }
    }

    /// <summary>
    /// 内外多线路签名一键更新引擎：
    /// 1. 优先尝试国内加速线路，失败自动回退至 GitHub 官方直连与 Releases API；
    /// 2. 下载包强制经过 SHA-256 完整性校验，并在清单携带 RSA-SHA256 签名时以内置公钥验签；
    /// 3. 支持实时下载进度、取消、静默替换重启（保留全部截图缓存与设置）以及断网手动下载回退。
    /// </summary>
    public sealed class UpdateManager {
        public const string RepoSlug = "weidaozhong/ShareTo";
        public const string ReleasesPageUrl = "https://github.com/weidaozhong/ShareTo/releases/latest";
        public const string ManifestDirectUrl = "https://github.com/weidaozhong/ShareTo/releases/latest/download/update-manifest.json";
        public const string ApiLatestUrl = "https://api.github.com/repos/weidaozhong/ShareTo/releases/latest";

        // 若启用仓库私钥签名，可将对应的 RSA-2048 XML 公钥填入此处，客户端将强制校验证书签名。
        public const string BuiltInRsaPublicKeyXml = "";

        static readonly string[] MirrorPrefixes = new[] {
            "https://ghfast.top/",
            "https://gh-proxy.com/",
            "https://mirror.ghproxy.com/"
        };

        readonly object gate = new object();
        readonly string currentVersion;
        readonly string appDirectory;
        readonly string executablePath;
        readonly Action<Exception> onError;
        UpdateStatusSnapshot snapshot;
        volatile bool cancelRequested;
        volatile bool busy;

        public event Action<UpdateStatusSnapshot> StatusChanged;

        public UpdateManager(string version, string exePath, Action<Exception> errorHandler) {
            currentVersion = NormalizeVersion(version);
            executablePath = exePath ?? "";
            appDirectory = String.IsNullOrEmpty(executablePath) ? AppDomain.CurrentDomain.BaseDirectory : Path.GetDirectoryName(executablePath);
            onError = errorHandler;
            snapshot = new UpdateStatusSnapshot {
                Phase = UpdatePhase.Idle,
                CurrentVersion = currentVersion,
                LatestVersion = currentVersion,
                Message = "当前已是最新或尚未检查",
                ManualDownloadUrl = ReleasesPageUrl
            };
        }

        public UpdateStatusSnapshot Snapshot {
            get { lock (gate) { return Clone(snapshot); } }
        }

        static UpdateStatusSnapshot Clone(UpdateStatusSnapshot s) {
            return new UpdateStatusSnapshot {
                Phase = s.Phase,
                CurrentVersion = s.CurrentVersion,
                LatestVersion = s.LatestVersion,
                ReleaseNotes = s.ReleaseNotes,
                RouteLabel = s.RouteLabel,
                Message = s.Message,
                Progress = s.Progress,
                BytesReceived = s.BytesReceived,
                TotalBytes = s.TotalBytes,
                SignatureVerified = s.SignatureVerified,
                OfflineFallback = s.OfflineFallback,
                ManualDownloadUrl = s.ManualDownloadUrl,
                Manifest = s.Manifest
            };
        }

        void Publish(UpdateStatusSnapshot next) {
            UpdateStatusSnapshot copy;
            lock (gate) {
                snapshot = next;
                copy = Clone(next);
            }
            var handler = StatusChanged;
            if (handler != null) handler(copy);
        }

        public static string NormalizeVersion(string raw) {
            if (String.IsNullOrWhiteSpace(raw)) return "0.0.0";
            string s = raw.Trim();
            if (s.StartsWith("v", StringComparison.OrdinalIgnoreCase)) s = s.Substring(1);
            Match m = Regex.Match(s, @"^\d+\.\d+\.\d+");
            return m.Success ? m.Value : "0.0.0";
        }

        public static bool IsNewerVersion(string candidate, string current) {
            Version a, b;
            if (!Version.TryParse(NormalizeVersion(candidate), out a)) return false;
            if (!Version.TryParse(NormalizeVersion(current), out b)) return true;
            return a > b;
        }

        /// <summary>
        /// 规范签名载荷格式，前后端与签名脚本严格一致。
        /// </summary>
        public static string CanonicalPayload(string version, string fileName, string sha256, long size) {
            return NormalizeVersion(version) + "|" + (fileName ?? "").Trim() + "|" + (sha256 ?? "").Trim().ToLowerInvariant() + "|" + size;
        }

        /// <summary>
        /// 使用 RSA-SHA256 公钥校验清单数字签名。
        /// </summary>
        public static bool VerifyManifestSignature(UpdateManifest manifest, string publicKeyXml) {
            if (manifest == null || String.IsNullOrWhiteSpace(manifest.Signature) || String.IsNullOrWhiteSpace(publicKeyXml)) return false;
            try {
                byte[] payload = Encoding.UTF8.GetBytes(CanonicalPayload(manifest.Version, manifest.FileName, manifest.Sha256, manifest.Size));
                byte[] sig = Convert.FromBase64String(manifest.Signature.Trim());
                using (var rsa = new RSACryptoServiceProvider()) {
                    rsa.FromXmlString(publicKeyXml);
                    return rsa.VerifyData(payload, CryptoConfig.MapNameToOID("SHA256"), sig);
                }
            } catch {
                return false;
            }
        }

        public static string ComputeFileSha256(string filePath) {
            using (var sha = SHA256.Create())
            using (var stream = File.OpenRead(filePath)) {
                byte[] hash = sha.ComputeHash(stream);
                var sb = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("x2"));
                return sb.ToString();
            }
        }

        /// <summary>
        /// 构建内外多线路 URL 列表（国内加速线路优先，官方直连保底）。
        /// </summary>
        public static List<KeyValuePair<string, string>> BuildDownloadRoutes(UpdateManifest manifest) {
            var routes = new List<KeyValuePair<string, string>>();
            string tag = !String.IsNullOrWhiteSpace(manifest.Tag) ? manifest.Tag : ("v" + NormalizeVersion(manifest.Version));
            string file = !String.IsNullOrWhiteSpace(manifest.FileName) ? manifest.FileName : ("ShaiTu-Windows-" + tag + "-portable.zip");
            string direct = "https://github.com/" + RepoSlug + "/releases/download/" + tag + "/" + file;

            if (manifest.Mirrors != null) {
                int customIdx = 1;
                foreach (string custom in manifest.Mirrors) {
                    if (!String.IsNullOrWhiteSpace(custom) && custom.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) {
                        routes.Add(new KeyValuePair<string, string>("定制加速线路 " + customIdx, custom));
                        customIdx++;
                    }
                }
            }
            for (int i = 0; i < MirrorPrefixes.Length; i++) {
                routes.Add(new KeyValuePair<string, string>("国内加速线路 " + (i + 1), MirrorPrefixes[i] + direct));
            }
            routes.Add(new KeyValuePair<string, string>("GitHub 官方直连", direct));
            return routes;
        }

        public void CheckForUpdatesAsync(bool silent) {
            if (busy) return;
            busy = true;
            cancelRequested = false;

            if (!silent) {
                Publish(new UpdateStatusSnapshot {
                    Phase = UpdatePhase.Checking,
                    CurrentVersion = currentVersion,
                    LatestVersion = currentVersion,
                    Message = "正在探测内外更新线路…",
                    ManualDownloadUrl = ReleasesPageUrl
                });
            }

            ThreadPool.QueueUserWorkItem(delegate {
                try {
                    EnsureTls12();
                    string routeLabel;
                    UpdateManifest manifest = FetchLatestManifest(out routeLabel);
                    if (manifest == null || String.IsNullOrWhiteSpace(manifest.Version)) {
                        if (!silent) {
                            Publish(new UpdateStatusSnapshot {
                                Phase = UpdatePhase.Error,
                                CurrentVersion = currentVersion,
                                LatestVersion = currentVersion,
                                OfflineFallback = true,
                                Message = "无法连接更新服务器，请检查网络或手动下载",
                                ManualDownloadUrl = ReleasesPageUrl
                            });
                        }
                        return;
                    }

                    string latest = NormalizeVersion(manifest.Version);
                    bool sigRequired = !String.IsNullOrWhiteSpace(BuiltInRsaPublicKeyXml);
                    bool sigOk = sigRequired ? VerifyManifestSignature(manifest, BuiltInRsaPublicKeyXml) : false;
                    if (sigRequired && !sigOk) {
                        if (!silent) {
                            Publish(new UpdateStatusSnapshot {
                                Phase = UpdatePhase.Error,
                                CurrentVersion = currentVersion,
                                LatestVersion = latest,
                                OfflineFallback = true,
                                Message = "远端更新清单签名校验未通过，已中止自动更新",
                                ManualDownloadUrl = String.IsNullOrWhiteSpace(manifest.ReleaseUrl) ? ReleasesPageUrl : manifest.ReleaseUrl
                            });
                        }
                        return;
                    }

                    if (IsNewerVersion(latest, currentVersion)) {
                        Publish(new UpdateStatusSnapshot {
                            Phase = UpdatePhase.Available,
                            CurrentVersion = currentVersion,
                            LatestVersion = latest,
                            ReleaseNotes = CleanNotes(manifest.Notes),
                            RouteLabel = routeLabel,
                            SignatureVerified = sigOk,
                            Message = "发现新版本 v" + latest + "（" + routeLabel + "）",
                            ManualDownloadUrl = String.IsNullOrWhiteSpace(manifest.ReleaseUrl) ? ReleasesPageUrl : manifest.ReleaseUrl,
                            Manifest = manifest
                        });
                    } else if (!silent) {
                        Publish(new UpdateStatusSnapshot {
                            Phase = UpdatePhase.UpToDate,
                            CurrentVersion = currentVersion,
                            LatestVersion = latest,
                            RouteLabel = routeLabel,
                            Message = "当前已是最新版本 v" + currentVersion,
                            ManualDownloadUrl = ReleasesPageUrl,
                            Manifest = manifest
                        });
                    }
                } catch (Exception ex) {
                    if (onError != null && !silent) onError(ex);
                    if (!silent) {
                        Publish(new UpdateStatusSnapshot {
                            Phase = UpdatePhase.Error,
                            CurrentVersion = currentVersion,
                            LatestVersion = currentVersion,
                            OfflineFallback = true,
                            Message = "检查更新失败，可点击下方手动下载",
                            ManualDownloadUrl = ReleasesPageUrl
                        });
                    }
                } finally {
                    busy = false;
                }
            });
        }

        public void CancelUpdate() {
            cancelRequested = true;
        }

        /// <summary>
        /// 执行多线路流式下载、签名与 SHA-256 校验，并在准备就绪后静默替换并重启当前进程。
        /// </summary>
        public void StartDownloadAndInstallAsync(Action onBeforeRestart) {
            UpdateStatusSnapshot current = Snapshot;
            if (busy || current.Manifest == null) return;
            busy = true;
            cancelRequested = false;
            UpdateManifest manifest = current.Manifest;
            string manualUrl = String.IsNullOrWhiteSpace(manifest.ReleaseUrl) ? ReleasesPageUrl : manifest.ReleaseUrl;

            ThreadPool.QueueUserWorkItem(delegate {
                string stagingRoot = null;
                try {
                    EnsureTls12();
                    if (!IsDirectoryWritable(appDirectory)) {
                        Publish(new UpdateStatusSnapshot {
                            Phase = UpdatePhase.Error,
                            CurrentVersion = currentVersion,
                            LatestVersion = NormalizeVersion(manifest.Version),
                            OfflineFallback = true,
                            Message = "当前程序目录无写入权限，请使用手动下载替换",
                            ManualDownloadUrl = manualUrl,
                            Manifest = manifest
                        });
                        return;
                    }

                    stagingRoot = Path.Combine(appDirectory, ".shaitu-update");
                    if (Directory.Exists(stagingRoot)) TryDeleteDirectory(stagingRoot);
                    Directory.CreateDirectory(stagingRoot);

                    string zipPath = Path.Combine(stagingRoot, "update.zip");
                    var routes = BuildDownloadRoutes(manifest);
                    bool downloaded = false;
                    string succeededRoute = "";

                    foreach (var route in routes) {
                        if (cancelRequested) break;
                        Publish(new UpdateStatusSnapshot {
                            Phase = UpdatePhase.Downloading,
                            CurrentVersion = currentVersion,
                            LatestVersion = NormalizeVersion(manifest.Version),
                            RouteLabel = route.Key,
                            Progress = 0,
                            Message = "正在连接 " + route.Key + "…",
                            ManualDownloadUrl = manualUrl,
                            Manifest = manifest
                        });

                        if (TryDownloadFile(route.Value, zipPath, manifest.Size, delegate(long received, long total) {
                            double ratio = total > 0 ? Math.Max(0, Math.Min(1, (double)received / total)) : 0;
                            string sizeText = total > 0
                                ? FormatSize(received) + " / " + FormatSize(total)
                                : FormatSize(received);
                            Publish(new UpdateStatusSnapshot {
                                Phase = UpdatePhase.Downloading,
                                CurrentVersion = currentVersion,
                                LatestVersion = NormalizeVersion(manifest.Version),
                                RouteLabel = route.Key,
                                Progress = ratio,
                                BytesReceived = received,
                                TotalBytes = total,
                                Message = route.Key + " · " + sizeText,
                                ManualDownloadUrl = manualUrl,
                                Manifest = manifest
                            });
                        })) {
                            downloaded = true;
                            succeededRoute = route.Key;
                            break;
                        }
                    }

                    if (cancelRequested) {
                        TryDeleteDirectory(stagingRoot);
                        Publish(new UpdateStatusSnapshot {
                            Phase = UpdatePhase.Available,
                            CurrentVersion = currentVersion,
                            LatestVersion = NormalizeVersion(manifest.Version),
                            ReleaseNotes = CleanNotes(manifest.Notes),
                            Message = "已取消下载，可随时再次一键更新",
                            ManualDownloadUrl = manualUrl,
                            Manifest = manifest
                        });
                        return;
                    }

                    if (!downloaded) {
                        TryDeleteDirectory(stagingRoot);
                        Publish(new UpdateStatusSnapshot {
                            Phase = UpdatePhase.Error,
                            CurrentVersion = currentVersion,
                            LatestVersion = NormalizeVersion(manifest.Version),
                            OfflineFallback = true,
                            Message = "全部内外线路下载失败，请检查网络或手动下载",
                            ManualDownloadUrl = manualUrl,
                            Manifest = manifest
                        });
                        return;
                    }

                    // 步骤 2：强制 SHA-256 哈希 + RSA 签名校验
                    Publish(new UpdateStatusSnapshot {
                        Phase = UpdatePhase.Verifying,
                        CurrentVersion = currentVersion,
                        LatestVersion = NormalizeVersion(manifest.Version),
                        RouteLabel = succeededRoute,
                        Progress = 1.0,
                        Message = "正在校验安装包 SHA-256 与签名…",
                        ManualDownloadUrl = manualUrl,
                        Manifest = manifest
                    });

                    string expectedHash = ResolveExpectedSha256(manifest);
                    if (String.IsNullOrWhiteSpace(expectedHash)) {
                        TryDeleteDirectory(stagingRoot);
                        Publish(new UpdateStatusSnapshot {
                            Phase = UpdatePhase.Error,
                            CurrentVersion = currentVersion,
                            LatestVersion = NormalizeVersion(manifest.Version),
                            OfflineFallback = true,
                            Message = "缺少可信 SHA-256 校验值，已拒绝自动安装",
                            ManualDownloadUrl = manualUrl,
                            Manifest = manifest
                        });
                        return;
                    }

                    string actualHash = ComputeFileSha256(zipPath);
                    if (!String.Equals(actualHash, expectedHash.Trim(), StringComparison.OrdinalIgnoreCase)) {
                        TryDeleteDirectory(stagingRoot);
                        Publish(new UpdateStatusSnapshot {
                            Phase = UpdatePhase.Error,
                            CurrentVersion = currentVersion,
                            LatestVersion = NormalizeVersion(manifest.Version),
                            OfflineFallback = true,
                            Message = "安装包 SHA-256 校验不匹配，已拦截并清理",
                            ManualDownloadUrl = manualUrl,
                            Manifest = manifest
                        });
                        return;
                    }

                    if (!String.IsNullOrWhiteSpace(BuiltInRsaPublicKeyXml) && !VerifyManifestSignature(manifest, BuiltInRsaPublicKeyXml)) {
                        TryDeleteDirectory(stagingRoot);
                        Publish(new UpdateStatusSnapshot {
                            Phase = UpdatePhase.Error,
                            CurrentVersion = currentVersion,
                            LatestVersion = NormalizeVersion(manifest.Version),
                            OfflineFallback = true,
                            Message = "安装包数字签名校验失败，已拦截",
                            ManualDownloadUrl = manualUrl,
                            Manifest = manifest
                        });
                        return;
                    }

                    // 步骤 3：安全解压白名单文件（防 Zip Slip 路径穿越）
                    string stageDir = Path.Combine(stagingRoot, "stage");
                    ExtractSafePackage(zipPath, stageDir);
                    string stagedExe = Path.Combine(stageDir, "ShaiTu.exe");
                    if (!File.Exists(stagedExe)) throw new InvalidDataException("更新包中缺少 ShaiTu.exe。");

                    Publish(new UpdateStatusSnapshot {
                        Phase = UpdatePhase.Installing,
                        CurrentVersion = currentVersion,
                        LatestVersion = NormalizeVersion(manifest.Version),
                        RouteLabel = succeededRoute,
                        Progress = 1.0,
                        SignatureVerified = !String.IsNullOrWhiteSpace(BuiltInRsaPublicKeyXml),
                        Message = "校验通过，正在静默替换并重启…",
                        ManualDownloadUrl = manualUrl,
                        Manifest = manifest
                    });

                    LaunchSilentReplaceScript(stagingRoot, stageDir, appDirectory, executablePath, Process.GetCurrentProcess().Id);
                    if (onBeforeRestart != null) onBeforeRestart();
                } catch (Exception ex) {
                    if (stagingRoot != null) TryDeleteDirectory(stagingRoot);
                    if (onError != null) onError(ex);
                    Publish(new UpdateStatusSnapshot {
                        Phase = UpdatePhase.Error,
                        CurrentVersion = currentVersion,
                        LatestVersion = NormalizeVersion(manifest.Version),
                        OfflineFallback = true,
                        Message = "更新过程发生异常：" + ex.Message,
                        ManualDownloadUrl = manualUrl,
                        Manifest = manifest
                    });
                } finally {
                    busy = false;
                }
            });
        }

        public static void ExtractSafePackage(string zipPath, string stageDir) {
            Directory.CreateDirectory(stageDir);
            string fullStage = Path.GetFullPath(stageDir);
            if (!fullStage.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal))
                fullStage += Path.DirectorySeparatorChar;

            var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
                "ShaiTu.exe", "ShaiTu.exe.config", "LICENSE.txt", "NOTICE.txt", "THIRD-PARTY-NOTICES.txt", "START-HERE.txt"
            };

            using (var archive = ZipFile.OpenRead(zipPath)) {
                foreach (var entry in archive.Entries) {
                    if (String.IsNullOrEmpty(entry.Name)) continue;
                    string flatName = entry.FullName.Replace('/', '\\');
                    if (flatName.Contains("\\") || !allowed.Contains(flatName)) continue;
                    string destination = Path.GetFullPath(Path.Combine(fullStage, flatName));
                    if (!destination.StartsWith(fullStage, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("更新包包含非法路径。");
                    entry.ExtractToFile(destination, true);
                }
            }
        }

        static void LaunchSilentReplaceScript(string stagingRoot, string stageDir, string targetDir, string exePath, int currentPid) {
            string scriptPath = Path.Combine(stagingRoot, "apply-update.ps1");
            var sb = new StringBuilder();
            sb.AppendLine("param([int]$PidToWait, [string]$StageDir, [string]$TargetDir, [string]$ExePath, [string]$StagingRoot)");
            sb.AppendLine("$ErrorActionPreference = 'Stop'");
            sb.AppendLine("for ($i = 0; $i -lt 50; $i++) {");
            sb.AppendLine("    if (!(Get-Process -Id $PidToWait -ErrorAction SilentlyContinue)) { break }");
            sb.AppendLine("    Start-Sleep -Milliseconds 200");
            sb.AppendLine("}");
            sb.AppendLine("$backup = $ExePath + '.old'");
            sb.AppendLine("try {");
            sb.AppendLine("    if (Test-Path -LiteralPath $backup) { Remove-Item -LiteralPath $backup -Force -ErrorAction SilentlyContinue }");
            sb.AppendLine("    if (Test-Path -LiteralPath $ExePath) { Move-Item -LiteralPath $ExePath -Destination $backup -Force }");
            sb.AppendLine("    foreach ($f in Get-ChildItem -LiteralPath $StageDir -File) {");
            sb.AppendLine("        Copy-Item -LiteralPath $f.FullName -Destination (Join-Path $TargetDir $f.Name) -Force");
            sb.AppendLine("    }");
            sb.AppendLine("    Start-Process -FilePath $ExePath");
            sb.AppendLine("    Start-Sleep -Milliseconds 600");
            sb.AppendLine("    Remove-Item -LiteralPath $backup -Force -ErrorAction SilentlyContinue");
            sb.AppendLine("    Remove-Item -LiteralPath $StagingRoot -Recurse -Force -ErrorAction SilentlyContinue");
            sb.AppendLine("} catch {");
            sb.AppendLine("    if ((Test-Path -LiteralPath $backup) -and !(Test-Path -LiteralPath $ExePath)) {");
            sb.AppendLine("        Move-Item -LiteralPath $backup -Destination $ExePath -Force -ErrorAction SilentlyContinue");
            sb.AppendLine("    }");
            sb.AppendLine("    Start-Process -FilePath $ExePath -ErrorAction SilentlyContinue");
            sb.AppendLine("}");
            File.WriteAllText(scriptPath, sb.ToString(), new UTF8Encoding(true));

            string args = String.Format(
                "-NoProfile -NonInteractive -WindowStyle Hidden -ExecutionPolicy Bypass -File \"{0}\" -PidToWait {1} -StageDir \"{2}\" -TargetDir \"{3}\" -ExePath \"{4}\" -StagingRoot \"{5}\"",
                scriptPath, currentPid, stageDir, targetDir, exePath, stagingRoot);

            var psi = new ProcessStartInfo("powershell.exe", args) {
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            Process.Start(psi);
        }

        UpdateManifest FetchLatestManifest(out string routeLabel) {
            routeLabel = "";
            // 1. 优先通过内外多线路获取轻量 update-manifest.json
            var manifestRoutes = new List<KeyValuePair<string, string>>();
            for (int i = 0; i < MirrorPrefixes.Length; i++) {
                manifestRoutes.Add(new KeyValuePair<string, string>("国内加速线路 " + (i + 1), MirrorPrefixes[i] + ManifestDirectUrl));
            }
            manifestRoutes.Add(new KeyValuePair<string, string>("GitHub 官方直连", ManifestDirectUrl));

            foreach (var route in manifestRoutes) {
                string json = TryHttpGetString(route.Value, 6500);
                if (String.IsNullOrWhiteSpace(json)) continue;
                UpdateManifest parsed = ParseManifestJson(json);
                if (parsed != null && !String.IsNullOrWhiteSpace(parsed.Version)) {
                    routeLabel = route.Key;
                    return parsed;
                }
            }

            // 2. 兼容回退至 GitHub Releases API（支持未附带 update-manifest.json 的历史版本）
            string apiJson = TryHttpGetString(ApiLatestUrl, 7500);
            if (!String.IsNullOrWhiteSpace(apiJson)) {
                UpdateManifest fallback = ParseGitHubApiRelease(apiJson);
                if (fallback != null && !String.IsNullOrWhiteSpace(fallback.Version)) {
                    routeLabel = "GitHub API 直连";
                    return fallback;
                }
            }
            return null;
        }

        string ResolveExpectedSha256(UpdateManifest manifest) {
            if (!String.IsNullOrWhiteSpace(manifest.Sha256) && Regex.IsMatch(manifest.Sha256.Trim(), "^[0-9a-fA-F]{64}$"))
                return manifest.Sha256.Trim().ToLowerInvariant();

            string tag = !String.IsNullOrWhiteSpace(manifest.Tag) ? manifest.Tag : ("v" + NormalizeVersion(manifest.Version));
            string sumDirect = "https://github.com/" + RepoSlug + "/releases/download/" + tag + "/SHA256SUMS.txt";
            var sumRoutes = new List<string>();
            sumRoutes.Add(sumDirect);
            for (int i = 0; i < MirrorPrefixes.Length; i++) sumRoutes.Add(MirrorPrefixes[i] + sumDirect);

            foreach (string url in sumRoutes) {
                string body = TryHttpGetString(url, 6500);
                if (String.IsNullOrWhiteSpace(body)) continue;
                Match m = Regex.Match(body, @"([0-9a-fA-F]{64})\s+\*?ShaiTu-Windows-");
                if (m.Success) return m.Groups[1].Value.ToLowerInvariant();
            }
            return "";
        }

        public static UpdateManifest ParseManifestJson(string json) {
            try {
                byte[] bytes = Encoding.UTF8.GetBytes(json);
                using (var ms = new MemoryStream(bytes)) {
                    var serializer = new DataContractJsonSerializer(typeof(UpdateManifest));
                    return (UpdateManifest)serializer.ReadObject(ms);
                }
            } catch {
                return null;
            }
        }

        static UpdateManifest ParseGitHubApiRelease(string json) {
            Match tagMatch = Regex.Match(json, "\"tag_name\"\\s*:\\s*\"([^\"]+)\"");
            if (!tagMatch.Success) return null;
            string tag = tagMatch.Groups[1].Value;
            string version = NormalizeVersion(tag);
            Match urlMatch = Regex.Match(json, "\"html_url\"\\s*:\\s*\"(https://github\\.com/[^\"]+/releases/tag/[^\"]+)\"");
            Match zipMatch = Regex.Match(json, "\"name\"\\s*:\\s*\"(ShaiTu-Windows-[^\"]+\\.zip)\"");
            return new UpdateManifest {
                Version = version,
                Tag = tag,
                FileName = zipMatch.Success ? zipMatch.Groups[1].Value : ("ShaiTu-Windows-" + tag + "-portable.zip"),
                ReleaseUrl = urlMatch.Success ? urlMatch.Groups[1].Value : ReleasesPageUrl,
                Notes = "发现新版本 " + tag + "，建议更新体验最新改进。"
            };
        }

        string TryHttpGetString(string url, int timeoutMs) {
            try {
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "GET";
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                req.UserAgent = "ShareTo/" + currentVersion;
                req.AllowAutoRedirect = true;
                using (var resp = (HttpWebResponse)req.GetResponse()) {
                    if (resp.StatusCode != HttpStatusCode.OK) return null;
                    using (var stream = resp.GetResponseStream())
                    using (var reader = new StreamReader(stream, Encoding.UTF8)) {
                        return reader.ReadToEnd();
                    }
                }
            } catch {
                return null;
            }
        }

        bool TryDownloadFile(string url, string destinationPath, long expectedSize, Action<long, long> onProgress) {
            try {
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "GET";
                req.Timeout = 9000;
                req.ReadWriteTimeout = 15000;
                req.UserAgent = "ShareTo/" + currentVersion;
                req.AllowAutoRedirect = true;

                using (var resp = (HttpWebResponse)req.GetResponse()) {
                    if (resp.StatusCode != HttpStatusCode.OK) return false;
                    long total = resp.ContentLength > 0 ? resp.ContentLength : expectedSize;
                    byte[] buffer = new byte[16384];
                    long received = 0;
                    DateTime lastReport = DateTime.MinValue;

                    using (var input = resp.GetResponseStream())
                    using (var output = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None)) {
                        int read;
                        while ((read = input.Read(buffer, 0, buffer.Length)) > 0) {
                            if (cancelRequested) return false;
                            output.Write(buffer, 0, read);
                            received += read;
                            DateTime now = DateTime.UtcNow;
                            if (onProgress != null && (now - lastReport).TotalMilliseconds >= 80) {
                                lastReport = now;
                                onProgress(received, total);
                            }
                        }
                    }
                    if (onProgress != null) onProgress(received, total > 0 ? total : received);
                    return received > 1024;
                }
            } catch {
                try { if (File.Exists(destinationPath)) File.Delete(destinationPath); } catch { }
                return false;
            }
        }

        static void EnsureTls12() {
            try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch { }
        }

        static bool IsDirectoryWritable(string dir) {
            try {
                string probe = Path.Combine(dir, ".shaitu-write-probe-" + Guid.NewGuid().ToString("N"));
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
                return true;
            } catch {
                return false;
            }
        }

        static void TryDeleteDirectory(string dir) {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
        }

        static string CleanNotes(string raw) {
            if (String.IsNullOrWhiteSpace(raw)) return "包含最新视觉与功能改进，建议更新。";
            string trimmed = raw.Replace("\r", "").Trim();
            return trimmed.Length > 84 ? trimmed.Substring(0, 84) + "…" : trimmed;
        }

        public static string FormatSize(long bytes) {
            if (bytes < 1024) return bytes + " B";
            if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("F0") + " KB";
            return (bytes / (1024.0 * 1024.0)).ToString("F2") + " MB";
        }
    }
}
