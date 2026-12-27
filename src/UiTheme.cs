using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace ShaiTu {
    /// <summary>
    /// 晒图统一视觉主题与共享控件工厂（「晴山日光 · Warm Tactile Studio」）
    /// 结合温润青黛结构主色与日光暖木点缀色，配微光学渐变表面与像素级清晰渲染管线。
    /// </summary>
    internal static class UiTheme {
        public static readonly FontFamily FontUi = new FontFamily("Segoe UI, Microsoft YaHei UI");
        public static readonly FontFamily FontMono = new FontFamily("Consolas, Segoe UI, Microsoft YaHei UI");

        // 表面层次（日光暖白通透纸面）
        public static readonly SolidColorBrush WindowBg = Solid("#FAF8F4");
        public static readonly SolidColorBrush SurfaceBg = Solid("#FFFFFF");
        public static readonly SolidColorBrush BarBg = Solid("#FCFBF8");
        public static readonly SolidColorBrush SubtleBg = Solid("#F2EFE9");
        public static readonly SolidColorBrush SubtleHoverBg = Solid("#EAE4DA");
        public static readonly SolidColorBrush SubtlePressBg = Solid("#DFD8CC");
        public static readonly SolidColorBrush CanvasStageBg = Solid("#EFECE6");

        // 边框与内高光
        public static readonly SolidColorBrush WindowBorder = Solid("#DCD5C9");
        public static readonly SolidColorBrush SubtleBorder = Solid("#E9E3D8");
        public static readonly SolidColorBrush ControlBorder = Solid("#D5CDC0");
        public static readonly SolidColorBrush InnerHighlight = Solid("#CCFFFFFF");

        // 文字层级（温润暖炭，对比度全过 AA/AAA）
        public static readonly SolidColorBrush InkPrimary = Solid("#1E2422");
        public static readonly SolidColorBrush InkSecondary = Solid("#555D5A");
        public static readonly SolidColorBrush InkMuted = Solid("#838985");
        public static readonly SolidColorBrush InkDisabled = Solid("#B3B6B3");

        // 主结构强调色：温润青黛墨绿（源自图标近山，稳重清透、彻底替代沉重黑块）
        public static readonly Brush PrimaryBg = VerticalGradient("#336861", "#26514B");
        public static readonly Brush PrimaryHoverBg = VerticalGradient("#3A756D", "#2C5D56");
        public static readonly Brush PrimaryPressBg = VerticalGradient("#224943", "#1C3D38");
        public static readonly SolidColorBrush PrimaryBorder = Solid("#224943");
        public static readonly SolidColorBrush PrimaryDisabledBg = Solid("#C8D1CE");
        public static readonly SolidColorBrush PrimaryFg = Solid("#FAFBF9");
        public static readonly SolidColorBrush TealInk = Solid("#26524C");
        public static readonly SolidColorBrush TealSoftBg = Solid("#ECF4F2");
        public static readonly SolidColorBrush TealSoftBorder = Solid("#CBE0DC");

        // 品牌活力点缀色：日光暖木金（源自图标实木衣夹，与青黛冷暖平衡）
        public static readonly SolidColorBrush AccentWood = Solid("#D68F34");
        public static readonly SolidColorBrush AccentWoodLight = Solid("#F3D496");
        public static readonly SolidColorBrush AccentWoodDark = Solid("#985D14");
        public static readonly Brush AccentWoodSoft = VerticalGradient("#FFF9EE", "#FBEED7");
        public static readonly Brush AccentWoodSoftHover = VerticalGradient("#FEF3DE", "#F7E3BE");
        public static readonly Brush AccentWoodSoftPress = VerticalGradient("#F7E5C4", "#EFD5A8");
        public static readonly SolidColorBrush AccentWoodBorder = Solid("#E8CCA0");

        // 语义状态色
        public static readonly SolidColorBrush OcrSelectionFill = Solid("#4A2B6CB0");
        public static readonly SolidColorBrush OcrSelectionStroke = Solid("#2B6CB0");
        public static readonly SolidColorBrush OcrDragFill = Solid("#182B6CB0");
        public static readonly SolidColorBrush SuccessFg = Solid("#2A7B56");
        public static readonly SolidColorBrush SuccessBg = Solid("#ECF7F1");
        public static readonly SolidColorBrush SuccessBorder = Solid("#BFE3D1");
        public static readonly SolidColorBrush DangerFg = Solid("#BF3B2C");
        public static readonly SolidColorBrush DangerBg = Solid("#FDF0EE");
        public static readonly SolidColorBrush DangerHoverBg = Solid("#F9DFDB");
        public static readonly SolidColorBrush DangerBorder = Solid("#F0C2BC");
        public static readonly SolidColorBrush WarningFg = Solid("#A66316");
        public static readonly SolidColorBrush WarningBg = Solid("#FEF6E8");

        // 悬浮遮罩与 Toast（深青黛磨砂质感，柔和融底）
        public static readonly SolidColorBrush OverlayPillBg = Solid("#DE1F3D39");
        public static readonly SolidColorBrush OverlayPillHoverBg = Solid("#F2254944");
        public static readonly SolidColorBrush OverlayDangerBg = Solid("#EBBE382A");
        public static readonly SolidColorBrush OverlayPillFg = Solid("#FAFBF9");

        // 统一动效曲线（指数减速进场，更干脆的加速退场）
        public static IEasingFunction EaseOut {
            get { return new PowerEase { Power = 3.2, EasingMode = EasingMode.EaseOut }; }
        }
        public static IEasingFunction EaseIn {
            get { return new PowerEase { Power = 2.6, EasingMode = EasingMode.EaseIn }; }
        }
        public static IEasingFunction EaseInOut {
            get { return new CubicEase { EasingMode = EasingMode.EaseInOut }; }
        }

        /// <summary>
        /// 为 WPF 窗口开启像素级锐化管线：消除默认 Ideal 模式在中文字号 11-14px 下的发毛糊边与半像素灰线。
        /// </summary>
        public static void ApplyCrispRendering(Window window) {
            if (window == null) return;
            window.UseLayoutRounding = true;
            window.SnapsToDevicePixels = true;
            TextOptions.SetTextFormattingMode(window, TextFormattingMode.Display);
            TextOptions.SetTextRenderingMode(window, TextRenderingMode.ClearType);
        }

        public static SolidColorBrush Solid(string hex) {
            var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(hex);
            brush.Freeze();
            return brush;
        }

        public static LinearGradientBrush VerticalGradient(string topHex, string bottomHex) {
            var top = (Color)ColorConverter.ConvertFromString(topHex);
            var bottom = (Color)ColorConverter.ConvertFromString(bottomHex);
            var brush = new LinearGradientBrush(top, bottom, new Point(0.5, 0), new Point(0.5, 1));
            brush.Freeze();
            return brush;
        }

        public static Brush ParseBrush(string hex) {
            var brush = (Brush)new BrushConverter().ConvertFromString(hex);
            if (brush.CanFreeze) brush.Freeze();
            return brush;
        }

        public static DropShadowEffect WindowShadow() {
            return new DropShadowEffect {
                Color = Color.FromRgb(26, 36, 33),
                Opacity = 0.20,
                BlurRadius = 30,
                ShadowDepth = 9,
                Direction = 270
            };
        }

        public static DropShadowEffect CardShadow(bool elevated) {
            return new DropShadowEffect {
                Color = Color.FromRgb(28, 38, 35),
                Opacity = elevated ? 0.24 : 0.16,
                BlurRadius = elevated ? 18 : 13,
                ShadowDepth = elevated ? 6 : 4,
                Direction = 270
            };
        }

        public static DropShadowEffect SubtleCardShadow() {
            return new DropShadowEffect {
                Color = Color.FromRgb(28, 42, 38),
                Opacity = 0.08,
                BlurRadius = 8,
                ShadowDepth = 2,
                Direction = 270
            };
        }

        public static DropShadowEffect PrimaryGlowShadow() {
            return new DropShadowEffect {
                Color = Color.FromRgb(36, 78, 72),
                Opacity = 0.22,
                BlurRadius = 12,
                ShadowDepth = 3,
                Direction = 270
            };
        }

        public static DropShadowEffect ToastShadow() {
            return new DropShadowEffect {
                Color = Color.FromRgb(22, 42, 39),
                Opacity = 0.22,
                BlurRadius = 16,
                ShadowDepth = 4,
                Direction = 270
            };
        }

        public static DoubleAnimation Animate(double from, double to, double milliseconds, bool exiting = false) {
            return new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(milliseconds)) {
                EasingFunction = exiting ? EaseIn : EaseOut,
                FillBehavior = FillBehavior.Stop
            };
        }

        public static DoubleAnimation AnimateHold(double from, double to, double milliseconds, bool exiting = false) {
            return new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(milliseconds)) {
                EasingFunction = exiting ? EaseIn : EaseOut,
                FillBehavior = FillBehavior.HoldEnd
            };
        }

        /// <summary>
        /// 构建统一矢量路径图标（16x16 坐标系，1.5px 均匀圆头描边）
        /// </summary>
        public static UIElement Icon(string geometryData, double size, Brush stroke, double thickness = 1.55) {
            var path = new Path {
                Data = Geometry.Parse(geometryData),
                Stroke = stroke,
                StrokeThickness = thickness,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Width = size,
                Height = size,
                Stretch = Stretch.Uniform,
                IsHitTestVisible = false,
                SnapsToDevicePixels = false
            };
            return new Viewbox {
                Width = size,
                Height = size,
                Stretch = Stretch.Uniform,
                Child = path,
                IsHitTestVisible = false
            };
        }

        // 统一 16x16 精雕矢量图标路径集合
        public const string IconClose = "M 3.5,3.5 L 12.5,12.5 M 12.5,3.5 L 3.5,12.5";
        public const string IconMinimize = "M 3,8 L 13,8";
        public const string IconChevronLeft = "M 10,3 L 5,8 L 10,13";
        public const string IconChevronRight = "M 6,3 L 11,8 L 6,13";
        public const string IconChevronDown = "M 3.5,6 L 8,10.5 L 12.5,6";
        public const string IconCheck = "M 3,8.5 L 6.5,12 L 13,4.5";
        public const string IconCopy = "M 5.5,5.5 H 12.5 V 13.5 H 5.5 Z M 3.5,10.5 H 2.5 V 2.5 H 10.5 V 3.5";
        public const string IconText = "M 3,4 H 13 M 8,4 V 13 M 5.5,13 H 10.5";
        public const string IconEdit = "M 11.2,2.8 L 13.2,4.8 L 6.2,11.8 L 3.2,12.8 L 4.2,9.8 Z";
        public const string IconRefresh = "M 12.8,6.5 A 5,5 0 1 0 12.2,10.8 M 12.8,3.2 V 6.6 H 9.4";
        public const string IconMore = "M 3.5,8 A 0.8,0.8 0 1 1 3.49,8 Z M 8,8 A 0.8,0.8 0 1 1 7.99,8 Z M 12.5,8 A 0.8,0.8 0 1 1 12.49,8 Z";
        public const string IconZoomIn = "M 8,3.5 V 12.5 M 3.5,8 H 12.5";
        public const string IconZoomOut = "M 3.5,8 H 12.5";
        public const string IconFit = "M 2.5,5.5 V 2.5 H 5.5 M 10.5,2.5 H 13.5 V 5.5 M 13.5,10.5 V 13.5 H 10.5 M 5.5,13.5 H 2.5 V 10.5";
        public const string IconCamera = "M 2.5,5.2 H 4.8 L 6,3.5 H 10 L 11.2,5.2 H 13.5 V 12.5 H 2.5 Z M 10.2,8.8 A 2.2,2.2 0 1 1 5.8,8.8 A 2.2,2.2 0 1 1 10.2,8.8 Z";
        public const string IconImage = "M 2.5,3.5 H 13.5 V 12.5 H 2.5 Z M 3.5,11 L 6.5,8 L 9,10.5 L 11,8.5 L 13,11";
        public const string IconSidebar = "M 2.5,3 H 13.5 V 13 H 2.5 Z M 9.5,3 V 13";
        public const string IconPin = "M 5.5,2.5 H 10.5 V 6 L 12,8.5 H 4 L 5.5,6 Z M 8,8.5 V 13.5";
        public const string IconTrash = "M 3.5,4.5 H 12.5 M 6,4.5 V 3 H 10 V 4.5 M 4.8,4.5 L 5.3,13 H 10.7 L 11.2,4.5";
        public const string IconFolder = "M 2.5,4.5 H 6.5 L 8,6 H 13.5 V 12.5 H 2.5 Z";
        public const string IconKeyboard = "M 2.2,4.5 H 13.8 V 11.5 H 2.2 Z M 4.8,7 H 5.6 M 7.6,7 H 8.4 M 10.4,7 H 11.2 M 5.4,9.4 H 10.6";
        public const string IconLayers = "M 2.5,5.8 L 8,3 L 13.5,5.8 L 8,8.6 Z M 2.5,9.4 L 8,12.2 L 13.5,9.4";
        public const string IconPower = "M 8,2.6 V 7.4 M 5.1,4.6 A 4.5,4.5 0 1 0 10.9,4.6";
        public const string IconSliders = "M 2.8,5.2 H 13.2 M 2.8,10.8 H 13.2 M 6,3.4 V 7 M 10,9 V 12.6";
        public const string IconSave = "M 8,2.8 V 10.2 M 5,7.4 L 8,10.4 L 11,7.4 M 3,12.8 H 13";

        public enum ButtonKind {
            Primary,
            Secondary,
            SurfaceCard,
            Ghost,
            AccentSoft,
            DangerGhost,
            IconGhost
        }

        /// <summary>
        /// 创建带微光学质感、完整悬停/按下/禁用与焦点反馈的统一按钮
        /// </summary>
        public static Button CreateButton(object content, ButtonKind kind, Action onClick, string toolTip = null, double radius = 9, Thickness? padding = null) {
            Brush bg, hoverBg, pressBg, fg, disabledBg, disabledFg, borderBrush, hoverBorder;
            Thickness borderThickness;
            FontWeight weight;
            ResolveButtonStyle(kind, out bg, out hoverBg, out pressBg, out fg, out disabledBg, out disabledFg, out borderBrush, out hoverBorder, out borderThickness, out weight);

            Thickness pad = padding ?? (kind == ButtonKind.IconGhost ? new Thickness(7, 6, 7, 6) : new Thickness(13, 7, 13, 7));

            var button = new Button {
                Content = content,
                FontFamily = FontUi,
                FontSize = 12.5,
                FontWeight = weight,
                Foreground = fg,
                Background = bg,
                BorderBrush = borderBrush,
                BorderThickness = borderThickness,
                Padding = pad,
                Cursor = Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Center,
                FocusVisualStyle = null,
                Focusable = false
            };
            if (!String.IsNullOrEmpty(toolTip)) button.ToolTip = toolTip;

            ApplyButtonTemplate(button, radius, hoverBg, pressBg, disabledBg, disabledFg, hoverBorder);
            if (onClick != null) button.Click += delegate { onClick(); };
            return button;
        }

        public static void ApplyButtonKind(Button button, ButtonKind kind, double radius = 9) {
            Brush bg, hoverBg, pressBg, fg, disabledBg, disabledFg, borderBrush, hoverBorder;
            Thickness borderThickness;
            FontWeight weight;
            ResolveButtonStyle(kind, out bg, out hoverBg, out pressBg, out fg, out disabledBg, out disabledFg, out borderBrush, out hoverBorder, out borderThickness, out weight);

            button.Background = bg;
            button.Foreground = fg;
            button.BorderBrush = borderBrush;
            button.BorderThickness = borderThickness;
            button.FontWeight = weight;
            ApplyButtonTemplate(button, radius, hoverBg, pressBg, disabledBg, disabledFg, hoverBorder);
        }

        static void ResolveButtonStyle(ButtonKind kind, out Brush bg, out Brush hoverBg, out Brush pressBg, out Brush fg,
            out Brush disabledBg, out Brush disabledFg, out Brush borderBrush, out Brush hoverBorder, out Thickness borderThickness, out FontWeight weight) {
            borderThickness = new Thickness(0);
            weight = FontWeights.Normal;
            hoverBorder = null;

            if (kind == ButtonKind.Primary) {
                bg = PrimaryBg; hoverBg = PrimaryHoverBg; pressBg = PrimaryPressBg;
                fg = PrimaryFg; disabledBg = PrimaryDisabledBg; disabledFg = SurfaceBg;
                borderBrush = PrimaryBorder; hoverBorder = Solid("#2C5D56");
                borderThickness = new Thickness(1);
                weight = FontWeights.SemiBold;
            } else if (kind == ButtonKind.Secondary) {
                bg = SubtleBg; hoverBg = SubtleHoverBg; pressBg = SubtlePressBg;
                fg = InkPrimary; disabledBg = SubtleBg; disabledFg = InkDisabled;
                borderBrush = SubtleBorder; hoverBorder = ControlBorder;
                borderThickness = new Thickness(1);
                weight = FontWeights.Medium;
            } else if (kind == ButtonKind.SurfaceCard) {
                bg = SurfaceBg; hoverBg = VerticalGradient("#FFFFFF", "#F8F5EF"); pressBg = SubtleBg;
                fg = InkPrimary; disabledBg = Solid("#F7F5F0"); disabledFg = InkDisabled;
                borderBrush = Solid("#E3DDD2"); hoverBorder = Solid("#C8BEB0");
                borderThickness = new Thickness(1, 1, 1, 1.8);
                weight = FontWeights.Medium;
            } else if (kind == ButtonKind.AccentSoft) {
                bg = AccentWoodSoft; hoverBg = AccentWoodSoftHover; pressBg = AccentWoodSoftPress;
                fg = AccentWoodDark; disabledBg = SubtleBg; disabledFg = InkDisabled;
                borderBrush = AccentWoodBorder; hoverBorder = AccentWood;
                borderThickness = new Thickness(1, 1, 1, 1.8);
                weight = FontWeights.Medium;
            } else if (kind == ButtonKind.DangerGhost) {
                bg = Brushes.Transparent; hoverBg = DangerBg; pressBg = DangerHoverBg;
                fg = DangerFg; disabledBg = Brushes.Transparent; disabledFg = InkDisabled;
                borderBrush = Brushes.Transparent;
            } else {
                bg = Brushes.Transparent; hoverBg = SubtleBg; pressBg = SubtleHoverBg;
                fg = InkSecondary; disabledBg = Brushes.Transparent; disabledFg = InkDisabled;
                borderBrush = Brushes.Transparent;
            }
        }

        static void ApplyButtonTemplate(Button button, double radius, Brush hoverBg, Brush pressBg, Brush disabledBg, Brush disabledFg, Brush hoverBorder) {
            var borderFactory = new FrameworkElementFactory(typeof(Border), "bd");
            borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
            borderFactory.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            borderFactory.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            borderFactory.SetBinding(Border.BorderThicknessProperty, new System.Windows.Data.Binding("BorderThickness") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            borderFactory.SetBinding(Border.PaddingProperty, new System.Windows.Data.Binding("Padding") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });

            var presenterFactory = new FrameworkElementFactory(typeof(ContentPresenter));
            presenterFactory.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            presenterFactory.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            borderFactory.AppendChild(presenterFactory);

            var template = new ControlTemplate(typeof(Button)) { VisualTree = borderFactory };

            var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hoverTrigger.Setters.Add(new Setter(Border.BackgroundProperty, hoverBg, "bd"));
            if (hoverBorder != null) hoverTrigger.Setters.Add(new Setter(Border.BorderBrushProperty, hoverBorder, "bd"));
            template.Triggers.Add(hoverTrigger);

            var pressTrigger = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
            pressTrigger.Setters.Add(new Setter(Border.BackgroundProperty, pressBg, "bd"));
            template.Triggers.Add(pressTrigger);

            var disabledTrigger = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabledTrigger.Setters.Add(new Setter(Border.BackgroundProperty, disabledBg, "bd"));
            disabledTrigger.Setters.Add(new Setter(Control.ForegroundProperty, disabledFg));
            disabledTrigger.Setters.Add(new Setter(UIElement.OpacityProperty, 0.58));
            template.Triggers.Add(disabledTrigger);

            button.Template = template;
        }

        /// <summary>
        /// 卡片悬浮微按钮（半透深青黛圆形底托，明暗截图上皆高可读且呼应青黛山色）
        /// </summary>
        public static Button CreateOverlayIconButton(string iconData, double iconSize, double buttonSize, string toolTip, bool danger, Action onClick) {
            var button = new Button {
                Width = buttonSize,
                Height = buttonSize,
                ToolTip = toolTip,
                Background = OverlayPillBg,
                Foreground = OverlayPillFg,
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                FocusVisualStyle = null,
                Content = Icon(iconData, iconSize, OverlayPillFg, 1.7)
            };
            var bd = new FrameworkElementFactory(typeof(Border), "bd");
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(buttonSize / 2));
            bd.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            bd.SetValue(Border.BorderBrushProperty, Solid("#3DFFFFFF"));
            bd.SetValue(Border.BorderThicknessProperty, new Thickness(0.8));
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(presenter);

            var template = new ControlTemplate(typeof(Button)) { VisualTree = bd };
            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BackgroundProperty, danger ? OverlayDangerBg : OverlayPillHoverBg, "bd"));
            template.Triggers.Add(hover);
            button.Template = template;
            if (onClick != null) button.Click += delegate { onClick(); };
            return button;
        }

        /// <summary>
        /// 统一定制风格右键菜单（暖白纸面圆角弹出层）
        /// </summary>
        public static ContextMenu CreateContextMenu() {
            var menu = new ContextMenu {
                StaysOpen = false,
                FontFamily = FontUi,
                FontSize = 12.5,
                Foreground = InkPrimary,
                Background = BarBg,
                BorderBrush = WindowBorder,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(5)
            };

            var bd = new FrameworkElementFactory(typeof(Border));
            bd.SetValue(Border.BackgroundProperty, BarBg);
            bd.SetValue(Border.BorderBrushProperty, WindowBorder);
            bd.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(12));
            bd.SetValue(Border.PaddingProperty, new Thickness(5));
            bd.SetValue(Border.MarginProperty, new Thickness(6, 4, 10, 10));
            bd.SetValue(UIElement.EffectProperty, ToastShadow());

            var items = new FrameworkElementFactory(typeof(StackPanel));
            items.SetValue(Panel.IsItemsHostProperty, true);
            items.SetValue(KeyboardNavigation.DirectionalNavigationProperty, KeyboardNavigationMode.Cycle);
            bd.AppendChild(items);

            menu.Template = new ControlTemplate(typeof(ContextMenu)) { VisualTree = bd };
            return menu;
        }

        public static MenuItem CreateMenuItem(string label, string shortcut, bool danger, Action onClick) {
            var item = new MenuItem {
                Header = label,
                InputGestureText = shortcut ?? "",
                FontFamily = FontUi,
                FontSize = 12.5,
                Foreground = danger ? DangerFg : InkPrimary,
                Cursor = Cursors.Hand
            };

            var bd = new FrameworkElementFactory(typeof(Border), "bd");
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
            bd.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            bd.SetValue(Border.PaddingProperty, new Thickness(10, 6, 10, 6));
            bd.SetValue(FrameworkElement.MinWidthProperty, 152.0);

            var grid = new FrameworkElementFactory(typeof(Grid));
            var c1 = new FrameworkElementFactory(typeof(ColumnDefinition));
            c1.SetValue(ColumnDefinition.WidthProperty, new GridLength(1, GridUnitType.Star));
            var c2 = new FrameworkElementFactory(typeof(ColumnDefinition));
            c2.SetValue(ColumnDefinition.WidthProperty, GridLength.Auto);
            grid.AppendChild(c1);
            grid.AppendChild(c2);

            var header = new FrameworkElementFactory(typeof(ContentPresenter));
            header.SetValue(ContentPresenter.ContentSourceProperty, "Header");
            header.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            grid.AppendChild(header);

            var gesture = new FrameworkElementFactory(typeof(TextBlock));
            gesture.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("InputGestureText") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            gesture.SetValue(TextBlock.ForegroundProperty, InkMuted);
            gesture.SetValue(TextBlock.FontSizeProperty, 11.0);
            gesture.SetValue(FrameworkElement.MarginProperty, new Thickness(16, 0, 0, 0));
            gesture.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            gesture.SetValue(Grid.ColumnProperty, 1);
            grid.AppendChild(gesture);

            bd.AppendChild(grid);

            var template = new ControlTemplate(typeof(MenuItem)) { VisualTree = bd };
            var hover = new Trigger { Property = MenuItem.IsHighlightedProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BackgroundProperty, danger ? DangerBg : TealSoftBg, "bd"));
            template.Triggers.Add(hover);

            item.Template = template;
            if (onClick != null) item.Click += delegate { onClick(); };
            return item;
        }

        public static Separator CreateMenuSeparator() {
            var sep = new Separator { Margin = new Thickness(8, 4, 8, 4) };
            var line = new FrameworkElementFactory(typeof(Border));
            line.SetValue(FrameworkElement.HeightProperty, 1.0);
            line.SetValue(Border.BackgroundProperty, SubtleBorder);
            sep.Template = new ControlTemplate(typeof(Separator)) { VisualTree = line };
            return sep;
        }

        /// <summary>
        /// 精致青黛胶囊提示条（柔和微高光边，呼应全套双色体系）
        /// </summary>
        public static Border CreateToastPill(string message, bool isSuccess, bool isWarning = false) {
            var panel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (isSuccess) {
                var dot = new Border {
                    Width = 16, Height = 16, CornerRadius = new CornerRadius(8),
                    Background = Solid("#3BA072"), Margin = new Thickness(0, 0, 7, 0),
                    Child = Icon(IconCheck, 10, SurfaceBg, 2.0)
                };
                panel.Children.Add(dot);
            }
            var text = new TextBlock {
                Text = message,
                FontFamily = FontUi,
                FontSize = 12.5,
                FontWeight = FontWeights.Medium,
                Foreground = isWarning ? WarningFg : PrimaryFg,
                VerticalAlignment = VerticalAlignment.Center
            };
            panel.Children.Add(text);

            return new Border {
                Child = panel,
                Background = isWarning ? (Brush)WarningBg : VerticalGradient("#2C5953", "#214540"),
                BorderBrush = isWarning ? AccentWoodBorder : Solid("#44FFFFFF"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(16),
                Padding = new Thickness(14, 7, 15, 7),
                Effect = ToastShadow(),
                IsHitTestVisible = false
            };
        }

        /// <summary>
        /// 现代精工拨动开关（Toggle Switch）：开启态采用沉稳青黛微渐变，关闭态为柔和温灰凹槽，视觉安静耐看。
        /// </summary>
        public static CheckBox CreateToggleSwitch(bool initialChecked, Action<bool> onChanged) {
            var toggle = new CheckBox {
                IsChecked = initialChecked,
                Cursor = Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Center,
                FocusVisualStyle = null
            };

            var track = new FrameworkElementFactory(typeof(Border), "track");
            track.SetValue(FrameworkElement.WidthProperty, 36.0);
            track.SetValue(FrameworkElement.HeightProperty, 20.0);
            track.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
            track.SetValue(Border.BackgroundProperty, VerticalGradient("#D7D1C5", "#E1DCD1"));
            track.SetValue(Border.BorderBrushProperty, Solid("#CBC4B7"));
            track.SetValue(Border.BorderThicknessProperty, new Thickness(0.8));

            var canvas = new FrameworkElementFactory(typeof(Grid));
            var knob = new FrameworkElementFactory(typeof(Border), "knob");
            knob.SetValue(FrameworkElement.WidthProperty, 15.0);
            knob.SetValue(FrameworkElement.HeightProperty, 15.0);
            knob.SetValue(Border.CornerRadiusProperty, new CornerRadius(7.5));
            knob.SetValue(Border.BackgroundProperty, VerticalGradient("#FFFFFF", "#F6F3ED"));
            knob.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
            knob.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            knob.SetValue(FrameworkElement.MarginProperty, new Thickness(2.0, 0, 0, 0));
            knob.SetValue(UIElement.EffectProperty, new DropShadowEffect { Color = Color.FromRgb(20, 32, 28), Opacity = 0.22, BlurRadius = 3.5, ShadowDepth = 1, Direction = 270 });
            canvas.AppendChild(knob);
            track.AppendChild(canvas);

            var template = new ControlTemplate(typeof(CheckBox)) { VisualTree = track };

            var checkedTrigger = new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true };
            checkedTrigger.Setters.Add(new Setter(Border.BackgroundProperty, VerticalGradient("#346A63", "#295650"), "track"));
            checkedTrigger.Setters.Add(new Setter(Border.BorderBrushProperty, Solid("#234B46"), "track"));
            checkedTrigger.Setters.Add(new Setter(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right, "knob"));
            checkedTrigger.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(0, 0, 2.0, 0), "knob"));
            template.Triggers.Add(checkedTrigger);

            var disabledTrigger = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabledTrigger.Setters.Add(new Setter(UIElement.OpacityProperty, 0.45));
            template.Triggers.Add(disabledTrigger);

            toggle.Template = template;
            if (onChanged != null) {
                toggle.Click += delegate { onChanged(toggle.IsChecked == true); };
            }
            return toggle;
        }

        /// <summary>
        /// 内联物理键帽标签（如 Ctrl / Alt / T）
        /// </summary>
        public static Border CreateKeycap(string label, bool large = false) {
            return new Border {
                Background = VerticalGradient("#FFFFFF", "#F5F2EC"),
                BorderBrush = ControlBorder,
                BorderThickness = new Thickness(1, 1, 1, large ? 2.5 : 2),
                CornerRadius = new CornerRadius(large ? 8 : 5),
                Padding = large ? new Thickness(12, 6, 12, 6) : new Thickness(6, 2, 6, 2),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock {
                    Text = label,
                    FontFamily = FontMono,
                    FontSize = large ? 15 : 11,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = InkPrimary,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
        }

        /// <summary>
        /// 带独立底层阴影与内层柔白倒角高光的无边框窗口壳：
        /// 阴影与前景内容作为兄弟层彻底分离，避免 WPF DropShadowEffect 栅格化拖糊前景文字，确保 ClearType 刀锋锐度。
        /// </summary>
        public static Grid CreateWindowFrame(UIElement child, double cornerRadius, double outerMargin) {
            var container = new Grid { Margin = new Thickness(outerMargin) };

            // 独立阴影底板：仅负责投影，不包裹任何文字与控件
            var shadowPlate = new Border {
                Background = WindowBg,
                CornerRadius = new CornerRadius(cornerRadius),
                Effect = WindowShadow(),
                IsHitTestVisible = false
            };

            // 纯净前景层：零 Effect 干预，全部文字与 1px 细边走原生 ClearType 锐化渲染
            var innerBevel = new Border {
                CornerRadius = new CornerRadius(Math.Max(1, cornerRadius - 1)),
                BorderBrush = InnerHighlight,
                BorderThickness = new Thickness(1),
                Child = child
            };
            var foreground = new Border {
                Background = WindowBg,
                BorderBrush = WindowBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(cornerRadius),
                Child = innerBevel
            };

            container.Children.Add(shadowPlate);
            container.Children.Add(foreground);
            return container;
        }
    }
}
