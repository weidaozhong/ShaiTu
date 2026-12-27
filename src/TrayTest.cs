using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ShaiTu {
    /// <summary>
    /// 离线渲染托盘控制中心主窗及右侧独立「更多设置」子窗，供实图视觉核验。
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
                WatchFolder = ""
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
                    File.WriteAllText(Path.Combine(output, "tray-results.txt"), "PASS: tray popover rendered main=" + (int)window.ActualWidth + "x" + h1 + ", sidepanel=" + (int)window.AdvancedWindow.ActualWidth + "x" + h2);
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
