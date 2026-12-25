using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace DiyFfbPedal.UIFunction
{
    /// <summary>
    /// Standalone Bridge Log Monitor window, separated from BridgeEditorWindow.
    /// Created once by the plugin UI and hidden on close so serial log output is preserved.
    /// Supports an optional transparent always-on-top overlay mode.
    /// </summary>
    public partial class BridgeLogMonitorWindow : Window
    {
        private readonly DIYFFBPedalControlUI _owner;
        private readonly DropShadowEffect _overlayTextShadow = new DropShadowEffect
        {
            Color = Colors.Black,
            BlurRadius = 3,
            ShadowDepth = 1,
            Opacity = 0.9
        };

        private bool _isApplyingSettings;
        private Window _savedOwner;

        public bool AllowClose { get; set; }
        public bool IsOverlayMode { get; private set; }

        public BridgeLogMonitorWindow(DIYFFBPedalControlUI owner)
        {
            _owner = owner;
            InitializeComponent();
        }

        public void ApplyOverlaySettings(bool enabled, double bgOpacity)
        {
            if (double.IsNaN(bgOpacity) || double.IsInfinity(bgOpacity))
            {
                bgOpacity = 0.35;
            }
            if (bgOpacity < 0.05) bgOpacity = 0.05;
            if (bgOpacity > 1.0) bgOpacity = 1.0;

            _isApplyingSettings = true;
            try
            {
                IsOverlayMode = enabled;
                if (Toggle_overlay_mode != null && Toggle_overlay_mode.IsChecked != enabled)
                {
                    Toggle_overlay_mode.IsChecked = enabled;
                }
                if (Slider_overlay_opacity != null && Math.Abs(Slider_overlay_opacity.Value - bgOpacity) > 0.001)
                {
                    Slider_overlay_opacity.Value = bgOpacity;
                }

                if (enabled)
                {
                    if (Owner != null)
                    {
                        _savedOwner = Owner;
                        try { Owner = null; } catch { }
                    }
                    Topmost = true;

                    byte alpha = (byte)Math.Round(bgOpacity * 255.0);
                    OuterWindowBorder.Background = Brushes.Transparent;
                    OuterWindowBorder.BorderBrush = new SolidColorBrush(Color.FromArgb((byte)Math.Min(160, alpha + 30), 140, 140, 140));
                    CardBorder.Background = new SolidColorBrush(Color.FromArgb(alpha, 16, 16, 16));
                    CardBorder.BorderBrush = Brushes.Transparent;
                    TextBox_serialMonitor_bridge.Background = Brushes.Transparent;
                    TextBox_serialMonitor_bridge.BorderBrush = Brushes.Transparent;
                    TextBox_serialMonitor_bridge.Foreground = new SolidColorBrush(Color.FromRgb(248, 250, 252));
                    TextBox_serialMonitor_bridge.Effect = _overlayTextShadow;
                    OverlayOpacityPanel.Visibility = Visibility.Visible;
                    btn_window_minimize.Visibility = Visibility.Collapsed;
                    RootGrid.Margin = new Thickness(0);
                }
                else
                {
                    Topmost = false;
                    if (Owner == null && _savedOwner != null && _savedOwner.IsLoaded)
                    {
                        try { Owner = _savedOwner; } catch { }
                    }

                    OuterWindowBorder.Background = new SolidColorBrush(Color.FromRgb(32, 32, 32));
                    OuterWindowBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(58, 58, 58));
                    CardBorder.Background = new SolidColorBrush(Color.FromRgb(30, 30, 30));
                    CardBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(51, 51, 51));
                    TextBox_serialMonitor_bridge.Background = new SolidColorBrush(Color.FromRgb(24, 24, 24));
                    TextBox_serialMonitor_bridge.BorderBrush = new SolidColorBrush(Color.FromRgb(51, 51, 51));
                    TextBox_serialMonitor_bridge.Foreground = new SolidColorBrush(Color.FromRgb(226, 232, 240));
                    TextBox_serialMonitor_bridge.Effect = null;
                    OverlayOpacityPanel.Visibility = Visibility.Collapsed;
                    btn_window_minimize.Visibility = Visibility.Visible;
                    RootGrid.Margin = new Thickness(10);
                }
            }
            finally
            {
                _isApplyingSettings = false;
            }
        }

        private void Window_Closing(object sender, CancelEventArgs e)
        {
            if (!AllowClose)
            {
                e.Cancel = true;
                Hide();
            }
        }

        private void HeaderBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState != MouseButtonState.Pressed) return;
            DependencyObject current = e.OriginalSource as DependencyObject;
            while (current != null && current != HeaderBar)
            {
                if (current is ButtonBase || current is System.Windows.Controls.Slider)
                {
                    return;
                }
                current = VisualTreeHelper.GetParent(current);
            }
            try { DragMove(); } catch { }
        }

        private void Toggle_overlay_mode_Changed(object sender, RoutedEventArgs e)
        {
            if (_isApplyingSettings) return;
            bool enabled = Toggle_overlay_mode.IsChecked == true;
            double opacity = Slider_overlay_opacity?.Value ?? 0.35;
            if (_owner?.Plugin?.Settings != null)
            {
                _owner.Plugin.Settings.BridgeLogOverlayMode = enabled;
                _owner.Plugin.Settings.BridgeLogOverlayOpacity = opacity;
            }
            ApplyOverlaySettings(enabled, opacity);
        }

        private void Slider_overlay_opacity_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_isApplyingSettings) return;
            double opacity = e.NewValue;
            if (_owner?.Plugin?.Settings != null)
            {
                _owner.Plugin.Settings.BridgeLogOverlayOpacity = opacity;
            }
            if (IsOverlayMode)
            {
                ApplyOverlaySettings(true, opacity);
            }
        }

        private void btn_window_minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
        private void btn_window_close_Click(object sender, RoutedEventArgs e) => Close();
        private void btn_serial_clear_bridge_Click(object sender, RoutedEventArgs e) => _owner?.btn_serial_clear_bridge_Click(sender, e);
        private void btn_serial_export_bridge_Click(object sender, RoutedEventArgs e) => _owner?.ExportLogToFile(_owner.Plugin?._calculations?.GetBridgeLog(), TextBox_serialMonitor_bridge?.Text, "Bridge", "Export Bridge Logs");
        private void btn_bridge_debug_Click(object sender, RoutedEventArgs e) => _owner?.btn_Bridge_print_debug_Click(sender, e);
        private void Checkbox_auto_remove_serial_line_bridge_Checked(object sender, RoutedEventArgs e) => _owner?.Checkbox_auto_remove_serial_line_bridge_Checked(sender, e);
        private void Checkbox_auto_remove_serial_line_bridge_Unchecked(object sender, RoutedEventArgs e) => _owner?.Checkbox_auto_remove_serial_line_bridge_Unchecked(sender, e);
    }
}
