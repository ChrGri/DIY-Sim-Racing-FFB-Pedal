using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Forms;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Shapes;

namespace DiyFfbPedal.UIFunction
{
    /// <summary>
    /// GeneralSetting_PedalSetting.xaml 的互動邏輯
    /// </summary>
    public partial class GeneralSetting_PedalSetting : System.Windows.Controls.UserControl
    {
        public GeneralSetting_PedalSetting()
        {
            InitializeComponent();
            dap_config_st = default; 
        }
        
        public static readonly DependencyProperty DAP_Config_Property = DependencyProperty.Register(
            nameof(dap_config_st),
            typeof(DAP_config_st),
            typeof(GeneralSetting_PedalSetting),
            new FrameworkPropertyMetadata(new DAP_config_st(), FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnPropertyChanged));
        

        public DAP_config_st dap_config_st
        {

            get
            {
                return (DAP_config_st)GetValue(DAP_Config_Property);
            }
            set
            {
                try
                {
                    SetValue(DAP_Config_Property, value);
                }
                catch
                { }
                
            }
        }

        public static readonly DependencyProperty Settings_Property = DependencyProperty.Register(
            nameof(Settings),
            typeof(DIYFFBPedalSettings),
            typeof(GeneralSetting_PedalSetting),
            new FrameworkPropertyMetadata(new DIYFFBPedalSettings(), FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnSettingsChanged));

        public DIYFFBPedalSettings Settings
        {
            get => (DIYFFBPedalSettings)GetValue(Settings_Property);
            set 
            {
                SetValue(Settings_Property, value);
                updateUI();
            } 
        }

        public static readonly DependencyProperty Cauculation_Property = DependencyProperty.Register(
            nameof(calculation),
            typeof(CalculationVariables),
            typeof(GeneralSetting_PedalSetting),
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

        private static void OnSettingsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {

        }
        private void updateUI()
        {
        }

        // Load cell capacity is stored as kg / 2 in loadcell_rating
        private static string FormatLoadcellCapacity(byte rating_u8)
        {
            return (rating_u8 * 2).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        private static string FormatSpindlePitch(byte pitch_u8)
        {
            byte value_u8 = (pitch_u8 == 0) ? (byte)5 : pitch_u8;
            return value_u8.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        private static bool TryParseInt(string text, int min, int max, out int value)
        {
            return int.TryParse(text.Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out value)
                && value >= min && value <= max;
        }

        private void CommitLoadcellCapacity()
        {
            if (TryParseInt(TextBox_LoadcellCapacity.Text, 2, 510, out int capacity_kg))
            {
                byte rating_u8 = (byte)Math.Min(255, (capacity_kg + 1) / 2);
                if (rating_u8 != dap_config_st.payloadPedalConfig_.loadcell_rating)
                {
                    var tmp = dap_config_st;
                    tmp.payloadPedalConfig_.loadcell_rating = rating_u8;
                    dap_config_st = tmp;
                    ConfigChangedEvent(dap_config_st);
                }
            }
            TextBox_LoadcellCapacity.Text = FormatLoadcellCapacity(dap_config_st.payloadPedalConfig_.loadcell_rating);
        }

        private void CommitSpindlePitch()
        {
            if (TryParseInt(TextBox_SpindlePitch.Text, 1, 10, out int pitch))
            {
                if ((byte)pitch != dap_config_st.payloadPedalConfig_.spindlePitch_mmPerRev_u8)
                {
                    var tmp = dap_config_st;
                    tmp.payloadPedalConfig_.spindlePitch_mmPerRev_u8 = (byte)pitch;
                    if (calculation != null) calculation.IsUIRefreshNeeded = true;
                    dap_config_st = tmp;
                    ConfigChangedEvent(dap_config_st);
                }
            }
            TextBox_SpindlePitch.Text = FormatSpindlePitch(dap_config_st.payloadPedalConfig_.spindlePitch_mmPerRev_u8);
        }

        private void HwTextBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key != System.Windows.Input.Key.Enter) return;
            if (sender == TextBox_LoadcellCapacity) CommitLoadcellCapacity();
            else if (sender == TextBox_SpindlePitch) CommitSpindlePitch();
            e.Handled = true;
        }

        private void TextBox_LoadcellCapacity_LostFocus(object sender, RoutedEventArgs e)
        {
            CommitLoadcellCapacity();
        }

        private void TextBox_SpindlePitch_LostFocus(object sender, RoutedEventArgs e)
        {
            CommitSpindlePitch();
        }
        private static void OnPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            //UI update here
            var control = d as GeneralSetting_PedalSetting;
            if (control != null && e.NewValue is DAP_config_st newData)
            {
                //slider

                if (control != null)
                {
                    try
                    {
                        if (control.TextBox_LoadcellCapacity != null && !control.TextBox_LoadcellCapacity.IsKeyboardFocusWithin)
                        {
                            control.TextBox_LoadcellCapacity.Text = FormatLoadcellCapacity(newData.payloadPedalConfig_.loadcell_rating);
                        }
                        if (control.TextBox_SpindlePitch != null && !control.TextBox_SpindlePitch.IsKeyboardFocusWithin)
                        {
                            control.TextBox_SpindlePitch.Text = FormatSpindlePitch(newData.payloadPedalConfig_.spindlePitch_mmPerRev_u8);
                        }
                    }
                    catch (Exception)
                    {
                    }

                    try
                    {
                        //checkbox
                        if (control.CheckBox_WakeOnPluginOnly != null) control.CheckBox_WakeOnPluginOnly.IsChecked = newData.payloadPedalConfig_.wakeOnPluginOnly_u8 == 1;
                        if (control.ComboBox_BrakeResistorMode != null)
                        {
                            int mode = Math.Min((int)newData.payloadPedalConfig_.enableBrakeResistor_u8, BRAKE_RESISTOR_MODE_HARDWARE_CIRCUIT);
                            if (control.ComboBox_BrakeResistorMode.SelectedIndex != mode) control.ComboBox_BrakeResistorMode.SelectedIndex = mode;
                        }
                        if (control.TextBox_BrakeResistorResistance != null)
                        {
                            // the resistance only matters for the firmware-switched resistor
                            control.TextBox_BrakeResistorResistance.IsEnabled = newData.payloadPedalConfig_.enableBrakeResistor_u8 == BRAKE_RESISTOR_MODE_SERVO_BLEEDER_AND_EXTERNAL;
                        }
                        if (control.TextBox_BrakeResistorResistance != null && !control.TextBox_BrakeResistorResistance.IsKeyboardFocusWithin)
                        {
                            control.TextBox_BrakeResistorResistance.Text = FormatBrakeResistorResistance(newData.payloadPedalConfig_.brakeResistorResistance_Ohm_u8);
                        }
                        if (control.CheckBox_InvertLoadcellReading != null) control.CheckBox_InvertLoadcellReading.IsChecked = newData.payloadPedalConfig_.invertLoadcellReading_u8 == 1;
                        if (control.CheckBox_InvertMotorDir != null) control.CheckBox_InvertMotorDir.IsChecked = newData.payloadPedalConfig_.invertMotorDirection_u8 == 1;
                        if (control.CheckBox_StepLossRecov != null)
                        {
                            if (((newData.payloadPedalConfig_.stepLossFunctionFlags_u8 >> 0) & 1) == 1)
                            {
                                control.CheckBox_StepLossRecov.IsChecked = true;
                            }
                            else
                            {
                                control.CheckBox_StepLossRecov.IsChecked = false;
                            }
                        }
                        if (control.CheckBox_CrashDetection != null)
                        {
                            if (((newData.payloadPedalConfig_.stepLossFunctionFlags_u8 >> 1) & 1) == 1)
                            {
                                control.CheckBox_CrashDetection.IsChecked = true;
                            }
                            else
                            {
                                control.CheckBox_CrashDetection.IsChecked = false;
                            }
                        }


                    }
                    catch (Exception)
                    {                         
                    }

                }
            }

        }
        private static void OnCalculationChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var control = d as GeneralSetting_PedalSetting;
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

