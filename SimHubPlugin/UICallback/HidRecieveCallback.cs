using System;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Threading;

namespace DiyFfbPedal
{
    public partial class DIYFFBPedalControlUI : System.Windows.Controls.UserControl
    {
        // Curve/graph redraw throttling: incoming telemetry packets can arrive far faster than the
        // screen can usefully redraw. These UI-only visual markers (no vJoy/force-feedback output)
        // are coalesced to the latest value and applied on a 60Hz timer instead of on every packet.
        private DispatcherTimer _curveRedrawTimer;
        private bool _pendingRudderDeflection, _pendingRudderJoystick, _pendingPedalForceTravel, _pendingPedalKinematics, _pendingPedalJoystick;
        private float _rudderDeflectionRatio, _rudderDeflectionLeftRatio;
        private double _rudderYaw, _rudderToeBrake;
        private ushort _pedalForceTravelPosition, _pedalForceTravelForce;
        private ushort _pedalKinematicsPosition;
        private ushort _pedalJoystickValue;

        private StreamWriter _traceWriter;
        private string _traceWriterPath;
        private int _traceRowsSinceFlush;
        private BridgeHidPacketService _attachedBridgeHidPackets;

        private void EnsureCurveRedrawTimer()
        {
            if (_curveRedrawTimer != null) return;
            // Must be bound to the UI dispatcher: this can be called before/during telemetry intake.
            _curveRedrawTimer = new DispatcherTimer(DispatcherPriority.Render, Dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(1000.0 / 60.0)
            };
            _curveRedrawTimer.Tick += CurveRedrawTimer_Tick;
            _curveRedrawTimer.Start();
        }

        private void AttachBridgeHidPacketEvents()
        {
            if (Plugin?.BridgeHidPackets == null) return;
            if (ReferenceEquals(_attachedBridgeHidPackets, Plugin.BridgeHidPackets)) return;

            DetachBridgeHidPacketEvents();

            var svc = Plugin.BridgeHidPackets;
            _attachedBridgeHidPackets = svc;
            svc.SelectedPedalIndexProvider = () => indexOfSelectedPedal_u;

            svc.ConfigAutoReadRequested += OnBridgeConfigAutoReadRequested;
            svc.WiredConfigAutoReadRequested += OnWiredConfigAutoReadRequested;
            svc.ToastRequested += OnBridgeToastRequested;
            svc.BridgeErrorReported += OnBridgeErrorReported;
            svc.RudderSyncDelayReported += OnBridgeRudderSyncDelayReported;
            svc.RudderDeflectionUpdated += QueueRudderDeflection;
            svc.RudderJoystickUpdated += QueueRudderJoystick;
            svc.PedalForceTravelUpdated += QueuePedalForceTravel;
            svc.PedalKinematicsUpdated += QueuePedalKinematics;
            svc.PedalJoystickUpdated += QueuePedalJoystick;
            svc.BasicPedalStateReceived += OnBridgeBasicPedalStateReceived;
            svc.ExtendedPedalStateReceived += OnBridgeExtendedPedalStateReceived;
            svc.BridgeVersionMismatchDetected += OnBridgeVersionMismatchDetected;
            svc.FanatecBridgeActionChanged += OnBridgeFanatecActionChanged;
            svc.UnassignedPedalsDetected += OnBridgeUnassignedPedalsDetected;
            svc.BridgeStateReceived += OnBridgeStateReceived;
            svc.BridgeLogReceived += OnBridgeLogReceived;
            svc.BridgePairingMessageReceived += OnBridgePairingMessageReceived;
            svc.PedalConfigReceived += OnBridgePedalConfigReceived;
            svc.PedalConfigErrorReceived += OnBridgePedalConfigErrorReceived;
            svc.MacAddressesReceived += OnBridgeMacAddressesReceived;
            svc.WifiChannelResponseReceived += OnBridgeWifiChannelResponseReceived;
            svc.ServoModbusAckReceived += OnBridgeServoModbusAckReceived;
        }

