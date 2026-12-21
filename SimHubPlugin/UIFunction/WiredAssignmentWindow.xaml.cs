using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace DiyFfbPedal.UIFunction
{
    public class WiredAssignmentSlotRow : INotifyPropertyChanged
    {
        private string _usbStatusText = "Disconnected";
        private Brush _usbStatusFg = Frozen(Color.FromRgb(148, 163, 184));
        private Brush _statusDotBrush = Frozen(Color.FromRgb(100, 116, 139));
        private string _detectedRoleText = "--";
        private string _macAddress = "";

        public int SlotIndex { get; set; }
        public string SlotLabel { get; set; }
        public Brush SlotBadgeFg { get; set; }
        public Brush SlotBadgeBg { get; set; }
        public Brush SlotBadgeBorder { get; set; }
        public bool IsUserEditing { get; set; }

        public string UsbStatusText { get => _usbStatusText; set { _usbStatusText = value; OnPropertyChanged(); } }
        public Brush UsbStatusFg { get => _usbStatusFg; set { _usbStatusFg = value; OnPropertyChanged(); } }
        public Brush StatusDotBrush { get => _statusDotBrush; set { _statusDotBrush = value; OnPropertyChanged(); } }
        public string DetectedRoleText { get => _detectedRoleText; set { _detectedRoleText = value; OnPropertyChanged(); } }
        public string MacAddress { get => _macAddress; set { _macAddress = value; OnPropertyChanged(); } }

        private static Brush Frozen(Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string name = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }

    public partial class WiredAssignmentWindow : Window
    {
        private static readonly string[] RoleNames = { "Clutch (0)", "Brake (1)", "Throttle (2)" };
        private static readonly Brush ConnectedFg = Frozen(Color.FromRgb(74, 222, 128));
        private static readonly Brush DisconnectedFg = Frozen(Color.FromRgb(148, 163, 184));
        private static readonly Brush ConnectedDot = Frozen(Color.FromRgb(34, 197, 94));
        private static readonly Brush DisconnectedDot = Frozen(Color.FromRgb(100, 116, 139));

        private readonly DIYFFBPedalControlUI _owner;
        private readonly DispatcherTimer _refreshTimer;

        public DIY_FFB_Pedal Plugin { get; set; }
        public bool AllowClose { get; set; }
        public Action EmbeddedCloseRequested { get; set; }
        public ObservableCollection<WiredAssignmentSlotRow> Slots { get; } = new ObservableCollection<WiredAssignmentSlotRow>();

        private static Brush Frozen(Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        public WiredAssignmentWindow(DIYFFBPedalControlUI owner)
        {
            _owner = owner;
            InitializeComponent();
            InitRows();
            IcSlots.ItemsSource = Slots;

            _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _refreshTimer.Tick += (s, e) => { if (IsVisible) RefreshStatus(); };

            IsVisibleChanged += (s, e) =>
            {
                if (IsVisible)
                {
                    RefreshStatus();
                    _refreshTimer.Start();
                    _ = AutoDetectAsync();
                }
                else
                {
                    _refreshTimer.Stop();
                }
            };
        }

        private void InitRows()
        {
            Slots.Clear();
            Slots.Add(new WiredAssignmentSlotRow
            {
                SlotIndex = 0,
                SlotLabel = "CLUTCH (0)",
                SlotBadgeFg = Frozen(Color.FromRgb(96, 165, 250)),
                SlotBadgeBg = Frozen(Color.FromArgb(35, 96, 165, 250)),
                SlotBadgeBorder = Frozen(Color.FromArgb(90, 96, 165, 250))
            });
            Slots.Add(new WiredAssignmentSlotRow
            {
                SlotIndex = 1,
                SlotLabel = "BRAKE (1)",
                SlotBadgeFg = Frozen(Color.FromRgb(248, 113, 113)),
                SlotBadgeBg = Frozen(Color.FromArgb(35, 248, 113, 113)),
                SlotBadgeBorder = Frozen(Color.FromArgb(90, 248, 113, 113))
            });
            Slots.Add(new WiredAssignmentSlotRow
            {
                SlotIndex = 2,
                SlotLabel = "THROTTLE (2)",
                SlotBadgeFg = Frozen(Color.FromRgb(74, 222, 128)),
                SlotBadgeBg = Frozen(Color.FromArgb(35, 74, 222, 128)),
                SlotBadgeBorder = Frozen(Color.FromArgb(90, 74, 222, 128))
            });
        }

        public void RefreshStatus()
        {
            if (Plugin == null) return;

            for (int i = 0; i < 3; i++)
            {
                var row = Slots[i];
                bool isOpen = Plugin._serialPort != null &&
                              Plugin._serialPort.Length > i &&
                              Plugin._serialPort[i] != null &&
                              Plugin._serialPort[i].IsOpen;

                if (isOpen)
                {
                    row.UsbStatusText = $"Connected ({Plugin._serialPort[i].PortName})";
                    row.UsbStatusFg = ConnectedFg;
                    row.StatusDotBrush = ConnectedDot;
                }
                else
                {
                    row.UsbStatusText = "Disconnected";
                    row.UsbStatusFg = DisconnectedFg;
                    row.StatusDotBrush = DisconnectedDot;
                }

                // Current detected/saved role & MAC
                string savedMac = (Plugin.Settings?.AssignedPedalMac != null &&
                                   Plugin.Settings.AssignedPedalMac.Length > i)
                    ? Plugin.Settings.AssignedPedalMac[i]
                    : null;

                string liveMac = null;
                if (Plugin._calculations?.unassignedPedalMacaddress != null &&
                    Plugin._calculations.unassignedPedalMacaddress.Length > i &&
                    Plugin._calculations.unassignedPedalMacaddress[i] != null)
                {
                    byte[] raw = Plugin._calculations.unassignedPedalMacaddress[i];
                    if (raw.Any(b => b != 0))
                    {
                        liveMac = string.Join(":", raw.Select(b => b.ToString("X2")));
                    }
                }

                bool hasSaved = IsValidMac(savedMac);
                bool hasLive = IsValidMac(liveMac);

                if (!row.IsUserEditing)
                {
                    if (hasLive)
                        row.MacAddress = liveMac;
                    else if (hasSaved && string.IsNullOrWhiteSpace(row.MacAddress))
                        row.MacAddress = savedMac;
                }

                if (hasSaved)
                {
                    row.DetectedRoleText = RoleNames[i];
                }
                else if (hasLive)
                {
                    row.DetectedRoleText = "Unassigned";
                }
                else
                {
                    row.DetectedRoleText = "--";
                }
            }
        }

        private static bool IsValidMac(string mac)
        {
            return !string.IsNullOrWhiteSpace(mac) && mac != "--" && mac != "00:00:00:00:00:00";
        }

        private async void BtnAutoDetect_Click(object sender, RoutedEventArgs e)
        {
            await AutoDetectAsync();
        }

        private async Task AutoDetectAsync()
        {
            if (Plugin == null) return;
            BtnAutoDetect.IsEnabled = false;
            TxtStatus.Text = "Querying connected USB pedals (0xBE)...";

            try
            {
                DAP_mac_addresses_st queryPacket = new DAP_mac_addresses_st();
                queryPacket.payloadHeader_.startOfFrame0_u8 = 0xAA;
                queryPacket.payloadHeader_.startOfFrame1_u8 = 0x55;
                queryPacket.payloadHeader_.payloadType = (byte)Constants.macAddressesPayload_type;
                queryPacket.payloadHeader_.version = (byte)Constants.macAddressesPayload_version;
                queryPacket.payloadHeader_.storeToEeprom = 0;
                queryPacket.payloadFooter_.enfOfFrame0_u8 = 0xAA;
                queryPacket.payloadFooter_.enfOfFrame1_u8 = 0x56;

                byte[] queryBytes;
                unsafe
                {
                    DAP_mac_addresses_st* pStruct = &queryPacket;
                    byte* pBytes = (byte*)pStruct;
                    queryPacket.payloadFooter_.checkSum = Plugin.checksumCalc(
                        pBytes, sizeof(payloadHeader) + sizeof(payloadMacAddresses));
                    queryBytes = Plugin.getBytes_MacAddresses(queryPacket);
                }

                int queriedPorts = 0;
                for (int p = 0; p < 3; p++)
                {
                    if (Plugin._serialPort != null && Plugin._serialPort.Length > p &&
                        Plugin._serialPort[p] != null && Plugin._serialPort[p].IsOpen)
                    {
                        try
                        {
                            Plugin._serialPort[p].DiscardInBuffer();
                            Plugin._serialPort[p].Write(queryBytes, 0, queryBytes.Length);
                            queriedPorts++;
                        }
                        catch { }
                    }
                }

                if (queriedPorts > 0)
                {
                    await Task.Delay(350);
                }

                RefreshStatus();
                int detected = Slots.Count(s => IsValidMac(s.MacAddress));
                TxtStatus.Text = queriedPorts == 0
                    ? "No USB pedal COM ports are currently open."
                    : $"Queried {queriedPorts} USB port(s). {detected} slot(s) have a MAC address.";
            }
            catch (Exception ex)
            {
                TxtStatus.Text = "Auto-Detect failed: " + ex.Message;
            }
            finally
            {
                BtnAutoDetect.IsEnabled = true;
            }
        }

        private void BtnClearSlot_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is int idx && idx >= 0 && idx < Slots.Count)
            {
                Slots[idx].MacAddress = "";
                Slots[idx].DetectedRoleText = "--";
                TxtStatus.Text = $"Cleared {Slots[idx].SlotLabel}. Click \"Sync Assignment\" to apply to connected pedals.";
            }
        }

        private async void BtnSync_Click(object sender, RoutedEventArgs e)
        {
            if (Plugin == null) return;

            var duplicates = Slots
                .Where(s => IsValidMac(s.MacAddress))
                .GroupBy(s => s.MacAddress.Trim().ToUpperInvariant())
                .Where(g => g.Count() > 1)
                .ToList();

            if (duplicates.Count > 0)
            {
                MessageBox.Show(
                    "Duplicate MAC address detected across slots: " + duplicates[0].Key +
                    "\n\nEach pedal slot must have a unique MAC address.",
                    "Duplicate MAC Address",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            BtnSync.IsEnabled = false;
            TxtStatus.Text = "Writing assignment table to connected USB pedals...";

            try
            {
                byte channel = (Plugin.Settings != null && Plugin.Settings.ActiveWifiChannel >= 1 && Plugin.Settings.ActiveWifiChannel <= 14)
                    ? Plugin.Settings.ActiveWifiChannel
                    : (byte)11;

                DAP_mac_addresses_st packet = new DAP_mac_addresses_st();
                packet.payloadHeader_.startOfFrame0_u8 = 0xAA;
                packet.payloadHeader_.startOfFrame1_u8 = 0x55;
                packet.payloadHeader_.payloadType = (byte)Constants.macAddressesPayload_type;
                packet.payloadHeader_.version = (byte)Constants.macAddressesPayload_version;
                packet.payloadHeader_.storeToEeprom = 1;
                packet.payloadHeader_.PedalTag = 0;

                packet.payloadMacAddresses_.Initialize();
                packet.payloadMacAddresses_.wifiChannel_u8 = channel;

                unsafe
                {
                    for (int i = 0; i < 3; i++)
                    {
                        bool valid = packet.payloadMacAddresses_.SetMacAddressFromString(i, Slots[i].MacAddress?.Trim());
                        packet.payloadMacAddresses_.assignmentState_au8[i] = (byte)(valid ? 1 : 0);
                    }

                    // Preserve existing Bridge MAC (slot 3) if already stored
                    string bridgeMac = (Plugin.Settings?.AssignedPedalMac != null && Plugin.Settings.AssignedPedalMac.Length > 3)
                        ? Plugin.Settings.AssignedPedalMac[3]
                        : null;
                    if (IsValidMac(bridgeMac))
                    {
                        bool bValid = packet.payloadMacAddresses_.SetMacAddressFromString(3, bridgeMac);
                        packet.payloadMacAddresses_.assignmentState_au8[3] = (byte)(bValid ? 1 : 0);
                    }
                }

                packet.payloadFooter_.enfOfFrame0_u8 = 0xAA;
                packet.payloadFooter_.enfOfFrame1_u8 = 0x56;

                byte[] rawPacket;
                unsafe
                {
                    DAP_mac_addresses_st* pStruct = &packet;
                    byte* pBytes = (byte*)pStruct;
                    packet.payloadFooter_.checkSum = Plugin.checksumCalc(
                        pBytes, sizeof(payloadHeader) + sizeof(payloadMacAddresses));
                    rawPacket = Plugin.getBytes_MacAddresses(packet);
                }

                int sentCount = 0;
                for (int p = 0; p < 3; p++)
                {
                    if (Plugin._serialPort != null && Plugin._serialPort.Length > p &&
                        Plugin._serialPort[p] != null && Plugin._serialPort[p].IsOpen)
                    {
                        try
                        {
                            Plugin._serialPort[p].DiscardInBuffer();
                            Plugin._serialPort[p].Write(rawPacket, 0, rawPacket.Length);
                            sentCount++;
                        }
                        catch (Exception ex)
                        {
                            SimHub.Logging.Current.Error($"WiredAssignmentWindow: failed sending to pedal #{p}: {ex.Message}");
                        }
                    }
                }

                if (Plugin.Settings != null)
                {
                    if (Plugin.Settings.AssignedPedalMac == null || Plugin.Settings.AssignedPedalMac.Length < 4)
                    {
                        string[] newMacs = new string[4];
                        if (Plugin.Settings.AssignedPedalMac != null)
                        {
                            Array.Copy(Plugin.Settings.AssignedPedalMac, newMacs,
                                Math.Min(Plugin.Settings.AssignedPedalMac.Length, 4));
                        }
                        Plugin.Settings.AssignedPedalMac = newMacs;
                    }

                    for (int i = 0; i < 3; i++)
                    {
                        Plugin.Settings.AssignedPedalMac[i] = IsValidMac(Slots[i].MacAddress)
                            ? Slots[i].MacAddress.Trim().ToUpperInvariant()
                            : "";
                    }
                    Plugin.SavePluginSettings();
                }

                await Task.Delay(250);
                RefreshStatus();
                TxtStatus.Text = sentCount > 0
                    ? $"Synced assignment table to {sentCount} USB pedal(s). Pedals whose role changed will restart automatically."
                    : "Saved assignment table to plugin settings (no open USB pedal COM ports to write to).";
            }
            catch (Exception ex)
            {
                TxtStatus.Text = "Sync failed: " + ex.Message;
            }
            finally
            {
                BtnSync.IsEnabled = true;
            }
        }

        private void MacTextBox_GotFocus(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement fe && fe.DataContext is WiredAssignmentSlotRow row)
                row.IsUserEditing = true;
        }

        private void MacTextBox_LostFocus(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement fe && fe.DataContext is WiredAssignmentSlotRow row)
                row.IsUserEditing = false;
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e)
        {
            if (EmbeddedCloseRequested != null)
            {
                EmbeddedCloseRequested();
                return;
            }
            Hide();
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            if (!AllowClose)
            {
                e.Cancel = true;
                Hide();
                return;
            }
            base.OnClosing(e);
        }
    }
}
