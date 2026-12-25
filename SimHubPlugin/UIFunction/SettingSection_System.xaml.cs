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

namespace DiyFfbPedal.UIFunction
{
    public partial class SettingSection_System : UserControl
    {
        public PluginCallback.SimHubVirtualControllerOutputService _virtualController;
        public bool IsJoystickInitialized = false;
        public bool isVjoyAsigned = false;
        public SettingSection_System()
        {
            InitializeComponent();
        }
        public static readonly DependencyProperty DAP_Config_Property = DependencyProperty.Register(
            nameof(dap_config_st),
            typeof(DAP_config_st),
            typeof(SettingSection_System),
            new FrameworkPropertyMetadata(new DAP_config_st(), FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnPropertyChanged));


        public DAP_config_st dap_config_st
        {

            get => (DAP_config_st)GetValue(DAP_Config_Property);
            set
            {
                SetValue(DAP_Config_Property, value);
            }
        }

        public static readonly DependencyProperty Settings_Property = DependencyProperty.Register(
            nameof(Settings),
            typeof(DIYFFBPedalSettings),
            typeof(SettingSection_System),
            new FrameworkPropertyMetadata(new DIYFFBPedalSettings(), FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnSettingsChanged));

        public DIYFFBPedalSettings Settings
        {
            get => (DIYFFBPedalSettings)GetValue(Settings_Property);
            set
            {
                SetValue(Settings_Property, value);
                //updateUI();
                if (_virtualController != null)
                {
                    if (Settings.virtual_controller_axes == null || Settings.virtual_controller_axes.Length < 3)
                    {
                        Settings.virtual_controller_axes = new int[3] { 3, 4, 5 };
                    }
                    _virtualController.SetAxisMapping(Settings.virtual_controller_axes);
                    if (Settings.vjoy_output_flag == 1)
                    {
                        Checkox_Vjoy.IsChecked = true;
                        if (!IsJoystickInitialized)
                        {
                            _virtualController.EnableAndConnect((int)Settings.vjoy_order);
                            IsJoystickInitialized = true;
                        }
                    }
                    else
                    {
                        Checkox_Vjoy.IsChecked = false;
                    }
                }


            }
        }

        public static readonly DependencyProperty Cauculation_Property = DependencyProperty.Register(
            nameof(calculation),
            typeof(CalculationVariables),
            typeof(SettingSection_System),
            new FrameworkPropertyMetadata(new CalculationVariables(), FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnCalculationChanged));

        public CalculationVariables calculation
        {
            get => (CalculationVariables)GetValue(Cauculation_Property);
            set
            {
                SetValue(Cauculation_Property, value);
                //updateUI();
            }
        }