        private void DetachBridgeHidPacketEvents()
        {
            if (_attachedBridgeHidPackets == null) return;

            var svc = _attachedBridgeHidPackets;
            svc.SelectedPedalIndexProvider = null;

            svc.ConfigAutoReadRequested -= OnBridgeConfigAutoReadRequested;
            svc.WiredConfigAutoReadRequested -= OnWiredConfigAutoReadRequested;
            svc.ToastRequested -= OnBridgeToastRequested;
            svc.BridgeErrorReported -= OnBridgeErrorReported;
            svc.RudderSyncDelayReported -= OnBridgeRudderSyncDelayReported;
            svc.RudderDeflectionUpdated -= QueueRudderDeflection;
            svc.RudderJoystickUpdated -= QueueRudderJoystick;
            svc.PedalForceTravelUpdated -= QueuePedalForceTravel;
            svc.PedalKinematicsUpdated -= QueuePedalKinematics;
            svc.PedalJoystickUpdated -= QueuePedalJoystick;
            svc.BasicPedalStateReceived -= OnBridgeBasicPedalStateReceived;
            svc.ExtendedPedalStateReceived -= OnBridgeExtendedPedalStateReceived;
            svc.BridgeVersionMismatchDetected -= OnBridgeVersionMismatchDetected;
            svc.FanatecBridgeActionChanged -= OnBridgeFanatecActionChanged;
            svc.UnassignedPedalsDetected -= OnBridgeUnassignedPedalsDetected;
            svc.BridgeStateReceived -= OnBridgeStateReceived;
            svc.BridgeLogReceived -= OnBridgeLogReceived;
            svc.BridgePairingMessageReceived -= OnBridgePairingMessageReceived;
            svc.PedalConfigReceived -= OnBridgePedalConfigReceived;
            svc.PedalConfigErrorReceived -= OnBridgePedalConfigErrorReceived;
            svc.MacAddressesReceived -= OnBridgeMacAddressesReceived;
            svc.WifiChannelResponseReceived -= OnBridgeWifiChannelResponseReceived;
            svc.ServoModbusAckReceived -= OnBridgeServoModbusAckReceived;

            _attachedBridgeHidPackets = null;
        }

        private void CurveRedrawTimer_Tick(object sender, EventArgs e)
        {
            if (_pendingRudderDeflection)
            {
                _pendingRudderDeflection = false;
                if (_rudderEditorWindow != null && _rudderEditorWindow.IsVisible)
                {
                    CurveRudderForce_Tab?.UpdateLiveDeflection(_rudderDeflectionRatio, _rudderDeflectionLeftRatio);
                }
            }
            if (_pendingRudderJoystick)
            {
                _pendingRudderJoystick = false;
                if (_rudderEditorWindow != null && _rudderEditorWindow.IsVisible)
                {
                    RudderJoystick_Tab?.UpdateYawState(_rudderYaw);
                    RudderJoystick_Tab?.UpdateToeBrakeState(_rudderToeBrake);
                }
            }
            if (_pendingPedalForceTravel)
            {
                _pendingPedalForceTravel = false;
                PedalForceTravel_Tab?.updatePedalState(_pedalForceTravelPosition, _pedalForceTravelForce);
            }
            if (_pendingPedalKinematics)
            {
                _pendingPedalKinematics = false;
                if (pedalKinematicTab != null && pedalKinematicTab.IsSelected)
                {
                    PedalKinematics_Tab?.updatePedalState(_pedalKinematicsPosition);
                }
            }
            if (_pendingPedalJoystick)
            {
                _pendingPedalJoystick = false;
                PedalJoystick_Tab?.JoystickStateUpdate(_pedalJoystickValue);
            }
        }

        private void QueueRudderDeflection(float ratio, float leftRatio)
        {
            _rudderDeflectionRatio = ratio;
            _rudderDeflectionLeftRatio = leftRatio;
            _pendingRudderDeflection = true;
        }

        private void QueueRudderJoystick(double yaw, double toeBrake)
        {
            _rudderYaw = yaw;
            _rudderToeBrake = toeBrake;
            _pendingRudderJoystick = true;
        }

