using System;
using System.Runtime.InteropServices;

namespace DiyFfbPedal
{
    public enum PacketTransport
    {
        WirelessBridgeHid,
        WiredSerial,
        WirelessBridgeSerial
    }

    /// <summary>
    /// Handles Bridge HID frame reassembly, CRC validation, high-frequency telemetry state updates
    /// (including immediate SimHub virtual controller output on the HID ReadLoop thread), and dispatches typed events
    /// for the UI layer without any WPF dependencies.
    /// </summary>
    public class BridgeHidPacketService : IDisposable
    {
        private const byte PktTypeStart = 0x01;
        private const uint NoConfigSavedHash = 175245064u;
        private const double ValueMaxU16 = 65535.0;

        private static readonly int WifiChannelStructSize = Marshal.SizeOf(typeof(DAP_wifi_channel_st));
        private static readonly int ServoConfigStructSize = Marshal.SizeOf(typeof(DAP_servo_config_st));

        private readonly DIY_FFB_Pedal _plugin;
        private readonly byte[] _rxBuffer = new byte[4096];
        private int _rxIndex;
        private int _expectedTotalLen;
        private bool _isReceiving;
        private byte _lastFanatecBridgeAction = 0xFF;
        private bool _bridgeVersionWarningRaised;
        private bool _disposed;

        /// <summary>Last basic-state joystick output received per pedal (0=Clutch, 1=Brake, 2=Throttle).</summary>
        public double[] PedalPositionReading { get; } = new double[3];

        /// <summary>Last header protocol version received per pedal.</summary>
        public byte[] PedalVersion { get; } = new byte[3];

        // --- Events raised on the HID ReadLoop thread (UI subscribers must marshal via Dispatcher) ---

        public event Action<uint> ConfigAutoReadRequested;
        public event Action<uint> WiredConfigAutoReadRequested;
        public event Action<string, string> ToastRequested;
        public event Action<string> BridgeErrorReported;
        public event Action<byte, byte> RudderSyncDelayReported;
        public event Action<float, float> RudderDeflectionUpdated;
        public event Action<double, double> RudderJoystickUpdated;
        public event Action<ushort, ushort> PedalForceTravelUpdated;
        public event Action<ushort> PedalKinematicsUpdated;
        public event Action<ushort> PedalJoystickUpdated;
        public event Action<ushort, ushort, byte, byte> BasicPedalStateReceived;
        public event Action<ushort, DAP_state_extended_st> ExtendedPedalStateReceived;
        public event Action<byte> BridgeVersionMismatchDetected;
        public event Action<byte> FanatecBridgeActionChanged;
        public event Action<int> UnassignedPedalsDetected;
        public event Action<DAP_bridge_state_st> BridgeStateReceived;
        public event Action<string, bool> BridgeLogReceived;
        public event Action<string> BridgePairingMessageReceived;
        public event Action<ushort, DAP_config_st> PedalConfigReceived;
        public event Action<ushort, string> PedalConfigErrorReceived;
        public event Action<DAP_mac_addresses_st> MacAddressesReceived;
        public event Action<DAP_wifi_channel_st> WifiChannelResponseReceived;
        public event Action<ushort, short> ServoModbusAckReceived;

        /// <summary>
        /// Optional provider returning the currently selected pedal index in the UI
        /// so UI-only telemetry events (force/travel, kinematics, joystick curve markers)
        /// are filtered consistently.
        /// </summary>
        public Func<uint> SelectedPedalIndexProvider { get; set; }

        public BridgeHidPacketService(DIY_FFB_Pedal plugin)
        {
            _plugin = plugin ?? throw new ArgumentNullException(nameof(plugin));
            if (_plugin.BridgeHidService != null)
            {
                _plugin.BridgeHidService.OnDataReceived += OnRawDataReceived;
            }
        }

        public void ResetVersionWarning()
        {
            _bridgeVersionWarningRaised = false;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_plugin?.BridgeHidService != null)
            {
                _plugin.BridgeHidService.OnDataReceived -= OnRawDataReceived;
            }
        }

        public void OnRawDataReceived(byte[] buffer, int count)
        {
            if (buffer == null || count < 4) return;

            byte type = buffer[1];
            int totalLen = buffer[2];
            int chunkLen = buffer[3];

            if (type == PktTypeStart)
            {
                _rxIndex = 0;
                _expectedTotalLen = totalLen;
                _isReceiving = true;
                if (_expectedTotalLen > _rxBuffer.Length)
                {
                    _isReceiving = false;
                    return;
                }
            }

            if (!_isReceiving) return;

            if (_rxIndex + chunkLen > _rxBuffer.Length || 4 + chunkLen > count)
            {
                _isReceiving = false;
                return;
            }

            if (chunkLen > 0)
            {
                Buffer.BlockCopy(buffer, 4, _rxBuffer, _rxIndex, chunkLen);
                _rxIndex += chunkLen;
            }

            if (_rxIndex >= _expectedTotalLen)
            {
                _isReceiving = false;
                ProcessFullPacket(_rxBuffer, _expectedTotalLen);
            }
        }

