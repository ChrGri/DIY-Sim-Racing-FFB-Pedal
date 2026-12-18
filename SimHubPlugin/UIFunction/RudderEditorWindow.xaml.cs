using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;

namespace DiyFfbPedal.UIFunction
{
    /// <summary>
    /// Rudder configuration popup window, opened from the Rudder button in System Tools.
    /// Created once by the plugin UI and hidden on close.
    /// </summary>
    public partial class RudderEditorWindow : Window
    {
        private readonly DIYFFBPedalControlUI _owner;
        public bool AllowClose { get; set; }

        private readonly UIStyles.LayoutMetrics _layoutMetrics = new UIStyles.LayoutMetrics();
        private const double TileToStep = 20;

        public RudderEditorWindow(DIYFFBPedalControlUI owner)
        {
            _owner = owner;
            UIStyles.LayoutMetrics.SetMetrics(this, _layoutMetrics);
            InitializeComponent();
        }

        private void RudderBody_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            _layoutMetrics.SetStepColumnWidth(RudderBody.ActualWidth + TileToStep, 500, 1400);
        }

        private void Window_Closing(object sender, CancelEventArgs e)
        {
            if (!AllowClose)
            {
                e.Cancel = true;
                Hide();
            }
        }

        private void btn_RudderDocs_Click(object sender, RoutedEventArgs e) => _owner?.btn_RudderDocs_Click(sender, e);
        private void RudderMode_SelectionChanged(object sender, SelectionChangedEventArgs e) => _owner?.RudderMode_SelectionChanged(sender, e);
        private void RudderPedalPair_SelectionChanged(object sender, SelectionChangedEventArgs e) => _owner?.RudderPedalPair_SelectionChanged(sender, e);
        private void btn_rudder_initialize_Click(object sender, RoutedEventArgs e) => _owner?.btn_rudder_initialize_Click(sender, e);
        private void btn_rudder_brake_Click(object sender, RoutedEventArgs e) => _owner?.btn_rudder_brake_Click(sender, e);
        private void Tab_SettingsChanged(object sender, DIYFFBPedalSettings e) => _owner?.Tab_SettingsChanged(sender, e);
        private void Rudder_ConfigChanged(object sender, DAP_config_st e) => _owner?.Rudder_ConfigChanged(sender, e);
        private void Tab_CalculationChanged(object sender, CalculationVariables e) => _owner?.Tab_CalculationChanged(sender, e);
    }
}
