using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Navigation;

namespace DiyFfbPedal.UIFunction
{
    public partial class PedalDashboardCard : UserControl
    {
        private static readonly string[] PedalNames = { "Clutch", "Brake", "Throttle" };
        private static readonly string[] PedalBrushKeys = { "ClutchBrush", "BrakeBrush", "ThrottleBrush" };

        private static readonly Brush MutedTextBrush = CreateFrozenBrush(148, 163, 184);
        private static readonly Brush ConnectedBrush = CreateFrozenBrush(74, 222, 128);
        private static readonly Brush ConnectingBrush = CreateFrozenBrush(250, 204, 21);
        private static readonly Brush ErrorTextBrush = CreateFrozenBrush(255, 120, 120);
        private static readonly Brush ConnectedBadgeBg = CreateFrozenBrush(22, 58, 42);
        private static readonly Brush ConnectedBadgeBorder = CreateFrozenBrush(34, 197, 94);
        private static readonly Brush DefaultBadgeBg = CreateFrozenBrush(37, 44, 56);
        private static readonly Brush DefaultBadgeBorder = CreateFrozenBrush(54, 65, 84);

        private DIY_FFB_Pedal _plugin;
        private DIYFFBPedalControlUI _parent;
        private bool _isUpdating;
        private bool _comInitialized;
        private bool _detailsOpen;
        private bool _showUsbRowWhileWireless;

        public int PedalIndex { get; private set; }

        public event Action<int> EditRequested;
        public event Action<int, string> ToolRequested;
        public event Action<int> RemoveRequested;

        private static Brush CreateFrozenBrush(byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }

        public PedalDashboardCard()
        {
            InitializeComponent();
        }

        public void SetCompactMode(bool hideImages)
        {
            ImgCard.Visibility = hideImages ? Visibility.Collapsed : Visibility.Visible;
        }

        public void Initialize(DIY_FFB_Pedal plugin, DIYFFBPedalControlUI parent, int pedalIndex)
        {
            _plugin = plugin;
            _parent = parent;
            PedalIndex = Math.Max(0, Math.Min(2, pedalIndex));

            TxtPedalName.Text = PedalNames[PedalIndex];
            TxtAbsLabel.Text = PedalIndex == 2 ? "TC Effect" : "ABS Effect";

            if (TryFindResource(PedalBrushKeys[PedalIndex]) is Brush accentBrush)
            {
                TxtPedalName.Foreground = accentBrush;
                BarTravel.Foreground = accentBrush;
                BarForce.Foreground = accentBrush;
                BarJoystick.Foreground = accentBrush;
            }

            RefreshComPortList();
            RefreshTelemetry();
            RefreshSummary();
        }

        private static readonly string[] CardImageNames = { "clutch", "brake", "throttle" };
        private bool? _cardImageLit;

        // picture of the pedal set with this pedal highlighted; glowing while connected
        private void SetCardImage(bool lit)
        {
            if (_cardImageLit == lit && ImgCard.Source != null) return;
            _cardImageLit = lit;
            ImgCard.Source = DashboardCardImages.Get(CardImageNames[PedalIndex], lit);
        }

