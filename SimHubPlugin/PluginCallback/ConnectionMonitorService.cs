using System;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace DiyFfbPedal
{
    /// <summary>
    /// Centralizes lifecycle management for the plugin's serial polling / auto-connect timers
    /// and hosts the connection monitoring state machine (HID rate sampling, wireless-sync resend,
    /// auto-connect transitions, game-profile config auto-switch, and disconnect timeout watchdogs).
    /// </summary>
    public class ConnectionMonitorService : IDisposable
    {
        private const int BridgeDisconnectTimeoutMs = 5000;
        private const int PedalWirelessTimeoutMs = 1000;
        private const int BridgeWirelessSyncResendIntervalMs = 2000;

        private readonly DIY_FFB_Pedal _plugin;
        private readonly System.Windows.Forms.Timer[] _pedalSerialTimers = new System.Windows.Forms.Timer[3];
        private System.Windows.Forms.Timer _bridgeSerialTimer;
        private System.Windows.Forms.Timer _autoConnectTimer;

        private uint _tickCount;
        private readonly WirelessConnectStateEnum[] _pedalWirelessStatusLast =
        {
            WirelessConnectStateEnum.PEDAL_DISCONNECT,
            WirelessConnectStateEnum.PEDAL_DISCONNECT,
            WirelessConnectStateEnum.PEDAL_DISCONNECT
        };
        private readonly ConnectStateEnum[] _pedalSerialStatusLast =
        {
            ConnectStateEnum.PEDAL_DISCONNECT,
            ConnectStateEnum.PEDAL_DISCONNECT,
            ConnectStateEnum.PEDAL_DISCONNECT
        };
        private DateTime _lastBridgeWirelessSyncResend = DateTime.MinValue;
        private DateTime _lastHidRateSampleUtc = DateTime.UtcNow;

        // --- Events raised for the UI layer (no WPF dependencies in this service) ---
        public event Action HidRateUpdated;
        public event Action SimhubActionUpdateRequested;
        public event Action<uint> ConfigAutoReadRequested;
        public event Action<uint> WiredConfigAutoReadRequested;
        public event Action<string, string> ToastRequested;
        public event Action UiRefreshRequested;
        public event Action<string> BridgeSerialButtonTextChanged;
        public event Func<bool> OpenBridgeSerialRequested;
        public event Action<uint> OpenPedalSerialRequested;
        public event Action<int, DAP_config_st> GameProfileConfigApplied;

        public ConnectionMonitorService(DIY_FFB_Pedal plugin)
        {
            _plugin = plugin ?? throw new ArgumentNullException(nameof(plugin));
        }

        // --- Timer Lifecycle Management ---

        public void StartPedalSerialTimer(int pedalIdx, EventHandler tickHandler, int intervalMs = 16)
        {
            if (pedalIdx < 0 || pedalIdx >= 3) return;
            StopPedalSerialTimer(pedalIdx);
            var timer = new System.Windows.Forms.Timer
            {
                Tag = pedalIdx,
                Interval = intervalMs
            };
            timer.Tick += tickHandler;
            timer.Start();
            _pedalSerialTimers[pedalIdx] = timer;
        }

        public void StopPedalSerialTimer(int pedalIdx)
        {
            if (pedalIdx < 0 || pedalIdx >= 3) return;
            DisposeTimer(ref _pedalSerialTimers[pedalIdx]);
        }

        public void StartBridgeSerialTimer(EventHandler tickHandler, int intervalMs = 8)
        {
            StopBridgeSerialTimer();
            var timer = new System.Windows.Forms.Timer
            {
                Tag = 3,
                Interval = intervalMs
            };
            timer.Tick += tickHandler;
            timer.Start();
            _bridgeSerialTimer = timer;
        }

        public void StopBridgeSerialTimer()
        {
            DisposeTimer(ref _bridgeSerialTimer);
        }

        public void StartAutoConnectTimer(EventHandler tickHandler, int intervalMs = 1000)
        {
            StopAutoConnectTimer();
            var timer = new System.Windows.Forms.Timer
            {
                Interval = intervalMs
            };
            timer.Tick += tickHandler;
            timer.Start();
            _autoConnectTimer = timer;
        }

        public void StopAutoConnectTimer()
        {
            DisposeTimer(ref _autoConnectTimer);
        }

        public void StopAllTimers()
        {
            for (int i = 0; i < 3; i++)
            {
                StopPedalSerialTimer(i);
            }
            StopBridgeSerialTimer();
            StopAutoConnectTimer();
        }

        public void Dispose()
        {
            StopAllTimers();
        }

        private static void DisposeTimer(ref System.Windows.Forms.Timer timer)
        {
            if (timer == null) return;
            var t = timer;
            timer = null;
            t.Stop();
            t.Dispose();
        }

        // --- Connection Monitor Tick State Machine ---

        public void Tick()
        {
            SampleHidRates();
            SimhubActionUpdateRequested?.Invoke();
            ResendBridgeWirelessSyncIfNeeded();
            RequestConfigAutoReadsIfNeeded();

            _tickCount++;
            if (_tickCount > 1)
            {
                CheckBridgeHidEntry();
                CheckBridgeSerialAutoConnect();
                CheckPedalSerialAutoConnect();
            }
            if (_tickCount > 200)
            {
                _tickCount = 2;
            }

            ApplyPendingGameProfileConfigs();
            UiRefreshRequested?.Invoke();
            NotifyPedalConnectionTransitions();
            CheckBridgeTimeout();
            CheckWirelessPedalTimeouts();
        }

        private void SampleHidRates()
        {
            if (_plugin?.BridgeHidService == null || _plugin._calculations == null) return;

            DateTime nowUtc = DateTime.UtcNow;
            double elapsedSec = (nowUtc - _lastHidRateSampleUtc).TotalSeconds;
            if (elapsedSec < 0.2) return;

            _plugin.BridgeHidService.TakeIoCounts(out long rxCount, out long txCount);
            _plugin._calculations.HidRxRateHz = (int)Math.Round(rxCount / elapsedSec);
            _plugin._calculations.HidTxRateHz = (int)Math.Round(txCount / elapsedSec);
            for (int i = 0; i < 3; i++)
            {
                long pRx = Interlocked.Exchange(ref _plugin._calculations.PedalHidRxCount[i], 0);
                long pTx = Interlocked.Exchange(ref _plugin._calculations.PedalHidTxCount[i], 0);
                _plugin._calculations.PedalHidRxRateHz[i] = (int)Math.Round(pRx / elapsedSec);
                _plugin._calculations.PedalHidTxRateHz[i] = (int)Math.Round(pTx / elapsedSec);
            }
            _lastHidRateSampleUtc = nowUtc;
            HidRateUpdated?.Invoke();
        }

        private void ResendBridgeWirelessSyncIfNeeded()
        {
            bool bridgeLinkUp = _plugin.BridgeHidService.IsConnected || _plugin.ESPsync_serialPort.IsOpen;
            if (!bridgeLinkUp) return;

            bool anyEnabledPedalNotReady = false;
            for (int i = 0; i < 3; i++)
            {
                if (_plugin.Settings.Pedal_ESPNow_Sync_flag[i] &&
                    _plugin._calculations.pedalWirelessStatus[i] != WirelessConnectStateEnum.PEDAL_WIRELESS_IS_READY)
                {
                    anyEnabledPedalNotReady = true;
                }
            }

            if (anyEnabledPedalNotReady &&
                (DateTime.Now - _lastBridgeWirelessSyncResend).TotalMilliseconds > BridgeWirelessSyncResendIntervalMs)
            {
                _lastBridgeWirelessSyncResend = DateTime.Now;
                _plugin.SendBridgeWirelessSyncConfig();
            }
        }

        private void RequestConfigAutoReadsIfNeeded()
        {
            for (uint pedalIdx = 0; pedalIdx < 3; pedalIdx++)
            {
                if (_plugin._calculations.pedalWirelessStatus[pedalIdx] == WirelessConnectStateEnum.PEDAL_GET_BASIC_PACKETS_OVER_ESPNOW)
                {
                    ConfigAutoReadRequested?.Invoke(pedalIdx);
                }
                if (_plugin._calculations.pedalSerialStatus[pedalIdx] == ConnectStateEnum.PEDAL_GET_BASIC_PACKETS &&
                    !_plugin.Settings.Pedal_ESPNow_Sync_flag[pedalIdx])
                {
                    WiredConfigAutoReadRequested?.Invoke(pedalIdx);
                }
            }
        }

        private void CheckBridgeHidEntry()
        {
            if (!_plugin.BridgeHidService.IsConnected) return;
            if (_plugin._calculations.bridgeConnectionStatus != BridgeConnectStateEnum.BRIDGE_DISCONNECT) return;

            _plugin._calculations.bridgeConnectionStatus = BridgeConnectStateEnum.BRIDGE_ENTRY_CONNECT;
            for (uint i = 0; i < 3; i++)
            {
                if (_plugin.Settings.Pedal_ESPNow_Sync_flag[i] &&
                    _plugin._calculations.pedalWirelessStatus[i] == WirelessConnectStateEnum.PEDAL_DISCONNECT)
                {
                    _plugin._calculations.pedalWirelessStatus[i] = WirelessConnectStateEnum.PEDAL_BRIDGE_ENTRY_CONNECT;
                }
            }
            _plugin.SendBridgeWirelessSyncConfig();
        }

        private void CheckBridgeSerialAutoConnect()
        {
            if (!_plugin.Settings.IsBridgeAutoConnect) return;

            if (_plugin.PortExists(_plugin.Settings.ESPNow_port))
            {
                bool opened = OpenBridgeSerialRequested?.Invoke() ?? false;
                if (opened)
                {
                    if (!_plugin.BridgeHidService.IsConnected)
                    {
                        _plugin._calculations.bridgeConnectionStatus = BridgeConnectStateEnum.BRIDGE_ENTRY_CONNECT;
                        for (uint i = 0; i < 3; i++)
                        {
                            if (_plugin._calculations.pedalWirelessStatus[i] == WirelessConnectStateEnum.PEDAL_DISCONNECT)
                            {
                                _plugin._calculations.pedalWirelessStatus[i] = WirelessConnectStateEnum.PEDAL_BRIDGE_ENTRY_CONNECT;
                            }
                        }
                        ToastRequested?.Invoke("Pedal Wireless Bridge", "Connection initialized");
                        UiRefreshRequested?.Invoke();
                    }
                    BridgeSerialButtonTextChanged?.Invoke("Disconnect");
                }
            }
            else
            {
                StopBridgeSerialTimer();
                BridgeSerialButtonTextChanged?.Invoke("Connect");
                if (_plugin._calculations.bridgeConnectionStatus != BridgeConnectStateEnum.BRIDGE_DISCONNECT)
                {
                    UiRefreshRequested?.Invoke();
                    _plugin._calculations.bridgeConnectionStatus = BridgeConnectStateEnum.BRIDGE_DISCONNECT;
                    for (int i = 0; i < 3; i++)
                    {
                        _plugin._calculations.pedalWirelessStatus[i] = WirelessConnectStateEnum.PEDAL_DISCONNECT;
                    }
                }
            }
        }

        private void CheckPedalSerialAutoConnect()
        {
            for (uint pedalIdx = 0; pedalIdx < 3; pedalIdx++)
            {
                if (_plugin.Settings.auto_connect_flag[pedalIdx] != 1) continue;
                if (_plugin.Settings.connect_flag[pedalIdx] != 1) continue;

                if (_plugin.PortExists(_plugin._serialPort[pedalIdx].PortName))
                {
                    if (!_plugin._serialPort[pedalIdx].IsOpen)
                    {
                        OpenPedalSerialRequested?.Invoke(pedalIdx);
                    }
                }
                else
                {
                    _plugin.connectSerialPort[pedalIdx] = false;
                    _plugin.Settings.connect_status[pedalIdx] = 0;
                    _plugin._calculations.ServoStatus[pedalIdx] = 0;
                    UiRefreshRequested?.Invoke();
                }
            }
        }

        private void ApplyPendingGameProfileConfigs()
        {
            for (int i = 0; i < 3; i++)
            {
                if (_plugin.ProfileServicePlugin.GamePofileConfigChange_b[i] &&
                    (_plugin._calculations.pedalWirelessStatus[i] == WirelessConnectStateEnum.PEDAL_WIRELESS_IS_READY ||
                     _plugin._calculations.pedalSerialStatus[i] == ConnectStateEnum.PEDAL_IS_READY))
                {
                    var cfg = _plugin.ProfileServicePlugin.ConfigBuffer[i];
                    _plugin.SendConfigWithoutSaveToEEPROM(cfg, (byte)i);
                    _plugin.dap_config_st[i] = cfg;
                    var matchedConfig = _plugin.ConfigService.ConfigList.FirstOrDefault(
                        item => item.FullPath == _plugin.ProfileServicePlugin.GameConfigPathBuffer[i]);
                    if (matchedConfig != null)
                    {
                        _plugin._calculations.ConfigEditing[i] = matchedConfig.FileName;
                    }
                    _plugin.ProfileServicePlugin.GamePofileConfigChange_b[i] = false;
                    GameProfileConfigApplied?.Invoke(i, cfg);
                }
            }
        }

        private void NotifyPedalConnectionTransitions()
        {
            string connectedText = "";
            bool connectedAny = false;
            for (int i = 0; i < 3; i++)
            {
                if (_pedalWirelessStatusLast[i] != WirelessConnectStateEnum.PEDAL_WIRELESS_IS_READY &&
                    _plugin._calculations.pedalWirelessStatus[i] == WirelessConnectStateEnum.PEDAL_WIRELESS_IS_READY)
                {
                    connectedAny = true;
                    connectedText += PedalConstStrings.PedalID[i] + " ";
                }
                if (_pedalSerialStatusLast[i] != ConnectStateEnum.PEDAL_IS_READY &&
                    _plugin._calculations.pedalSerialStatus[i] == ConnectStateEnum.PEDAL_IS_READY)
                {
                    connectedAny = true;
                    connectedText += PedalConstStrings.PedalID[i] + " ";
                }
            }
            if (connectedAny)
            {
                ToastRequested?.Invoke("Pedal connection status", connectedText + "Connected");
            }

            string disconnectedText = "";
            bool disconnectedAny = false;
            for (int i = 0; i < 3; i++)
            {
                if (_pedalSerialStatusLast[i] == ConnectStateEnum.PEDAL_IS_READY &&
                    _plugin._calculations.pedalSerialStatus[i] == ConnectStateEnum.PEDAL_DISCONNECT)
                {
                    disconnectedAny = true;
                    disconnectedText += PedalConstStrings.PedalID[i] + " ";
                }
                _pedalWirelessStatusLast[i] = _plugin._calculations.pedalWirelessStatus[i];
                _pedalSerialStatusLast[i] = _plugin._calculations.pedalSerialStatus[i];
            }
            if (disconnectedAny)
            {
                ToastRequested?.Invoke("Pedal connection status", disconnectedText + "Disconnected");
            }
        }

        private void CheckBridgeTimeout()
        {
            TimeSpan diffBridge = DateTime.Now - _plugin._calculations.bridgeConnetionlastTime;
            if (diffBridge.TotalMilliseconds <= BridgeDisconnectTimeoutMs ||
                _plugin._calculations.bridgeConnectionStatus != BridgeConnectStateEnum.BRIDGE_IS_READY)
            {
                return;
            }

            if (_plugin.PortExists(_plugin.ESPsync_serialPort.PortName))
            {
                _plugin._calculations.bridgeConnectionStatus = BridgeConnectStateEnum.BRIDGE_ENTRY_CONNECT;
                for (int i = 0; i < 3; i++)
                {
                    _plugin._calculations.pedalWirelessStatus[i] = _plugin.Settings.Pedal_ESPNow_Sync_flag[i]
                        ? WirelessConnectStateEnum.PEDAL_BRIDGE_ENTRY_CONNECT
                        : WirelessConnectStateEnum.PEDAL_DISCONNECT;
                }
            }
            else
            {
                _plugin._calculations.bridgeConnectionStatus = BridgeConnectStateEnum.BRIDGE_DISCONNECT;
                for (int i = 0; i < 3; i++)
                {
                    _plugin._calculations.pedalWirelessStatus[i] = WirelessConnectStateEnum.PEDAL_DISCONNECT;
                }
            }

            UiRefreshRequested?.Invoke();
            ToastRequested?.Invoke("Wireless Connection", "Bridge disconnected");
        }

        private void CheckWirelessPedalTimeouts()
        {
            bool anyChanged = false;
            string disconnectedNames = "";
            for (int i = 0; i < 3; i++)
            {
                if (_plugin._calculations.pedalWirelessStatus[i] != WirelessConnectStateEnum.PEDAL_WIRELESS_IS_READY) continue;

                TimeSpan diff = DateTime.Now - _plugin._calculations.pedalWirelessConnetionlastTime[i];
                if (diff.TotalMilliseconds <= PedalWirelessTimeoutMs) continue;

                if (_plugin._calculations.bridgeConnectionStatus == BridgeConnectStateEnum.BRIDGE_IS_READY ||
                    _plugin.PortExists(_plugin.ESPsync_serialPort.PortName))
                {
                    _plugin._calculations.pedalWirelessStatus[i] = WirelessConnectStateEnum.PEDAL_BRIDGE_ENTRY_CONNECT;
                }
                else
                {
                    _plugin._calculations.pedalWirelessStatus[i] = WirelessConnectStateEnum.PEDAL_DISCONNECT;
                }
                anyChanged = true;
                disconnectedNames += PedalConstStrings.PedalID[i] + " ";
            }

            if (anyChanged)
            {
                UiRefreshRequested?.Invoke();
                ToastRequested?.Invoke("Wireless Connection", disconnectedNames + "disconnected");
            }
        }
    }
}
