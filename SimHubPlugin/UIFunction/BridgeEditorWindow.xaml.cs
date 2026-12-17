using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using System.Collections.Generic;

namespace DiyFfbPedal.UIFunction
{
    /// <summary>
    /// Bridge configuration: connection/system info, system settings, bridge tools,
    /// wireless channel + MAC pairing table and the bridge log. Opened from the Bridge card on HOME.
    /// Created once by the plugin UI and only hidden on close, like the Config Editor.
    /// </summary>
    public partial class BridgeEditorWindow : Window
    {
        private readonly DIYFFBPedalControlUI _owner;
        public bool AllowClose { get; set; }

        // Own layout widths: the right column tiles follow this window (see UIStyles/LayoutMetrics.cs)
        private readonly UIStyles.LayoutMetrics _layoutMetrics = new UIStyles.LayoutMetrics();
        private const double TileToStep = 20;   // StepWidth - TileWidth (707 - 687)

        public BridgeEditorWindow(DIYFFBPedalControlUI owner)
        {
            _owner = owner;
            UIStyles.LayoutMetrics.SetMetrics(this, _layoutMetrics);
            InitializeComponent();

            BuildGuideStepList();
            // The table buttons count for the guide too, not only the big guide button
            TrackGuideButton(SystemWireless_Tab.btn_clear_mac_usb, 1);
            TrackGuideButton(SystemWireless_Tab.btn_autodetect_usb, 2);
            TrackGuideButton(btn_scan_wifi_channels, 3);
            TrackGuideButton(SystemWireless_Tab.btn_write_all_usb, 4);
            _guideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _guideTimer.Tick += (s, e) => { if (IsVisible) RefreshGuideChecklist(); };
            IsVisibleChanged += (s, e) =>
            {
                if (IsVisible) { ShowGuideStep(_guideStep); _guideTimer.Start(); }
                else _guideTimer.Stop();
            };
            ShowGuideStep(0);
        }

        // ---------------------------------------------------------------------------------
        // Guided pairing
        // ---------------------------------------------------------------------------------
        private static readonly string[] GuideStepTitles =
        {
            "Connect via USB",
            "Clear MAC list",
            "Detect devices",
            "Choose Wi-Fi channel",
            "Sync to all devices"
        };

        private static readonly string[] PedalNames = { "Clutch", "Brake", "Throttle" };
        private static readonly Brush StepActiveBg = Frozen(Color.FromRgb(38, 50, 66));
        private static readonly Brush StepIdleBg = Frozen(Color.FromRgb(30, 30, 30));
        private static readonly Brush StepActiveBorder = Frozen(Color.FromRgb(56, 189, 248));
        private static readonly Brush StepIdleBorder = Frozen(Color.FromRgb(45, 53, 69));
        private static readonly Brush OkBrush = Frozen(Color.FromRgb(74, 222, 128));
        private static readonly Brush MissingBrush = Frozen(Color.FromRgb(148, 163, 184));

        private readonly DispatcherTimer _guideTimer;
        private readonly bool[] _guideStepDone = new bool[5];
        private readonly List<Button> _guideStepButtons = new List<Button>();
        private int _guideStep;
        private bool _guideShowAll;