        public void RefreshTelemetry()
        {
            if (_plugin == null || _parent == null) return;

            int i = PedalIndex;
            CalculationVariables calc = _plugin._calculations;
            PedalStatus status = _plugin.PedalStatusInstance;

            bool isWirelessReady = calc?.pedalWirelessStatus != null && calc.pedalWirelessStatus.Length > i &&
                                   calc.pedalWirelessStatus[i] == WirelessConnectStateEnum.PEDAL_WIRELESS_IS_READY;
            bool isSerialReady = calc?.pedalSerialStatus != null && calc.pedalSerialStatus.Length > i &&
                                 calc.pedalSerialStatus[i] == ConnectStateEnum.PEDAL_IS_READY;
            bool isConnecting = !isWirelessReady && !isSerialReady && calc != null &&
                ((calc.pedalWirelessStatus != null && calc.pedalWirelessStatus.Length > i && calc.pedalWirelessStatus[i] != WirelessConnectStateEnum.PEDAL_DISCONNECT) ||
                 (calc.pedalSerialStatus != null && calc.pedalSerialStatus.Length > i && calc.pedalSerialStatus[i] != ConnectStateEnum.PEDAL_DISCONNECT));

            bool isConnected = isWirelessReady || isSerialReady || _parent.IsHomePedalConnected(i);
            SetCardImage(isConnected);
            string connText = isWirelessReady && isSerialReady
                ? "Connected (USB + Wireless)"
                : isWirelessReady
                ? "Connected (Wireless)"
                : (isSerialReady ? "Connected (USB)" : (isConnecting ? "Connecting..." : (isConnected ? "Connected" : "Disconnected")));

            TxtConnStatus.Text = connText;
            if (isConnected)
            {
                TxtConnStatus.Foreground = ConnectedBrush;
                BadgeConn.Background = ConnectedBadgeBg;
                BadgeConn.BorderBrush = ConnectedBadgeBorder;
            }
            else if (isConnecting)
            {
                TxtConnStatus.Foreground = ConnectingBrush;
                BadgeConn.Background = DefaultBadgeBg;
                BadgeConn.BorderBrush = DefaultBadgeBorder;
            }
            else
            {
                TxtConnStatus.Foreground = MutedTextBrush;
                BadgeConn.Background = DefaultBadgeBg;
                BadgeConn.BorderBrush = DefaultBadgeBorder;
            }

            double travelPct = status?.PedalTravelInPercent != null && status.PedalTravelInPercent.Length > i
                ? status.PedalTravelInPercent[i]
                : _parent.GetHomePedalPercent(i);
            travelPct = Math.Max(0.0, Math.Min(100.0, travelPct));

            double forcePct = status?.PedalForceInPercent != null && status.PedalForceInPercent.Length > i ? status.PedalForceInPercent[i] : 0.0;
            double forceKg = status?.PedalForceInKg != null && status.PedalForceInKg.Length > i ? status.PedalForceInKg[i] : 0.0;
            forcePct = Math.Max(0.0, Math.Min(100.0, forcePct));

            double angleDeg = status?.PedalAngleDeg != null && status.PedalAngleDeg.Length > i ? status.PedalAngleDeg[i] : 0.0;
            double joystickPct = Math.Max(0.0, Math.Min(100.0, _parent.GetHomePedalPercent(i)));

            TxtTravel.Text = string.Format("{0:0.0} %", travelPct);
            BarTravel.Value = travelPct;
            TxtForce.Text = string.Format("{0:0.0} kg ({1:0.0} %)", forceKg, forcePct);
            BarForce.Value = forcePct;
            TxtJoystick.Text = string.Format("{0:0.0} %", joystickPct);
            BarJoystick.Value = joystickPct;
            TxtAngle.Text = string.Format("{0:0.0}°", angleDeg);

            if (calc != null)
            {
                ServoLedIndicator.State servoLed = ServoLedIndicator.GetState(calc, i, isConnected);
                ServoLedIndicator.Apply(ServoPwrLed, ServoAlmLed, servoLed);
                TxtServoState.Text = ServoLedIndicator.GetText(calc, i, isConnected, servoLed);
                TxtServoState.Foreground = servoLed == ServoLedIndicator.State.Ok
                    ? ConnectedBrush
                    : (servoLed == ServoLedIndicator.State.Error ? ErrorTextBrush : MutedTextBrush);
            }
        }

