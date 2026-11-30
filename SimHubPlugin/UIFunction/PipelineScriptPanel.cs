using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace DiyFfbPedal.UIFunction
{
    // Compact Scripts tab panel: top action buttons (Effects Library, Editor, Test, Live plot)
    // and per-script toggle buttons with theme accent active border and right-click Edit/Remove menu.
    // Built in code; the custom effects tab hosts it in the SCRIPTS tab.
    public class PipelineScriptPanel : UserControl
    {
        private static readonly Brush InactiveBorderBrush = new SolidColorBrush(Color.FromRgb(0x55, 0x55, 0x55));

        private DIY_FFB_Pedal _plugin;
        private readonly WrapPanel _scriptButtonsPanel;
        private readonly TextBlock _empty;
        private readonly TextBlock _live;
        private readonly TextBlock _rightClickHint;
        private readonly DispatcherTimer _liveTimer;
        private readonly CheckBox _ackFull;
        private readonly CheckBox _ackCompact;
        private readonly DockPanel _warningRow;
        private readonly StackPanel _slotRow;
        private bool _updating;
        private int _shownPedal = -1;
        private DIYFFBPedalSettings _shownSettings;
        private PipelineScriptSlot _slot;

        public PipelineScriptPanel()
        {
            var root = new StackPanel { Margin = new Thickness(4) };

            // Warning: scripts turn the pedal into an active device (full robot bubble when unchecked).
            var yellow = new SolidColorBrush(Color.FromRgb(0xFF, 0xC1, 0x07));
            var bubbleBackground = new SolidColorBrush(Color.FromRgb(0x2E, 0x2A, 0x1E));
            _warningRow = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var robot = new PixelDangerRobot { Margin = new Thickness(0, 4, 0, 0), VerticalAlignment = VerticalAlignment.Top };
            DockPanel.SetDock(robot, Dock.Left);
            _warningRow.Children.Add(robot);

            var bubble = new Border
            {
                BorderBrush = yellow,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Background = bubbleBackground,
                Padding = new Thickness(8, 4, 8, 4),
            };
            var warningText = new StackPanel();
            var titleRow = new StackPanel { Orientation = Orientation.Horizontal };
            titleRow.Children.Add(new PixelDangerSign { Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
            titleRow.Children.Add(new TextBlock
            {
                Text = Loc.T("TextScriptDangerTitle", "DANGER: robot mode!"),
                FontWeight = FontWeights.Bold,
                Foreground = yellow,
                VerticalAlignment = VerticalAlignment.Center,
            });
            warningText.Children.Add(titleRow);
            warningText.Children.Add(new TextBlock
            {
                Text = Loc.T("TextScriptDangerText", "With scripts I move the pedal on my own. I can push your foot and put energy into it instead " +
                       "of only reacting to it. A wrong sign, unit or typo can mean full force or a hard kick. " +
                       "Start with small values and gain 1, keep your foot on the pedal when testing, and disable the script at the first surprise. " +
                       "Any injury or damage is solely your own responsibility."),
                TextWrapping = TextWrapping.Wrap,
                FontSize = 10,
                Margin = new Thickness(0, 2, 0, 0),
            });
            _ackFull = new CheckBox
            {
                Content = Loc.T("TextScriptDangerAck", "I understand, let me script"),
                Margin = new Thickness(0, 4, 0, 0),
                FontSize = 11,
            };
            _ackFull.Checked += (s, e) => StoreAck(true);
            _ackFull.Unchecked += (s, e) => StoreAck(false);
            warningText.Children.Add(_ackFull);
            bubble.Child = warningText;

            var bubbleHost = new Grid { Margin = new Thickness(12, 0, 0, 0) };
            bubbleHost.Children.Add(bubble);
            var tail = new Canvas
            {
                Width = 14,
                Height = 18,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(-12, 20, 0, 0),
            };
            tail.Children.Add(new System.Windows.Shapes.Polygon
            {
                Points = new PointCollection { new Point(0, 9), new Point(14, 1), new Point(14, 17) },
                Fill = bubbleBackground,
            });
            tail.Children.Add(new System.Windows.Shapes.Polyline
            {
                Points = new PointCollection { new Point(12.5, 1), new Point(0.5, 9), new Point(12.5, 17) },
                Stroke = yellow,
                StrokeThickness = 1,
            });
            bubbleHost.Children.Add(tail);
            _warningRow.Children.Add(bubbleHost);
            root.Children.Add(_warningRow);

            // Simplified single-line acknowledgment shown when already checked.
            _ackCompact = new CheckBox
            {
                Content = Loc.T("TextScriptDangerAckShort", "I understand the safety risks and take full responsibility for any injury or damage."),
                Margin = new Thickness(0, 0, 0, 6),
                FontSize = 10,
                Foreground = yellow,
                Visibility = Visibility.Collapsed,
            };
            _ackCompact.Checked += (s, e) => StoreAck(true);
            _ackCompact.Unchecked += (s, e) => StoreAck(false);
            root.Children.Add(_ackCompact);

            // Top action row: Effects Library, Editor, Test, Live plot
            _slotRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };

            var libraryButton = SmallButton(Loc.T("TextLibraryTitle", "Effects Library"));
            libraryButton.Margin = new Thickness(0);
            libraryButton.Padding = new Thickness(10, 0, 10, 0);
            libraryButton.Click += (s, e) => OpenLibrary();
            _slotRow.Children.Add(libraryButton);

            var editorButton = SmallButton(Loc.T("TextScriptEditorTitle", "Editor"));
            editorButton.Padding = new Thickness(10, 0, 10, 0);
            editorButton.Click += (s, e) => OpenEditor(_slot);
            _slotRow.Children.Add(editorButton);

            var testButton = SmallButton(Loc.T("TextScriptTest", "Test"));
            testButton.ToolTip = Loc.T("TextScriptTestTooltip", "Try the effects without a game: simulated values and scenarios");
            testButton.Click += (s, e) =>
            {
                if (_plugin != null) EffectTestWindow.ShowFor(_plugin, Window.GetWindow(this), () => _slot);
            };
            _slotRow.Children.Add(testButton);

            var plotButton = SmallButton(Loc.T("TextScriptLivePlot", "Live plot"));
            plotButton.Click += (s, e) =>
            {
                if (_plugin != null) EffectPipelinePlotWindow.ShowFor(_plugin, Window.GetWindow(this));
            };
            _slotRow.Children.Add(plotButton);
            root.Children.Add(_slotRow);

            _empty = new TextBlock
            {
                Text = Loc.T("TextScriptEmpty", "No effect for this pedal yet. Pick one from the \"Effects Library\" or write your own in the \"Editor\". All enabled scripts of a pedal are added up."),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 4),
            };
            root.Children.Add(_empty);

            _scriptButtonsPanel = new WrapPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 2, 0, 2),
            };
            root.Children.Add(_scriptButtonsPanel);

            _live = new TextBlock { FontSize = 10, TextWrapping = TextWrapping.Wrap, Opacity = 0.85, Margin = new Thickness(0, 2, 0, 0) };
            root.Children.Add(_live);

            _rightClickHint = new TextBlock
            {
                Text = Loc.T("TextScriptRightClickHint", "Tip: Left-click an effect button to enable/disable, or right-click to monitor, edit, or remove it."),
                FontSize = 10,
                Foreground = Brushes.Gray,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 0),
                Visibility = Visibility.Collapsed,
            };
            root.Children.Add(_rightClickHint);

            Content = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

            _liveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
            _liveTimer.Tick += (s, e) => UpdateLive();
            Loaded += (s, e) => _liveTimer.Start();
            Unloaded += (s, e) => _liveTimer.Stop();

            ShowSlot(null);
            UpdateAckState();
        }

        private static Button SmallButton(string text)
        {
            return new Button { Content = text, Height = 22, Padding = new Thickness(6, 0, 6, 0), Margin = new Thickness(6, 0, 0, 0) };
        }

        private int Pedal
        {
            get { return (_plugin == null || _plugin.Settings == null) ? -1 : (int)_plugin.Settings.table_selected; }
        }

        // Called by the custom effects tab whenever the plugin, settings or the selected pedal change.
        public void Bind(DIY_FFB_Pedal plugin)
        {
            _plugin = plugin;
            if (Pedal < 0 || _plugin.EffectPipelines == null) return;
            if (Pedal == _shownPedal && ReferenceEquals(_shownSettings, _plugin.Settings)) return;
            _shownPedal = Pedal;
            _shownSettings = _plugin.Settings;
            _updating = true;
            bool ack = _plugin.Settings.Pipeline_warning_ack;
            _ackFull.IsChecked = ack;
            _ackCompact.IsChecked = ack;
            _updating = false;
            UpdateAckState();
            RefreshList(null);
        }

        public void RefreshFromExternal()
        {
            if (_plugin == null || Pedal < 0) return;
            RefreshList(_slot);
        }

        private void StoreAck(bool ack)
        {
            if (_updating || _plugin == null || _plugin.Settings == null) return;
            _plugin.Settings.Pipeline_warning_ack = ack;
            _updating = true;
            _ackFull.IsChecked = ack;
            _ackCompact.IsChecked = ack;
            _updating = false;
            UpdateAckState();
        }

        private void UpdateAckState()
        {
            bool ack = _plugin != null && _plugin.Settings != null && _plugin.Settings.Pipeline_warning_ack;
            _warningRow.Visibility = ack ? Visibility.Collapsed : Visibility.Visible;
            _ackCompact.Visibility = ack ? Visibility.Visible : Visibility.Collapsed;
            _slotRow.IsEnabled = ack;
            _scriptButtonsPanel.IsEnabled = ack;
        }

        private void OpenLibrary()
        {
            if (_plugin == null)
            {
                MessageBox.Show("Plugin is not initialized yet.", Loc.T("TextLibraryTitle", "Effects Library"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            try
            {
                EffectLibraryWindow.ShowFor(_plugin, Window.GetWindow(this), added =>
                {
                    if (added != null && added.Pedal == Pedal)
                        RefreshList(added);
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.ToString(), Loc.T("TextLibraryTitle", "Effects Library"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void OpenEditor(PipelineScriptSlot targetSlot)
        {
            if (_plugin == null)
            {
                MessageBox.Show("Plugin is not initialized yet.", Loc.T("TextScriptEditorTitle", "Editor"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            int pedal = Pedal >= 0 ? Pedal : 1;
            try
            {
                ScriptEditorWindow.ShowFor(_plugin, Window.GetWindow(this), pedal, targetSlot ?? _slot, () => RefreshList(targetSlot ?? _slot));
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.ToString(), Loc.T("TextScriptEditorTitle", "Editor"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void RefreshList(PipelineScriptSlot select)
        {
            if (_plugin == null || _plugin.EffectPipelines == null) return;
            List<PipelineScriptSlot> slots = _plugin.EffectPipelines.GetSlots(Pedal);
            if (select == null || !slots.Contains(select))
                select = (_slot != null && slots.Contains(_slot)) ? _slot : (slots.Count > 0 ? slots[0] : null);

            _scriptButtonsPanel.Children.Clear();
            for (int i = 0; i < slots.Count; i++)
                _scriptButtonsPanel.Children.Add(CreateScriptButton(slots[i], i + 1));

            ShowSlot(select);
        }

        private Button CreateScriptButton(PipelineScriptSlot slot, int number)
        {
            var btn = new Button
            {
                Tag = slot,
                Height = 24,
                Padding = new Thickness(10, 0, 10, 0),
                Margin = new Thickness(0, 0, 6, 6),
                Cursor = System.Windows.Input.Cursors.Hand,
            };

            StyleScriptButton(btn, slot, number);

            btn.Click += (s, e) =>
            {
                if (_plugin?.EffectPipelines == null) return;
                slot.Enabled = !slot.Enabled;
                UpdateButtonStyles();
                UpdateLive();
            };

            var menu = new ContextMenu();
            var monitorItem = new MenuItem { Header = Loc.T("TextScriptMonitor", "Monitor") };
            monitorItem.Click += (s, e) =>
            {
                _slot = slot;
                UpdateLive();
            };
            var editItem = new MenuItem { Header = Loc.T("TextScriptEdit", "Edit") };
            editItem.Click += (s, e) => OpenEditor(slot);
            var removeItem = new MenuItem { Header = Loc.T("TextScriptRemove", "Remove") };
            removeItem.Click += (s, e) =>
            {
                if (_plugin?.EffectPipelines == null) return;
                _plugin.EffectPipelines.RemoveSlot(slot);
                RefreshList(_slot == slot ? null : _slot);
            };
            menu.Items.Add(monitorItem);
            menu.Items.Add(editItem);
            menu.Items.Add(removeItem);
            btn.ContextMenu = menu;

            return btn;
        }

        private static string SlotShortLabel(PipelineScriptSlot slot, int number)
        {
            string name = string.IsNullOrWhiteSpace(slot.Name)
                ? Loc.T("TextScriptDefaultName", "Script") + " " + number
                : slot.Name.Trim();
            string type;
            switch ((EffectPipelineOffsetType)slot.OffsetType)
            {
                case EffectPipelineOffsetType.Force_N: type = "N"; break;
                case EffectPipelineOffsetType.ForceRelative: type = "rel"; break;
                default: type = "deg"; break;
            }
            return name + " (" + type + ")";
        }

        private static void StyleScriptButton(Button btn, PipelineScriptSlot slot, int number)
        {
            string label = SlotShortLabel(slot, number);
            btn.Content = slot.Enabled ? label + " (On)" : label;
            if (slot.Enabled)
                btn.SetResourceReference(Control.BorderBrushProperty, "AccentColorBrush");
            else
                btn.BorderBrush = InactiveBorderBrush;
            btn.BorderThickness = new Thickness(slot.Enabled ? 2 : 1);
            btn.Foreground = slot.Enabled ? Brushes.White : Brushes.Gray;
            btn.FontWeight = slot.Enabled ? FontWeights.SemiBold : FontWeights.Normal;
            btn.ToolTip = label + (slot.Enabled ? " [ON]" : " [off]") + "\n" +
                          Loc.T("TextScriptButtonHint", "Left-click: toggle enable | Right-click: monitor, edit or remove");
        }

        private void UpdateButtonStyles()
        {
            for (int i = 0; i < _scriptButtonsPanel.Children.Count; i++)
            {
                if (_scriptButtonsPanel.Children[i] is Button btn && btn.Tag is PipelineScriptSlot slot)
                    StyleScriptButton(btn, slot, i + 1);
            }
        }

        private void ShowSlot(PipelineScriptSlot slot)
        {
            _slot = slot;
            bool has = slot != null;
            _empty.Visibility = has ? Visibility.Collapsed : Visibility.Visible;
            _scriptButtonsPanel.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
            _live.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
            _rightClickHint.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
            if (has) UpdateLive();
        }

        private void UpdateLive()
        {
            if (_plugin == null || _plugin.EffectPipelines == null) return;
            if (Pedal != _shownPedal && Pedal >= 0)
            {
                _shownPedal = Pedal;
                RefreshList(null);
            }
            if (_slot == null) return;
            string scriptName = string.IsNullOrWhiteSpace(_slot.Name)
                ? Loc.T("TextScriptDefaultName", "Script")
                : _slot.Name.Trim();
            string error = _plugin.EffectPipelines.GetError(_slot);
            string cpu = "   CPU: " + _plugin.EffectPipelines.GetEvalTime(_slot).ToString("0.0", CultureInfo.InvariantCulture) + " ms/s";
            _live.Text = error != null
                ? Loc.T("TextScriptLiveError", "Live: error -") + " " + error + "   [" + scriptName + "]"
                : Loc.T("TextScriptLiveOutput", "Live output (after gain):") + " " + _plugin.EffectPipelines.GetLastOutput(_slot).ToString("0.###", CultureInfo.InvariantCulture) + "   [" + scriptName + "]" + cpu;
        }
    }
}
