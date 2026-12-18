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

            // Grow the window so the current step fits without scrolling (up to the screen height)
            IsVisibleChanged += (s, e) =>
            {
                if (IsVisible) Dispatcher.BeginInvoke(new Action(FitHeightToContent), System.Windows.Threading.DispatcherPriority.Loaded);
            };
            StepTabs.SelectionChanged += (s, e) =>
            {
                if (e.OriginalSource == StepTabs && IsVisible)
                    Dispatcher.BeginInvoke(new Action(FitHeightToContent), System.Windows.Threading.DispatcherPriority.Loaded);
            };
        }

        /// <summary>
        /// Makes the window taller when the content of the current step does not fit, limited to the work area of the
        /// screen the window is on. Never shrinks the window, so a size chosen by the user is kept.
        /// </summary>
        private void FitHeightToContent()
        {
            if (!IsVisible || WindowState != WindowState.Normal) return;
            UpdateLayout();
            if (!(StepTabs.SelectedContent is ScrollViewer sv)) return;

            double missing = sv.ExtentHeight - sv.ViewportHeight;
            if (missing <= 1) return;

            Rect work = GetWorkArea();
            double target = Math.Min(ActualHeight + Math.Ceiling(missing) + 2, work.Height);
            if (target <= ActualHeight + 1) return;

            Height = target;
            if (Top + target > work.Bottom) Top = Math.Max(work.Top, work.Bottom - target);
        }

        /// <summary>Work area (without taskbar) of the screen this window is on, in WPF units.</summary>
        private Rect GetWorkArea()
        {
            try
            {
                IntPtr handle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
                var area = System.Windows.Forms.Screen.FromHandle(handle).WorkingArea;
                var source = PresentationSource.FromVisual(this);
                if (source?.CompositionTarget != null)
                {
                    var m = source.CompositionTarget.TransformFromDevice;
                    Point topLeft = m.Transform(new Point(area.Left, area.Top));
                    Point bottomRight = m.Transform(new Point(area.Right, area.Bottom));
                    return new Rect(topLeft, bottomRight);
                }
            }
            catch
            {
                // fall back to the primary screen
            }
            return SystemParameters.WorkArea;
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

        private void Servo_Tab_OpenServoRegisterWindowRequested(object sender, EventArgs e) => _owner?.Servo_Tab_OpenServoRegisterWindowRequested(sender, e);
    }
}
