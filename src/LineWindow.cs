using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace ShaiTu {
    public sealed class LineWindow : Window {
        public readonly Canvas Surface = new Canvas();
        readonly Store store;
        readonly TranslateTransform slide = new TranslateTransform();
        readonly Action<Exception> error;
        public bool Dragging, Busy;
        bool droppedOnCard;
        readonly List<KeyValuePair<Photo, Rect>> dragTargets = new List<KeyValuePair<Photo, Rect>>();
        readonly Dictionary<Photo, Border> cardMap = new Dictionary<Photo, Border>();
        Border highlightedTargetCard;
        public bool Pinned {
            get { return !store.Settings.AutoHide; }
            set {
                bool previous = store.Settings.AutoHide; store.Settings.AutoHide = !value;
                try { store.Save(); } catch (Exception e) { store.Settings.AutoHide = previous; error(e); }
                if (DisplayModeChanged != null) DisplayModeChanged();
            }
        }
        public bool Revealed { get; private set; }
        public DateTime KeepUntil = DateTime.MinValue;
        public event Action ClipboardUpdated;
        public event Action ToggleRequested;
        public event Action DisplayModeChanged;
        public event Action<Photo> PreviewRequested;
        public event Action<Photo> TextRequested;
        public event Action<Photo> CopyTextRequested;
        public IntPtr Handle;
        public uint OwnClipboardSequence;
        public bool HotkeyAvailable;
        public bool ClipboardListenerAvailable;
        ContextMenu photoMenu;
        MenuOutsideClick outsideClick;
        internal MenuOutsideClick MenuWatcher { get { return outsideClick; } }
        bool testMode;
        Border activeToast;
        DispatcherTimer activeToastTimer;
        Border dragGuidePill;
        TextBlock dragGuideMain;
        Action cancelActiveDrag;
        public event Action<Photo> SaveAsRequested;
        System.Windows.Shapes.Path ropeMainPath;
        System.Windows.Shapes.Path ropeHighlightPath;

        public LineWindow(Store state, Action<Exception> onError, bool test) {
            store = state; error = onError; testMode = test;
            Title = "晒图 · ShareTo"; Icon = AppIcons.WindowIcon; Width = 1280; Height = 250;
            WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; AllowsTransparency = true;
            Background = Brushes.Transparent; ShowInTaskbar = false; ShowActivated = false; Topmost = true;
            FontFamily = UiTheme.FontUi;
            UiTheme.ApplyCrispRendering(this);
            Content = Surface; Surface.RenderTransform = slide;
            SizeChanged += delegate { Rebuild(false); };
            store.Changed += delegate { Rebuild(true); };
            Closed += delegate { ClosePhotoMenu(); };
            PreviewKeyDown += delegate(object s, KeyEventArgs e) {
                if (e.Key == Key.Escape && Dragging && cancelActiveDrag != null) {
                    cancelActiveDrag();
                    e.Handled = true;
                }
            };
            SourceInitialized += delegate {
                Handle = new WindowInteropHelper(this).Handle;
                if (testMode) return;
                int style = Native.GetWindowLong(Handle, -20);
                Native.SetWindowLong(Handle, -20, style | 0x08000000 | 0x80); // NOACTIVATE, TOOLWINDOW
                HwndSource.FromHwnd(Handle).AddHook(Hook);
                ClipboardListenerAvailable = Native.AddClipboardFormatListener(Handle);
                if (!ClipboardListenerAvailable) error(new InvalidOperationException("无法监听剪贴板，请重新启动晒图。"));
                HotkeyAvailable = Native.RegisterHotKey(Handle, 1, 0x4000 | store.Settings.HotkeyModifiers, store.Settings.HotkeyKey);
            };
            Rebuild(false);
        }

        IntPtr Hook(IntPtr h, int msg, IntPtr wp, IntPtr lp, ref bool handled) {
            if (msg == Native.WM_CLIPBOARDUPDATE && ClipboardUpdated != null) ClipboardUpdated();
            if (msg == Native.WM_HOTKEY && wp.ToInt32() == activeHotkeyId && ToggleRequested != null) ToggleRequested();
            if (msg == Native.WM_MOUSEACTIVATE) { handled = true; return new IntPtr(3); }
            if (msg == Native.WM_NCHITTEST) {
                Native.POINT p; Native.GetCursorPos(out p);
                var local = PointFromScreen(new Point(p.X, p.Y));
                var hit = Surface.InputHitTest(local);
                if (hit == null || hit == Surface) { handled = true; return new IntPtr(-1); }
            }
            return IntPtr.Zero;
        }

        public void Cleanup() {
            ClosePhotoMenu();
            if (Handle != IntPtr.Zero && !testMode) {
                Native.RemoveClipboardFormatListener(Handle); Native.UnregisterHotKey(Handle, activeHotkeyId);
            }
        }

        public bool ChangeHotkey(uint modifiers, uint key, out string failure) {
            failure = "";
            if (!HotkeyBinding.IsValid(modifiers, key)) { failure = "请按下一个有效按键，可同时按 Ctrl、Alt、Shift 或 Win。"; return false; }
            if (HotkeyAvailable && modifiers == store.Settings.HotkeyModifiers && key == store.Settings.HotkeyKey) return true;
            // 先占新热键 ID，避免冲突候选解绑当前有效快捷键。
            int candidateId = activeHotkeyId == 1 ? 2 : 1;
            if (!Native.RegisterHotKey(Handle, candidateId, modifiers | 0x4000, key)) {
                failure = "这个快捷键被其他程序占用或由系统保留，请换一个。原快捷键仍保留。"; return false;
            }
            uint oldModifiers = store.Settings.HotkeyModifiers, oldKey = store.Settings.HotkeyKey;
            store.Settings.HotkeyModifiers = modifiers; store.Settings.HotkeyKey = key;
            try { store.Save(); } catch (Exception ex) {
                store.Settings.HotkeyModifiers = oldModifiers; store.Settings.HotkeyKey = oldKey;
                Native.UnregisterHotKey(Handle, candidateId); failure = "无法保存快捷键：" + ex.Message; return false;
            }
            Native.UnregisterHotKey(Handle, activeHotkeyId); activeHotkeyId = candidateId;
            HotkeyAvailable = true; return true;
        }
        int activeHotkeyId = 1;

        public void Reveal(Forms.Screen screen, bool animate) {
            if (store.Items.Count == 0) { Tuck(false); return; }
            Place(screen);
            bool wasShown = Revealed; Revealed = true; Show(); Rebuild(animate && !wasShown);
            slide.BeginAnimation(TranslateTransform.YProperty, null); slide.Y = 0;
            if (animate && !wasShown) slide.BeginAnimation(TranslateTransform.YProperty, UiTheme.Animate(-250, 0, 250, false));
        }

        public static double ClampOffset(double offset, double workHeight, double scale) {
            return Math.Max(0, Math.Min(offset, Math.Max(0, workHeight / scale - 250)));
        }

        // 严格匹配可见晾衣绳与相纸的包络高度（含倾角与阴影），不含多余透明留白。
        public double ActiveBandHeight(double width) {
            double w = Math.Max(width, 400), sag = Math.Min(30, w * .018);
            int count = store.Items.Count;
            if (count == 0) return 0;
            double spacing = Math.Min(188, (w - 64) / count);
            double cardWidth = Math.Min(164, Math.Max(48, spacing - 18));
            double bottom = 12 + sag + 7;
            for (int i = 0; i < count; i++) {
                Photo photo = store.Items[i];
                double x = w / 2 + (i - (count - 1) / 2.0) * spacing;
                double ropeY = 12 + 4 * sag * (x / w) * (1 - x / w);
                double imageHeight = Math.Min((cardWidth - 10) / photo.Width, 112.0 / photo.Height) * photo.Height;
                bottom = Math.Max(bottom, ropeY + 6 + Math.Max(30, imageHeight) + 12 + 14);
            }
            return Math.Ceiling(bottom);
        }

        public System.Drawing.Rectangle ActiveRegion() {
            Native.RECT rect; Native.GetWindowRect(Handle, out rect);
            double scale = HwndSource.FromHwnd(Handle).CompositionTarget.TransformToDevice.M22;
            return new System.Drawing.Rectangle(rect.Left, rect.Top, rect.Right - rect.Left,
                (int)Math.Ceiling(ActiveBandHeight(Width) * scale));
        }

        public System.Drawing.Rectangle KeepRegion() {
            var region = ActiveRegion();
            if (region.Height == 0) return region;
            double scale = HwndSource.FromHwnd(Handle).CompositionTarget.TransformToDevice.M22;
            region.Inflate(0, (int)Math.Ceiling(16 * scale)); return region;
        }

        public void Place(Forms.Screen screen) {
            if (screen != null) {
                if (Handle == IntPtr.Zero) new WindowInteropHelper(this).EnsureHandle();
                var area = screen.WorkingArea;
                var source = HwndSource.FromHwnd(Handle);
                double scale = source.CompositionTarget.TransformToDevice.M22;
                Width = area.Width / scale;
                int y = area.Top + (int)Math.Round(ClampOffset(store.Settings.HeightOffset, area.Height, scale) * scale);
                Native.SetWindowPos(Handle, new IntPtr(-1), area.Left, y, area.Width, (int)(250 * scale), 0x10);
                // 跨不同 DPI 屏幕移动后同步刷新一次缩放系数。
                scale = source.CompositionTarget.TransformToDevice.M22;
                Width = area.Width / scale;
                y = area.Top + (int)Math.Round(ClampOffset(store.Settings.HeightOffset, area.Height, scale) * scale);
                Native.SetWindowPos(Handle, new IntPtr(-1), area.Left, y, area.Width, (int)(250 * scale), 0x10);
            }
        }

        public void Tuck(bool animate) {
            ClosePhotoMenu();
            if (!Revealed) return; Revealed = false;
            if (!animate) { Hide(); return; }
            // 退场比进场快约 32%，收起干脆利落。
            var a = UiTheme.Animate(0, -250, 170, true);
            a.Completed += delegate { if (!Revealed) Hide(); };
            slide.BeginAnimation(TranslateTransform.YProperty, a);
        }

        public static Brush Brush(string value) { return UiTheme.ParseBrush(value); }

        public void Rebuild(bool animate) {
            ClosePhotoMenu();
            ClearSwapHighlight();
            cardMap.Clear();
            Surface.Children.Clear();
            activeToast = null;
            dragGuidePill = null;
            dragGuideMain = null;
            double w = Math.Max(Width, 400);
            int count = store.Items.Count;
            if (count == 0) { Tuck(false); return; }

            var rope = new PathGeometry();
            var f = new PathFigure { StartPoint = new Point(-20, 12) };
            double sag = Math.Min(30, w * .018);
            f.Segments.Add(new QuadraticBezierSegment(new Point(w / 2, 12 + 2 * sag), new Point(w + 20, 12), true));
            rope.Figures.Add(f);

            // 索引 0：不可见宽拖拽热区，支持上下拖拽调整晾衣绳高度。
            var grip = new System.Windows.Shapes.Path {
                Data = rope, StrokeThickness = 16, Stroke = Brush("#015B4E42"), Cursor = Cursors.SizeNS,
                ToolTip = "按住晾衣绳上下拖动，调整整排高度；松开后记住位置"
            };
            AttachHeightDrag(grip);
            Surface.Children.Add(grip);

            // 索引 1：画廊级细拉丝冷银钢丝绳（中性克制、绝不与彩木夹争色，深浅壁纸皆利落通透）
            var ropeContainer = new Canvas { Width = w, Height = 64, IsHitTestVisible = false };
            var ropeShadow = new System.Windows.Shapes.Path {
                Data = rope, StrokeThickness = 2.4, IsHitTestVisible = false,
                Stroke = new LinearGradientBrush(new GradientStopCollection {
                    new GradientStop(Color.FromArgb(0, 14, 18, 22), 0),
                    new GradientStop(Color.FromArgb(52, 14, 18, 22), .08),
                    new GradientStop(Color.FromArgb(62, 14, 18, 22), .50),
                    new GradientStop(Color.FromArgb(52, 14, 18, 22), .92),
                    new GradientStop(Color.FromArgb(0, 14, 18, 22), 1)
                }, new Point(0, 0), new Point(1, 0)),
                RenderTransform = new TranslateTransform(0, 1.25)
            };
            ropeMainPath = new System.Windows.Shapes.Path {
                Data = rope, StrokeThickness = 1.4, IsHitTestVisible = false,
                Stroke = new LinearGradientBrush(new GradientStopCollection {
                    new GradientStop(Color.FromArgb(0, 68, 76, 82), 0),
                    new GradientStop(Color.FromArgb(220, 68, 76, 82), .07),
                    new GradientStop(Color.FromArgb(238, 54, 62, 68), .50),
                    new GradientStop(Color.FromArgb(220, 68, 76, 82), .93),
                    new GradientStop(Color.FromArgb(0, 68, 76, 82), 1)
                }, new Point(0, 0), new Point(1, 0))
            };
            ropeHighlightPath = new System.Windows.Shapes.Path {
                Data = rope, StrokeThickness = 0.75, IsHitTestVisible = false,
                Stroke = new LinearGradientBrush(new GradientStopCollection {
                    new GradientStop(Color.FromArgb(0, 218, 226, 230), 0),
                    new GradientStop(Color.FromArgb(160, 218, 226, 230), .10),
                    new GradientStop(Color.FromArgb(195, 236, 242, 244), .50),
                    new GradientStop(Color.FromArgb(160, 218, 226, 230), .90),
                    new GradientStop(Color.FromArgb(0, 218, 226, 230), 1)
                }, new Point(0, 0), new Point(1, 0)),
                RenderTransform = new TranslateTransform(0, -0.55)
            };
            ropeContainer.Children.Add(ropeShadow);
            ropeContainer.Children.Add(ropeMainPath);
            ropeContainer.Children.Add(ropeHighlightPath);
            Surface.Children.Add(ropeContainer);

            double spacing = Math.Min(188, (w - 64) / Math.Max(1, count));
            double cardWidth = Math.Min(164, Math.Max(48, spacing - 18));
            for (int i = 0; i < count; i++) {
                double x = w / 2 + (i - (count - 1) / 2.0) * spacing;
                double? placement = store.PlacementFor(store.Items[i]);
                if (placement.HasValue) {
                    double half = cardWidth / 2 + 8;
                    x = Math.Max(half, Math.Min(w - half, placement.Value * w));
                }
                double y = 12 + 4 * sag * (x / w) * (1 - x / w);
                UIElement card = CreatePhoto(store.Items[i], cardWidth, i, animate);
                Canvas.SetLeft(card, x - cardWidth / 2);
                Canvas.SetTop(card, y - 10);
                Surface.Children.Add(card);
            }
        }

        void SetRopeHighlight(bool active) {
            if (ropeHighlightPath == null) return;
            ropeHighlightPath.Stroke = active
                ? new LinearGradientBrush(new GradientStopCollection {
                    new GradientStop(Color.FromArgb(0, 51, 104, 97), 0),
                    new GradientStop(Color.FromArgb(220, 88, 162, 152), .08),
                    new GradientStop(Color.FromArgb(255, 118, 192, 182), .50),
                    new GradientStop(Color.FromArgb(220, 88, 162, 152), .92),
                    new GradientStop(Color.FromArgb(0, 51, 104, 97), 1)
                }, new Point(0, 0), new Point(1, 0))
                : new LinearGradientBrush(new GradientStopCollection {
                    new GradientStop(Color.FromArgb(0, 218, 226, 230), 0),
                    new GradientStop(Color.FromArgb(160, 218, 226, 230), .10),
                    new GradientStop(Color.FromArgb(195, 236, 242, 244), .50),
                    new GradientStop(Color.FromArgb(160, 218, 226, 230), .90),
                    new GradientStop(Color.FromArgb(0, 218, 226, 230), 1)
                }, new Point(0, 0), new Point(1, 0));
            ropeHighlightPath.StrokeThickness = active ? 1.35 : 0.75;
        }

        void AttachHeightDrag(FrameworkElement grip) {
            bool adjusting = false; double original = 0, initialOffset = 0; int startY = 0;
            Forms.Screen screen = null; double scale = 1;
            grip.MouseEnter += delegate { SetRopeHighlight(true); };
            grip.MouseLeave += delegate { if (!adjusting) SetRopeHighlight(false); };
            Action finish = delegate {
                if (!adjusting) return;
                adjusting = false; Dragging = false; SetRopeHighlight(false);
                try { store.Save(); } catch (Exception ex) { store.Settings.HeightOffset = original; Place(screen); error(ex); }
                KeepUntil = DateTime.Now.AddSeconds(3);
            };
            grip.PreviewMouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) {
                if (Handle == IntPtr.Zero) return;
                Native.POINT pos; Native.GetCursorPos(out pos); startY = pos.Y;
                Native.RECT rect; Native.GetWindowRect(Handle, out rect);
                screen = Forms.Screen.FromHandle(Handle); scale = HwndSource.FromHwnd(Handle).CompositionTarget.TransformToDevice.M22;
                original = store.Settings.HeightOffset; initialOffset = (rect.Top - screen.WorkingArea.Top) / scale;
                adjusting = true; Dragging = true; grip.CaptureMouse(); e.Handled = true;
            };
            grip.PreviewMouseMove += delegate(object s, MouseEventArgs e) {
                if (!adjusting) return;
                if (e.LeftButton != MouseButtonState.Pressed) { finish(); grip.ReleaseMouseCapture(); return; }
                Native.POINT pos; Native.GetCursorPos(out pos);
                store.Settings.HeightOffset = ClampOffset(initialOffset + (pos.Y - startY) / scale, screen.WorkingArea.Height, scale);
                Place(screen); e.Handled = true;
            };
            grip.PreviewMouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { finish(); grip.ReleaseMouseCapture(); e.Handled = true; };
            grip.LostMouseCapture += delegate { finish(); };
        }

        /// <summary>
        /// 精雕四色莫兰迪哑光手作扁衣夹（青黛苔绿 / 原木白蜡 / 陶土雾红 / 雾霭灰蓝）：
        /// 颜色随照片稳定绑定，错落有致不单调；配微收腰轮廓与拉丝银灰钢丝扭簧。
        /// </summary>
        static int PinPaletteIndex(Photo photo, int fallbackIndex) {
            string key = photo == null ? null : (photo.Hash ?? photo.File);
            if (String.IsNullOrEmpty(key)) return Math.Abs(fallbackIndex) % 4;
            int sum = 0;
            for (int i = 0; i < key.Length; i++) sum = unchecked(sum * 31 + key[i]);
            return Math.Abs(sum) % 4;
        }

        static Canvas CreateWoodenPin(double pinScale, int paletteIndex) {
            double w = Math.Round(12.0 * pinScale, 1);
            double h = Math.Round(27.0 * pinScale, 1);
            var pin = new Canvas { Width = w, Height = h, IsHitTestVisible = false };

            // 底层落在相纸上的极柔和阴影
            var contactShadow = new Border {
                Width = w * 0.78, Height = h * 0.44, CornerRadius = new CornerRadius(2 * pinScale),
                Background = UiTheme.Solid("#28161C1A"),
                Effect = new BlurEffect { Radius = 3.0 * pinScale }
            };
            Canvas.SetLeft(contactShadow, w * 0.16);
            Canvas.SetTop(contactShadow, h * 0.56);
            pin.Children.Add(contactShadow);

            var bodyGeo = Geometry.Parse("M 2.6,0.5 L 9.4,0.5 Q 10.6,0.5 10.7,2.0 L 10.3,10.2 L 10.9,12.2 L 10.5,24.4 Q 10.4,26.1 8.8,26.1 L 3.2,26.1 Q 1.6,26.1 1.5,24.4 L 1.1,12.2 L 1.7,10.2 L 1.3,2.0 Q 1.4,0.5 2.6,0.5 Z");

            // 四套低饱和莫兰迪哑光手作色板
            Color c0, c1, c2, c3;
            string strokeHex, jawHex;
            int mode = ((paletteIndex % 4) + 4) % 4;
            if (mode == 0) {
                // 青黛苔绿
                c0 = Color.FromRgb(82, 128, 120); c1 = Color.FromRgb(116, 162, 153);
                c2 = Color.FromRgb(96, 144, 136); c3 = Color.FromRgb(64, 105, 98);
                strokeHex = "#375E57"; jawHex = "#4423413C";
            } else if (mode == 1) {
                // 原木白蜡
                c0 = Color.FromRgb(218, 192, 152); c1 = Color.FromRgb(242, 225, 194);
                c2 = Color.FromRgb(230, 208, 172); c3 = Color.FromRgb(196, 168, 126);
                strokeHex = "#947850"; jawHex = "#50785B34";
            } else if (mode == 2) {
                // 陶土雾红
                c0 = Color.FromRgb(196, 126, 110); c1 = Color.FromRgb(220, 156, 140);
                c2 = Color.FromRgb(206, 138, 122); c3 = Color.FromRgb(172, 102, 88);
                strokeHex = "#8E4D40"; jawHex = "#4C6A3429";
            } else {
                // 雾霭灰蓝
                c0 = Color.FromRgb(110, 138, 160); c1 = Color.FromRgb(144, 170, 190);
                c2 = Color.FromRgb(124, 152, 174); c3 = Color.FromRgb(88, 114, 136);
                strokeHex = "#4B6479"; jawHex = "#4C314454";
            }

            var woodFill = new LinearGradientBrush(new GradientStopCollection {
                new GradientStop(c0, 0.0),
                new GradientStop(c1, 0.30),
                new GradientStop(c2, 0.72),
                new GradientStop(c3, 1.0)
            }, new Point(0, 0), new Point(1, 0.12));
            woodFill.Freeze();

            var bodyPath = new System.Windows.Shapes.Path {
                Data = bodyGeo,
                Fill = woodFill,
                Stroke = UiTheme.Solid(strokeHex),
                StrokeThickness = 0.75,
                Stretch = Stretch.Fill,
                Width = w, Height = h
            };
            pin.Children.Add(bodyPath);

            // 左侧极细腻木棱受光细线
            var bevelLine = new Border {
                Width = Math.Max(0.8, 1.0 * pinScale),
                Height = h * 0.76,
                CornerRadius = new CornerRadius(0.5),
                Background = UiTheme.Solid("#58FFFFFF")
            };
            Canvas.SetLeft(bevelLine, w * 0.23);
            Canvas.SetTop(bevelLine, h * 0.11);
            pin.Children.Add(bevelLine);

            // 精细拉丝金属弹簧横扣
            double spW = Math.Max(5.5, 8.2 * pinScale);
            double spH = Math.Max(2.0, 2.7 * pinScale);
            var spring = new Border {
                Width = spW, Height = spH, CornerRadius = new CornerRadius(spH / 2),
                Background = new LinearGradientBrush(Color.FromRgb(174, 182, 182), Color.FromRgb(108, 116, 118), 90),
                BorderBrush = UiTheme.Solid("#545E60"),
                BorderThickness = new Thickness(0.55)
            };
            Canvas.SetLeft(spring, (w - spW) / 2);
            Canvas.SetTop(spring, h * 0.365);
            pin.Children.Add(spring);

            var springHighlight = new Border {
                Width = spW - 2.0, Height = 0.65,
                Background = UiTheme.Solid("#DDF5F8F8")
            };
            Canvas.SetLeft(springHighlight, (w - spW) / 2 + 1.0);
            Canvas.SetTop(springHighlight, h * 0.365 + 0.55);
            pin.Children.Add(springHighlight);

            var jawHint = new Border {
                Width = w * 0.52, Height = 0.75, CornerRadius = new CornerRadius(0.4),
                Background = UiTheme.Solid(jawHex)
            };
            Canvas.SetLeft(jawHint, w * 0.24);
            Canvas.SetTop(jawHint, h * 0.84);
            pin.Children.Add(jawHint);

            return pin;
        }

        UIElement CreatePhoto(Photo photo, double width, int index, bool animate) {
            var host = new Canvas {
                Width = width, Height = 158, Tag = photo,
                ToolTip = "左键复制 · 右键取字 · 拖动排序，拖出绳区松手另存为\n拖拽中按 Esc 或右键取消 · 右上角 × 清理 · " + photo.Width + " × " + photo.Height
            };

            double innerPadW = 12;
            double scale = Math.Min((width - innerPadW) / photo.Width, 110.0 / photo.Height);
            double imgW = Math.Max(20, photo.Width * scale);
            double imgH = Math.Max(20, photo.Height * scale);

            var image = new Image {
                Source = photo.Thumb, Width = imgW, Height = imgH, Stretch = Stretch.Uniform,
                Clip = new RectangleGeometry(new Rect(0, 0, imgW, imgH), 5.5, 5.5)
            };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);

            var photoGrid = new Grid { Width = imgW, Height = imgH };
            photoGrid.Children.Add(image);

            // 轻微内框线，防止纯白截图与相纸白框融在一起失去边界感。
            var innerRim = new Border {
                CornerRadius = new CornerRadius(5.5),
                BorderBrush = UiTheme.Solid("#141F1C18"),
                BorderThickness = new Thickness(0.8),
                IsHitTestVisible = false
            };
            photoGrid.Children.Add(innerRim);

            // 拖出挂绳区域时的“松手另存为”青黛保存徽标（默认隐藏）
            var saveHintInner = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            saveHintInner.Children.Add(UiTheme.Icon(UiTheme.IconSave, 11, UiTheme.PrimaryFg, 1.8));
            saveHintInner.Children.Add(new TextBlock {
                Text = "松手另存为", FontFamily = UiTheme.FontUi, FontSize = 11,
                FontWeight = FontWeights.SemiBold, Foreground = UiTheme.PrimaryFg,
                Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center
            });
            var saveHint = new Border {
                Background = UiTheme.OverlayPillHoverBg,
                BorderBrush = UiTheme.Solid("#44FFFFFF"),
                BorderThickness = new Thickness(0.8),
                CornerRadius = new CornerRadius(11),
                Padding = new Thickness(9, 4.5, 10, 4.5),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Opacity = 0,
                IsHitTestVisible = false,
                Child = saveHintInner
            };
            photoGrid.Children.Add(saveHint);

            // 悬停右上角圆形取下按钮
            var close = UiTheme.CreateOverlayIconButton(UiTheme.IconClose, 9.5, 21, "取下并清理这张缓存", true, null);
            close.HorizontalAlignment = HorizontalAlignment.Right;
            close.VerticalAlignment = VerticalAlignment.Top;
            close.Margin = new Thickness(0, 4, 4, 0);
            close.Opacity = 0;
            close.PreviewMouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; RemoveAnimated(photo, host); };
            photoGrid.Children.Add(close);

            // 悬停底部轻量操作胶囊（宽卡直出「取字」文字标签 + 更多菜单，零学习成本）
            Border quickBar = null;
            ContextMenu menu = null;
            if (imgW >= 78) {
                var barStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                Button ocrBtn;
                if (imgW >= 112) {
                    var ocrContent = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                    ocrContent.Children.Add(UiTheme.Icon(UiTheme.IconText, 10, UiTheme.OverlayPillFg, 1.75));
                    ocrContent.Children.Add(new TextBlock { Text = "取字", FontSize = 10.5, FontWeight = FontWeights.Medium, Foreground = UiTheme.OverlayPillFg, Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
                    ocrBtn = UiTheme.CreateButton(ocrContent, UiTheme.ButtonKind.Ghost, null, "提取文字并查看大图（等同右键）", 10, new Thickness(7, 3, 7, 3));
                    ocrBtn.Foreground = UiTheme.OverlayPillFg;
                } else {
                    ocrBtn = UiTheme.CreateOverlayIconButton(UiTheme.IconText, 10.5, 22, "提取文字（等同右键）", false, null);
                    ocrBtn.Background = Brushes.Transparent;
                }
                ocrBtn.PreviewMouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; Preview(photo); };
                var barSep = new Border { Width = 1, Height = 10, Background = UiTheme.Solid("#38FFFFFF"), Margin = new Thickness(2, 0, 2, 0), VerticalAlignment = VerticalAlignment.Center };
                var moreBtn = UiTheme.CreateOverlayIconButton(UiTheme.IconMore, 11, 22, "更多操作（等同 Shift + 右键）", false, null);
                moreBtn.Background = Brushes.Transparent;
                barStack.Children.Add(ocrBtn);
                barStack.Children.Add(barSep);
                barStack.Children.Add(moreBtn);

                quickBar = new Border {
                    Background = UiTheme.OverlayPillBg,
                    BorderBrush = UiTheme.Solid("#36FFFFFF"),
                    BorderThickness = new Thickness(0.8),
                    CornerRadius = new CornerRadius(12),
                    Padding = new Thickness(3, 1.5, 3, 1.5),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Margin = new Thickness(0, 0, 0, 5),
                    Opacity = 0,
                    Child = barStack
                };
                photoGrid.Children.Add(quickBar);

                moreBtn.PreviewMouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) {
                    e.Handled = true;
                    if (menu != null) {
                        menu.PlacementTarget = quickBar;
                        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
                        menu.IsOpen = true;
                    }
                };
            }

            // 象牙相纸主框（保持作为 host.Children[0]，与既有测试结构兼容）
            var card = new Border {
                Child = photoGrid,
                CornerRadius = new CornerRadius(9.5),
                Padding = new Thickness(5, 5, 5, 7),
                Background = UiTheme.VerticalGradient("#FFFFFF", "#F8F4EC"),
                BorderBrush = UiTheme.Solid("#DED6C8"),
                BorderThickness = new Thickness(1),
                Effect = UiTheme.CardShadow(false),
                AllowDrop = true
            };
            cardMap[photo] = card;

            Action<DragEventArgs> dragOver = delegate(DragEventArgs e) {
                string file = e.Data.GetData("ShaiTu.PhotoId") as string;
                bool allowed = file != photo.File && store.Items.Any(p => p.File == file);
                e.Effects = allowed ? DragDropEffects.Link : DragDropEffects.None; e.Handled = true;
                card.BorderBrush = allowed ? UiTheme.AccentWood : UiTheme.Solid("#E5DDD2");
                card.BorderThickness = new Thickness(allowed ? 2 : 1);
            };
            card.DragEnter += delegate(object s, DragEventArgs e) { dragOver(e); };
            card.DragOver += delegate(object s, DragEventArgs e) { dragOver(e); };
            card.DragLeave += delegate { card.BorderBrush = UiTheme.Solid("#E5DDD2"); card.BorderThickness = new Thickness(1); };
            card.Drop += delegate(object s, DragEventArgs e) {
                droppedOnCard = true;
                string file = e.Data.GetData("ShaiTu.PhotoId") as string;
                Photo source = store.Items.FirstOrDefault(p => p.File == file);
                e.Handled = true; e.Effects = DragDropEffects.None;
                if (source != null && source != photo) Try(delegate { if (store.Swap(source, photo)) e.Effects = DragDropEffects.Link; });
                card.BorderBrush = UiTheme.Solid("#E5DDD2");
                card.BorderThickness = new Thickness(1);
            };

            double pinScale = Math.Max(0.60, Math.Min(1.0, width / 145.0));
            double cardTop = Math.Round(10.5 + 5.5 * pinScale, 1);
            card.Measure(new Size(width, 134));
            double cardW = card.DesiredSize.Width;
            Canvas.SetTop(card, cardTop);
            Canvas.SetLeft(card, (width - cardW) / 2);
            host.Children.Add(card);

            var pin = CreateWoodenPin(pinScale, PinPaletteIndex(photo, index));
            Canvas.SetLeft(pin, (width - pin.Width) / 2);
            Canvas.SetTop(pin, Math.Round((1.0 - pinScale) * 2.5, 1));
            host.Children.Add(pin);

            double tilt = index % 3 == 0 ? -1.8 : index % 3 == 1 ? 1.4 : -0.6;
            var rotate = new RotateTransform(tilt, width / 2, 10);
            var lift = new TranslateTransform();
            var pressScale = new ScaleTransform(1, 1, width / 2, 76);
            var transforms = new TransformGroup();
            transforms.Children.Add(pressScale);
            transforms.Children.Add(rotate);
            transforms.Children.Add(lift);
            host.RenderTransform = transforms;

            if (animate && !testMode) {
                // 照片按索引轻微错峰自然垂摆入场
                var delay = TimeSpan.FromMilliseconds(Math.Min(index, 6) * 28);
                var swingAnim = UiTheme.Animate(tilt + 7.5, tilt, 440, false);
                swingAnim.BeginTime = delay;
                var dropAnim = UiTheme.Animate(-16, 0, 300, false);
                dropAnim.BeginTime = delay;
                rotate.BeginAnimation(RotateTransform.AngleProperty, swingAnim);
                lift.BeginAnimation(TranslateTransform.YProperty, dropAnim);
            }

            host.MouseEnter += delegate {
                if (Dragging) return;
                close.BeginAnimation(OpacityProperty, UiTheme.AnimateHold(close.Opacity, 1, 140, false));
                if (quickBar != null) quickBar.BeginAnimation(OpacityProperty, UiTheme.AnimateHold(quickBar.Opacity, 1, 150, false));
                rotate.BeginAnimation(RotateTransform.AngleProperty, UiTheme.AnimateHold(rotate.Angle, 0, 190, false));
                lift.BeginAnimation(TranslateTransform.YProperty, UiTheme.AnimateHold(lift.Y, -2.5, 190, false));
                card.Effect = UiTheme.CardShadow(true);
            };
            host.MouseLeave += delegate {
                if (Dragging) return;
                close.BeginAnimation(OpacityProperty, UiTheme.AnimateHold(close.Opacity, 0, 120, true));
                if (quickBar != null) quickBar.BeginAnimation(OpacityProperty, UiTheme.AnimateHold(quickBar.Opacity, 0, 120, true));
                rotate.BeginAnimation(RotateTransform.AngleProperty, UiTheme.AnimateHold(rotate.Angle, tilt, 240, false));
                lift.BeginAnimation(TranslateTransform.YProperty, UiTheme.AnimateHold(lift.Y, 0, 220, false));
                card.Effect = UiTheme.CardShadow(false);
            };

            // 定制暖白纸面右键菜单
            menu = UiTheme.CreateContextMenu();
            menu.Items.Add(UiTheme.CreateMenuItem("复制图片", "左键", false, delegate { Copy(photo, pressScale); }));
            menu.Items.Add(UiTheme.CreateMenuItem("提取文字并查看", "右键", false, delegate { if (TextRequested != null) TextRequested(photo); else Preview(photo); }));
            menu.Items.Add(UiTheme.CreateMenuItem("后台复制文字", "", false, delegate { if (CopyTextRequested != null) CopyTextRequested(photo); }));
            menu.Items.Add(UiTheme.CreateMenuSeparator());
            menu.Items.Add(UiTheme.CreateMenuItem("用画图编辑", "", false, delegate { Edit(photo); }));
            menu.Items.Add(UiTheme.CreateMenuItem("另存为…", "", false, delegate { SaveAs(photo); }));
            menu.Items.Add(UiTheme.CreateMenuItem("在文件夹中显示", "", false, delegate { Try(delegate { Process.Start("explorer.exe", "/select,\"" + photo.File + "\""); }); }));
            menu.Items.Add(UiTheme.CreateMenuSeparator());
            menu.Items.Add(UiTheme.CreateMenuItem("取下并清理缓存", "", true, delegate { RemoveAnimated(photo, host); }));

            menu.Opened += delegate {
                ClosePhotoMenu(); photoMenu = menu; Busy = true;
                Try(delegate { outsideClick = new MenuOutsideClick(menu); });
            };
            menu.Closed += delegate {
                if (photoMenu != menu) return;
                if (outsideClick != null) { outsideClick.Dispose(); outsideClick = null; }
                photoMenu = null; Busy = false; KeepUntil = DateTime.Now.AddMilliseconds(700);
            };
            card.ContextMenu = menu;

            card.PreviewMouseRightButtonUp += delegate(object s, MouseButtonEventArgs e) {
                if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) return;
                e.Handled = true; Preview(photo);
            };
            card.ContextMenuOpening += delegate(object s, ContextMenuEventArgs e) {
                if ((Keyboard.Modifiers & ModifierKeys.Shift) == 0) e.Handled = true;
            };

            Point down = new Point(); bool pressed = false, dragged = false, outsideWarn = false;
            double freeStartMouse = 0, freeStartLeft = 0, freeStartTop = 0;

            Action resetDragVisual = delegate {
                host.Opacity = 1;
                card.Cursor = Cursors.Arrow;
                card.BorderBrush = UiTheme.Solid("#DED6C8");
                card.BorderThickness = new Thickness(1);
                saveHint.Opacity = 0;
                pressScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                pressScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                pressScale.ScaleX = 1; pressScale.ScaleY = 1;
                outsideWarn = false;
                Panel.SetZIndex(host, 0);
                ClearSwapHighlight();
                HideDragGuide();
            };

            Action cancelDrag = delegate {
                if (!dragged) return;
                pressed = false; dragged = false; Dragging = false;
                cancelActiveDrag = null;
                card.ReleaseMouseCapture();
                resetDragVisual();
                Canvas.SetLeft(host, freeStartLeft);
                Canvas.SetTop(host, freeStartTop);
                Toast("已取消拖拽");
                KeepUntil = DateTime.Now.AddSeconds(1);
            };

            card.PreviewMouseRightButtonDown += delegate(object s, MouseButtonEventArgs e) {
                if (dragged) { cancelDrag(); e.Handled = true; }
            };

            card.PreviewMouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) {
                // 跳过卡片内嵌微操作按钮，避免抢占点击。
                DependencyObject origin = e.OriginalSource as DependencyObject;
                while (origin != null && origin != card) {
                    if (origin is Button) return;
                    origin = VisualTreeHelper.GetParent(origin);
                }
                e.Handled = true;
                down = e.GetPosition(card); pressed = true; dragged = false;
                resetDragVisual();
                card.CaptureMouse();
            };
            card.LostMouseCapture += delegate {
                pressed = false; dragged = false; Dragging = false;
                cancelActiveDrag = null;
                resetDragVisual();
            };
            card.PreviewMouseMove += delegate(object s, MouseEventArgs e) {
                if (!pressed || e.LeftButton != MouseButtonState.Pressed) return;
                if (!dragged) {
                    Point now = e.GetPosition(card);
                    if (Math.Abs(now.X - down.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(now.Y - down.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                    dragged = true; Dragging = true; cancelActiveDrag = cancelDrag;
                    host.Opacity = .90; card.Cursor = Cursors.SizeWE; Panel.SetZIndex(host, 5);
                    close.Opacity = 0;
                    if (quickBar != null) quickBar.Opacity = 0;
                    freeStartMouse = e.GetPosition(Surface).X;
                    freeStartLeft = Canvas.GetLeft(host);
                    freeStartTop = Canvas.GetTop(host);
                    CaptureDragTargets();
                }
                // 拖拽中按下 Esc 立即安全回弹，绝不误删。
                if (Keyboard.IsKeyDown(Key.Escape)) { cancelDrag(); e.Handled = true; return; }
                double ropeWidth = Math.Max(Width, 400);
                double left = freeStartLeft + (e.GetPosition(Surface).X - freeStartMouse);
                left = Math.Max(8, Math.Min(ropeWidth - host.Width - 8, left));
                Canvas.SetLeft(host, left);
                double sag = Math.Min(30, ropeWidth * .018);
                double center = left + host.Width / 2;
                double y = 12 + 4 * sag * (center / ropeWidth) * (1 - center / ropeWidth);
                Canvas.SetTop(host, y - 10);

                // 实时给予换位目标高亮、拖出另存提示，并在下方胶囊显式提示「Esc / 右键 取消拖拽」
                var screenPos = Forms.Cursor.Position;
                Photo hoverTarget = FindDragTarget(photo, screenPos);
                HighlightSwapTarget(hoverTarget);
                bool nowOutside = hoverTarget == null && Handle != IntPtr.Zero && !ActiveRegion().Contains(screenPos);
                if (hoverTarget != null) {
                    ShowDragGuide("松手与该图片交换位置");
                } else if (nowOutside) {
                    ShowDragGuide("松手选择保存位置另存该图片");
                } else {
                    ShowDragGuide("拖动调整位置 · 拖出绳区可另存");
                }
                if (nowOutside != outsideWarn) {
                    outsideWarn = nowOutside;
                    card.BorderBrush = nowOutside ? UiTheme.TealInk : UiTheme.Solid("#DED6C8");
                    card.BorderThickness = new Thickness(nowOutside ? 1.8 : 1);
                    saveHint.BeginAnimation(OpacityProperty, UiTheme.AnimateHold(saveHint.Opacity, nowOutside ? 1 : 0, 120, !nowOutside));
                    double targetScale = nowOutside ? 0.94 : 1.0;
                    pressScale.BeginAnimation(ScaleTransform.ScaleXProperty, UiTheme.AnimateHold(pressScale.ScaleX, targetScale, 130, false));
                    pressScale.BeginAnimation(ScaleTransform.ScaleYProperty, UiTheme.AnimateHold(pressScale.ScaleY, targetScale, 130, false));
                }
                e.Handled = true;
            };
            card.PreviewMouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) {
                bool wasDragged = dragged;
                pressed = false; dragged = false; Dragging = false;
                cancelActiveDrag = null;
                card.ReleaseMouseCapture();
                resetDragVisual();
                if (wasDragged) FinishLiveMove(photo, host, Forms.Cursor.Position);
                else Copy(photo, pressScale);
                KeepUntil = DateTime.Now.AddSeconds(1);
                e.Handled = true;
            };
            return host;
        }

        Photo FindDragTarget(Photo draggingPhoto, System.Drawing.Point point) {
            foreach (var entry in dragTargets) {
                if (entry.Key != draggingPhoto && entry.Value.Contains(new Point(point.X, point.Y))) return entry.Key;
            }
            return null;
        }

        void HighlightSwapTarget(Photo target) {
            Border targetBorder = null;
            if (target != null) cardMap.TryGetValue(target, out targetBorder);
            if (highlightedTargetCard == targetBorder) return;
            ClearSwapHighlight();
            if (targetBorder != null) {
                highlightedTargetCard = targetBorder;
                targetBorder.BorderBrush = UiTheme.AccentWood;
                targetBorder.BorderThickness = new Thickness(2);
            }
        }

        void ClearSwapHighlight() {
            if (highlightedTargetCard != null) {
                highlightedTargetCard.BorderBrush = UiTheme.Solid("#E5DDD2");
                highlightedTargetCard.BorderThickness = new Thickness(1);
                highlightedTargetCard = null;
            }
        }

        void ClosePhotoMenu() {
            bool wasOpen = photoMenu != null;
            if (photoMenu != null) photoMenu.IsOpen = false;
            if (outsideClick != null) { outsideClick.Dispose(); outsideClick = null; }
            photoMenu = null;
            if (wasOpen) { Busy = false; KeepUntil = DateTime.Now.AddMilliseconds(700); }
        }

        void CaptureDragTargets() {
            dragTargets.Clear();
            foreach (UIElement child in Surface.Children) {
                FrameworkElement element = child as FrameworkElement;
                Photo target = element == null ? null : element.Tag as Photo;
                if (target == null) continue;
                try {
                    Point a = element.PointToScreen(new Point(0, 0));
                    Point b = element.PointToScreen(new Point(element.ActualWidth, element.ActualHeight));
                    dragTargets.Add(new KeyValuePair<Photo, Rect>(target, new Rect(a, b)));
                } catch { }
            }
        }

        void FinishLiveMove(Photo photo, FrameworkElement host, System.Drawing.Point point) {
            Photo target = FindDragTarget(photo, point);
            if (target != null) {
                try { store.Swap(photo, target); } catch (Exception ex) { error(ex); }
                return;
            }
            if (!ActiveRegion().Contains(point)) {
                // 拖出晾衣绳松手改为弹出自定义保存位置窗口，照片保留在绳上（清理交由卡片右上角 × 或菜单）
                Rebuild(false);
                if (SaveAsRequested != null) SaveAsRequested(photo);
                else SaveAs(photo);
                return;
            }
            try {
                double ropeWidth = Math.Max(Width, 400);
                double left = Canvas.GetLeft(host);
                if (!Double.IsNaN(left)) {
                    store.SetPlacement(photo, (left + host.Width / 2) / ropeWidth);
                    Rebuild(false);
                }
            } catch (Exception ex) { error(ex); }
        }

        /// <summary>
        /// 拖拽过程中的实时悬浮操作与安全取消提示条（清晰显式告知用户可按 Esc 或右键取消拖拽）。
        /// </summary>
        public void ShowDragGuide(string actionHint) {
            if (dragGuidePill == null) {
                var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                dragGuideMain = new TextBlock {
                    FontFamily = UiTheme.FontUi, FontSize = 12, FontWeight = FontWeights.Medium,
                    Foreground = UiTheme.PrimaryFg, VerticalAlignment = VerticalAlignment.Center
                };
                row.Children.Add(dragGuideMain);

                row.Children.Add(new Border { Width = 1, Height = 12, Background = UiTheme.Solid("#44FFFFFF"), Margin = new Thickness(10, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });

                var escBadge = new Border {
                    Background = UiTheme.Solid("#28FFFFFF"), BorderBrush = UiTheme.Solid("#48FFFFFF"), BorderThickness = new Thickness(0.8),
                    CornerRadius = new CornerRadius(4.5), Padding = new Thickness(5, 1, 5, 1), VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock { Text = "Esc", FontFamily = UiTheme.FontMono, FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = UiTheme.PrimaryFg }
                };
                row.Children.Add(escBadge);
                row.Children.Add(new TextBlock {
                    Text = " 或 右键 取消", FontFamily = UiTheme.FontUi, FontSize = 11.5,
                    Foreground = UiTheme.Solid("#CBE0DC"), VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(4, 0, 0, 0)
                });

                dragGuidePill = new Border {
                    Child = row,
                    Background = UiTheme.VerticalGradient("#2B5751", "#20433E"),
                    BorderBrush = UiTheme.Solid("#45FFFFFF"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(15),
                    Padding = new Thickness(13, 6.5, 13, 6.5),
                    Effect = UiTheme.ToastShadow(),
                    IsHitTestVisible = false
                };
                Panel.SetZIndex(dragGuidePill, 20);
                Surface.Children.Add(dragGuidePill);
            }
            dragGuideMain.Text = actionHint;
            dragGuidePill.Measure(new Size(640, 50));
            Canvas.SetTop(dragGuidePill, ToastTop(ActiveBandHeight(Width), dragGuidePill.DesiredSize.Height, Height));
            Canvas.SetLeft(dragGuidePill, (Width - dragGuidePill.DesiredSize.Width) / 2);
        }

        public void HideDragGuide() {
            if (dragGuidePill != null) {
                Surface.Children.Remove(dragGuidePill);
                dragGuidePill = null;
                dragGuideMain = null;
            }
        }

        internal void FinishPhotoDrag(Photo photo, DragDropEffects result, bool cancelled, bool released, System.Drawing.Point point) {
            if (cancelled || !released) return;
            if (!ActiveRegion().Contains(point)) {
                if (SaveAsRequested != null) SaveAsRequested(photo);
                else if (!testMode) SaveAs(photo);
                return;
            }
            if (droppedOnCard || result == DragDropEffects.Link) return;
            try {
                double width = Math.Max(Width, 400);
                double x = PointFromScreen(new Point(point.X, point.Y)).X;
                store.SetPlacement(photo, x / width);
                Rebuild(false);
            } catch (Exception ex) { error(ex); }
        }

        // 剪贴板负载：向目标应用同时提供文件与完整位图。
        public static DataObject DragData(Photo photo) {
            var data = new DataObject(); data.SetFileDropList(new StringCollection { photo.File });
            data.SetData("ShaiTu.PhotoId", photo.File);
            data.SetData(DataFormats.Bitmap, Store.ReadImage(photo.File, false)); return data;
        }

        // 内部拖拽负载：不暴露文件或位图格式，防止拖出时在桌面生成副本。
        public static DataObject DragPayload(Photo photo) {
            var data = new DataObject();
            data.SetData("ShaiTu.PhotoId", photo.File);
            return data;
        }

        void Copy(Photo p, ScaleTransform feedbackScale = null) {
            Try(delegate {
                var data = DragData(p); data.SetData("ShaiTu.Source", "owned");
                Clipboard.SetDataObject(data, true); OwnClipboardSequence = Native.GetClipboardSequenceNumber();
                if (feedbackScale != null && !testMode) {
                    var tap = new DoubleAnimation(0.96, 1.0, TimeSpan.FromMilliseconds(140)) { EasingFunction = UiTheme.EaseOut, FillBehavior = FillBehavior.Stop };
                    feedbackScale.BeginAnimation(ScaleTransform.ScaleXProperty, tap);
                    feedbackScale.BeginAnimation(ScaleTransform.ScaleYProperty, tap);
                }
                Toast("已复制图片");
            });
        }

        public void Toast(string message) {
            if (activeToastTimer != null) { activeToastTimer.Stop(); activeToastTimer = null; }
            if (activeToast != null) { Surface.Children.Remove(activeToast); activeToast = null; }

            bool isSuccess = message.StartsWith("✓") || message.Contains("已复制") || message.Contains("已保存");
            string clean = message.StartsWith("✓ ") ? message.Substring(2) : message.StartsWith("✓") ? message.Substring(1) : message;
            var toast = UiTheme.CreateToastPill(clean, isSuccess);
            toast.Measure(new Size(420, 50));
            double top = ToastTop(ActiveBandHeight(Width), toast.DesiredSize.Height, Height);
            Canvas.SetTop(toast, top);
            Canvas.SetLeft(toast, (Width - toast.DesiredSize.Width) / 2);

            if (!testMode) {
                var rise = new TranslateTransform(0, 6);
                toast.RenderTransform = rise;
                toast.Opacity = 0;
                toast.BeginAnimation(OpacityProperty, UiTheme.AnimateHold(0, 1, 150, false));
                rise.BeginAnimation(TranslateTransform.YProperty, UiTheme.AnimateHold(6, 0, 160, false));
            }

            activeToast = toast;
            Surface.Children.Add(toast);

            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.4) };
            activeToastTimer = timer;
            timer.Tick += delegate {
                timer.Stop();
                if (activeToast != toast) return;
                if (testMode) {
                    Surface.Children.Remove(toast);
                    activeToast = null;
                } else {
                    var fadeOut = UiTheme.AnimateHold(toast.Opacity, 0, 150, true);
                    fadeOut.Completed += delegate {
                        Surface.Children.Remove(toast);
                        if (activeToast == toast) activeToast = null;
                    };
                    toast.BeginAnimation(OpacityProperty, fadeOut);
                }
            };
            timer.Start();
            KeepUntil = DateTime.Now.AddSeconds(2);
        }

        public static double ToastTop(double bandHeight, double toastHeight, double windowHeight) {
            return Math.Max(14, Math.Min(bandHeight + 10, windowHeight - toastHeight - 16));
        }

        void RemoveAnimated(Photo p, FrameworkElement element) {
            Busy = true;
            var fade = UiTheme.Animate(1, 0, 180, true);
            var fall = new TranslateTransform();
            var group = element.RenderTransform as TransformGroup;
            if (group != null) group.Children.Add(fall);
            fall.BeginAnimation(TranslateTransform.YProperty, UiTheme.Animate(0, 42, 180, true));
            fade.Completed += delegate { Try(delegate { store.Remove(p); }); Busy = false; Rebuild(false); };
            element.BeginAnimation(UIElement.OpacityProperty, fade);
        }

        void Preview(Photo p) {
            if (PreviewRequested != null) { PreviewRequested(p); return; }
            Try(delegate { Process.Start(new ProcessStartInfo(p.File) { UseShellExecute = true }); });
        }

        void Edit(Photo p) { Try(delegate { Process.Start("mspaint.exe", "\"" + p.File + "\""); }); }

        void SaveAs(Photo p) {
            Busy = true;
            try {
                var dialog = new Microsoft.Win32.SaveFileDialog { Filter = "PNG 图片|*.png", FileName = "截图-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".png", AddExtension = true };
                if (dialog.ShowDialog() == true) { File.Copy(p.File, dialog.FileName, true); Toast("已保存到本地"); }
            } catch (Exception ex) { error(ex); } finally { Busy = false; KeepUntil = DateTime.Now.AddSeconds(1); }
        }

        void Try(Action action) { try { action(); } catch (Exception e) { error(e); } }
    }
}
