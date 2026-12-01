using System;

namespace DiyFfbPedal
{
    /// <summary>
    /// Coordinates debounced live config updates to pedals without writing to EEPROM,
    /// and centralizes tab-switch cooldown and readback preview locks.
    /// </summary>
    public class ConfigLiveService
    {
        private readonly DIY_FFB_Pedal _plugin;
        private readonly object _queueLock = new object();

        private readonly DAP_config_st[] _bufferConfig = new DAP_config_st[3];
        private readonly bool[] _hasPendingSend = new bool[3];
        private readonly DateTime[] _lastQueuedUtc = new DateTime[3]
        {
            DateTime.UtcNow,
            DateTime.UtcNow,
            DateTime.UtcNow
        };

        private bool _pedalTabChanged;
        private DateTime _pedalTabChangedUtc = DateTime.UtcNow;

        public ConfigLiveService(DIY_FFB_Pedal plugin)
        {
            _plugin = plugin;
        }

        /// <summary>
        /// Marks that the user just switched the active pedal tab so stale UI events
        /// within the cooldown window do not trigger a live config send.
        /// </summary>
        public void NotifyPedalTabChanged()
        {
            _pedalTabChanged = true;
            _pedalTabChangedUtc = DateTime.UtcNow;
        }

        /// <summary>
        /// Locks live preview echo for a pedal after reading config back from hardware.
        /// </summary>
        public void LockPreviewFromReadback(int pedalIdx)
        {
            if (pedalIdx < 0 || pedalIdx >= 3 || _plugin?._calculations == null) return;
            _plugin._calculations.configPreviewLock[pedalIdx] = true;
            _plugin._calculations.configPreviewLockLast[pedalIdx] = DateTime.UtcNow;
        }

        /// <summary>
        /// Marks that a config is being applied programmatically so UI refresh does not
        /// flag the config as user-modified.
        /// </summary>
        public void BeginApplyConfig()
        {
            if (_plugin?._calculations == null) return;
            _plugin._calculations.IsApplyingConfig = true;
            _plugin._calculations.configApplyLockLast = DateTime.UtcNow;
        }

        /// <summary>
        /// Queues a pre-built config struct directly for debounced transmission.
        /// </summary>
        public void QueueDirect(byte pedalIdx, DAP_config_st config)
        {
            if (pedalIdx >= 3) return;
            lock (_queueLock)
            {
                _bufferConfig[pedalIdx] = config;
                _hasPendingSend[pedalIdx] = true;
                _lastQueuedUtc[pedalIdx] = DateTime.UtcNow;
            }
        }

        /// <summary>
        /// Evaluates tab cooldown, connection readiness, and readback locks before queuing
        /// a live pedal config update.
        /// </summary>
        public void QueuePedalLiveUpdate(byte pedalIdx, DAP_config_st config)
        {
            if (_plugin == null || _plugin._calculations == null || pedalIdx >= 3) return;

            DateTime nowUtc = DateTime.UtcNow;
            bool livePreview = true;

            if (_pedalTabChanged)
            {
                if ((nowUtc - _pedalTabChangedUtc).TotalMilliseconds > 100)
                {
                    _pedalTabChanged = false;
                    _pedalTabChangedUtc = nowUtc;
                }
                else
                {
                    livePreview = false;
                }
            }

            uint selectedTable = _plugin.Settings.table_selected;
            bool isWirelessReady = _plugin._calculations.pedalWirelessStatus[selectedTable] == WirelessConnectStateEnum.PEDAL_WIRELESS_IS_READY;
            bool isSerialReady = _plugin._calculations.pedalSerialStatus[selectedTable] == ConnectStateEnum.PEDAL_IS_READY;
            if (!isWirelessReady && !isSerialReady)
            {
                livePreview = false;
            }

            if (_plugin._calculations.IsApplyingConfig)
            {
                if ((nowUtc - _plugin._calculations.configApplyLockLast).TotalMilliseconds > 1000)
                {
                    _plugin._calculations.IsApplyingConfig = false;
                }
            }

            bool previewLocked = _plugin._calculations.configPreviewLock[pedalIdx];
            if (!_plugin._calculations.IsApplyingConfig && livePreview && !previewLocked)
            {
                _plugin._calculations.IsModifiedConfigNotSave[selectedTable] = true;
                _plugin.ConfigService?.UpdateConfigLabelDefaultAndEditing();
            }

            if (livePreview && !previewLocked)
            {
                QueueDirect((byte)selectedTable, config);
            }
        }

        /// <summary>
        /// Expires readback preview locks and flushes any debounced configs whose quiet
        /// interval has elapsed. Called from DataUpdate.
        /// </summary>
        public void ProcessQueue(bool gameRunning)
        {
            if (_plugin == null) return;

            DateTime nowUtc = DateTime.UtcNow;

            if (_plugin._calculations != null)
            {
                for (int i = 0; i < 3; i++)
                {
                    if (_plugin._calculations.configPreviewLock[i] &&
                        (nowUtc - _plugin._calculations.configPreviewLockLast[i]).TotalMilliseconds > 500)
                    {
                        _plugin._calculations.configPreviewLock[i] = false;
                    }
                }
            }

            int intervalMs = gameRunning ? 100 : 30;
            for (int i = 0; i < 3; i++)
            {
                bool shouldSend = false;
                DAP_config_st toSend = default(DAP_config_st);

                lock (_queueLock)
                {
                    if (_hasPendingSend[i] && (nowUtc - _lastQueuedUtc[i]).TotalMilliseconds > intervalMs)
                    {
                        _hasPendingSend[i] = false;
                        toSend = _bufferConfig[i];
                        shouldSend = true;
                    }
                }

                // Perform HID/Serial I/O outside _queueLock to avoid blocking the UI thread.
                if (shouldSend)
                {
                    _plugin.SendConfigWithoutSaveToEEPROM(toSend, (byte)i);
                }
            }
        }
    }
}