        private void ProcessFullPacket(byte[] data, int length)
        {
            if (length <= 0 || _plugin == null) return;

            unsafe
            {
                if (length == sizeof(DAP_state_basic_st))
                {
                    ProcessBasicState(data);
                    return;
                }
                if (length == sizeof(DAP_state_extended_st))
                {
                    ProcessExtendedState(data);
                    return;
                }
                // DAP_bridge_state_st and DAP_mac_addresses_st are both 48 bytes; disambiguate via payloadType (byte 2).
                if (length == sizeof(DAP_bridge_state_st) && data.Length > 2 && data[2] == (byte)Constants.bridgeStatePayloadType)
                {
                    ProcessBridgeState(data);
                    return;
                }
                if (length == sizeof(Dap_hidmessage_st))
                {
                    ProcessHidMessage(data);
                    return;
                }
                if (length == sizeof(DAP_config_st))
                {
                    ProcessConfigPacket(data);
                    return;
                }
                if (length == sizeof(DAP_mac_addresses_st) && data.Length > 2 && data[2] == (byte)Constants.macAddressesPayload_type)
                {
                    ProcessMacAddressesPacket(data);
                    return;
                }
            }

            // DAP_wifi_channel_st and DAP_servo_config_st are both 52 bytes; disambiguate via payloadType (byte 2).
            if (length == WifiChannelStructSize && data.Length > 2 && data[2] == Constants.wifiChannelPayloadType)
            {
                ProcessWifiChannelPacket(data, length);
            }
            else if (length == ServoConfigStructSize && data.Length > 2 && data[2] == Constants.servoConfigPayload_type)
            {
                ProcessServoConfigPacket(data, length);
            }
        }

        private unsafe void ProcessBasicState(byte[] data)
        {
            ProcessBasicStatePacket(data, PacketTransport.WirelessBridgeHid, 0xFFFF, out _);
        }

