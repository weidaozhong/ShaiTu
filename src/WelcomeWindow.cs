using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ShaiTu {
    /// <summary>
    /// 首次启动引导与托盘使用说明统一窗口：横向完整呈现品牌图标，精炼三步说明与清晰操作层级。
    /// </summary>
    public sealed class WelcomeWindow : Window {
        public WelcomeWindow(Action capture, Action import, bool guideMode = false) {
            Title = guideMode ? "晒图 · 使用说明" : "晒图 · 开始使用";
            Icon = AppIcons.WindowIcon;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = true;
            ResizeMode = ResizeMode.NoResize;
            Width = 568;
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            FontFamily = UiTheme.FontUi;
            UiTheme.ApplyCrispRendering(this);

            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var root = UiTheme.CreateWindowFrame(grid, 18, 18);
            Content = root;

            // 顶栏（支持整栏拖拽移动，横向标志容器保证宽幅原版图标 1:1 清晰可辨）
            var header = new Grid { Margin = new Thickness(24, 20, 16, 14), Background = Brushes.Transparent };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var brandImage = new Image {
                Source = AppIcons.WindowIcon,
                Width = 44, Height = 44,
                Stretch = Stretch.Uniform,
                Margin = new Thickness(0, 0, 14, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            RenderOptions.SetBitmapScalingMode(brandImage, BitmapScalingMode.HighQuality);
            header.Children.Add(brandImage);

            var heading = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            heading.Children.Add(new TextBlock {
                Text = guideMode ? "晒图使用说明" : "晒图已就绪",
                FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = UiTheme.InkPrimary
            });
            heading.Children.Add(new TextBlock {
                Text = "桌面截图晾衣绳 · 本机离线取字，免配置即用",
                FontSize = 12, Foreground = UiTheme.InkMuted, Margin = new Thickness(0, 3, 0, 0)
            });
            Grid.SetColumn(heading, 1);
            header.Children.Add(heading);

            var close = UiTheme.CreateButton(UiTheme.Icon(UiTheme.IconClose, 13, UiTheme.InkSecondary, 1.7), UiTheme.ButtonKind.DangerGhost, delegate { Close(); }, "关闭 (Esc)", 8, new Thickness(8, 7, 8, 7));
            close.VerticalAlignment = VerticalAlignment.Top;
            Grid.SetColumn(close, 2);
            header.Children.Add(close);

            header.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e) {
                DependencyObject origin = e.OriginalSource as DependencyObject;
                while (origin != null && origin != header) {
                    if (origin is Button) return;
                    origin = VisualTreeHelper.GetParent(origin);
                }
                if (e.ButtonState == MouseButtonState.Pressed) { try { DragMove(); } catch { } }
            };
            Grid.SetRow(header, 0);
            grid.Children.Add(header);

            // 主体：一块温润相纸分组面板，内部用极淡分隔线承接 3 条核心操作，告别四层厚重白卡堆叠
            var body = new StackPanel { Margin = new Thickness(24, 0, 24, 16) };
            var guideSheet = new Border {
                Background = UiTheme.SurfaceBg,
                BorderBrush = UiTheme.SubtleBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(13),
                Padding = new Thickness(16, 4, 16, 4)
            };
            var sheetRows = new StackPanel();
            sheetRows.Children.Add(GuideRow(UiTheme.IconCamera, "截图自动挂上晾衣绳",
                "点下方「立即截图」体验；平时 Snipaste 钉图自动上绳，未运行 Snipaste 时走系统截图。", false));
            sheetRows.Children.Add(RowDivider());
            sheetRows.Children.Add(GuideRow(UiTheme.IconText, "左键复制，右键取字，拖出另存",
                "单击复制；右键进取字工作台框选校对；拖出挂绳松手可另存（拖拽中按 Esc 或右键取消），悬停 × 清理。", false));
            sheetRows.Children.Add(RowDivider());
            sheetRows.Children.Add(GuideRow(UiTheme.IconPin, "随手唤出，离开自动收起",
                "按全局快捷键，或鼠标停在屏幕顶部与右侧把手 0.3 秒即可展开。", true));
            guideSheet.Child = sheetRows;
            body.Children.Add(guideSheet);

            // 简洁安静的隐私与启动附注行
            var footNote = new TextBlock {
                Text = "本机 Windows 组件离线取字，不上传图片 · 默认开机启动，随时可在托盘关闭。",
                FontSize = 11.5, Foreground = UiTheme.InkMuted,
                Margin = new Thickness(4, 11, 4, 0),
                TextWrapping = TextWrapping.Wrap
            };
            body.Children.Add(footNote);

            Grid.SetRow(body, 1);
            grid.Children.Add(body);

            // 底部动作栏（清晰去重，状态与主次动作泾渭分明）
            var footerBar = new Border {
                Background = UiTheme.BarBg,
                BorderBrush = UiTheme.SubtleBorder,
                BorderThickness = new Thickness(0, 1, 0, 0),
                CornerRadius = new CornerRadius(0, 0, 18, 18),
                Padding = new Thickness(24, 13, 24, 14)
            };
            var footer = new Grid();
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            footer.Children.Add(new TextBlock {
                Text = guideMode ? "随时可在托盘菜单再次查看" : "稍后可在任务栏托盘找到晒图",
                FontSize = 11.5, Foreground = UiTheme.InkMuted, VerticalAlignment = VerticalAlignment.Center
            });

            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var dismissBtn = UiTheme.CreateButton(guideMode ? "知道了" : "暂不截图", guideMode ? UiTheme.ButtonKind.Primary : UiTheme.ButtonKind.Ghost, delegate { Close(); }, null, 9, new Thickness(12, 7, 12, 7));
            actions.Children.Add(dismissBtn);

            var importBtn = UiTheme.CreateButton("添加图片…", UiTheme.ButtonKind.Secondary, delegate { Close(); if (import != null) import(); }, "从本地选择图片挂上晾衣绳", 9, new Thickness(13, 7, 13, 7));
            importBtn.Margin = new Thickness(8, 0, 0, 0);
            actions.Children.Add(importBtn);

            var captureContent = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            captureContent.Children.Add(UiTheme.Icon(UiTheme.IconCamera, 13, guideMode ? UiTheme.InkPrimary : UiTheme.PrimaryFg, 1.65));
            captureContent.Children.Add(new TextBlock { Text = "立即截图", Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            var captureBtn = UiTheme.CreateButton(captureContent, guideMode ? UiTheme.ButtonKind.Secondary : UiTheme.ButtonKind.Primary, delegate { Close(); if (capture != null) capture(); }, "立即开始一次截图", 9, new Thickness(14, 7, 15, 7));
            captureBtn.Margin = new Thickness(8, 0, 0, 0);
            actions.Children.Add(captureBtn);

            Grid.SetColumn(actions, 1);
            footer.Children.Add(actions);
            footerBar.Child = footer;
            Grid.SetRow(footerBar, 2);
            grid.Children.Add(footerBar);

            PreviewKeyDown += delegate(object sender, KeyEventArgs e) { if (e.Key == Key.Escape) { Close(); e.Handled = true; } };
        }

        static Border RowDivider() {
            return new Border { Height = 1, Background = UiTheme.SubtleBorder, Margin = new Thickness(42, 0, 0, 0) };
        }

        static Grid GuideRow(string iconData, string heading, string detail, bool showKeys) {
            var row = new Grid { Margin = new Thickness(0, 12, 0, 12) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var badge = new Border {
                Width = 30, Height = 30, CornerRadius = new CornerRadius(9),
                Background = UiTheme.AccentWoodSoft,
                BorderBrush = UiTheme.AccentWoodBorder,
                BorderThickness = new Thickness(1),
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 1, 12, 0),
                Child = UiTheme.Icon(iconData, 14, UiTheme.AccentWoodDark, 1.7)
            };
            row.Children.Add(badge);

            var textCol = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            textCol.Children.Add(new TextBlock {
                Text = heading, FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = UiTheme.InkPrimary
            });
            textCol.Children.Add(new TextBlock {
                Text = detail, FontSize = 12, LineHeight = 18.5, Foreground = UiTheme.InkSecondary,
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0)
            });
            Grid.SetColumn(textCol, 1);
            row.Children.Add(textCol);

            if (showKeys) {
                var keys = new StackPanel {
                    Orientation = Orientation.Horizontal,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(12, 0, 0, 0)
                };
                keys.Children.Add(UiTheme.CreateKeycap("Ctrl"));
                keys.Children.Add(new TextBlock { Text = "+", FontSize = 10.5, Foreground = UiTheme.InkMuted, Margin = new Thickness(3, 0, 3, 0), VerticalAlignment = VerticalAlignment.Center });
                keys.Children.Add(UiTheme.CreateKeycap("Alt"));
                keys.Children.Add(new TextBlock { Text = "+", FontSize = 10.5, Foreground = UiTheme.InkMuted, Margin = new Thickness(3, 0, 3, 0), VerticalAlignment = VerticalAlignment.Center });
                keys.Children.Add(UiTheme.CreateKeycap("T"));
                Grid.SetColumn(keys, 2);
                row.Children.Add(keys);
            }
            return row;
        }
    }
}
