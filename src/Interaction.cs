using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Forms = System.Windows.Forms;

namespace ShaiTu {
    public static class HotkeyBinding {
        public static bool IsValid(uint modifiers, uint key) {
            return (modifiers & ~15u) == 0 && key >= 8 && key <= 254 && key != 16 && key != 17 && key != 18 && key != 91 && key != 92
                && key != 160 && key != 161 && key != 162 && key != 163 && key != 164 && key != 165;
        }
        public static string Label(uint modifiers, uint key) {
            return String.Join(" + ", Parts(modifiers, key));
        }
        public static List<string> Parts(uint modifiers, uint key) {
            var names = new List<string>();
            if ((modifiers & 2) != 0) names.Add("Ctrl");
            if ((modifiers & 1) != 0) names.Add("Alt");
            if ((modifiers & 4) != 0) names.Add("Shift");
            if ((modifiers & 8) != 0) names.Add("Win");
            names.Add(key == 175 ? "音量+" : key == 174 ? "音量−" : ((Forms.Keys)key).ToString());
            return names;
        }
    }

    public sealed class DisplaySession {
        public bool ManualHeld { get; private set; }
        public bool CapturePending { get; private set; }
        public DateTime ConfirmUntil { get; private set; }
        public void ExpandManually() { ManualHeld = true; }
        public void CollapseManually() { ManualHeld = false; CapturePending = false; ConfirmUntil = DateTime.MinValue; }
        public bool AcceptCapture(DateTime now, bool fullscreen) {
            CapturePending = fullscreen;
            ConfirmUntil = fullscreen ? DateTime.MinValue : now.AddSeconds(5);
            return !fullscreen;
        }
        public bool ResumeCapture(DateTime now) {
            if (!CapturePending) return false;
            CapturePending = false; ConfirmUntil = now.AddSeconds(5); return true;
        }
        public bool HoldVisible(DateTime now) { return ManualHeld || now < ConfirmUntil; }
    }

    /// <summary>
    /// 展开/收起快捷键设置弹窗：同源暖白纸面无边框设计，采用物理键帽实时可视化呈现按键组合。
    /// </summary>
    public sealed class HotkeyDialog : Window {
        public readonly TextBox KeyBox = new TextBox {
            IsReadOnly = true, Width = 1, Height = 1, Opacity = 0,
            BorderThickness = new Thickness(0), Background = Brushes.Transparent, CaretBrush = Brushes.Transparent
        };
        public uint Modifiers { get; private set; }
        public uint VirtualKey { get; private set; }

        public HotkeyDialog(uint modifiers, uint key, Func<uint, uint, string> save) {
            Title = "展开 / 收起快捷键";
            Icon = AppIcons.WindowIcon;
            Width = 456;
            SizeToContent = SizeToContent.Height;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            FontFamily = UiTheme.FontUi;
            UiTheme.ApplyCrispRendering(this);

            var root = new StackPanel();
            var card = UiTheme.CreateWindowFrame(root, 16, 14);
            Content = card;

            // 顶栏
            var header = new Grid { Margin = new Thickness(20, 16, 12, 6), Background = Brushes.Transparent };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var titleStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            titleStack.Children.Add(new TextBlock { Text = "展开 / 收起快捷键", FontSize = 15.5, FontWeight = FontWeights.SemiBold, Foreground = UiTheme.InkPrimary });
            titleStack.Children.Add(new TextBlock { Text = "设置全局唤出与收起晾衣绳的按键", FontSize = 12, Foreground = UiTheme.InkMuted, Margin = new Thickness(0, 3, 0, 0) });
            header.Children.Add(titleStack);

            var close = UiTheme.CreateButton(UiTheme.Icon(UiTheme.IconClose, 12, UiTheme.InkSecondary, 1.7), UiTheme.ButtonKind.DangerGhost, delegate { DialogResult = false; }, "关闭 (Esc)", 8, new Thickness(7, 6, 7, 6));
            close.VerticalAlignment = VerticalAlignment.Top;
            Grid.SetColumn(close, 1);
            header.Children.Add(close);

            header.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e) {
                DependencyObject origin = e.OriginalSource as DependencyObject;
                while (origin != null && origin != header) {
                    if (origin is Button) return;
                    origin = VisualTreeHelper.GetParent(origin);
                }
                if (e.ButtonState == MouseButtonState.Pressed) { try { DragMove(); } catch { } }
            };
            root.Children.Add(header);

            var contentPanel = new StackPanel { Margin = new Thickness(20, 8, 20, 14) };

