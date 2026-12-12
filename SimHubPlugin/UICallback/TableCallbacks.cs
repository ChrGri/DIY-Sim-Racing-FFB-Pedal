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

        internal void SelectMainTab(int tabIndex)
        {
            if (Function_Tab_seleciton != null && tabIndex >= 0 && tabIndex < Function_Tab_seleciton.Items.Count)
            {
                Function_Tab_seleciton.SelectedIndex = tabIndex;
            }
        }

        private void Tab_main_1_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            updateTheGuiFromConfig();
        }

        private void Function_Tab_seleciton_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ReferenceEquals(e.Source, Function_Tab_seleciton))
            {
                if (Plugin?.Settings != null && Function_Tab_seleciton.SelectedIndex >= 0)
                {
                    if (Plugin.Settings.main_tab_selected != Function_Tab_seleciton.SelectedIndex)
                    {
                        Plugin.Settings.main_tab_selected = Function_Tab_seleciton.SelectedIndex;
                        Plugin.SavePluginSettings();
                    }
                }

                bool isLivePlot = Tab_LivePlot != null && Tab_LivePlot.IsSelected;
                bool isPoppedOut = _livePlotWindow != null && _livePlotWindow.IsLoaded;
                if (!isPoppedOut)
                {
                    LivePlotSection?.OnTabSelected(isLivePlot);
                }
            }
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