        /// <summary>
        /// Decodes and applies a <see cref="DAP_state_basic_st"/> packet from either Wireless Bridge HID
        /// or Wired Serial transport. Returns true when payloadType and CRC are valid.
        /// </summary>
        public unsafe bool ProcessBasicStatePacket(byte[] data, PacketTransport transport, ushort overridePedalIndex, out DAP_state_basic_st state)
        {
            DAP_state_basic_st localState = ReadBasicState(data);
            state = localState;
            DAP_state_basic_st* vState = &localState;
            byte* pState = (byte*)vState;
            ushort pedalSelected = overridePedalIndex < 3 ? overridePedalIndex : localState.payloadHeader_.PedalTag;
            if (pedalSelected >= 3) return false;

            if (transport != PacketTransport.WiredSerial)
            {
                // Ignore wireless data if wireless communication is disabled for this pedal
                if (!_plugin.Settings.Pedal_ESPNow_Sync_flag[pedalSelected])
                {
                    _plugin._calculations.pedalWirelessStatus[pedalSelected] = WirelessConnectStateEnum.PEDAL_DISCONNECT;
                    _plugin._calculations.rssi[pedalSelected] = 0;
                    SetVirtualControllerAxis(pedalSelected, 0);
                    return false;
                }
            }

            bool validType = state.payloadHeader_.payloadType == Constants.pedalStateBasicPayload_type;
            PedalVersion[pedalSelected] = state.payloadHeader_.version;
            bool validCrc = _plugin.checksumCalc(pState, sizeof(payloadHeader) + sizeof(payloadPedalState_Basic)) == state.payloadFooter_.checkSum;

            if (!validType || !validCrc) return false;

            if (transport == PacketTransport.WirelessBridgeHid)
            {
                System.Threading.Interlocked.Increment(ref _plugin._calculations.PedalHidRxCount[pedalSelected]);
            }

            // Write ControlMapper virtual controller data immediately (no UI dispatcher latency on ReadLoop thread)
            ushort joystickOutput = state.payloadPedalBasicState_.joystickOutput_u16;
            PedalPositionReading[pedalSelected] = joystickOutput;
            _plugin.rawGameOutput[pedalSelected] = joystickOutput;

            if (transport == PacketTransport.WirelessBridgeHid)
            {
                var status = _plugin._calculations.pedalWirelessStatus[pedalSelected];
                if (status == WirelessConnectStateEnum.PEDAL_BRIDGE_ENTRY_CONNECT
                    || status == WirelessConnectStateEnum.PEDAL_DISCONNECT)
                {
                    _plugin._calculations.pedalWirelessStatus[pedalSelected] = WirelessConnectStateEnum.PEDAL_GET_BASIC_PACKETS_OVER_ESPNOW;
                    ConfigAutoReadRequested?.Invoke(pedalSelected);
                }
                _plugin._calculations.pedalWirelessConnetionlastTime[pedalSelected] = DateTime.Now;
            }
            else if (transport == PacketTransport.WiredSerial)
            {
                var status = _plugin._calculations.pedalSerialStatus[pedalSelected];
                if (status == ConnectStateEnum.PEDAL_ENTRY_CONNECT
                    || status == ConnectStateEnum.PEDAL_DISCONNECT)
                {
                    _plugin._calculations.pedalSerialStatus[pedalSelected] = ConnectStateEnum.PEDAL_GET_BASIC_PACKETS;
                    if (!_plugin.Settings.Pedal_ESPNow_Sync_flag[pedalSelected])
                    {
                        WiredConfigAutoReadRequested?.Invoke(pedalSelected);
                    }
                }
                _plugin._calculations.pedalSerialConnetionlastTime[pedalSelected] = DateTime.Now;
            }

            SetVirtualControllerAxis(pedalSelected, joystickOutput);

            // Check servo status transitions
            byte prevServoStatus = _plugin._calculations.ServoStatus[pedalSelected];
            byte newServoStatus = state.payloadPedalBasicState_.servoStatus;
            if (prevServoStatus == (byte)enumServoStatus.On && newServoStatus == (byte)enumServoStatus.Idle)
            {
                ToastRequested?.Invoke("Wireless Connection", $"Pedal:{pedalSelected} Servo idle reach timeout, power cutoff, please restart pedal to wake it up");
            }
            if (prevServoStatus == (byte)enumServoStatus.On && newServoStatus == (byte)enumServoStatus.ForceStop)
            {
                ToastRequested?.Invoke("Wireless Connection", $"Pedal:{pedalSelected} force Stopped");
            }

            _plugin._calculations.ServoStatus[pedalSelected] = newServoStatus;
            _plugin._calculations.UpdateServoErrorState(
                pedalSelected,
                state.payloadPedalBasicState_.error_code_u8,
                state.payloadPedalBasicState_.servoAlarmCode_u16);

            if (transport == PacketTransport.WirelessBridgeHid && state.payloadPedalBasicState_.error_code_u8 != 0)
            {
                _plugin.PedalErrorCode = state.payloadPedalBasicState_.error_code_u8;
                _plugin.PedalErrorIndex = (byte)pedalSelected;
                string errorText = FormatPedalErrorText(
                    state.payloadPedalBasicState_.error_code_u8,
                    state.payloadPedalBasicState_.servoAlarmCode_u16);
                string formatted = $"Pedal:{pedalSelected} E:{state.payloadPedalBasicState_.error_code_u8}-{errorText}";
                SimHub.Logging.Current.Info("DIYFFBPedal " + formatted);
                BridgeErrorReported?.Invoke(formatted);
            }

            // Update PedalStatus
            DAP_config_st pedalConfig = _plugin.dap_config_st[pedalSelected];
            _plugin.PedalStatusInstance.PedalForceInPercent[pedalSelected] = state.payloadPedalBasicState_.pedalForce_u16 / ValueMaxU16 * 100.0;
            _plugin.PedalStatusInstance.PedalTravelInPercent[pedalSelected] = state.payloadPedalBasicState_.pedalPosition_u16 / ValueMaxU16 * 100.0;
            _plugin.PedalStatusInstance.PedalMaxForce[pedalSelected] = (int)pedalConfig.payloadPedalConfig_.maxForce;
            _plugin.PedalStatusInstance.PedalMinForce[pedalSelected] = (int)pedalConfig.payloadPedalConfig_.preloadForce;
            _plugin.PedalStatusInstance.UpdatePedalStatus();
            if (transport == PacketTransport.WirelessBridgeHid)
            {
                _plugin.PedalStatusInstance.UpdatePedalAngles(pedalSelected, pedalConfig, state.payloadPedalBasicState_.pedalPosition_u16);
            }
            _plugin.rawPedalPos[pedalSelected] = state.payloadPedalBasicState_.pedalPosition_u16;

            if (transport == PacketTransport.WirelessBridgeHid)
            {
                UpdateRudderLiveState(pedalSelected, state.payloadPedalBasicState_.rudderSyncDelay_ms);
            }

            // Firmware version for every pedal (so each HOME card can show it)
            for (int i = 0; i < 3; i++)
            {
                _plugin._calculations.PedalFirmwareVersion[pedalSelected, i] = state.payloadPedalBasicState_.pedalFirmwareVersion_u8[i];
            }

            if (transport == PacketTransport.WirelessBridgeHid)
            {
                uint selectedIndex = SelectedPedalIndexProvider?.Invoke() ?? 0;
                if (selectedIndex == pedalSelected)
                {
                    ushort pos = state.payloadPedalBasicState_.pedalPosition_u16;
                    ushort force = state.payloadPedalBasicState_.pedalForce_u16;
                    int xShowed = (int)(100 * pos / ValueMaxU16);
                    _plugin.pedal_state_in_ratio = (byte)xShowed;

                    PedalForceTravelUpdated?.Invoke(pos, force);
                    PedalKinematicsUpdated?.Invoke(pos);
                    PedalJoystickUpdated?.Invoke(pedalConfig.payloadPedalConfig_.travelAsJoystickOutput_u8 == 1 ? pos : force);
                }

                BasicPedalStateReceived?.Invoke(
                    pedalSelected,
                    state.payloadPedalBasicState_.pedalPosition_u16,
                    state.payloadHeader_.version,
                    state.payloadPedalBasicState_.rudderSyncDelay_ms);
            }

            return true;
        }