        public void RefreshSummary()
        {
            if (_plugin == null || _parent == null) return;

            int i = PedalIndex;
            CalculationVariables calc = _plugin._calculations;
            DIYFFBPedalSettings settings = _plugin.Settings;

            _isUpdating = true;
            try
            {
                TxtDapProtocol.Text = Constants.pedalConfigPayload_version.ToString();

                string pedalVer = "No data";
                if (calc?.PedalFirmwareVersion != null && calc.PedalFirmwareVersion[i, 2] != 0)
                {
                    pedalVer = string.Format("{0}.{1}.{2:D2}",
                        calc.PedalFirmwareVersion[i, 0],
                        calc.PedalFirmwareVersion[i, 1],
                        calc.PedalFirmwareVersion[i, 2]);
                }
                TxtPedalVersion.Text = pedalVer;

                // Firmware hint: only when the pedal reports a version older than the plugin
                if (FirmwareVersionCheck.IsPedalOutdated(calc, i, out string pedalVerShort))
                {
                    RunFirmwareHint.Text = "⚠ Firmware " + pedalVerShort + " is older than the plugin – update";
                    TxtFirmwareHint.Visibility = Visibility.Visible;
                }
                else
                {
                    TxtFirmwareHint.Visibility = Visibility.Collapsed;
                }

                // COM Port & Connect Button
                if (!_comInitialized)
                {
                    RefreshComPortList();
                    _comInitialized = true;
                }
                string portName = _plugin._serialPort[i] != null ? _plugin._serialPort[i].PortName : null;
                if (!string.IsNullOrEmpty(portName) && CmbComPort.ItemsSource != null)
                {
                    CmbComPort.SelectedValue = portName;
                }
                bool serialOpen = _plugin._serialPort[i] != null && _plugin._serialPort[i].IsOpen;
                BtnConnect.Content = serialOpen ? "Disconnect" : "Connect";

                // Running wireless only: hide the USB row (a link brings it back)
                bool wirelessReady = calc?.pedalWirelessStatus != null && calc.pedalWirelessStatus.Length > i &&
                                     calc.pedalWirelessStatus[i] == WirelessConnectStateEnum.PEDAL_WIRELESS_IS_READY;
                if (!wirelessReady) _showUsbRowWhileWireless = false;
                bool hideUsbRow = wirelessReady && !serialOpen && !_showUsbRowWhileWireless;
                RowComPort.Visibility = hideUsbRow ? Visibility.Collapsed : Visibility.Visible;
                TxtWirelessOnly.Visibility = hideUsbRow ? Visibility.Visible : Visibility.Collapsed;

                // Config name & list
                string cfgEditing = calc?.ConfigEditing != null && calc.ConfigEditing.Length > i ? calc.ConfigEditing[i] : "";
                TxtConfigName.Text = PedalSaveStatus.Label(settings, calc, i);

                if (_plugin.ConfigService?.ConfigList != null)
                {
                    if (!ReferenceEquals(CmbConfig.ItemsSource, _plugin.ConfigService.ConfigList))
                    {
                        CmbConfig.ItemsSource = _plugin.ConfigService.ConfigList;
                    }
                    if (!string.IsNullOrEmpty(cfgEditing))
                    {
                        ConfigListItem matched = _plugin.ConfigService.ConfigList
                            .FirstOrDefault(x => string.Equals(x.FileName, cfgEditing, StringComparison.OrdinalIgnoreCase));
                        if (matched != null)
                        {
                            CmbConfig.SelectedValue = matched.FullPath;
                        }
                    }
                }

                // Quick Toggles
                TglAbs.IsChecked = settings?.ABS_enable_flag != null && settings.ABS_enable_flag.Length > i && settings.ABS_enable_flag[i] != 0;
                if (_parent.dap_config_st != null && _parent.dap_config_st.Length > i)
                {
                    TglBitePoint.IsChecked = _parent.dap_config_st[i].payloadPedalConfig_.BP_trigger != 0;
                    if (!TxtDebugFlags.IsFocused)
                    {
                        TxtDebugFlags.Text = _parent.dap_config_st[i].payloadPedalConfig_.debug_flags_0.ToString();
                    }
                }

                // Pedal Settings
                if (settings != null)
                {
                    int fps = settings.Pedal_action_fps != null && settings.Pedal_action_fps.Length > i ? (int)settings.Pedal_action_fps[i] : 30;
                    foreach (ComboBoxItem item in CmbUpdateRate.Items)
                    {
                        if (item.Tag != null && int.TryParse(item.Tag.ToString(), out int tagVal) && tagVal == fps)
                        {
                            CmbUpdateRate.SelectedItem = item;
                            break;
                        }
                    }
                    bool hidBridge = _plugin.BridgeHidService != null && _plugin.BridgeHidService.IsConnected;
                    CmbUpdateRate.IsEnabled = !hidBridge;
                    CmbUpdateRate.ToolTip = hidBridge
                        ? "Not used while the bridge is connected over USB HID (effects are sent on every update)."
                        : "Max. rate of effect packets to this pedal (USB serial / COM bridge). SimHub free is limited to ~10 Hz.";
                    TglAutoConnect.IsChecked = settings.auto_connect_flag != null && settings.auto_connect_flag.Length > i && settings.auto_connect_flag[i] != 0;
                    TglWireless.IsChecked = settings.Pedal_ESPNow_Sync_flag != null && settings.Pedal_ESPNow_Sync_flag.Length > i && settings.Pedal_ESPNow_Sync_flag[i];
                }
                if (calc?.dumpPedalToResponseFile != null && calc.dumpPedalToResponseFile.Length > i)
                {
                    TglTrace.IsChecked = calc.dumpPedalToResponseFile[i];
                }
            }
            finally
            {
                _isUpdating = false;
            }
        }

