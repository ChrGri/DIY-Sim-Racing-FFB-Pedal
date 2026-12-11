﻿﻿﻿using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace DiyFfbPedal
{
    public partial class DIYFFBPedalControlUI : System.Windows.Controls.UserControl
    {
        private readonly byte[] _rxBuffer = new byte[4096];
        private int _rxIndex = 0;
        private int _expectedTotalLen = 0;
        private bool _isReceiving = false;
        private byte PKT_TYPE_START = 0x01;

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

        private void EnsureCurveRedrawTimer()
        {
            if (_curveRedrawTimer != null) return;
            // Must be bound to the UI dispatcher: this is called from the HID ReadLoop thread, and a
            // DispatcherTimer created without one attaches to that thread's dispatcher, which never runs.
            _curveRedrawTimer = new DispatcherTimer(System.Windows.Threading.DispatcherPriority.Render, Dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(1000.0 / 60.0)
            };
            _curveRedrawTimer.Tick += CurveRedrawTimer_Tick;
            _curveRedrawTimer.Start();
        }

        private static readonly int WifiChannelStructSize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(DAP_wifi_channel_st));
        private static readonly int ServoConfigStructSize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(DAP_servo_config_st));
        private byte _lastFanatecBridgeAction = 0xFF;
        private StreamWriter _traceWriter;
        private string _traceWriterPath;
        private int _traceRowsSinceFlush;

        private void CurveRedrawTimer_Tick(object sender, EventArgs e)
        {
            if (_pendingRudderDeflection)
            {
                _pendingRudderDeflection = false;
                if (Tab_Rudder != null && Tab_Rudder.IsSelected)
                {
                    CurveRudderForce_Tab?.UpdateLiveDeflection(_rudderDeflectionRatio, _rudderDeflectionLeftRatio);
                }
            }
            if (_pendingRudderJoystick)
            {
                _pendingRudderJoystick = false;
                if (Tab_Rudder != null && Tab_Rudder.IsSelected)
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
            if (buffer == null || count < 4) return;
            //PrintHidData(buffer);
            byte type = buffer[1];
            int totalLen = buffer[2];
            int chunkLen = buffer[3];
            if (type == PKT_TYPE_START)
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

            if (_isReceiving)
            {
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
                    ProcessFullDataFromESP(_rxBuffer, _expectedTotalLen);
                }
            }

        }

        void ProcessFullDataFromESP(byte[] data, int length)
        {
            if (length <= 0) return;
            bool pedalStateHasAlreadyBeenUpdated_b = false;

            unsafe
            {
                //state basic update
                if (length == sizeof(DAP_state_basic_st))
                {
                    // parse byte array as config struct directly on ReadLoop thread
                    DAP_state_basic_st pedalState_read_st = getStateFromBytes(data);

                    // check whether receive struct is plausible
                    DAP_state_basic_st* v_state = &pedalState_read_st;
                    byte* p_state = (byte*)v_state;
                    UInt16 pedalSelected = pedalState_read_st.payloadHeader_.PedalTag;

                    // Ignore wireless data if wireless communication is disabled for this pedal
                    if (pedalSelected < 3 && !Plugin.Settings.Pedal_ESPNow_Sync_flag[pedalSelected])
                    {
                        Plugin._calculations.pedalWirelessStatus[pedalSelected] = WirelessConnectStateEnum.PEDAL_DISCONNECT;
                        Plugin._calculations.rssi[pedalSelected] = 0;
                        if (Plugin.Settings.vjoy_output_flag == 1 && Plugin._calculations._joystick != null)
                        {
                            switch (pedalSelected)
                            {
                                case 0:
                                    Plugin._calculations._joystick.SetAxis(0, Plugin.Settings.vjoy_order, HID_USAGES.HID_USAGE_RX);
                                    break;
                                case 1:
                                    Plugin._calculations._joystick.SetAxis(0, Plugin.Settings.vjoy_order, HID_USAGES.HID_USAGE_RY);
                                    break;
                                case 2:
                                    Plugin._calculations._joystick.SetAxis(0, Plugin.Settings.vjoy_order, HID_USAGES.HID_USAGE_RZ);
                                    break;
                            }
                        }
                        return;
                    }

                    // payload type check
                    bool check_payload_state_b = pedalState_read_st.payloadHeader_.payloadType == Constants.pedalStateBasicPayload_type;
                    Pedal_version[pedalSelected] = pedalState_read_st.payloadHeader_.version;
                    // CRC check
                    bool check_crc_state_b = Plugin.checksumCalc(p_state, sizeof(payloadHeader) + sizeof(payloadPedalState_Basic)) == pedalState_read_st.payloadFooter_.checkSum;

                    if (check_payload_state_b && check_crc_state_b)
                    {
                        if (pedalSelected < 3)
                        {
                            System.Threading.Interlocked.Increment(ref Plugin._calculations.PedalHidRxCount[pedalSelected]);
                        }
                        // write vJoy data immediately on ReadLoop thread (no UI dispatcher latency)
                        Pedal_position_reading[pedalSelected] = pedalState_read_st.payloadPedalBasicState_.joystickOutput_u16;
                        if (Plugin._calculations.pedalWirelessStatus[pedalSelected] == WirelessConnectStateEnum.PEDAL_BRIDGE_ENTRY_CONNECT
                            || Plugin._calculations.pedalWirelessStatus[pedalSelected] == WirelessConnectStateEnum.PEDAL_DISCONNECT)
                        {
                            Plugin._calculations.pedalWirelessStatus[pedalSelected] = WirelessConnectStateEnum.PEDAL_GET_BASIC_PACKETS_OVER_ESPNOW;
                            Reading_config_auto_wireless((uint)pedalSelected);
                        }
                        Plugin._calculations.pedalWirelessConnetionlastTime[pedalSelected] = DateTime.Now;

                        if (Plugin.Settings.vjoy_output_flag == 1 && Plugin._calculations._joystick != null)
                        {
                            int axisVal = pedalState_read_st.payloadPedalBasicState_.joystickOutput_u16 / 2;
                            switch (pedalSelected)
                            {
                                case 0:
                                    Plugin._calculations._joystick.SetAxis(axisVal, Plugin.Settings.vjoy_order, HID_USAGES.HID_USAGE_RX);
                                    break;
                                case 1:
                                    Plugin._calculations._joystick.SetAxis(axisVal, Plugin.Settings.vjoy_order, HID_USAGES.HID_USAGE_RY);
                                    break;
                                case 2:
                                    Plugin._calculations._joystick.SetAxis(axisVal, Plugin.Settings.vjoy_order, HID_USAGES.HID_USAGE_RZ);
                                    break;
                            }
                        }

                        //check servo status change
                        byte prevServoStatus = Plugin._calculations.ServoStatus[pedalSelected];
                        byte newServoStatus = pedalState_read_st.payloadPedalBasicState_.servoStatus;
                        if (prevServoStatus == (byte)enumServoStatus.On && newServoStatus == (byte)enumServoStatus.Idle)
                        {
                            string tmp = "Pedal:" + pedalSelected + " Servo idle reach timeout, power cutoff, please restart pedal to wake it up";
                            Dispatcher.InvokeAsync(() => ToastNotification("Wireless Connection", tmp));
                        }
                        // Force stop action
                        if (prevServoStatus == (byte)enumServoStatus.On && newServoStatus == (byte)enumServoStatus.ForceStop)
                        {
                            string tmp = "Pedal:" + pedalSelected + " force Stopped";
                            Dispatcher.InvokeAsync(() => ToastNotification("Wireless Connection", tmp));
                        }

                        //fill servo status
                        Plugin._calculations.ServoStatus[pedalSelected] = newServoStatus;
                        Plugin._calculations.UpdateServoErrorState((int)pedalSelected, pedalState_read_st.payloadPedalBasicState_.error_code_u8, pedalState_read_st.payloadPedalBasicState_.servoAlarmCode_u16);

                        // GUI update only when an error is reported
                        if (pedalState_read_st.payloadPedalBasicState_.error_code_u8 != 0)
                        {
                            Plugin.PedalErrorCode = pedalState_read_st.payloadPedalBasicState_.error_code_u8;
                            Plugin.PedalErrorIndex = pedalState_read_st.payloadHeader_.PedalTag;
                            string errorcodetext = "";
                            switch (Plugin.PedalErrorCode)
                            {
                                case 12:
                                    errorcodetext = "Servo Lost connection";
                                    break;
                                case 13:
                                    errorcodetext = "Servo alarm " + UIFunction.ServoLedIndicator.FormatAlarmCode(pedalState_read_st.payloadPedalBasicState_.servoAlarmCode_u16) + " " + UIFunction.ServoLedIndicator.DecodeAlarm(pedalState_read_st.payloadPedalBasicState_.servoAlarmCode_u16);
                                    break;
                                case 101:
                                    errorcodetext = "Config payload type error";
                                    break;
                                case 102:
                                    errorcodetext = "Config version error";
                                    break;
                                case 103:
                                    errorcodetext = "Config CRC error";
                                    break;
                                case 111:
                                    errorcodetext = "Action payload type error";
                                    break;
                                case 122:
                                    errorcodetext = "Action version error";
                                    break;
                                case 123:
                                    errorcodetext = "Action CRC error";
                                    break;
                            }
                            string temp_str = "Pedal:" + pedalState_read_st.payloadHeader_.PedalTag + " E:" + pedalState_read_st.payloadPedalBasicState_.error_code_u8 + "-" + errorcodetext;
                            SimHub.Logging.Current.Info("DIYFFBPedal " + temp_str);
                            Dispatcher.InvokeAsync(() => TextBox_serialMonitor_bridge.Text = temp_str);
                        }

                        //update Pedal status
                        const double valueMax_u16 = 65535.0;
                        Plugin.PedalStatusInstance.PedalForceInPercent[pedalSelected] = (double)pedalState_read_st.payloadPedalBasicState_.pedalForce_u16 / valueMax_u16 * 100.0d;
                        Plugin.PedalStatusInstance.PedalTravelInPercent[pedalSelected] = (double)pedalState_read_st.payloadPedalBasicState_.pedalPosition_u16 / valueMax_u16 * 100.0d;
                        Plugin.PedalStatusInstance.PedalMaxForce[pedalSelected] = (int)dap_config_st[pedalSelected].payloadPedalConfig_.maxForce;
                        Plugin.PedalStatusInstance.PedalMinForce[pedalSelected] = (int)dap_config_st[pedalSelected].payloadPedalConfig_.preloadForce;
                        Plugin.PedalStatusInstance.UpdatePedalStatus();
                        Plugin.PedalStatusInstance.UpdatePedalAngles(pedalSelected, dap_config_st[pedalSelected], pedalState_read_st.payloadPedalBasicState_.pedalPosition_u16);
                        Plugin.rawPedalPos[pedalSelected] = pedalState_read_st.payloadPedalBasicState_.pedalPosition_u16;

                        bool isRudderActive = Plugin != null && (Plugin.Rudder_status || Plugin._calculations.Rudder_status);
                        if (isRudderActive)
                        {
                            uint leftIdx = (Plugin.Rudder_Pedal_idx != null && Plugin.Rudder_Pedal_idx.Length > 0) ? (uint)Plugin.Rudder_Pedal_idx[0] : 1;
                            uint rightIdx = (Plugin.Rudder_Pedal_idx != null && Plugin.Rudder_Pedal_idx.Length > 1) ? (uint)Plugin.Rudder_Pedal_idx[1] : 2;
                            double leftNorm = (double)Plugin.rawPedalPos[leftIdx] / 65535.0;
                            double rightNorm = (double)Plugin.rawPedalPos[rightIdx] / 65535.0;
                            double leftRel = Math.Max(0.0, Math.Min(1.0, leftNorm));
                            double rightRel = Math.Max(0.0, Math.Min(1.0, rightNorm));

                            if (CurveRudderForce_Tab != null)
                            {
                                if (Plugin.Settings.rudderMode == 3 || (Plugin.Settings.rudderMode == 2 && (Plugin.Rudder_brake_status || (leftRel > 0.52 && rightRel > 0.52))))
                                {
                                    float rightRatio = (float)rightRel;
                                    float leftRatio = (float)(1.0 - leftRel);
                                    QueueRudderDeflection(rightRatio, leftRatio);
                                }
                                else
                                {
                                    float rudderRatio = (float)Math.Max(0.0, Math.Min(1.0, 0.5 + 0.5 * (rightRel - leftRel)));
                                    QueueRudderDeflection(rudderRatio, -1f);
                                }
                            }

                            if (RudderJoystick_Tab != null)
                            {
                                bool isToeBrakeMode = (Plugin.Settings.rudderMode == 3 || (Plugin.Settings.rudderMode == 2 && (Plugin.Rudder_brake_status || (leftRel > 0.52 && rightRel > 0.52))));
                                if (isToeBrakeMode)
                                {
                                    double toeRatio = Math.Max(0.0, Math.Min(1.0, (Math.Max(leftRel, rightRel) - 0.5) * 2.0));
                                    QueueRudderJoystick(0.5, toeRatio);
                                }
                                else
                                {
                                    double rudderRatio = Math.Max(0.0, Math.Min(1.0, 0.5 + 0.5 * (rightRel - leftRel)));
                                    QueueRudderJoystick(rudderRatio, 0.0);
                                }
                            }

                            if (Plugin.Rudder_status && (pedalSelected == leftIdx || pedalSelected == rightIdx))
                            {
                                byte syncDelay = pedalState_read_st.payloadPedalBasicState_.rudderSyncDelay_ms;
                                if (syncDelay > 0)
                                {
                                    Dispatcher.InvokeAsync(() => UpdateRudderLatency(syncDelay));
                                }
                            }
                        }
                        else
                        {
                            if (RudderJoystick_Tab != null)
                            {
                                QueueRudderJoystick(0.5, 0.0);
                            }
                            if (CurveRudderForce_Tab != null)
                            {
                                QueueRudderDeflection(0.5f, -1f);
                            }
                        }

                        if ((pedalStateHasAlreadyBeenUpdated_b == false) && (indexOfSelectedPedal_u == pedalSelected))
                        {
                            const double control_rect_value_max = 65535.0;
                            pedalStateHasAlreadyBeenUpdated_b = true;
                            QueuePedalForceTravel(pedalState_read_st.payloadPedalBasicState_.pedalPosition_u16, pedalState_read_st.payloadPedalBasicState_.pedalForce_u16);
                            QueuePedalKinematics(pedalState_read_st.payloadPedalBasicState_.pedalPosition_u16);

                            int round_x = (int)(100 * pedalState_read_st.payloadPedalBasicState_.pedalPosition_u16 / control_rect_value_max) - 1;
                            int x_showed = round_x + 1;
                            if (!Plugin.Settings.advanced_b)
                            {
                                round_x = Math.Max(0, Math.Min(round_x, 99));
                            }
                            current_pedal_travel_state = x_showed;
                            Plugin.pedal_state_in_ratio = (byte)current_pedal_travel_state;

                            if (dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.travelAsJoystickOutput_u8 == 1)
                            {
                                QueuePedalJoystick(pedalState_read_st.payloadPedalBasicState_.pedalPosition_u16);
                            }
                            else
                            {
                                QueuePedalJoystick(pedalState_read_st.payloadPedalBasicState_.pedalForce_u16);
                            }
                        }
                        for (int i = 0; i < 3; i++)
                        {
                            Plugin._calculations.PedalFirmwareVersion[pedalSelected, i] = pedalState_read_st.payloadPedalBasicState_.pedalFirmwareVersion_u8[i];
                        }
                    }
                    return;
                }
                else if (length == sizeof(DAP_state_extended_st))
                {
                    // parse byte array as config struct directly on ReadLoop thread
                    DAP_state_extended_st pedalState_ext_read_st = getStateExtFromBytes(data);

                    // check whether receive struct is plausible
                    DAP_state_extended_st* v_state = &pedalState_ext_read_st;
                    byte* p_state = (byte*)v_state;
                    UInt16 pedalSelected = pedalState_ext_read_st.payloadHeader_.PedalTag;

                    // Ignore wireless data if wireless communication is disabled for this pedal
                    if (pedalSelected < 3 && !Plugin.Settings.Pedal_ESPNow_Sync_flag[pedalSelected])
                    {
                        return;
                    }

                    // payload type check
                    bool check_payload_state_b = pedalState_ext_read_st.payloadHeader_.payloadType == Constants.pedalStateExtendedPayload_type;

                    // CRC check
                    bool check_crc_state_b = Plugin.checksumCalc(p_state, sizeof(payloadHeader) + sizeof(payloadPedalState_Extended)) == pedalState_ext_read_st.payloadFooter_.checkSum;

                    if (check_payload_state_b && check_crc_state_b)
                    {
                        if (pedalSelected >= 0 && pedalSelected < 3 && Plugin != null && Plugin._calculations != null)
                        {
                            System.Threading.Interlocked.Increment(ref Plugin._calculations.PedalHidRxCount[pedalSelected]);
                            Plugin._calculations.pedalState_extended[pedalSelected] = pedalState_ext_read_st;
                            Plugin._calculations.pedalState_extended_counter[pedalSelected]++;
                            Plugin._calculations.OnExtendedStateReceived?.Invoke((int)pedalSelected, pedalState_ext_read_st);
                        }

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

                            var state = pedalState_ext_read_st.payloadPedalExtendedState_;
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
                    return;
                }
                // DAP_bridge_state_st and DAP_mac_addresses_st are both 48 bytes; disambiguate via payloadType (byte 2).
                else if (length == sizeof(DAP_bridge_state_st) && data[2] == (byte)Constants.bridgeStatePayloadType)
                {
                    // parse byte array as config struct directly on ReadLoop thread
                    DAP_bridge_state_st bridge_state = getStateBridgeFromBytes(data);
                    DAP_bridge_state_st* v_state = &bridge_state;
                    byte* p_state = (byte*)v_state;

                    // payload type check
                    bool check_payload_state_b = bridge_state.payLoadHeader_.payloadType == Constants.bridgeStatePayloadType;

                    if (bridge_state.payLoadHeader_.version != Constants.pedalConfigPayload_version && check_payload_state_b)
                    {
                        if (!Version_warning_first_show_b_bridge)
                        {
                            Version_warning_first_show_b_bridge = true;
                            byte bridgeVersion = bridge_state.payLoadHeader_.version;
                            Dispatcher.InvokeAsync(() =>
                            {
                                if (bridgeVersion > Constants.pedalConfigPayload_version)
                                {
                                    string MSG_tmp = "Bridge Dap version: " + bridgeVersion + ", Plugin DAP version: " + Constants.pedalConfigPayload_version + ". Please update Simhub Plugin.";
                                    System.Windows.MessageBox.Show(MSG_tmp, "Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                                }
                                else
                                {
                                    string MSG_tmp = "Bridge Dap version: " + bridgeVersion + ", Plugin DAP version: " + Constants.pedalConfigPayload_version + ". Please update Bridge Firmware.";
                                    System.Windows.MessageBox.Show(MSG_tmp, "Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                                }
                            });
                        }
                    }

                    // CRC check
                    bool check_crc_state_b = Plugin.checksumCalc(p_state, sizeof(payloadHeader) + sizeof(payloadBridgeState)) == bridge_state.payloadFooter_.checkSum;

                    if (check_payload_state_b && check_crc_state_b)
                    {
                        byte bridgeAction = bridge_state.payloadBridgeState_.Bridge_action;
                        if ((bridgeAction & 0xC0) != (_lastFanatecBridgeAction & 0xC0))
                        {
                            _lastFanatecBridgeAction = bridgeAction;
                            Dispatcher.InvokeAsync(() => UpdateFanatecVibrationStatus(bridgeAction));
                        }

                        if (Plugin._calculations.bridgeConnectionStatus == BridgeConnectStateEnum.BRIDGE_ENTRY_CONNECT)
                        {
                            Plugin._calculations.bridgeConnectionStatus = BridgeConnectStateEnum.BRIDGE_IS_READY;
                        }
                        Plugin._calculations.bridgeConnetionlastTime = DateTime.Now;

                        if (bridge_state.payloadBridgeState_.unassignedPedalCount > 0 && Plugin._calculations.unassignedPedalCount != bridge_state.payloadBridgeState_.unassignedPedalCount)
                        {
                            int count = bridge_state.payloadBridgeState_.unassignedPedalCount;
                            string tmp = count == 1 ? "1 unassigned pedal detected." : $"{count} unassigned pedals detected.";
                            Dispatcher.InvokeAsync(() => ToastNotification("New Pedal Detected", tmp, "Wireless Settings", () =>
                            {
                                NavigateToSystemWirelessTab();
                            }));
                        }
                        Plugin._calculations.unassignedPedalCount = bridge_state.payloadBridgeState_.unassignedPedalCount;

                        for (int pedalIDX = 0; pedalIDX < 3; pedalIDX++)
                        {
                            if (Plugin.Settings.Pedal_ESPNow_Sync_flag[pedalIDX])
                            {
                                Plugin._calculations.rssi[pedalIDX] = bridge_state.payloadBridgeState_.Pedal_RSSI_realtime[pedalIDX];
                            }
                            else
                            {
                                Plugin._calculations.rssi[pedalIDX] = 0;
                                Plugin._calculations.pedalWirelessStatus[pedalIDX] = WirelessConnectStateEnum.PEDAL_DISCONNECT;
                            }
                            int macInitialAddress = pedalIDX * 6;
                            for (int macIndex = 0; macIndex < 6; macIndex++)
                            {
                                Plugin._calculations.unassignedPedalMacaddress[pedalIDX][macIndex] = bridge_state.payloadBridgeState_.macAddressDetection[macInitialAddress + macIndex];
                            }
                        }

                        bool wireless_connection_update = false;
                        if (dap_bridge_state_st.payloadBridgeState_.Pedal_availability_0 != bridge_state.payloadBridgeState_.Pedal_availability_0)
                        {
                            if (Plugin.Settings.Pedal_ESPNow_Sync_flag[0])
                            {
                                wireless_connection_update = true;
                                if (dap_bridge_state_st.payloadBridgeState_.Pedal_availability_0 == 0)
                                {
                                    Pedal_wireless_connection_update_b[0] = true;
                                }
                            }
                            dap_bridge_state_st.payloadBridgeState_.Pedal_availability_0 = bridge_state.payloadBridgeState_.Pedal_availability_0;
                        }

                        if (dap_bridge_state_st.payloadBridgeState_.Pedal_availability_1 != bridge_state.payloadBridgeState_.Pedal_availability_1)
                        {
                            if (Plugin.Settings.Pedal_ESPNow_Sync_flag[1])
                            {
                                wireless_connection_update = true;
                                if (dap_bridge_state_st.payloadBridgeState_.Pedal_availability_1 == 0)
                                {
                                    Pedal_wireless_connection_update_b[1] = true;
                                }
                            }
                            dap_bridge_state_st.payloadBridgeState_.Pedal_availability_1 = bridge_state.payloadBridgeState_.Pedal_availability_1;
                        }

                        if (dap_bridge_state_st.payloadBridgeState_.Pedal_availability_2 != bridge_state.payloadBridgeState_.Pedal_availability_2)
                        {
                            if (Plugin.Settings.Pedal_ESPNow_Sync_flag[2])
                            {
                                wireless_connection_update = true;
                                if (dap_bridge_state_st.payloadBridgeState_.Pedal_availability_2 == 0)
                                {
                                    Pedal_wireless_connection_update_b[2] = true;
                                }
                            }
                            dap_bridge_state_st.payloadBridgeState_.Pedal_availability_2 = bridge_state.payloadBridgeState_.Pedal_availability_2;
                        }

                        int PedalAvailabilityCheck = dap_bridge_state_st.payloadBridgeState_.Pedal_availability_0 + dap_bridge_state_st.payloadBridgeState_.Pedal_availability_1 + dap_bridge_state_st.payloadBridgeState_.Pedal_availability_2;
                        if (PedalAvailabilityCheck == 3)
                        {
                            Pedal_connect_status = (byte)PedalAvailability.ThreePedalConnect;
                        }
                        else if (PedalAvailabilityCheck == 2)
                        {
                            if (dap_bridge_state_st.payloadBridgeState_.Pedal_availability_0 == 1 && dap_bridge_state_st.payloadBridgeState_.Pedal_availability_1 == 1)
                            {
                                Pedal_connect_status = (byte)PedalAvailability.TwoPedalConnectClutchBrake;
                            }
                            if (dap_bridge_state_st.payloadBridgeState_.Pedal_availability_0 == 1 && dap_bridge_state_st.payloadBridgeState_.Pedal_availability_2 == 1)
                            {
                                Pedal_connect_status = (byte)PedalAvailability.TwoPedalConnectClutchThrottle;
                            }
                            if (dap_bridge_state_st.payloadBridgeState_.Pedal_availability_1 == 1 && dap_bridge_state_st.payloadBridgeState_.Pedal_availability_2 == 1)
                            {
                                Pedal_connect_status = (byte)PedalAvailability.TwoPedalConnectBrakeThrottle;
                            }
                        }
                        else if (PedalAvailabilityCheck == 1)
                        {
                            if (dap_bridge_state_st.payloadBridgeState_.Pedal_availability_0 == 1)
                            {
                                Pedal_connect_status = (byte)PedalAvailability.SinglePedalClutch;
                            }
                            if (dap_bridge_state_st.payloadBridgeState_.Pedal_availability_1 == 1)
                            {
                                Pedal_connect_status = (byte)PedalAvailability.SinglePedalBrake;
                            }
                            if (dap_bridge_state_st.payloadBridgeState_.Pedal_availability_2 == 1)
                            {
                                Pedal_connect_status = (byte)PedalAvailability.SinglePedalThrottle;
                            }
                        }

                        if (wireless_connection_update)
                        {
                            Dispatcher.InvokeAsync(() => updateTheGuiFromConfig());
                        }

                        for (int i = 0; i < 3; i++)
                        {
                            dap_bridge_state_st.payloadBridgeState_.Bridge_firmware_version_u8[i] = bridge_state.payloadBridgeState_.Bridge_firmware_version_u8[i];
                            Plugin._calculations.BridgeFirmwareVersion[i] = bridge_state.payloadBridgeState_.Bridge_firmware_version_u8[i];
                        }
                    }
                    return;
                }
            }

            // Low-frequency UI/control packets: copy out of _rxBuffer and dispatch to UI thread.
            byte[] uiPacket = new byte[length];
            Buffer.BlockCopy(data, 0, uiPacket, 0, length);
            Dispatcher.InvokeAsync(() =>
            {
                unsafe
                {
                    if (length == sizeof(DAP_config_st))
                    {
                        DAP_config_st pedalConfig_read_st = getConfigFromBytes(uiPacket);
                        DAP_config_st* v_config = &pedalConfig_read_st;
                        byte* p_config = (byte*)v_config;
                        UInt16 pedalSelected = pedalConfig_read_st.payloadHeader_.PedalTag;

                        if (pedalSelected < 3 && !Plugin.Settings.Pedal_ESPNow_Sync_flag[pedalSelected])
                        {
                            return;
                        }

                        bool check_payload_config_b = pedalConfig_read_st.payloadHeader_.payloadType == Constants.pedalConfigPayload_type;
                        bool check_crc_config_b = Plugin.checksumCalc(p_config, sizeof(payloadHeader) + sizeof(payloadPedalConfig)) == pedalConfig_read_st.payloadFooter_.checkSum;

                        if (check_payload_config_b && check_crc_config_b)
                        {
                            if (Plugin._calculations.pedalWirelessStatus[pedalSelected] == WirelessConnectStateEnum.PEDAL_GET_BASIC_PACKETS_OVER_ESPNOW)
                            {
                                Plugin._calculations.pedalWirelessStatus[pedalSelected] = WirelessConnectStateEnum.PEDAL_WIRELESS_IS_READY;
                            }
                            waiting_for_pedal_config[pedalSelected] = false;
                            dap_config_st[pedalSelected] = pedalConfig_read_st;
                            Plugin.HardwareGuard?.CaptureFromPedal(pedalSelected, pedalConfig_read_st);
                            Plugin.ConfigLiveService?.LockPreviewFromReadback(pedalSelected);

                            updateTheGuiFromConfig();
                            string timestamp = DateTime.Now.ToString("HH:mm:ss");
                            TextBox_serialMonitor_bridge.Text += "[" + timestamp + "] Pedal:" + pedalSelected + " Payload config payload check: " + check_payload_config_b + "\n";
                            TextBox_serialMonitor_bridge.Text += "[" + timestamp + "] Pedal:" + pedalSelected + " Payload config crc check: " + check_crc_config_b + "\n";
                            if (pedalConfig_read_st.payloadPedalConfig_.configHash_u32 == (uint)175245064)
                            {
                                Plugin.Settings.DefaultConfig[pedalSelected] = "";
                                Plugin._calculations.ConfigEditing[pedalSelected] = "";
                                ToastNotification($"No Startup Config found in Pedal{PedalConstStrings.PedalID[pedalSelected]}", $"{PedalConstStrings.PedalID[pedalSelected]}: Please Set a Config as Startup");
                            }
                            else
                            {
                                Plugin._calculations.ConfigEditing[pedalSelected] = Plugin.ConfigService.ConfigHashMap.GetFileName(pedalConfig_read_st.payloadPedalConfig_.configHash_u32);
                            }

                            Plugin._calculations.IsModifiedConfigNotSave[Plugin.Settings.table_selected] = false;
                            Plugin.ConfigLiveService?.BeginApplyConfig();
                            Plugin.ConfigService.UpdateConfigLabelDefaultAndEditing();
                        }
                        else
                        {
                            string timestamp = DateTime.Now.ToString("HH:mm:ss");
                            TextBox_serialMonitor_bridge.Text += "[" + timestamp + "] Pedal:" + pedalSelected + " Payload config payload check: " + check_payload_config_b + "\n";
                            TextBox_serialMonitor_bridge.Text += "[" + timestamp + "] Pedal:" + pedalSelected + " Payload expected:" + Constants.pedalConfigPayload_type + " Payload get:" + pedalConfig_read_st.payloadHeader_.payloadType + "\n";
                            TextBox_serialMonitor_bridge.Text += "[" + timestamp + "] Pedal:" + pedalSelected + " Payload config crc check: " + check_crc_config_b + "\n";
                            TextBox_serialMonitor_bridge.Text += "[" + timestamp + "] Pedal:" + pedalSelected + " CRC expected" + Plugin.checksumCalc(p_config, sizeof(payloadHeader) + sizeof(payloadPedalConfig)) + " CRC Get:" + pedalConfig_read_st.payloadFooter_.checkSum + "\n";
                        }
                    }
                    else if (length == sizeof(DAP_mac_addresses_st) && uiPacket[2] == (byte)Constants.macAddressesPayload_type)
                    {
                        DAP_mac_addresses_st macs = getMacAddressesFromBytes(uiPacket);
                        DAP_mac_addresses_st* pMacs = &macs;
                        byte* pBytes = (byte*)pMacs;
                        if (macs.payloadHeader_.payloadType == Constants.macAddressesPayload_type &&
                            Plugin.checksumCalc(pBytes, sizeof(payloadHeader) + sizeof(payloadMacAddresses)) == macs.payloadFooter_.checkSum)
                        {
                            string ownMac = macs.payloadMacAddresses_.GetOwnMacAddressString();
                            byte ownNode = macs.payloadMacAddresses_.ownNodeType_u8;
                            if (ownNode < 4 && !string.IsNullOrWhiteSpace(ownMac))
                            {
                                if (Plugin.Settings.AssignedPedalMac == null || Plugin.Settings.AssignedPedalMac.Length < 4)
                                {
                                    Array.Resize(ref Plugin.Settings.AssignedPedalMac, 4);
                                }
                                Plugin.Settings.AssignedPedalMac[ownNode] = ownMac;
                            }

                            for (int i = 0; i < 4; i++)
                            {
                                string m = macs.payloadMacAddresses_.GetMacAddressString(i);
                                if (!string.IsNullOrWhiteSpace(m) && m != "00:00:00:00:00:00" && m != "--")
                                {
                                    if (Plugin.Settings.AssignedPedalMac == null || Plugin.Settings.AssignedPedalMac.Length < 4)
                                    {
                                        Array.Resize(ref Plugin.Settings.AssignedPedalMac, 4);
                                    }
                                    Plugin.Settings.AssignedPedalMac[i] = m;
                                }
                            }

                            if (macs.payloadMacAddresses_.wifiChannel_u8 >= 1 && macs.payloadMacAddresses_.wifiChannel_u8 <= 14)
                            {
                                Plugin.Settings.ActiveWifiChannel = macs.payloadMacAddresses_.wifiChannel_u8;
                                if (SystemWireless_Tab != null)
                                {
                                    SystemWireless_Tab.SetSelectedWifiChannel(macs.payloadMacAddresses_.wifiChannel_u8);
                                }
                            }

                            if (SystemWireless_Tab != null)
                            {
                                SystemWireless_Tab.UpdateLiveStatus();
                            }
                        }
                    }
                    else if (length == sizeof(Dap_hidmessage_st))
                    {
                        Dap_hidmessage_st pedalMessage_read_st = getHidMessageFromBytes(uiPacket);
                        bool structChecker = pedalMessage_read_st.payloadType == Constants.pedalHidMessage_type
                            && pedalMessage_read_st.magicKey1 == Constants.ESPNOW_LOG_MAGIC_KEY
                            && pedalMessage_read_st.magicKey2 == Constants.ESPNOW_LOG_MAGIC_KEY_2;
                        if (structChecker)
                        {
                            int safeLen = Math.Min((int)pedalMessage_read_st.length, 235);
                            if (safeLen > 0)
                            {
                                string textContent_orig = System.Text.Encoding.UTF8.GetString(pedalMessage_read_st.text, safeLen);
                                string timestamp = DateTime.Now.ToString("HH:mm:ss");
                                string textContent = $"[{timestamp}] {textContent_orig}";
                                TextBox_serialMonitor_bridge.Text += textContent + "\n";
                                if (_serial_monitor_window != null && _serial_monitor_window.IsLoaded)
                                {
                                    try
                                    {
                                        _serial_monitor_window.TextBox_SerialMonitor.Text += textContent + "\n";
                                    }
                                    catch { }
                                }
                                if (Plugin._calculations != null && Plugin._calculations.WebSerialLogEnabled)
                                {
                                    Plugin._calculations.AppendPedalSerialLog(textContent + "\n", Plugin.Settings != null && Plugin.Settings.Serial_auto_clean);
                                }
                            }
                        }
                    }
                    // DAP_wifi_channel_st and DAP_servo_config_st are both 52 bytes; disambiguate via payloadType (byte 2).
                    else if (length == WifiChannelStructSize && uiPacket[2] == Constants.wifiChannelPayloadType)
                    {
                        System.Runtime.InteropServices.GCHandle handle =
                            System.Runtime.InteropServices.GCHandle.Alloc(uiPacket,
                                System.Runtime.InteropServices.GCHandleType.Pinned);
                        try
                        {
                            DAP_wifi_channel_st wc = (DAP_wifi_channel_st)
                                System.Runtime.InteropServices.Marshal.PtrToStructure(
                                    handle.AddrOfPinnedObject(), typeof(DAP_wifi_channel_st));

                            bool validType = wc.payloadHeader_.payloadType == Constants.wifiChannelPayloadType;
                            ushort calcCrc = Plugin.checksumCalcArray(uiPacket,
                                System.Runtime.InteropServices.Marshal.SizeOf(typeof(payloadHeader)) +
                                System.Runtime.InteropServices.Marshal.SizeOf(typeof(payloadWifiChannel)));
                            bool validCrc = (calcCrc == wc.payloadFooter_.checkSum);

                            if (validType && validCrc)
                            {
                                HandleWifiChannelResponse(wc);
                            }
                        }
                        finally
                        {
                            handle.Free();
                        }
                    }
                    else if (length == ServoConfigStructSize && uiPacket[2] == Constants.servoConfigPayload_type)
                    {
                        System.Runtime.InteropServices.GCHandle handle =
                            System.Runtime.InteropServices.GCHandle.Alloc(uiPacket,
                                System.Runtime.InteropServices.GCHandleType.Pinned);
                        try
                        {
                            DAP_servo_config_st sc = (DAP_servo_config_st)
                                System.Runtime.InteropServices.Marshal.PtrToStructure(
                                    handle.AddrOfPinnedObject(), typeof(DAP_servo_config_st));

                            bool validType = sc.payloadHeader_st.payloadType == Constants.servoConfigPayload_type;
                            ushort calcCrc = Plugin.checksumCalcArray(uiPacket,
                                System.Runtime.InteropServices.Marshal.SizeOf(typeof(payloadHeader)) +
                                System.Runtime.InteropServices.Marshal.SizeOf(typeof(payloadServoConfig)));
                            bool validCrc = (calcCrc == sc.payloadFooter_st.checkSum);

                            if (validType && validCrc)
                            {
                                byte n = sc.payloadServoConfig_st.numValidFields;
                                if (n > 10) n = 10;
                                for (int i = 0; i < n; i++)
                                {
                                    ushort addr = sc.payloadServoConfig_st.registerAddresses[i];
                                    short val = (short)sc.payloadServoConfig_st.registerValues[i];
                                    Servo_Tab?.HandleServoModbusAck(addr, val);
                                    _servoRegisterWindow?.HandleServoModbusAck(addr, val);
                                }
                            }
                        }
                        finally
                        {
                            handle.Free();
                        }
                    }
                }
            });
        }
        public void PrintHidData(byte[] data)
        {
            int length = data.Length;
            string hexString = string.Empty;
            if (length > 0)
            {
                StringBuilder sb = new StringBuilder();
                foreach (byte b in data)
                {
                    sb.Append($"0x{b:X2}-");
                }

                hexString = sb.ToString().Trim();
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
}
