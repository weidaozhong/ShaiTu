using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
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

namespace ShaiTu {
    /// <summary>
    /// 晒图取字工作台：支持原图查看、缩放、多图切换、无干扰框选取字与右侧内联对照校对。
    /// </summary>
    public sealed class WorkbenchWindow : Window {
        readonly Store store;
        Photo photo;
        readonly Action<Exception> error;
        readonly Action closed;
        BitmapSource image;
        OcrDocument document;
        string editedText;
        bool closing, suppressDeactivate, everActivated;
        bool manualZoom;
        bool editorOpen;
        bool updatingEditor;
        double widthBeforeEditor;
        int ocrGeneration;
        double scale = 1, dpiScale = 1;
        IntPtr handle;
        readonly List<OcrWord> selected = new List<OcrWord>();
        bool dragging;
        Point dragStart;
        bool resizing;
        ResizeEdge resizeEdge;
        Point resizeStart;
        double resizeLeft, resizeTop, resizeWidth, resizeHeight;

        ScrollViewer scroller;
        Grid stageCenter;
        Border imageCard;
        Canvas host, overlay, selectionLayer, dragLayer;
        Image imageView;
        TextBlock status, title, dimensions, zoomLabel, navLabel;
        Border statusDot, navGroup;
        Button prevBtn, nextBtn, zoomOutBtn, zoomFitBtn, zoomInBtn;
        Button editToggleBtn, retryBtn, selectAllBtn, copyAllBtn, copySelectedBtn;
        Border editorHost;
        Border editorBoxFrame;
        TextBox editorBox;
        TextBlock editorFootHint;
        Button resetEditBtn;
        Border toast;
        DispatcherTimer toastTimer;

        public WorkbenchWindow(Store state, Photo item, Action<Exception> onError, Action onClosed) {
            store = state; photo = item; error = onError; closed = onClosed;
            Title = "晒图 · 取字";
            Icon = AppIcons.WindowIcon;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.CanResize;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = true;
            Topmost = true;
            MinWidth = 660; MinHeight = 400;
            FontFamily = UiTheme.FontUi;
            UiTheme.ApplyCrispRendering(this);
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

            Build();
            LoadPhoto(photo, false);
            SizeToCurrentImage();

            SourceInitialized += delegate {
                handle = new WindowInteropHelper(this).Handle;
                HwndSource source = HwndSource.FromHwnd(handle);
                if (source != null) dpiScale = source.CompositionTarget.TransformToDevice.M22;
            };
            Loaded += delegate {
                Fit();
                StartOcr();
            };
            SizeChanged += delegate { if (!manualZoom) Fit(); };
            Activated += delegate { everActivated = true; suppressDeactivate = false; };
            StateChanged += delegate {
                bool minimized = WindowState == WindowState.Minimized;
                suppressDeactivate = minimized;
                if (MinimizedChanged != null) MinimizedChanged(minimized);
            };
            Deactivated += delegate {
                if (!everActivated || closing || suppressDeactivate || WindowState == WindowState.Minimized) return;
                // 点击窗口外等同最小化，延迟投递避免重入 WPF 激活回调。
                Dispatcher.BeginInvoke(new Action(delegate {
                    if (!closing && !suppressDeactivate && WindowState != WindowState.Minimized) {
                        suppressDeactivate = true;
                        WindowState = WindowState.Minimized;
                    }
                }), DispatcherPriority.Background);
            };
            Closed += delegate { closing = true; if (closed != null) closed(); };
            PreviewKeyDown += OnKeyDown;
        }

        public event Action<bool> MinimizedChanged;

        public void Restore() {
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Show();
            Activate();
        }

        public bool HasText { get { return document != null && document.WordCount > 0; } }
        public int WordCount { get { return document == null ? 0 : document.WordCount; } }
        public string RecognizedText { get { return document == null ? "" : document.Text; } }
        public double DisplayScale { get { return scale; } }

        void SizeToCurrentImage() {
            if (image != null) {
                double maxWidth = Math.Max(MinWidth, SystemParameters.WorkArea.Width * .78);
                double maxHeight = Math.Max(MinHeight, SystemParameters.WorkArea.Height * .78);
                Width = Math.Max(MinWidth, Math.Min(maxWidth, image.PixelWidth + 116));
                Height = Math.Max(MinHeight, Math.Min(maxHeight, image.PixelHeight + 206));
            } else {
                Width = 900; Height = 620;
            }
        }

        void Build() {
            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(54) });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var shell = new Grid();
            shell.Children.Add(grid);
            var root = UiTheme.CreateWindowFrame(shell, 16, 18);
            AddResizeZones(shell);

