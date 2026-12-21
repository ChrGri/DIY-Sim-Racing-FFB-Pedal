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
            string pedalName = PedalIndex >= 0 && PedalIndex < PedalConstStrings.PedalID.Length
                ? PedalConstStrings.PedalID[PedalIndex].ToLowerInvariant()
                : $"pedal{PedalIndex}";
            string title = PedalIndex >= 0 && PedalIndex < PedalConstStrings.PedalID.Length
                ? $"Export {PedalConstStrings.PedalID[PedalIndex]} Serial Logs"
                : "Export Pedal Serial Logs";
            _main_UI.ExportLogToFile(
                _main_UI.Plugin?._calculations?.GetPedalSerialLog(PedalIndex),
                TextBox_SerialMonitor.Text,
                $"pedal_{pedalName}_log",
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

        private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            StackPanel_UI.Width = this.Width;
            StackPanel_UI.Height = this.Height - 12;
            TextBox_SerialMonitor.Height = this.Height - 47;
            TextBox_SerialMonitor.Width = this.Width - 7;

        }
    }
}
