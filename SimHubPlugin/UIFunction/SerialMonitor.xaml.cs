using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace DiyFfbPedal
{
    public partial class SerialMonitor_Window : Window
    {
        DIYFFBPedalControlUI _main_UI;
        public int PedalIndex { get; }
        public SerialMonitor_Window(DIYFFBPedalControlUI Main_UI, int pedalIndex = 0)
        {
            InitializeComponent();
            _main_UI = Main_UI;
            PedalIndex = pedalIndex;
            if (pedalIndex >= 0 && pedalIndex < PedalConstStrings.PedalID.Length)
            {
                Title = $"Serial Monitor - {PedalConstStrings.PedalID[pedalIndex]} (USB only)";
                TitleText.Text = Title;
            }
            if (_main_UI.Plugin.Settings.Serial_auto_clean)
            {
                Checkbox_Serial_Window_Auto_Remove_Serial_Text.IsChecked = true;
            }
            else
            {
                Checkbox_Serial_Window_Auto_Remove_Serial_Text.IsChecked = false;
            }

            if (_main_UI?.Plugin?._calculations != null)
            {
                string buffered = _main_UI.Plugin._calculations.GetPedalSerialLog(PedalIndex, DIYFFBPedalControlUI.MaxBridgeLogChars);
                if (!string.IsNullOrEmpty(buffered))
                {
                    TextBox_SerialMonitor.Text = buffered;
                    TextBox_SerialMonitor.ScrollToEnd();
                }
            }

            Closed += (sender, args) =>
            {
                if (_main_UI != null && _main_UI._serial_monitor_window == this)
                {
                    _main_UI._serial_monitor_window = null;
                }
            };
        }

        private void btn_Serial_Window_clear_Click(object sender, RoutedEventArgs e)
        {
            TextBox_SerialMonitor.Clear();
            _main_UI?.Plugin?._calculations?.ClearPedalSerialLog(PedalIndex);
        }

        private void btn_Serial_Window_export_Click(object sender, RoutedEventArgs e)
        {
            if (_main_UI == null) return;
            string deviceName = PedalIndex >= 0 && PedalIndex < PedalConstStrings.PedalID.Length
                ? PedalConstStrings.PedalID[PedalIndex]
                : $"Pedal{PedalIndex}";
            string title = PedalIndex >= 0 && PedalIndex < PedalConstStrings.PedalID.Length
                ? $"Export {PedalConstStrings.PedalID[PedalIndex]} Serial Logs"
                : "Export Pedal Serial Logs";
            _main_UI.ExportLogToFile(
                _main_UI.Plugin?._calculations?.GetPedalSerialLog(PedalIndex),
                TextBox_SerialMonitor.Text,
                deviceName,
                title);
        }

        private void Checkbox_Serial_Window_Auto_Remove_Serial_Text_Checked(object sender, RoutedEventArgs e)
        {
            _main_UI.Plugin.Settings.Serial_auto_clean = true;
        }

        private void Checkbox_Serial_Window_Auto_Remove_Serial_Text_Unchecked(object sender, RoutedEventArgs e)
        {
            _main_UI.Plugin.Settings.Serial_auto_clean = false;
        }

        private void HeaderBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed && e.OriginalSource is DependencyObject source)
            {
                // Avoid starting drag when clicking buttons or toggles
                var current = source;
                while (current != null && current != HeaderBar)
                {
                    if (current is Button || current is System.Windows.Controls.Primitives.ToggleButton)
                        return;
                    current = VisualTreeHelper.GetParent(current);
                }
                DragMove();
            }
        }

        private void btn_window_minimize_Click(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState.Minimized;
        }

        private void btn_window_close_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
