using System.ComponentModel;
using System.Windows;

namespace DiyFfbPedal.UIFunction
{
    /// <summary>
    /// Standalone Bridge Log Monitor window, separated from BridgeEditorWindow.
    /// Created once by the plugin UI and hidden on close so serial log output is preserved.
    /// </summary>
    public partial class BridgeLogMonitorWindow : Window
    {
        private readonly DIYFFBPedalControlUI _owner;
        public bool AllowClose { get; set; }

        public BridgeLogMonitorWindow(DIYFFBPedalControlUI owner)
        {
            _owner = owner;
            InitializeComponent();
        }

        private void Window_Closing(object sender, CancelEventArgs e)
        {
            if (!AllowClose)
            {
                e.Cancel = true;
                Hide();
            }
        }

        private void btn_serial_clear_bridge_Click(object sender, RoutedEventArgs e) => _owner?.btn_serial_clear_bridge_Click(sender, e);
        private void btn_serial_export_bridge_Click(object sender, RoutedEventArgs e) => _owner?.ExportLogToFile(_owner.Plugin?._calculations?.GetBridgeLog(), TextBox_serialMonitor_bridge?.Text, "bridge_log", "Export Bridge Logs");
        private void btn_bridge_debug_Click(object sender, RoutedEventArgs e) => _owner?.btn_Bridge_print_debug_Click(sender, e);
        private void Checkbox_auto_remove_serial_line_bridge_Checked(object sender, RoutedEventArgs e) => _owner?.Checkbox_auto_remove_serial_line_bridge_Checked(sender, e);
        private void Checkbox_auto_remove_serial_line_bridge_Unchecked(object sender, RoutedEventArgs e) => _owner?.Checkbox_auto_remove_serial_line_bridge_Unchecked(sender, e);
    }
}
