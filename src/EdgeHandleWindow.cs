using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace ShaiTu {
    public sealed class EdgeHandleWindow : Window {
        public readonly Border Grip;
        readonly DispatcherTimer dwell = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        readonly Path arrowPath;
        readonly Border accentBar;
        readonly TextBlock countLabel;
        bool blocked;
        bool hoverEnabled = true;
        bool lastLineVisible = true;
        int photoCount;
        readonly Func<System.Drawing.Point> cursor;
        public IntPtr Handle;
        public event Action<Forms.Screen> OpenRequested;

        public EdgeHandleWindow(Func<System.Drawing.Point> pointer = null) {
            cursor = pointer ?? delegate { return Forms.Cursor.Position; };
            Title = "晒图边缘把手"; Icon = AppIcons.WindowIcon;
            Width = 22; Height = 72; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true; Background = Brushes.Transparent; Topmost = true;
            ShowInTaskbar = false; ShowActivated = false;
            UiTheme.ApplyCrispRendering(this);

            arrowPath = new Path {
                Data = Geometry.Parse(UiTheme.IconChevronLeft),
                Stroke = UiTheme.TealInk,
                StrokeThickness = 1.8,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Width = 10, Height = 10, Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };

            // 左侧品牌暖木指示竖条，无论桌面壁纸深浅都可迅速识别。
            accentBar = new Border {
                Width = 2.5, Height = 18, CornerRadius = new CornerRadius(1.25),
                Background = UiTheme.AccentWood,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(2.5, 0, 0, 0),
                Opacity = 0.72,
                IsHitTestVisible = false
            };

            countLabel = new TextBlock {
                Text = "",
                FontFamily = UiTheme.FontUi,
                FontSize = 10,
                FontWeight = FontWeights.SemiBold,
                Foreground = UiTheme.AccentWoodDark,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 3, 0, 0),
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false
            };

            var stack = new StackPanel {
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(3, 0, 0, 0),
                IsHitTestVisible = false
            };
            stack.Children.Add(arrowPath);
            stack.Children.Add(countLabel);

            var layout = new Grid();
            layout.Children.Add(accentBar);
            layout.Children.Add(stack);

            Grip = new Border {
                Background = UiTheme.Solid("#F2FAF8F4"),
                BorderBrush = UiTheme.Solid("#D4CCC0"),
                BorderThickness = new Thickness(1, 1, 0, 1),
                CornerRadius = new CornerRadius(11, 0, 0, 11),
                Cursor = Cursors.Hand,
                Child = layout,
                ToolTip = "展开晾衣绳（悬停 0.3 秒或单击）",
                Effect = new DropShadowEffect { Color = Color.FromRgb(32, 26, 18), Opacity = 0.16, BlurRadius = 8, ShadowDepth = 1, Direction = 180 }
            };
            Content = Grip; Opacity = .84;

            MouseEnter += delegate {
                Fade(1);
                accentBar.BeginAnimation(OpacityProperty, UiTheme.AnimateHold(accentBar.Opacity, 1, 120, false));
                accentBar.BeginAnimation(HeightProperty, UiTheme.AnimateHold(accentBar.Height, 26, 150, false));
                Grip.Background = UiTheme.SurfaceBg;
                if (!blocked && hoverEnabled) dwell.Start();
            };
            MouseMove += delegate {
                Fade(1);
                if (!blocked && hoverEnabled && !dwell.IsEnabled) dwell.Start();
            };
            MouseLeave += delegate {
                Fade(.84);
                accentBar.BeginAnimation(OpacityProperty, UiTheme.AnimateHold(accentBar.Opacity, 0.72, 150, false));
                accentBar.BeginAnimation(HeightProperty, UiTheme.AnimateHold(accentBar.Height, 18, 160, false));
                Grip.Background = UiTheme.Solid("#F2FAF8F4");
                blocked = false; dwell.Stop();
            };
            Grip.PreviewMouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e) { e.Handled = true; Open(); };
            dwell.Tick += delegate { dwell.Stop(); if (IsVisible && !blocked && hoverEnabled && Region().Contains(cursor())) Open(); };

            SourceInitialized += delegate {
                Handle = new WindowInteropHelper(this).Handle;
                Native.SetWindowLong(Handle, -20, Native.GetWindowLong(Handle, -20) | 0x08000000 | 0x80);
                HwndSource.FromHwnd(Handle).AddHook(delegate(IntPtr h, int msg, IntPtr wp, IntPtr lp, ref bool handled) {
                    if (msg == Native.WM_MOUSEACTIVATE) { handled = true; return new IntPtr(3); }
                    return IntPtr.Zero;
                });
            };
        }

        void Fade(double target) {
            double from = Opacity; BeginAnimation(OpacityProperty, null); Opacity = target;
            BeginAnimation(OpacityProperty, UiTheme.Animate(from, target, 120, false));
        }

        void Open() {
            dwell.Stop();
            if (OpenRequested != null) OpenRequested(Forms.Screen.FromHandle(Handle));
        }

        /// <summary>
        /// 更新当前晾衣绳上挂载的图片数量，帮助用户不展开也能感知暂存状态。
        /// </summary>
        public void SetCount(int count) {
            if (count == photoCount) return;
            photoCount = count;
            if (count > 0) {
                countLabel.Text = count.ToString();
                countLabel.Visibility = Visibility.Visible;
            } else {
                countLabel.Visibility = Visibility.Collapsed;
            }
            UpdateToolTip();
        }

        // 晾衣绳展开时把手保留作为一键收起入口，该状态下悬停不误触收起。
        public void SetLineVisible(bool lineVisible) {
            bool changed = lineVisible != lastLineVisible;
            lastLineVisible = lineVisible;
            hoverEnabled = !lineVisible;
            arrowPath.Data = Geometry.Parse(lineVisible ? UiTheme.IconChevronRight : UiTheme.IconChevronLeft);
            UpdateToolTip();
            if (lineVisible) dwell.Stop();
            else if (changed) blocked = Region().Contains(cursor());
        }

        void UpdateToolTip() {
            string countText = photoCount > 0 ? "（已挂 " + photoCount + " 张）" : "";
            Grip.ToolTip = lastLineVisible ? "收起晾衣绳" + countText : "展开晾衣绳" + countText + " · 悬停 0.3 秒或单击";
        }

        public System.Drawing.Rectangle Region() {
            Native.RECT r; return Handle != IntPtr.Zero && Native.GetWindowRect(Handle, out r)
                ? new System.Drawing.Rectangle(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top) : System.Drawing.Rectangle.Empty;
        }

        public void Sync(bool visible, Forms.Screen screen, IntPtr lineHandle) {
            if (!visible) { dwell.Stop(); if (IsVisible) Hide(); return; }
            if (Handle == IntPtr.Zero) new WindowInteropHelper(this).EnsureHandle();
            var source = HwndSource.FromHwnd(Handle);
            for (int pass = 0; pass < 2; pass++) {
                double scale = source.CompositionTarget.TransformToDevice.M22;
                Native.RECT line; Native.GetWindowRect(lineHandle, out line);
                int width = (int)Math.Round(22 * scale), height = (int)Math.Round(72 * scale);
                int y = Math.Min(screen.WorkingArea.Bottom - height, line.Top + (int)Math.Round(24 * scale));
                Native.SetWindowPos(Handle, new IntPtr(-1), screen.WorkingArea.Right - width, Math.Max(screen.WorkingArea.Top, y), width, height, 0x10);
            }
            if (!IsVisible) {
                blocked = Region().Contains(cursor()); Show();
                if (blocked) dwell.Stop();
            }
        }

        public void Stop() { dwell.Stop(); Close(); }
    }

    public sealed class PointerDismissal {
        DateTime away = DateTime.MinValue;
        public bool Update(DateTime now, bool inside, bool hold) {
            if (inside || hold) { Reset(); return false; }
            if (away == DateTime.MinValue) away = now;
            return (now - away).TotalMilliseconds >= 600;
        }
        public void Reset() { away = DateTime.MinValue; }
    }
}
