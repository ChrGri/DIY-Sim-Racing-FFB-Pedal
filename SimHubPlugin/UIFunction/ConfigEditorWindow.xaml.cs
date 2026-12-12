using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Navigation;

namespace DiyFfbPedal.UIFunction
{
    public partial class ConfigEditorWindow : Window
    {
        private readonly DIYFFBPedalControlUI _owner;
        public bool AllowClose { get; set; }

        // Own layout widths: the step pages follow this window, not the plugin page (see UIStyles/LayoutMetrics.cs).
        private readonly UIStyles.LayoutMetrics _layoutMetrics = new UIStyles.LayoutMetrics();
        private const double MinStepWidth = 630;  // window at MinWidth
        private const double MaxStepWidth = 1400;

        public ConfigEditorWindow(DIYFFBPedalControlUI owner)
        {
            _owner = owner;
            UIStyles.LayoutMetrics.SetMetrics(this, _layoutMetrics);
            InitializeComponent();

            // Servo register editor lives in the Servo step; the plugin UI forwards Modbus ACKs to it
            ServoRegisterPanel.Attach(owner);
            if (owner != null) owner._servoRegisterPanel = ServoRegisterPanel;
        }

        private void EditorBody_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            // column 2 (*) is the step column; its width depends only on the window, not on the content
            if (EditorBody.ColumnDefinitions.Count > 2)
            {
                _layoutMetrics.SetStepColumnWidth(EditorBody.ColumnDefinitions[2].ActualWidth, MinStepWidth, MaxStepWidth);
            }
        }

        private void Window_Closing(object sender, CancelEventArgs e)
        {
            if (!AllowClose)
            {
                e.Cancel = true;
                Hide();
            }
        }

        // Forward events to DIYFFBPedalControlUI handlers
        private void Tab_ConfigChanged(object sender, DAP_config_st e) => _owner?.Tab_ConfigChanged(sender, e);
        private void Setup_ConfigChanged(object sender, DAP_config_st e) => _owner?.Setup_ConfigChanged(sender, e);
        private void Tab_SettingsChanged(object sender, DIYFFBPedalSettings e) => _owner?.Tab_SettingsChanged(sender, e);
        private void Tab_CalculationChanged(object sender, CalculationVariables e) => _owner?.Tab_CalculationChanged(sender, e);
        private void EffectsTab_SelectionChanged(object sender, SelectionChangedEventArgs e) => _owner?.TabControl_SelectionChanged_1(sender, e);
        private void BtnOnlineProfile_Click(object sender, RoutedEventArgs e) => _owner?.btn_OnlineProfile_Click(sender, e);
        private void Toggle_KeepHardware_Changed(object sender, RoutedEventArgs e) => _owner?.Toggle_KeepHardware_Changed(sender, e);
        private void Toggle_HardwareLock_Changed(object sender, RoutedEventArgs e) => _owner?.Toggle_HardwareLock_Changed(sender, e);
        private void CopyHardwareToOtherPedals_Click(object sender, RoutedEventArgs e) => _owner?.CopyHardwareToOtherPedals_Click(sender, e);
        private void StoreHardwareOnPedal_Click(object sender, RoutedEventArgs e) => _owner?.StoreHardwareOnPedal_Click(sender, e);
        private void HelpLink_RequestNavigate(object sender, RequestNavigateEventArgs e) => _owner?.HelpLink_RequestNavigate(sender, e);
        private void BtnOverwriteConfig_Click(object sender, RoutedEventArgs e) => _owner?.BtnOverwriteConfig_Click(sender, e);
        private void BtnSaveAsConfig_Click(object sender, RoutedEventArgs e) => _owner?.BtnSaveAsConfig_Click(sender, e);
        private void BtnSetStartup_Click(object sender, RoutedEventArgs e) => _owner?.BtnSetStartup_Click(sender, e);
        private void StepNav_Checked(object sender, RoutedEventArgs e) => _owner?.StepNav_Checked(sender, e);
        private void GuideDocs_Click(object sender, RoutedEventArgs e) => _owner?.GuideDocs_Click(sender, e);
        private void GuideBack_Click(object sender, RoutedEventArgs e) => _owner?.GuideBack_Click(sender, e);
        private void GuideNext_Click(object sender, RoutedEventArgs e) => _owner?.GuideNext_Click(sender, e);

        private void Servo_Tab_ServoRegisterValueChanged(object sender, ServoRegisterEntry e) => _owner?.Servo_Tab_ServoRegisterValueChanged(sender, e);
        private void Servo_Tab_ServoModbusReadRequested(object sender, ushort e) => _owner?.Servo_Tab_ServoModbusReadRequested(sender, e);
        private void Servo_Tab_ServoModbusBatchReadRequested(object sender, System.Collections.Generic.List<ushort> e) => _owner?.Servo_Tab_ServoModbusBatchReadRequested(sender, e);
        private void Servo_Tab_FlashToServoRequested(object sender, EventArgs e) => _owner?.Servo_Tab_FlashToServoRequested(sender, e);
        private void Servo_Tab_ResetToFactoryRequested(object sender, EventArgs e) => _owner?.Servo_Tab_ResetToFactoryRequested(sender, e);
        private void Servo_Tab_OpenServoRegisterWindowRequested(object sender, EventArgs e) => _owner?.Servo_Tab_OpenServoRegisterWindowRequested(sender, e);
    }
}