        private void QueuePedalForceTravel(ushort position, ushort force)
        {
            _pedalForceTravelPosition = position;
            _pedalForceTravelForce = force;
            _pendingPedalForceTravel = true;
        }

        private void QueuePedalKinematics(ushort position)
        {
            _pedalKinematicsPosition = position;
            _pendingPedalKinematics = true;
        }

        private void QueuePedalJoystick(ushort value)
        {
            _pedalJoystickValue = value;
            _pendingPedalJoystick = true;
        }

        public void HidRecieveCallback(byte[] buffer, int count)
        {
            Plugin?.BridgeHidPackets?.OnRawDataReceived(buffer, count);
        }

        private void OnBridgeConfigAutoReadRequested(uint pedalIdx)
        {
            Reading_config_auto_wireless(pedalIdx);
        }

        private void OnWiredConfigAutoReadRequested(uint pedalIdx)
        {
            Reading_config_auto(pedalIdx);
        }

        private void OnBridgeToastRequested(string title, string message)
        {
            Dispatcher.InvokeAsync(() => ToastNotification(title, message));
        }

        private void OnBridgeErrorReported(string errorText)
        {
            Dispatcher.InvokeAsync(() => TextBox_serialMonitor_bridge.Text = errorText);
        }

        private void OnBridgeRudderSyncDelayReported(byte syncPedal, byte syncDelay)
        {
            Dispatcher.InvokeAsync(() => ReportRudderSyncDelay(syncPedal, syncDelay));
        }

        private void OnBridgeBasicPedalStateReceived(ushort pedalSelected, ushort pedalPosition, byte headerVersion, byte rudderSyncDelayMs)
        {
            if (pedalSelected >= 3) return;
            Pedal_version[pedalSelected] = headerVersion;
            Pedal_position_reading[pedalSelected] = Plugin.BridgeHidPackets.PedalPositionReading[pedalSelected];

            if (indexOfSelectedPedal_u == pedalSelected)
            {
                current_pedal_travel_state = (int)(100 * pedalPosition / 65535.0);
            }
        }

        private void OnBridgeExtendedPedalStateReceived(ushort pedalSelected, DAP_state_extended_st pedalStateExt)
        {
            if (Plugin._calculations.dumpPedalToResponseFile[indexOfSelectedPedal_u])
            {
                string filePath = Plugin.logFolderPath + "\\DiyFfbPedalStateLog_" + PedalConstStrings.PedalID[pedalSelected] + "_Wireless" + Plugin._calculations.logDateTime + ".txt";

                if (Plugin._calculations.dumpPedalToResponseFile_clearFile[indexOfSelectedPedal_u])
                {
                    Plugin._calculations.dumpPedalToResponseFile_clearFile[indexOfSelectedPedal_u] = false;
                    if (_traceWriter != null)
                    {
                        _traceWriter.Dispose();
                        _traceWriter = null;
                        _traceWriterPath = null;
                    }
                    File.Delete(filePath);
                }

                if (_traceWriter == null || !string.Equals(_traceWriterPath, filePath, StringComparison.Ordinal))
                {
                    _traceWriter?.Dispose();
                    bool needHeader = !File.Exists(filePath);
                    if (needHeader)
                    {
                        WritePedalConfigForTrace(filePath, pedalSelected);
                    }
                    _traceWriter = new StreamWriter(filePath, true);
                    _traceWriterPath = filePath;
                    _traceRowsSinceFlush = 0;
                    if (needHeader)
                    {
                        _traceWriter.Write(PedalTraceHeader + "\n");
                    }
                }

                var state = pedalStateExt.payloadPedalExtendedState_;
                writeCntr++;
                _traceWriter.WriteLine(FormatPedalTraceRow(writeCntr, state, Pedal_position_reading[pedalSelected], HostTimeUnixMsForTrace()));
                if (++_traceRowsSinceFlush >= 32)
                {
                    _traceWriter.Flush();
                    _traceRowsSinceFlush = 0;
                }
            }
            else if (_traceWriter != null)
            {
                _traceWriter.Dispose();
                _traceWriter = null;
                _traceWriterPath = null;
            }
        }