        private unsafe void ProcessExtendedState(byte[] data)
        {
            ProcessExtendedStatePacket(data, PacketTransport.WirelessBridgeHid, 0xFFFF, out _);
        }

        /// <summary>
        /// Decodes and applies a <see cref="DAP_state_extended_st"/> packet.
        /// Returns true when payloadType and CRC are valid.
        /// </summary>
        public unsafe bool ProcessExtendedStatePacket(byte[] data, PacketTransport transport, ushort overridePedalIndex, out DAP_state_extended_st extState)
        {
            DAP_state_extended_st localExt = ReadExtendedState(data);
            extState = localExt;
            DAP_state_extended_st* vState = &localExt;
            byte* pState = (byte*)vState;
            ushort pedalSelected = overridePedalIndex < 3 ? overridePedalIndex : localExt.payloadHeader_.PedalTag;
            if (pedalSelected >= 3) return false;

            if (transport == PacketTransport.WirelessBridgeHid && !_plugin.Settings.Pedal_ESPNow_Sync_flag[pedalSelected])
            {
                return false;
            }

            bool validType = extState.payloadHeader_.payloadType == Constants.pedalStateExtendedPayload_type;
            bool validCrc = _plugin.checksumCalc(pState, sizeof(payloadHeader) + sizeof(payloadPedalState_Extended)) == extState.payloadFooter_.checkSum;
            if (!validType || !validCrc) return false;

            if (_plugin._calculations != null)
            {
                if (transport == PacketTransport.WirelessBridgeHid)
                {
                    System.Threading.Interlocked.Increment(ref _plugin._calculations.PedalHidRxCount[pedalSelected]);
                }
                _plugin._calculations.pedalState_extended[pedalSelected] = extState;
                _plugin._calculations.pedalState_extended_counter[pedalSelected]++;
                _plugin._calculations.OnExtendedStateReceived?.Invoke(pedalSelected, extState);
            }

            if (transport == PacketTransport.WirelessBridgeHid)
            {
                ExtendedPedalStateReceived?.Invoke(pedalSelected, extState);
            }

            return true;
        }

        private unsafe void ProcessBridgeState(byte[] data)
        {
            ProcessBridgeStatePacket(data, PacketTransport.WirelessBridgeHid, out _);
        }

        /// <summary>
        /// Decodes and applies a <see cref="DAP_bridge_state_st"/> packet from Wireless Bridge HID
        /// or Bridge Serial transport. Returns true when payloadType and CRC are valid.
        /// </summary>
        public unsafe bool ProcessBridgeStatePacket(byte[] data, PacketTransport transport, out DAP_bridge_state_st bridgeState)
        {
            DAP_bridge_state_st localBridge = ReadBridgeState(data);
            bridgeState = localBridge;
            DAP_bridge_state_st* vState = &localBridge;
            byte* pState = (byte*)vState;

            bool validType = localBridge.payLoadHeader_.payloadType == Constants.bridgeStatePayloadType;
            if (validType && localBridge.payLoadHeader_.version != Constants.pedalConfigPayload_version && !_bridgeVersionWarningRaised)
            {
                _bridgeVersionWarningRaised = true;
                BridgeVersionMismatchDetected?.Invoke(localBridge.payLoadHeader_.version);
            }

            bool validCrc = _plugin.checksumCalc(pState, sizeof(payloadHeader) + sizeof(payloadBridgeState)) == localBridge.payloadFooter_.checkSum;
            if (!validType || !validCrc) return false;

            byte bridgeAction = localBridge.payloadBridgeState_.Bridge_action;
            if ((bridgeAction & 0xC0) != (_lastFanatecBridgeAction & 0xC0))
            {
                _lastFanatecBridgeAction = bridgeAction;
                FanatecBridgeActionChanged?.Invoke(bridgeAction);
            }

            if (transport == PacketTransport.WirelessBridgeHid)
            {
                if (_plugin._calculations.bridgeConnectionStatus == BridgeConnectStateEnum.BRIDGE_ENTRY_CONNECT)
                {
                    _plugin._calculations.bridgeConnectionStatus = BridgeConnectStateEnum.BRIDGE_IS_READY;
                }
                _plugin._calculations.bridgeConnetionlastTime = DateTime.Now;

                if (localBridge.payloadBridgeState_.unassignedPedalCount > 0 &&
                    _plugin._calculations.unassignedPedalCount != localBridge.payloadBridgeState_.unassignedPedalCount)
                {
                    UnassignedPedalsDetected?.Invoke(localBridge.payloadBridgeState_.unassignedPedalCount);
                }
                _plugin._calculations.unassignedPedalCount = localBridge.payloadBridgeState_.unassignedPedalCount;
            }

            for (int pedalIdx = 0; pedalIdx < 3; pedalIdx++)
            {
                if (_plugin.Settings.Pedal_ESPNow_Sync_flag[pedalIdx])
                {
                    _plugin._calculations.rssi[pedalIdx] = localBridge.payloadBridgeState_.Pedal_RSSI_realtime[pedalIdx];
                }
                else
                {
                    _plugin._calculations.rssi[pedalIdx] = 0;
                    _plugin._calculations.pedalWirelessStatus[pedalIdx] = WirelessConnectStateEnum.PEDAL_DISCONNECT;
                }
                if (transport == PacketTransport.WirelessBridgeHid)
                {
                    int macOffset = pedalIdx * 6;
                    for (int macIndex = 0; macIndex < 6; macIndex++)
                    {
                        _plugin._calculations.unassignedPedalMacaddress[pedalIdx][macIndex] =
                            localBridge.payloadBridgeState_.macAddressDetection[macOffset + macIndex];
                    }
                }
                _plugin._calculations.BridgeFirmwareVersion[pedalIdx] = localBridge.payloadBridgeState_.Bridge_firmware_version_u8[pedalIdx];
            }

            if (transport == PacketTransport.WirelessBridgeHid)
            {
                BridgeStateReceived?.Invoke(localBridge);
            }

            return true;
        }