        public event EventHandler<CalculationVariables> CalculationChanged;
        protected void CalculationChangedEvent(CalculationVariables newValue)
        {
            CalculationChanged?.Invoke(this, newValue);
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
        private void CheckBox_StepLossRecov_Checked(object sender, RoutedEventArgs e)
        {
            var tmp = dap_config_st;
            tmp.payloadPedalConfig_.stepLossFunctionFlags_u8 |= (1 << 0);
            dap_config_st = tmp;
            ConfigChangedEvent(dap_config_st);
        }
        private void CheckBox_StepLossRecov_Unchecked(object sender, RoutedEventArgs e)
        {
            
            var tmp_class = dap_config_st;
            byte tmp = dap_config_st.payloadPedalConfig_.stepLossFunctionFlags_u8;
            tmp = (byte)(tmp & ~(1 << 0));
            tmp_class.payloadPedalConfig_.stepLossFunctionFlags_u8 = tmp;
            dap_config_st = tmp_class;
            ConfigChangedEvent(dap_config_st);
        }
        private void CheckBox_CrashDetection_Checked(object sender, RoutedEventArgs e)
        {
            var tmp_class = dap_config_st;
            tmp_class.payloadPedalConfig_.stepLossFunctionFlags_u8 |= (1 << 1);
            dap_config_st = tmp_class;
            ConfigChangedEvent(dap_config_st);
        }
        private void CheckBox_CrashDetection_Unchecked(object sender, RoutedEventArgs e)
        {

            byte tmp = dap_config_st.payloadPedalConfig_.stepLossFunctionFlags_u8;
            tmp = (byte)(tmp & ~(1 << 1));
            var tmp_class = dap_config_st;
            tmp_class.payloadPedalConfig_.stepLossFunctionFlags_u8 = tmp;
            dap_config_st = tmp_class;
            ConfigChangedEvent(dap_config_st);
        }


        private void CheckBox_InvertLoadcellReading_Checked(object sender, RoutedEventArgs e)
        {
            var tmp = dap_config_st;
            tmp.payloadPedalConfig_.invertLoadcellReading_u8 = (byte)1;
            dap_config_st = tmp;
            ConfigChangedEvent(dap_config_st);
        }

        private void CheckBox_InvertLoadcellReading_Unchecked(object sender, RoutedEventArgs e)
        {
            var tmp = dap_config_st;
            tmp.payloadPedalConfig_.invertLoadcellReading_u8 = (byte)0;
            dap_config_st = tmp;
            ConfigChangedEvent(dap_config_st);
        }

        private void CheckBox_InvertMotorDir_Checked(object sender, RoutedEventArgs e)
        {
            var tmp = dap_config_st;
            tmp.payloadPedalConfig_.invertMotorDirection_u8 = (byte)1;
            dap_config_st = tmp;
            ConfigChangedEvent(dap_config_st);
        }

        private void CheckBox_InvertMotorDir_Unchecked(object sender, RoutedEventArgs e)
        {
            var tmp = dap_config_st;
            tmp.payloadPedalConfig_.invertMotorDirection_u8 = (byte)0;
            dap_config_st = tmp;
            ConfigChangedEvent(dap_config_st);
        }

        private void CheckBox_WakeOnPluginOnly_Checked(object sender, RoutedEventArgs e)
        {
            var tmp = dap_config_st;
            tmp.payloadPedalConfig_.wakeOnPluginOnly_u8 = (byte)1;
            dap_config_st = tmp;
            ConfigChangedEvent(dap_config_st);
        }

        private void CheckBox_WakeOnPluginOnly_Unchecked(object sender, RoutedEventArgs e)
        {
            var tmp = dap_config_st;
            tmp.payloadPedalConfig_.wakeOnPluginOnly_u8 = (byte)0;
            dap_config_st = tmp;
            ConfigChangedEvent(dap_config_st);
        }

        // values of enableBrakeResistor_u8 (= BRAKE_RESISTOR_MODE_* in the firmware)
        private const int BRAKE_RESISTOR_MODE_SERVO_BLEEDER = 0;
        private const int BRAKE_RESISTOR_MODE_SERVO_BLEEDER_AND_EXTERNAL = 1;
        private const int BRAKE_RESISTOR_MODE_HARDWARE_CIRCUIT = 2;

        private void ComboBox_BrakeResistorMode_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // the XAML default selection fires during InitializeComponent: not a user change
            if (ComboBox_BrakeResistorMode == null || !ComboBox_BrakeResistorMode.IsLoaded)
            {
                return;
            }
            int mode = ComboBox_BrakeResistorMode.SelectedIndex;
            if (mode < BRAKE_RESISTOR_MODE_SERVO_BLEEDER || mode > BRAKE_RESISTOR_MODE_HARDWARE_CIRCUIT)
            {
                return;
            }
            if (TextBox_BrakeResistorResistance != null)
            {
                TextBox_BrakeResistorResistance.IsEnabled = mode == BRAKE_RESISTOR_MODE_SERVO_BLEEDER_AND_EXTERNAL;
            }
            if (dap_config_st.payloadPedalConfig_.enableBrakeResistor_u8 != (byte)mode)
            {
                var tmp = dap_config_st;
                tmp.payloadPedalConfig_.enableBrakeResistor_u8 = (byte)mode;
                dap_config_st = tmp;
                ConfigChangedEvent(dap_config_st);
            }
        }