        private void OnBridgeVersionMismatchDetected(byte bridgeVersion)
        {
            if (Version_warning_first_show_b_bridge) return;
            Version_warning_first_show_b_bridge = true;

            Dispatcher.InvokeAsync(() =>
            {
                if (bridgeVersion > Constants.pedalConfigPayload_version)
                {
                    string msg = "Bridge Dap version: " + bridgeVersion + ", Plugin DAP version: " + Constants.pedalConfigPayload_version + ". Please update Simhub Plugin.";
                    MessageBox.Show(msg, "Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                else
                {
                    string msg = "Bridge Dap version: " + bridgeVersion + ", Plugin DAP version: " + Constants.pedalConfigPayload_version + ". Please update Bridge Firmware.";
                    MessageBox.Show(msg, "Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            });
        }

        private void OnBridgeFanatecActionChanged(byte bridgeAction)
        {
            Dispatcher.InvokeAsync(() => UpdateFanatecVibrationStatus(bridgeAction));
        }

        private void OnBridgeUnassignedPedalsDetected(int count)
        {
            string msg = count == 1 ? "1 unassigned pedal detected." : $"{count} unassigned pedals detected.";
            Dispatcher.InvokeAsync(() => ToastNotification("New Pedal Detected", msg, "Wireless Settings", () =>
            {
                NavigateToSystemWirelessTab();
            }));
        }

        private void OnBridgeStateReceived(DAP_bridge_state_st bridgeState)
        {
            bool wirelessConnectionUpdate = false;

            if (dap_bridge_state_st.payloadBridgeState_.Pedal_availability_0 != bridgeState.payloadBridgeState_.Pedal_availability_0)
            {
                if (Plugin.Settings.Pedal_ESPNow_Sync_flag[0])
                {
                    wirelessConnectionUpdate = true;
                    if (dap_bridge_state_st.payloadBridgeState_.Pedal_availability_0 == 0)
                    {
                        Pedal_wireless_connection_update_b[0] = true;
                    }
                }
                dap_bridge_state_st.payloadBridgeState_.Pedal_availability_0 = bridgeState.payloadBridgeState_.Pedal_availability_0;
            }

            if (dap_bridge_state_st.payloadBridgeState_.Pedal_availability_1 != bridgeState.payloadBridgeState_.Pedal_availability_1)
            {
                if (Plugin.Settings.Pedal_ESPNow_Sync_flag[1])
                {
                    wirelessConnectionUpdate = true;
                    if (dap_bridge_state_st.payloadBridgeState_.Pedal_availability_1 == 0)
                    {
                        Pedal_wireless_connection_update_b[1] = true;
                    }
                }
                dap_bridge_state_st.payloadBridgeState_.Pedal_availability_1 = bridgeState.payloadBridgeState_.Pedal_availability_1;
            }

            if (dap_bridge_state_st.payloadBridgeState_.Pedal_availability_2 != bridgeState.payloadBridgeState_.Pedal_availability_2)
            {
                if (Plugin.Settings.Pedal_ESPNow_Sync_flag[2])
                {
                    wirelessConnectionUpdate = true;
                    if (dap_bridge_state_st.payloadBridgeState_.Pedal_availability_2 == 0)
                    {
                        Pedal_wireless_connection_update_b[2] = true;
                    }
                }
                dap_bridge_state_st.payloadBridgeState_.Pedal_availability_2 = bridgeState.payloadBridgeState_.Pedal_availability_2;
            }

            int p0 = dap_bridge_state_st.payloadBridgeState_.Pedal_availability_0;
            int p1 = dap_bridge_state_st.payloadBridgeState_.Pedal_availability_1;
            int p2 = dap_bridge_state_st.payloadBridgeState_.Pedal_availability_2;
            int count = p0 + p1 + p2;
            if (count == 3)
            {
                Pedal_connect_status = (byte)PedalAvailability.ThreePedalConnect;
            }
            else if (count == 2)
            {
                if (p0 == 1 && p1 == 1) Pedal_connect_status = (byte)PedalAvailability.TwoPedalConnectClutchBrake;
                if (p0 == 1 && p2 == 1) Pedal_connect_status = (byte)PedalAvailability.TwoPedalConnectClutchThrottle;
                if (p1 == 1 && p2 == 1) Pedal_connect_status = (byte)PedalAvailability.TwoPedalConnectBrakeThrottle;
            }
            else if (count == 1)
            {
                if (p0 == 1) Pedal_connect_status = (byte)PedalAvailability.SinglePedalClutch;
                if (p1 == 1) Pedal_connect_status = (byte)PedalAvailability.SinglePedalBrake;
                if (p2 == 1) Pedal_connect_status = (byte)PedalAvailability.SinglePedalThrottle;
            }

            if (wirelessConnectionUpdate)
            {
                Dispatcher.InvokeAsync(() => updateTheGuiFromConfig());
            }

            unsafe
            {
                for (int i = 0; i < 3; i++)
                {
                    dap_bridge_state_st.payloadBridgeState_.Bridge_firmware_version_u8[i] =
                        bridgeState.payloadBridgeState_.Bridge_firmware_version_u8[i];
                }
            }
        }

        private void OnBridgeLogReceived(string textContent, bool mirrorToPedalSerialMonitor)
        {
            QueueBridgeLog(textContent, mirrorToPedalSerialMonitor: mirrorToPedalSerialMonitor);
        }

        private void OnBridgePairingMessageReceived(string rawText)
        {
            NotifyBridgePairingMessage(rawText);
        }

        private void OnBridgePedalConfigReceived(ushort pedalSelected, DAP_config_st config)
        {
            Dispatcher.InvokeAsync(() =>
            {
                waiting_for_pedal_config[pedalSelected] = false;
                dap_config_st[pedalSelected] = config;

                updateTheGuiFromConfig();
                string timestamp = DateTime.Now.ToString("HH:mm:ss");
                TextBox_serialMonitor_bridge.Text += "[" + timestamp + "] Pedal:" + pedalSelected + " Payload config payload check: True\n";
                TextBox_serialMonitor_bridge.Text += "[" + timestamp + "] Pedal:" + pedalSelected + " Payload config crc check: True\n";

                Plugin.ConfigService.UpdateConfigLabelDefaultAndEditing();
            });
        }

        private void OnBridgePedalConfigErrorReceived(ushort pedalSelected, string diagnostics)
        {
            Dispatcher.InvokeAsync(() => TextBox_serialMonitor_bridge.Text += diagnostics);
        }

        private void OnBridgeMacAddressesReceived(DAP_mac_addresses_st macs)
        {
            Dispatcher.InvokeAsync(() =>
            {
                if (macs.payloadMacAddresses_.wifiChannel_u8 >= 1 && macs.payloadMacAddresses_.wifiChannel_u8 <= 14)
                {
                    SystemWireless_Tab?.SetSelectedWifiChannel(macs.payloadMacAddresses_.wifiChannel_u8);
                }
                SystemWireless_Tab?.UpdateLiveStatus();
            });
        }

        private void OnBridgeWifiChannelResponseReceived(DAP_wifi_channel_st wc)
        {
            Dispatcher.InvokeAsync(() => HandleWifiChannelResponse(wc));
        }

        private void OnBridgeServoModbusAckReceived(ushort addr, short val)
        {
            Dispatcher.InvokeAsync(() =>
            {
                Servo_Tab?.HandleServoModbusAck(addr, val);
                _servoRegisterPanel?.HandleServoModbusAck(addr, val);
            });
        }

        public void PrintHidData(byte[] data)
        {
            int length = data.Length;
            if (length <= 0) return;

            StringBuilder sb = new StringBuilder();
            foreach (byte b in data)
            {
                sb.Append($"0x{b:X2}-");
            }

            string hexString = sb.ToString().Trim();
            Dispatcher.InvokeAsync(() =>
            {
                if (TextBox_serialMonitor_bridge.Text.Length > 2000)
                {
                    TextBox_serialMonitor_bridge.Clear();
                }

                TextBox_serialMonitor_bridge.AppendText(hexString + "\n");
                TextBox_serialMonitor_bridge.ScrollToEnd();
            });
        }
    }
}
