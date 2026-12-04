using System;
using System.Windows;

namespace DiyFfbPedal.UIFunction
{
    /// <summary>
    /// Game output settings of a pedal: max game output and whether the joystick value follows travel or force.
    /// </summary>
    public partial class GeneralSetting_GameOutput : System.Windows.Controls.UserControl
    {
        public GeneralSetting_GameOutput()
        {
            InitializeComponent();
        }

        public static readonly DependencyProperty DAP_Config_Property = DependencyProperty.Register(
            nameof(dap_config_st),
            typeof(DAP_config_st),
            typeof(GeneralSetting_GameOutput),
            new FrameworkPropertyMetadata(new DAP_config_st(), FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnPropertyChanged));

        public DAP_config_st dap_config_st
        {
            get => (DAP_config_st)GetValue(DAP_Config_Property);
            set
            {
                try { SetValue(DAP_Config_Property, value); }
                catch { }
            }
        }

        // true while the UI is filled from a config, so the change handlers do not echo it back
        private bool _updatingFromConfig = false;

        private static void OnPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is GeneralSetting_GameOutput control && e.NewValue is DAP_config_st newData)
            {
                control._updatingFromConfig = true;
                try
                {
                    if (control.Slider_maxgame_output != null) control.Slider_maxgame_output.SliderValue = newData.payloadPedalConfig_.maxGameOutput;
                    if (control.CheckBox_JoystickOutput != null) control.CheckBox_JoystickOutput.IsChecked = newData.payloadPedalConfig_.travelAsJoystickOutput_u8 == 1;
                }
                catch (Exception) { }
                finally
                {
                    control._updatingFromConfig = false;
                }
            }
        }

        public event EventHandler<DAP_config_st> ConfigChanged;
        protected void ConfigChangedEvent(DAP_config_st newValue)
        {
            ConfigChanged?.Invoke(this, newValue);
        }

        private void Slider_maxgame_output_SliderValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_updatingFromConfig) return;
            var tmp = dap_config_st;
            if (tmp.payloadPedalConfig_.maxGameOutput == (byte)e.NewValue) return;
            tmp.payloadPedalConfig_.maxGameOutput = (byte)e.NewValue;
            dap_config_st = tmp;
            ConfigChangedEvent(dap_config_st);
        }

        private void SetTravelAsJoystickOutput(byte value)
        {
            if (_updatingFromConfig) return;
            var tmp = dap_config_st;
            if (tmp.payloadPedalConfig_.travelAsJoystickOutput_u8 == value) return;
            tmp.payloadPedalConfig_.travelAsJoystickOutput_u8 = value;
            dap_config_st = tmp;
            ConfigChangedEvent(dap_config_st);
        }

        private void CheckBox_JoystickOutput_Checked(object sender, RoutedEventArgs e)
        {
            SetTravelAsJoystickOutput(1);
        }

        private void CheckBox_JoystickOutput_Unchecked(object sender, RoutedEventArgs e)
        {
            SetTravelAsJoystickOutput(0);
        }
    }
}
