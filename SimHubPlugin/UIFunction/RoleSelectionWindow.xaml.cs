using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace DiyFfbPedal.UIFunction
{
    public partial class RoleSelectionWindow : Window
    {
        private readonly WiredAssignmentWindow _wiredWindow;
        private readonly WirelessDiscoveryPairingWindow _discoveryWindow;

        public bool AllowClose { get; set; }

        public RoleSelectionWindow(
            WiredAssignmentWindow wiredWindow,
            BridgeEditorWindow bridgeEditorWindow,
            WirelessDiscoveryPairingWindow discoveryWindow)
        {
            InitializeComponent();
            _wiredWindow = wiredWindow;
            _discoveryWindow = discoveryWindow;

            if (_wiredWindow != null)
            {
                _wiredWindow.EmbeddedCloseRequested = Hide;
                HostWired.Content = DetachContentWithResources(_wiredWindow);
            }
            if (bridgeEditorWindow != null)
            {
                HostBridgeUsb.Content = DetachContentWithResources(bridgeEditorWindow);
            }
            if (_discoveryWindow != null)
            {
                HostWirelessDiscovery.Content = DetachContentWithResources(_discoveryWindow);
            }
        }

        private static object DetachContentWithResources(Window source)
        {
            object content = source.Content;
            source.Content = null;

            if (content is FrameworkElement fe && source.Resources != null)
            {
                // Preserve any styles/resources defined in the original Window.Resources (e.g. ThemedTabControl).
                var merged = new ResourceDictionary();
                foreach (ResourceDictionary dict in source.Resources.MergedDictionaries)
                {
                    merged.MergedDictionaries.Add(dict);
                }
                foreach (object key in source.Resources.Keys)
                {
                    merged[key] = source.Resources[key];
                }
                fe.Resources.MergedDictionaries.Insert(0, merged);
            }

            return content;
        }

        public void SelectTab(int index)
        {
            if (index >= 0 && index < TabRoles.Items.Count)
            {
                TabRoles.SelectedIndex = index;
            }
        }

        private void TabRoles_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded) return;
            if (TabRoles.SelectedIndex == 0)
            {
                _wiredWindow?.RefreshStatus();
            }
            else if (TabRoles.SelectedIndex == 2)
            {
                _discoveryWindow?.RefreshExistingTable();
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

        private void Window_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                Hide();
            }
        }
    }
}
