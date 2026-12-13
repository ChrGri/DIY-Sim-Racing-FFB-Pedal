using System.ComponentModel;
using System.Windows;

namespace DiyFfbPedal.UIFunction
{
    /// <summary>
    /// Profile and shortcut editor popup window, opened from the "Edit Profile" button on HOME.
    /// Created once by the plugin UI and hidden on close so profile/shortcut bindings stay alive.
    /// </summary>
    public partial class ProfileEditorWindow : Window
    {
        private readonly DIYFFBPedalControlUI _owner;
        public bool AllowClose { get; set; }

        public ProfileEditorWindow(DIYFFBPedalControlUI owner)
        {
            _owner = owner;
            InitializeComponent();
        }

        private void Window_Closing(object sender, CancelEventArgs e)
        {
            if (!AllowClose)
            {
                e.Cancel = true;
                Hide();
                _owner?.RefreshHomeProfiles();
            }
        }
    }
}