            // 物理键帽录制槽（打开即自动聚焦进入录制态，默认呈现清晰暖木金等待状态）
            var keycapWrap = new StackPanel {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            var listenDot = new Border {
                Width = 6, Height = 6, CornerRadius = new CornerRadius(3),
                Background = UiTheme.AccentWood, Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            var listenHint = new TextBlock {
                Text = "正在等待按键… 直接按下单键或组合键即可替换",
                FontSize = 11.5,
                Foreground = UiTheme.AccentWoodDark,
                VerticalAlignment = VerticalAlignment.Center
            };
            var listenRow = new StackPanel {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 10, 0, 0)
            };
            listenRow.Children.Add(listenDot);
            listenRow.Children.Add(listenHint);

            var recorderInner = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            recorderInner.Children.Add(keycapWrap);
            recorderInner.Children.Add(listenRow);
            recorderInner.Children.Add(KeyBox);

            var recorderSlot = new Border {
                Background = UiTheme.AccentWoodSoft,
                BorderBrush = UiTheme.AccentWood,
                BorderThickness = new Thickness(1.5),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(16, 18, 16, 13),
                Cursor = Cursors.Hand,
                Child = recorderInner
            };
            recorderSlot.MouseLeftButtonDown += delegate { KeyBox.Focus(); };
            KeyBox.GotKeyboardFocus += delegate {
                recorderSlot.Background = UiTheme.AccentWoodSoft;
                recorderSlot.BorderBrush = UiTheme.AccentWood;
                listenDot.Background = UiTheme.AccentWood;
                listenHint.Text = "正在等待按键… 直接按下单键或组合键即可替换";
                listenHint.Foreground = UiTheme.AccentWoodDark;
            };
            KeyBox.LostKeyboardFocus += delegate {
                recorderSlot.Background = UiTheme.SubtleBg;
                recorderSlot.BorderBrush = UiTheme.ControlBorder;
                listenDot.Background = UiTheme.InkMuted;
                listenHint.Text = "点击此处重新开始录制快捷键";
                listenHint.Foreground = UiTheme.InkMuted;
            };
            contentPanel.Children.Add(recorderSlot);

            contentPanel.Children.Add(new TextBlock {
                Text = "再次按下即可收起；仅作用于晒图，不影响 Snipaste 截图键。",
                FontSize = 11.5, LineHeight = 18, Foreground = UiTheme.InkMuted,
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 10, 2, 0)
            });

            var status = new TextBlock {
                TextWrapping = TextWrapping.Wrap, FontSize = 12,
                Foreground = UiTheme.DangerFg, Margin = new Thickness(2, 8, 2, 0),
                Visibility = Visibility.Collapsed
            };
            contentPanel.Children.Add(status);
            root.Children.Add(contentPanel);

            Action<uint, uint> set = delegate(uint m, uint k) {
                Modifiers = m; VirtualKey = k;
                KeyBox.Text = HotkeyBinding.Label(m, k);
                keycapWrap.Children.Clear();
                var parts = HotkeyBinding.Parts(m, k);
                for (int i = 0; i < parts.Count; i++) {
                    if (i > 0) {
                        keycapWrap.Children.Add(new TextBlock {
                            Text = "+", FontSize = 14, FontWeight = FontWeights.Medium,
                            Foreground = UiTheme.InkMuted, VerticalAlignment = VerticalAlignment.Center,
                            Margin = new Thickness(7, 0, 7, 0)
                        });
                    }
                    keycapWrap.Children.Add(UiTheme.CreateKeycap(parts[i], true));
                }
                status.Text = "";
                status.Visibility = Visibility.Collapsed;
            };
            set(modifiers, key);

            KeyBox.PreviewKeyDown += delegate(object sender, KeyEventArgs e) {
                Key pressed = e.Key == Key.System ? e.SystemKey : e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;
                if (pressed == Key.Escape && Keyboard.Modifiers == ModifierKeys.None) { DialogResult = false; e.Handled = true; return; }
                uint vk = (uint)KeyInterop.VirtualKeyFromKey(pressed), mods = (uint)Keyboard.Modifiers;
                e.Handled = true;
                if (HotkeyBinding.IsValid(mods, vk)) set(mods, vk);
            };

            // 底部动作栏
            var footerBar = new Border {
                Background = UiTheme.BarBg,
                BorderBrush = UiTheme.SubtleBorder,
                BorderThickness = new Thickness(0, 1, 0, 0),
                CornerRadius = new CornerRadius(0, 0, 16, 16),
                Padding = new Thickness(18, 11, 18, 12)
            };
            var footer = new Grid();
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var reset = UiTheme.CreateButton("恢复默认", UiTheme.ButtonKind.Ghost, delegate { set(3, 84); KeyBox.Focus(); }, "恢复为 Ctrl + Alt + T", 8, new Thickness(10, 6, 10, 6));
            reset.HorizontalAlignment = HorizontalAlignment.Left;
            footer.Children.Add(reset);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var cancel = UiTheme.CreateButton("取消", UiTheme.ButtonKind.Secondary, delegate { DialogResult = false; }, null, 8, new Thickness(13, 6, 13, 6));
            cancel.Margin = new Thickness(0, 0, 8, 0);
            buttons.Children.Add(cancel);

            var accept = UiTheme.CreateButton("保存快捷键", UiTheme.ButtonKind.Primary, delegate {
                string failure = save(Modifiers, VirtualKey);
                if (String.IsNullOrEmpty(failure)) DialogResult = true;
                else {
                    status.Text = failure;
                    status.Visibility = Visibility.Visible;
                    KeyBox.Focus();
                }
            }, null, 8, new Thickness(14, 6, 14, 6));
            buttons.Children.Add(accept);

            Grid.SetColumn(buttons, 1);
            footer.Children.Add(buttons);
            footerBar.Child = footer;
            root.Children.Add(footerBar);

            Loaded += delegate { KeyBox.Focus(); };
        }
    }
}