        private unsafe void ProcessHidMessage(byte[] data)
        {
            Dap_hidmessage_st msg = ReadHidMessage(data);
            bool valid = msg.payloadType == Constants.pedalHidMessage_type
                && msg.magicKey1 == Constants.ESPNOW_LOG_MAGIC_KEY
                && msg.magicKey2 == Constants.ESPNOW_LOG_MAGIC_KEY_2;
            if (!valid) return;

            int safeLen = Math.Min((int)msg.length, 235);
            if (safeLen <= 0) return;

            string rawText = System.Text.Encoding.UTF8.GetString(msg.text, safeLen);
            string timestamp = DateTime.Now.ToString("HH:mm:ss");
            BridgeLogReceived?.Invoke($"[{timestamp}] {rawText}\n", true);

            if (rawText.StartsWith("[PAIR_CANDIDATE]") || rawText.StartsWith("[PAIR_WINDOW]"))
            {
                BridgePairingMessageReceived?.Invoke(rawText);
            }
        }

        private unsafe void ProcessConfigPacket(byte[] data)
        {
            ProcessConfigPacket(data, PacketTransport.WirelessBridgeHid, 0xFFFF, out _, out _);
        }

        /// <summary>
        /// Decodes and applies a <see cref="DAP_config_st"/> packet from either Wireless Bridge HID
        /// or Wired Serial transport. Returns true when payloadType and CRC are valid.
        /// </summary>
        public unsafe bool ProcessConfigPacket(byte[] data, PacketTransport transport, ushort overridePedalIndex, out DAP_config_st config, out string diagnostics)
        {
            DAP_config_st localConfig = ReadConfig(data);
            config = localConfig;
            DAP_config_st* vConfig = &localConfig;
            byte* pConfig = (byte*)vConfig;
            ushort pedalSelected = overridePedalIndex < 3 ? overridePedalIndex : localConfig.payloadHeader_.PedalTag;
            diagnostics = string.Empty;
            if (pedalSelected >= 3) return false;

            if (transport != PacketTransport.WiredSerial && !_plugin.Settings.Pedal_ESPNow_Sync_flag[pedalSelected])
            {
                return false;
            }

            bool validType = localConfig.payloadHeader_.payloadType == Constants.pedalConfigPayload_type;
            ushort expectedCrc = _plugin.checksumCalc(pConfig, sizeof(payloadHeader) + sizeof(payloadPedalConfig));
            bool validCrc = expectedCrc == localConfig.payloadFooter_.checkSum;

            string timestamp = transport == PacketTransport.WirelessBridgeHid ? $"[{DateTime.Now:HH:mm:ss}] " : string.Empty;
            diagnostics =
                $"{timestamp}Pedal:{pedalSelected} Payload config payload check: {validType}\n" +
                $"{timestamp}Pedal:{pedalSelected} Payload expected:{Constants.pedalConfigPayload_type} Payload get:{localConfig.payloadHeader_.payloadType}\n" +
                $"{timestamp}Pedal:{pedalSelected} Payload config crc check: {validCrc}\n" +
                $"{timestamp}Pedal:{pedalSelected} CRC expected{expectedCrc} CRC Get:{localConfig.payloadFooter_.checkSum}\n";

            if (validType && validCrc)
            {
                if (transport == PacketTransport.WirelessBridgeHid)
                {
                    if (_plugin._calculations.pedalWirelessStatus[pedalSelected] == WirelessConnectStateEnum.PEDAL_GET_BASIC_PACKETS_OVER_ESPNOW)
                    {
                        _plugin._calculations.pedalWirelessStatus[pedalSelected] = WirelessConnectStateEnum.PEDAL_WIRELESS_IS_READY;
                    }
                }
                else if (transport == PacketTransport.WiredSerial)
                {
                    if (_plugin._calculations.pedalSerialStatus[pedalSelected] == ConnectStateEnum.PEDAL_GET_BASIC_PACKETS)
                    {
                        _plugin._calculations.pedalSerialStatus[pedalSelected] = ConnectStateEnum.PEDAL_IS_READY;
                    }
                }

                _plugin.dap_config_st[pedalSelected] = localConfig;
                _plugin.HardwareGuard?.CaptureFromPedal(pedalSelected, localConfig);

                if (transport != PacketTransport.WirelessBridgeSerial)
                {
                    _plugin.ConfigLiveService?.LockPreviewFromReadback(pedalSelected);

                    if (localConfig.payloadPedalConfig_.configHash_u32 == NoConfigSavedHash)
                    {
                        _plugin.Settings.DefaultConfig[pedalSelected] = "";
                        _plugin._calculations.ConfigEditing[pedalSelected] = "";
                        ToastRequested?.Invoke(
                            $"{PedalConstStrings.PedalID[pedalSelected]}: no config saved on the pedal",
                            "Open its Config Editor and use 'Save to pedal' (step 7, Save).");
                    }
                    else
                    {
                        _plugin._calculations.ConfigEditing[pedalSelected] =
                            _plugin.ConfigService.ConfigHashMap.GetFileName(localConfig.payloadPedalConfig_.configHash_u32);
                    }

                    _plugin._calculations.IsModifiedConfigNotSave[_plugin.Settings.table_selected] = false;
                    _plugin.ConfigLiveService?.BeginApplyConfig();
                }

                if (transport == PacketTransport.WirelessBridgeHid)
                {
                    PedalConfigReceived?.Invoke(pedalSelected, localConfig);
                }
                return true;
            }

            if (transport == PacketTransport.WirelessBridgeHid)
            {
                PedalConfigErrorReceived?.Invoke(pedalSelected, diagnostics);
            }
            return false;
        }

