using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("晒图 · ShareTo")]
[assembly: System.Reflection.AssemblyVersion("1.1.0.0")]
[assembly: System.Reflection.AssemblyCopyright("Copyright © 2026 weidaozhong · https://github.com/weidaozhong/ShareTo")]
[assembly: System.Reflection.AssemblyMetadata("License", "Apache-2.0")]
[assembly: System.Reflection.AssemblyMetadata("RepositoryUrl", "https://github.com/weidaozhong/ShareTo")]

namespace ShaiTu {
    public sealed class Program {
        Application app;
        Store store;
        LineWindow line;
        EdgeHandleWindow edgeHandle;
        IncomingWatcher watcher;
        SnipasteBridge snipaste;
        readonly PointerDismissal dismissal = new PointerDismissal();
        readonly DisplaySession display = new DisplaySession();
        readonly WindowsCaptureSession windowsCapture = new WindowsCaptureSession();
        Forms.NotifyIcon tray;
        TrayPopoverWindow trayPopover;
        DateTime trayPopoverClosedAt = DateTime.MinValue;
        UpdateManager updater;
        DispatcherTimer startupUpdateTimer;
        DispatcherTimer timer;
        uint clipboardSequence;
        bool clipboardPending;
        int clipboardAttempts, ticks;
        bool closing;
        bool initializing = true;
        bool fullscreenSuppressed;
        DateTime topEdgeSince = DateTime.MinValue;
        bool topEdgeShown;
        WorkbenchWindow workbench;
        WelcomeWindow welcome;
        bool textAfterCapture;
        DateTime textAfterCaptureDeadline;
        [STAThread] public static int Main(string[] args) {
            bool startupLaunch = args.Length > 0 && args[0] == StartupRegistration.Arguments;
            if (startupLaunch) Thread.Sleep(StartupRegistration.DelayMilliseconds);
            if (args.Length >= 1 && (args[0] == "--startup-enable" || args[0] == "--startup-disable" || args[0] == "--startup-status")) return StartupCommand(args[0]);
            if (args.Length >= 2 && args[0] == "--self-test") return SelfTest.Run(args[1]);
            if (args.Length >= 2 && args[0] == "--ocr-test") return OcrTest.Run(args[1]);
            if (args.Length >= 2 && args[0] == "--workbench-test") return WorkbenchTest.Run(args[1]);
            if (args.Length >= 2 && args[0] == "--welcome-test") return WelcomeTest.Run(args[1]);
            if (args.Length >= 2 && args[0] == "--tray-test") return TrayTest.Run(args[1]);
            if (args.Length >= 2 && args[0] == "--ocr-batch") return OcrBatch.Run(args[1]);
            if (args.Length >= 2 && args[0] == "--snipaste-test") return SelfTest.SnipasteLive(args[1]);
            if (args.Length >= 2 && args[0] == "--layout-metrics") return SelfTest.LayoutMetrics(args[1]);
            if (args.Length >= 2 && args[0] == "--smoke-test") return new Program().Run(Path.GetFullPath(args[1]));
            bool fresh;
            using (var mutex = new Mutex(true, "Local\\ShaiTu.Windows." + Environment.UserName, out fresh)) {
                if (!fresh) { if (!startupLaunch) MessageBox.Show("晒图已在运行，请在任务栏托盘中打开。", "晒图"); return 0; }
                try { return new Program().Run(args.Length >= 2 && args[0] == "--smoke-test" ? Path.GetFullPath(args[1]) : null); }
                catch (Exception ex) { MessageBox.Show("晒图启动失败：" + ex.Message, "晒图"); return 1; }
            }
        }
        int Run(string smokeOutput) {
            app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            string dataRoot = smokeOutput == null ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ShaiTu") : Path.Combine(smokeOutput, "native-smoke");
            bool firstRun = smokeOutput == null && !File.Exists(Path.Combine(dataRoot, "settings.json")) && !File.Exists(Path.Combine(dataRoot, "settings.json.bak"));
            store = new Store(dataRoot);
            if (smokeOutput != null) {
                store.Settings.ClipboardEnabled = false; store.Settings.SnipasteEnabled = false; store.Settings.HeightOffset = 90;
                store.Settings.HotkeyModifiers = 7; store.Settings.HotkeyKey = 120;
            }
            if (smokeOutput == null) {
                try { EnsureStartup(); }
                catch (Exception ex) { store.Log(ex); }
            }
            line = new LineWindow(store, Error, false);
            line.PreviewRequested += delegate(Photo photo) { OpenWorkbench(photo); };
            line.TextRequested += delegate(Photo photo) { OpenWorkbench(photo); };
            line.CopyTextRequested += CopyPhotoText;
            edgeHandle = new EdgeHandleWindow();
            edgeHandle.SetCount(store.Items.Count);
            store.Changed += delegate { if (edgeHandle != null) edgeHandle.SetCount(store.Items.Count); };
            edgeHandle.OpenRequested += delegate(Forms.Screen screen) {
                if (closing || line.Busy || line.Dragging || store.Items.Count == 0 || Native.IsFullscreen(screen)) return;
                ToggleFromHandle(screen);
            };
            tray = new Forms.NotifyIcon { Text = BuildTrayTooltip(CurrentVersion()), Icon = AppIcons.CreateTrayIcon(), Visible = true };
            tray.MouseUp += OnTrayMouseUp;
            tray.DoubleClick += delegate { CloseTrayPopover(); Show(); };
            updater = new UpdateManager(CurrentVersion(), Forms.Application.ExecutablePath, Error);
            updater.StatusChanged += OnUpdateStatusChanged;
            watcher = new IncomingWatcher(app.Dispatcher, delegate(string file) { if (store.ImportFile(file, "监听文件夹")) NewPhoto(); }, Error);
            ConfigureWatcher();
            new WindowInteropHelper(line).EnsureHandle();
            line.ClipboardUpdated += delegate { if (store.Settings.ClipboardEnabled || windowsCapture.Active) { clipboardPending = true; clipboardAttempts = 0; } };
            line.ToggleRequested += Toggle;
            snipaste = new SnipasteBridge(delegate(System.Windows.Media.Imaging.BitmapSource image) {
                if (store.ImportImage(image, "Snipaste:" + Path.GetFileName(snipaste.CurrentFile))) NewPhoto();
            }, Error);
            snipaste.ScanRequested += QueueSnipasteScan;
            ConfigureSnipaste();
            line.DisplayModeChanged += delegate { display.CollapseManually(); if (line.Pinned) line.Reveal(Forms.Screen.FromPoint(Forms.Cursor.Position), true); };
            // Do not ingest a clipboard image that predates this launch.
            clipboardSequence = Native.GetClipboardSequenceNumber();
            timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) }; timer.Tick += Tick; timer.Start();
            app.DispatcherUnhandledException += delegate(object sender, DispatcherUnhandledExceptionEventArgs e) { Error(e.Exception); e.Handled = true; };
            app.Exit += delegate { Cleanup(); };
            line.Closed += delegate { if (!closing) { Cleanup(); app.Shutdown(); } };
            line.Place(Forms.Screen.FromPoint(Forms.Cursor.Position));
            // Startup stays hidden; merely restoring old photos never pops up an overlay or toolbar.
            if (!line.HotkeyAvailable && smokeOutput == null) Error(new InvalidOperationException(HotkeyBinding.Label(store.Settings.HotkeyModifiers, store.Settings.HotkeyKey) + " 已被占用，可在托盘重新设置展开快捷键。"));
            bool startupHidden = !line.Revealed && !line.IsVisible;
            initializing = false;
            if (firstRun && smokeOutput == null) app.Dispatcher.BeginInvoke(new Action(delegate { ShowWelcome(false); }), DispatcherPriority.ApplicationIdle);
            if (line.Pinned && smokeOutput == null) Show();
            if (smokeOutput == null) {
                startupUpdateTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
                startupUpdateTimer.Tick += delegate {
                    startupUpdateTimer.Stop();
                    if (!closing && updater != null) updater.CheckForUpdatesAsync(true);
                };
                startupUpdateTimer.Start();
            }
            if (smokeOutput != null) {
                line.Place(Forms.Screen.FromPoint(Forms.Cursor.Position));
                string hotkeyFailure;
                bool hotkeyChanges = line.ChangeHotkey(7, 121, out hotkeyFailure) && line.ChangeHotkey(7, 120, out hotkeyFailure);
                var conflictWindow = new LineWindow(store, Error, true); new WindowInteropHelper(conflictWindow).EnsureHandle();
                bool reserved = Native.RegisterHotKey(conflictWindow.Handle, 99, 7 | 0x4000, 118);
                bool conflictHandled = reserved && !line.ChangeHotkey(7, 118, out hotkeyFailure) && store.Settings.HotkeyKey == 120;
                Native.UnregisterHotKey(conflictWindow.Handle, 99); conflictWindow.Close();
                Tick(null, EventArgs.Empty);
                bool emptyEdgeHidden = !edgeHandle.IsVisible && !line.Revealed;
                store.ImportImage(SelfTest.DrawSample(0)); NewPhoto();
                bool captureShown = line.Revealed;
                Show(); bool manualHeld = display.HoldVisible(DateTime.Now.AddHours(1));
                var coveredWindow = new Window { Width = 64, Height = 64, Left = line.Left + 80, Top = line.Top + 30,
                    WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false, Topmost = true, Icon = AppIcons.WindowIcon };
                coveredWindow.Show();
                Native.RECT coveredRect; Native.GetWindowRect(new WindowInteropHelper(coveredWindow).Handle, out coveredRect);
                var coveredPoint = new System.Drawing.Point((coveredRect.Left + coveredRect.Right) / 2, (coveredRect.Top + coveredRect.Bottom) / 2);
                var coveringDismissal = new PointerDismissal();
                bool coveredStable = line.KeepRegion().Contains(coveredPoint) && !coveringDismissal.Update(DateTime.Now, true, false)
                    && !coveringDismissal.Update(DateTime.Now.AddSeconds(5), true, false);
                coveredWindow.Close();
                line.Tuck(false); edgeHandle.Sync(true, Forms.Screen.FromPoint(Forms.Cursor.Position), line.Handle);
                Native.RECT handleRect; Native.GetWindowRect(edgeHandle.Handle, out handleRect);
                bool edgeShown = edgeHandle.IsVisible && handleRect.Right == Forms.Screen.FromPoint(Forms.Cursor.Position).WorkingArea.Right;
                edgeHandle.Sync(false, null, line.Handle); Show();
                var smokeTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.2) };
                smokeTimer.Tick += delegate {
                    smokeTimer.Stop();
                    var screen = Forms.Screen.FromPoint(Forms.Cursor.Position); Native.RECT rect; Native.GetWindowRect(line.Handle, out rect);
                    double scale = HwndSource.FromHwnd(line.Handle).CompositionTarget.TransformToDevice.M22;
                    int targetY = screen.WorkingArea.Top + (int)Math.Round(LineWindow.ClampOffset(90, screen.WorkingArea.Height, scale) * scale);
                    bool geometry = rect.Left == screen.WorkingArea.Left && rect.Top == targetY && rect.Right - rect.Left == screen.WorkingArea.Width;
                    bool ok = line.Handle != IntPtr.Zero && tray.Visible && line.ClipboardListenerAvailable && geometry && startupHidden && hotkeyChanges && conflictHandled && captureShown && manualHeld && coveredStable && edgeShown && emptyEdgeHidden;
                    File.WriteAllLines(Path.Combine(smokeOutput, "native-smoke-results.txt"), new[] {
                        "Native HWND: " + (line.Handle != IntPtr.Zero), "Tray icon: " + tray.Visible,
                        "Clipboard listener registration: " + line.ClipboardListenerAvailable,
                        "Hotkey registration: " + line.HotkeyAvailable, "Physical monitor placement: " + geometry,
                        "Startup hidden, no capsule toolbar: " + startupHidden, "Monitor DPI scale: " + scale,
                        "Two live hotkey changes: " + hotkeyChanges, "New capture reveals window: " + captureShown,
                        "Conflicting hotkey leaves old binding active: " + conflictHandled,
                        "Manual expand survives confirmation timeout: " + manualHeld,
                        "Ordinary HWND beneath expanded panel never causes immediate hiding: " + coveredStable,
                        "Edge handle appears on the physical right working-area boundary: " + edgeShown,
                        "Empty state hides both photos and edge handle: " + emptyEdgeHidden,
                        "No user clipboard content read or written; isolated test data only.", ok ? "PASS: native startup and cleanup" : "FAIL: native startup" });
                    store.ClearForExit(); Cleanup(); app.Shutdown(ok ? 0 : 1);
                }; smokeTimer.Start();
            }
            return app.Run();
        }
        void NewPhoto() {
            if (textAfterCapture && DateTime.Now <= textAfterCaptureDeadline && store.Items.Count > 0) {
                textAfterCapture = false;
                Photo fresh = store.Items[0];
                app.Dispatcher.BeginInvoke(new Action(delegate { if (!closing) CopyTextFor(fresh); }), DispatcherPriority.Background);
            }
            var screen = Forms.Screen.FromPoint(Forms.Cursor.Position);
            edgeHandle.SetLineVisible(true);
            edgeHandle.Sync(store.Settings.EdgeEnabled && store.Items.Count > 0, screen, line.Handle);
            dismissal.Reset();
            if (display.AcceptCapture(DateTime.Now, Native.IsFullscreen(screen))) {
                line.Reveal(screen, true); line.KeepUntil = display.ConfirmUntil;
            }
        }
        void OpenWorkbench(Photo photo) {
            if (closing || photo == null) return;
            if (workbench != null) { workbench.Restore(); return; }
            bool wasRevealed = line.Revealed;
            line.Busy = true;
            if (line.Revealed) line.Tuck(false);
            WorkbenchWindow window = null;
            window = new WorkbenchWindow(store, photo, Error, delegate {
                if (workbench == window) workbench = null;
                if (closing) return;
                line.Busy = false;
                if (wasRevealed && store.Items.Count > 0) line.Reveal(Forms.Screen.FromPoint(Forms.Cursor.Position), true);
            });
            window.MinimizedChanged += delegate(bool minimized) {
                if (closing || workbench != window) return;
                if (minimized) {
                    line.Busy = false;
                    if (wasRevealed && store.Items.Count > 0) line.Reveal(Forms.Screen.FromPoint(Forms.Cursor.Position), true);
                } else {
                    line.Busy = true;
                    if (line.Revealed) line.Tuck(false);
                }
            };
            workbench = window;
            window.Show();
        }
        void CopyPhotoText(Photo photo) { CopyTextFor(photo); }
        void CopyTextFor(Photo photo) {
            if (photo == null || closing) return;
            line.Toast("正在识别文字…");
            ThreadPool.QueueUserWorkItem(delegate {
                try {
                    var image = Store.ReadImage(photo.File, false);
                    string text = OcrService.Recognize(image).Text;
                    app.Dispatcher.BeginInvoke(new Action(delegate {
                        if (closing) return;
                        if (String.IsNullOrEmpty(text)) { line.Toast("没有识别到文字"); return; }
                        try { Clipboard.SetText(text); line.Toast("✓ 已复制 " + text.Length + " 字"); }
                        catch (Exception ex) { Error(ex); }
                    }));
                } catch (Exception ex) {
                    app.Dispatcher.BeginInvoke(new Action(delegate { if (!closing) Error(ex); }));
                }
            });
        }
        void CaptureAndRecognize() {
            textAfterCapture = true;
            textAfterCaptureDeadline = DateTime.Now.AddMinutes(2);
            Capture();
        }
        void QueueSnipasteScan() {
            if (closing || app.Dispatcher.HasShutdownStarted) return;
            app.Dispatcher.BeginInvoke(new Action(delegate {
                if (!closing && store.Settings.SnipasteEnabled && !line.Busy && !line.Dragging) snipaste.Tick(true);
            }), DispatcherPriority.Background);
        }
        void Show() {
            if (store.Items.Count == 0) return;
            var screen = Forms.Screen.FromPoint(Forms.Cursor.Position);
            display.ExpandManually(); dismissal.Reset();
            edgeHandle.SetLineVisible(true);
            edgeHandle.Sync(store.Settings.EdgeEnabled, screen, line.Handle);
            line.Reveal(screen, true);
        }
        void Toggle() {
            if (line.Revealed) {
                display.CollapseManually(); dismissal.Reset(); line.KeepUntil = DateTime.MinValue; line.Tuck(true);
                var screen = Forms.Screen.FromPoint(Forms.Cursor.Position);
                edgeHandle.SetLineVisible(false);
                edgeHandle.Sync(store.Settings.EdgeEnabled && store.Items.Count > 0, screen, line.Handle);
            } else Show();
        }
        // The edge handle is a lightweight peek: showing from it must not turn on the
        // manual-hold mode, otherwise the clothesline never auto-hides afterwards.
        void ToggleFromHandle(Forms.Screen screen) {
            if (line.Revealed) {
                display.CollapseManually(); dismissal.Reset(); line.KeepUntil = DateTime.MinValue; line.Tuck(true);
                edgeHandle.SetLineVisible(false);
                edgeHandle.Sync(store.Settings.EdgeEnabled && store.Items.Count > 0, screen, line.Handle);
                return;
            }
            display.CollapseManually();
            dismissal.Reset();
            line.KeepUntil = DateTime.MinValue;
            edgeHandle.SetLineVisible(true);
            edgeHandle.Sync(store.Settings.EdgeEnabled, screen, line.Handle);
            line.Reveal(screen, true);
        }
        void Tick(object sender, EventArgs args) {
            if (closing) return;
            if (windowsCapture.Active) {
                if (windowsCapture.Expire(DateTime.Now) || WindowsSnipCommands.EscapeDown) {
                    windowsCapture.Cancel(); clipboardPending = false; RestoreAfterCapture();
                } else {
                    line.Tuck(false); edgeHandle.Sync(false, null, line.Handle);
                    if (Native.GetClipboardSequenceNumber() != clipboardSequence) clipboardPending = true;
                }
            }
            if (line.Busy || line.Dragging) { dismissal.Reset(); return; }
            watcher.Tick();
            if (store.Settings.SnipasteEnabled) {
                if (ticks % 25 == 0 && String.IsNullOrWhiteSpace(store.Settings.SnipasteFolder)) {
                    string detected = SnipasteBridge.Discover();
                    if (detected != null && !String.Equals(detected, snipaste.HistoryFolder, StringComparison.OrdinalIgnoreCase)) { snipaste.Configure(detected); }
                }
                snipaste.Tick();
            }
            if (clipboardPending && (store.Settings.ClipboardEnabled || windowsCapture.Active)) ReadClipboard();
            if (windowsCapture.Active) { dismissal.Reset(); return; }
            if (++ticks % 10 == 0) { try { store.Refresh(); } catch (Exception ex) { Error(ex); } }
            if (store.Items.Count == 0) { line.Tuck(false); edgeHandle.Sync(false, null, line.Handle); dismissal.Reset(); return; }
            var pos = Forms.Cursor.Position; var screen = Forms.Screen.FromPoint(pos);
            if (Native.IsFullscreen(screen)) { fullscreenSuppressed = true; line.Tuck(false); edgeHandle.Sync(false, screen, line.Handle); dismissal.Reset(); return; }
            if (fullscreenSuppressed) {
                fullscreenSuppressed = false;
                if (display.ResumeCapture(DateTime.Now) || line.Pinned || display.ManualHeld) {
                    line.Reveal(screen, true); line.KeepUntil = display.ConfirmUntil;
                }
            }
            bool topEdge = pos.Y <= screen.Bounds.Top + 3;
            if (line.Revealed) {
                if (topEdge) topEdgeShown = true;
            } else if (topEdge) {
                if (topEdgeSince == DateTime.MinValue) topEdgeSince = DateTime.Now;
                else if (!topEdgeShown && (DateTime.Now - topEdgeSince).TotalMilliseconds >= 300) {
                    topEdgeShown = true;
                    ToggleFromHandle(screen);
                }
            } else {
                topEdgeSince = DateTime.MinValue;
                topEdgeShown = false;
            }
            if (!line.Revealed) line.Place(screen);
            edgeHandle.SetLineVisible(line.Revealed);
            edgeHandle.Sync(store.Settings.EdgeEnabled, screen, line.Handle);
            if (!line.Revealed) { dismissal.Reset(); return; }
            bool inside = line.KeepRegion().Contains(pos) || edgeHandle.Region().Contains(pos) || topEdge;
            if (dismissal.Update(DateTime.Now, inside, line.Pinned || display.HoldVisible(DateTime.Now) || DateTime.Now < line.KeepUntil)) line.Tuck(true);
        }
        void ConfigureSnipaste() {
            snipaste.Configure(store.Settings.SnipasteEnabled ? (String.IsNullOrWhiteSpace(store.Settings.SnipasteFolder) ? SnipasteBridge.Discover() : store.Settings.SnipasteFolder) : null);
        }
        void ReadClipboard() {
            uint sequence = Native.GetClipboardSequenceNumber();
            if (sequence == clipboardSequence || sequence == line.OwnClipboardSequence) { clipboardPending = false; clipboardSequence = sequence; return; }
            try {
                string owner = Native.ClipboardOwnerName();
                if (windowsCapture.TryReceive(DateTime.Now, sequence, line.OwnClipboardSequence, owner,
                    delegate { return Clipboard.ContainsImage() ? Clipboard.GetImage() : null; },
                    delegate(System.Windows.Media.Imaging.BitmapSource image) { store.ImportImage(image, "Windows 截图"); })) {
                    clipboardPending = false; clipboardSequence = sequence; NewPhoto(); return;
                }
                if (windowsCapture.Active || !store.Settings.ClipboardEnabled) { clipboardPending = false; clipboardSequence = sequence; return; }
                // A Snipaste copy action is not a pin request, even when optional clipboard
                // reception is enabled for other applications.
                if (String.Equals(owner, "Snipaste", StringComparison.OrdinalIgnoreCase)) {
                    clipboardPending = false; clipboardSequence = sequence; return;
                }
                if (Clipboard.ContainsData("ShaiTu.Source")) { clipboardPending = false; clipboardSequence = sequence; return; }
                if (Clipboard.ContainsImage()) {
                    var image = Clipboard.GetImage();
                    if (store.ImportImage(image, "剪贴板:" + Native.ClipboardOwnerName())) NewPhoto();
                }
                clipboardPending = false; clipboardSequence = sequence;
            } catch (System.Runtime.InteropServices.COMException ex) {
                if (++clipboardAttempts >= 10) { clipboardPending = false; windowsCapture.Cancel(); RestoreAfterCapture(); Error(ex); }
            } catch (Exception ex) { clipboardPending = false; clipboardSequence = sequence; windowsCapture.Cancel(); RestoreAfterCapture(); Error(ex); }
        }
        void ConfigureWatcher() {
            watcher.Configure(String.IsNullOrWhiteSpace(store.Settings.WatchFolder) ? new string[0] : new[] { store.Settings.WatchFolder });
        }
        void Capture() {
            // Temporarily hide for the snip without losing a manually held session.
            windowsCapture.Cancel(); clipboardPending = false;
            dismissal.Reset(); edgeHandle.SetLineVisible(false); edgeHandle.Sync(false, null, line.Handle); line.Tuck(false);
            // Let the tray menu close and the hidden overlay repaint before Windows takes the screen.
            var launch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            launch.Tick += delegate {
                launch.Stop(); if (closing) return;
                try {
                    if (SnipasteCommands.RunningExecutable() != null) SnipasteCommands.Execute("snip");
                    else {
                        clipboardSequence = Native.GetClipboardSequenceNumber(); clipboardAttempts = 0;
                        windowsCapture.Start(DateTime.Now, clipboardSequence, WindowsSnipCommands.Execute);
                    }
                } catch (Exception ex) { windowsCapture.Cancel(); RestoreAfterCapture(); Error(ex); }
            }; launch.Start();
        }
        void RestoreAfterCapture() {
            if (store.Items.Count > 0 && (display.ManualHeld || line.Pinned)) line.Reveal(Forms.Screen.FromPoint(Forms.Cursor.Position), true);
        }
        void Import() {
            line.Busy = true;
            try {
                var dialog = new Microsoft.Win32.OpenFileDialog { Title = "把图片挂上晾衣绳", Multiselect = true, Filter = "图片|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff" };
                if (dialog.ShowDialog() == true) foreach (string file in dialog.FileNames) {
                    try { if (store.ImportFile(file)) NewPhoto(); } catch (Exception ex) { Error(ex); }
                }
            } finally { line.Busy = false; line.KeepUntil = DateTime.Now.AddSeconds(3); }
        }
        void OnTrayMouseUp(object sender, Forms.MouseEventArgs e) {
            if (e.Button != Forms.MouseButtons.Right && e.Button != Forms.MouseButtons.Left) return;
            var pos = Forms.Cursor.Position;
            app.Dispatcher.BeginInvoke(new Action(delegate {
                if (closing) return;
                if (trayPopover != null) { CloseTrayPopover(); return; }
                // 若因点击托盘图标刚触发失焦关闭，短时间内不重开以保证“点开再点关”手感。
                if ((DateTime.UtcNow - trayPopoverClosedAt).TotalMilliseconds < 220) return;
                OpenTrayPopover(pos);
            }));
        }

        void CloseTrayPopover() {
            TrayPopoverWindow pop = trayPopover;
            if (pop == null) return;
            trayPopover = null;
            try { pop.Close(); } catch { }
        }

        static string CurrentVersion() {
            var v = typeof(Program).Assembly.GetName().Version;
            return v == null ? "1.1.0" : (v.Major + "." + v.Minor + "." + v.Build);
        }

        /// <summary>
        /// 构造任务栏托盘图标悬停提示，始终携带当前版本号并在有更新时补充新版本提示，
        /// 同时严格遵守 Windows NotifyIcon.Text 最多 63 个字符的长度限制。
        /// </summary>
        internal static string BuildTrayTooltip(string currentVersion, UpdateStatusSnapshot status = null) {
            string ver = String.IsNullOrWhiteSpace(currentVersion) ? "1.1.0" : currentVersion.Trim().TrimStart('v', 'V');
            string text = "晒图 · ShareTo v" + ver;
            if (status != null && status.HasUpdate && !String.IsNullOrWhiteSpace(status.LatestVersion)) {
                string latest = status.LatestVersion.Trim().TrimStart('v', 'V');
                text = text + " (有新版 v" + latest + ")";
            }
            return text.Length <= 63 ? text : text.Substring(0, 63);
        }

        void OnUpdateStatusChanged(UpdateStatusSnapshot status) {
            if (closing || app == null || app.Dispatcher.HasShutdownStarted) return;
            app.Dispatcher.BeginInvoke(new Action(delegate {
                if (closing) return;
                if (tray != null && status != null) {
                    tray.Text = BuildTrayTooltip(CurrentVersion(), status);
                }
                if (trayPopover != null) trayPopover.NotifyUpdateChanged(status);
            }));
        }

        void ExitForUpdate() {
            if (closing || app == null) return;
            app.Dispatcher.BeginInvoke(new Action(delegate {
                if (closing) return;
                // 热更新重启时不清理用户暂存截图，重启后所有照片与设置完好保留。
                Cleanup();
                app.Shutdown();
            }));
        }

        void OpenExternalUrl(string url) {
            if (String.IsNullOrWhiteSpace(url)) url = UpdateManager.ReleasesPageUrl;
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
            catch (Exception ex) { Error(ex); }
        }

        TrayPopoverState ReadTrayState() {
            return new TrayPopoverState {
                PhotoCount = store.Items.Count,
                LineRevealed = line.Revealed,
                HotkeyLabel = HotkeyBinding.Label(store.Settings.HotkeyModifiers, store.Settings.HotkeyKey),
                SnipasteRunning = SnipasteCommands.RunningExecutable() != null,
                SnipasteHotkey = SnipasteCommands.HotkeyLabel(),
                SnipasteConnected = snipaste != null && snipaste.HistoryFolder != null,
                SnipasteFolder = store.Settings.SnipasteFolder ?? "",
                AutoHide = store.Settings.AutoHide,
                EdgeEnabled = store.Settings.EdgeEnabled,
                SnipasteEnabled = store.Settings.SnipasteEnabled,
                ClipboardEnabled = store.Settings.ClipboardEnabled,
                StartupEnabled = StartupEnabled(),
                WatchFolder = store.Settings.WatchFolder ?? "",
                Update = updater == null ? null : updater.Snapshot
            };
        }

        void OpenTrayPopover(System.Drawing.Point cursorPos) {
            CloseTrayPopover();
            var actions = new TrayPopoverActions {
                ReadState = ReadTrayState,
                ToggleLine = Toggle,
                Capture = Capture,
                CaptureAndRecognize = CaptureAndRecognize,
                Import = Import,
                SetAutoHide = delegate(bool v) { line.Pinned = !v; },
                SetEdgeEnabled = delegate(bool v) {
                    bool old = store.Settings.EdgeEnabled;
                    store.Settings.EdgeEnabled = v;
                    try { store.Save(); } catch (Exception ex) { store.Settings.EdgeEnabled = old; Error(ex); }
                },
                SetSnipasteEnabled = delegate(bool v) {
                    bool old = store.Settings.SnipasteEnabled;
                    store.Settings.SnipasteEnabled = v;
                    try { store.Save(); ConfigureSnipaste(); } catch (Exception ex) { store.Settings.SnipasteEnabled = old; Error(ex); }
                },
                SetClipboardEnabled = delegate(bool v) {
                    bool old = store.Settings.ClipboardEnabled;
                    store.Settings.ClipboardEnabled = v;
                    try { store.Save(); clipboardPending = false; clipboardSequence = Native.GetClipboardSequenceNumber(); }
                    catch (Exception ex) { store.Settings.ClipboardEnabled = old; Error(ex); }
                },
                SetStartupEnabled = delegate(bool v) { SetStartup(v); },
                ConfigureHotkey = ConfigureHotkey,
                ChooseSnipasteFolder = ChooseSnipasteFolder,
                ResetSnipasteAuto = delegate {
                    string old = store.Settings.SnipasteFolder; store.Settings.SnipasteFolder = "";
                    try { store.Save(); ConfigureSnipaste(); } catch (Exception ex) { store.Settings.SnipasteFolder = old; Error(ex); }
                },
                ChooseWatchFolder = ChooseWatchFolder,
                StopWatchFolder = delegate {
                    string old = store.Settings.WatchFolder; store.Settings.WatchFolder = "";
                    try { store.Save(); ConfigureWatcher(); } catch (Exception ex) { store.Settings.WatchFolder = old; Error(ex); }
                },
                ResetHeight = delegate {
                    double old = store.Settings.HeightOffset; store.Settings.HeightOffset = 0;
                    try { store.Save(); if (line.Revealed) line.Place(Forms.Screen.FromHandle(line.Handle)); }
                    catch (Exception ex) { store.Settings.HeightOffset = old; Error(ex); }
                },
                OpenCacheFolder = delegate { TryStartExplorer(store.Cache); },
                ClearPhotos = delegate {
                    line.Busy = true;
                    try { store.ClearForExit(); display.CollapseManually(); }
                    catch (Exception ex) { Error(ex); }
                    finally { line.Busy = false; }
                },
                ShowGuide = delegate { ShowWelcome(true); },
                ShowAbout = ShowAboutWindow,
                ExitApp = ExitFromTray,
                CheckForUpdates = delegate { if (updater != null) updater.CheckForUpdatesAsync(false); },
                StartOneClickUpdate = delegate { if (updater != null) updater.StartDownloadAndInstallAsync(ExitForUpdate); },
                CancelUpdate = delegate { if (updater != null) updater.CancelUpdate(); },
                OpenManualDownload = delegate(string url) { CloseTrayPopover(); OpenExternalUrl(url); }
            };

            TrayPopoverWindow pop = null;
            pop = new TrayPopoverWindow(actions, false);
            pop.Closed += delegate {
                if (trayPopover == pop) {
                    trayPopover = null;
                    trayPopoverClosedAt = DateTime.UtcNow;
                }
                line.Busy = false;
                line.KeepUntil = DateTime.Now.AddSeconds(1);
            };
            trayPopover = pop;
            line.Busy = true;
            pop.ShowAtCursor(cursorPos);
        }

        void TryStartExplorer(string folder) {
            try { Process.Start("explorer.exe", "\"" + folder + "\""); } catch (Exception ex) { Error(ex); }
        }

        void ChooseSnipasteFolder() {
            line.Busy = true;
            try {
                using (var dialog = new Forms.FolderBrowserDialog { Description = "选择 Snipaste 安装目录或 history 目录。只读取贴图，保留 Snipaste 原文件。" }) {
                    if (dialog.ShowDialog() == Forms.DialogResult.OK) {
                        string old = store.Settings.SnipasteFolder; store.Settings.SnipasteFolder = dialog.SelectedPath;
                        try { store.Save(); ConfigureSnipaste(); } catch (Exception ex) { store.Settings.SnipasteFolder = old; Error(ex); }
                    }
                }
            } finally { line.Busy = false; }
        }

        void ChooseWatchFolder() {
            line.Busy = true;
            try {
                using (var dialog = new Forms.FolderBrowserDialog { Description = "接收此文件夹中新建的图片。", ShowNewFolderButton = true }) {
                    if (dialog.ShowDialog() == Forms.DialogResult.OK) {
                        string old = store.Settings.WatchFolder; store.Settings.WatchFolder = dialog.SelectedPath;
                        try { store.Save(); ConfigureWatcher(); } catch (Exception ex) { store.Settings.WatchFolder = old; Error(ex); }
                    }
                }
            } finally { line.Busy = false; }
        }

        void ShowAboutWindow() {
            line.Busy = true;
            try {
                var about = new Window {
                    Title = "关于晒图", Icon = AppIcons.WindowIcon, Width = 360, SizeToContent = SizeToContent.Height,
                    WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = System.Windows.Media.Brushes.Transparent,
                    ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterScreen,
                    Topmost = true, FontFamily = UiTheme.FontUi
                };
                UiTheme.ApplyCrispRendering(about);
                var stack = new System.Windows.Controls.StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(22, 20, 22, 18) };
                var card = UiTheme.CreateWindowFrame(stack, 16, 16);
                var img = new System.Windows.Controls.Image { Source = AppIcons.WindowIcon, Width = 56, Height = 56, Margin = new Thickness(0, 0, 0, 12) };
                System.Windows.Media.RenderOptions.SetBitmapScalingMode(img, System.Windows.Media.BitmapScalingMode.HighQuality);
                stack.Children.Add(img);
                stack.Children.Add(new System.Windows.Controls.TextBlock { Text = "晒图 · ShareTo", FontSize = 17, FontWeight = FontWeights.SemiBold, Foreground = UiTheme.InkPrimary, HorizontalAlignment = HorizontalAlignment.Center });
                stack.Children.Add(new System.Windows.Controls.TextBlock { Text = "版本 " + CurrentVersion() + " · 桌面截图晾衣绳与本机离线取字", FontSize = 12, Foreground = UiTheme.InkSecondary, Margin = new Thickness(0, 5, 0, 0), HorizontalAlignment = HorizontalAlignment.Center });
                stack.Children.Add(new System.Windows.Controls.TextBlock { Text = "Apache License 2.0 · Copyright © 2026 weidaozhong", FontSize = 11, Foreground = UiTheme.InkMuted, Margin = new Thickness(0, 4, 0, 2), HorizontalAlignment = HorizontalAlignment.Center });
                var repoLink = new System.Windows.Controls.TextBlock { Text = "github.com/weidaozhong/ShareTo", FontSize = 11, Foreground = UiTheme.TealInk, Margin = new Thickness(0, 0, 0, 16), HorizontalAlignment = HorizontalAlignment.Center, Cursor = System.Windows.Input.Cursors.Hand };
                repoLink.MouseLeftButtonDown += delegate(object s, System.Windows.Input.MouseButtonEventArgs ev) {
                    ev.Handled = true;
                    try { Process.Start(new ProcessStartInfo("https://github.com/weidaozhong/ShareTo") { UseShellExecute = true }); }
                    catch (Exception ex) { store.Log(ex); }
                };
                stack.Children.Add(repoLink);
                var ok = UiTheme.CreateButton("知道了", UiTheme.ButtonKind.Primary, delegate { about.Close(); }, null, 9, new Thickness(24, 7, 24, 7));
                stack.Children.Add(ok);
                card.MouseLeftButtonDown += delegate(object s, System.Windows.Input.MouseButtonEventArgs ev) {
                    if (ev.ButtonState == System.Windows.Input.MouseButtonState.Pressed) { try { about.DragMove(); } catch { } }
                };
                about.Content = card;
                about.PreviewKeyDown += delegate(object s, System.Windows.Input.KeyEventArgs ev) { if (ev.Key == System.Windows.Input.Key.Escape) { about.Close(); ev.Handled = true; } };
                about.ShowDialog();
            } finally { line.Busy = false; }
        }

        void ConfigureHotkey() {
            line.Busy = true;
            try {
                var dialog = new HotkeyDialog(store.Settings.HotkeyModifiers, store.Settings.HotkeyKey,
                    delegate(uint modifiers, uint key) { string failure; return line.ChangeHotkey(modifiers, key, out failure) ? "" : failure; });
                dialog.ShowDialog();
            } finally { line.Busy = false; }
        }
        void ExitFromTray() {
            line.Busy = true;
            try { store.ClearForExit(); Cleanup(); app.Shutdown(); }
            catch (Exception ex) { line.Busy = false; Error(ex); }
        }
        void EnsureStartup() {
            var startup = new StartupRegistration(Forms.Application.ExecutablePath);
            if (store.Settings.StartupEnabled) {
                // Repair a missing shortcut or one pointing at an old exe, but do not
                // override a user's Task Manager disable when the shortcut is intact.
                if (!startup.Exists || !startup.MatchesPath) startup.Enable();
            } else if (startup.Exists) {
                startup.Disable();
            }
            StartupRegistration.RemoveLegacy();
        }
        bool StartupEnabled() {
            try { return new StartupRegistration(Forms.Application.ExecutablePath).Enabled; }
            catch { return false; }
        }
        void SetStartup(bool enable) {
            var startup = new StartupRegistration(Forms.Application.ExecutablePath);
            try {
                if (enable) startup.Enable(); else startup.Disable();
                store.Settings.StartupEnabled = enable;
                store.Settings.StartupConfigured = true;
                store.Save();
                StartupRegistration.RemoveLegacy();
            } catch (Exception ex) { Error(ex); }
        }
        static int StartupCommand(string command) {
            try {
                var startup = new StartupRegistration(Forms.Application.ExecutablePath);
                if (command == "--startup-status") {
                    Console.WriteLine("Shortcut: " + startup.Shortcut);
                    Console.WriteLine("Exists: " + startup.Exists);
                    Console.WriteLine("Enabled: " + startup.Enabled);
                    Console.WriteLine("MatchesPath: " + startup.MatchesPath);
                    return startup.Enabled && startup.MatchesPath ? 0 : 1;
                }
                bool enable = command == "--startup-enable";
                if (enable) startup.Enable(); else startup.Disable();
                string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ShaiTu");
                var state = new Store(root);
                state.Settings.StartupEnabled = enable;
                state.Settings.StartupConfigured = true;
                state.Save();
                Console.WriteLine((enable ? "Enabled: " : "Disabled: ") + startup.Shortcut);
                return 0;
            } catch (Exception ex) {
                Console.Error.WriteLine(ex.Message);
                return 1;
            }
        }
        void ShowWelcome(bool guideMode = false) {
            if (closing) return;
            if (welcome != null) { welcome.Activate(); return; }
            try { store.Save(); } catch (Exception ex) { store.Log(ex); }
            welcome = new WelcomeWindow(
                delegate { CloseWelcome(); Capture(); },
                delegate { CloseWelcome(); Import(); },
                guideMode);
            welcome.Closed += delegate {
                welcome = null;
                if (closing) return;
                try { store.Save(); } catch (Exception ex) { store.Log(ex); }
            };
            welcome.Show();
        }
        void CloseWelcome() {
            WelcomeWindow window = welcome;
            if (window == null) return;
            welcome = null;
            window.Close();
        }
        void Error(Exception ex) {
            if (store != null) store.Log(ex);
            if (tray != null && !closing && !initializing) tray.ShowBalloonTip(5000, "晒图", ex.Message, Forms.ToolTipIcon.Warning);
        }
        void Cleanup() {
            if (closing) return; closing = true;
            if (startupUpdateTimer != null) startupUpdateTimer.Stop();
            if (timer != null) timer.Stop(); if (watcher != null) watcher.Dispose();
            if (snipaste != null) snipaste.Dispose();
            if (edgeHandle != null) edgeHandle.Stop();
            CloseTrayPopover();
            if (workbench != null) { WorkbenchWindow window = workbench; workbench = null; window.Close(); }
            if (welcome != null) { WelcomeWindow window = welcome; welcome = null; window.Close(); }
            if (line != null) { line.Cleanup(); line.Close(); }
            if (tray != null) { var icon = tray.Icon; tray.Visible = false; tray.Dispose(); if (icon != null) icon.Dispose(); }
        }
    }
}
