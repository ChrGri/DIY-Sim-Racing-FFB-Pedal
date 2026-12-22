using System;

namespace DiyFfbPedal
{
    public partial class DIYFFBPedalControlUI : System.Windows.Controls.UserControl
    {
        private ConnectionMonitorService _attachedConnectionMonitor;

        private void AttachConnectionMonitorEvents()
        {
            if (Plugin?.ConnectionMonitor == null) return;
            if (ReferenceEquals(_attachedConnectionMonitor, Plugin.ConnectionMonitor)) return;

            DetachConnectionMonitorEvents();

            var svc = Plugin.ConnectionMonitor;
            _attachedConnectionMonitor = svc;

            svc.HidRateUpdated += OnConnectionMonitorHidRateUpdated;
            svc.SimhubActionUpdateRequested += Simhub_action_update;
            svc.ConfigAutoReadRequested += OnBridgeConfigAutoReadRequested;
            svc.WiredConfigAutoReadRequested += OnWiredConfigAutoReadRequested;
            svc.ToastRequested += OnBridgeToastRequested;
            svc.UiRefreshRequested += updateTheGuiFromConfig;
            svc.BridgeSerialButtonTextChanged += OnBridgeSerialButtonTextChanged;
            svc.OpenBridgeSerialRequested += OpenBridgeSerialConnection;
            svc.OpenPedalSerialRequested += openSerialAndAddReadCallback;
            svc.GameProfileConfigApplied += OnGameProfileConfigApplied;
        }

        private void DetachConnectionMonitorEvents()
        {
            if (_attachedConnectionMonitor == null) return;

            var svc = _attachedConnectionMonitor;
            svc.HidRateUpdated -= OnConnectionMonitorHidRateUpdated;
            svc.SimhubActionUpdateRequested -= Simhub_action_update;
            svc.ConfigAutoReadRequested -= OnBridgeConfigAutoReadRequested;
            svc.WiredConfigAutoReadRequested -= OnWiredConfigAutoReadRequested;
            svc.ToastRequested -= OnBridgeToastRequested;
            svc.UiRefreshRequested -= updateTheGuiFromConfig;
            svc.BridgeSerialButtonTextChanged -= OnBridgeSerialButtonTextChanged;
            svc.OpenBridgeSerialRequested -= OpenBridgeSerialConnection;
            svc.OpenPedalSerialRequested -= openSerialAndAddReadCallback;
            svc.GameProfileConfigApplied -= OnGameProfileConfigApplied;

            _attachedConnectionMonitor = null;
        }

        private void OnConnectionMonitorHidRateUpdated()
        {
            SystemInfo?.RefreshUI();
        }

        private void OnBridgeSerialButtonTextChanged(string text)
        {
            btn_connect_espnow_port.Content = text;
        }

        private void OnGameProfileConfigApplied(int pedalIdx, DAP_config_st cfg)
        {
            if (pedalIdx >= 0 && pedalIdx < dap_config_st.Length)
            {
                dap_config_st[pedalIdx] = cfg;
            }
        }

        public void connection_timmer_tick(object sender, EventArgs e)
        {
            Plugin?.ConnectionMonitor?.Tick();
        }
    }
}
