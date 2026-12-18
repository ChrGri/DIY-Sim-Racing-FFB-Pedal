using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace DiyFfbPedal.UIFunction
{
    public partial class PipelineScriptPanel : UserControl
    {
        private sealed class SimpleCommand : ICommand
        {
            private readonly Action _execute;

            public SimpleCommand(Action execute)
            {
                _execute = execute;
            }

            public bool CanExecute(object parameter) => true;

            public void Execute(object parameter) => _execute?.Invoke();

            public event EventHandler CanExecuteChanged
            {
                add { }
                remove { }
            }
        }

        private sealed class ScriptMountItem : INotifyPropertyChanged
        {
            public PipelineScriptSlot Slot { get; }
            public int Number { get; }
            public ICommand ToggleCommand { get; }
            public ICommand EditCommand { get; }
            public ICommand UnmountCommand { get; }

            public ScriptMountItem(
                PipelineScriptSlot slot,
                int number,
                Action<ScriptMountItem> onToggle,
                Action<ScriptMountItem> onEdit,
                Action<ScriptMountItem> onUnmount)
            {
                Slot = slot;
                Number = number;
                ToggleCommand = new SimpleCommand(() => onToggle?.Invoke(this));
                EditCommand = new SimpleCommand(() => onEdit?.Invoke(this));
                UnmountCommand = new SimpleCommand(() => onUnmount?.Invoke(this));
            }

            public bool IsEnabledFlag => Slot.Enabled;

            public string DisplayLabel
            {
                get
                {
                    string label = SlotShortLabel(Slot, Number);
                    return Slot.Enabled ? label + " (On)" : label;
                }
            }

            public string ToggleMenuHeader => Slot.Enabled
                ? Loc.T("TextScriptDisable", "Disable")
                : Loc.T("TextScriptEnable", "Enable");

            public string ToolTipText => SlotShortLabel(Slot, Number) + (Slot.Enabled ? " [ON]" : " [off]") + "\n" +
                                         Loc.T("TextScriptButtonHint", "Double-click: toggle enable | Right-click: enable/disable, edit or unmount");

            public void NotifyChanged()
            {
                OnPropertyChanged(nameof(IsEnabledFlag));
                OnPropertyChanged(nameof(DisplayLabel));
                OnPropertyChanged(nameof(ToggleMenuHeader));
                OnPropertyChanged(nameof(ToolTipText));
            }

            public event PropertyChangedEventHandler PropertyChanged;

            private void OnPropertyChanged(string propertyName)
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
            }
        }

        private DIY_FFB_Pedal _plugin;
        private readonly ObservableCollection<ScriptMountItem> _items = new ObservableCollection<ScriptMountItem>();
        private readonly DispatcherTimer _liveTimer;
        private bool _updating;
        private int _shownPedal = -1;
        private DIYFFBPedalSettings _shownSettings;
        private PipelineScriptSlot _slot;

        public PipelineScriptPanel()
        {
            InitializeComponent();
            ScriptMountListBox.ItemsSource = _items;

            _liveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
            _liveTimer.Tick += (s, e) => UpdateLive();
            Loaded += (s, e) => _liveTimer.Start();
            Unloaded += (s, e) => _liveTimer.Stop();

            ShowSlot(null);
            UpdateAckState();
        }

        private int Pedal => (_plugin == null || _plugin.Settings == null) ? -1 : (int)_plugin.Settings.table_selected;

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
            AckFullCheckBox.IsChecked = ack;
            AckCompactCheckBox.IsChecked = ack;
            _updating = false;
            UpdateAckState();
            RefreshList(null);
        }

        public void RefreshFromExternal()
        {
            if (_plugin == null || Pedal < 0) return;
            RefreshList(_slot);
        }

        private void AckCheckBox_Changed(object sender, RoutedEventArgs e)
        {
            bool ack = (sender as CheckBox)?.IsChecked == true;
            StoreAck(ack);
        }

        private void StoreAck(bool ack)
        {
            if (_updating || _plugin == null || _plugin.Settings == null) return;
            _plugin.Settings.Pipeline_warning_ack = ack;
            _updating = true;
            AckFullCheckBox.IsChecked = ack;
            AckCompactCheckBox.IsChecked = ack;
            _updating = false;
            UpdateAckState();
        }

        private void UpdateAckState()
        {
            bool ack = _plugin != null && _plugin.Settings != null && _plugin.Settings.Pipeline_warning_ack;
            WarningRow.Visibility = ack ? Visibility.Collapsed : Visibility.Visible;
            AckCompactCheckBox.Visibility = ack ? Visibility.Visible : Visibility.Collapsed;
            SlotRow.IsEnabled = ack;
            MainContentGrid.IsEnabled = ack;
        }

        private void LibraryButton_Click(object sender, RoutedEventArgs e) => OpenLibrary();
        private void EditorButton_Click(object sender, RoutedEventArgs e) => OpenEditor(_slot);
        private void OpenLibraryMenuItem_Click(object sender, RoutedEventArgs e) => OpenLibrary();

        private void TestButton_Click(object sender, RoutedEventArgs e)
        {
            if (_plugin != null) EffectTestWindow.ShowFor(_plugin, Window.GetWindow(this), () => _slot);
        }

        private void PlotButton_Click(object sender, RoutedEventArgs e)
        {
            if (_plugin != null) EffectPipelinePlotWindow.ShowFor(_plugin, Window.GetWindow(this));
        }

        private void AskAiButton_Click(object sender, RoutedEventArgs e)
        {
            AskAiScriptWindow.ShowFor(Window.GetWindow(this), _slot);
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

            _updating = true;
            _items.Clear();
            ScriptMountItem selectedItem = null;
            for (int i = 0; i < slots.Count; i++)
            {
                var item = new ScriptMountItem(slots[i], i + 1, ToggleItem, EditItem, UnmountItem);
                _items.Add(item);
                if (ReferenceEquals(slots[i], select))
                    selectedItem = item;
            }
            ScriptMountListBox.SelectedItem = selectedItem;
            _updating = false;

            ShowSlot(selectedItem?.Slot);
        }

        private void ScriptMountListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_updating) return;
            ShowSlot((ScriptMountListBox.SelectedItem as ScriptMountItem)?.Slot);
        }

        private void ScriptListItem_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (sender is ListBoxItem item)
                item.IsSelected = true;
        }

        private void ScriptListItem_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left) return;
            if ((sender as ListBoxItem)?.DataContext is ScriptMountItem item)
            {
                item.Slot.Enabled = !item.Slot.Enabled;
                item.NotifyChanged();
                ShowSlot(item.Slot);
            }
        }

        private void ToggleItem(ScriptMountItem item)
        {
            if (item == null || _plugin?.EffectPipelines == null) return;
            item.Slot.Enabled = !item.Slot.Enabled;
            item.NotifyChanged();
            ShowSlot(item.Slot);
        }

        private void EditItem(ScriptMountItem item)
        {
            if (item == null) return;
            OpenEditor(item.Slot);
        }

        private void UnmountItem(ScriptMountItem item)
        {
            if (item == null || _plugin?.EffectPipelines == null) return;
            _plugin.EffectPipelines.RemoveSlot(item.Slot);
            RefreshList(_slot == item.Slot ? null : _slot);
        }

        private static string OutputTypeCode(byte offsetType)
        {
            switch ((EffectPipelineOffsetType)offsetType)
            {
                case EffectPipelineOffsetType.Force_N: return "N";
                case EffectPipelineOffsetType.ForceRelative: return "rel";
                default: return "deg";
            }
        }

        private static string SlotShortLabel(PipelineScriptSlot slot, int number)
        {
            string name = string.IsNullOrWhiteSpace(slot.Name)
                ? Loc.T("TextScriptDefaultName", "Script") + " " + number
                : slot.Name.Trim();
            return name + " (" + OutputTypeCode(slot.OffsetType) + ")";
        }

        private void ShowSlot(PipelineScriptSlot slot)
        {
            _slot = slot;
            bool has = slot != null;
            EmptyStateText.Visibility = has ? Visibility.Collapsed : Visibility.Visible;
            ScriptPreviewBox.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
            PreviewMetaText.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
            LiveStatusText.Visibility = has ? Visibility.Visible : Visibility.Collapsed;

            if (!has)
            {
                PreviewMetaText.Text = "";
                LiveStatusText.Text = "";
                ScriptPreviewBox.Text = "";
                return;
            }

            string name = string.IsNullOrWhiteSpace(slot.Name)
                ? Loc.T("TextScriptDefaultName", "Script")
                : slot.Name.Trim();
            string lang = slot.Language == PipelineScriptLanguage.JavaScript ? "JS" : "NCalc";
            string state = slot.Enabled ? "ON" : "off";
            PreviewMetaText.Text = string.Format(
                CultureInfo.InvariantCulture,
                "{0}  [{1}]  |  {2}  |  {3}  |  Gain: {4:0.###}",
                name, state, OutputTypeCode(slot.OffsetType), lang, slot.Gain);

            string body = slot.Script ?? "";
            ScriptPreviewBox.Text = string.IsNullOrWhiteSpace(slot.FreqScript)
                ? body
                : "// frequency (Hz): " + slot.FreqScript + "\n" + body;

            UpdateLive();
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
            LiveStatusText.Text = error != null
                ? Loc.T("TextScriptLiveError", "Live: error -") + " " + error + "   [" + scriptName + "]"
                : Loc.T("TextScriptLiveOutput", "Live output (after gain):") + " " + _plugin.EffectPipelines.GetLastOutput(_slot).ToString("0.###", CultureInfo.InvariantCulture) + "   [" + scriptName + "]" + cpu;
        }
    }
}
