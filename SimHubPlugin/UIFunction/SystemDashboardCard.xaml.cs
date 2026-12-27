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
        private int _titleClickCount;
        private DateTime _lastTitleClickUtc;

        public event Action ToggleCompactImagesRequested;

        public SystemDashboardCard()
        {
            InitializeComponent();
            int maxSlot = Math.Max(1, PluginCallback.SimHubVirtualControllerOutputService.MaxSlot);
            for (int n = 1; n <= maxSlot; n++) CmbVjoyDevice.Items.Add(n);
            foreach (string axisName in PluginCallback.SimHubVirtualControllerOutputService.AxisDisplayNames)
            {
                CmbAxisClutch.Items.Add(axisName);
                CmbAxisBrake.Items.Add(axisName);
                CmbAxisThrottle.Items.Add(axisName);
                CmbAxisRudder.Items.Add(axisName);
                CmbAxisToeBrake.Items.Add(axisName);
            }
        }

        public void Initialize(DIY_FFB_Pedal plugin, DIYFFBPedalControlUI parent)
        {
            _plugin = plugin;
            _parent = parent;
            RefreshProfileList();
            RefreshSummary();
        }

        public void SetCompactMode(bool hideImages)
        {
            SpacerLeft.Visibility = hideImages ? Visibility.Collapsed : Visibility.Visible;
        }

        private void TxtSystemTitle_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            var now = DateTime.UtcNow;
            if ((now - _lastTitleClickUtc).TotalSeconds > 2.0)
            {
                _titleClickCount = 0;
            }
            _lastTitleClickUtc = now;
            _titleClickCount++;
            if (_titleClickCount >= 5)
            {
                _titleClickCount = 0;
                ToggleCompactImagesRequested?.Invoke();
            }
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
                TxtProtocolVersion.Text = Constants.pedalConfigPayload_version.ToString();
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
                    bool enabled = _plugin.Settings.vjoy_output_flag == 1;
                    uint maxSlot = (uint)Math.Max(1, PluginCallback.SimHubVirtualControllerOutputService.MaxSlot);
                    TglVjoyOutput.IsChecked = enabled;
                    CmbVjoyDevice.SelectedItem = (int)Math.Max(1u, Math.Min(maxSlot, _plugin.Settings.vjoy_order));
                    RowVjoyDevice.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;

                    if (_plugin.Settings.virtual_controller_axes == null || _plugin.Settings.virtual_controller_axes.Length < 3)
                    {
                        _plugin.Settings.virtual_controller_axes = new int[3] { 3, 4, 5 };
                    }
                    int maxAxisIdx = PluginCallback.SimHubVirtualControllerOutputService.AxisCount - 1;
                    CmbAxisClutch.SelectedIndex = Math.Max(0, Math.Min(maxAxisIdx, _plugin.Settings.virtual_controller_axes[0]));
                    CmbAxisBrake.SelectedIndex = Math.Max(0, Math.Min(maxAxisIdx, _plugin.Settings.virtual_controller_axes[1]));
                    CmbAxisThrottle.SelectedIndex = Math.Max(0, Math.Min(maxAxisIdx, _plugin.Settings.virtual_controller_axes[2]));
                    CmbAxisRudder.SelectedIndex = Math.Max(0, Math.Min(maxAxisIdx, _plugin.Settings.virtual_controller_rudder_axis));
                    CmbAxisToeBrake.SelectedIndex = Math.Max(0, Math.Min(maxAxisIdx, _plugin.Settings.virtual_controller_toebrake_axis));

                    bool[] reg = _plugin.Settings.PedalRegistered;
                    bool hasClutch = reg != null && reg.Length > 0 && reg[0];
                    bool hasBrake = reg != null && reg.Length > 1 && reg[1];
                    bool hasThrottle = reg != null && reg.Length > 2 && reg[2];
                    int registeredCount = (hasClutch ? 1 : 0) + (hasBrake ? 1 : 0) + (hasThrottle ? 1 : 0);
                    bool hasRudder = registeredCount >= 2 || _parent.IsAnyRudderPedalPairAvailable || _plugin.Rudder_status;
                    RowAxisClutch.Visibility = hasClutch ? Visibility.Visible : Visibility.Collapsed;
                    RowAxisBrake.Visibility = hasBrake ? Visibility.Visible : Visibility.Collapsed;
                    RowAxisThrottle.Visibility = hasThrottle ? Visibility.Visible : Visibility.Collapsed;
                    RowAxisRudder.Visibility = hasRudder ? Visibility.Visible : Visibility.Collapsed;
                    RowAxisToeBrake.Visibility = hasRudder ? Visibility.Visible : Visibility.Collapsed;
                    PanelAxisMapping.Visibility = (hasClutch || hasBrake || hasThrottle || hasRudder) ? Visibility.Visible : Visibility.Collapsed;

                    if (enabled && _plugin._calculations?._virtualController != null)
                    {
                        bool connected = _plugin._calculations._virtualController.IsConnected;
                        TxtVirtualControllerStatus.Text = connected ? "●" : "○";
                        TxtVirtualControllerStatus.Foreground = connected
                            ? new SolidColorBrush(Color.FromRgb(0x4A, 0xDE, 0x80))
                            : new SolidColorBrush(Color.FromRgb(0xF8, 0x71, 0x71));
                        TxtVirtualControllerStatus.ToolTip = connected
                            ? $"Connected to SH ControlMapper {_plugin._calculations._virtualController.Slot}"
                            : (string.IsNullOrEmpty(_plugin._calculations._virtualController.LastError)
                                ? "Virtual controller slot not found (install in SimHub Control Mapper)"
                                : _plugin._calculations._virtualController.LastError);
                    }
                    else
                    {
                        TxtVirtualControllerStatus.Text = "";
                    }
                }

                bool wirelessConnected = (_plugin.ESPsync_serialPort != null && _plugin.ESPsync_serialPort.IsOpen) ||
                                         (_plugin.BridgeHidService != null && _plugin.BridgeHidService.IsConnected);
                bool twoOrThreeWirelessPedals = _parent.IsAnyRudderPedalPairAvailable;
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

            _isUpdating = true;
            try
            {
                string current = _plugin._calculations?.ProfileEditing;
                CmbProfiles.ItemsSource = list;
                CmbProfiles.SelectedItem = null;
                if (!string.IsNullOrEmpty(current))
                {
                    ProfileListItem matched = list.FirstOrDefault(p => string.Equals(p.FileName, current, StringComparison.OrdinalIgnoreCase));
                    if (matched != null) CmbProfiles.SelectedValue = matched.FullPath;
                }
            }
            finally
            {
                _isUpdating = false;
            }
        }

        private void CmbProfiles_DropDownOpened(object sender, EventArgs e)
        {
            RefreshProfileList();
        }

        private void CmbProfiles_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isUpdating) return;
            ApplySelectedProfile();
        }

        private void MenuItem_Editor_Click(object sender, RoutedEventArgs e)
        {
            _parent?.OpenProfileEditor();
        }

        private void ApplySelectedProfile()
        {
            if (_plugin == null || _parent == null) return;
            if (!(CmbProfiles.SelectedItem is ProfileListItem item) || !File.Exists(item.FullPath)) return;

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

        private void TglAutoProfileSwitch_Changed(object sender, RoutedEventArgs e)
        {
            if (_isUpdating || _parent?.SystemSetting_Section == null) return;
            _parent.SystemSetting_Section.CheckBox_ProfileAutoChange.IsChecked = TglAutoProfileSwitch.IsChecked == true;
        }

        private void TglVjoyOutput_Changed(object sender, RoutedEventArgs e)
        {
            if (_isUpdating || _plugin?.Settings == null) return;
            bool enable = TglVjoyOutput.IsChecked == true;
            _plugin.Settings.vjoy_output_flag = enable ? 1 : 0;
            var vc = _plugin._calculations?._virtualController;
            if (vc != null)
            {
                if (enable)
                {
                    if (_plugin.Settings.virtual_controller_axes == null || _plugin.Settings.virtual_controller_axes.Length < 3)
                    {
                        _plugin.Settings.virtual_controller_axes = new int[3] { 3, 4, 5 };
                    }
                    vc.SetAxisMapping(_plugin.Settings.virtual_controller_axes);
                    uint maxSlot = (uint)Math.Max(1, PluginCallback.SimHubVirtualControllerOutputService.MaxSlot);
                    _plugin.Settings.vjoy_order = Math.Max(1u, Math.Min(_plugin.Settings.vjoy_order, maxSlot));
                    vc.EnableAndConnect((int)_plugin.Settings.vjoy_order);
                }
                else
                {
                    vc.Disable();
                }
            }
            if (_parent?.SystemSetting_Section != null)
            {
                _parent.SystemSetting_Section.Checkox_Vjoy.IsChecked = enable;
            }
            _plugin.SavePluginSettings();
            RefreshSummary();
        }

        private void CmbVjoyDevice_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isUpdating || _plugin?.Settings == null) return;
            if (!(CmbVjoyDevice.SelectedItem is int order) || order == _plugin.Settings.vjoy_order) return;
            uint maxSlot = (uint)Math.Max(1, PluginCallback.SimHubVirtualControllerOutputService.MaxSlot);
            _plugin.Settings.vjoy_order = Math.Max(1u, Math.Min((uint)order, maxSlot));
            var vc = _plugin._calculations?._virtualController;
            if (vc != null)
            {
                if (_plugin.Settings.vjoy_output_flag == 1)
                {
                    vc.EnableAndConnect((int)_plugin.Settings.vjoy_order);
                }
                else
                {
                    vc.SetSlot((int)_plugin.Settings.vjoy_order);
                }
            }
            if (_parent?.SystemSetting_Section != null)
            {
                _parent.SystemSetting_Section.Settings = _plugin.Settings;
            }
            _plugin.SavePluginSettings();
            RefreshSummary();
        }

        private void CmbAxisMapping_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isUpdating || _plugin?.Settings == null) return;
            if (_plugin.Settings.virtual_controller_axes == null || _plugin.Settings.virtual_controller_axes.Length < 3)
            {
                _plugin.Settings.virtual_controller_axes = new int[3] { 3, 4, 5 };
            }
            if (sender == CmbAxisClutch && CmbAxisClutch.SelectedIndex >= 0)
            {
                _plugin.Settings.virtual_controller_axes[0] = CmbAxisClutch.SelectedIndex;
                _plugin._calculations?._virtualController?.SetPedalAxisIndex(0, CmbAxisClutch.SelectedIndex);
            }
            else if (sender == CmbAxisBrake && CmbAxisBrake.SelectedIndex >= 0)
            {
                _plugin.Settings.virtual_controller_axes[1] = CmbAxisBrake.SelectedIndex;
                _plugin._calculations?._virtualController?.SetPedalAxisIndex(1, CmbAxisBrake.SelectedIndex);
            }
            else if (sender == CmbAxisThrottle && CmbAxisThrottle.SelectedIndex >= 0)
            {
                _plugin.Settings.virtual_controller_axes[2] = CmbAxisThrottle.SelectedIndex;
                _plugin._calculations?._virtualController?.SetPedalAxisIndex(2, CmbAxisThrottle.SelectedIndex);
            }
            else if (sender == CmbAxisRudder && CmbAxisRudder.SelectedIndex >= 0)
            {
                _plugin.Settings.virtual_controller_rudder_axis = CmbAxisRudder.SelectedIndex;
                _plugin._calculations?._virtualController?.SetRudderAxisIndex(CmbAxisRudder.SelectedIndex);
            }
            else if (sender == CmbAxisToeBrake && CmbAxisToeBrake.SelectedIndex >= 0)
            {
                _plugin.Settings.virtual_controller_toebrake_axis = CmbAxisToeBrake.SelectedIndex;
                _plugin._calculations?._virtualController?.SetToeBrakeAxisIndex(CmbAxisToeBrake.SelectedIndex);
            }
            _plugin.SavePluginSettings();
        }

        private void BtnEdit_Click(object sender, RoutedEventArgs e) => _parent?.OpenRoleSelectionWindow(0);
        private void BtnLivePlot_Click(object sender, RoutedEventArgs e) => _parent?.OpenLivePlotWindow();
        private void BtnRudder_Click(object sender, RoutedEventArgs e) => _parent?.OpenRudderEditor();
        private void BtnPluginUpdate_Click(object sender, RoutedEventArgs e) => _parent?.btn_Plugin_OTA_Click(sender, e);
        private void BtnPluginRollback_Click(object sender, MouseButtonEventArgs e) => _parent?.OpenPluginUpdater();
        private void BtnLocalization_Click(object sender, RoutedEventArgs e) => _parent?.Btn_OpenLanguageDownload_Click(sender, e);
        private void TxtPluginVersion_MouseRightButtonUp(object sender, MouseButtonEventArgs e) => _parent?.OpenPluginUpdater();
        private void TxtPluginNewVersion_MouseLeftButtonUp(object sender, MouseButtonEventArgs e) => _parent?.OpenPluginUpdater();
    }
}
