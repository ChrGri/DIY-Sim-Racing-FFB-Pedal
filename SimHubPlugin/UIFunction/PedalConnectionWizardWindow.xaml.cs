using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DiyFfbPedal.UIFunction
{
    public partial class PedalConnectionWizardWindow : Window
    {
        private const int BridgeRoleId = -1;
        private static readonly string[] PedalNames = { "Clutch", "Brake", "Throttle" };
        private static readonly int[] DisplayOrder = { 1, 2, 0 }; // Brake, Throttle, Clutch

        private readonly DIY_FFB_Pedal _plugin;
        private readonly DIYFFBPedalControlUI _parent;

        public bool OpenWirelessTabRequested { get; private set; }

        public PedalConnectionWizardWindow(DIY_FFB_Pedal plugin, DIYFFBPedalControlUI parent)
        {
            _plugin = plugin;
            _parent = parent;
            InitializeComponent();
            PopulatePedalRoles();
            RefreshComPorts();
            UpdateBridgeStatus();
        }

        private void PopulatePedalRoles()
        {
            CmbPedalRole.Items.Clear();
            int firstUnregisteredIdx = -1;
            int idx = 0;
            foreach (int pedalId in DisplayOrder)
            {
                bool registered = _plugin?.Settings?.PedalRegistered != null &&
                                  _plugin.Settings.PedalRegistered.Length > pedalId &&
                                  _plugin.Settings.PedalRegistered[pedalId];
                string label = registered ? $"{PedalNames[pedalId]} (Already registered)" : PedalNames[pedalId];
                CmbPedalRole.Items.Add(new ComboBoxItem { Content = label, Tag = pedalId });
                if (!registered && firstUnregisteredIdx < 0) firstUnregisteredIdx = idx;
                idx++;
            }
            bool bridgeRegistered = _plugin?.Settings != null && _plugin.Settings.BridgeRegistered;
            string bridgeLabel = bridgeRegistered ? "Bridge (Already registered)" : "Bridge (ESP-NOW)";
            CmbPedalRole.Items.Add(new ComboBoxItem { Content = bridgeLabel, Tag = BridgeRoleId, IsEnabled = !bridgeRegistered });
            if (!bridgeRegistered && firstUnregisteredIdx < 0) firstUnregisteredIdx = idx;
            CmbPedalRole.SelectedIndex = firstUnregisteredIdx >= 0 ? firstUnregisteredIdx : 0;
        }

        private void RefreshComPorts()
        {
            object prev = CmbComPort.SelectedValue;
            var ports = ComPortHelper.GetPresentPorts(forceRefresh: true);
            var list = new List<KeyValuePair<string, string>>();
            foreach (var p in ports)
            {
                list.Add(new KeyValuePair<string, string>(ComPortHelper.DisplayName(p), p.ComPortName));
            }
            if (list.Count == 0)
            {
                list.Add(new KeyValuePair<string, string>("No COM ports found", ""));
            }
            CmbComPort.ItemsSource = list;
            if (prev != null) CmbComPort.SelectedValue = prev;
            if (CmbComPort.SelectedIndex < 0 && list.Count > 0) CmbComPort.SelectedIndex = 0;
        }

        private void UpdateBridgeStatus()
        {
            bool bridgeConnected = _plugin != null &&
                                   ((_plugin.ESPsync_serialPort != null && _plugin.ESPsync_serialPort.IsOpen) ||
                                    (_plugin.BridgeHidService != null && _plugin.BridgeHidService.IsConnected));
            TxtBridgeStatus.Text = bridgeConnected ? "Bridge status: Connected" : "Bridge status: Disconnected (connect bridge in SYSTEM)";
            TxtBridgeStatus.Foreground = bridgeConnected ? Brushes.LightGreen : new SolidColorBrush(Color.FromRgb(251, 191, 36));
        }

        private void CmbPedalRole_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_plugin?.Settings == null) return;
            if (!(CmbPedalRole.SelectedItem is ComboBoxItem item) || item.Tag == null) return;
            int roleId = (int)item.Tag;

            if (roleId == BridgeRoleId)
            {
                if (BorderConnectionMethod != null) BorderConnectionMethod.Visibility = Visibility.Collapsed;
                RbUsb.IsChecked = true;
                if (TxtUsbPrompt != null) TxtUsbPrompt.Text = "Select the ESP-NOW bridge's USB COM port (optional if using HID or connecting later).";
                if (ChkAutoConnect != null)
                {
                    ChkAutoConnect.Content = "Auto-connect bridge on startup";
                    ChkAutoConnect.IsChecked = _plugin.Settings.IsBridgeAutoConnect;
                }
                if (BtnConfirm != null) BtnConfirm.Content = "Add Bridge";
                return;
            }

            if (roleId < 0 || roleId > 2) return;
            if (BorderConnectionMethod != null) BorderConnectionMethod.Visibility = Visibility.Visible;
            if (TxtUsbPrompt != null) TxtUsbPrompt.Text = "For first-time connection, select the pedal's USB COM port.";
            if (ChkAutoConnect != null)
            {
                ChkAutoConnect.Content = "Auto-connect this pedal on startup";
                ChkAutoConnect.IsChecked = true;
            }

            bool wireless = _plugin.Settings.Pedal_ESPNow_Sync_flag != null && _plugin.Settings.Pedal_ESPNow_Sync_flag[roleId];
            RbWireless.IsChecked = wireless;
            RbUsb.IsChecked = !wireless;
            UpdateConfirmButtonText();
        }

        private void ConnectionMode_Changed(object sender, RoutedEventArgs e)
        {
            if (PanelUsb == null || PanelWireless == null || BtnConfirm == null) return;
            bool isUsb = RbUsb.IsChecked == true;
            PanelUsb.Visibility = isUsb ? Visibility.Visible : Visibility.Collapsed;
            PanelWireless.Visibility = isUsb ? Visibility.Collapsed : Visibility.Visible;
            UpdateConfirmButtonText();
        }

        private void UpdateConfirmButtonText()
        {
            if (BtnConfirm == null) return;
            if (CmbPedalRole?.SelectedItem is ComboBoxItem item && item.Tag is int roleId && roleId == BridgeRoleId)
            {
                BtnConfirm.Content = "Add Bridge";
                return;
            }
            bool isUsb = RbUsb.IsChecked == true;
            BtnConfirm.Content = isUsb ? "Connect & Add Pedal" : "Enable Wireless & Add Pedal";
        }

        private void CmbComPort_DropDownOpened(object sender, EventArgs e) => RefreshComPorts();
        private void BtnRefreshPorts_Click(object sender, RoutedEventArgs e) => RefreshComPorts();

        private void BtnUsbFlash_Click(object sender, RoutedEventArgs e)
        {
            if (_plugin == null) return;
            var flasher = new FirmwareFlasherWindow(_plugin) { Owner = this };
            flasher.ShowDialog();
            RefreshComPorts();
        }

        private void BtnOpenWireless_Click(object sender, RoutedEventArgs e)
        {
            OpenWirelessTabRequested = true;
            DialogResult = false;
            Close();
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void BtnConfirm_Click(object sender, RoutedEventArgs e)
        {
            if (_plugin?.Settings == null || _parent == null) return;
            if (!(CmbPedalRole.SelectedItem is ComboBoxItem item) || item.Tag == null) return;
            int roleId = (int)item.Tag;

            if (roleId == BridgeRoleId)
            {
                if (_plugin.Settings.BridgeRegistered) return;
                _plugin.Settings.BridgeRegistered = true;
                _plugin.Settings.BridgeRegistered_migrated = true;
                _plugin.Settings.IsBridgeAutoConnect = ChkAutoConnect.IsChecked == true;
                string port = CmbComPort.SelectedValue as string;
                if (!string.IsNullOrWhiteSpace(port))
                {
                    _parent.SelectBridgePort(port);
                    if (_plugin.ESPsync_serialPort != null && !_plugin.ESPsync_serialPort.IsOpen)
                    {
                        _parent.ToggleBridgeConnection();
                    }
                }
                _plugin.SavePluginSettings();
                DialogResult = true;
                Close();
                return;
            }

            int pedalId = roleId;
            if (pedalId < 0 || pedalId > 2) return;

            if (_plugin.Settings.PedalRegistered == null || _plugin.Settings.PedalRegistered.Length < 3)
            {
                _plugin.Settings.PedalRegistered = new bool[3];
            }

            if (RbUsb.IsChecked == true)
            {
                string port = CmbComPort.SelectedValue as string;
                if (string.IsNullOrWhiteSpace(port))
                {
                    MessageBox.Show("Please select a COM port for the pedal.", "Pedal Connection Wizard", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                _plugin.Settings.Pedal_ESPNow_Sync_flag[pedalId] = false;
                _plugin.Settings.auto_connect_flag[pedalId] = ChkAutoConnect.IsChecked == true ? (byte)1 : (byte)0;
                _plugin.Settings.PedalRegistered[pedalId] = true;
                _plugin.Settings.PedalRegistered_migrated = true;
                _plugin.SavePluginSettings();
                _parent.ConnectPedalSerial(pedalId, port);
            }
            else
            {
                _plugin.Settings.Pedal_ESPNow_Sync_flag[pedalId] = true;
                _plugin.Settings.PedalRegistered[pedalId] = true;
                _plugin.Settings.PedalRegistered_migrated = true;
                _plugin.SavePluginSettings();
                _plugin.SendBridgeWirelessSyncConfig();
            }

            DialogResult = true;
            Close();
        }
    }
}