        // Brake resistor resistance in whole Ohm (0 = firmware default 10 Ohm)
        private static string FormatBrakeResistorResistance(byte resistance_Ohm_u8)
        {
            byte value_u8 = (resistance_Ohm_u8 == 0) ? (byte)10 : resistance_Ohm_u8;
            return value_u8.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        private void CommitBrakeResistorResistance()
        {
            string text = TextBox_BrakeResistorResistance.Text.Trim();
            if (int.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int resistance_Ohm)
                && resistance_Ohm >= 1 && resistance_Ohm <= 255)
            {
                byte value_u8 = (byte)resistance_Ohm;
                if (value_u8 != dap_config_st.payloadPedalConfig_.brakeResistorResistance_Ohm_u8)
                {
                    var tmp = dap_config_st;
                    tmp.payloadPedalConfig_.brakeResistorResistance_Ohm_u8 = value_u8;
                    dap_config_st = tmp;
                    ConfigChangedEvent(dap_config_st);
                }
            }
            // invalid input reverts; valid input is shown normalized
            TextBox_BrakeResistorResistance.Text = FormatBrakeResistorResistance(dap_config_st.payloadPedalConfig_.brakeResistorResistance_Ohm_u8);
        }

        private void TextBox_BrakeResistorResistance_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == System.Windows.Input.Key.Enter)
            {
                CommitBrakeResistorResistance();
                e.Handled = true;
            }
        }

        private void TextBox_BrakeResistorResistance_LostFocus(object sender, RoutedEventArgs e)
        {
            CommitBrakeResistorResistance();
        }
    }
}