        private void updateUI()
        {
            try
            {
                if (Settings != null)
                {
                    if (CheckBox_FanatecOrPico!=null)
                    {
                        CheckBox_FanatecOrPico.IsChecked = Settings.IsFanatecAndPicoSupport;
                        if (Settings.IsFanatecAndPicoSupport)
                        {
                            CheckBox_Pedal_ESPNow_autoconnect.IsEnabled = true;
                        }
                        else
                        {
                            CheckBox_Pedal_ESPNow_autoconnect.IsEnabled = false;
                            CheckBox_Pedal_ESPNow_autoconnect.IsChecked = false;
                        }
                    }
                    if (CheckBox_Pedal_ESPNow_autoconnect != null) CheckBox_Pedal_ESPNow_autoconnect.IsChecked = (Settings.IsBridgeAutoConnect);
                    //if (CheckBox_using_CDC_for_bridge!=null) CheckBox_using_CDC_for_bridge.IsChecked = Settings.Using_CDC_bridge;
                    if (CheckBox_ProfileAutoChange != null) CheckBox_ProfileAutoChange.IsChecked = Settings.profileAutoChange;
                    if (Label_vjoy_order!=null) Label_vjoy_order.Content = Settings.vjoy_order;
                }

            }
            catch
            {

            }
        }
        private static void OnSettingsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var control = d as SettingSection_System;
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
        private static void OnPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var control = d as SettingSection_System;
            if (control != null && e.NewValue is DAP_config_st newData)
            {
                try
                {
                }
                catch
                {
                }

            }
        }
        private static void OnCalculationChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var control = d as SettingSection_System;
            if (control != null && e.NewValue is CalculationVariables newData)
            {
                try
                {
                }
                catch
                {

                }
            }
        }
        public event EventHandler<DAP_config_st> ConfigChanged;
        protected void ConfigChangedEvent(DAP_config_st newValue)
        {
            ConfigChanged?.Invoke(this, newValue);
        }

        public event EventHandler<DIYFFBPedalSettings> SettingsChanged;
        protected void SettingsChangedEvent(DIYFFBPedalSettings newValue)
        {
            SettingsChanged?.Invoke(this, newValue);
        }
        public event EventHandler<CalculationVariables> CalculationChanged;
        protected void CalculationChangedEvent(CalculationVariables newValue)
        {
            CalculationChanged?.Invoke(this, newValue);
        }

        private void CheckBox_Pedal_ESPNow_autoconnect_Checked(object sender, RoutedEventArgs e)
        {
            Settings.IsBridgeAutoConnect = true;
            SettingsChangedEvent(Settings);
        }

        private void CheckBox_Pedal_ESPNow_autoconnect_Unchecked(object sender, RoutedEventArgs e)
        {
            Settings.IsBridgeAutoConnect = false;
            SettingsChangedEvent(Settings);
        }

        private void CheckBox_using_CDC_for_bridge_Unchecked(object sender, RoutedEventArgs e)
        {
            Settings.Using_CDC_bridge = false;
            SettingsChangedEvent(Settings);
        }

        private void CheckBox_using_CDC_for_bridge_Checked(object sender, RoutedEventArgs e)
        {
            Settings.Using_CDC_bridge = true;
            SettingsChangedEvent(Settings);
        }

        internal void btn_vjoy_plus_Click(object sender, RoutedEventArgs e) => SetVjoyOrder(Settings.vjoy_order + 1);

        internal void btn_vjoy_minus_Click(object sender, RoutedEventArgs e) => SetVjoyOrder(Settings.vjoy_order > 1 ? Settings.vjoy_order - 1 : 1);

        /// <summary>Switches the ControlMapper virtual controller output to slot <paramref name="order"/> (1..6) and reconnects if output is on.</summary>
        internal void SetVjoyOrder(uint order)
        {
            uint max = (uint)Math.Max(1, PluginCallback.SimHubVirtualControllerOutputService.MaxSlot);
            uint min = 1;
            Settings.vjoy_order = Math.Max(min, Math.Min(order, max));
            if (Label_vjoy_order != null) Label_vjoy_order.Content = Settings.vjoy_order;

            if (_virtualController != null)
            {
                if (Settings.vjoy_output_flag == 1)
                {
                    bool ok = _virtualController.EnableAndConnect((int)Settings.vjoy_order);
                    if (!ok)
                    {
                        System.Windows.MessageBox.Show(
                            $"SimHub virtual controller slot {Settings.vjoy_order} was not found.\nInstall it in SimHub → Control Mapper → Virtual controllers.",
                            "ControllerMapper Virtual Controller",
                            MessageBoxButton.OK,
                            MessageBoxImage.Warning);
                    }
                }
                else
                {
                    _virtualController.SetSlot((int)Settings.vjoy_order);
                }
            }
            SettingsChangedEvent(Settings);
        }


        private void Checkox_Vjoy_Checked(object sender, RoutedEventArgs e)
        {
            if (_virtualController != null)
            {
                Settings.vjoy_output_flag = 1;
                if (Settings.virtual_controller_axes == null || Settings.virtual_controller_axes.Length < 3)
                {
                    Settings.virtual_controller_axes = new int[3] { 3, 4, 5 };
                }
                _virtualController.SetAxisMapping(Settings.virtual_controller_axes);
                uint max = (uint)Math.Max(1, PluginCallback.SimHubVirtualControllerOutputService.MaxSlot);
                Settings.vjoy_order = Math.Max(1u, Math.Min(Settings.vjoy_order, max));
                _virtualController.EnableAndConnect((int)Settings.vjoy_order);
            }
            SettingsChangedEvent(Settings);
        }

        private void Checkox_Vjoy_Unchecked(object sender, RoutedEventArgs e)
        {
            Settings.vjoy_output_flag = 0;
            _virtualController?.Disable();
            SettingsChangedEvent(Settings);
        }

        internal void SetVirtualControllerAxis(int pedalIndex, int axisIndex)
        {
            if (pedalIndex < 0 || pedalIndex >= 3) return;
            if (Settings.virtual_controller_axes == null || Settings.virtual_controller_axes.Length < 3)
            {
                Settings.virtual_controller_axes = new int[3] { 3, 4, 5 };
            }
            int clamped = Math.Max(0, Math.Min(axisIndex, PluginCallback.SimHubVirtualControllerOutputService.AxisCount - 1));
            Settings.virtual_controller_axes[pedalIndex] = clamped;
            _virtualController?.SetPedalAxisIndex(pedalIndex, clamped);
            SettingsChangedEvent(Settings);
        }

        public void asignVirtualControllerPtr(PluginCallback.SimHubVirtualControllerOutputService vc)
        {
            _virtualController = vc;
            isVjoyAsigned = true;
            if (_virtualController != null && Settings != null)
            {
                if (Settings.virtual_controller_axes == null || Settings.virtual_controller_axes.Length < 3)
                {
                    Settings.virtual_controller_axes = new int[3] { 3, 4, 5 };
                }
                _virtualController.SetAxisMapping(Settings.virtual_controller_axes);
                if (Settings.vjoy_output_flag == 1 && !IsJoystickInitialized)
                {
                    uint max = (uint)Math.Max(1, PluginCallback.SimHubVirtualControllerOutputService.MaxSlot);
                    Settings.vjoy_order = Math.Max(1u, Math.Min(Settings.vjoy_order, max));
                    _virtualController.EnableAndConnect((int)Settings.vjoy_order);
                    IsJoystickInitialized = true;
                }
            }
        }

        private void CheckBox_ProfileAutoChange_Checked(object sender, RoutedEventArgs e)
        {
            Settings.profileAutoChange = true;
            SettingsChangedEvent(Settings);
        }

        private void CheckBox_ProfileAutoChange_Unchecked(object sender, RoutedEventArgs e)
        {
            Settings.profileAutoChange = false;
            SettingsChangedEvent(Settings);
        }

        private void CheckBox_FanatecOrPico_Checked(object sender, RoutedEventArgs e)
        {
            Settings.IsFanatecAndPicoSupport = true;
            CheckBox_Pedal_ESPNow_autoconnect.IsEnabled = true;
            SettingsChangedEvent(Settings);
        }

        private void CheckBox_FanatecOrPico_Unchecked(object sender, RoutedEventArgs e)
        {
            Settings.IsFanatecAndPicoSupport = false;
            CheckBox_Pedal_ESPNow_autoconnect.IsChecked = false;
            Settings.IsBridgeAutoConnect = false;
            CheckBox_Pedal_ESPNow_autoconnect.IsEnabled = false;
            SettingsChangedEvent(Settings);
        }
    }
}
