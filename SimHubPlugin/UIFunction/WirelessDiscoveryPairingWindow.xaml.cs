using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace DiyFfbPedal.UIFunction
{
    public class DiscoveryCandidateRow : INotifyPropertyChanged
    {
        private int _candidateIndex;
        private string _macAddress = "";
        private int _rssi;
        private int _assignedRoleIndex; // 0=Unassigned, 1=Clutch(0), 2=Brake(1), 3=Throttle(2)

        public int CandidateIndex { get => _candidateIndex; set { _candidateIndex = value; OnPropertyChanged(); } }
        public string MacAddress { get => _macAddress; set { _macAddress = value; OnPropertyChanged(); } }
        public int Rssi { get => _rssi; set { _rssi = value; OnPropertyChanged(); OnPropertyChanged(nameof(RssiText)); } }
        public string RssiText => $"{_rssi} dBm";
        public int AssignedRoleIndex { get => _assignedRoleIndex; set { _assignedRoleIndex = value; OnPropertyChanged(); } }

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string name = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }

    /// <summary>
    /// Isolated experimental window for Bridge-initiated silent wireless pairing.
    /// Launched via right-click on HOME -> Bridge -> Edit so legacy USB pairing stays untouched.
    /// </summary>
    public partial class WirelessDiscoveryPairingWindow : Window
    {
        private static readonly Regex CandidateRegex = new Regex(
            @"\[PAIR_CANDIDATE\]\s+IDX=(\d+)\s+MAC=([0-9A-Fa-f:]{17})\s+RSSI=(-?\d+)",
            RegexOptions.Compiled);

        private static readonly Regex WindowRegex = new Regex(
            @"\[PAIR_WINDOW\]\s+STATE=(OPEN|CLOSED)(?:\s+TIMEOUT=(\d+))?",
            RegexOptions.Compiled);

        private readonly DIYFFBPedalControlUI _ownerUi;
        private readonly DispatcherTimer _countdownTimer;
        private int _remainingSeconds;
        private byte _currentChannel = 0;
        private byte _recommendedChannel = 0;
        private byte _selectedChannel = 0;

        public DIY_FFB_Pedal Plugin { get; set; }
        public ObservableCollection<DiscoveryCandidateRow> Candidates { get; } = new ObservableCollection<DiscoveryCandidateRow>();
        public ObservableCollection<WifiChannelBar> WifiChannelBars { get; } = new ObservableCollection<WifiChannelBar>();

        public WirelessDiscoveryPairingWindow(DIYFFBPedalControlUI ownerUi)
        {
            InitializeComponent();
            _ownerUi = ownerUi;
            LvCandidates.ItemsSource = Candidates;
            for (int ch = 1; ch <= payloadWifiChannel.ChannelCount; ch++)
            {
                CmbWifiChannel.Items.Add($"CH {ch}");
            }
            CmbWifiChannel.SelectedIndex = 10; // default CH 11
            InitWifiChannelBars();

            _countdownTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _countdownTimer.Tick += (s, e) =>
            {
                if (_remainingSeconds > 0)
                {
                    _remainingSeconds--;
                    TxtDiscoveryStatus.Text = $"Discovering... {_remainingSeconds}s remaining ({Candidates.Count} found)";
                }
                else
                {
                    _countdownTimer.Stop();
                    TxtDiscoveryStatus.Text = $"Discovery window closed ({Candidates.Count} found)";
                }
            };

            Closing += (s, e) =>
            {
                // Keep window reusable across open/close cycles
                e.Cancel = true;
                _countdownTimer.Stop();
                Hide();
            };
        }

        public void RefreshExistingTable()
        {
            if (Plugin?.Settings == null)
            {
                TxtExistingTableTitle.Text = "Existing Bridge Table (Plugin not initialized)";
                TxtSlot0Mac.Text = "--";
                TxtSlot1Mac.Text = "--";
                TxtSlot2Mac.Text = "--";
                return;
            }
            string[] macs = Plugin.Settings.AssignedPedalMac ?? new string[3];
            TxtSlot0Mac.Text = (macs.Length > 0 && !string.IsNullOrWhiteSpace(macs[0])) ? macs[0] : "--";
            TxtSlot1Mac.Text = (macs.Length > 1 && !string.IsNullOrWhiteSpace(macs[1])) ? macs[1] : "--";
            TxtSlot2Mac.Text = (macs.Length > 2 && !string.IsNullOrWhiteSpace(macs[2])) ? macs[2] : "--";
            TxtExistingTableTitle.Text = $"Existing Bridge Table (CH: {Plugin.Settings.ActiveWifiChannel})";
            if (Plugin.Settings.ActiveWifiChannel >= 1 && Plugin.Settings.ActiveWifiChannel <= payloadWifiChannel.ChannelCount)
            {
                _currentChannel = (byte)Plugin.Settings.ActiveWifiChannel;
                TxtChannelActive.Text = $"Active: CH {_currentChannel}";
                CmbWifiChannel.SelectedIndex = _currentChannel - 1;
                foreach (var bar in WifiChannelBars)
                {
                    ApplyWifiBarHighlight(bar);
                    bar.Refresh();
                }
            }
        }

        private void InitWifiChannelBars()
        {
            WifiChannelBars.Clear();
            for (int ch = 1; ch <= payloadWifiChannel.ChannelCount; ch++)
            {
                WifiChannelBars.Add(new WifiChannelBar
                {
                    Channel = ch,
                    ChannelLabel = ch.ToString(),
                    BarHeight = 6,
                    BarColor = new SolidColorBrush(Color.FromRgb(60, 68, 82)),
                    HighlightThickness = new Thickness(0),
                    Tooltip = $"Channel {ch}: not scanned yet",
                    LabelWeight = FontWeights.Normal,
                    LabelColor = new SolidColorBrush(Color.FromRgb(148, 163, 184))
                });
            }
            IcWifiChannelBars.ItemsSource = WifiChannelBars;
        }

        private static Brush GetCongestionBrush(byte score)
        {
            if (score <= 25) return new SolidColorBrush(Color.FromRgb(0, 230, 118));
            if (score <= 60) return new SolidColorBrush(Color.FromRgb(255, 167, 38));
            return new SolidColorBrush(Color.FromRgb(255, 82, 82));
        }

        private void ApplyWifiBarHighlight(WifiChannelBar bar)
        {
            bool isCurrent = bar.Channel == _currentChannel;
            bool isRecommended = bar.Channel == _recommendedChannel;
            bool isSelected = bar.Channel == _selectedChannel;

            bar.HighlightThickness = isSelected ? new Thickness(2) : (isCurrent || isRecommended) ? new Thickness(1.5) : new Thickness(0);
            bar.LabelWeight = (isCurrent || isSelected) ? FontWeights.Bold : FontWeights.Normal;
            bar.LabelColor = isSelected ? new SolidColorBrush(Color.FromRgb(0, 229, 255)) :
                              isCurrent ? new SolidColorBrush(Color.FromRgb(0, 230, 118)) :
                              isRecommended ? new SolidColorBrush(Color.FromRgb(56, 189, 248)) :
                              new SolidColorBrush(Color.FromRgb(148, 163, 184));
        }

        public void OnWifiChannelResponse(DAP_wifi_channel_st wc)
        {
            if (wc.payloadWifiChannel_.command_u8 == Constants.WIFI_CH_CMD_SCAN_RES)
            {
                _currentChannel = wc.payloadWifiChannel_.currentChannel_u8;
                _recommendedChannel = wc.payloadWifiChannel_.recommendedChannel_u8;

                TxtChannelActive.Text = $"Active: CH {_currentChannel}";
                TxtChannelRec.Text = $"Rec: CH {_recommendedChannel}";

                for (int ch = 1; ch <= payloadWifiChannel.ChannelCount && ch - 1 < WifiChannelBars.Count; ch++)
                {
                    var bar = WifiChannelBars[ch - 1];
                    byte score = wc.payloadWifiChannel_.GetApScore(ch);
                    byte apCount = wc.payloadWifiChannel_.GetApCount(ch);
                    sbyte rssi = wc.payloadWifiChannel_.GetRssi(ch);

                    bar.BarHeight = 6 + (score / 100.0) * 124.0;
                    bar.BarColor = GetCongestionBrush(score);
                    ApplyWifiBarHighlight(bar);

                    string rssiText = apCount > 0 ? $"{rssi} dBm" : "no signal";
                    string suffix = ch == _currentChannel ? " (active)" : ch == _recommendedChannel ? " (recommended)" : "";
                    bar.Tooltip = $"Channel {ch}: {apCount} AP{(apCount == 1 ? "" : "s")}, {rssiText}, congestion {score}%{suffix}";
                    bar.Refresh();
                }

                if (_recommendedChannel >= 1 && _recommendedChannel <= payloadWifiChannel.ChannelCount)
                {
                    _selectedChannel = _recommendedChannel;
                    CmbWifiChannel.SelectedIndex = _recommendedChannel - 1;
                    foreach (var bar in WifiChannelBars)
                    {
                        ApplyWifiBarHighlight(bar);
                        bar.Refresh();
                    }
                }

                TxtWifiScanStatus.Text = $"Scan complete. Recommended: CH {_recommendedChannel}. Click Apply CH to switch.";
                TxtWifiScanStatus.Foreground = new SolidColorBrush(Color.FromRgb(0, 230, 118));
            }
            else if (wc.payloadWifiChannel_.command_u8 == Constants.WIFI_CH_CMD_SET_ACK)
            {
                _currentChannel = wc.payloadWifiChannel_.currentChannel_u8;
                TxtChannelActive.Text = $"Active: CH {_currentChannel}";
                RefreshExistingTable();

                TxtWifiScanStatus.Text = $"Channel {_currentChannel} applied successfully! Master & Pedals synchronized.";
                TxtWifiScanStatus.Foreground = new SolidColorBrush(Color.FromRgb(0, 229, 255));
                TxtChannelStatus.Text = $"Confirmed CH {_currentChannel} from Bridge.";
                TxtChannelStatus.Foreground = new SolidColorBrush(Color.FromRgb(0, 230, 118));
            }
        }

        private void BtnScanWifiChannels_Click(object sender, RoutedEventArgs e)
        {
            if (_ownerUi == null) return;
            TxtWifiScanStatus.Text = "Scanning all 2.4 GHz channels (1-13)... please wait (~1s)...";
            TxtWifiScanStatus.Foreground = new SolidColorBrush(Color.FromRgb(255, 235, 59));
            _ownerUi.SendWifiChannelCommand(Constants.WIFI_CH_CMD_SCAN_REQ);
        }

        private void WifiChannelBar_Click(object sender, MouseButtonEventArgs e)
        {
            if (!(sender is FrameworkElement fe) || !(fe.Tag is WifiChannelBar clicked)) return;
            _selectedChannel = (byte)clicked.Channel;
            CmbWifiChannel.SelectedIndex = clicked.Channel - 1;
            foreach (var bar in WifiChannelBars)
            {
                ApplyWifiBarHighlight(bar);
                bar.Refresh();
            }
            TxtChannelRec.Text = $"Rec: CH {clicked.Channel}";
            TxtWifiScanStatus.Text = $"Channel {clicked.Channel} selected. Click Apply CH to switch.";
            TxtWifiScanStatus.Foreground = new SolidColorBrush(Color.FromRgb(0, 229, 255));
        }

        private void CmbWifiChannel_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (CmbWifiChannel.SelectedIndex < 0 || CmbWifiChannel.SelectedIndex >= payloadWifiChannel.ChannelCount) return;
            _selectedChannel = (byte)(CmbWifiChannel.SelectedIndex + 1);
            foreach (var bar in WifiChannelBars)
            {
                ApplyWifiBarHighlight(bar);
                bar.Refresh();
            }
        }

        private void BtnApplyChannel_Click(object sender, RoutedEventArgs e)
        {
            if (Plugin?.Settings == null || _ownerUi == null) return;
            if (CmbWifiChannel.SelectedIndex < 0 || CmbWifiChannel.SelectedIndex > 12) return;
            byte targetCh = (byte)(CmbWifiChannel.SelectedIndex + 1);
            _ownerUi.SendWifiChannelCommand(Constants.WIFI_CH_CMD_SET_REQ, targetCh);
            Plugin.Settings.ActiveWifiChannel = targetCh;
            Plugin.SavePluginSettings();
            RefreshExistingTable();
            TxtChannelStatus.Text = $"Sent Wi-Fi channel change request -> CH {targetCh} (online pedals follow automatically).";
            TxtChannelStatus.Foreground = new SolidColorBrush(Color.FromRgb(255, 235, 59));
        }

        private void SendActionDirectToBridge(DAP_action_st action, byte pedalTag)
        {
            if (Plugin?.BridgeHidService == null || !Plugin.BridgeHidService.IsConnected)
            {
                return;
            }
            action.payloadHeader_.startOfFrame0_u8 = 0xAA;
            action.payloadHeader_.startOfFrame1_u8 = 0x55;
            action.payloadHeader_.version = (byte)Constants.pedalConfigPayload_version;
            action.payloadHeader_.payloadType = (byte)Constants.pedalActionPayload_type;
            action.payloadHeader_.PedalTag = pedalTag;
            action.payloadFooter_.enfOfFrame0_u8 = 0xAA;
            action.payloadFooter_.enfOfFrame1_u8 = 0x56;
            byte[] rawBytes;
            unsafe
            {
                DAP_action_st* p = &action;
                action.payloadFooter_.checkSum = Plugin.checksumCalc((byte*)p, sizeof(payloadHeader) + sizeof(payloadPedalAction));
                rawBytes = Plugin.getBytes_Action(action);
            }
            _ = Plugin.BridgeHidService.SendLargeDataAsync(rawBytes);
        }

        private void ClearSlotAssignment(int slot)
        {
            if (Plugin?.Settings == null || slot < 0 || slot > 2) return;
            DAP_action_st action = default;
            action.payloadPedalAction_.system_action_u8 = (byte)PedalSystemAction.CLEAR_ASSIGNMENT;
            // Send directly to Bridge HID so it works even if the pedal's wireless toggle is off
            SendActionDirectToBridge(action, (byte)slot);

            if (Plugin.Settings.AssignedPedalMac == null || Plugin.Settings.AssignedPedalMac.Length < 3)
            {
                Plugin.Settings.AssignedPedalMac = new string[3];
            }
            Plugin.Settings.AssignedPedalMac[slot] = "";
            Plugin.SavePluginSettings();
        }

        private void BtnClearSlotAssignment_Click(object sender, RoutedEventArgs e)
        {
            if (Plugin?.Settings == null) return;
            if (sender is Button btn && int.TryParse(btn.Tag?.ToString(), out int slot) && slot >= 0 && slot <= 2)
            {
                string[] names = { "Clutch (0)", "Brake (1)", "Throttle (2)" };
                if (MessageBox.Show($"Clear assignment for {names[slot]}?\n\nBridge will send CLEAR_ASSIGNMENT wirelessly to the pedal and clear its slot in NVS.",
                        "Clear Assignment", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                {
                    return;
                }
                ClearSlotAssignment(slot);
                RefreshExistingTable();
                TxtCommitStatus.Text = $"Sent CLEAR_ASSIGNMENT for {names[slot]}.";
            }
        }

        private void BtnClearAllAssignments_Click(object sender, RoutedEventArgs e)
        {
            if (Plugin?.Settings == null) return;
            if (MessageBox.Show("Clear assignments for ALL 3 pedals (Clutch, Brake, Throttle)?\n\nBridge will send CLEAR_ASSIGNMENT wirelessly to each paired pedal and clear all slots in NVS.",
                    "Clear All Assignments", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            {
                return;
            }
            for (int slot = 0; slot < 3; slot++)
            {
                ClearSlotAssignment(slot);
            }
            RefreshExistingTable();
            TxtCommitStatus.Text = "Sent CLEAR_ASSIGNMENT for all 3 slots.";
        }

        public void OnBridgePairingMessage(string msg)
        {
            if (string.IsNullOrWhiteSpace(msg)) return;

            var winMatch = WindowRegex.Match(msg);
            if (winMatch.Success)
            {
                string state = winMatch.Groups[1].Value;
                if (state == "OPEN")
                {
                    int timeout = 60;
                    if (winMatch.Groups[2].Success) int.TryParse(winMatch.Groups[2].Value, out timeout);
                    _remainingSeconds = Math.Max(1, timeout);
                    _countdownTimer.Start();
                    TxtDiscoveryStatus.Text = $"Discovering... {_remainingSeconds}s remaining";
                }
                else
                {
                    _countdownTimer.Stop();
                    _remainingSeconds = 0;
                    TxtDiscoveryStatus.Text = $"Discovery window closed ({Candidates.Count} found)";
                }
                return;
            }

            var candMatch = CandidateRegex.Match(msg);
            if (candMatch.Success)
            {
                int idx = int.Parse(candMatch.Groups[1].Value);
                string mac = candMatch.Groups[2].Value.ToUpperInvariant();
                int rssi = int.Parse(candMatch.Groups[3].Value);

                var existing = Candidates.FirstOrDefault(c => string.Equals(c.MacAddress, mac, StringComparison.OrdinalIgnoreCase));
                if (existing != null)
                {
                    existing.CandidateIndex = idx;
                    existing.Rssi = rssi;
                }
                else
                {
                    Candidates.Add(new DiscoveryCandidateRow
                    {
                        CandidateIndex = idx,
                        MacAddress = mac,
                        Rssi = rssi,
                        AssignedRoleIndex = 0
                    });
                }
                TxtDiscoveryStatus.Text = $"Discovering... {_remainingSeconds}s remaining ({Candidates.Count} found)";
            }
        }

        private void BtnStartDiscovery_Click(object sender, RoutedEventArgs e)
        {
            if (Plugin == null) return;
            Candidates.Clear();
            TxtCommitStatus.Text = "";

            DAP_bridge_state_st cmd = default;
            cmd.payloadBridgeState_.Bridge_action = (byte)bridgeAction.BRIDGE_ACTION_ENABLE_PAIRING;
            cmd.payloadBridgeState_.Pedal_availability_0 = 1; // Open pairing window
            Plugin.SendBridgeAction(cmd);

            _remainingSeconds = 60;
            _countdownTimer.Start();
            TxtDiscoveryStatus.Text = "Starting discovery window...";
        }

        private void BtnStopDiscovery_Click(object sender, RoutedEventArgs e)
        {
            if (Plugin == null) return;
            DAP_bridge_state_st cmd = default;
            cmd.payloadBridgeState_.Bridge_action = (byte)bridgeAction.BRIDGE_ACTION_ENABLE_PAIRING;
            cmd.payloadBridgeState_.Pedal_availability_0 = 2; // Close pairing window early
            Plugin.SendBridgeAction(cmd);

            _countdownTimer.Stop();
            _remainingSeconds = 0;
            TxtDiscoveryStatus.Text = $"Stopped ({Candidates.Count} found)";
        }

        private void BtnCandidateBeep_Click(object sender, RoutedEventArgs e)
        {
            if (Plugin == null) return;
            if (sender is Button btn && btn.Tag is DiscoveryCandidateRow row)
            {
                if (Plugin.BridgeHidService == null || !Plugin.BridgeHidService.IsConnected)
                {
                    TxtCommitStatus.Text = "Bridge USB HID is not connected.";
                    return;
                }
                DAP_action_st action = default;
                action.payloadPedalAction_.system_action_u8 = (byte)PedalSystemAction.ASSIGNMENT_CHECK_BEEP;
                // Candidate beep uses pedalTag = 3 + candidateIndex.
                // Send directly to Bridge HID because Plugin.SendPedalAction() indexes Pedal_ESPNow_Sync_flag[PedalID] (0..2 only).
                SendActionDirectToBridge(action, (byte)(3 + row.CandidateIndex));
                TxtCommitStatus.Text = $"Sent beep to candidate {row.MacAddress}";
            }
        }

        private async void BtnCommitSync_Click(object sender, RoutedEventArgs e)
        {
            if (Plugin?.Settings == null) return;
            if (Plugin.BridgeHidService == null || !Plugin.BridgeHidService.IsConnected)
            {
                TxtCommitStatus.Text = "Bridge USB HID is not connected.";
                return;
            }

            // Start from existing paired table so unassigned slots are preserved
            string[] finalMacs = new string[4];
            for (int i = 0; i < 3; i++)
            {
                finalMacs[i] = (Plugin.Settings.AssignedPedalMac != null && i < Plugin.Settings.AssignedPedalMac.Length)
                    ? Plugin.Settings.AssignedPedalMac[i]
                    : "";
            }
            finalMacs[3] = ""; // Bridge fills its own factory MAC via NvsStorage::loadMacAddresses()

            bool[] roleAssigned = new bool[3];
            foreach (var cand in Candidates)
            {
                if (cand.AssignedRoleIndex >= 1 && cand.AssignedRoleIndex <= 3)
                {
                    int slot = cand.AssignedRoleIndex - 1;
                    if (roleAssigned[slot])
                    {
                        TxtCommitStatus.Text = "Duplicate role assigned! Please assign each role only once.";
                        return;
                    }
                    roleAssigned[slot] = true;
                    finalMacs[slot] = cand.MacAddress;
                }
            }

            byte targetChannel = (byte)(Plugin.Settings.ActiveWifiChannel >= 1 && Plugin.Settings.ActiveWifiChannel <= 13
                ? Plugin.Settings.ActiveWifiChannel
                : 11);

            DAP_mac_addresses_st packet = default;
            packet.payloadHeader_.startOfFrame0_u8 = 0xAA;
            packet.payloadHeader_.startOfFrame1_u8 = 0x55;
            packet.payloadHeader_.payloadType = (byte)Constants.macAddressesPayload_type;
            packet.payloadHeader_.version = (byte)Constants.macAddressesPayload_version;
            // storeToEeprom = 2 signals Bridge to persist NVS + close window + push wirelessly to all pedals
            packet.payloadHeader_.storeToEeprom = 2;
            packet.payloadHeader_.PedalTag = 0;

            packet.payloadMacAddresses_.Initialize();
            packet.payloadMacAddresses_.wifiChannel_u8 = targetChannel;

            unsafe
            {
                for (int i = 0; i < 4; i++)
                {
                    bool valid = packet.payloadMacAddresses_.SetMacAddressFromString(i, finalMacs[i]);
                    packet.payloadMacAddresses_.assignmentState_au8[i] = (byte)(valid ? 1 : 0);
                }
                packet.payloadFooter_.enfOfFrame0_u8 = 0xAA;
                packet.payloadFooter_.enfOfFrame1_u8 = 0x56;
                DAP_mac_addresses_st* pStruct = &packet;
                byte* pBytes = (byte*)pStruct;
                packet.payloadFooter_.checkSum = Plugin.checksumCalc(pBytes, sizeof(payloadHeader) + sizeof(payloadMacAddresses));
            }

            byte[] rawBytes = Plugin.getBytes_MacAddresses(packet);
            await Plugin.BridgeHidService.SendLargeDataAsync(rawBytes);

            // Persist assigned MACs in Plugin settings for immediate display
            if (Plugin.Settings.AssignedPedalMac == null || Plugin.Settings.AssignedPedalMac.Length < 3)
            {
                Plugin.Settings.AssignedPedalMac = new string[3];
            }
            for (int i = 0; i < 3; i++)
            {
                Plugin.Settings.AssignedPedalMac[i] = finalMacs[i] ?? "";
            }
            Plugin.SavePluginSettings();

            _countdownTimer.Stop();
            _remainingSeconds = 0;
            Candidates.Clear();
            RefreshExistingTable();
            TxtCommitStatus.Text = "Committed & syncing to all pedals over ESP-NOW.";
            TxtDiscoveryStatus.Text = "Committed";
        }
    }
}
