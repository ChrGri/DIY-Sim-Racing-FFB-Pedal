using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace DiyFfbPedal
{
    /// <summary>
    /// Guided PEDALS page: a step navigator (SETUP steps once per pedal, then TUNE steps per profile),
    /// a guide card telling the user what to do on the current step, the hardware keep/lock/copy actions
    /// and the help footer.
    /// </summary>
    public partial class DIYFFBPedalControlUI : System.Windows.Controls.UserControl
    {
        private const string WikiUrl = "https://github.com/ChrGri/DIY-Sim-Racing-FFB-Pedal/wiki";
        private const string DocsWikiUrl = "https://github.com/ChrGri/DIY-Sim-Racing-FFB-Pedal/blob/develop/docs/wiki";
        private const int PedalStepCount = 7;
        private const int SaveStep = PedalStepCount - 1;
        private const int SetupStepCount = 2;

        private sealed class PedalStepGuide
        {
            public string Title;
            public string Text;
            public string Url;
        }

        private static readonly PedalStepGuide[] PedalStepGuides =
        {
            new PedalStepGuide
            {
                Title = "Enter your hardware",
                Text = "Enter the values of your build: load cell capacity, spindle pitch, regen handling and the kinematics (A–D). " +
                       "Press the pedal by hand: the force must rise, otherwise switch 'Invert load cell signal'. If homing runs away from the endstop, switch 'Invert servo direction'. " +
                       "Hardware values take effect once they are stored on the pedal and the pedal restarts.",
                Url = DocsWikiUrl + "/Getting-started.md#5-set-up-and-tune-the-pedal-config-editor",
            },
            new PedalStepGuide
            {
                Title = "Set up the servo",
                Text = "In 'Servo Registers' below, press 'Load from servo', then 'Reset to recommended' and 'Flash to servo'. Power-cycle the servo afterwards. " +
                       "Do this once per servo and again after a firmware update. Increase the homing endstop threshold if homing stops before full travel.",
                Url = WikiUrl + "/iSV57-Servo-Register-Tuning-Guide",
            },
            new PedalStepGuide
            {
                Title = "Shape the force curve",
                Text = "Set the travel range, the preload and the maximum force, then shape the curve (right-click adds or removes points). " +
                       "Changes apply live. Save them in the last step (Save) or any time with the buttons at the top of this window.",
                Url = WikiUrl + "/Pedal-theory",
            },
            new PedalStepGuide
            {
                Title = "Tune dynamics and filter",
                Text = "Pedal mass, damping and friction define how the pedal moves; the soft endstop how it stops. " +
                       "The load cell filter trades smoothness against delay. Change one value at a time and watch the Live Plot (HOME -> System Tools).",
                Url = WikiUrl + "/Admittance-model",
            },
            new PedalStepGuide
            {
                Title = "Map the game output",
                Text = "The game output curve maps pedal input to what the game receives. Limit the max game output if needed, " +
                       "and choose whether the game sees force (typical for a brake) or travel (clutch, throttle).",
                Url = WikiUrl + "/Pedal-Joystick-out-and-comunication-with-Simhub",
            },
            new PedalStepGuide
            {
                Title = "Add effects",
                Text = "ABS/TC and bite point vibrations, the minimum force for effects and your own scripted effects. " +
                       "Which effects are active per game or car is set in the profiles (HOME -> System card -> Manage...).",
                Url = WikiUrl + "/Pedal-Effects",
            },
            new PedalStepGuide
            {
                Title = "Save your settings",
                Text = "Save your changes in a config file ('Overwrite current config' or 'Save As...'), then 'Save to pedal': " +
                       "the pedal stores this config and starts with it, also without SimHub. Restart the pedal if you changed hardware values.",
                Url = DocsWikiUrl + "/Getting-started.md#saving-configs",
            },
        };

        private DispatcherTimer _pedalStepTimer;
        private int _currentPedalStep = -1;
        private bool _updatingStepFlowUi = false;
        // TUNE steps the user went through with Next/Finish (per pedal, this session), shown with a check like the guided pairing
        private readonly bool[,] _tuneStepDone = new bool[3, PedalStepCount];

        private static readonly Brush StepOkBrush = new SolidColorBrush(Color.FromRgb(0x4A, 0xDE, 0x80));
        private static readonly Brush StepWarnBrush = new SolidColorBrush(Color.FromRgb(0xFB, 0xBF, 0x24));
        private static readonly Brush PedalOffBrush = new SolidColorBrush(Color.FromRgb(0x55, 0x55, 0x55));

        /// <summary>Restores the last step and starts the status refresh. Called once the plugin is assigned.</summary>
        internal void InitPedalStepFlow()
        {
            int step = Plugin?.Settings != null ? Plugin.Settings.pedal_step_selected : 0;
            SelectPedalStep(step);
            if (_pedalStepTimer == null)
            {
                _pedalStepTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1000) };
                _pedalStepTimer.Tick += (s, e) => UpdatePedalStepStatus();
                _pedalStepTimer.Start();
            }
            UpdatePedalStepStatus();
        }

        internal void SelectPedalStep(int step)
        {
            step = Math.Max(0, Math.Min(PedalStepCount - 1, step));
            if (_configEditorWindow != null && _configEditorWindow.FindName("StepNav_" + step) is RadioButton nav)
            {
                if (nav.IsChecked == true) ShowPedalStep(step);
                else nav.IsChecked = true; // raises StepNav_Checked
            }
        }

        internal void StepNav_Checked(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement fe && int.TryParse(Convert.ToString(fe.Tag), out int step))
            {
                ShowPedalStep(step);
            }
        }

        private void ShowPedalStep(int step)
        {
            if (StepTabs == null) return;
            bool changed = step != _currentPedalStep;
            _currentPedalStep = step;
            StepTabs.SelectedIndex = step;

            PedalStepGuide guide = PedalStepGuides[step];
            GuideStepCaption.Text = $"STEP {step + 1} OF {PedalStepCount}";
            GuideTitle.Text = guide.Title;
            GuideText.Text = guide.Text;
            GuideBackButton.IsEnabled = step > 0;
            GuideNextButton.Content = step >= PedalStepCount - 1 ? "Finish" : "Next →";

            if (Plugin?.Settings != null && Plugin.Settings.pedal_step_selected != step)
            {
                Plugin.Settings.pedal_step_selected = step;
            }
            if (changed && Plugin != null)
            {
                updateTheGuiFromConfig();
            }
        }

        internal void GuideBack_Click(object sender, RoutedEventArgs e)
        {
            SelectPedalStep(_currentPedalStep - 1);
        }

        internal void GuideNext_Click(object sender, RoutedEventArgs e)
        {
            uint pedal = indexOfSelectedPedal_u;
            if (_currentPedalStep >= SetupStepCount && _currentPedalStep < SaveStep && pedal < 3)
            {
                _tuneStepDone[pedal, _currentPedalStep] = true;
                UpdatePedalStepStatus();
            }
            if (_currentPedalStep >= PedalStepCount - 1)
            {
                // Finish: like the guided pairing, close the editor (it is only hidden; the last step is remembered)
                _configEditorWindow?.Close();
                return;
            }
            SelectPedalStep(_currentPedalStep + 1);
        }

        internal void GuideDocs_Click(object sender, RoutedEventArgs e)
        {
            int step = Math.Max(0, _currentPedalStep);
            OpenUrl(PedalStepGuides[step].Url);
        }

        internal void BtnOverwriteConfig_Click(object sender, RoutedEventArgs e)
        {
            if (Plugin == null || Listbox_PedalConfig == null) return;
            if (!Listbox_PedalConfig.OverwriteEditingConfig())
            {
                Listbox_PedalConfig.SaveAsConfig();
            }
            UpdatePedalStepStatus();
            HomeDashboardSection?.RefreshAllCards();
        }

        internal void BtnSaveAsConfig_Click(object sender, RoutedEventArgs e)
        {
            if (Plugin == null || Listbox_PedalConfig == null) return;
            Listbox_PedalConfig.SaveAsConfig();
            UpdatePedalStepStatus();
            HomeDashboardSection?.RefreshAllCards();
        }

        /// <summary>'Save to pedal': stores the current config in the pedal (EEPROM), so it starts with it also without SimHub.</summary>
        internal void BtnSetStartup_Click(object sender, RoutedEventArgs e)
        {
            if (Plugin == null || Listbox_PedalConfig == null) return;
            int pedal = (int)indexOfSelectedPedal_u;
            if (!IsHomePedalConnected(pedal))
            {
                System.Windows.MessageBox.Show($"Connect the {PedalName(pedal)} first, then save to the pedal.", "Save to pedal", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (!Listbox_PedalConfig.SetEditingConfigAsStartup())
            {
                System.Windows.MessageBox.Show("Save your changes in a config file first ('Overwrite current config' or 'Save As...').", "Save to pedal", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            ToastNotification($"{PedalName(pedal)}: saved to pedal", "The pedal starts with this config, also without SimHub.");
            UpdatePedalStepStatus();
            HomeDashboardSection?.RefreshAllCards();
        }

        internal void HelpLink_RequestNavigate(object sender, System.Windows.Navigation.RequestNavigateEventArgs e)
        {
            OpenUrl(e.Uri.AbsoluteUri);
            e.Handled = true;
        }

        private static void OpenUrl(string url)
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                SimHub.Logging.Current.Error("DIY FFB Pedal: could not open " + url + ": " + ex.Message);
            }
        }

        private void OpenWirelessPairing_Click(object sender, RoutedEventArgs e)
        {
            NavigateToSystemWirelessTab();
        }

        /// <summary>Refreshes the Config Editor target pedal badge, connection status and hardware page toggles.</summary>
        internal void UpdatePedalStepStatus()
        {
            if (Plugin?.Settings == null || Plugin._calculations == null) return;
            try
            {
                int pedal = (int)indexOfSelectedPedal_u;
                if (pedal < 0 || pedal > 2) return;

                string[] names = { "Clutch", "Brake", "Throttle" };
                string[] brushKeys = { "ClutchBrush", "BrakeBrush", "ThrottleBrush" };
                if (EditorPedalName != null)
                {
                    EditorPedalName.Text = names[pedal];
                    if (TryFindResource(brushKeys[pedal]) is Brush b) EditorPedalName.Foreground = b;
                }
                if (_configEditorWindow != null)
                {
                    _configEditorWindow.Title = $"Config Editor - {names[pedal]}";
                }

                if (EditorConfigBadge != null)
                {
                    string cfgEditing = Plugin._calculations.ConfigEditing != null && Plugin._calculations.ConfigEditing.Length > pedal
                        ? Plugin._calculations.ConfigEditing[pedal]
                        : "";
                    bool modified = UIFunction.PedalSaveStatus.Modified(Plugin._calculations, pedal);
                    EditorConfigBadge.Text = UIFunction.PedalSaveStatus.Label(Plugin.Settings, Plugin._calculations, pedal);

                    if (BtnOverwriteConfig != null)
                    {
                        BtnOverwriteConfig.IsEnabled = !string.IsNullOrEmpty(cfgEditing);
                    }
                    if (BtnSetStartup != null)
                    {
                        bool canStartup = !modified && !string.IsNullOrEmpty(cfgEditing);
                        BtnSetStartup.IsEnabled = canStartup;
                        BtnSetStartup.ToolTip = canStartup
                            ? "Store this config in the pedal: it starts with it, also without SimHub"
                            : "Save your changes in a config file first";
                    }
                }

                bool connected = IsHomePedalConnected(pedal);
                bool wireless = Plugin.Settings.Pedal_ESPNow_Sync_flag[pedal];
                if (EditorConnectionText != null)
                {
                    EditorConnectionText.Text = connected
                        ? (wireless ? "Connected · wireless" : "Connected · USB")
                        : (wireless ? "Waiting for wireless connection" : "Not connected");
                    EditorConnectionText.Foreground = connected ? StepOkBrush : (Brush)new SolidColorBrush(Color.FromRgb(0xAB, 0xB4, 0xBE));
                }

                bool locked = Plugin.Settings.HardwareLocked != null && Plugin.Settings.HardwareLocked[pedal];
                bool hasHardware = Plugin.HardwareGuard != null && Plugin.HardwareGuard.HasSnapshot(pedal);
                if (locked) SetStepStatus(StepStatus_0, "✔", StepOkBrush, "Hardware values confirmed and locked");
                else SetStepStatus(StepStatus_0, "!", StepWarnBrush, hasHardware
                    ? "Check the hardware values and lock the page when they are correct"
                    : "Hardware values not set yet");

                bool servoDone = Plugin.Settings.ServoConfigured != null && Plugin.Settings.ServoConfigured.Length > pedal && Plugin.Settings.ServoConfigured[pedal];
                if (servoDone) SetStepStatus(StepStatus_1, "✔", StepOkBrush, "Servo registers written and confirmed by the servo");
                else SetStepStatus(StepStatus_1, "!", StepWarnBrush, "Servo registers not written yet: use 'Flash to servo' in 'Servo Registers'");

                TextBlock[] tuneStatus = { null, null, StepStatus_2, StepStatus_3, StepStatus_4, StepStatus_5 };
                for (int s = SetupStepCount; s < SaveStep; s++)
                {
                    bool done = pedal >= 0 && pedal < 3 && _tuneStepDone[pedal, s];
                    SetStepStatus(tuneStatus[s], done ? "✔" : "", StepOkBrush, done ? "Gone through in this session" : null);
                }

                UpdateSaveStep(pedal, connected);

                _updatingStepFlowUi = true;
                Toggle_KeepHardware.IsChecked = Plugin.Settings.KeepHardwareOnConfigApply;
                Toggle_HardwareLock.IsChecked = locked;
                HardwareInputsPanel.IsEnabled = !locked;
            }
            catch (Exception ex)
            {
                SimHub.Logging.Current.Debug("DIY FFB Pedal: step status update failed: " + ex.Message);
            }
            finally
            {
                _updatingStepFlowUi = false;
            }
        }

        /// <summary>Marks the servo step done (all register writes acknowledged) or open again (factory reset).</summary>
        internal void SetServoConfigured(uint pedal, bool configured)
        {
            if (Plugin?.Settings == null || pedal > 2) return;
            if (Plugin.Settings.ServoConfigured == null || Plugin.Settings.ServoConfigured.Length < 3)
            {
                Plugin.Settings.ServoConfigured = new bool[3];
            }
            Plugin.Settings.ServoConfigured[pedal] = configured;
            Plugin.SavePluginSettings();
            UpdatePedalStepStatus();
        }

        /// <summary>Step 7 (Save): checklist 'saved in a config file' and 'saved on the pedal', plus the step check.</summary>
        private void UpdateSaveStep(int pedal, bool connected)
        {
            var settings = Plugin.Settings;
            var calc = Plugin._calculations;
            string running = UIFunction.PedalSaveStatus.Running(calc, pedal);
            string saved = UIFunction.PedalSaveStatus.SavedOnPedal(settings, pedal);
            bool modified = UIFunction.PedalSaveStatus.Modified(calc, pedal);

            bool fileOk = !string.IsNullOrEmpty(running) && !modified;
            bool pedalOk = UIFunction.PedalSaveStatus.RunningIsSaved(settings, calc, pedal);

            string fileText = fileOk
                ? $"Saved in config file '{running}'"
                : string.IsNullOrEmpty(running)
                    ? "Not saved as a config file yet: use 'Save As...'"
                    : $"Unsaved changes: 'Overwrite current config' saves them in '{running}', 'Save As...' in a new file";
            string pedalText = pedalOk
                ? "Saved on the pedal: it starts with this config, also without SimHub"
                : string.IsNullOrEmpty(saved)
                    ? "No config saved on the pedal yet: use 'Save to pedal'"
                    : $"The pedal has '{saved}' saved, not this config: use 'Save to pedal'";
            if (!pedalOk && !connected) pedalText += $" (connect the {PedalName(pedal)} first)";

            if (_configEditorWindow?.FindName("SaveChecklist") is StackPanel list)
            {
                list.Children.Clear();
                list.Children.Add(BuildCheckRow(fileOk, fileText));
                list.Children.Add(BuildCheckRow(pedalOk, pedalText));
            }

            bool done = fileOk && pedalOk;
            SetStepStatus(StepStatus_6, done ? "✔" : "!", done ? StepOkBrush : StepWarnBrush,
                done ? "Config saved in its file and on the pedal" : (fileOk ? pedalText : fileText));
        }

        private static TextBlock BuildCheckRow(bool ok, string text)
        {
            return new TextBlock
            {
                Text = (ok ? "✔  " : "○  ") + text,
                Foreground = ok ? StepOkBrush : new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8)),
                FontSize = 12,
                FontFamily = new FontFamily("Segoe UI, Arial"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 2)
            };
        }

        private static void SetStepStatus(TextBlock target, string text, Brush brush, string tooltip)
        {
            if (target == null) return;
            target.Text = text;
            target.Foreground = brush;
            target.ToolTip = tooltip;
        }

        /// <summary>
        /// Config changes from the SETUP pages (hardware, kinematics, servo homing). Besides the normal live update,
        /// a change the user made here becomes the pedal's remembered hardware.
        /// </summary>
        internal void Setup_ConfigChanged(object sender, DAP_config_st e)
        {
            Tab_ConfigChanged(sender, e);
            // the kinematics control also raises ConfigChanged while it is filled from a config;
            // only remember values the user is actually editing
            if (sender is FrameworkElement fe && (fe.IsKeyboardFocusWithin || fe.IsMouseOver))
            {
                Plugin?.HardwareGuard?.Capture((int)indexOfSelectedPedal_u, dap_config_st[indexOfSelectedPedal_u]);
            }
        }

        internal void Toggle_KeepHardware_Changed(object sender, RoutedEventArgs e)
        {
            if (_updatingStepFlowUi || Plugin?.Settings == null) return;
            Plugin.Settings.KeepHardwareOnConfigApply = Toggle_KeepHardware.IsChecked == true;
        }

        internal void Toggle_HardwareLock_Changed(object sender, RoutedEventArgs e)
        {
            if (_updatingStepFlowUi || Plugin?.Settings == null) return;
            int pedal = (int)indexOfSelectedPedal_u;
            bool locked = Toggle_HardwareLock.IsChecked == true;
            Plugin.Settings.HardwareLocked[pedal] = locked;
            if (locked)
            {
                // confirming the page makes its values the pedal's hardware
                Plugin.HardwareGuard?.Capture(pedal, dap_config_st[pedal]);
            }
            HardwareInputsPanel.IsEnabled = !locked;
            UpdatePedalStepStatus();
            HomeDashboardSection?.RefreshAllCards();
        }

        private static string PedalName(int idx)
        {
            return idx == 0 ? "Clutch" : idx == 1 ? "Brake" : "Throttle";
        }

        internal void CopyHardwareToOtherPedals_Click(object sender, RoutedEventArgs e)
        {
            if (Plugin == null) return;
            int source = (int)indexOfSelectedPedal_u;
            var result = MessageBox.Show(
                $"Copy the hardware values of the {PedalName(source)} (load cell, spindle pitch, directions, regen handling, safety, kinematics, homing) to the other two pedals?\n\n" +
                "Connected pedals receive them right away. Save them to each pedal afterwards ('Save to pedal' on this page or in the last step).",
                "Copy hardware values", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (result != MessageBoxResult.Yes) return;

            PedalHardwareSnapshot snapshot = PedalHardwareSnapshot.From(dap_config_st[source].payloadPedalConfig_);
            for (int i = 0; i < 3; i++)
            {
                if (i == source) continue;
                var config = dap_config_st[i];
                var pedalConfig = config.payloadPedalConfig_;
                snapshot.ApplyTo(ref pedalConfig);
                config.payloadPedalConfig_ = pedalConfig;
                dap_config_st[i] = config;
                Plugin.HardwareGuard?.Capture(i, config);
                if (IsHomePedalConnected(i))
                {
                    Plugin.ConfigLiveService?.QueueDirect((byte)i, config);
                    Plugin._calculations.IsModifiedConfigNotSave[i] = true;
                }
            }
            Plugin.ConfigService?.UpdateConfigLabelDefaultAndEditing();
            ToastNotification("Hardware values copied", $"{PedalName(source)} hardware values were copied to the other pedals.");
        }

        internal void StoreHardwareOnPedal_Click(object sender, RoutedEventArgs e)
        {
            if (Plugin == null) return;
            int pedal = (int)indexOfSelectedPedal_u;
            if (!IsHomePedalConnected(pedal))
            {
                MessageBox.Show($"Connect the {PedalName(pedal)} first.", "Save to pedal", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            // remember the current page values so they are written into the config saved on the pedal
            Plugin.HardwareGuard?.Capture(pedal, dap_config_st[pedal]);
            if (Plugin.Settings != null && !Plugin.Settings.KeepHardwareOnConfigApply)
            {
                MessageBox.Show("'Keep these values when applying configs' is switched off, so the pedal gets the config exactly as saved in its file. " +
                    "Switch it on to save the hardware values shown on this page.", "Save to pedal", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            if (!Listbox_PedalConfig.SetEditingConfigAsStartup())
            {
                MessageBox.Show("Save your changes in a config file first ('Overwrite current config' or 'Save As...' at the top), then press this button again.",
                    "Save to pedal", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            ToastNotification($"{PedalName(pedal)}: saved to pedal", "Restart the pedal so the hardware values take effect.");
        }
    }
}
