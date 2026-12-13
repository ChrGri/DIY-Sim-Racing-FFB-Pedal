using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace DiyFfbPedal.UIFunction
{
    public partial class SystemDashboardCard : UserControl
    {
        private DIY_FFB_Pedal _plugin;
        private DIYFFBPedalControlUI _parent;
        private bool _isUpdating;

        public SystemDashboardCard()
        {
            InitializeComponent();
        }

        public void Initialize(DIY_FFB_Pedal plugin, DIYFFBPedalControlUI parent)
        {
            _plugin = plugin;
            _parent = parent;
            RefreshProfileList();
            RefreshSummary();
        }

        public void RefreshSummary()
        {
            if (_plugin == null || _parent == null) return;

            _isUpdating = true;
            try
            {
                string profile = _plugin._calculations?.ProfileEditing;
                if (string.IsNullOrWhiteSpace(profile)) profile = _plugin.ProfileServicePlugin?.CurrentGameProfile;
                ActiveProfile.Text = string.IsNullOrWhiteSpace(profile) ? "None" : profile;

                TxtPluginVersion.Text = Constants.pluginVersion;
                if (_parent.TryGetNewPluginVersion(out string latestPluginVer))
                {
                    TxtPluginNewVersion.Text = $"({latestPluginVer})";
                    TxtPluginNewVersion.Visibility = Visibility.Visible;
                }
                else
                {
                    TxtPluginNewVersion.Visibility = Visibility.Collapsed;
                }

                if (_plugin.Settings != null)
                {
                    TglAutoProfileSwitch.IsChecked = _plugin.Settings.profileAutoChange;
                    TglAdvancedMode.IsChecked = _plugin.Settings.advanced_b;
                    TglVjoyOutput.IsChecked = _plugin.Settings.vjoy_output_flag == 1;
                    LblVjoyOrder.Text = _plugin.Settings.vjoy_order.ToString();
                }

                bool wirelessConnected = (_plugin.ESPsync_serialPort != null && _plugin.ESPsync_serialPort.IsOpen) ||
                                         (_plugin.BridgeHidService != null && _plugin.BridgeHidService.IsConnected);
                bool twoOrThreeWirelessPedals = _parent.Pedal_connect_status == (byte)DIYFFBPedalControlUI.PedalAvailability.TwoPedalConnectBrakeThrottle ||
                                                _parent.Pedal_connect_status == (byte)DIYFFBPedalControlUI.PedalAvailability.ThreePedalConnect;
                BtnRudder.IsEnabled = wirelessConnected && twoOrThreeWirelessPedals;
            }
            finally
            {
                _isUpdating = false;
            }
        }

        internal void RefreshProfileList()
        {
            if (_plugin?.ProfileServicePlugin == null) return;
            _plugin.ProfileServicePlugin.RefreshProfileList();
            var list = _plugin.ProfileServicePlugin.ProfileList;
            if (list == null) return;

            string current = _plugin._calculations?.ProfileEditing;
            LstProfiles.ItemsSource = list;
            if (!string.IsNullOrEmpty(current))
            {
                ProfileListItem matched = list.FirstOrDefault(p => string.Equals(p.FileName, current, StringComparison.OrdinalIgnoreCase));
                if (matched != null) LstProfiles.SelectedValue = matched.FullPath;
            }
            if (LstProfiles.SelectedItem == null && list.Count > 0)
            {
                LstProfiles.SelectedIndex = 0;
            }
        }

        private void LstProfiles_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            DependencyObject dep = e.OriginalSource as DependencyObject;
            while (dep != null && !(dep is ListBoxItem))
            {
                dep = VisualTreeHelper.GetParent(dep);
            }
            if (dep is ListBoxItem item)
            {
                item.IsSelected = true;
            }
        }

        private void LstProfiles_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            ApplySelectedProfile();
        }

        private void MenuItem_Apply_Click(object sender, RoutedEventArgs e)
        {
            ApplySelectedProfile();
        }

        private void MenuItem_Editor_Click(object sender, RoutedEventArgs e)
        {
            _parent?.OpenProfileEditor();
        }

        private void MenuItem_Refresh_Click(object sender, RoutedEventArgs e)
        {
            RefreshProfileList();
        }

        private void ApplySelectedProfile()
        {
            if (_plugin == null || _parent == null) return;
            if (!(LstProfiles.SelectedItem is ProfileListItem item) || !File.Exists(item.FullPath)) return;

            try
            {
                _plugin.ProfileServicePlugin.ApplyProfile(item.FullPath);
                _plugin._calculations.ProfileEditing = item.FileName;
                _plugin._calculations.ProfileSelected = item.FileName;
                _parent.SystemProfile_TabNew.ApplyProfileOnUiWithPath(item.FullPath);
                _parent.updateTheGuiFromConfig();
                string profileName = string.IsNullOrWhiteSpace(item.ListNameOrig) ? item.FileName : item.ListNameOrig;
                ApplyFeedback.Text = string.Format("{0} applied · settings and effects updated", profileName);
                ApplyFeedback.Visibility = Visibility.Visible;
                _parent.ToastNotification("Profile Applied", $"Profile:{profileName} applied.");
                RefreshSummary();
            }
            catch (Exception ex)
            {
                ApplyFeedback.Text = "Profile could not be applied: " + ex.Message;
                ApplyFeedback.Visibility = Visibility.Visible;
            }
        }

        private void OpenWebUi_Click(object sender, RoutedEventArgs e)
        {
            int port = (_plugin != null && _plugin.WebServer != null && _plugin.WebServer.Port > 0)
                ? _plugin.WebServer.Port
                : 8085;
            string mdnsHost = (_plugin != null && _plugin.Settings != null && !string.IsNullOrWhiteSpace(_plugin.Settings.WebServerMdnsHost))
                ? _plugin.Settings.WebServerMdnsHost.Trim()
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

        private void TglAutoProfileSwitch_Changed(object sender, RoutedEventArgs e)
        {
            if (_isUpdating || _parent?.SystemSetting_Section == null) return;
            _parent.SystemSetting_Section.CheckBox_ProfileAutoChange.IsChecked = TglAutoProfileSwitch.IsChecked == true;
        }

        private void TglAdvancedMode_Changed(object sender, RoutedEventArgs e)
        {
            if (_isUpdating || _parent?.SystemSetting_Section == null) return;
            _parent.SystemSetting_Section.Debug_check.IsChecked = TglAdvancedMode.IsChecked == true;
        }

        private void TglVjoyOutput_Changed(object sender, RoutedEventArgs e)
        {
            if (_isUpdating || _parent?.SystemSetting_Section == null) return;
            _parent.SystemSetting_Section.Checkox_Vjoy.IsChecked = TglVjoyOutput.IsChecked == true;
            RefreshSummary();
        }

        private void BtnVjoyPlus_Click(object sender, RoutedEventArgs e)
        {
            if (_parent?.SystemSetting_Section == null) return;
            _parent.SystemSetting_Section.btn_vjoy_plus_Click(sender, e);
            RefreshSummary();
        }

        private void BtnVjoyMinus_Click(object sender, RoutedEventArgs e)
        {
            if (_parent?.SystemSetting_Section == null) return;
            _parent.SystemSetting_Section.btn_vjoy_minus_Click(sender, e);
            RefreshSummary();
        }

        private void BtnLivePlot_Click(object sender, RoutedEventArgs e) => _parent?.OpenLivePlotWindow();
        private void BtnRudder_Click(object sender, RoutedEventArgs e) => _parent?.OpenRudderEditor();
        private void BtnPluginUpdate_Click(object sender, RoutedEventArgs e) => _parent?.btn_Plugin_OTA_Click(sender, e);
        private void BtnPluginRollback_Click(object sender, MouseButtonEventArgs e) => _parent?.OpenPluginUpdater();
        private void BtnLocalization_Click(object sender, RoutedEventArgs e) => _parent?.Btn_OpenLanguageDownload_Click(sender, e);
        private void TxtPluginVersion_MouseRightButtonUp(object sender, MouseButtonEventArgs e) => _parent?.OpenPluginUpdater();
        private void TxtPluginNewVersion_MouseLeftButtonUp(object sender, MouseButtonEventArgs e) => _parent?.OpenPluginUpdater();
    }
}
