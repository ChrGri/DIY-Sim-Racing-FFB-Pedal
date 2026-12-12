using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace DiyFfbPedal.UIFunction
{
    /// <summary>
    /// Bridge configuration: connection/system info, system settings, bridge tools,
    /// wireless channel + MAC pairing table and the bridge log. Opened from the Bridge card on HOME.
    /// Created once by the plugin UI and only hidden on close, like the Config Editor.
    /// </summary>
    public partial class BridgeEditorWindow : Window
    {
        private readonly DIYFFBPedalControlUI _owner;
        public bool AllowClose { get; set; }

        // Own layout widths: the right column tiles follow this window (see UIStyles/LayoutMetrics.cs)
        private readonly UIStyles.LayoutMetrics _layoutMetrics = new UIStyles.LayoutMetrics();
        private const double TileToStep = 20;   // StepWidth - TileWidth (707 - 687)

        public BridgeEditorWindow(DIYFFBPedalControlUI owner)
        {
            _owner = owner;
            UIStyles.LayoutMetrics.SetMetrics(this, _layoutMetrics);
            InitializeComponent();
        }

        private void EditorBody_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            // tiles fill the right column
            _layoutMetrics.SetStepColumnWidth(EditorBody.ActualWidth + TileToStep, 500, 1400);
        }

        private void Window_Closing(object sender, CancelEventArgs e)
        {
            if (!AllowClose)
            {
                e.Cancel = true;
                Hide();
            }
        }

        // Forward events to DIYFFBPedalControlUI handlers
        private void ESPNow_SerialPortSelection_DropDownOpened(object sender, EventArgs e) => _owner?.ESPNow_SerialPortSelection_DropDownOpened(sender, e);
        private void ESPNow_SerialPortSelectionChanged(object sender, SelectionChangedEventArgs e) => _owner?.ESPNow_SerialPortSelectionChanged(sender, e);
        private void btn_connect_espnow_port_Click(object sender, RoutedEventArgs e) => _owner?.btn_connect_espnow_port_Click(sender, e);
        private void Tab_SettingsChanged(object sender, DIYFFBPedalSettings e) => _owner?.Tab_SettingsChanged(sender, e);
        private void btn_Bridge_restart_Click(object sender, RoutedEventArgs e) => _owner?.btn_Bridge_restart_Click(sender, e);
        private void btn_USB_Flash_Click(object sender, RoutedEventArgs e) => _owner?.btn_USB_Flash_Click(sender, e);
        private void btn_Plugin_OTA_Click(object sender, RoutedEventArgs e) => _owner?.btn_Plugin_OTA_Click(sender, e);
        private void btn_PluginUpdate_Click(object sender, MouseButtonEventArgs e) => _owner?.btn_PluginUpdate_Click(sender, e);
        private void btn_Bridge_print_debug_Click(object sender, RoutedEventArgs e) => _owner?.btn_Bridge_print_debug_Click(sender, e);
        private void Btn_OpenLanguageDownload_Click(object sender, RoutedEventArgs e) => _owner?.Btn_OpenLanguageDownload_Click(sender, e);
        private void btn_serial_clear_bridge_Click(object sender, RoutedEventArgs e) => _owner?.btn_serial_clear_bridge_Click(sender, e);
        private void Checkbox_auto_remove_serial_line_bridge_Checked(object sender, RoutedEventArgs e) => _owner?.Checkbox_auto_remove_serial_line_bridge_Checked(sender, e);
        private void Checkbox_auto_remove_serial_line_bridge_Unchecked(object sender, RoutedEventArgs e) => _owner?.Checkbox_auto_remove_serial_line_bridge_Unchecked(sender, e);
    }
}
