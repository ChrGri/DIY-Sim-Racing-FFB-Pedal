using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace DiyFfbPedal.UIFunction
{
    public partial class HomeDashboard : UserControl
    {
        private const int SummaryRefreshEveryNthTick = 15; // ~250ms at 60fps
        private readonly DispatcherTimer refreshTimer;
        private DIY_FFB_Pedal plugin;
        private DIYFFBPedalControlUI parent;
        private int refreshTicks;

        public HomeDashboard()
        {
            InitializeComponent();
            refreshTimer = new DispatcherTimer(DispatcherPriority.Render)
            {
                Interval = TimeSpan.FromMilliseconds(1000.0 / 60.0)
            };
            refreshTimer.Tick += RefreshTimer_Tick;
            Loaded += delegate { refreshTimer.Start(); };
            Unloaded += delegate { refreshTimer.Stop(); };
        }

        public void Initialize(DIY_FFB_Pedal pluginInstance, DIYFFBPedalControlUI parentControl)
        {
            plugin = pluginInstance;
            parent = parentControl;

            // WebUI card order: Brake (1), Throttle (2), Clutch (0)
            CardBrake.Initialize(plugin, parent, 1);
            CardThrottle.Initialize(plugin, parent, 2);
            CardClutch.Initialize(plugin, parent, 0);

            WireCardEvents(CardBrake);
            WireCardEvents(CardThrottle);
            WireCardEvents(CardClutch);

            CardBridge.Initialize(plugin, parent);
            CardBridge.EditRequested -= Bridge_EditRequested;
            CardBridge.EditRequested += Bridge_EditRequested;
            CardBridge.ToolRequested -= Bridge_ToolRequested;
            CardBridge.ToolRequested += Bridge_ToolRequested;
            CardBridge.RemoveRequested -= Bridge_RemoveRequested;
            CardBridge.RemoveRequested += Bridge_RemoveRequested;

            MigratePedalRegistration();
            MigrateBridgeRegistration();
            UpdateCardVisibility();
            RefreshProfileList();
            UpdateDashboard(true);
            refreshTimer.Start();
        }

        private void WireCardEvents(PedalDashboardCard card)
        {
            card.EditRequested -= Card_EditRequested;
            card.EditRequested += Card_EditRequested;
            card.ToolRequested -= Card_ToolRequested;
            card.ToolRequested += Card_ToolRequested;
            card.RemoveRequested -= Card_RemoveRequested;
            card.RemoveRequested += Card_RemoveRequested;
        }

        private void MigratePedalRegistration()
        {
            if (plugin?.Settings == null) return;
            if (plugin.Settings.PedalRegistered == null || plugin.Settings.PedalRegistered.Length < 3)
            {
                plugin.Settings.PedalRegistered = new bool[3];
            }
            if (plugin.Settings.PedalRegistered_migrated) return;

            for (int i = 0; i < 3; i++)
            {
                bool hasWireless = plugin.Settings.Pedal_ESPNow_Sync_flag != null && plugin.Settings.Pedal_ESPNow_Sync_flag.Length > i && plugin.Settings.Pedal_ESPNow_Sync_flag[i];
                bool hasSerial = plugin.Settings.connect_status != null && plugin.Settings.connect_status.Length > i && plugin.Settings.connect_status[i] == 1;
                bool hasAuto = plugin.Settings.auto_connect_flag != null && plugin.Settings.auto_connect_flag.Length > i && plugin.Settings.auto_connect_flag[i] == 1;
                bool hasMac = plugin.Settings.AssignedPedalMac != null && plugin.Settings.AssignedPedalMac.Length > i && !string.IsNullOrEmpty(plugin.Settings.AssignedPedalMac[i]);
                if (hasWireless || hasSerial || hasAuto || hasMac)
                {
                    plugin.Settings.PedalRegistered[i] = true;
                }
            }
            plugin.Settings.PedalRegistered_migrated = true;
            plugin.SavePluginSettings();
        }

        public void UpdateCardVisibility()
        {
            bool[] reg = plugin?.Settings?.PedalRegistered;
            bool b = reg != null && reg.Length > 1 && reg[1];
            bool t = reg != null && reg.Length > 2 && reg[2];
            bool c = reg != null && reg.Length > 0 && reg[0];

            CardBrake.Visibility = b ? Visibility.Visible : Visibility.Collapsed;
            CardThrottle.Visibility = t ? Visibility.Visible : Visibility.Collapsed;
            CardClutch.Visibility = c ? Visibility.Visible : Visibility.Collapsed;
            bool bridge = plugin?.Settings != null && plugin.Settings.BridgeRegistered;
            bool pedalMissing = !b || !t || !c;
            CardBridge.Visibility = bridge ? Visibility.Visible : Visibility.Collapsed;
            BtnAddPedal.Visibility = pedalMissing ? Visibility.Visible : Visibility.Collapsed;
            BtnAddBridge.Visibility = bridge ? Visibility.Collapsed : Visibility.Visible;
            TxtAddPedalTitle.Text = pedalMissing && !bridge ? "Add Pedal or Bridge" : (pedalMissing ? "Add Pedal" : "Add Bridge");
            TxtAddDescription.Text = pedalMissing && !bridge
                ? "Register a pedal (USB COM Port or Wireless) or the ESP-NOW bridge for wireless pedals."
                : (pedalMissing ? "Register and connect a pedal via USB COM Port or Wireless."
                                : "Add the ESP-NOW bridge to manage wireless pairing.");
            EmptyPedalsCard.Visibility = (pedalMissing || !bridge) ? Visibility.Visible : Visibility.Collapsed;
            parent?.UpdateRudderTabVisibility();
        }

        private void Card_RemoveRequested(int pedalIndex)
        {
            if (plugin?.Settings == null || parent == null || pedalIndex < 0 || pedalIndex > 2) return;
            if (plugin._serialPort[pedalIndex] != null && plugin._serialPort[pedalIndex].IsOpen)
            {
                parent.DisconnectPedalSerial(pedalIndex);
            }
            plugin.Settings.PedalRegistered[pedalIndex] = false;
            plugin.Settings.Pedal_ESPNow_Sync_flag[pedalIndex] = false;
            plugin.Settings.auto_connect_flag[pedalIndex] = 0;
            plugin.SavePluginSettings();
            plugin.SendBridgeWirelessSyncConfig();
            UpdateCardVisibility();
        }

        private void MigrateBridgeRegistration()
        {
            if (plugin?.Settings == null || plugin.Settings.BridgeRegistered_migrated) return;
            bool anyWireless = plugin.Settings.Pedal_ESPNow_Sync_flag != null && plugin.Settings.Pedal_ESPNow_Sync_flag.Any(x => x);
            if (anyWireless || plugin.Settings.IsFanatecAndPicoSupport || plugin.Settings.IsBridgeAutoConnect)
            {
                plugin.Settings.BridgeRegistered = true;
            }
            plugin.Settings.BridgeRegistered_migrated = true;
            plugin.SavePluginSettings();
        }

        // A bridge that connects shows up on HOME by itself
        private void AutoRegisterConnectedBridge()
        {
            if (plugin?.Settings == null || plugin.Settings.BridgeRegistered) return;
            if (plugin._calculations != null && plugin._calculations.bridgeConnectionStatus == BridgeConnectStateEnum.BRIDGE_IS_READY)
            {
                plugin.Settings.BridgeRegistered = true;
                plugin.SavePluginSettings();
                UpdateCardVisibility();
            }
        }

        private void BtnAddBridge_Click(object sender, RoutedEventArgs e)
        {
            if (plugin?.Settings == null || parent == null) return;
            plugin.Settings.BridgeRegistered = true;
            plugin.SavePluginSettings();
            UpdateCardVisibility();
            CardBridge.RefreshSummary();
            parent.OpenBridgeEditor();
        }

        private void LnkUsbFlash_Click(object sender, RoutedEventArgs e)
        {
            parent?.ExecuteBridgeTool("usb");
            RefreshComPorts();
        }

        private void Bridge_EditRequested()
        {
            parent?.OpenBridgeEditor();
        }

        private void Bridge_ToolRequested(string tool)
        {
            parent?.ExecuteBridgeTool(tool);
        }

        private void Bridge_RemoveRequested()
        {
            if (plugin?.Settings == null) return;
            plugin.Settings.BridgeRegistered = false;
            plugin.SavePluginSettings();
            UpdateCardVisibility();
        }

        private void BtnAddPedal_Click(object sender, RoutedEventArgs e)
        {
            if (plugin == null || parent == null) return;
            var wizard = new PedalConnectionWizardWindow(plugin, parent)
            {
                Owner = Window.GetWindow(this)
            };
            bool? result = wizard.ShowDialog();
            if (wizard.OpenWirelessTabRequested)
            {
                parent.OpenBridgeEditor();
                return;
            }
            if (result == true)
            {
                UpdateCardVisibility();
                RefreshAllCards();
            }
        }

        private void Card_EditRequested(int pedalIndex)
        {
            parent?.OpenConfigEditorForPedal((uint)pedalIndex);
        }

        private void Card_ToolRequested(int pedalIndex, string tool)
        {
            parent?.ExecutePedalTool((uint)pedalIndex, tool);
        }

        public void RefreshAllCards()
        {
            UpdateCardVisibility();
            CardBrake.RefreshSummary();
            CardThrottle.RefreshSummary();
            CardClutch.RefreshSummary();
            CardBridge.RefreshSummary();
            RefreshProfileList();
        }

        public void RefreshComPorts()
        {
            CardBrake.RefreshComPortList();
            CardThrottle.RefreshComPortList();
            CardClutch.RefreshComPortList();
        }

        private void RefreshTimer_Tick(object sender, EventArgs e)
        {
            if (IsVisible) UpdateDashboard(++refreshTicks % SummaryRefreshEveryNthTick == 0);
        }

        private void UpdateDashboard(bool refreshSummary)
        {
            if (plugin == null || parent == null) return;

            CardBrake.RefreshTelemetry();
            CardThrottle.RefreshTelemetry();
            CardClutch.RefreshTelemetry();

            if (!refreshSummary) return;

            string profile = plugin._calculations.ProfileEditing;
            if (string.IsNullOrWhiteSpace(profile)) profile = plugin.ProfileServicePlugin.CurrentGameProfile;
            ActiveProfile.Text = string.IsNullOrWhiteSpace(profile) ? "None" : profile;

            CardBrake.RefreshSummary();
            CardThrottle.RefreshSummary();
            CardClutch.RefreshSummary();
            AutoRegisterConnectedBridge();
            if (CardBridge.Visibility == Visibility.Visible) CardBridge.RefreshSummary();
        }

        private void RefreshProfileList()
        {
            if (plugin?.ProfileServicePlugin == null) return;
            plugin.ProfileServicePlugin.RefreshProfileList();
            var list = plugin.ProfileServicePlugin.ProfileList;
            if (list == null) return;

            string current = plugin._calculations?.ProfileEditing;
            CmbProfiles.ItemsSource = list;
            if (!string.IsNullOrEmpty(current))
            {
                ProfileListItem matched = list.FirstOrDefault(p => string.Equals(p.FileName, current, StringComparison.OrdinalIgnoreCase));
                if (matched != null) CmbProfiles.SelectedValue = matched.FullPath;
            }
            if (CmbProfiles.SelectedItem == null && list.Count > 0)
            {
                CmbProfiles.SelectedIndex = 0;
            }
        }

        private void BtnApplyProfile_Click(object sender, RoutedEventArgs e)
        {
            if (plugin == null || parent == null) return;
            if (!(CmbProfiles.SelectedItem is ProfileListItem item) || !File.Exists(item.FullPath)) return;

            try
            {
                plugin.ProfileServicePlugin.ApplyProfile(item.FullPath);
                plugin._calculations.ProfileEditing = item.FileName;
                plugin._calculations.ProfileSelected = item.FileName;
                parent.SystemProfile_TabNew.ApplyProfileOnUiWithPath(item.FullPath);
                parent.updateTheGuiFromConfig();
                string profileName = string.IsNullOrWhiteSpace(item.ListNameOrig) ? item.FileName : item.ListNameOrig;
                ApplyFeedback.Text = string.Format("{0} applied · settings and effects updated", profileName);
                ApplyFeedback.Visibility = Visibility.Visible;
                parent.ToastNotification("Profile Applied", $"Profile:{profileName} applied.");
                UpdateDashboard(true);
            }
            catch (Exception ex)
            {
                ApplyFeedback.Text = "Profile could not be applied: " + ex.Message;
                ApplyFeedback.Visibility = Visibility.Visible;
            }
        }

        private void BtnRefreshProfiles_Click(object sender, RoutedEventArgs e)
        {
            RefreshProfileList();
        }

        private void OpenWebUi_Click(object sender, RoutedEventArgs e)
        {
            int port = (plugin != null && plugin.WebServer != null && plugin.WebServer.Port > 0)
                ? plugin.WebServer.Port
                : 8085;
            string mdnsHost = (plugin != null && plugin.Settings != null && !string.IsNullOrWhiteSpace(plugin.Settings.WebServerMdnsHost))
                ? plugin.Settings.WebServerMdnsHost.Trim()
                : "pedal.local";
            string mdnsUrl = string.Format("http://{0}:{1}/", mdnsHost, port);
            string localUrl = string.Format("http://localhost:{0}/", port);
            try
            {
                var win = new WebUiQrWindow(mdnsUrl, localUrl)
                {
                    Owner = Window.GetWindow(this)
                };
                win.ShowDialog();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Could not open WebUI: " + ex.Message, "Open WebUI", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }
}