        /// <summary>
        /// Decodes a wired <see cref="DAP_mac_addresses_st"/> response, applying the role-mismatch guard
        /// so stale COM port mappings do not silently overwrite existing assignments.
        /// Returns true when payloadType and CRC are valid.
        /// </summary>
        public unsafe bool ProcessWiredMacAddressesPacket(byte[] data, ushort pedalSelected)
        {
            DAP_mac_addresses_st macs = ReadMacAddresses(data);
            DAP_mac_addresses_st* pMacs = &macs;
            byte* pBytes = (byte*)pMacs;

            if (macs.payloadHeader_.payloadType != Constants.macAddressesPayload_type) return false;
            if (_plugin.checksumCalc(pBytes, sizeof(payloadHeader) + sizeof(payloadMacAddresses)) != macs.payloadFooter_.checkSum) return false;

            string ownMac = macs.payloadMacAddresses_.GetOwnMacAddressString();
            if (!string.IsNullOrWhiteSpace(ownMac))
            {
                byte ownNodeType = macs.payloadMacAddresses_.ownNodeType_u8;
                string previousMac = (_plugin.Settings.AssignedPedalMac != null && _plugin.Settings.AssignedPedalMac.Length > pedalSelected)
                    ? _plugin.Settings.AssignedPedalMac[pedalSelected] : null;
                bool wouldChangeAssignment = !string.IsNullOrWhiteSpace(previousMac) &&
                    previousMac != "--" && previousMac != "00:00:00:00:00:00" &&
                    !string.Equals(previousMac, ownMac, StringComparison.OrdinalIgnoreCase);
                bool roleMismatch = ownNodeType <= (byte)PedalIdEnum.PEDAL_ID_THROTTLE && ownNodeType != pedalSelected;

                if (roleMismatch && wouldChangeAssignment)
                {
                    ToastRequested?.Invoke(
                        "Pedal Role Mismatch",
                        $"Device on {PedalConstStrings.PedalID[pedalSelected]} port identifies as {PedalConstStrings.PedalID[ownNodeType]} - not auto-assigned. " +
                        "Use the tab's config assignment to reassign it deliberately if intended.");
                }
                else
                {
                    EnsureMacArrayCapacity();
                    _plugin.Settings.AssignedPedalMac[pedalSelected] = ownMac;
                    if (_plugin._calculations?.unassignedPedalMacaddress != null && _plugin._calculations.unassignedPedalMacaddress.Length > pedalSelected)
                    {
                        string[] macParts = ownMac.Split(':');
                        if (macParts.Length == 6)
                        {
                            byte[] macBytes = new byte[6];
                            for (int mi = 0; mi < 6; mi++)
                            {
                                macBytes[mi] = Convert.ToByte(macParts[mi], 16);
                            }
                            _plugin._calculations.unassignedPedalMacaddress[pedalSelected] = macBytes;
                        }
                    }
                }
            }

            return true;
        }