        public void RefreshComPortList(bool forceRefresh = false)
        {
            if (_plugin == null) return;
            _isUpdating = true;
            try
            {
                object prev = CmbComPort.SelectedValue;
                var ports = ComPortHelper.GetPresentPorts(forceRefresh: forceRefresh);
                var choices = new List<KeyValuePair<string, string>>();
                foreach (var port in ports)
                {
                    choices.Add(new KeyValuePair<string, string>(ComPortHelper.DisplayName(port), port.ComPortName));
                }
                if (choices.Count == 0)
                {
                    choices.Add(new KeyValuePair<string, string>("NA", "NA"));
                }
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

        private void CmbComPort_DropDownOpened(object sender, EventArgs e)
        {
            RefreshComPortList(forceRefresh: true);
        }


        private void CmbComPort_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isUpdating || _plugin == null) return;
            if (CmbComPort.SelectedValue is string portName && !string.IsNullOrEmpty(portName))
            {
                if (_plugin._serialPort[PedalIndex] != null && !_plugin._serialPort[PedalIndex].IsOpen)
                {
                    _plugin.Settings.selectedComPortNames[PedalIndex] = portName;
                    _plugin._serialPort[PedalIndex].PortName = portName;
                }
            }
        }

        private void BtnConnect_Click(object sender, RoutedEventArgs e)
        {
            if (_parent == null) return;
            _parent.TogglePedalSerialConnection((uint)PedalIndex);
            RefreshSummary();
            RefreshTelemetry();
        }

        private unsafe void CmbConfig_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isUpdating || _plugin == null || _parent == null) return;
            if (!(CmbConfig.SelectedItem is ConfigListItem matched) || !File.Exists(matched.FullPath)) return;

