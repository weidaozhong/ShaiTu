using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ShaiTu {
    /// <summary>
    /// 离线渲染托盘控制中心主窗及右侧系统更新子窗（含静默红点、一键更新、实时进度条与断网手动下载回退态）。
    /// </summary>
    public static class TrayTest {
        public static int Run(string output) {
            output = Path.GetFullPath(output);
            Directory.CreateDirectory(output);
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var state = new TrayPopoverState {
                PhotoCount = 3,
                LineRevealed = false,
                HotkeyLabel = "Ctrl + Alt + T",
                SnipasteRunning = true,
                SnipasteHotkey = "音量+",
                SnipasteConnected = true,
                SnipasteFolder = "",
                AutoHide = true,
                EdgeEnabled = true,
                SnipasteEnabled = true,
                ClipboardEnabled = false,
                StartupEnabled = true,
                WatchFolder = "",
                Update = new UpdateStatusSnapshot {
                    Phase = UpdatePhase.UpToDate,
                    CurrentVersion = "1.1.0",
                    LatestVersion = "1.1.0",
                    RouteLabel = "国内加速线路 1",
                    ManualDownloadUrl = UpdateManager.ReleasesPageUrl
                }
            };
            var actions = new TrayPopoverActions { ReadState = delegate { return state; } };
            var window = new TrayPopoverWindow(actions, true) { Topmost = false, Left = 40, Top = 40 };
            window.Show();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            timer.Tick += delegate {
                timer.Stop();
                try {
                    Render(window, Path.Combine(output, "tray-popover.png"));
                    int h1 = (int)Math.Ceiling(window.ActualHeight);
                    window.OpenAdvancedWindow();
                    window.UpdateLayout();
                    window.AdvancedWindow.UpdateLayout();
                    window.Dispatcher.Invoke(new Action(delegate { }), DispatcherPriority.Render);
                    RenderSideBySide(window, window.AdvancedWindow, Path.Combine(output, "tray-popover-sidepanel.png"));
                    int h2 = (int)Math.Ceiling(window.AdvancedWindow.ActualHeight);

                    // 状态 2：发现新版本 + 主窗静默红点 + 一键更新并重启卡片
                    state.Update = new UpdateStatusSnapshot {
                        Phase = UpdatePhase.Available,
                        CurrentVersion = "1.1.0",
                        LatestVersion = "1.2.0",
                        RouteLabel = "国内加速线路 1",
                        ReleaseNotes = "新增多线路签名一键更新、优化高分屏贴图清晰度。",
                        SignatureVerified = true,
                        ManualDownloadUrl = UpdateManager.ReleasesPageUrl
                    };
                    window.NotifyUpdateChanged(state.Update);
                    window.Dispatcher.Invoke(new Action(delegate { }), DispatcherPriority.Render);
                    RenderSideBySide(window, window.AdvancedWindow, Path.Combine(output, "tray-update-available.png"));

                    // 状态 3：实时下载进度条态
                    state.Update = new UpdateStatusSnapshot {
                        Phase = UpdatePhase.Downloading,
                        CurrentVersion = "1.1.0",
                        LatestVersion = "1.2.0",
                        RouteLabel = "国内加速线路 1",
                        Progress = 0.64,
                        Message = "国内加速线路 1 · 192 KB / 300 KB",
                        ManualDownloadUrl = UpdateManager.ReleasesPageUrl
                    };
                    window.NotifyUpdateChanged(state.Update);
                    window.Dispatcher.Invoke(new Action(delegate { }), DispatcherPriority.Render);
                    Render(window.AdvancedWindow, Path.Combine(output, "tray-update-progress.png"));

                    // 状态 4：断网 / 全线路失败回退「手动下载」态
                    state.Update = new UpdateStatusSnapshot {
                        Phase = UpdatePhase.Error,
                        CurrentVersion = "1.1.0",
                        LatestVersion = "1.1.0",
                        OfflineFallback = true,
                        Message = "全部内外线路连接失败，请检查网络或点击手动下载",
                        ManualDownloadUrl = UpdateManager.ReleasesPageUrl
                    };
                    window.NotifyUpdateChanged(state.Update);
                    window.Dispatcher.Invoke(new Action(delegate { }), DispatcherPriority.Render);
                    Render(window.AdvancedWindow, Path.Combine(output, "tray-update-offline.png"));

                    File.WriteAllText(Path.Combine(output, "tray-results.txt"), "PASS: tray popover rendered main=" + (int)window.ActualWidth + "x" + h1 + ", sidepanel=" + (int)window.AdvancedWindow.ActualWidth + "x" + h2 + " + 3 update states");
                } catch (Exception ex) {
                    File.WriteAllText(Path.Combine(output, "tray-results.txt"), "FAIL: " + ex);
                }
                window.Close();
                app.Shutdown();
            };
            timer.Start();
            app.Run();
            return 0;
        }

        static RenderTargetBitmap Snapshot(Window window) {
            window.UpdateLayout();
            int width = (int)Math.Max(1, Math.Ceiling(window.ActualWidth));
            int height = (int)Math.Max(1, Math.Ceiling(window.ActualHeight));
            var target = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            target.Render(window);
            return target;
        }

        static void Render(Window window, string path) {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(Snapshot(window)));
            using (var stream = File.Create(path)) encoder.Save(stream);
        }

        static void RenderSideBySide(Window main, Window side, string path) {
            var mainBmp = Snapshot(main);
            var sideBmp = Snapshot(side);
            int gap = -16;
            int totalW = mainBmp.PixelWidth + sideBmp.PixelWidth + gap;
            int totalH = Math.Max(mainBmp.PixelHeight, sideBmp.PixelHeight);
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen()) {
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(234, 232, 227)), null, new Rect(0, 0, totalW, totalH));
                dc.DrawImage(mainBmp, new Rect(0, totalH - mainBmp.PixelHeight, mainBmp.PixelWidth, mainBmp.PixelHeight));
                dc.DrawImage(sideBmp, new Rect(mainBmp.PixelWidth + gap, totalH - sideBmp.PixelHeight, sideBmp.PixelWidth, sideBmp.PixelHeight));
            }
            var target = new RenderTargetBitmap(totalW, totalH, 96, 96, PixelFormats.Pbgra32);
            target.Render(visual);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(target));
            using (var stream = File.Create(path)) encoder.Save(stream);
        }
    }
}
