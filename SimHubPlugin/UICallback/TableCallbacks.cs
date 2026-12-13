using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Controls;

namespace DiyFfbPedal
{
    public partial class DIYFFBPedalControlUI : System.Windows.Controls.UserControl
    {
        private uint GetSelectedPedalIndex()
        {
            return indexOfSelectedPedal_u;
        }

        internal void SelectPedalTab(uint pedalIndex)
        {
            if (pedalIndex > 2) pedalIndex = 1;
            indexOfSelectedPedal_u = pedalIndex;
            if (Plugin != null)
            {
                Plugin.Settings.table_selected = indexOfSelectedPedal_u;
                Plugin._calculations.Update_CV1_textbox = true;
                Plugin._calculations.Update_CV2_textbox = true;
                Plugin._calculations.Update_CV3_textbox = true;
                Plugin._calculations.Update_CV4_textbox = true;
                Plugin._calculations.OTASettingUpdate_b = true;
                Plugin.ConfigLiveService?.NotifyPedalTabChanged();
                updateTheGuiFromConfig();
                Plugin.ConfigService?.RefreshConfigList();
                UpdatePedalStepStatus();
            }
        }

        private void Tab_main_1_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            updateTheGuiFromConfig();
        }

        internal void TabControl_SelectionChanged_1(object sender, SelectionChangedEventArgs e)
        {
            if (Plugin != null)
            {
                //Update_CV_textbox = true;
                Plugin._calculations.Update_CV1_textbox = true;
                Plugin._calculations.Update_CV2_textbox = true;
                Plugin._calculations.Update_CV3_textbox = true;
                Plugin._calculations.Update_CV4_textbox = true;
                Plugin._calculations.OTASettingUpdate_b = true;
                updateTheGuiFromConfig();
            }

        }
    }
}