            string currentEditing = _plugin._calculations?.ConfigEditing != null && _plugin._calculations.ConfigEditing.Length > PedalIndex
                ? _plugin._calculations.ConfigEditing[PedalIndex]
                : "";
            bool isModified = _plugin._calculations?.IsModifiedConfigNotSave != null &&
                              _plugin._calculations.IsModifiedConfigNotSave.Length > PedalIndex &&
                              _plugin._calculations.IsModifiedConfigNotSave[PedalIndex];
            if (!isModified && string.Equals(matched.FileName, currentEditing, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            try
            {
                DAP_config_st cfg = _plugin.ConfigService.ReadConfig(matched.FullPath);
                if (_plugin.HardwareGuard != null)
                {
                    cfg = _plugin.HardwareGuard.Protect(PedalIndex, cfg, notify: false);
                }
                _parent.dap_config_st[PedalIndex] = cfg;
                _plugin.dap_config_st[PedalIndex] = cfg;
                _plugin.SendConfigWithoutSaveToEEPROM(cfg, (byte)PedalIndex);
                if (_plugin._calculations != null)
                {
                    _plugin._calculations.ConfigEditing[PedalIndex] = matched.FileName;
                    _plugin._calculations.IsModifiedConfigNotSave[PedalIndex] = false;
                }
                _plugin.ConfigLiveService?.BeginApplyConfig();
                _plugin.ConfigService?.UpdateConfigLabelDefaultAndEditing();
                if (_parent.indexOfSelectedPedal_u == (uint)PedalIndex)
                {
                    _parent.updateTheGuiFromConfig();
                }
                RefreshSummary();
            }
            catch (Exception ex)
            {
                _parent.TextBox2.Text = "Apply config failed: " + ex.Message;
            }
        }

        private void BtnEditConfig_Click(object sender, RoutedEventArgs e)
        {
            EditRequested?.Invoke(PedalIndex);
        }

        private void TglAbs_Changed(object sender, RoutedEventArgs e)
        {
            if (_isUpdating || _plugin == null || _parent == null) return;
            byte val = TglAbs.IsChecked == true ? (byte)1 : (byte)0;
            _plugin.Settings.ABS_enable_flag[PedalIndex] = val;
            _plugin.SavePluginSettings();
            if (_parent.indexOfSelectedPedal_u == (uint)PedalIndex)
            {
                _parent.updateTheGuiFromConfig();
            }
        }

        private unsafe void TglBitePoint_Changed(object sender, RoutedEventArgs e)
        {
            if (_isUpdating || _plugin == null || _parent == null) return;
            byte val = TglBitePoint.IsChecked == true ? (byte)1 : (byte)0;
            DAP_config_st cfg = _parent.dap_config_st[PedalIndex];
            if (cfg.payloadPedalConfig_.BP_trigger == val) return;
            cfg.payloadPedalConfig_.BP_trigger = val;
            _parent.dap_config_st[PedalIndex] = cfg;
            _plugin.dap_config_st[PedalIndex] = cfg;
            if (_plugin._calculations != null)
            {
                _plugin._calculations.IsModifiedConfigNotSave[PedalIndex] = true;
            }
            _plugin.ConfigLiveService?.BeginApplyConfig();
            if (_parent.indexOfSelectedPedal_u == (uint)PedalIndex)
            {
                _parent.updateTheGuiFromConfig();
            }
            RefreshSummary();
        }

        private void CmbUpdateRate_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isUpdating || _plugin == null) return;
            if (CmbUpdateRate.SelectedItem is ComboBoxItem item && item.Tag != null && byte.TryParse(item.Tag.ToString(), out byte fps))
            {
                _plugin.Settings.Pedal_action_fps[PedalIndex] = fps;
                _plugin.SavePluginSettings();
            }
        }

        private void TxtDebugFlags_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            e.Handled = Regex.IsMatch(e.Text, "[^0-9]+");
        }

        private void TxtDebugFlags_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                CommitDebugFlags();
                Keyboard.ClearFocus();
            }
        }

        private void TxtDebugFlags_Commit(object sender, RoutedEventArgs e)
        {
            CommitDebugFlags();
        }

        private unsafe void CommitDebugFlags()
        {
            if (_isUpdating || _plugin == null || _parent == null) return;
            if (byte.TryParse(TxtDebugFlags.Text, out byte dbg))
            {
                DAP_config_st cfg = _parent.dap_config_st[PedalIndex];
                if (cfg.payloadPedalConfig_.debug_flags_0 != dbg)
                {
                    cfg.payloadPedalConfig_.debug_flags_0 = dbg;
                    _parent.dap_config_st[PedalIndex] = cfg;
                    _plugin.dap_config_st[PedalIndex] = cfg;
                    _plugin.ConfigLiveService?.BeginApplyConfig();
                }
            }
        }

        private void TglAutoConnect_Changed(object sender, RoutedEventArgs e)
        {
            if (_isUpdating || _plugin == null) return;
            _plugin.Settings.auto_connect_flag[PedalIndex] = TglAutoConnect.IsChecked == true ? (byte)1 : (byte)0;
            _plugin.SavePluginSettings();
        }

        private void TglWireless_Changed(object sender, RoutedEventArgs e)
        {
            if (_isUpdating || _plugin == null) return;
            _plugin.Settings.Pedal_ESPNow_Sync_flag[PedalIndex] = TglWireless.IsChecked == true;
            _plugin.SavePluginSettings();
        }

        private void TglTrace_Changed(object sender, RoutedEventArgs e)
        {
            if (_isUpdating || _plugin == null) return;
            bool on = TglTrace.IsChecked == true;
            _plugin._calculations.dumpPedalToResponseFile[PedalIndex] = on;
            if (on)
            {
                _plugin._calculations.dumpPedalToResponseFile_clearFile[PedalIndex] = true;
            }
        }

        private void Hyperlink_RequestNavigate(object sender, RequestNavigateEventArgs e)
        {
            Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
            e.Handled = true;
        }

        private void ToggleDetails_Click(object sender, RoutedEventArgs e)
        {
            _detailsOpen = !_detailsOpen;
            Visibility v = _detailsOpen ? Visibility.Visible : Visibility.Collapsed;
            DetailsArea.Visibility = v;
            RunDetailsToggle.Text = _detailsOpen ? "▾ Hide details" : "▸ Details";
        }

        private void ShowUsbRow_Click(object sender, RoutedEventArgs e)
        {
            _showUsbRowWhileWireless = true;
            RefreshSummary();
        }

        private static void OpenMenuBelow(Button button, ContextMenu menu)
        {
            menu.PlacementTarget = button;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.IsOpen = true;
        }

        public void OpenFirmwareMenu() => OpenMenuBelow(BtnFirmware, FirmwareMenu);
        private void BtnFirmware_Click(object sender, RoutedEventArgs e) => OpenMenuBelow(BtnFirmware, FirmwareMenu);
        private void FirmwareHint_Click(object sender, RoutedEventArgs e) => OpenMenuBelow(BtnFirmware, FirmwareMenu);
        private void BtnMore_Click(object sender, RoutedEventArgs e) => OpenMenuBelow(BtnMore, MoreMenu);

        private void BtnRestart_Click(object sender, RoutedEventArgs e) => ToolRequested?.Invoke(PedalIndex, "restart");
        private void BtnSerialLogs_Click(object sender, RoutedEventArgs e) => ToolRequested?.Invoke(PedalIndex, "logs");
        private void MenuPedalInfo_Click(object sender, RoutedEventArgs e) => ToolRequested?.Invoke(PedalIndex, "info");
        private void MenuBootloader_Click(object sender, RoutedEventArgs e) => ToolRequested?.Invoke(PedalIndex, "bootloader");
        private void MenuWifiUpdate_Click(object sender, RoutedEventArgs e) => ToolRequested?.Invoke(PedalIndex, "ota");
        private void MenuUsbFlash_Click(object sender, RoutedEventArgs e) => ToolRequested?.Invoke(PedalIndex, "usb");
        private void MenuRemovePedal_Click(object sender, RoutedEventArgs e) => RemoveRequested?.Invoke(PedalIndex);
    }

    /// <summary>Compares firmware versions reported by pedals / bridge with the plugin version.</summary>
    internal static class FirmwareVersionCheck
    {
        private static int[] _plugin;

        private static int[] PluginVersion
        {
            get
            {
                if (_plugin == null)
                {
                    var parts = (Constants.pluginVersion ?? "").Split('.');
                    var v = new int[3];
                    for (int k = 0; k < 3 && k < parts.Length; k++) int.TryParse(parts[k], out v[k]);
                    _plugin = v;
                }
                return _plugin;
            }
        }

        public static string Format(int a, int b, int c) => string.Format("{0}.{1}.{2:D2}", a, b, c);

        /// <summary>True when (a,b,c) is known (c != 0) and older than the plugin version.</summary>
        public static bool IsOlder(int a, int b, int c)
        {
            if (c == 0) return false;
            int[] p = PluginVersion;
            if (p[0] == 0) return false;
            if (a != p[0]) return a < p[0];
            if (b != p[1]) return b < p[1];
            return c < p[2];
        }

        public static bool IsPedalOutdated(CalculationVariables calc, int i, out string version)
        {
            version = null;
            if (calc?.PedalFirmwareVersion == null || i < 0 || i > 2) return false;
            int a = calc.PedalFirmwareVersion[i, 0], b = calc.PedalFirmwareVersion[i, 1], c = calc.PedalFirmwareVersion[i, 2];
            if (!IsOlder(a, b, c)) return false;
            version = Format(a, b, c);
            return true;
        }

        public static bool IsBridgeOutdated(CalculationVariables calc, out string version)
        {
            version = null;
            if (calc?.BridgeFirmwareVersion == null || calc.BridgeFirmwareVersion.Length < 3) return false;
            int a = calc.BridgeFirmwareVersion[0], b = calc.BridgeFirmwareVersion[1], c = calc.BridgeFirmwareVersion[2];
            if (!IsOlder(a, b, c)) return false;
            version = Format(a, b, c);
            return true;
        }
    }

    /// <summary>
    /// Which config a pedal has saved (EEPROM, starts with it also without SimHub) compared with the config it runs.
    /// The saved name is what the plugin last wrote with 'Save to pedal'; it is cleared when the pedal reports
    /// its built-in default config on connect.
    /// </summary>
    internal static class PedalSaveStatus
    {
        public static string SavedOnPedal(DIYFFBPedalSettings settings, int i) =>
            settings?.DefaultConfig != null && i >= 0 && settings.DefaultConfig.Length > i ? settings.DefaultConfig[i] ?? "" : "";

        public static string Running(CalculationVariables calc, int i) =>
            calc?.ConfigEditing != null && i >= 0 && calc.ConfigEditing.Length > i ? calc.ConfigEditing[i] ?? "" : "";

        public static bool Modified(CalculationVariables calc, int i) =>
            calc?.IsModifiedConfigNotSave != null && i >= 0 && calc.IsModifiedConfigNotSave.Length > i && calc.IsModifiedConfigNotSave[i];

        public static bool NothingSaved(DIYFFBPedalSettings settings, int i) => string.IsNullOrEmpty(SavedOnPedal(settings, i));

        /// <summary>The running config is a saved file without changes and exactly the one saved on the pedal.</summary>
        public static bool RunningIsSaved(DIYFFBPedalSettings settings, CalculationVariables calc, int i)
        {
            string running = Running(calc, i);
            return !string.IsNullOrEmpty(running) && !Modified(calc, i) &&
                   string.Equals(running, SavedOnPedal(settings, i), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Config label: name, '*' for unsaved changes, and what is saved on the pedal.</summary>
        public static string Label(DIYFFBPedalSettings settings, CalculationVariables calc, int i)
        {
            string running = Running(calc, i);
            string saved = SavedOnPedal(settings, i);
            bool modified = Modified(calc, i);
            string text = (string.IsNullOrEmpty(running) ? "-" : running) + (modified ? " *" : "");
            if (string.IsNullOrEmpty(saved)) return text + " · not saved on pedal";
            if (string.Equals(running, saved, StringComparison.OrdinalIgnoreCase)) return modified ? text : text + " (on pedal)";
            return text + " · on pedal: " + saved;
        }
    }
}