        private static Brush Frozen(Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        private void BuildGuideStepList()
        {
            GuideStepList.Children.Clear();
            _guideStepButtons.Clear();
            for (int i = 0; i < GuideStepTitles.Length; i++)
            {
                int idx = i;
                var btn = new Button
                {
                    Height = 28,
                    Margin = new Thickness(0, 0, 0, 3),
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Padding = new Thickness(8, 0, 8, 0),
                    BorderThickness = new Thickness(1),
                    Foreground = Brushes.White,
                    Cursor = Cursors.Hand,
                    FocusVisualStyle = null
                };
                btn.Template = BuildStepButtonTemplate();
                btn.Click += (s, e) => ShowGuideStep(idx);
                _guideStepButtons.Add(btn);
                GuideStepList.Children.Add(btn);
            }
        }

        private static ControlTemplate BuildStepButtonTemplate()
        {
            var border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
            border.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            border.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            border.SetBinding(Border.BorderThicknessProperty, new System.Windows.Data.Binding("BorderThickness") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            border.SetBinding(Border.PaddingProperty, new System.Windows.Data.Binding("Padding") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            presenter.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
            border.AppendChild(presenter);
            return new ControlTemplate(typeof(Button)) { VisualTree = border };
        }

        private System.Windows.UIElement BuildStepButtonContent(int i)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var num = new TextBlock { Text = (i + 1).ToString(), FontSize = 12, Foreground = MissingBrush, FontFamily = new FontFamily("Segoe UI, Arial") };
            var title = new TextBlock { Text = GuideStepTitles[i], FontSize = 12, FontFamily = new FontFamily("Segoe UI, Arial"), TextTrimming = TextTrimming.CharacterEllipsis };
            var check = new TextBlock { Text = _guideStepDone[i] ? "✔" : "", FontSize = 12, Foreground = OkBrush, FontWeight = FontWeights.Bold };
            Grid.SetColumn(title, 1);
            Grid.SetColumn(check, 2);
            grid.Children.Add(num);
            grid.Children.Add(title);
            grid.Children.Add(check);
            return grid;
        }

        private void UpdateGuideStepList()
        {
            for (int i = 0; i < _guideStepButtons.Count; i++)
            {
                Button b = _guideStepButtons[i];
                b.Content = BuildStepButtonContent(i);
                b.Background = i == _guideStep ? StepActiveBg : StepIdleBg;
                b.BorderBrush = i == _guideStep ? StepActiveBorder : StepIdleBorder;
            }
        }

        private void ShowGuideStep(int step)
        {
            _guideStep = Math.Max(0, Math.Min(GuideStepTitles.Length - 1, step));
            GuideStepLabel.Text = string.Format("STEP {0} OF {1}", _guideStep + 1, GuideStepTitles.Length);

            switch (_guideStep)
            {
                case 0:
                    GuideTitle.Text = "Connect the bridge and the pedals via USB";
                    GuideText.Text = "Plug the bridge and every pedal you want to pair into this PC with a USB cable. " +
                                     "Connect each pedal on HOME (select its COM port, then Connect) and switch its 'Wireless (via bridge)' OFF for now, " +
                                     "so the pairing data goes over the USB cable. Switch it back ON after the last step.";
                    GuideAction.Visibility = Visibility.Collapsed;
                    break;
                case 1:
                    GuideTitle.Text = "Clear the old pairing";
                    GuideText.Text = "Erases the stored MAC address table in the bridge and in all connected pedals, " +
                                     "so no old or wrong pedal stays paired. You can skip this on a brand-new setup.";
                    GuideAction.Content = "Clear MAC list";
                    GuideAction.Visibility = Visibility.Visible;
                    break;
                case 2:
                    GuideTitle.Text = "Detect the devices";
                    GuideText.Text = "Reads the MAC address of the bridge and of every connected pedal. " +
                                     "Afterwards each role in the table below should show a MAC address.";
                    GuideAction.Content = "Auto-detect";
                    GuideAction.Visibility = Visibility.Visible;
                    break;
                case 3:
                    GuideTitle.Text = "Choose a quiet Wi-Fi channel";
                    GuideText.Text = "Scan the 2.4 GHz spectrum, then pick a channel with little traffic: click its bar " +
                                     "or select it in 'Wi-Fi Ch' at the top of the table. 'Rec' shows the recommended channel.";
                    GuideAction.Content = "Scan spectrum";
                    GuideAction.Visibility = Visibility.Visible;
                    break;
                default:
                    GuideTitle.Text = "Write the pairing to all devices";
                    GuideText.Text = "Writes the MAC table and the Wi-Fi channel into the bridge and all connected pedals. " +
                                     "Then switch 'Wireless (via bridge)' back ON on each pedal card and restart the pedals: " +
                                     "the 'Wireless' column should show a signal (dBm). Once that works, the pedal USB cables can be unplugged.";
                    GuideAction.Content = "Sync to all devices";
                    GuideAction.Visibility = Visibility.Visible;
                    break;
            }

            GuideActionDone.Visibility = (_guideStepDone[_guideStep] && GuideAction.Visibility == Visibility.Visible)
                ? Visibility.Visible : Visibility.Collapsed;
            GuideBack.IsEnabled = _guideStep > 0;
            GuideNext.Content = _guideStep == GuideStepTitles.Length - 1 ? "Finish" : "Next →";

            ApplyGuideSectionVisibility();
            RefreshGuideChecklist();
            UpdateGuideStepList();
        }

        /// <summary>Only the sections needed for the current step are shown, unless "Show all sections" is on.</summary>
        private void ApplyGuideSectionVisibility()
        {
            bool all = _guideShowAll;
            SystemWireless_Tab.Visibility = Visibility.Visible;
            SpectrumCard.Visibility = (all || _guideStep == 3) ? Visibility.Visible : Visibility.Collapsed;
            TelemetryCard.Visibility = (all || _guideStep == 4) ? Visibility.Visible : Visibility.Collapsed;
            RunShowAll.Text = all ? "Show only this step" : "Show all sections";
        }

        /// <summary>Live USB checklist (step 1) so the user sees which devices are ready.</summary>
        private void RefreshGuideChecklist()
        {
            GuideChecklist.Children.Clear();
            if (_guideStep != 0) return;
            DIY_FFB_Pedal plugin = _owner?.Plugin;
            if (plugin == null) return;

            bool bridgeUsb = (plugin.BridgeHidService != null && plugin.BridgeHidService.IsConnected) ||
                             (plugin.ESPsync_serialPort != null && plugin.ESPsync_serialPort.IsOpen);
            AddChecklistRow(bridgeUsb, bridgeUsb ? "Bridge connected" : "Bridge not connected");

            bool[] registered = plugin.Settings?.PedalRegistered;
            foreach (int i in new[] { 0, 1, 2 })
            {
                bool isRegistered = registered != null && registered.Length > i && registered[i];
                bool open = plugin._serialPort != null && plugin._serialPort.Length > i &&
                            plugin._serialPort[i] != null && plugin._serialPort[i].IsOpen;
                if (!isRegistered && !open) continue;
                AddChecklistRow(open, open
                    ? PedalNames[i] + " connected (" + plugin._serialPort[i].PortName + ")"
                    : PedalNames[i] + " not connected via USB");
            }
        }

        private void AddChecklistRow(bool ok, string text)
        {
            GuideChecklist.Children.Add(new TextBlock
            {
                Text = (ok ? "✔  " : "○  ") + text,
                Foreground = ok ? OkBrush : MissingBrush,
                FontSize = 11.5,
                FontFamily = new FontFamily("Segoe UI, Arial"),
                Margin = new Thickness(0, 1, 0, 1)
            });
        }

        private void GuideAction_Click(object sender, RoutedEventArgs e)
        {
            Button target = null;
            switch (_guideStep)
            {
                case 1: target = SystemWireless_Tab.btn_clear_mac_usb; break;
                case 2: target = SystemWireless_Tab.btn_autodetect_usb; break;
                case 3: target = btn_scan_wifi_channels; break;
                case 4: target = SystemWireless_Tab.btn_write_all_usb; break;
            }
            if (target == null || !target.IsEnabled) return;
            // marks the step done through TrackGuideButton
            target.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, target));
        }

