using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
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
        private string attentionSignature;
        private bool attentionBarDismissed;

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

            CardSystem.Initialize(plugin, parent);
            CardSystem.ToggleCompactImagesRequested -= System_ToggleCompactImagesRequested;
            CardSystem.ToggleCompactImagesRequested += System_ToggleCompactImagesRequested;
            CardBridge.Initialize(plugin, parent);
            CardBridge.EditRequested -= Bridge_EditRequested;
            CardBridge.EditRequested += Bridge_EditRequested;
            CardBridge.ExperimentalEditRequested -= Bridge_ExperimentalEditRequested;
            CardBridge.ExperimentalEditRequested += Bridge_ExperimentalEditRequested;
            CardBridge.ToolRequested -= Bridge_ToolRequested;
            CardBridge.ToolRequested += Bridge_ToolRequested;
            CardBridge.RemoveRequested -= Bridge_RemoveRequested;
            CardBridge.RemoveRequested += Bridge_RemoveRequested;

            MigratePedalRegistration();
            MigrateBridgeRegistration();
            ApplyCompactCardMode();
            UpdateCardVisibility();
            RefreshProfileList();
            UpdateDashboard(true);
            refreshTimer.Start();
        }

        private void System_ToggleCompactImagesRequested()
        {
            if (plugin?.Settings == null) return;
            plugin.Settings.HideDashboardCardImages = !plugin.Settings.HideDashboardCardImages;
            ApplyCompactCardMode();
        }

        private void ApplyCompactCardMode()
        {
            bool hide = plugin?.Settings?.HideDashboardCardImages ?? false;
            CardSystem.SetCompactMode(hide);
            CardBridge.SetCompactMode(hide);
            CardClutch.SetCompactMode(hide);
            CardBrake.SetCompactMode(hide);
            CardThrottle.SetCompactMode(hide);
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
            BtnAddPedal.Visibility = (pedalMissing || !bridge) ? Visibility.Visible : Visibility.Collapsed;
            TxtAddPedalTitle.Text = "Add Pedal or Bridge";
            TxtAddDescription.Text = pedalMissing && !bridge
                ? "Register a pedal (USB COM Port or Wireless) or the ESP-NOW bridge for wireless pedals."
                : (pedalMissing ? "Register and connect a pedal via USB COM Port or Wireless."
                                : "Add the ESP-NOW bridge to manage wireless pairing.");
            EmptyPedalsCard.Visibility = (pedalMissing || !bridge) ? Visibility.Visible : Visibility.Collapsed;
        }

        private void Card_RemoveRequested(int pedalIndex)
        {
            if (plugin?.Settings == null || parent == null || pedalIndex < 0 || pedalIndex > 2) return;
            string[] names = { "clutch", "brake", "throttle" };
            if (MessageBox.Show("Remove the " + names[pedalIndex] + " pedal from the dashboard?\n\nIt will be disconnected and wireless is switched off for it. You can add it again with \"Add Pedal or Bridge\".",
                    "Remove pedal", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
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

        private void LnkUsbFlash_Click(object sender, RoutedEventArgs e)
        {
            parent?.ExecuteBridgeTool("usb");
            RefreshComPorts();
        }

        private void Bridge_EditRequested()
        {
            parent?.OpenBridgeEditor();
        }

        private void Bridge_ExperimentalEditRequested()
        {
            parent?.OpenWirelessDiscoveryWindow();
        }

        private void Bridge_ToolRequested(string tool)
        {
            parent?.ExecuteBridgeTool(tool);
        }

        private void Bridge_RemoveRequested()
        {
            if (plugin?.Settings == null) return;
            if (MessageBox.Show("Remove the bridge from the dashboard?\n\nYou can add it again with \"Add Pedal or Bridge\".",
                    "Remove bridge", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            if (plugin.ESPsync_serialPort != null && plugin.ESPsync_serialPort.IsOpen)
            {
                try { plugin.ESPsync_serialPort.Close(); } catch { }
            }
            plugin.Settings.IsBridgeAutoConnect = false;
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

            CardSystem.RefreshSummary();
            CardBrake.RefreshSummary();
            CardThrottle.RefreshSummary();
            CardClutch.RefreshSummary();
            if (CardBridge.Visibility == Visibility.Visible) CardBridge.RefreshSummary();
            UpdateAttention();
        }

        private PedalDashboardCard CardFor(int pedalIndex)
        {
            return pedalIndex == 0 ? CardClutch : (pedalIndex == 1 ? CardBrake : CardThrottle);
        }

        private bool IsPedalConnected(int i)
        {
            CalculationVariables calc = plugin?._calculations;
            bool wireless = calc?.pedalWirelessStatus != null && calc.pedalWirelessStatus.Length > i &&
                            calc.pedalWirelessStatus[i] == WirelessConnectStateEnum.PEDAL_WIRELESS_IS_READY;
            bool serial = calc?.pedalSerialStatus != null && calc.pedalSerialStatus.Length > i &&
                          calc.pedalSerialStatus[i] == ConnectStateEnum.PEDAL_IS_READY;
            return wireless || serial || (parent != null && parent.IsHomePedalConnected(i));
        }

        /// <summary>
        /// Collects open issues (outdated firmware, plugin update, wireless pedal without bridge)
        /// and shows each with a one-click fix. Shows "All devices ready" when nothing is open
        /// and every registered device is connected.
        /// </summary>
        private void AttentionBar_MouseRightButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (e.ClickCount >= 2)
            {
                attentionBarDismissed = true;
                AttentionBar.Visibility = Visibility.Collapsed;
                e.Handled = true;
            }
        }

        private void UpdateAttention()
        {
            if (plugin?.Settings == null || parent == null) return;
            if (attentionBarDismissed)
            {
                AttentionBar.Visibility = Visibility.Collapsed;
                return;
            }
            DIYFFBPedalSettings settings = plugin.Settings;
            CalculationVariables calc = plugin._calculations;
            string[] names = { "Clutch", "Brake", "Throttle" };
            var items = new List<Tuple<string, string, Action>>();

            if (parent.TryGetNewPluginVersion(out string newPluginVer))
            {
                items.Add(Tuple.Create("Plugin update available (" + newPluginVer + ")", "Update", (Action)(() => parent.OpenPluginUpdater())));
            }

            bool bridgeRegistered = settings.BridgeRegistered;
            if (bridgeRegistered && FirmwareVersionCheck.IsBridgeOutdated(calc, out string bridgeVer))
            {
                items.Add(Tuple.Create("Bridge firmware " + bridgeVer + " is older than the plugin (" + Constants.pluginVersion + ")", "Update",
                    (Action)(() => parent.ExecuteBridgeTool("usb"))));
            }

            bool allConnected = true;
            bool anyRegistered = bridgeRegistered;
            foreach (int i in new[] { 0, 1, 2 })
            {
                bool registered = settings.PedalRegistered != null && settings.PedalRegistered.Length > i && settings.PedalRegistered[i];
                if (!registered) continue;
                anyRegistered = true;
                if (!IsPedalConnected(i)) allConnected = false;

                int idx = i;
                if (FirmwareVersionCheck.IsPedalOutdated(calc, i, out string pedalVer))
                {
                    items.Add(Tuple.Create(names[i] + " firmware " + pedalVer + " is older than the plugin (" + Constants.pluginVersion + ")", "Update",
                        (Action)(() => CardFor(idx).OpenFirmwareMenu())));
                }

                // without a saved config the pedal starts with its built-in defaults (wrong hardware values) when SimHub is not running
                if (IsPedalConnected(i) && PedalSaveStatus.NothingSaved(settings, i))
                {
                    items.Add(Tuple.Create(names[i] + ": no config saved on the pedal", "Save",
                        (Action)(() => { parent.OpenConfigEditorForPedal((uint)idx); parent.SelectPedalStep(int.MaxValue); })));
                }

                bool wireless = settings.Pedal_ESPNow_Sync_flag != null && settings.Pedal_ESPNow_Sync_flag.Length > i && settings.Pedal_ESPNow_Sync_flag[i];
                if (wireless && !bridgeRegistered)
                {
                    items.Add(Tuple.Create(names[i] + " is set to wireless, but no bridge is added", "Add bridge",
                        (Action)(() => BtnAddPedal_Click(null, null))));
                }
            }
            if (bridgeRegistered && (calc == null || calc.bridgeConnectionStatus != BridgeConnectStateEnum.BRIDGE_IS_READY)) allConnected = false;

            bool showReady = items.Count == 0 && anyRegistered && allConnected;
            string signature = showReady ? "ready" : string.Join("|", items.ConvertAll(t => t.Item1));
            if (signature == attentionSignature) return;
            attentionSignature = signature;

            AttentionList.Children.Clear();
            if (items.Count == 0)
            {
                if (!showReady)
                {
                    AttentionBar.Visibility = Visibility.Collapsed;
                    return;
                }
                AttentionBar.Background = new SolidColorBrush(Color.FromRgb(22, 44, 34));
                AttentionBar.BorderBrush = new SolidColorBrush(Color.FromRgb(34, 120, 70));
                AttentionList.Children.Add(new TextBlock
                {
                    Text = "✔ All devices ready",
                    FontSize = 11.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(Color.FromRgb(74, 222, 128)),
                    FontFamily = new FontFamily("Segoe UI, Arial")
                });
                AttentionBar.Visibility = Visibility.Visible;
                return;
            }

            AttentionBar.Background = new SolidColorBrush(Color.FromRgb(46, 38, 20));
            AttentionBar.BorderBrush = new SolidColorBrush(Color.FromRgb(161, 98, 7));
            foreach (var item in items)
            {
                var row = new Grid { Margin = new Thickness(0, 1, 0, 1) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.Children.Add(new TextBlock
                {
                    Text = "⚠ " + item.Item1,
                    FontSize = 11.5,
                    Foreground = new SolidColorBrush(Color.FromRgb(251, 191, 36)),
                    FontFamily = new FontFamily("Segoe UI, Arial"),
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                var btn = new Button
                {
                    Content = item.Item2,
                    Height = 22,
                    Padding = new Thickness(10, 0, 10, 0),
                    Margin = new Thickness(8, 0, 0, 0)
                };
                if (TryFindResource("ToolActionPillButton") is Style pill) btn.Style = pill;
                Action act = item.Item3;
                btn.Click += (s, e) => act();
                Grid.SetColumn(btn, 1);
                row.Children.Add(btn);
                AttentionList.Children.Add(row);
            }
            AttentionBar.Visibility = Visibility.Visible;
        }

        internal void RefreshProfileList()
        {
            CardSystem?.RefreshProfileList();
        }
    }
}
