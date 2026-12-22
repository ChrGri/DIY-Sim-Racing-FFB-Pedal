using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO.Ports;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;

namespace DiyFfbPedal
{
    public partial class DIYFFBPedalControlUI : System.Windows.Controls.UserControl
    {
        unsafe public void timerCallback_serial_esphost_orig(object sender, EventArgs e)
        {

            //action here 
            Simhub_action_update();




            //int pedalSelected = Int32.Parse((sender as System.Windows.Forms.Timer).Tag.ToString());
            //int pedalSelected = (int)(sender as System.Windows.Forms.Timer).Tag;

            bool pedalStateHasAlreadyBeenUpdated_b = false;
            if (Plugin.Settings.Serial_auto_clean_bridge)
            {
                if (TextBox_serialMonitor_bridge.LineCount > 100)
                {
                    TextBox_serialMonitor_bridge.Clear();
                }
                /*
                if (TextBox_serialMonitor.LineCount > 100)
                {
                    TextBox_serialMonitor.Clear();
                }*/
            }
            try
            {
                // Create a Stopwatch instance
                Stopwatch stopwatch = new Stopwatch();
                // Start the stopwatch
                stopwatch.Start();
                SerialPort sp = Plugin.ESPsync_serialPort;
                // https://stackoverflow.com/questions/9732709/the-calling-thread-cannot-access-this-object-because-a-different-thread-owns-it
                if (sp.IsOpen)
                {
                    int receivedLength = 0;
                    try
                    {
                        receivedLength = sp.BytesToRead;
                    }
                    catch (Exception)
                    {
                        //TextBox_debugOutput.Text = ex.Message;
                        //ConnectToPedal.IsChecked = false;
                        return;
                    }

                    if (receivedLength > 0)
                    {

                        //TextBox_serialMonitor.Text += "Received:" + receivedLength + "\n";
                        //TextBox_serialMonitor.ScrollToEnd();


                        timeCntr[3] += 1;


                        // determine byte sequence which is defined as message end --> crlf
                        byte[] byteToFind = System.Text.Encoding.GetEncoding(28591).GetBytes(STOPCHAR[0].ToCharArray());
                        int stop_char_length = byteToFind.Length;


                        // calculate current buffer length
                        int currentBufferLength = appendedBufferOffset[3] + receivedLength;


                        // check if buffer is large enough otherwise discard in buffer and set offset to 0
                        if ((bufferSize > currentBufferLength) && (appendedBufferOffset[3] >= 0))
                        {
                            try
                            {
                                // Safe non-blocking read: catch timeout and I/O errors immediately to avoid UI hang

                                int bytesActuallyRead = sp.Read(buffer_appended[3], appendedBufferOffset[3], receivedLength);
                                if (bytesActuallyRead <= 0) return;
                                receivedLength = bytesActuallyRead;
                                currentBufferLength = appendedBufferOffset[3] + receivedLength;
                            }
                            catch (TimeoutException)
                            {
                                return;
                            }
                            catch (IOException)
                            {
                                return;
                            }
                        }
                        else
                        {
                            sp.DiscardInBuffer();
                            appendedBufferOffset[3] = 0;
                            return;
                        }
                        // copy to local buffer
                        //byte[] localBuffer = new byte[currentBufferLength];

                        //Buffer.BlockCopy(buffer_appended[pedalSelected], 0, localBuffer, 0, currentBufferLength);


                        // find all occurences of crlf as they indicate message end
                        List<int> indices = FindAllOccurrences(buffer_appended[3], byteToFind, currentBufferLength);
                        // Destination array
                        byte[] destinationArray = new byte[destBufferSize];
                        int srcBufferOffset = 0;
                        // decode every message
                        //foreach (int number in indices)
                        for (int msgId = 0; msgId < indices.Count; msgId++)
                        {
                            // computes the length of bytes to read
                            int destBuffLength = 0; //number - srcBufferOffset;

                            if (msgId == 0)
                            {
                                srcBufferOffset = 0;
                                destBuffLength = indices.ElementAt(msgId);
                            }
                            else
                            {
                                srcBufferOffset = indices.ElementAt(msgId - 1) + stop_char_length;
                                destBuffLength = indices.ElementAt(msgId) - srcBufferOffset;
                            }

                            // check if dest buffer length is within valid length
                            if ((destBuffLength <= 0) | (destBuffLength > destBufferSize))
                            {
                                continue;
                            }
                            // copy bytes to subarray
                            Buffer.BlockCopy(buffer_appended[3], srcBufferOffset, destinationArray, 0, destBuffLength);
                            // check for pedal state struct
                            if (destBuffLength == sizeof(DAP_state_basic_st) && Plugin.BridgeHidPackets != null)
                            {
                                if (Plugin.BridgeHidPackets.ProcessBasicStatePacket(
                                    destinationArray,
                                    PacketTransport.WirelessBridgeSerial,
                                    0xFFFF,
                                    out DAP_state_basic_st pedalState_read_st))
                                {
                                    UInt16 pedalSelected = pedalState_read_st.payloadHeader_.PedalTag;
                                    Pedal_version[pedalSelected] = pedalState_read_st.payloadHeader_.version;
                                    Pedal_position_reading[pedalSelected] = Plugin.BridgeHidPackets.PedalPositionReading[pedalSelected];

                                    if (Plugin._calculations.pedalWirelessStatus[pedalSelected] == WirelessConnectStateEnum.PEDAL_BRIDGE_ENTRY_CONNECT
                                        || Plugin._calculations.pedalWirelessStatus[pedalSelected] == WirelessConnectStateEnum.PEDAL_DISCONNECT)
                                    {
                                        Plugin._calculations.pedalWirelessStatus[pedalSelected] = WirelessConnectStateEnum.PEDAL_GET_BASIC_PACKETS_OVER_ESPNOW;
                                        Reading_config_auto_wireless((uint)pedalSelected);
                                    }
                                    Plugin._calculations.pedalWirelessConnetionlastTime[pedalSelected] = DateTime.Now;

                                    if (pedalState_read_st.payloadPedalBasicState_.error_code_u8 != 0)
                                    {
                                        Plugin.PedalErrorCode = pedalState_read_st.payloadPedalBasicState_.error_code_u8;
                                        Plugin.PedalErrorIndex = (byte)pedalSelected;
                                        string errorText = BridgeHidPacketService.FormatPedalErrorText(
                                            pedalState_read_st.payloadPedalBasicState_.error_code_u8,
                                            pedalState_read_st.payloadPedalBasicState_.servoAlarmCode_u16);
                                        string temp_str = "Pedal:" + pedalSelected + " E:" + pedalState_read_st.payloadPedalBasicState_.error_code_u8 + "-" + errorText;
                                        SimHub.Logging.Current.Info("DIYFFBPedal " + temp_str);
                                        TextBox_serialMonitor_bridge.Text = temp_str;
                                    }

                                    if ((pedalStateHasAlreadyBeenUpdated_b == false) && (indexOfSelectedPedal_u == pedalSelected))
                                    {
                                        pedalStateHasAlreadyBeenUpdated_b = true;
                                        ushort pos = pedalState_read_st.payloadPedalBasicState_.pedalPosition_u16;
                                        ushort force = pedalState_read_st.payloadPedalBasicState_.pedalForce_u16;
                                        PedalForceTravel_Tab.updatePedalState(pos, force);
                                        if (pedalKinematicTab != null && pedalKinematicTab.IsSelected)
                                        {
                                            PedalKinematics_Tab.updatePedalState(pos);
                                        }

                                        current_pedal_travel_state = (int)(100 * pos / 65535.0);
                                        Plugin.pedal_state_in_ratio = (byte)current_pedal_travel_state;
                                        PedalJoystick_Tab.JoystickStateUpdate(
                                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.travelAsJoystickOutput_u8 == 1 ? pos : force);
                                    }

                                    continue;
                                }
                            }
                            // check for pedal extended state struct
                            if (destBuffLength == sizeof(DAP_state_extended_st) && Plugin.BridgeHidPackets != null)
                            {
                                if (Plugin.BridgeHidPackets.ProcessExtendedStatePacket(
                                    destinationArray,
                                    PacketTransport.WirelessBridgeSerial,
                                    0xFFFF,
                                    out DAP_state_extended_st pedalState_ext_read_st))
                                {
                                    UInt16 pedalSelected = pedalState_ext_read_st.payloadHeader_.PedalTag;
                                    if (pedalSelected < 3 && !Plugin.Settings.Pedal_ESPNow_Sync_flag[pedalSelected])
                                    {
                                        return;
                                    }

                                    if (Plugin._calculations.dumpPedalToResponseFile[indexOfSelectedPedal_u])
                                    {
                                        string filePath = Plugin.logFolderPath + "\\DiyFfbPedalStateLog_" + PedalConstStrings.PedalID[pedalSelected] + "_Wireless" + Plugin._calculations.logDateTime + ".txt";

                                        if (Plugin._calculations.dumpPedalToResponseFile_clearFile[indexOfSelectedPedal_u])
                                        {
                                            Plugin._calculations.dumpPedalToResponseFile_clearFile[indexOfSelectedPedal_u] = false;
                                            File.Delete(filePath);
                                        }

                                        if (!File.Exists(filePath))
                                        {
                                            using (StreamWriter writer = new StreamWriter(filePath, true))
                                            {
                                                writer.Write(PedalTraceHeader + "\n");
                                            }
                                        }

                                        using (StreamWriter writer = new StreamWriter(filePath, true))
                                        {
                                            var state = pedalState_ext_read_st.payloadPedalExtendedState_;
                                            writeCntr++;
                                            writer.WriteLine(FormatPedalTraceRow(writeCntr, state, Pedal_position_reading[pedalSelected], HostTimeUnixMsForTrace()));
                                        }
                                    }
                                    continue;
                                }
                            }


                            if (destBuffLength == sizeof(DAP_bridge_state_st) && Plugin.BridgeHidPackets != null)
                            {
                                if (Plugin.BridgeHidPackets.ProcessBridgeStatePacket(
                                    destinationArray,
                                    PacketTransport.WirelessBridgeSerial,
                                    out DAP_bridge_state_st bridge_state))
                                {
                                    if (Plugin._calculations.bridgeConnectionStatus == BridgeConnectStateEnum.BRIDGE_ENTRY_CONNECT)
                                    {
                                        Plugin._calculations.bridgeConnectionStatus = BridgeConnectStateEnum.BRIDGE_IS_READY;
                                    }
                                    Plugin._calculations.bridgeConnetionlastTime = DateTime.Now;

                                    if (bridge_state.payloadBridgeState_.unassignedPedalCount > 0 &&
                                        Plugin._calculations.unassignedPedalCount != bridge_state.payloadBridgeState_.unassignedPedalCount)
                                    {
                                        int count = bridge_state.payloadBridgeState_.unassignedPedalCount;
                                        string tmp = count == 1 ? "1 unassigned pedal detected." : $"{count} unassigned pedals detected.";
                                        ToastNotification("New Pedal Detected", tmp, "Wireless Settings", () =>
                                        {
                                            NavigateToSystemWirelessTab();
                                        });
                                    }
                                    Plugin._calculations.unassignedPedalCount = bridge_state.payloadBridgeState_.unassignedPedalCount;

                                    for (int pedalIDX = 0; pedalIDX < 3; pedalIDX++)
                                    {
                                        int macInitialAddress = pedalIDX * 6;
                                        for (int macIndex = 0; macIndex < 6; macIndex++)
                                        {
                                            Plugin._calculations.unassignedPedalMacaddress[pedalIDX][macIndex] =
                                                bridge_state.payloadBridgeState_.macAddressDetection[macInitialAddress + macIndex];
                                        }
                                    }

                                    bool wireless_connection_update = false;
                                    if (dap_bridge_state_st.payloadBridgeState_.Pedal_availability_0 != bridge_state.payloadBridgeState_.Pedal_availability_0)
                                    {
                                        if (dap_bridge_state_st.payloadBridgeState_.Pedal_availability_0 == 0)
                                        {
                                            Pedal_wireless_connection_update_b[0] = true;
                                        }
                                        wireless_connection_update = true;
                                        dap_bridge_state_st.payloadBridgeState_.Pedal_availability_0 = bridge_state.payloadBridgeState_.Pedal_availability_0;
                                    }

                                    if (dap_bridge_state_st.payloadBridgeState_.Pedal_availability_1 != bridge_state.payloadBridgeState_.Pedal_availability_1)
                                    {
                                        if (dap_bridge_state_st.payloadBridgeState_.Pedal_availability_1 == 0)
                                        {
                                            Pedal_wireless_connection_update_b[1] = true;
                                        }
                                        wireless_connection_update = true;
                                        dap_bridge_state_st.payloadBridgeState_.Pedal_availability_1 = bridge_state.payloadBridgeState_.Pedal_availability_1;
                                    }

                                    if (dap_bridge_state_st.payloadBridgeState_.Pedal_availability_2 != bridge_state.payloadBridgeState_.Pedal_availability_2)
                                    {
                                        if (dap_bridge_state_st.payloadBridgeState_.Pedal_availability_2 == 0)
                                        {
                                            Pedal_wireless_connection_update_b[2] = true;
                                        }
                                        wireless_connection_update = true;
                                        dap_bridge_state_st.payloadBridgeState_.Pedal_availability_2 = bridge_state.payloadBridgeState_.Pedal_availability_2;
                                    }

                                    int p0 = dap_bridge_state_st.payloadBridgeState_.Pedal_availability_0;
                                    int p1 = dap_bridge_state_st.payloadBridgeState_.Pedal_availability_1;
                                    int p2 = dap_bridge_state_st.payloadBridgeState_.Pedal_availability_2;
                                    int availCount = p0 + p1 + p2;
                                    if (availCount == 3)
                                    {
                                        Pedal_connect_status = (byte)PedalAvailability.ThreePedalConnect;
                                    }
                                    else if (availCount == 2)
                                    {
                                        if (p0 == 1 && p1 == 1) Pedal_connect_status = (byte)PedalAvailability.TwoPedalConnectClutchBrake;
                                        if (p0 == 1 && p2 == 1) Pedal_connect_status = (byte)PedalAvailability.TwoPedalConnectClutchThrottle;
                                        if (p1 == 1 && p2 == 1) Pedal_connect_status = (byte)PedalAvailability.TwoPedalConnectBrakeThrottle;
                                    }
                                    else if (availCount == 1)
                                    {
                                        if (p0 == 1) Pedal_connect_status = (byte)PedalAvailability.SinglePedalClutch;
                                        if (p1 == 1) Pedal_connect_status = (byte)PedalAvailability.SinglePedalBrake;
                                        if (p2 == 1) Pedal_connect_status = (byte)PedalAvailability.SinglePedalThrottle;
                                    }

                                    if (wireless_connection_update)
                                    {
                                        updateTheGuiFromConfig();
                                    }

                                    for (int i = 0; i < 3; i++)
                                    {
                                        dap_bridge_state_st.payloadBridgeState_.Bridge_firmware_version_u8[i] =
                                            bridge_state.payloadBridgeState_.Bridge_firmware_version_u8[i];
                                    }

                                    continue;
                                }
                            }
                            // decode into config struct

                            if (destBuffLength == sizeof(DAP_config_st) && Plugin.BridgeHidPackets != null)
                            {
                                bool validConfig = Plugin.BridgeHidPackets.ProcessConfigPacket(
                                    destinationArray,
                                    PacketTransport.WirelessBridgeSerial,
                                    0xFFFF,
                                    out DAP_config_st pedalConfig_read_st,
                                    out string configDiagnostics);
                                UInt16 pedalSelected = pedalConfig_read_st.payloadHeader_.PedalTag;

                                if (validConfig)
                                {
                                    if (Plugin._calculations.pedalWirelessStatus[pedalSelected] == WirelessConnectStateEnum.PEDAL_GET_BASIC_PACKETS_OVER_ESPNOW)
                                    {
                                        Plugin._calculations.pedalWirelessStatus[pedalSelected] = WirelessConnectStateEnum.PEDAL_WIRELESS_IS_READY;
                                    }
                                    waiting_for_pedal_config[pedalSelected] = false;
                                    dap_config_st[pedalSelected] = pedalConfig_read_st;
                                    Plugin.ConfigLiveService?.LockPreviewFromReadback(pedalSelected);
                                    updateTheGuiFromConfig();
                                    TextBox_serialMonitor_bridge.Text += "Pedal:" + pedalSelected + " Payload config payload check: True\n";
                                    TextBox_serialMonitor_bridge.Text += "Pedal:" + pedalSelected + " Payload config crc check: True\n";
                                    if (pedalConfig_read_st.payloadPedalConfig_.configHash_u32 == (uint)175245064)
                                    {
                                        Plugin.Settings.DefaultConfig[pedalSelected] = "";
                                        Plugin._calculations.ConfigEditing[pedalSelected] = "";
                                        ToastNotification($"{PedalConstStrings.PedalID[pedalSelected]}: no config saved on the pedal", "Open its Config Editor and use 'Save to pedal' (step 7, Save).");
                                    }
                                    else
                                    {
                                        Plugin._calculations.ConfigEditing[pedalSelected] = Plugin.ConfigService.ConfigHashMap.GetFileName(pedalConfig_read_st.payloadPedalConfig_.configHash_u32);
                                    }

                                    Plugin.ConfigService.UpdateConfigLabelDefaultAndEditing();
                                    continue;
                                }
                                else
                                {
                                    TextBox_serialMonitor_bridge.Text += configDiagnostics;
                                }
                            }
                            // If non known array datatype was received, assume a text message was received and print it
                            // only print debug messages when debug mode is active as it degrades performance
                            if (true)
                            {
                                byte[] destinationArray_sub = new byte[destBuffLength];
                                Buffer.BlockCopy(destinationArray, 0, destinationArray_sub, 0, destBuffLength);
                                string resultString = Encoding.GetEncoding(28591).GetString(destinationArray_sub);
                                if (resultString.Length > 3)
                                {
                                    string str_chk = resultString.Substring(0, 3);
                                    if (String.Equals(str_chk, "[L]"))
                                    {
                                        string temp = resultString.Substring(3, resultString.Length - 3);
                                        //TextBox_serialMonitor.Text += str_chk + "\n";
                                        TextBox_serialMonitor_bridge.Text += temp + "\n";
                                        //TextBox_serialMonitor.Text += temp + "\n";
                                        if (_serial_monitor_window != null)
                                        {
                                            _serial_monitor_window.TextBox_SerialMonitor.Text += temp + "\n";
                                        }
                                        TextBox_serialMonitor_bridge.ScrollToEnd();

                                        SimHub.Logging.Current.Info(temp);
                                    }
                                    if (String.Equals(str_chk, "E ("))
                                    {
                                        TextBox_serialMonitor_bridge.Text += resultString + "\n";
                                        //TextBox_serialMonitor.Text += resultString + "\n";
                                        SimHub.Logging.Current.Info(resultString);
                                        if (_serial_monitor_window != null)
                                        {
                                            _serial_monitor_window.TextBox_SerialMonitor.Text += resultString + "\n";
                                        }
                                        TextBox_serialMonitor_bridge.ScrollToEnd();
                                    }
                                }

                            }
                        }
                        // copy the last not finished buffer element to begining of next cycles buffer
                        // and determine buffer offset
                        if (indices.Count > 0)
                        {
                            // If at least one crlf was detected, check whether it arrieved at the last bytes
                            int lastElement = indices.Last<int>();
                            int remainingMessageLength = currentBufferLength - (lastElement + stop_char_length);
                            if (remainingMessageLength > 0)
                            {
                                appendedBufferOffset[3] = remainingMessageLength;

                                Buffer.BlockCopy(buffer_appended[3], lastElement + stop_char_length, buffer_appended[3], 0, remainingMessageLength);
                            }
                            else
                            {
                                appendedBufferOffset[3] = 0;
                            }
                        }
                        else
                        {
                            appendedBufferOffset[3] += receivedLength;
                        }
                        // Stop the stopwatch
                        stopwatch.Stop();

                        // Get the elapsed time
                        TimeSpan elapsedTime = stopwatch.Elapsed;

                        timeCollector[3] += elapsedTime.TotalMilliseconds;

                        if (timeCntr[3] >= 50)
                        {


                            double avgTime = timeCollector[3] / timeCntr[3];
                            /*
                            TextBox_debugOutput.Text = "Serial callback time in ms: " + avgTime.ToString();
                            */
                            timeCntr[3] = 0;
                            timeCollector[3] = 0;
                        }
                    }

                }
            }
            catch (Exception caughtEx)
            {

                string errorMessage = caughtEx.Message;

                SimHub.Logging.Current.Error(errorMessage);
            }



            

        }
    }
}
