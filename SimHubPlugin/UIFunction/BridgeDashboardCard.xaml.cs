using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DiyFfbPedal.UIFunction
{
    /// <summary>
    /// HOME card of the ESP-NOW bridge: status, connection, wireless overview and bridge tools.
    /// "Edit" opens the Bridge Editor (wireless channel / MAC pairing).
    /// </summary>
    public partial class BridgeDashboardCard : UserControl
    {
        private static readonly Brush MutedTextBrush = CreateFrozenBrush(148, 163, 184);
        private static readonly Brush ValueBrush = CreateFrozenBrush(226, 232, 240);
        private static readonly Brush ConnectedBrush = CreateFrozenBrush(74, 222, 128);
        private static readonly Brush ConnectingBrush = CreateFrozenBrush(250, 204, 21);
        private static readonly Brush ConnectedBadgeBg = CreateFrozenBrush(22, 58, 42);
        private static readonly Brush ConnectedBadgeBorder = CreateFrozenBrush(34, 197, 94);
        private static readonly Brush DefaultBadgeBg = CreateFrozenBrush(37, 44, 56);
        private static readonly Brush DefaultBadgeBorder = CreateFrozenBrush(54, 65, 84);

        private static readonly string[] ShortPedalNames = { "C", "B", "T" };

        private DIY_FFB_Pedal _plugin;
        private DIYFFBPedalControlUI _parent;
        private bool _isUpdating;
        private bool _comInitialized;
        private int _hidRateRotateStep;
        private bool _detailsOpen;

        public event Action EditRequested;
        public event Action ExperimentalEditRequested;
        public event Action<string> ToolRequested;
        public event Action RemoveRequested;

        private static Brush CreateFrozenBrush(byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }

        public BridgeDashboardCard()
        {
            InitializeComponent();
        }

        public void Initialize(DIY_FFB_Pedal plugin, DIYFFBPedalControlUI parent)
        {
            _plugin = plugin;
            _parent = parent;
            RefreshSummary();
        }

        public void SetCompactMode(bool hideImages)
        {
            ImgCard.Visibility = hideImages ? Visibility.Collapsed : Visibility.Visible;
        }

        public void RefreshSummary()
        {
            if (_plugin == null || _plugin.Settings == null) return;
            CalculationVariables calc = _plugin._calculations;
            DIYFFBPedalSettings settings = _plugin.Settings;

            _isUpdating = true;
            try
            {
                // Status badge
                BridgeConnectStateEnum state = calc != null ? calc.bridgeConnectionStatus : BridgeConnectStateEnum.BRIDGE_DISCONNECT;
                int stateIdx = Math.Max(0, Math.Min(PedalConstStrings.BridgeConnectState.Length - 1, (int)state));
                TxtConnStatus.Text = PedalConstStrings.BridgeConnectState[stateIdx];
                ImgCard.Source = DashboardCardImages.Get("bridge", state == BridgeConnectStateEnum.BRIDGE_IS_READY);
                if (state == BridgeConnectStateEnum.BRIDGE_IS_READY)
                {
                    TxtConnStatus.Foreground = ConnectedBrush;
                    BadgeConn.Background = ConnectedBadgeBg;
                    BadgeConn.BorderBrush = ConnectedBadgeBorder;
                }
                else
                {
                    TxtConnStatus.Foreground = state == BridgeConnectStateEnum.BRIDGE_ENTRY_CONNECT ? ConnectingBrush : MutedTextBrush;
                    BadgeConn.Background = DefaultBadgeBg;
                    BadgeConn.BorderBrush = DefaultBadgeBorder;
                }

                // Versions & HID rate
                string bridgeVer = "No data";
                if (calc?.BridgeFirmwareVersion != null && calc.BridgeFirmwareVersion.Length > 2 && calc.BridgeFirmwareVersion[2] != 0)
                {
                    bridgeVer = string.Format("{0}.{1}.{2:D2}", calc.BridgeFirmwareVersion[0], calc.BridgeFirmwareVersion[1], calc.BridgeFirmwareVersion[2]);
                }
                TxtProtocolVersion.Text = Constants.pedalConfigPayload_version.ToString();
                TxtBridgeVersion.Text = bridgeVer;
                if (FirmwareVersionCheck.IsBridgeOutdated(calc, out string bridgeVerShort))
                {
                    RunFirmwareHint.Text = "⚠ Firmware " + bridgeVerShort + " is older than the plugin – update";
                    TxtFirmwareHint.Visibility = Visibility.Visible;
                }
                else
                {
                    TxtFirmwareHint.Visibility = Visibility.Collapsed;
                }
                _hidRateRotateStep++;
                TxtHidRate.Text = FormatRotatingPedalHidRate(calc, settings);

                // Connection: standard bridge = USB HID (automatic); Fanatec/Pico bridge = serial COM port
                bool serialBridge = settings.IsFanatecAndPicoSupport;
                bool serialOpen = _plugin.ESPsync_serialPort != null && _plugin.ESPsync_serialPort.IsOpen;
                RowComPort.Visibility = serialBridge ? Visibility.Visible : Visibility.Collapsed;
                TglFanatecOrPico.IsChecked = serialBridge;
                TglAutoConnect.IsEnabled = serialBridge;
                TglAutoConnect.IsChecked = serialBridge && settings.IsBridgeAutoConnect;
                TxtConnectionType.Text = serialBridge
                    ? (serialOpen ? "Serial " + _plugin.ESPsync_serialPort.PortName : "Serial (COM)")
                    : "USB (automatic)";
                if (serialBridge)
                {
                    if (!_comInitialized)
                    {
                        RefreshComPortList(false);
                        _comInitialized = true;
                    }
                    string port = _plugin.ESPsync_serialPort != null ? _plugin.ESPsync_serialPort.PortName : null;
                    if (!string.IsNullOrEmpty(port) && CmbComPort.ItemsSource != null) CmbComPort.SelectedValue = port;
                    BtnConnect.Content = serialOpen ? "Disconnect" : "Connect";
                }
                else
                {
                    BtnConnect.Content = "Connect";
                }

                // Wireless overview
                TxtWifiChannel.Text = settings.ActiveWifiChannel >= 1 && settings.ActiveWifiChannel <= 14
                    ? "Ch " + settings.ActiveWifiChannel
                    : "-";
                SetWireless(TxtWirelessClutch, settings, calc, 0);
                SetWireless(TxtWirelessBrake, settings, calc, 1);
                SetWireless(TxtWirelessThrottle, settings, calc, 2);
            }
            finally
            {
                _isUpdating = false;
            }
        }

        private static void SetWireless(TextBlock target, DIYFFBPedalSettings settings, CalculationVariables calc, int i)
        {
            bool enabled = settings.Pedal_ESPNow_Sync_flag != null && settings.Pedal_ESPNow_Sync_flag.Length > i && settings.Pedal_ESPNow_Sync_flag[i];
            bool ready = calc?.pedalWirelessStatus != null && calc.pedalWirelessStatus.Length > i &&
                         calc.pedalWirelessStatus[i] == WirelessConnectStateEnum.PEDAL_WIRELESS_IS_READY;
            if (ready)
            {
                target.Text = "Connected";
                target.Foreground = ConnectedBrush;
            }
            else
            {
                target.Text = enabled ? "Wireless on" : "Off";
                target.Foreground = enabled ? ValueBrush : MutedTextBrush;
            }
        }

        private void RefreshComPortList(bool forceRefresh)
        {
            _isUpdating = true;
            try
            {
                object prev = CmbComPort.SelectedValue;
                var choices = new List<KeyValuePair<string, string>>();
                foreach (var port in ComPortHelper.GetPresentPorts(forceRefresh: forceRefresh))
                {
                    choices.Add(new KeyValuePair<string, string>(ComPortHelper.DisplayName(port), port.ComPortName));
                }
                if (choices.Count == 0) choices.Add(new KeyValuePair<string, string>("No ports found", "NA"));
                CmbComPort.DisplayMemberPath = "Key";
                CmbComPort.SelectedValuePath = "Value";
                CmbComPort.ItemsSource = choices;
                if (prev != null) CmbComPort.SelectedValue = prev;
            }
            finally
            {
                _isUpdating = false;
            }
        }

        private void CmbComPort_DropDownOpened(object sender, EventArgs e) => RefreshComPortList(true);

        private void CmbComPort_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isUpdating || _parent == null) return;
            if (CmbComPort.SelectedValue is string port) _parent.SelectBridgePort(port);
        }

        private void BtnConnect_Click(object sender, RoutedEventArgs e)
        {
            if (_parent == null) return;
            _parent.ToggleBridgeConnection();
            RefreshSummary();
        }

        private string FormatRotatingPedalHidRate(CalculationVariables calc, DIYFFBPedalSettings settings)
        {
            if (calc == null) return "0 / 0 Hz";

            int[] connected = new int[3];
            int connectedCount = 0;
            for (int i = 0; i < 3; i++)
            {
                bool isSyncEnabled = settings == null || settings.Pedal_ESPNow_Sync_flag == null || settings.Pedal_ESPNow_Sync_flag[i];
                bool isConnected = calc.pedalWirelessStatus[i] == WirelessConnectStateEnum.PEDAL_WIRELESS_IS_READY
                    || calc.pedalWirelessStatus[i] == WirelessConnectStateEnum.PEDAL_GET_BASIC_PACKETS_OVER_ESPNOW
                    || calc.PedalHidRxRateHz[i] > 0;
                if (isSyncEnabled && isConnected)
                {
                    connected[connectedCount++] = i;
                }
            }

            if (connectedCount == 0)
            {
                return $"{calc.HidRxRateHz} / {calc.HidTxRateHz} Hz";
            }

            int idx = connected[_hidRateRotateStep % connectedCount];
            return $"{ShortPedalNames[idx]}: {calc.PedalHidRxRateHz[idx]} / {calc.PedalHidTxRateHz[idx]} Hz";
        }

        private void TglFanatecOrPico_Changed(object sender, RoutedEventArgs e)
        {
            if (_isUpdating || _plugin?.Settings == null) return;
            bool enabled = TglFanatecOrPico.IsChecked == true;
            _plugin.Settings.IsFanatecAndPicoSupport = enabled;
            if (!enabled)
            {
                _plugin.Settings.IsBridgeAutoConnect = false;
            }
            _plugin.SavePluginSettings();
            RefreshSummary();
        }

        private void TglAutoConnect_Changed(object sender, RoutedEventArgs e)
        {
            if (_isUpdating || _plugin?.Settings == null) return;
            _plugin.Settings.IsBridgeAutoConnect = TglAutoConnect.IsChecked == true;
            _plugin.SavePluginSettings();
        }

        private void ToggleDetails_Click(object sender, RoutedEventArgs e)
        {
            _detailsOpen = !_detailsOpen;
            Visibility v = _detailsOpen ? Visibility.Visible : Visibility.Collapsed;
            DetailsArea.Visibility = v;
            RunDetailsToggle.Text = _detailsOpen ? "▾ Hide details" : "▸ Details";
        }

        private void BtnMore_Click(object sender, RoutedEventArgs e)
        {
            MoreMenu.PlacementTarget = BtnMore;
            MoreMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            MoreMenu.IsOpen = true;
        }

        private void BtnEdit_Click(object sender, RoutedEventArgs e) => EditRequested?.Invoke();
        private void BtnEdit_RightClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            e.Handled = true;
            ExperimentalEditRequested?.Invoke();
        }
        private void BtnRestart_Click(object sender, RoutedEventArgs e) => ToolRequested?.Invoke("restart");
        private void BtnLogs_Click(object sender, RoutedEventArgs e) => ToolRequested?.Invoke("logs");
        private void BtnUsbFlash_Click(object sender, RoutedEventArgs e) => ToolRequested?.Invoke("usb");
        private void BtnRemove_Click(object sender, RoutedEventArgs e) => RemoveRequested?.Invoke();
    }
}
