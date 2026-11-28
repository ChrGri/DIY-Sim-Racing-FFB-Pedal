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
using System.Windows.Navigation;
using System.Windows.Shapes;
using WoteverCommon;
using WoteverLocalization;

namespace DiyFfbPedal.UIFunction
{
    /// <summary>
    /// InfoSection_System.xaml 的互動邏輯
    /// </summary>
    public partial class InfoSection_System : UserControl
    {
        private static readonly string[] ShortPedalNames = { "C", "B", "T" };
        private int _hidRateRotateStep;

        public InfoSection_System()
        {
            InitializeComponent();
        }
        public static readonly DependencyProperty Cauculation_Property = DependencyProperty.Register(
            nameof(calculation),
            typeof(CalculationVariables),
            typeof(InfoSection_System),
            new FrameworkPropertyMetadata(new CalculationVariables(), FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnCalculationChanged));

        public CalculationVariables calculation
        {
            get => (CalculationVariables)GetValue(Cauculation_Property);
            set
            {
                SetValue(Cauculation_Property, value);
                updateUI();
            }
        }

        public static readonly DependencyProperty Settings_Property = DependencyProperty.Register(
            nameof(Settings),
            typeof(DIYFFBPedalSettings),
            typeof(InfoSection_System),
            new FrameworkPropertyMetadata(new DIYFFBPedalSettings(), FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnSettingsChanged));

        public DIYFFBPedalSettings Settings
        {
            get => (DIYFFBPedalSettings)GetValue(Settings_Property);
            set
            {
                SetValue(Settings_Property, value);
                updateUI();
            }
        }
        private static void OnCalculationChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var control = d as InfoSection_System;
            if (control != null && e.NewValue is CalculationVariables newData)
            {
                try
                {
                    control.updateUI();
                }
                catch
                {

                }
            }
        }
        private static void OnSettingsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var control = d as InfoSection_System;
            if (control != null && e.NewValue is DIYFFBPedalSettings newData)
            {
                try
                {
                    control.updateUI();
                }
                catch
                {
                }
            }

        }
        public void RefreshUI()
        {
            _hidRateRotateStep++;
            updateUI();
        }

        private void updateUI()
        { 
            if(info_label_system!=null) info_label_system.Content= SLoc.GetValue("DIYFFBPedalPlugin_TextBridgeId", "Bridge") + ":\n" + SLoc.GetValue("DIYFFBPedalPlugin_TextLabelDAPVersion", "Protocol Version") + ":\n" + SLoc.GetValue("DIYFFBPedalPlugin_TextLabelPluginVersion", "Plugin Version") + ":\n" + SLoc.GetValue("DIYFFBPedalPlugin_TextLabelBridgeVersion", "Bridge Version") + ":\n" + SLoc.GetValue("DIYFFBPedalPlugin_TextLabelHidRate", "HID In/Out") + ":";
            if (calculation != null)
            {
                calculation.SystemStatusString = "Waiting...";
                calculation.SystemStatusString = PedalConstStrings.BridgeConnectState[(int)calculation.bridgeConnectionStatus];
                calculation.SystemStatusString += "\n" + Constants.pedalConfigPayload_version + "\n" + Constants.pluginVersion;
                if (calculation.BridgeFirmwareVersion[2] != 0)
                {
                    calculation.SystemStatusString += "\n" + calculation.BridgeFirmwareVersion[0] + "." + calculation.BridgeFirmwareVersion[1] + ".";
                    if (calculation.BridgeFirmwareVersion[2] < 10)
                    {
                        calculation.SystemStatusString += "0" + calculation.BridgeFirmwareVersion[2];
                    }
                    else
                    {
                        calculation.SystemStatusString += "" + calculation.BridgeFirmwareVersion[2];
                    }
                }
                else
                {
                    calculation.SystemStatusString += "\nNo Data";
                }
                string hidRateText = FormatRotatingPedalHidRate();
                calculation.SystemStatusString += $"\n{hidRateText}";
                if (info_label_2_system != null) info_label_2_system.Content = calculation.SystemStatusString;
            }
            
        }

        private string FormatRotatingPedalHidRate()
        {
            if (calculation == null) return "0 / 0 Hz";

            int[] connected = new int[3];
            int connectedCount = 0;
            for (int i = 0; i < 3; i++)
            {
                bool isSyncEnabled = Settings == null || Settings.Pedal_ESPNow_Sync_flag == null || Settings.Pedal_ESPNow_Sync_flag[i];
                bool isConnected = calculation.pedalWirelessStatus[i] == WirelessConnectStateEnum.PEDAL_WIRELESS_IS_READY
                    || calculation.pedalWirelessStatus[i] == WirelessConnectStateEnum.PEDAL_GET_BASIC_PACKETS_OVER_ESPNOW
                    || calculation.PedalHidRxRateHz[i] > 0;
                if (isSyncEnabled && isConnected)
                {
                    connected[connectedCount++] = i;
                }
            }

            if (connectedCount == 0)
            {
                return $"{calculation.HidRxRateHz} / {calculation.HidTxRateHz} Hz";
            }

            int idx = connected[_hidRateRotateStep % connectedCount];
            return $"{ShortPedalNames[idx]}: {calculation.PedalHidRxRateHz[idx]} / {calculation.PedalHidTxRateHz[idx]} Hz";
        }
    }
}
