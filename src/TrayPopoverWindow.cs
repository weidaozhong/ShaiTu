using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace ShaiTu {
    /// <summary>
    /// 托盘控制中心快照状态，解耦界面渲染与主程序状态。
    /// </summary>
    public sealed class TrayPopoverState {
        public int PhotoCount;
        public bool LineRevealed;
        public string HotkeyLabel;
        public bool SnipasteRunning;
        public string SnipasteHotkey;
        public bool SnipasteConnected;
        public string SnipasteFolder;
        public bool AutoHide;
        public bool EdgeEnabled;
        public bool SnipasteEnabled;
        public bool ClipboardEnabled;
        public bool StartupEnabled;
        public string WatchFolder;
        public UpdateStatusSnapshot Update;
    }

    /// <summary>
    /// 托盘控制中心动作回调集合。
    /// </summary>
    public sealed class TrayPopoverActions {
        public Func<TrayPopoverState> ReadState;
        public Action ToggleLine;
        public Action Capture;
        public Action CaptureAndRecognize;
        public Action Import;
        public Action<bool> SetAutoHide;
        public Action<bool> SetEdgeEnabled;
        public Action<bool> SetSnipasteEnabled;
        public Action<bool> SetClipboardEnabled;
        public Action<bool> SetStartupEnabled;
        public Action ConfigureHotkey;
        public Action ChooseSnipasteFolder;
        public Action ResetSnipasteAuto;
        public Action ChooseWatchFolder;
        public Action StopWatchFolder;
        public Action ResetHeight;
        public Action OpenCacheFolder;
        public Action ClearPhotos;
        public Action ShowGuide;
        public Action ShowAbout;
        public Action ExitApp;
        public Action CheckForUpdates;
        public Action StartOneClickUpdate;
        public Action CancelUpdate;
        public Action<string> OpenManualDownload;
    }

    /// <summary>
    /// 晴山日光风格托盘控制中心浮层：
    /// 主面板保持极简紧凑高度；点击「更多设置 ›」沿箭头方向在右侧平滑展开独立子窗口（贴边时主窗自动优雅左让，永不超屏）。
    /// </summary>
    public sealed class TrayPopoverWindow : Window {
        readonly TrayPopoverActions actions;
        readonly TranslateTransform enterSlide = new TranslateTransform();
        readonly bool testMode;
        bool closing;
        double leftBeforeShift = Double.NaN;

        FrameworkElement rootCard;
        TextBlock statusSummary;
        Border statusDot;
        Border advancedCardBorder;
        Border advancedRedDot;
        TextBlock advancedSubtitle;
        Button clearBtn;
        Button toggleLineCard;
        TextBlock toggleLineSub;
        TextBlock toggleLineBadge;
        TrayAdvancedWindow advancedWindow;

        public TrayAdvancedWindow AdvancedWindow { get { return advancedWindow; } }

        public TrayPopoverWindow(TrayPopoverActions callbacks, bool test = false) {
            actions = callbacks;
            testMode = test;
            Title = "晒图控制中心";
            Icon = AppIcons.WindowIcon;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            Topmost = true;
            Width = 362;
            SizeToContent = SizeToContent.Height;
            FontFamily = UiTheme.FontUi;
            UiTheme.ApplyCrispRendering(this);

            Build(actions.ReadState());

            PreviewKeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.Key == Key.Escape) {
                    if (advancedWindow != null) CloseAdvancedWindow(true);
                    else SafeClose();
                    e.Handled = true;
                }
            };
            Deactivated += delegate {
                if (!testMode && !closing) CheckOutsideDismiss();
            };
            Closed += delegate {
                CloseAdvancedWindow(false);
            };
        }

        public void ShowAtCursor(System.Drawing.Point cursorPos) {
            Show();
            UpdateLayout();
            PositionNear(cursorPos);
            Activate();
            if (!testMode) {
                Opacity = 0;
                enterSlide.Y = 10;
                BeginAnimation(OpacityProperty, UiTheme.AnimateHold(0, 1, 150, false));
                enterSlide.BeginAnimation(TranslateTransform.YProperty, UiTheme.AnimateHold(10, 0, 175, false));
            }
        }

        void PositionNear(System.Drawing.Point cursorPos) {
            var screen = Forms.Screen.FromPoint(cursorPos);
            var area = screen.WorkingArea;
            var source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
            double scaleX = source != null ? source.CompositionTarget.TransformToDevice.M11 : 1.0;
            double scaleY = source != null ? source.CompositionTarget.TransformToDevice.M22 : 1.0;

            double areaLeft = area.Left / scaleX;
            double areaTop = area.Top / scaleY;
            double areaRight = area.Right / scaleX;
            double areaBottom = area.Bottom / scaleY;

            double w = ActualWidth > 0 ? ActualWidth : Width;
            double h = ActualHeight > 0 ? ActualHeight : 580;
            double cx = cursorPos.X / scaleX;
            double cy = cursorPos.Y / scaleY;

            double left = cx - w + 48;
            if (left + w > areaRight + 6) left = areaRight - w + 6;
            if (left < areaLeft - 6) left = areaLeft - 6;

            double top = cy - h + 6;
            if (top < areaTop - 6) top = Math.Min(areaBottom - h + 6, cy + 8);
            if (top + h > areaBottom + 6) top = areaBottom - h + 6;
            if (top < areaTop - 6) top = areaTop - 6;

            Left = Math.Round(left);
            Top = Math.Round(top);
        }

        internal void CheckOutsideDismiss() {
            if (testMode || closing) return;
            // 延迟一帧确认父子双窗都失去焦点后再关闭，允许鼠标自由在父子窗间切换操作。
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(45) };
            timer.Tick += delegate {
                timer.Stop();
                if (closing || testMode) return;
                bool childActive = advancedWindow != null && advancedWindow.IsActive;
                if (!IsActive && !childActive) SafeClose();
            };
            timer.Start();
        }

        public void ToggleAdvancedWindow() {
            if (advancedWindow != null) CloseAdvancedWindow(true);
            else OpenAdvancedWindow();
        }

        public void OpenAdvancedWindow() {
            if (advancedWindow != null) {
                advancedWindow.Activate();
                return;
            }

            var sub = new TrayAdvancedWindow(this, actions, testMode);
            advancedWindow = sub;
            SetAdvancedActiveVisual(true);

            sub.Closed += delegate {
                if (advancedWindow == sub) {
                    advancedWindow = null;
                    SetAdvancedActiveVisual(false);
                    if (!closing && !Double.IsNaN(leftBeforeShift)) {
                        Left = leftBeforeShift;
                        leftBeforeShift = Double.NaN;
                    }
                }
            };

            sub.Show();
            sub.UpdateLayout();

            // 严格顺着右箭头方向在主面板右侧展开子窗口；贴近屏幕右边界时主面板优雅左让，避免超屏裁切。
            double gap = -16; // 扣除两个透明阴影外边距（各 14px），保留净视觉间距 12px
            double subW = sub.ActualWidth > 0 ? sub.ActualWidth : sub.Width;
            double subH = sub.ActualHeight > 0 ? sub.ActualHeight : 420;

            if (!testMode) {
                var handle = new WindowInteropHelper(this).Handle;
                var screen = handle != IntPtr.Zero ? Forms.Screen.FromHandle(handle) : Forms.Screen.PrimaryScreen;
                var area = screen.WorkingArea;
                var source = handle != IntPtr.Zero ? HwndSource.FromHwnd(handle) : null;
                double scaleX = source != null ? source.CompositionTarget.TransformToDevice.M11 : 1.0;
                double scaleY = source != null ? source.CompositionTarget.TransformToDevice.M22 : 1.0;
                double areaLeft = area.Left / scaleX;
                double areaTop = area.Top / scaleY;
                double areaRight = area.Right / scaleX;
                double areaBottom = area.Bottom / scaleY;

                double desiredSubLeft = Left + ActualWidth + gap;
                if (desiredSubLeft + subW > areaRight + 6) {
                    leftBeforeShift = Left;
                    double shift = (desiredSubLeft + subW) - (areaRight + 6);
                    Left = Math.Max(areaLeft - 6, Left - shift);
                    desiredSubLeft = Left + ActualWidth + gap;
                }
                double desiredSubTop = Top + ActualHeight - subH;
                if (desiredSubTop < areaTop - 6) desiredSubTop = areaTop - 6;
                if (desiredSubTop + subH > areaBottom + 6) desiredSubTop = areaBottom - subH + 6;

                sub.Left = Math.Round(desiredSubLeft);
                sub.Top = Math.Round(desiredSubTop);
                sub.PlayEnterAnimation();
                sub.Activate();
            } else {
                sub.Left = Math.Round(Left + ActualWidth + gap);
                sub.Top = Math.Round(Top + ActualHeight - subH);
            }
        }

        public void CloseAdvancedWindow(bool restoreFocus) {
            TrayAdvancedWindow sub = advancedWindow;
            if (sub == null) return;
            advancedWindow = null;
            SetAdvancedActiveVisual(false);
            try { sub.Close(); } catch { }
            if (!closing && !Double.IsNaN(leftBeforeShift)) {
                Left = leftBeforeShift;
                leftBeforeShift = Double.NaN;
            }
            if (restoreFocus && !closing && IsVisible) Activate();
        }

        void SetAdvancedActiveVisual(bool active) {
            if (advancedCardBorder == null) return;
            advancedCardBorder.Background = active ? UiTheme.TealSoftBg : UiTheme.SurfaceBg;
            advancedCardBorder.BorderBrush = active ? UiTheme.TealSoftBorder : UiTheme.Solid("#E3DDD2");
        }

        internal void SafeClose() {
            if (closing) return;
            closing = true;
            CloseAdvancedWindow(false);
            try { Close(); } catch { }
        }

        internal void RunAndClose(Action action) {
            SafeClose();
            if (action != null) {
                Dispatcher.BeginInvoke(action, DispatcherPriority.Background);
            }
        }

        public void NotifyUpdateChanged(UpdateStatusSnapshot update) {
            Dispatcher.BeginInvoke(new Action(delegate {
                if (closing) return;
                RefreshUpdateBadge(update);
                if (advancedWindow != null) advancedWindow.ApplyUpdateState(update);
            }));
        }

        void RefreshUpdateBadge(UpdateStatusSnapshot update) {
            bool hasNew = update != null && update.HasUpdate;
            if (advancedRedDot != null) advancedRedDot.Visibility = hasNew ? Visibility.Visible : Visibility.Collapsed;
            if (advancedSubtitle != null) {
                if (hasNew) {
                    advancedSubtitle.Text = update.Phase == UpdatePhase.Downloading
                        ? "正在下载 v" + update.LatestVersion + "…"
                        : "发现新版本 v" + update.LatestVersion;
                    advancedSubtitle.Foreground = UiTheme.DangerFg;
                } else {
                    var state = actions.ReadState();
                    advancedSubtitle.Text = (state.StartupEnabled ? "自启已开" : "自启关闭") + " · 更新与目录";
                    advancedSubtitle.Foreground = UiTheme.InkMuted;
                }
            }
        }

        internal void RefreshHeaderAndState() {
            var state = actions.ReadState();
            UpdateHeaderStatus(state);
            if (clearBtn != null) clearBtn.IsEnabled = state.PhotoCount > 0;
            if (toggleLineCard != null) {
                toggleLineCard.IsEnabled = state.PhotoCount > 0;
                toggleLineSub.Text = state.PhotoCount > 0 ? "随手查看或取用" : "当前无暂存截图";
                toggleLineBadge.Text = CompactKey(state.HotkeyLabel);
            }
            RefreshUpdateBadge(state.Update);
        }

        void UpdateHeaderStatus(TrayPopoverState state) {
            string photoPart = state.PhotoCount > 0 ? "已挂 " + state.PhotoCount + " 张" : "暂无截图";
            string capturePart = state.SnipasteEnabled
                ? (state.SnipasteConnected ? "Snipaste 已连接" : "等待 Snipaste")
                : "Windows 截图模式";
            statusSummary.Text = photoPart + " · " + capturePart;
            statusDot.Background = state.SnipasteConnected || state.PhotoCount > 0 ? UiTheme.SuccessFg : UiTheme.InkMuted;
        }

        void Build(TrayPopoverState state) {
            var stack = new StackPanel();
            rootCard = UiTheme.CreateWindowFrame(stack, 16, 14);
            rootCard.RenderTransform = enterSlide;
            Content = rootCard;

            // 1. 顶部品牌与实时状态头
            var header = new Grid { Margin = new Thickness(16, 15, 13, 13) };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var logo = new Image {
                Source = AppIcons.WindowIcon, Width = 36, Height = 36,
                Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 11, 0)
            };
            RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
            header.Children.Add(logo);

            var titleCol = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            titleCol.Children.Add(new TextBlock {
                Text = "晒图", FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = UiTheme.InkPrimary,
                VerticalAlignment = VerticalAlignment.Center
            });

            var statusRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            statusDot = new Border {
                Width = 6.5, Height = 6.5, CornerRadius = new CornerRadius(3.25),
                Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center
            };
            statusSummary = new TextBlock { FontSize = 11.5, Foreground = UiTheme.InkSecondary, VerticalAlignment = VerticalAlignment.Center };
            statusRow.Children.Add(statusDot);
            statusRow.Children.Add(statusSummary);
            titleCol.Children.Add(statusRow);
            UpdateHeaderStatus(state);

            Grid.SetColumn(titleCol, 1);
            header.Children.Add(titleCol);

            var headerActions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var folderBtn = UiTheme.CreateButton(UiTheme.Icon(UiTheme.IconFolder, 13.5, UiTheme.InkSecondary, 1.6), UiTheme.ButtonKind.IconGhost, delegate { RunAndClose(actions.OpenCacheFolder); }, "打开缓存文件夹", 8, new Thickness(6.5, 6, 6.5, 6));
            var hotkeyBtn = UiTheme.CreateButton(UiTheme.Icon(UiTheme.IconKeyboard, 13.5, UiTheme.InkSecondary, 1.6), UiTheme.ButtonKind.IconGhost, delegate { RunAndClose(actions.ConfigureHotkey); }, "设置展开 / 收起快捷键", 8, new Thickness(6.5, 6, 6.5, 6));
            var sep = new Border { Width = 1, Height = 14, Background = UiTheme.SubtleBorder, Margin = new Thickness(3, 0, 3, 0), VerticalAlignment = VerticalAlignment.Center };
            var closeBtn = UiTheme.CreateButton(UiTheme.Icon(UiTheme.IconClose, 12, UiTheme.InkSecondary, 1.75), UiTheme.ButtonKind.DangerGhost, delegate { SafeClose(); }, "关闭面板 (Esc)", 8, new Thickness(7, 6, 7, 6));
            headerActions.Children.Add(folderBtn);
            headerActions.Children.Add(hotkeyBtn);
            headerActions.Children.Add(sep);
            headerActions.Children.Add(closeBtn);
            Grid.SetColumn(headerActions, 2);
            header.Children.Add(headerActions);
            stack.Children.Add(header);

            // 2. 核心快捷动作 2x2 精工微卡网格
            var actionGrid = new Grid { Margin = new Thickness(14, 0, 14, 12) };
            actionGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            actionGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(9) });
            actionGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            actionGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            actionGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(9) });
            actionGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            string captureTitle = state.SnipasteRunning ? "Snipaste 截图" : "Windows 截图";
            string captureKey = CompactKey(state.SnipasteRunning ? state.SnipasteHotkey : "Win+Shift+S");
            var captureCard = ActionTile(UiTheme.IconCamera, captureTitle, "截完钉图自动上绳", captureKey, UiTheme.ButtonKind.Primary, delegate { RunAndClose(actions.Capture); });
            Grid.SetRow(captureCard, 0); Grid.SetColumn(captureCard, 0);
            actionGrid.Children.Add(captureCard);

            var ocrCard = ActionTile(UiTheme.IconText, "截图并取字", "识别后直接复制", "OCR", UiTheme.ButtonKind.AccentSoft, delegate { RunAndClose(actions.CaptureAndRecognize); });
            Grid.SetRow(ocrCard, 0); Grid.SetColumn(ocrCard, 2);
            actionGrid.Children.Add(ocrCard);

            toggleLineCard = ActionTile(UiTheme.IconLayers, state.LineRevealed ? "收起晾衣绳" : "展开晾衣绳",
                state.PhotoCount > 0 ? "随手查看或取用" : "当前无暂存截图",
                CompactKey(state.HotkeyLabel), UiTheme.ButtonKind.SurfaceCard, delegate { RunAndClose(actions.ToggleLine); }, out toggleLineSub, out toggleLineBadge);
            toggleLineCard.IsEnabled = state.PhotoCount > 0;
            Grid.SetRow(toggleLineCard, 2); Grid.SetColumn(toggleLineCard, 0);
            actionGrid.Children.Add(toggleLineCard);

            var importCard = ActionTile(UiTheme.IconImage, "添加图片", "从本地挂入相纸", "本地", UiTheme.ButtonKind.SurfaceCard, delegate { RunAndClose(actions.Import); });
            Grid.SetRow(importCard, 2); Grid.SetColumn(importCard, 2);
            actionGrid.Children.Add(importCard);

            stack.Children.Add(actionGrid);

            // 3. 常用开关分组面块（沉稳青黛 Toggle Switch）
            var switchSheet = new Border {
                Background = UiTheme.SurfaceBg,
                BorderBrush = UiTheme.Solid("#E3DDD2"),
                BorderThickness = new Thickness(1, 1, 1, 1.6),
                CornerRadius = new CornerRadius(12),
                Margin = new Thickness(14, 0, 14, 10),
                Padding = new Thickness(14, 4, 13, 4)
            };
            var switches = new StackPanel();
            switches.Children.Add(SwitchRow("自动隐藏", "鼠标离开挂绳区 0.6 秒收起", state.AutoHide, delegate(bool v) {
                if (actions.SetAutoHide != null) actions.SetAutoHide(v);
                RefreshHeaderAndState();
            }));
            switches.Children.Add(ThinDivider());
            switches.Children.Add(SwitchRow("右侧小把手唤出", "屏幕边缘悬停 0.3 秒即可展开", state.EdgeEnabled, delegate(bool v) {
                if (actions.SetEdgeEnabled != null) actions.SetEdgeEnabled(v);
                RefreshHeaderAndState();
            }));
            switches.Children.Add(ThinDivider());
            switches.Children.Add(SwitchRow("接收 Snipaste 钉图", "仅接收最终钉图，保留桌面贴图", state.SnipasteEnabled, delegate(bool v) {
                if (actions.SetSnipasteEnabled != null) actions.SetSnipasteEnabled(v);
                RefreshHeaderAndState();
            }));
            switches.Children.Add(ThinDivider());
            switches.Children.Add(SwitchRow("接收剪贴板图片", "自动挂入其他应用复制的图片", state.ClipboardEnabled, delegate(bool v) {
                if (actions.SetClipboardEnabled != null) actions.SetClipboardEnabled(v);
                RefreshHeaderAndState();
            }));
            switchSheet.Child = switches;
            stack.Children.Add(switchSheet);

            // 4. 「更多设置 ›」独立侧边子窗口触发行（点击后沿箭头指向在右侧展开子窗，不再拉长主面板）
            var advHeadContent = new Grid { Width = 276 };
            advHeadContent.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            advHeadContent.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            advHeadContent.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            advHeadContent.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var slidersHost = new Grid { Width = 16, Height = 16, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            slidersHost.Children.Add(UiTheme.Icon(UiTheme.IconSliders, 13, UiTheme.TealInk, 1.6));
            advancedRedDot = new Border {
                Width = 7, Height = 7, CornerRadius = new CornerRadius(3.5),
                Background = UiTheme.DangerFg,
                BorderBrush = UiTheme.SurfaceBg,
                BorderThickness = new Thickness(1.1),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, -1, -1, 0),
                Visibility = Visibility.Collapsed
            };
            slidersHost.Children.Add(advancedRedDot);
            advHeadContent.Children.Add(slidersHost);

            var advLabel = new TextBlock {
                Text = "更多设置", FontSize = 12.5, FontWeight = FontWeights.Medium, Foreground = UiTheme.InkPrimary,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(advLabel, 1);
            advHeadContent.Children.Add(advLabel);

            advancedSubtitle = new TextBlock {
                FontSize = 11, Foreground = UiTheme.InkMuted, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            };
            Grid.SetColumn(advancedSubtitle, 2);
            advHeadContent.Children.Add(advancedSubtitle);
            RefreshUpdateBadge(state.Update);

            var chevron = UiTheme.Icon(UiTheme.IconChevronRight, 11, UiTheme.InkMuted, 1.8);
            chevron.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            Grid.SetColumn(chevron, 3);
            advHeadContent.Children.Add(chevron);

            var advHeadBtn = UiTheme.CreateButton(advHeadContent, UiTheme.ButtonKind.Ghost, delegate { ToggleAdvancedWindow(); }, "在右侧打开更多设置与目录维护", 11, new Thickness(13, 9.5, 13, 9.5));
            advancedCardBorder = new Border {
                Background = UiTheme.SurfaceBg,
                BorderBrush = UiTheme.Solid("#E3DDD2"),
                BorderThickness = new Thickness(1, 1, 1, 1.6),
                CornerRadius = new CornerRadius(12),
                Margin = new Thickness(14, 0, 14, 12),
                Child = advHeadBtn
            };
            stack.Children.Add(advancedCardBorder);

            // 5. 底部清爽脚栏
            var footer = new Border {
                Background = UiTheme.BarBg,
                BorderBrush = UiTheme.SubtleBorder,
                BorderThickness = new Thickness(0, 1, 0, 0),
                CornerRadius = new CornerRadius(0, 0, 15, 15),
                Padding = new Thickness(10, 8, 10, 9)
            };
            var footGrid = new Grid();
            footGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var leftLinks = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var guideBtn = UiTheme.CreateButton("使用说明", UiTheme.ButtonKind.Ghost, delegate { RunAndClose(actions.ShowGuide); }, null, 7, new Thickness(8, 5, 8, 5));
            guideBtn.FontSize = 12;
            var aboutBtn = UiTheme.CreateButton("关于", UiTheme.ButtonKind.Ghost, delegate { RunAndClose(actions.ShowAbout); }, null, 7, new Thickness(8, 5, 8, 5));
            aboutBtn.FontSize = 12;
            leftLinks.Children.Add(guideBtn);
            leftLinks.Children.Add(aboutBtn);
            footGrid.Children.Add(leftLinks);

            var rightActions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            clearBtn = UiTheme.CreateButton("清空", UiTheme.ButtonKind.Ghost, delegate { RunAndClose(actions.ClearPhotos); }, "清空当前晾衣绳缓存图片", 7, new Thickness(8, 5, 8, 5));
            clearBtn.FontSize = 12;
            clearBtn.IsEnabled = state.PhotoCount > 0;

            var exitContent = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            exitContent.Children.Add(UiTheme.Icon(UiTheme.IconPower, 12, UiTheme.DangerFg, 1.7));
            exitContent.Children.Add(new TextBlock { Text = "清理并退出", Margin = new Thickness(5, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            var exitBtn = UiTheme.CreateButton(exitContent, UiTheme.ButtonKind.DangerGhost, delegate { RunAndClose(actions.ExitApp); }, "清理全部缓存并退出晒图", 7, new Thickness(9, 5, 9, 5));
            exitBtn.FontSize = 12;
            exitBtn.Margin = new Thickness(2, 0, 0, 0);

            rightActions.Children.Add(clearBtn);
            rightActions.Children.Add(exitBtn);
            Grid.SetColumn(rightActions, 1);
            footGrid.Children.Add(rightActions);
            footer.Child = footGrid;
            stack.Children.Add(footer);
        }

        static Button ActionTile(string iconData, string title, string subtitle, string badgeText, UiTheme.ButtonKind kind, Action onClick) {
            TextBlock u1, u2;
            return ActionTile(iconData, title, subtitle, badgeText, kind, onClick, out u1, out u2);
        }

        static Button ActionTile(string iconData, string title, string subtitle, string badgeText, UiTheme.ButtonKind kind, Action onClick, out TextBlock subtitleBlock, out TextBlock badgeBlock) {
            Brush iconFg, badgeBg, badgeFg, subFg, titleFg, iconBoxBg;
            if (kind == UiTheme.ButtonKind.Primary) {
                iconFg = UiTheme.PrimaryFg;
                iconBoxBg = UiTheme.Solid("#26FFFFFF");
                badgeBg = UiTheme.Solid("#22FFFFFF");
                badgeFg = UiTheme.Solid("#DFECE9");
                titleFg = UiTheme.PrimaryFg;
                subFg = UiTheme.Solid("#B9D2CE");
            } else if (kind == UiTheme.ButtonKind.AccentSoft) {
                iconFg = UiTheme.AccentWoodDark;
                iconBoxBg = UiTheme.Solid("#F5DFB6");
                badgeBg = UiTheme.Solid("#F3DFB8");
                badgeFg = UiTheme.AccentWoodDark;
                titleFg = UiTheme.Solid("#76460C");
                subFg = UiTheme.Solid("#A67432");
            } else {
                iconFg = UiTheme.TealInk;
                iconBoxBg = UiTheme.TealSoftBg;
                badgeBg = UiTheme.SubtleBg;
                badgeFg = UiTheme.InkMuted;
                titleFg = UiTheme.InkPrimary;
                subFg = UiTheme.InkMuted;
            }

            var inner = new StackPanel { Width = 124 };
            var topRow = new Grid();
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var iconBox = new Border {
                Width = 26, Height = 26, CornerRadius = new CornerRadius(7),
                Background = iconBoxBg,
                Child = UiTheme.Icon(iconData, 13.5, iconFg, 1.7)
            };
            topRow.Children.Add(iconBox);

            badgeBlock = new TextBlock {
                Text = badgeText ?? "",
                FontFamily = UiTheme.FontMono,
                FontSize = 9.5,
                FontWeight = FontWeights.Medium,
                Foreground = badgeFg,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            var badgePill = new Border {
                Background = badgeBg,
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(5.5, 2, 5.5, 2),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                MaxWidth = 96,
                Child = badgeBlock
            };
            Grid.SetColumn(badgePill, 1);
            topRow.Children.Add(badgePill);
            inner.Children.Add(topRow);

            inner.Children.Add(new TextBlock {
                Text = title, FontSize = 12.5, FontWeight = FontWeights.SemiBold,
                Foreground = titleFg, Margin = new Thickness(0, 9, 0, 0)
            });

            subtitleBlock = new TextBlock {
                Text = subtitle, FontSize = 10.5, Foreground = subFg,
                Margin = new Thickness(0, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis
            };
            inner.Children.Add(subtitleBlock);

            return UiTheme.CreateButton(inner, kind, onClick, null, 12, new Thickness(11, 10, 11, 10));
        }

        internal static Grid SwitchRow(string title, string subtitle, bool value, Action<bool> onChanged) {
            var row = new Grid { Margin = new Thickness(0, 8.5, 0, 8.5) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var textCol = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
            textCol.Children.Add(new TextBlock { Text = title, FontSize = 12.5, FontWeight = FontWeights.Medium, Foreground = UiTheme.InkPrimary });
            textCol.Children.Add(new TextBlock { Text = subtitle, FontSize = 11, Foreground = UiTheme.InkMuted, Margin = new Thickness(0, 2, 0, 0) });
            row.Children.Add(textCol);

            var toggle = UiTheme.CreateToggleSwitch(value, onChanged);
            Grid.SetColumn(toggle, 1);
            row.Children.Add(toggle);
            return row;
        }

        internal static Grid UtilityDualRow(string title, string value, string primaryLabel, Action onPrimary, string secondaryLabel, Action onSecondary) {
            var row = new Grid { Margin = new Thickness(0, 8.5, 0, 8.5) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var textCol = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            textCol.Children.Add(new TextBlock { Text = title, FontSize = 12.5, FontWeight = FontWeights.Medium, Foreground = UiTheme.InkPrimary });
            textCol.Children.Add(new TextBlock { Text = value, FontSize = 11, Foreground = UiTheme.InkMuted, Margin = new Thickness(0, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
            row.Children.Add(textCol);

            var btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (!String.IsNullOrEmpty(secondaryLabel)) {
                var sec = UiTheme.CreateButton(secondaryLabel, UiTheme.ButtonKind.Ghost, onSecondary, null, 6, new Thickness(7, 4.5, 7, 4.5));
                sec.FontSize = 11.5;
                sec.Margin = new Thickness(0, 0, 4, 0);
                btns.Children.Add(sec);
            }
            var pri = UiTheme.CreateButton(primaryLabel, UiTheme.ButtonKind.Secondary, onPrimary, null, 6, new Thickness(10, 4.5, 10, 4.5));
            pri.FontSize = 11.5;
            btns.Children.Add(pri);

            Grid.SetColumn(btns, 1);
            row.Children.Add(btns);
            return row;
        }

        internal static Border ThinDivider() {
            return new Border { Height = 1, Background = UiTheme.SubtleBorder };
        }

        internal static string CompactKey(string label) {
            return String.IsNullOrWhiteSpace(label) ? "" : label.Replace(" + ", "+");
        }

        internal static string FolderLabel(string path) {
            if (String.IsNullOrWhiteSpace(path)) return "";
            string trimmed = path.TrimEnd('\\', '/');
            string name = Path.GetFileName(trimmed);
            return String.IsNullOrEmpty(name) ? trimmed : name;
        }
    }

    /// <summary>
    /// 托盘控制中心的独立右侧系统子窗口「更多设置」：
    /// 内置内外多线路签名一键更新卡片（含静默红点、实时进度条、静默安装重启与断网手动下载回退），以及启动与目录管理。
    /// </summary>
    public sealed class TrayAdvancedWindow : Window {
        readonly TrayPopoverWindow parent;
        readonly TrayPopoverActions actions;
        readonly TranslateTransform slideIn = new TranslateTransform();
        readonly bool testMode;

        Border updateCard;
        Border updateDot;
        TextBlock updateTitle;
        TextBlock updatePercent;
        TextBlock updateDesc;
        Grid progressTrack;
        Border progressFill;
        StackPanel updateActionsRow;

        public TrayAdvancedWindow(TrayPopoverWindow ownerPanel, TrayPopoverActions callbacks, bool test) {
            parent = ownerPanel;
            actions = callbacks;
            testMode = test;
            Title = "晒图 · 系统与更新";
            Icon = AppIcons.WindowIcon;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            Topmost = true;
            Width = 326;
            SizeToContent = SizeToContent.Height;
            FontFamily = UiTheme.FontUi;
            UiTheme.ApplyCrispRendering(this);

            Build(actions.ReadState());

            PreviewKeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.Key == Key.Escape) {
                    parent.CloseAdvancedWindow(true);
                    e.Handled = true;
                }
            };
            Deactivated += delegate {
                if (!testMode) parent.CheckOutsideDismiss();
            };
        }

        public void PlayEnterAnimation() {
            if (testMode) return;
            Opacity = 0;
            slideIn.X = -10;
            BeginAnimation(OpacityProperty, UiTheme.AnimateHold(0, 1, 145, false));
            slideIn.BeginAnimation(TranslateTransform.XProperty, UiTheme.AnimateHold(-10, 0, 170, false));
        }

        void Build(TrayPopoverState state) {
            var stack = new StackPanel();
            var frame = UiTheme.CreateWindowFrame(stack, 16, 14);
            frame.RenderTransform = slideIn;
            Content = frame;

            // 顶栏
            var header = new Grid { Margin = new Thickness(16, 14, 12, 10) };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var iconBadge = new Border {
                Width = 26, Height = 26, CornerRadius = new CornerRadius(7),
                Background = UiTheme.TealSoftBg, Margin = new Thickness(0, 0, 9, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = UiTheme.Icon(UiTheme.IconSliders, 13, UiTheme.TealInk, 1.65)
            };
            header.Children.Add(iconBadge);

            var titleCol = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            titleCol.Children.Add(new TextBlock { Text = "系统与更多设置", FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = UiTheme.InkPrimary });
            titleCol.Children.Add(new TextBlock { Text = "版本更新、开机启动与目录维护", FontSize = 11, Foreground = UiTheme.InkMuted, Margin = new Thickness(0, 1.5, 0, 0) });
            Grid.SetColumn(titleCol, 1);
            header.Children.Add(titleCol);

            var closeBtn = UiTheme.CreateButton(UiTheme.Icon(UiTheme.IconClose, 11.5, UiTheme.InkSecondary, 1.7), UiTheme.ButtonKind.IconGhost, delegate { parent.CloseAdvancedWindow(true); }, "收起更多设置 (Esc)", 7, new Thickness(6, 5, 6, 5));
            Grid.SetColumn(closeBtn, 2);
            header.Children.Add(closeBtn);
            stack.Children.Add(header);

            // 分组零：内外多线路签名一键更新卡片
            stack.Children.Add(BuildUpdateCard(state.Update));

            // 分组一：启动与快捷键
            var group1 = new Border {
                Background = UiTheme.SurfaceBg,
                BorderBrush = UiTheme.Solid("#E3DDD2"),
                BorderThickness = new Thickness(1, 1, 1, 1.6),
                CornerRadius = new CornerRadius(12),
                Margin = new Thickness(14, 0, 14, 10),
                Padding = new Thickness(13, 3, 12, 3)
            };
            var g1Stack = new StackPanel();
            g1Stack.Children.Add(TrayPopoverWindow.SwitchRow("开机启动", "登录 Windows 后延迟 15 秒运行", state.StartupEnabled, delegate(bool v) {
                if (actions.SetStartupEnabled != null) actions.SetStartupEnabled(v);
                parent.RefreshHeaderAndState();
            }));
            g1Stack.Children.Add(TrayPopoverWindow.ThinDivider());
            g1Stack.Children.Add(TrayPopoverWindow.UtilityDualRow("展开快捷键", state.HotkeyLabel, "修改", delegate { parent.RunAndClose(actions.ConfigureHotkey); }, null, null));
            group1.Child = g1Stack;
            stack.Children.Add(group1);

            // 分组二：目录连接
            var group2 = new Border {
                Background = UiTheme.SurfaceBg,
                BorderBrush = UiTheme.Solid("#E3DDD2"),
                BorderThickness = new Thickness(1, 1, 1, 1.6),
                CornerRadius = new CornerRadius(12),
                Margin = new Thickness(14, 0, 14, 12),
                Padding = new Thickness(13, 3, 12, 3)
            };
            var g2Stack = new StackPanel();
            string snipText = String.IsNullOrWhiteSpace(state.SnipasteFolder) ? "自动检测" : TrayPopoverWindow.FolderLabel(state.SnipasteFolder);
            g2Stack.Children.Add(TrayPopoverWindow.UtilityDualRow("Snipaste 目录", snipText, "选择…", delegate { parent.RunAndClose(actions.ChooseSnipasteFolder); },
                String.IsNullOrWhiteSpace(state.SnipasteFolder) ? null : "自动", delegate { parent.RunAndClose(actions.ResetSnipasteAuto); }));
            g2Stack.Children.Add(TrayPopoverWindow.ThinDivider());

            string watchText = String.IsNullOrWhiteSpace(state.WatchFolder) ? "未启用" : TrayPopoverWindow.FolderLabel(state.WatchFolder);
            g2Stack.Children.Add(TrayPopoverWindow.UtilityDualRow("监听文件夹", watchText, "选择…", delegate { parent.RunAndClose(actions.ChooseWatchFolder); },
                String.IsNullOrWhiteSpace(state.WatchFolder) ? null : "停止", delegate { parent.RunAndClose(actions.StopWatchFolder); }));
            group2.Child = g2Stack;
            stack.Children.Add(group2);

            // 底部维护快捷栏
            var foot = new Border {
                Background = UiTheme.BarBg,
                BorderBrush = UiTheme.SubtleBorder,
                BorderThickness = new Thickness(0, 1, 0, 0),
                CornerRadius = new CornerRadius(0, 0, 15, 15),
                Padding = new Thickness(14, 10, 14, 11)
            };
            var maintGrid = new Grid();
            maintGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            maintGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            maintGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var resetHeightBtn = UiTheme.CreateButton("重置绳高", UiTheme.ButtonKind.Secondary, delegate { parent.RunAndClose(actions.ResetHeight); }, "将晾衣绳恢复到屏幕顶部默认高度", 8, new Thickness(10, 6, 10, 6));
            resetHeightBtn.FontSize = 11.5;
            resetHeightBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
            Grid.SetColumn(resetHeightBtn, 0);
            maintGrid.Children.Add(resetHeightBtn);

            var cacheBtn = UiTheme.CreateButton("缓存目录", UiTheme.ButtonKind.Secondary, delegate { parent.RunAndClose(actions.OpenCacheFolder); }, "在资源管理器中查看临时缓存", 8, new Thickness(10, 6, 10, 6));
            cacheBtn.FontSize = 11.5;
            cacheBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
            Grid.SetColumn(cacheBtn, 2);
            maintGrid.Children.Add(cacheBtn);

            foot.Child = maintGrid;
            stack.Children.Add(foot);
        }

        Border BuildUpdateCard(UpdateStatusSnapshot initial) {
            var cardStack = new StackPanel();

            var topRow = new Grid();
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var titleRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            updateDot = new Border {
                Width = 7, Height = 7, CornerRadius = new CornerRadius(3.5),
                Background = UiTheme.SuccessFg, Margin = new Thickness(0, 0, 7, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            updateTitle = new TextBlock {
                FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = UiTheme.InkPrimary,
                VerticalAlignment = VerticalAlignment.Center
            };
            titleRow.Children.Add(updateDot);
            titleRow.Children.Add(updateTitle);
            topRow.Children.Add(titleRow);

            updatePercent = new TextBlock {
                FontFamily = UiTheme.FontMono, FontSize = 11, FontWeight = FontWeights.SemiBold,
                Foreground = UiTheme.TealInk, VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed
            };
            Grid.SetColumn(updatePercent, 1);
            topRow.Children.Add(updatePercent);
            cardStack.Children.Add(topRow);

            updateDesc = new TextBlock {
                FontSize = 11, LineHeight = 16.5, Foreground = UiTheme.InkSecondary,
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0)
            };
            cardStack.Children.Add(updateDesc);

            // 实时下载与校验进度条
            progressTrack = new Grid {
                Height = 6, Margin = new Thickness(0, 8, 0, 2),
                Visibility = Visibility.Collapsed
            };
            progressTrack.Children.Add(new Border {
                Background = UiTheme.Solid("#E6E0D5"),
                CornerRadius = new CornerRadius(3)
            });
            progressFill = new Border {
                Background = UiTheme.PrimaryBg,
                CornerRadius = new CornerRadius(3),
                HorizontalAlignment = HorizontalAlignment.Left,
                Width = 0
            };
            progressTrack.Children.Add(progressFill);
            cardStack.Children.Add(progressTrack);

            updateActionsRow = new StackPanel {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 9, 0, 0)
            };
            cardStack.Children.Add(updateActionsRow);

            updateCard = new Border {
                Background = UiTheme.SurfaceBg,
                BorderBrush = UiTheme.Solid("#E3DDD2"),
                BorderThickness = new Thickness(1, 1, 1, 1.6),
                CornerRadius = new CornerRadius(12),
                Margin = new Thickness(14, 0, 14, 10),
                Padding = new Thickness(13, 11, 13, 11),
                Child = cardStack
            };

            ApplyUpdateState(initial);
            return updateCard;
        }

        public void ApplyUpdateState(UpdateStatusSnapshot s) {
            if (updateCard == null) return;
            if (s == null) {
                s = new UpdateStatusSnapshot {
                    Phase = UpdatePhase.Idle,
                    CurrentVersion = "1.0.0",
                    LatestVersion = "1.0.0",
                    ManualDownloadUrl = UpdateManager.ReleasesPageUrl
                };
            }

            updateActionsRow.Children.Clear();
            updatePercent.Visibility = Visibility.Collapsed;
            progressTrack.Visibility = Visibility.Collapsed;
            string manualUrl = String.IsNullOrWhiteSpace(s.ManualDownloadUrl) ? UpdateManager.ReleasesPageUrl : s.ManualDownloadUrl;

            if (s.Phase == UpdatePhase.Available) {
                updateCard.Background = UiTheme.AccentWoodSoft;
                updateCard.BorderBrush = UiTheme.AccentWoodBorder;
                updateDot.Background = UiTheme.DangerFg;
                updateTitle.Text = "发现新版本 v" + s.LatestVersion;
                string verifyTag = s.SignatureVerified ? "已验签 · " : "SHA-256 校验 · ";
                string route = String.IsNullOrWhiteSpace(s.RouteLabel) ? "多线路就绪" : s.RouteLabel;
                updateDesc.Text = (!String.IsNullOrWhiteSpace(s.ReleaseNotes) ? s.ReleaseNotes + "\n" : "") + verifyTag + route;

                var installBtn = UiTheme.CreateButton("一键更新并重启", UiTheme.ButtonKind.Primary, delegate {
                    if (actions.StartOneClickUpdate != null) actions.StartOneClickUpdate();
                }, "通过多线路静默下载、校验并自动重启更新", 8, new Thickness(12, 5.5, 12, 5.5));
                installBtn.FontSize = 11.5;
                updateActionsRow.Children.Add(installBtn);

                var manualBtn = UiTheme.CreateButton("手动下载", UiTheme.ButtonKind.Ghost, delegate {
                    if (actions.OpenManualDownload != null) actions.OpenManualDownload(manualUrl);
                }, "在浏览器中打开 Release 页面手动下载", 8, new Thickness(9, 5.5, 9, 5.5));
                manualBtn.FontSize = 11.5;
                manualBtn.Margin = new Thickness(6, 0, 0, 0);
                updateActionsRow.Children.Add(manualBtn);
            } else if (s.Phase == UpdatePhase.Downloading || s.Phase == UpdatePhase.Verifying || s.Phase == UpdatePhase.Installing) {
                updateCard.Background = UiTheme.TealSoftBg;
                updateCard.BorderBrush = UiTheme.TealSoftBorder;
                updateDot.Background = UiTheme.TealInk;
                updateTitle.Text = s.Phase == UpdatePhase.Downloading
                    ? "正在下载 v" + s.LatestVersion
                    : (s.Phase == UpdatePhase.Verifying ? "正在校验签名与哈希" : "准备静默重启…");
                updateDesc.Text = String.IsNullOrWhiteSpace(s.Message) ? "正在连接多线路加速节点…" : s.Message;

                int pct = (int)Math.Round(Math.Max(0, Math.Min(1, s.Progress)) * 100);
                updatePercent.Text = pct + "%";
                updatePercent.Visibility = Visibility.Visible;
                progressTrack.Visibility = Visibility.Visible;
                progressFill.Width = Math.Round(240.0 * Math.Max(0.04, Math.Min(1.0, s.Progress)));

                if (s.Phase == UpdatePhase.Downloading) {
                    var cancelBtn = UiTheme.CreateButton("取消下载", UiTheme.ButtonKind.Secondary, delegate {
                        if (actions.CancelUpdate != null) actions.CancelUpdate();
                    }, null, 7, new Thickness(10, 4.5, 10, 4.5));
                    cancelBtn.FontSize = 11.5;
                    updateActionsRow.Children.Add(cancelBtn);
                } else {
                    updateActionsRow.Children.Add(new TextBlock {
                        Text = "校验通过后将保留当前截图并自动重启",
                        FontSize = 11, Foreground = UiTheme.TealInk
                    });
                }
            } else if (s.Phase == UpdatePhase.Error) {
                updateCard.Background = UiTheme.DangerBg;
                updateCard.BorderBrush = UiTheme.DangerBorder;
                updateDot.Background = UiTheme.DangerFg;
                updateTitle.Text = "检查或更新未完成";
                updateDesc.Text = String.IsNullOrWhiteSpace(s.Message) ? "网络连接异常，请切换网络或使用手动下载" : s.Message;

                var manualBtn = UiTheme.CreateButton("手动下载", UiTheme.ButtonKind.Primary, delegate {
                    if (actions.OpenManualDownload != null) actions.OpenManualDownload(manualUrl);
                }, "在浏览器中打开官方发布页手动下载便携包", 8, new Thickness(12, 5.5, 12, 5.5));
                manualBtn.FontSize = 11.5;
                updateActionsRow.Children.Add(manualBtn);

                var retryBtn = UiTheme.CreateButton("重试检查", UiTheme.ButtonKind.Secondary, delegate {
                    if (actions.CheckForUpdates != null) actions.CheckForUpdates();
                }, "重新探测内外更新线路", 8, new Thickness(10, 5.5, 10, 5.5));
                retryBtn.FontSize = 11.5;
                retryBtn.Margin = new Thickness(7, 0, 0, 0);
                updateActionsRow.Children.Add(retryBtn);
            } else if (s.Phase == UpdatePhase.Checking) {
                updateCard.Background = UiTheme.SurfaceBg;
                updateCard.BorderBrush = UiTheme.Solid("#E3DDD2");
                updateDot.Background = UiTheme.AccentWood;
                updateTitle.Text = "正在检查更新…";
                updateDesc.Text = "优先探测国内加速线路，失败自动切回 GitHub 官方源";

                var checkingBtn = UiTheme.CreateButton("探测线路中…", UiTheme.ButtonKind.Secondary, null, null, 7, new Thickness(10, 4.5, 10, 4.5));
                checkingBtn.FontSize = 11.5;
                checkingBtn.IsEnabled = false;
                updateActionsRow.Children.Add(checkingBtn);
            } else {
                updateCard.Background = UiTheme.SurfaceBg;
                updateCard.BorderBrush = UiTheme.Solid("#E3DDD2");
                updateDot.Background = UiTheme.SuccessFg;
                updateTitle.Text = s.Phase == UpdatePhase.UpToDate ? "已是最新版本 v" + s.CurrentVersion : "软件更新 · v" + s.CurrentVersion;
                updateDesc.Text = s.Phase == UpdatePhase.UpToDate && !String.IsNullOrWhiteSpace(s.RouteLabel)
                    ? "已通过 " + s.RouteLabel + " 核对，支持签名与 SHA-256 校验"
                    : "内外多线路自动择优，支持校验后静默更新重启";

                var checkBtn = UiTheme.CreateButton("检查更新", UiTheme.ButtonKind.Secondary, delegate {
                    if (actions.CheckForUpdates != null) actions.CheckForUpdates();
                }, "立即探测内外线路检查新版本", 7, new Thickness(11, 5, 11, 5));
                checkBtn.FontSize = 11.5;
                updateActionsRow.Children.Add(checkBtn);

                var manualBtn = UiTheme.CreateButton("手动下载", UiTheme.ButtonKind.Ghost, delegate {
                    if (actions.OpenManualDownload != null) actions.OpenManualDownload(manualUrl);
                }, "打开 GitHub Releases 发布页", 7, new Thickness(9, 5, 9, 5));
                manualBtn.FontSize = 11.5;
                manualBtn.Margin = new Thickness(6, 0, 0, 0);
                updateActionsRow.Children.Add(manualBtn);
            }
        }
    }
}