        private void TrackGuideButton(Button button, int step)
        {
            if (button == null) return;
            button.AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent,
                new RoutedEventHandler((s, e) => MarkGuideStepDone(step)), true);
        }

        private void MarkGuideStepDone(int step)
        {
            _guideStepDone[step] = true;
            if (step == _guideStep && GuideAction.Visibility == Visibility.Visible)
                GuideActionDone.Visibility = Visibility.Visible;
            UpdateGuideStepList();
        }

        private void GuideBack_Click(object sender, RoutedEventArgs e) => ShowGuideStep(_guideStep - 1);

        private void GuideNext_Click(object sender, RoutedEventArgs e)
        {
            if (_guideStep == 0)
            {
                _guideStepDone[0] = true;
            }
            if (_guideStep >= GuideStepTitles.Length - 1)
            {
                Hide();
                ShowGuideStep(0);
                return;
            }
            ShowGuideStep(_guideStep + 1);
        }

        private void GuideShowAll_Click(object sender, RoutedEventArgs e)
        {
            _guideShowAll = !_guideShowAll;
            ApplyGuideSectionVisibility();
        }

        private void EditorBody_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            // tiles fill the right column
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

        // Forward events to DIYFFBPedalControlUI handlers
        private void ESPNow_SerialPortSelection_DropDownOpened(object sender, EventArgs e) => _owner?.ESPNow_SerialPortSelection_DropDownOpened(sender, e);
        private void ESPNow_SerialPortSelectionChanged(object sender, SelectionChangedEventArgs e) => _owner?.ESPNow_SerialPortSelectionChanged(sender, e);
        private void btn_connect_espnow_port_Click(object sender, RoutedEventArgs e) => _owner?.btn_connect_espnow_port_Click(sender, e);
        private void Tab_SettingsChanged(object sender, DIYFFBPedalSettings e) => _owner?.Tab_SettingsChanged(sender, e);
        private void btn_Bridge_restart_Click(object sender, RoutedEventArgs e) => _owner?.btn_Bridge_restart_Click(sender, e);
        private void btn_USB_Flash_Click(object sender, RoutedEventArgs e) => _owner?.btn_Bridge_Flash_Click(sender, e);
        private void RudderTelemetryCanvas_SizeChanged(object sender, SizeChangedEventArgs e) => _owner?.RudderTelemetryCanvas_SizeChanged(sender, e);
        private void btn_scan_wifi_channels_Click(object sender, RoutedEventArgs e) => _owner?.btn_scan_wifi_channels_Click(sender, e);
        private void WifiChannelBar_Click(object sender, MouseButtonEventArgs e) => _owner?.WifiChannelBar_Click(sender, e);
    }
}
