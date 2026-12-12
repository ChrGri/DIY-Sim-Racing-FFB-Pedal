using System.ComponentModel;
using System.Windows;

namespace DiyFfbPedal.UIFunction
{
    /// <summary>
    /// Bridge configuration (wireless channel, MAC pairing table). Opened from the Bridge card on HOME.
    /// Created once by the plugin UI and only hidden on close, like the Config Editor.
    /// </summary>
    public partial class BridgeEditorWindow : Window
    {
        public bool AllowClose { get; set; }

        // Own layout widths: the wireless tile follows this window (see UIStyles/LayoutMetrics.cs)
        private readonly UIStyles.LayoutMetrics _layoutMetrics = new UIStyles.LayoutMetrics();
        private const double TileToStep = 20;   // StepWidth - TileWidth (707 - 687)

        public BridgeEditorWindow()
        {
            UIStyles.LayoutMetrics.SetMetrics(this, _layoutMetrics);
            InitializeComponent();
        }

        private void EditorBody_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            // tile fills the body width
            _layoutMetrics.SetStepColumnWidth(EditorBody.ActualWidth + TileToStep, 500, 1400);
        }

        private void Window_Closing(object sender, CancelEventArgs e)
        {
            if (!AllowClose)
            {
                e.Cancel = true;
                Hide();
            }
        }
    }
}