        private unsafe void ProcessMacAddressesPacket(byte[] data)
        {
            DAP_mac_addresses_st macs = ReadMacAddresses(data);
            DAP_mac_addresses_st* pMacs = &macs;
            byte* pBytes = (byte*)pMacs;

            if (macs.payloadHeader_.payloadType != Constants.macAddressesPayload_type) return;
            if (_plugin.checksumCalc(pBytes, sizeof(payloadHeader) + sizeof(payloadMacAddresses)) != macs.payloadFooter_.checkSum) return;

            string ownMac = macs.payloadMacAddresses_.GetOwnMacAddressString();
            byte ownNode = macs.payloadMacAddresses_.ownNodeType_u8;
            if (ownNode < 4 && !string.IsNullOrWhiteSpace(ownMac))
            {
                EnsureMacArrayCapacity();
                _plugin.Settings.AssignedPedalMac[ownNode] = ownMac;
            }

            for (int i = 0; i < 4; i++)
            {
                string m = macs.payloadMacAddresses_.GetMacAddressString(i);
                if (!string.IsNullOrWhiteSpace(m) && m != "00:00:00:00:00:00" && m != "--")
                {
                    EnsureMacArrayCapacity();
                    _plugin.Settings.AssignedPedalMac[i] = m;
                }
            }

            if (macs.payloadMacAddresses_.wifiChannel_u8 >= 1 && macs.payloadMacAddresses_.wifiChannel_u8 <= 14)
            {
                _plugin.Settings.ActiveWifiChannel = macs.payloadMacAddresses_.wifiChannel_u8;
            }

            MacAddressesReceived?.Invoke(macs);
        }

        /// <summary>
        /// Decodes a <see cref="DAP_wifi_channel_st"/> packet and raises
        /// <see cref="WifiChannelResponseReceived"/> when valid.
        /// Returns true when payloadType and CRC are valid.
        /// </summary>
        public bool ProcessWifiChannelPacket(byte[] data, int length)
        {
            byte[] packetCopy = new byte[length];
            Buffer.BlockCopy(data, 0, packetCopy, 0, length);

            GCHandle handle = GCHandle.Alloc(packetCopy, GCHandleType.Pinned);
            try
            {
                DAP_wifi_channel_st wc = (DAP_wifi_channel_st)Marshal.PtrToStructure(
                    handle.AddrOfPinnedObject(), typeof(DAP_wifi_channel_st));

                bool validType = wc.payloadHeader_.payloadType == Constants.wifiChannelPayloadType;
                ushort calcCrc = _plugin.checksumCalcArray(packetCopy,
                    Marshal.SizeOf(typeof(payloadHeader)) + Marshal.SizeOf(typeof(payloadWifiChannel)));
                if (validType && calcCrc == wc.payloadFooter_.checkSum)
                {
                    WifiChannelResponseReceived?.Invoke(wc);
                    return true;
                }
                return false;
            }
            finally
            {
                handle.Free();
            }
        }

        /// <summary>
        /// Decodes a <see cref="DAP_servo_config_st"/> Modbus ACK packet and raises
        /// <see cref="ServoModbusAckReceived"/> for each valid register entry.
        /// Returns true when payloadType and CRC are valid.
        /// </summary>
        public bool ProcessServoConfigPacket(byte[] data, int length)
        {
            byte[] packetCopy = new byte[length];
            Buffer.BlockCopy(data, 0, packetCopy, 0, length);

            GCHandle handle = GCHandle.Alloc(packetCopy, GCHandleType.Pinned);
            try
            {
                DAP_servo_config_st sc = (DAP_servo_config_st)Marshal.PtrToStructure(
                    handle.AddrOfPinnedObject(), typeof(DAP_servo_config_st));

                bool validType = sc.payloadHeader_st.payloadType == Constants.servoConfigPayload_type;
                ushort calcCrc = _plugin.checksumCalcArray(packetCopy,
                    Marshal.SizeOf(typeof(payloadHeader)) + Marshal.SizeOf(typeof(payloadServoConfig)));
                if (validType && calcCrc == sc.payloadFooter_st.checkSum)
                {
                    byte n = sc.payloadServoConfig_st.numValidFields;
                    if (n > 10) n = 10;
                    for (int i = 0; i < n; i++)
                    {
                        ushort addr = sc.payloadServoConfig_st.registerAddresses[i];
                        short val = (short)sc.payloadServoConfig_st.registerValues[i];
                        ServoModbusAckReceived?.Invoke(addr, val);
                    }
                    return true;
                }
                return false;
            }
            finally
            {
                handle.Free();
            }
        }

        private void UpdateRudderLiveState(ushort pedalSelected, byte rudderSyncDelayMs)
        {
            bool isRudderActive = _plugin.Rudder_status || _plugin._calculations.Rudder_status;
            if (!isRudderActive)
            {
                RudderJoystickUpdated?.Invoke(0.5, 0.0);
                RudderDeflectionUpdated?.Invoke(0.5f, -1f);
                return;
            }

            uint leftIdx = (_plugin.Rudder_Pedal_idx != null && _plugin.Rudder_Pedal_idx.Length > 0) ? _plugin.Rudder_Pedal_idx[0] : 1u;
            uint rightIdx = (_plugin.Rudder_Pedal_idx != null && _plugin.Rudder_Pedal_idx.Length > 1) ? _plugin.Rudder_Pedal_idx[1] : 2u;
            double leftRel = Math.Max(0.0, Math.Min(1.0, _plugin.rawPedalPos[leftIdx] / ValueMaxU16));
            double rightRel = Math.Max(0.0, Math.Min(1.0, _plugin.rawPedalPos[rightIdx] / ValueMaxU16));
            bool isToeBrakeMode = _plugin.Settings.rudderMode == 3
                || (_plugin.Settings.rudderMode == 2 && (_plugin.Rudder_brake_status || (leftRel > 0.52 && rightRel > 0.52)));

            if (isToeBrakeMode)
            {
                RudderDeflectionUpdated?.Invoke((float)rightRel, (float)(1.0 - leftRel));
                double toeRatio = Math.Max(0.0, Math.Min(1.0, (Math.Max(leftRel, rightRel) - 0.5) * 2.0));
                RudderJoystickUpdated?.Invoke(0.5, toeRatio);
                SetVirtualControllerRudderAxes(0.5, toeRatio);
            }
            else
            {
                double rudderRatio = Math.Max(0.0, Math.Min(1.0, 0.5 + 0.5 * (rightRel - leftRel)));
                RudderDeflectionUpdated?.Invoke((float)rudderRatio, -1f);
                RudderJoystickUpdated?.Invoke(rudderRatio, 0.0);
                SetVirtualControllerRudderAxes(rudderRatio, 0.0);
            }

            if (_plugin.Rudder_status && (pedalSelected == leftIdx || pedalSelected == rightIdx))
            {
                RudderSyncDelayReported?.Invoke((byte)pedalSelected, rudderSyncDelayMs);
            }
        }