            // 精致低调的右下角缩放抓手，位于底栏安全留白区之外，绝不遮挡按钮文字。
            var grip = new System.Windows.Shapes.Path {
                Data = Geometry.Parse("M 0,8 L 8,0 M 4,10 L 10,4"),
                Stroke = UiTheme.InkMuted, StrokeThickness = 1.1, Opacity = 0.42, IsHitTestVisible = false,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 6, 6)
            };
            Panel.SetZIndex(grip, 25);
            shell.Children.Add(grip);
            Content = root;

            grid.Children.Add(BuildTopBar());

            // 中部工作区：左图画布 + 右侧可折展对照校对面板
            var body = new Grid { Margin = new Thickness(14, 0, 14, 12) };
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            scroller = new ScrollViewer {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Background = UiTheme.CanvasStageBg,
                Padding = new Thickness(14)
            };
            scroller.PreviewMouseWheel += OnStageWheel;

            host = new Canvas { Background = Brushes.Transparent };
            imageView = new Image { Stretch = Stretch.Fill };
            RenderOptions.SetBitmapScalingMode(imageView, BitmapScalingMode.HighQuality);
            host.Children.Add(imageView);

            overlay = new Canvas { Background = Brushes.Transparent, IsHitTestVisible = true, Cursor = Cursors.IBeam };
            selectionLayer = new Canvas { IsHitTestVisible = false };
            dragLayer = new Canvas { IsHitTestVisible = false };
            overlay.Children.Add(selectionLayer);
            overlay.Children.Add(dragLayer);
            host.Children.Add(overlay);
            overlay.MouseLeftButtonDown += OnOverlayDown;
            overlay.MouseMove += OnOverlayMove;
            overlay.MouseLeftButtonUp += OnOverlayUp;

            // 给相纸截图加一层温润白底与轻投影，在暖砂工作台槽上自然浮起。
            imageCard = new Border {
                Background = UiTheme.SurfaceBg,
                CornerRadius = new CornerRadius(6),
                BorderBrush = UiTheme.Solid("#1A1F1C18"),
                BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Child = host,
                Effect = new DropShadowEffect { Color = Color.FromRgb(36, 28, 18), Opacity = 0.12, BlurRadius = 14, ShadowDepth = 3, Direction = 270 }
            };
            stageCenter = new Grid { HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch };
            stageCenter.Children.Add(imageCard);
            scroller.Content = stageCenter;

            var stageBorder = new Border {
                CornerRadius = new CornerRadius(12),
                ClipToBounds = true,
                Child = scroller,
                BorderBrush = UiTheme.SubtleBorder,
                BorderThickness = new Thickness(1),
                Background = UiTheme.CanvasStageBg
            };
            body.Children.Add(stageBorder);

            editorHost = BuildInlineEditorPanel();
            Grid.SetColumn(editorHost, 1);
            body.Children.Add(editorHost);

            Grid.SetRow(body, 1);
            grid.Children.Add(body);

            var bottom = BuildBottomBar();
            Grid.SetRow(bottom, 2);
            grid.Children.Add(bottom);

            toast = new Border {
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 0, 72), Visibility = Visibility.Collapsed, IsHitTestVisible = false
            };
            Grid.SetRowSpan(toast, 3);
            Panel.SetZIndex(toast, 40);
            grid.Children.Add(toast);
        }

        FrameworkElement BuildTopBar() {
            var bar = new Border { Background = Brushes.Transparent, Padding = new Thickness(18, 0, 12, 0) };
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent };
            // 品牌暖木身份小点
            var brandDot = new Border {
                Width = 8, Height = 8, CornerRadius = new CornerRadius(4),
                Background = UiTheme.AccentWood, Margin = new Thickness(0, 0, 9, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            title = new TextBlock { FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = UiTheme.InkPrimary, VerticalAlignment = VerticalAlignment.Center };
            dimensions = new TextBlock { FontSize = 12, Foreground = UiTheme.InkMuted, Margin = new Thickness(10, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            left.Children.Add(brandDot);
            left.Children.Add(title);
            left.Children.Add(dimensions);

            // 绳上多图切换微胶囊（仅多于 1 张截图时出现）
            var navStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            prevBtn = UiTheme.CreateButton(UiTheme.Icon(UiTheme.IconChevronLeft, 12, UiTheme.InkSecondary, 1.8), UiTheme.ButtonKind.IconGhost, delegate { SwitchPhoto(-1); }, "上一张截图 (←)", 6, new Thickness(5, 4, 5, 4));
            navLabel = new TextBlock { FontSize = 11.5, FontWeight = FontWeights.Medium, Foreground = UiTheme.InkSecondary, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 4, 0) };
            nextBtn = UiTheme.CreateButton(UiTheme.Icon(UiTheme.IconChevronRight, 12, UiTheme.InkSecondary, 1.8), UiTheme.ButtonKind.IconGhost, delegate { SwitchPhoto(1); }, "下一张截图 (→)", 6, new Thickness(5, 4, 5, 4));
            navStack.Children.Add(prevBtn);
            navStack.Children.Add(navLabel);
            navStack.Children.Add(nextBtn);
            navGroup = new Border {
                Background = UiTheme.SubtleBg, BorderBrush = UiTheme.SubtleBorder, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8), Padding = new Thickness(2), Margin = new Thickness(14, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center, Child = navStack, Visibility = Visibility.Collapsed
            };
            left.Children.Add(navGroup);

            left.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e) {
                DependencyObject origin = e.OriginalSource as DependencyObject;
                while (origin != null && origin != left) {
                    if (origin is Button) return;
                    origin = VisualTreeHelper.GetParent(origin);
                }
                if (e.ButtonState == MouseButtonState.Pressed) { try { DragMove(); } catch { } }
            };
            grid.Children.Add(left);

            var rightTools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            // 缩放工具胶囊（锐利清晰的 − / 100% / +，支持 Ctrl+滚轮）
            var zoomStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            zoomOutBtn = UiTheme.CreateButton(UiTheme.Icon(UiTheme.IconZoomOut, 11, UiTheme.InkPrimary, 1.85), UiTheme.ButtonKind.IconGhost, delegate { StepZoom(-0.2); }, "缩小视图 (Ctrl + 滚轮)", 6, new Thickness(7, 5, 7, 5));
            zoomLabel = new TextBlock { Text = "100%", FontSize = 11.5, FontWeight = FontWeights.Medium, Foreground = UiTheme.InkSecondary, MinWidth = 38, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            zoomFitBtn = UiTheme.CreateButton(zoomLabel, UiTheme.ButtonKind.IconGhost, delegate { manualZoom = false; Fit(); }, "重置为适配窗口大小 (Ctrl + 0)", 6, new Thickness(4, 4, 4, 4));
            zoomInBtn = UiTheme.CreateButton(UiTheme.Icon(UiTheme.IconZoomIn, 11, UiTheme.InkPrimary, 1.85), UiTheme.ButtonKind.IconGhost, delegate { StepZoom(0.2); }, "放大视图 (Ctrl + 滚轮)", 6, new Thickness(7, 5, 7, 5));
            zoomStack.Children.Add(zoomOutBtn);
            zoomStack.Children.Add(zoomFitBtn);
            zoomStack.Children.Add(zoomInBtn);
            var zoomGroup = new Border {
                Background = UiTheme.SubtleBg, BorderBrush = UiTheme.SubtleBorder, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8), Padding = new Thickness(2), Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center, Child = zoomStack
            };
            rightTools.Children.Add(zoomGroup);

            // 快捷另存原图（大图查看时无需关窗返回晾衣绳）
            var saveBtn = UiTheme.CreateButton(UiTheme.Icon(UiTheme.IconSave, 13, UiTheme.InkSecondary, 1.65), UiTheme.ButtonKind.IconGhost, delegate { SaveCurrentPhoto(); }, "另存原图到本地 (Ctrl + S)", 8, new Thickness(7, 6, 7, 6));
            saveBtn.Margin = new Thickness(0, 0, 6, 0);
            rightTools.Children.Add(saveBtn);

            // 右侧内联对照校对开关
            var editContent = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            editContent.Children.Add(UiTheme.Icon(UiTheme.IconSidebar, 13, UiTheme.InkSecondary, 1.6));
            editContent.Children.Add(new TextBlock { Text = "校对全文", Margin = new Thickness(5, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            editToggleBtn = UiTheme.CreateButton(editContent, UiTheme.ButtonKind.Secondary, delegate { ToggleInlineEditor(); }, "展开右侧校对面板，边看原图边改字 (Ctrl + E)", 8, new Thickness(10, 5, 10, 5));
            editToggleBtn.IsEnabled = false;
            editToggleBtn.Margin = new Thickness(0, 0, 10, 0);
            rightTools.Children.Add(editToggleBtn);

            // 细竖分隔线
            rightTools.Children.Add(new Border { Width = 1, Height = 16, Background = UiTheme.SubtleBorder, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });

            var minimize = UiTheme.CreateButton(UiTheme.Icon(UiTheme.IconMinimize, 13, UiTheme.InkSecondary, 1.7), UiTheme.ButtonKind.IconGhost, delegate { suppressDeactivate = true; WindowState = WindowState.Minimized; }, "最小化到任务栏", 8, new Thickness(8, 7, 8, 7));
            var close = UiTheme.CreateButton(UiTheme.Icon(UiTheme.IconClose, 13, UiTheme.InkSecondary, 1.7), UiTheme.ButtonKind.DangerGhost, delegate { Close(); }, "关闭 (Esc)", 8, new Thickness(8, 7, 8, 7));
            rightTools.Children.Add(minimize);
            rightTools.Children.Add(close);

            Grid.SetColumn(rightTools, 1);
            grid.Children.Add(rightTools);
            bar.Child = grid;
            return bar;
        }

        /// <summary>
        /// 右侧内联校对全文面板：定宽内部容器 + 圆角暖白输入槽 + 无重复主 CTA（复用底栏单一主动作）。
        /// </summary>
        Border BuildInlineEditorPanel() {
            var inner = new Grid { Width = 278 };
            inner.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            inner.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            inner.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var head = new Grid { Margin = new Thickness(14, 12, 12, 8) };
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var headTitle = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            headTitle.Children.Add(new TextBlock { Text = "校对全文", FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = UiTheme.InkPrimary });
            headTitle.Children.Add(new TextBlock { Text = "边看原图边修正，改完直接点底栏复制", FontSize = 11, Foreground = UiTheme.InkMuted, Margin = new Thickness(0, 2, 0, 0) });
            head.Children.Add(headTitle);

            resetEditBtn = UiTheme.CreateButton("还原原文", UiTheme.ButtonKind.Ghost, delegate {
                if (document == null) return;
                editedText = null;
                SyncEditorBox();
                UpdateStatus();
                ShowToast("已还原识别原文");
            }, "放弃手动修改，还原为识别结果", 7, new Thickness(8, 4, 8, 4));
            resetEditBtn.FontSize = 11.5;
            resetEditBtn.Visibility = Visibility.Collapsed;
            Grid.SetColumn(resetEditBtn, 1);
            head.Children.Add(resetEditBtn);
            inner.Children.Add(head);

            editorBox = new TextBox {
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                FontFamily = UiTheme.FontUi,
                FontSize = 13.5,
                Foreground = UiTheme.InkPrimary,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(10, 9, 10, 9)
            };
            editorBoxFrame = new Border {
                Background = UiTheme.SurfaceBg,
                BorderBrush = UiTheme.SubtleBorder,
                BorderThickness = new Thickness(1.2),
                CornerRadius = new CornerRadius(10),
                Margin = new Thickness(12, 0, 12, 8),
                Child = editorBox
            };
            editorBox.GotKeyboardFocus += delegate { editorBoxFrame.BorderBrush = UiTheme.AccentWood; };
            editorBox.LostKeyboardFocus += delegate { editorBoxFrame.BorderBrush = UiTheme.SubtleBorder; };
            editorBox.TextChanged += delegate {
                if (updatingEditor || document == null) return;
                string current = editorBox.Text;
                editedText = String.Equals(current, document.Text, StringComparison.Ordinal) ? null : current;
                resetEditBtn.Visibility = editedText != null ? Visibility.Visible : Visibility.Collapsed;
                UpdateEditorFootHint();
                UpdateStatus();
            };
            Grid.SetRow(editorBoxFrame, 1);
            inner.Children.Add(editorBoxFrame);

            editorFootHint = new TextBlock {
                Text = "实时同步到底栏「复制全文」",
                FontSize = 11,
                Foreground = UiTheme.InkMuted,
                Margin = new Thickness(14, 0, 14, 11)
            };
            Grid.SetRow(editorFootHint, 2);
            inner.Children.Add(editorFootHint);

            return new Border {
                Width = 0,
                Margin = new Thickness(0),
                Background = UiTheme.BarBg,
                BorderBrush = UiTheme.SubtleBorder,
                BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(12),
                ClipToBounds = true,
                Child = inner
            };
        }

        void UpdateEditorFootHint() {
            if (editorFootHint == null) return;
            string current = editorBox == null ? "" : editorBox.Text;
            int count = String.IsNullOrEmpty(current) ? 0 : current.Replace("\r", "").Replace("\n", "").Length;
            editorFootHint.Text = editedText != null
                ? "已修改 · 共 " + count + " 字，点底栏即可复制"
                : "原文共 " + count + " 字 · 修改后实时生效";
            editorFootHint.Foreground = editedText != null ? UiTheme.AccentWoodDark : UiTheme.InkMuted;
        }

        Border BuildBottomBar() {
            var bar = new Border {
                Background = UiTheme.BarBg,
                BorderBrush = UiTheme.SubtleBorder,
                BorderThickness = new Thickness(0, 1, 0, 0),
                // 右侧预留 26px 安全距，彻底隔离角落缩放抓手与按钮文字。
                Padding = new Thickness(18, 10, 26, 12),
                CornerRadius = new CornerRadius(0, 0, 16, 16)
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var statusGroup = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            statusDot = new Border {
                Width = 7, Height = 7, CornerRadius = new CornerRadius(3.5),
                Background = UiTheme.AccentWood, Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            status = new TextBlock {
                Text = "正在本地识别文字…",
                FontSize = 12.5,
                Foreground = UiTheme.InkSecondary,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            statusGroup.Children.Add(statusDot);
            statusGroup.Children.Add(status);
            grid.Children.Add(statusGroup);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            retryBtn = UiTheme.CreateButton("重新识别", UiTheme.ButtonKind.Ghost, delegate {
                document = null; editedText = null; selected.Clear(); RedrawSelection(); StartOcr();
            }, "重新执行本地文字识别", 8, new Thickness(10, 6, 10, 6));
            retryBtn.IsEnabled = false;
            buttons.Children.Add(retryBtn);

            selectAllBtn = UiTheme.CreateButton("全选", UiTheme.ButtonKind.Ghost, delegate { ToggleSelectAll(); }, "全选或取消全选识别文字 (Ctrl + A)", 8, new Thickness(10, 6, 10, 6));
            selectAllBtn.IsEnabled = false;
            selectAllBtn.Margin = new Thickness(4, 0, 0, 0);
            buttons.Children.Add(selectAllBtn);

            copyAllBtn = UiTheme.CreateButton("复制全部", UiTheme.ButtonKind.Primary, delegate { Copy(true); }, "复制整张图的全部文字", 8, new Thickness(14, 6.5, 14, 6.5));
            copyAllBtn.IsEnabled = false;
            copyAllBtn.Margin = new Thickness(8, 0, 0, 0);
            buttons.Children.Add(copyAllBtn);

            copySelectedBtn = UiTheme.CreateButton("复制选中", UiTheme.ButtonKind.Primary, delegate { Copy(false); }, "复制当前选中的文字 (Ctrl + C)", 8, new Thickness(14, 6.5, 14, 6.5));
            copySelectedBtn.Visibility = Visibility.Collapsed;
            copySelectedBtn.Margin = new Thickness(8, 0, 0, 0);
            buttons.Children.Add(copySelectedBtn);

            Grid.SetColumn(buttons, 1);
            grid.Children.Add(buttons);
            bar.Child = grid;
            return bar;
        }

        void LoadPhoto(Photo target, bool runOcr) {
            photo = target;
            document = null;
            editedText = null;
            selected.Clear();
            manualZoom = false;
            RedrawSelection();
            if (editorBox != null) {
                updatingEditor = true;
                editorBox.Text = "";
                updatingEditor = false;
                resetEditBtn.Visibility = Visibility.Collapsed;
            }

            try { image = Store.ReadImage(photo.File, false); } catch (Exception ex) { image = null; error(ex); }
            if (image != null) {
                imageView.Source = image;
                title.Text = "截图 " + (File.Exists(photo.File) ? new FileInfo(photo.File).LastWriteTime.ToString("MM-dd HH:mm") : "");
                dimensions.Text = image.PixelWidth + " × " + image.PixelHeight + " · " + (File.Exists(photo.File) ? Math.Max(1, new FileInfo(photo.File).Length / 1024) + " KB" : "");
            }
            UpdateNavControls();
            if (runOcr) {
                Fit();
                StartOcr();
            }
        }

        void UpdateNavControls() {
            if (store == null || store.Items.Count <= 1) {
                navGroup.Visibility = Visibility.Collapsed;
                return;
            }
            int idx = store.Items.IndexOf(photo);
            if (idx < 0) { navGroup.Visibility = Visibility.Collapsed; return; }
            navGroup.Visibility = Visibility.Visible;
            navLabel.Text = (idx + 1) + " / " + store.Items.Count;
            prevBtn.IsEnabled = idx > 0;
            nextBtn.IsEnabled = idx < store.Items.Count - 1;
        }

        void SwitchPhoto(int delta) {
            if (store == null || store.Items.Count <= 1) return;
            int idx = store.Items.IndexOf(photo);
            if (idx < 0) return;
            int nextIdx = idx + delta;
            if (nextIdx < 0 || nextIdx >= store.Items.Count) return;
            LoadPhoto(store.Items[nextIdx], true);
        }

        void OnStageWheel(object sender, MouseWheelEventArgs e) {
            if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
            e.Handled = true;
            StepZoom(e.Delta > 0 ? 0.15 : -0.15);
        }

        void StepZoom(double delta) {
            if (image == null) return;
            manualZoom = true;
            scale = Math.Max(0.25, Math.Min(3.0, scale + delta));
            ApplyScale();
        }

        void Fit() {
            if (image == null || scroller == null) return;
            double availableWidth = scroller.ActualWidth > 40 ? scroller.ActualWidth - 34 : ActualWidth - (editorOpen ? 370 : 88);
            double availableHeight = scroller.ActualHeight > 40 ? scroller.ActualHeight - 34 : ActualHeight - 180;
            if (availableWidth < 20 || availableHeight < 20) return;
            scale = Math.Min(availableWidth / image.PixelWidth, availableHeight / image.PixelHeight);
            if (scale > 1) scale = 1;
            ApplyScale();
        }

        void ApplyScale() {
            if (image == null) return;
            host.Width = Math.Max(1, image.PixelWidth * scale);
            host.Height = Math.Max(1, image.PixelHeight * scale);
            imageView.Width = host.Width; imageView.Height = host.Height;
            overlay.Width = host.Width; overlay.Height = host.Height;
            selectionLayer.Width = host.Width; selectionLayer.Height = host.Height;
            dragLayer.Width = host.Width; dragLayer.Height = host.Height;
            if (zoomLabel != null) zoomLabel.Text = Math.Round(scale * 100) + "%";
            RedrawSelection();
        }

        public void StartOcr() {
            if (image == null || closing) return;
            int generation = ++ocrGeneration;
            retryBtn.IsEnabled = false;
            selectAllBtn.IsEnabled = false;
            copyAllBtn.IsEnabled = false;
            copySelectedBtn.Visibility = Visibility.Collapsed;
            editToggleBtn.IsEnabled = false;
            statusDot.Background = UiTheme.AccentWood;
            status.Text = "正在本地识别文字…";
            BitmapSource source = image;
            ThreadPool.QueueUserWorkItem(delegate {
                try {
                    OcrDocument result = OcrService.Recognize(source);
                    Dispatcher.BeginInvoke(new Action(delegate { if (!closing && generation == ocrGeneration) OnRecognized(result); }));
                } catch (Exception ex) {
                    Dispatcher.BeginInvoke(new Action(delegate { if (!closing && generation == ocrGeneration) OnRecognizeFailed(ex); }));
                }
            });
        }

        void OnRecognized(OcrDocument result) {
            document = result; editedText = null; selected.Clear();
            retryBtn.IsEnabled = true;
            bool hasText = result != null && result.WordCount > 0;
            selectAllBtn.IsEnabled = hasText;
            copyAllBtn.IsEnabled = hasText;
            editToggleBtn.IsEnabled = hasText;
            SyncEditorBox();
            RedrawSelection();
            UpdateStatus();
        }

        void OnRecognizeFailed(Exception ex) {
            retryBtn.IsEnabled = true;
            statusDot.Background = UiTheme.DangerFg;
            status.Text = ex.Message;
            error(ex);
        }

        void SyncEditorBox() {
            if (editorBox == null) return;
            updatingEditor = true;
            editorBox.Text = document == null ? "" : (String.IsNullOrEmpty(editedText) ? document.Text : editedText);
            updatingEditor = false;
            resetEditBtn.Visibility = editedText != null ? Visibility.Visible : Visibility.Collapsed;
            UpdateEditorFootHint();
        }

        public void ToggleInlineEditor(bool animate = true) {
            if (document == null || document.WordCount == 0) return;
            editorOpen = !editorOpen;
            UiTheme.ApplyButtonKind(editToggleBtn, editorOpen ? UiTheme.ButtonKind.AccentSoft : UiTheme.ButtonKind.Secondary, 8);

            if (editorOpen) {
                SyncEditorBox();
                double maxW = SystemParameters.WorkArea.Width * 0.88;
                widthBeforeEditor = Width;
                if (Width < 920 && Width + 288 <= maxW) {
                    double targetW = Math.Min(maxW, Width + 288);
                    Left = Math.Max(SystemParameters.WorkArea.Left + 8, Left - (targetW - Width) / 2);
                    Width = targetW;
                }
                editorHost.Margin = new Thickness(12, 0, 0, 0);
                editorHost.BorderThickness = new Thickness(1);
                if (animate) editorHost.BeginAnimation(WidthProperty, UiTheme.AnimateHold(editorHost.ActualWidth, 280, 210, false));
                else { editorHost.BeginAnimation(WidthProperty, null); editorHost.Width = 280; }
                Dispatcher.BeginInvoke(new Action(delegate { editorBox.Focus(); }), DispatcherPriority.Background);
            } else {
                if (animate) {
                    var closeAnim = UiTheme.AnimateHold(editorHost.ActualWidth, 0, 155, true);
                    closeAnim.Completed += delegate {
                        if (!editorOpen) {
                            editorHost.Margin = new Thickness(0);
                            editorHost.BorderThickness = new Thickness(0);
                        }
                    };
                    editorHost.BeginAnimation(WidthProperty, closeAnim);
                } else {
                    editorHost.BeginAnimation(WidthProperty, null);
                    editorHost.Width = 0;
                    editorHost.Margin = new Thickness(0);
                    editorHost.BorderThickness = new Thickness(0);
                }
                if (widthBeforeEditor >= MinWidth && Width > widthBeforeEditor) {
                    double delta = Width - widthBeforeEditor;
                    Width = widthBeforeEditor;
                    Left = Left + delta / 2;
                }
            }
            if (!manualZoom) Dispatcher.BeginInvoke(new Action(Fit), DispatcherPriority.Loaded);
        }

        static int VisibleCharCount(string text) {
            if (String.IsNullOrEmpty(text)) return 0;
            return text.Replace("\r", "").Replace("\n", "").Length;
        }

        void UpdateStatus() {
            if (document == null) return;
            bool hasText = document.WordCount > 0;
            if (!hasText) {
                statusDot.Background = UiTheme.InkMuted;
                status.Text = "未识别到文字 · 可尝试换图或重新识别";
                selectAllBtn.Content = "全选";
                copyAllBtn.Content = "复制全部";
                copySelectedBtn.Visibility = Visibility.Collapsed;
                UiTheme.ApplyButtonKind(copyAllBtn, UiTheme.ButtonKind.Primary, 8);
                return;
            }
            bool allSelected = selected.Count >= document.WordCount;
            selectAllBtn.Content = allSelected ? "取消全选" : "全选";
            string fullLabel = editedText != null ? "复制校对全文" : "复制全部";
            copyAllBtn.Content = fullLabel;

            if (selected.Count == 0) {
                int totalChars = VisibleCharCount(editedText ?? document.Text);
                statusDot.Background = editedText != null ? UiTheme.AccentWood : UiTheme.SuccessFg;
                status.Text = editedText != null
                    ? "已校对全文（共 " + totalChars + " 字）· 点右侧按钮即可复制"
                    : "已识别 " + totalChars + " 字、" + document.Lines.Count + " 行 · 拖选可局部复制";
                copySelectedBtn.Visibility = Visibility.Collapsed;
                UiTheme.ApplyButtonKind(copyAllBtn, UiTheme.ButtonKind.Primary, 8);
            } else {
                string text = OcrSelection.Text(document, selected);
                int selChars = VisibleCharCount(text);
                statusDot.Background = UiTheme.OcrSelectionStroke;
                status.Text = allSelected
                    ? "已全选 " + selChars + " 字 · 按 Esc 取消选中"
                    : "已选 " + selChars + " 字 · 按 Esc 取消选中";
                copySelectedBtn.Content = "复制选中 (" + selChars + "字)";
                copySelectedBtn.Visibility = Visibility.Visible;
                UiTheme.ApplyButtonKind(copyAllBtn, UiTheme.ButtonKind.Secondary, 8);
            }
        }

        void ToggleSelectAll() {
            if (document == null || document.WordCount == 0) return;
            if (selected.Count >= document.WordCount) {
                selected.Clear();
                RedrawSelection();
                UpdateStatus();
            } else {
                SelectAll();
            }
        }

        public void SelectAll() {
            if (document == null || document.WordCount == 0) return;
            selected.Clear();
            selected.AddRange(OcrSelection.All(document));
            RedrawSelection();
            UpdateStatus();
        }

        /// <summary>
        /// 将同行相邻的已选词合并为平滑连贯、等高且外端圆角的高亮带，消除单字碎片感。
        /// </summary>
        void RedrawSelection() {
            if (selectionLayer == null) return;
            selectionLayer.Children.Clear();
            if (document == null || selected.Count == 0) return;

            var chosen = new HashSet<OcrWord>(selected);
            foreach (OcrLine line in document.Lines) {
                int i = 0;
                while (i < line.Words.Count) {
                    if (!chosen.Contains(line.Words[i])) { i++; continue; }
                    int start = i;
                    while (i < line.Words.Count && chosen.Contains(line.Words[i])) i++;
                    int end = i - 1;

                    double minX = Double.MaxValue, minY = Double.MaxValue;
                    double maxX = Double.MinValue, maxY = Double.MinValue;
                    for (int k = start; k <= end; k++) {
                        Rect b = line.Words[k].Box;
                        if (b.Left < minX) minX = b.Left;
                        if (b.Top < minY) minY = b.Top;
                        if (b.Right > maxX) maxX = b.Right;
                        if (b.Bottom > maxY) maxY = b.Bottom;
                    }
                    double padX = 2.0, padY = 1.5;
                    double rx = Math.Max(0, minX * scale - padX);
                    double ry = Math.Max(0, minY * scale - padY);
                    double rw = Math.Max(4, (maxX - minX) * scale + padX * 2);
                    double rh = Math.Max(4, (maxY - minY) * scale + padY * 2);

                    var band = new Rectangle {
                        Width = rw, Height = rh,
                        Fill = UiTheme.OcrSelectionFill,
                        RadiusX = 3.5, RadiusY = 3.5
                    };
                    Canvas.SetLeft(band, rx);
                    Canvas.SetTop(band, ry);
                    selectionLayer.Children.Add(band);
                }
            }
        }

        Rect ImageArea(Point a, Point b) {
            double x1 = Math.Min(a.X, b.X) / scale, y1 = Math.Min(a.Y, b.Y) / scale;
            double x2 = Math.Max(a.X, b.X) / scale, y2 = Math.Max(a.Y, b.Y) / scale;
            return new Rect(x1, y1, Math.Max(0, x2 - x1), Math.Max(0, y2 - y1));
        }

        void OnOverlayDown(object sender, MouseButtonEventArgs e) {
            if (document == null) return;
            Point point = e.GetPosition(overlay);
            if (e.ClickCount == 2) {
                OcrWord word = OcrSelection.WordAt(document, new Point(point.X / scale, point.Y / scale));
                selected.Clear(); if (word != null) selected.Add(word);
                RedrawSelection(); UpdateStatus(); e.Handled = true; return;
            }
            if (e.ClickCount == 3) {
                OcrLine line = OcrSelection.LineAt(document, new Point(point.X / scale, point.Y / scale));
                selected.Clear(); if (line != null) selected.AddRange(line.Words);
                RedrawSelection(); UpdateStatus(); e.Handled = true; return;
            }
            dragging = true; dragStart = point; selected.Clear(); RedrawSelection(); UpdateStatus();
            overlay.CaptureMouse(); e.Handled = true;
        }

        void OnOverlayMove(object sender, MouseEventArgs e) {
            if (!dragging) return;
            Point point = e.GetPosition(overlay);
            Rect area = ImageArea(dragStart, point);
            dragLayer.Children.Clear();
            var rect = new Rectangle {
                Width = Math.Max(1, area.Width * scale), Height = Math.Max(1, area.Height * scale),
                Stroke = UiTheme.OcrSelectionStroke, StrokeThickness = 1.4, Fill = UiTheme.OcrDragFill,
                RadiusX = 3, RadiusY = 3,
                StrokeDashArray = new DoubleCollection { 4, 2.5 }
            };
            Canvas.SetLeft(rect, area.X * scale); Canvas.SetTop(rect, area.Y * scale);
            dragLayer.Children.Add(rect);
            selected.Clear(); selected.AddRange(OcrSelection.Words(document, area));
            RedrawSelection(); UpdateStatus();
        }

        void OnOverlayUp(object sender, MouseButtonEventArgs e) {
            if (!dragging) return;
            dragging = false; overlay.ReleaseMouseCapture();
            dragLayer.Children.Clear();
            UpdateStatus();
            e.Handled = true;
        }

        void OnKeyDown(object sender, KeyEventArgs e) {
            if (Keyboard.FocusedElement is TextBox) {
                if (e.Key == Key.Escape) { ToggleInlineEditor(); e.Handled = true; }
                return;
            }
            if (e.Key == Key.Escape) {
                if (selected.Count > 0) { selected.Clear(); RedrawSelection(); UpdateStatus(); }
                else if (editorOpen) { ToggleInlineEditor(); }
                else Close();
                e.Handled = true; return;
            }
            if (e.Key == Key.Left && Keyboard.Modifiers == ModifierKeys.None) { SwitchPhoto(-1); e.Handled = true; return; }
            if (e.Key == Key.Right && Keyboard.Modifiers == ModifierKeys.None) { SwitchPhoto(1); e.Handled = true; return; }
            if (Keyboard.Modifiers == ModifierKeys.Control) {
                if (e.Key == Key.A) { SelectAll(); e.Handled = true; return; }
                if (e.Key == Key.C) { Copy(selected.Count == 0); e.Handled = true; return; }
                if (e.Key == Key.E) { ToggleInlineEditor(); e.Handled = true; return; }
                if (e.Key == Key.S) { SaveCurrentPhoto(); e.Handled = true; return; }
                if (e.Key == Key.D0 || e.Key == Key.NumPad0) { manualZoom = false; Fit(); e.Handled = true; return; }
                if (e.Key == Key.OemPlus || e.Key == Key.Add) { StepZoom(0.2); e.Handled = true; return; }
                if (e.Key == Key.OemMinus || e.Key == Key.Subtract) { StepZoom(-0.2); e.Handled = true; return; }
            }
        }

        void SaveCurrentPhoto() {
            if (photo == null || !File.Exists(photo.File)) return;
            suppressDeactivate = true;
            try {
                var dialog = new Microsoft.Win32.SaveFileDialog {
                    Filter = "PNG 图片|*.png",
                    FileName = "截图-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".png",
                    AddExtension = true
                };
                if (dialog.ShowDialog(this) == true) {
                    File.Copy(photo.File, dialog.FileName, true);
                    ShowToast("已保存到本地");
                }
            } catch (Exception ex) { error(ex); }
            finally { suppressDeactivate = false; }
        }

        void Copy(bool all) {
            if (document == null) return;
            if (all) SelectAll();
            string text;
            if (all || selected.Count == 0) text = String.IsNullOrEmpty(editedText) ? document.Text : editedText;
            else text = OcrSelection.Text(document, selected);
            if (String.IsNullOrEmpty(text)) { status.Text = "没有可复制的文字"; return; }
            try {
                Clipboard.SetText(text);
                ShowToast("已复制 " + text.Length + " 字");
            } catch (Exception ex) { error(ex); }
        }

        void ShowToast(string message) {
            toast.Child = UiTheme.CreateToastPill(message, true);
            toast.Visibility = Visibility.Visible;
            toast.Opacity = 1;
            if (toastTimer != null) toastTimer.Stop();
            toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.6) };
            toastTimer.Tick += delegate {
                toastTimer.Stop();
                toast.Visibility = Visibility.Collapsed;
            };
            toastTimer.Start();
        }

        // 透明无边框窗口直接通过边缘热区缩放，兼容任意 DPI。
        void AddResizeZones(Grid shell) {
            AddZone(shell, 6, Double.NaN, HorizontalAlignment.Left, VerticalAlignment.Stretch, Cursors.SizeWE, ResizeEdge.Left, 0);
            AddZone(shell, 6, Double.NaN, HorizontalAlignment.Right, VerticalAlignment.Stretch, Cursors.SizeWE, ResizeEdge.Right, 0);
            AddZone(shell, Double.NaN, 6, HorizontalAlignment.Stretch, VerticalAlignment.Top, Cursors.SizeNS, ResizeEdge.Top, 0);
            AddZone(shell, Double.NaN, 6, HorizontalAlignment.Stretch, VerticalAlignment.Bottom, Cursors.SizeNS, ResizeEdge.Bottom, 0);
            AddZone(shell, 12, 12, HorizontalAlignment.Left, VerticalAlignment.Top, Cursors.SizeNWSE, ResizeEdge.Left | ResizeEdge.Top, 1);
            AddZone(shell, 12, 12, HorizontalAlignment.Right, VerticalAlignment.Top, Cursors.SizeNESW, ResizeEdge.Right | ResizeEdge.Top, 1);
            AddZone(shell, 12, 12, HorizontalAlignment.Left, VerticalAlignment.Bottom, Cursors.SizeNESW, ResizeEdge.Left | ResizeEdge.Bottom, 1);
            AddZone(shell, 12, 12, HorizontalAlignment.Right, VerticalAlignment.Bottom, Cursors.SizeNWSE, ResizeEdge.Right | ResizeEdge.Bottom, 1);
        }

        void AddZone(Grid shell, double width, double height, HorizontalAlignment horizontal, VerticalAlignment vertical, Cursor cursor, ResizeEdge edge, int layer) {
            var zone = new Border { Background = Brushes.Transparent, HorizontalAlignment = horizontal, VerticalAlignment = vertical, Cursor = cursor };
            if (!Double.IsNaN(width)) zone.Width = width;
            if (!Double.IsNaN(height)) zone.Height = height;
            Panel.SetZIndex(zone, 30 + layer);
            zone.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e) { BeginResize(edge, sender, e); };
            zone.MouseMove += delegate(object sender, MouseEventArgs e) { ContinueResize(e); };
            zone.MouseLeftButtonUp += delegate(object sender, MouseButtonEventArgs e) { EndResize(sender, e); };
            shell.Children.Add(zone);
        }

        void BeginResize(ResizeEdge edge, object sender, MouseButtonEventArgs e) {
            if (WindowState == WindowState.Minimized) return;
            resizing = true; resizeEdge = edge; resizeStart = ScreenPoint(e);
            resizeLeft = Left; resizeTop = Top; resizeWidth = ActualWidth; resizeHeight = ActualHeight;
            ((UIElement)sender).CaptureMouse();
            e.Handled = true;
        }

        void ContinueResize(MouseEventArgs e) {
            if (!resizing) return;
            if (e.LeftButton != MouseButtonState.Pressed) { resizing = false; return; }
            Point current = ScreenPoint(e);
            double dx = current.X - resizeStart.X, dy = current.Y - resizeStart.Y;
            double left = resizeLeft, top = resizeTop, width = resizeWidth, height = resizeHeight;
            if ((resizeEdge & ResizeEdge.Left) != 0) {
                double candidate = resizeWidth - dx;
                if (candidate < MinWidth) { width = MinWidth; left = resizeLeft + resizeWidth - MinWidth; }
                else { width = candidate; left = resizeLeft + dx; }
            } else if ((resizeEdge & ResizeEdge.Right) != 0) {
                width = Math.Max(MinWidth, resizeWidth + dx);
            }
            if ((resizeEdge & ResizeEdge.Top) != 0) {
                double candidate = resizeHeight - dy;
                if (candidate < MinHeight) { height = MinHeight; top = resizeTop + resizeHeight - MinHeight; }
                else { height = candidate; top = resizeTop + dy; }
            } else if ((resizeEdge & ResizeEdge.Bottom) != 0) {
                height = Math.Max(MinHeight, resizeHeight + dy);
            }
            Left = left; Top = top; Width = width; Height = height;
            e.Handled = true;
        }

        void EndResize(object sender, MouseButtonEventArgs e) {
            if (!resizing) return;
            resizing = false;
            ((UIElement)sender).ReleaseMouseCapture();
            e.Handled = true;
        }

        Point ScreenPoint(MouseEventArgs e) {
            Point physical = PointToScreen(e.GetPosition(this));
            double factor = dpiScale > 0 ? dpiScale : 1;
            return new Point(physical.X / factor, physical.Y / factor);
        }

        [Flags] enum ResizeEdge { None = 0, Left = 1, Right = 2, Top = 4, Bottom = 8 }
    }
}