        private void SetVirtualControllerAxis(ushort pedalSelected, ushort joystickOutput)
        {
            if (_plugin.Settings.vjoy_output_flag != 1 || _plugin._calculations._virtualController == null) return;
            bool isRudderActive = _plugin.Rudder_status || _plugin._calculations.Rudder_status;
            if (isRudderActive && _plugin.Rudder_Pedal_idx != null && _plugin.Rudder_Pedal_idx.Length >= 2)
            {
                if (pedalSelected == _plugin.Rudder_Pedal_idx[0] || pedalSelected == _plugin.Rudder_Pedal_idx[1])
                {
                    return;
                }
            }
            _plugin._calculations._virtualController.SetPedalAxis(pedalSelected, joystickOutput / 65535.0);
        }

        private void SetVirtualControllerRudderAxes(double rudderRatio, double toeRatio)
        {
            if (_plugin.Settings.vjoy_output_flag != 1 || _plugin._calculations._virtualController == null) return;
            _plugin._calculations._virtualController.SetRudderAxis(rudderRatio);
            _plugin._calculations._virtualController.SetToeBrakeAxis(toeRatio);
        }

        private void EnsureMacArrayCapacity()
        {
            if (_plugin.Settings.AssignedPedalMac == null || _plugin.Settings.AssignedPedalMac.Length < 4)
            {
                Array.Resize(ref _plugin.Settings.AssignedPedalMac, 4);
            }
        }

        public static string FormatPedalErrorText(byte errorCode, ushort servoAlarmCode)
        {
            switch (errorCode)
            {
                case 12: return "Servo Lost connection";
                case 13:
                    return "Servo alarm "
                        + UIFunction.ServoLedIndicator.FormatAlarmCode(servoAlarmCode)
                        + " "
                        + UIFunction.ServoLedIndicator.DecodeAlarm(servoAlarmCode);
                case 101: return "Config payload type error";
                case 102: return "Config version error";
                case 103: return "Config CRC error";
                case 111: return "Action payload type error";
                case 122: return "Action version error";
                case 123: return "Action CRC error";
                default: return string.Empty;
            }
        }

        private static unsafe DAP_state_basic_st ReadBasicState(byte[] buffer)
        {
            if (buffer == null || buffer.Length < sizeof(DAP_state_basic_st)) return default(DAP_state_basic_st);
            fixed (byte* p = buffer) { return *(DAP_state_basic_st*)p; }
        }

        private static unsafe DAP_state_extended_st ReadExtendedState(byte[] buffer)
        {
            if (buffer == null || buffer.Length < sizeof(DAP_state_extended_st)) return default(DAP_state_extended_st);
            fixed (byte* p = buffer) { return *(DAP_state_extended_st*)p; }
        }

        private static unsafe DAP_bridge_state_st ReadBridgeState(byte[] buffer)
        {
            if (buffer == null || buffer.Length < sizeof(DAP_bridge_state_st)) return default(DAP_bridge_state_st);
            fixed (byte* p = buffer) { return *(DAP_bridge_state_st*)p; }
        }

        private static unsafe Dap_hidmessage_st ReadHidMessage(byte[] buffer)
        {
            if (buffer == null || buffer.Length < sizeof(Dap_hidmessage_st)) return default(Dap_hidmessage_st);
            fixed (byte* p = buffer) { return *(Dap_hidmessage_st*)p; }
        }

        private static unsafe DAP_config_st ReadConfig(byte[] buffer)
        {
            if (buffer == null || buffer.Length < sizeof(DAP_config_st)) return default(DAP_config_st);
            fixed (byte* p = buffer) { return *(DAP_config_st*)p; }
        }

        private static unsafe DAP_mac_addresses_st ReadMacAddresses(byte[] buffer)
        {
            if (buffer == null || buffer.Length < sizeof(DAP_mac_addresses_st)) return default(DAP_mac_addresses_st);
            fixed (byte* p = buffer) { return *(DAP_mac_addresses_st*)p; }
        }
    }
}
