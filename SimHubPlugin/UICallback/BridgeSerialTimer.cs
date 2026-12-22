using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO.Ports;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Runtime.CompilerServices;

namespace DiyFfbPedal
{
    public partial class DIYFFBPedalControlUI : System.Windows.Controls.UserControl
    {
        private readonly byte[] bridge_bufferByteAssignedToStruct_class = new byte[bufferSize];
        private readonly bool[] bridge_bufferByteAssignedToStruct = new bool[bufferSize];
        
        unsafe public void timerCallback_serial_esphost(object sender, EventArgs e)
        {

            //action here 
            Simhub_action_update();

            int bridgeBufferIndex = 3; // bridge is buffer 3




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
                if (_serial_monitor_window != null && _serial_monitor_window.TextBox_SerialMonitor.LineCount > 100)
                {
                    _serial_monitor_window.TextBox_SerialMonitor.Clear();
                }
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
                        //receivedLength = sp.BytesToRead;
                        receivedLength = Math.Min(sp.BytesToRead, bufferSize);
                    }
                    catch (Exception)
                    {
                        //TextBox_debugOutput.Text = ex.Message;
                        //ConnectToPedal.IsChecked = false;
                        return;
                    }





                    if ((receivedLength > 0) && (receivedLength < bufferSize))
                    {

                        //TextBox_serialMonitor.Text += "Received:" + receivedLength + "\n";
                        //TextBox_serialMonitor.ScrollToEnd();

                        
						
						
                        timeCntr[bridgeBufferIndex] += 1;


                        // determine byte sequence which is defined as message end --> crlf
                        byte[] byteToFind = System.Text.Encoding.GetEncoding(28591).GetBytes(STOPCHAR[0].ToCharArray());
                        int stop_char_length = byteToFind.Length;

                        // check if buffer is large enough otherwise discard in buffer and set offset to 0
                        //if ((bufferSize > currentBufferLength) && (appendedBufferOffset[pedalSelected] >= 0))
                        // Copy all bytes
                        Buffer.BlockCopy(buffer_appended[bridgeBufferIndex], 0, buffer_appended_clone[bridgeBufferIndex], 0, bufferSize);

                        int prevOffset = appendedBufferOffset[bridgeBufferIndex];

                        if (appendedBufferOffset[bridgeBufferIndex] > 0)
                        {
                        }

                        int currentBufferLength = 0;
                        if (bufferSize > currentBufferLength)
                        {
                            try
                            {
                                // Safe non-blocking read: catch timeout and I/O errors immediately to avoid UI hang

                                int bytesActuallyRead = sp.Read(buffer_appended[bridgeBufferIndex], appendedBufferOffset[bridgeBufferIndex], receivedLength);
                                if (bytesActuallyRead <= 0) return;
                                receivedLength = bytesActuallyRead;
                                appendedBufferOffset[bridgeBufferIndex] += receivedLength;
                                currentBufferLength = appendedBufferOffset[bridgeBufferIndex];

                                Array.Clear(buffer_appended[bridgeBufferIndex], currentBufferLength, bufferSize - currentBufferLength);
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
                            appendedBufferOffset[bridgeBufferIndex] = 0;
                            return;
                        }


                        if (!((buffer_appended[bridgeBufferIndex][0] == 170) && (buffer_appended[3][1] == 85)))
                        {
                        }





                        // copy to local buffer
                        //byte[] localBuffer = new byte[currentBufferLength];

                        //Buffer.BlockCopy(buffer_appended[pedalSelected], 0, localBuffer, 0, currentBufferLength);


                        // find all occurences of crlf as they indicate message end
                        List<int> indices = FindAllOccurrences(buffer_appended[bridgeBufferIndex], byteToFind, currentBufferLength);


                        List<int> indices_sof = FindAllOccurrences(buffer_appended[bridgeBufferIndex], STARTOFFRAMCHAR, currentBufferLength);
                        List<int> indices_sof_extended_struct = FindAllOccurrences(buffer_appended[bridgeBufferIndex], STARTOFFRAME_EXTENDED_STRUCT, currentBufferLength);
                        List<int> indices_sof_basic_struct = FindAllOccurrences(buffer_appended[bridgeBufferIndex], STARTOFFRAME_BASIC_STRUCT, currentBufferLength);
                        List<int> indices_sof_bridge_basic_struct = FindAllOccurrences(buffer_appended[bridgeBufferIndex], STARTOFFRAME_BRIDGE_BASIC_STRUCT, currentBufferLength);
                        List<int> indices_sof_config = FindAllOccurrences(buffer_appended[bridgeBufferIndex], STARTOFFRAME_CONFIG, currentBufferLength);
                        List<int> indices_sof_servo_config = FindAllOccurrences(buffer_appended[bridgeBufferIndex], STARTOFFRAME_SERVO_CONFIG, currentBufferLength);
                        List<int> indices_sof_wifi_channel = FindAllOccurrences(buffer_appended[bridgeBufferIndex], STARTOFFRAME_WIFI_CHANNEL, currentBufferLength);
                        List<int> indices_eof = FindAllOccurrences(buffer_appended[bridgeBufferIndex], ENDOFFRAMCHAR, currentBufferLength);

                        var validPairsExtendedStruct = new List<Tuple<int, int>>();
                        var validPairsBasicStruct = new List<Tuple<int, int>>();
                        var validPairsConfig = new List<Tuple<int, int>>();
                        var validPairsBridgeState = new List<Tuple<int, int>>();
                        var validPairsServoConfig = new List<Tuple<int, int>>();
                        var validPairsWifiChannel = new List<Tuple<int, int>>();

                        bool sofHasBeenReceivedEofNotYet = false;
                        byte[] bufferByteAssignedToStruct_class = bridge_bufferByteAssignedToStruct_class;
                        bool[] bufferByteAssignedToStruct = bridge_bufferByteAssignedToStruct;
                        Array.Clear(bufferByteAssignedToStruct_class, 0, bufferSize);
                        Array.Clear(bufferByteAssignedToStruct, 0, bufferSize);

                        // Search for the basic struct
                        FindValidMessagePairs(
                            indices_sof_basic_struct,
                            indices_eof,
                            sizeof(DAP_state_basic_st),
                            validPairsBasicStruct,
                            ref sofHasBeenReceivedEofNotYet,
                            bufferByteAssignedToStruct_class,
                            1);

                        // Search for the extended struct
                        FindValidMessagePairs(
                            indices_sof_extended_struct,
                            indices_eof,
                            sizeof(DAP_state_extended_st),
                            validPairsExtendedStruct,
                            ref sofHasBeenReceivedEofNotYet,
                            bufferByteAssignedToStruct_class,
                            2);

                        // Search for the config struct
                        FindValidMessagePairs(
                            indices_sof_config,
                            indices_eof,
                            sizeof(DAP_config_st),
                            validPairsConfig,
                            ref sofHasBeenReceivedEofNotYet,
                            bufferByteAssignedToStruct_class,
                            3);
                        // Search for the bridge state struct
                        FindValidMessagePairs(
                            indices_sof_bridge_basic_struct,
                            indices_eof,
                            sizeof(DAP_bridge_state_st),
                            validPairsBridgeState,
                            ref sofHasBeenReceivedEofNotYet,
                            bufferByteAssignedToStruct_class,
                            4);
                        // Search for the servo config struct
                        FindValidMessagePairs(
                            indices_sof_servo_config,
                            indices_eof,
                            System.Runtime.InteropServices.Marshal.SizeOf(typeof(DAP_servo_config_st)),
                            validPairsServoConfig,
                            ref sofHasBeenReceivedEofNotYet,
                            bufferByteAssignedToStruct_class,
                            5);
                        // Search for the wifi channel struct
                        FindValidMessagePairs(
                            indices_sof_wifi_channel,
                            indices_eof,
                            System.Runtime.InteropServices.Marshal.SizeOf(typeof(DAP_wifi_channel_st)),
                            validPairsWifiChannel,
                            ref sofHasBeenReceivedEofNotYet,
                            bufferByteAssignedToStruct_class,
                            6);
                        // check if at least SOF1 byte was received, but EOF was not for last packet
                        List<int> indices_sof1 = FindAllOccurrences(buffer_appended[bridgeBufferIndex], STARTOFFRAMCHAR_SOF_byte0, currentBufferLength);
                        List<int> indices_sof1_and_sof2 = FindAllOccurrences(buffer_appended[bridgeBufferIndex], STARTOFFRAMCHAR, currentBufferLength);
                        // when last element is SOF1

                        try
                        {
                            if (indices_sof1.Count > 0 && (currentBufferLength - 1) == indices_sof1.Last<int>())
                            {
                                bufferByteAssignedToStruct.AsSpan((currentBufferLength - 1), 1).Fill(true);
                                bufferByteAssignedToStruct_class[(currentBufferLength - 1)] = 255;
                                sofHasBeenReceivedEofNotYet = true;
                            }

                            // when last element is SOF2 and seconmd to last is SOF1
                            if (indices_sof1_and_sof2.Count > 0 && (currentBufferLength - 2) == indices_sof1_and_sof2.Last<int>())
                            {
                                bufferByteAssignedToStruct.AsSpan((currentBufferLength - 2), 2).Fill(true);
                                bufferByteAssignedToStruct_class[(currentBufferLength - 2)] = 255;
                                bufferByteAssignedToStruct_class[(currentBufferLength - 1)] = 255;
                                sofHasBeenReceivedEofNotYet = true;
                            }
                        }
                        catch
                        {

                        }


                        // Todo: 
                        // Make "bufferByteAssignedToStruct" to hold states
                        // 0: not assigned
                        // 1: basic struct
                        // 2: extended struct
                        // 3: config struct
                        // 4: not assigned struct

                        // CRC check inside of "FindValidMessagePairs(...)"

                        // provide "bufferByteAssignedToStruct" to "FindValidMessagePairs(...)" to label the data.


                        // Todo 12.08:
                        // when sofHasBeenReceivedEofNotYet, only not serial print the last chunk









                        // Destination array
                        byte[] destinationArray = new byte[destBufferSize];
                        
                        
                        int lastTrueElementIndex = 0;




                        if (true)
                        {
                            // extended struct
                            for (int pairId = 0; pairId < validPairsExtendedStruct.Count; pairId++)
                            {
                                int srcBufferOffset_0 = validPairsExtendedStruct[pairId].Item1;
                                int srcBufferOffset_1 = validPairsExtendedStruct[pairId].Item2;

                                // copy bytes to subarray
                                Buffer.BlockCopy(buffer_appended[bridgeBufferIndex], srcBufferOffset_0, destinationArray, 0, sizeof(DAP_state_extended_st));

                                int destBuffLength = srcBufferOffset_1 - srcBufferOffset_0;

                                // check for pedal extended state struct
                                if (destBuffLength == sizeof(DAP_state_extended_st) && Plugin.BridgeHidPackets != null)
                                {
                                    if (Plugin.BridgeHidPackets.ProcessExtendedStatePacket(
                                        destinationArray,
                                        PacketTransport.WirelessBridgeSerial,
                                        0xFFFF,
                                        out DAP_state_extended_st pedalState_ext_read_st))
                                    {
                                        bufferByteAssignedToStruct.AsSpan(srcBufferOffset_0, sizeof(DAP_state_extended_st)).Fill(true);
                                        bufferByteAssignedToStruct_class.AsSpan(srcBufferOffset_0, sizeof(DAP_state_extended_st)).Fill(2);
                                        lastTrueElementIndex = Math.Max(lastTrueElementIndex, srcBufferOffset_0 + sizeof(DAP_state_extended_st));

                                        UInt16 pedalSelectedFromPacket_u16 = pedalState_ext_read_st.payloadHeader_.PedalTag;
                                        if (pedalSelectedFromPacket_u16 < 3 && !Plugin.Settings.Pedal_ESPNow_Sync_flag[pedalSelectedFromPacket_u16])
                                        {
                                            continue;
                                        }

                                        if (indexOfSelectedPedal_u == pedalSelectedFromPacket_u16 &&
                                            Plugin._calculations.dumpPedalToResponseFile[indexOfSelectedPedal_u])
                                        {
                                            string currentDirectory = Directory.GetCurrentDirectory();
                                            string filePath = currentDirectory + "\\PluginsData\\Common" + "\\DiyFfbPedalStateLog_" + indexOfSelectedPedal_u.ToString() + ".txt";

                                            if (Plugin._calculations.dumpPedalToResponseFile_clearFile[indexOfSelectedPedal_u])
                                            {
                                                Plugin._calculations.dumpPedalToResponseFile_clearFile[indexOfSelectedPedal_u] = false;
                                                File.Delete(filePath);
                                            }
                                            if (!File.Exists(filePath))
                                            {
                                                WritePedalConfigForTrace(filePath, pedalSelectedFromPacket_u16);
                                                using (StreamWriter writer = new StreamWriter(filePath, true))
                                                {
                                                    writer.Write(PedalTraceHeader + "\n");
                                                }
                                            }

                                            using (StreamWriter writer = new StreamWriter(filePath, true))
                                            {
                                                var state = pedalState_ext_read_st.payloadPedalExtendedState_;
                                                writeCntr++;
                                                writer.WriteLine(FormatPedalTraceRow(writeCntr, state, Pedal_position_reading[pedalSelectedFromPacket_u16], HostTimeUnixMsForTrace()));
                                            }
                                        }
                                    }
                                    else
                                    {
                                        bufferByteAssignedToStruct_class.AsSpan(srcBufferOffset_0, sizeof(DAP_state_extended_st)).Fill(0);
                                    }
                                }
                            }

                            // basic struct
                            for (int pairId = 0; pairId < validPairsBasicStruct.Count; pairId++)
                            {
                                int srcBufferOffset_0 = validPairsBasicStruct[pairId].Item1;
                                int srcBufferOffset_1 = validPairsBasicStruct[pairId].Item2;
                                int destBuffLength = srcBufferOffset_1 - srcBufferOffset_0;

                                // check for pedal basic state struct
                                if (destBuffLength == sizeof(DAP_state_basic_st) && Plugin.BridgeHidPackets != null)
                                {
                                    Buffer.BlockCopy(buffer_appended[bridgeBufferIndex], srcBufferOffset_0, destinationArray, 0, sizeof(DAP_state_basic_st));

                                    if (Plugin.BridgeHidPackets.ProcessBasicStatePacket(
                                        destinationArray,
                                        PacketTransport.WirelessBridgeSerial,
                                        0xFFFF,
                                        out DAP_state_basic_st pedalState_read_st))
                                    {
                                        int pedalSelected = pedalState_read_st.payloadHeader_.PedalTag;
                                        Pedal_version[pedalSelected] = pedalState_read_st.payloadHeader_.version;
                                        Pedal_position_reading[pedalSelected] = Plugin.BridgeHidPackets.PedalPositionReading[pedalSelected];

                                        bufferByteAssignedToStruct.AsSpan(srcBufferOffset_0, sizeof(DAP_state_basic_st)).Fill(true);
                                        lastTrueElementIndex = Math.Max(lastTrueElementIndex, srcBufferOffset_0 + sizeof(DAP_state_basic_st));

                                        // GUI update
                                        if ((pedalStateHasAlreadyBeenUpdated_b == false) && (indexOfSelectedPedal_u == pedalSelected))
                                        {
                                            ushort pos = pedalState_read_st.payloadPedalBasicState_.pedalPosition_u16;
                                            ushort force = pedalState_read_st.payloadPedalBasicState_.pedalForce_u16;
                                            PedalForceTravel_Tab.updatePedalState(pos, force);
                                            if (pedalKinematicTab != null && pedalKinematicTab.IsSelected)
                                            {
                                                PedalKinematics_Tab.updatePedalState(pos);
                                            }

                                            pedalStateHasAlreadyBeenUpdated_b = true;
                                            current_pedal_travel_state = (int)(100 * pos / 65535.0);
                                            Plugin.pedal_state_in_ratio = (byte)current_pedal_travel_state;

                                            PedalJoystick_Tab.JoystickStateUpdate(
                                                dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.travelAsJoystickOutput_u8 == 1 ? pos : force);
                                        }
                                    }
                                    else
                                    {
                                        bufferByteAssignedToStruct_class.AsSpan(srcBufferOffset_0, sizeof(DAP_state_basic_st)).Fill(0);
                                    }
                                }
                            }

                            // config struct
                            for (int pairId = 0; pairId < validPairsConfig.Count; pairId++)
                            {
                                int srcBufferOffset_0 = validPairsConfig[pairId].Item1;
                                int srcBufferOffset_1 = validPairsConfig[pairId].Item2;

                                // copy bytes to subarray
                                Buffer.BlockCopy(buffer_appended[bridgeBufferIndex], srcBufferOffset_0, destinationArray, 0, sizeof(DAP_config_st));

                                int destBuffLength = srcBufferOffset_1 - srcBufferOffset_0;

                                // decode into config struct
                                if (destBuffLength == sizeof(DAP_config_st) && Plugin.BridgeHidPackets != null)
                                {
                                    bool validConfig = Plugin.BridgeHidPackets.ProcessConfigPacket(
                                        destinationArray,
                                        PacketTransport.WirelessBridgeSerial,
                                        0xFFFF,
                                        out DAP_config_st pedalConfig_read_st,
                                        out _);

                                    if (validConfig)
                                    {
                                        UInt16 pedalSelectedFromPacket_u16 = pedalConfig_read_st.payloadHeader_.PedalTag;
                                        if (waiting_for_pedal_config[pedalSelectedFromPacket_u16])
                                        {
                                            waiting_for_pedal_config[pedalSelectedFromPacket_u16] = false;
                                            dap_config_st[pedalSelectedFromPacket_u16] = pedalConfig_read_st;
                                            updateTheGuiFromConfig();
                                        }

                                        bufferByteAssignedToStruct.AsSpan(srcBufferOffset_0, sizeof(DAP_config_st)).Fill(true);
                                        lastTrueElementIndex = Math.Max(lastTrueElementIndex, srcBufferOffset_0 + sizeof(DAP_config_st));
                                        continue;
                                    }
                                    else
                                    {
                                        bufferByteAssignedToStruct_class.AsSpan(srcBufferOffset_0, sizeof(DAP_config_st)).Fill(0);
                                        TextBox2.Text = "Payload config validation failed";
                                    }
                                }

                            }






                            // servo config response (ESP32 echoes back read results as DAP_servo_config_st)
                            for (int pairId = 0; pairId < validPairsServoConfig.Count; pairId++)
                            {
                                int srcBufferOffset_0 = validPairsServoConfig[pairId].Item1;
                                int srcBufferOffset_1 = validPairsServoConfig[pairId].Item2;

                                int destBuffLength = srcBufferOffset_1 - srcBufferOffset_0;
                                int servoConfigMarshalSize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(DAP_servo_config_st));
                                if (destBuffLength == servoConfigMarshalSize && Plugin.BridgeHidPackets != null)
                                {
                                    byte[] destArr = new byte[destBuffLength];
                                    Buffer.BlockCopy(buffer_appended[bridgeBufferIndex], srcBufferOffset_0, destArr, 0, destBuffLength);

                                    if (Plugin.BridgeHidPackets.ProcessServoConfigPacket(destArr, destBuffLength))
                                    {
                                        bufferByteAssignedToStruct.AsSpan(srcBufferOffset_0, destBuffLength).Fill(true);
                                        bufferByteAssignedToStruct_class.AsSpan(srcBufferOffset_0, destBuffLength).Fill(5); // class 5 = servo config
                                        lastTrueElementIndex = Math.Max(lastTrueElementIndex, srcBufferOffset_0 + destBuffLength);
                                    }
                                    else
                                    {
                                        bufferByteAssignedToStruct_class.AsSpan(srcBufferOffset_0, destBuffLength).Fill(0);
                                    }
                                }
                            }

                     

                            // wifi channel response
                            for (int pairId = 0; pairId < validPairsWifiChannel.Count; pairId++)
                            {
                                int srcBufferOffset_0 = validPairsWifiChannel[pairId].Item1;
                                int srcBufferOffset_1 = validPairsWifiChannel[pairId].Item2;

                                int destBuffLength = srcBufferOffset_1 - srcBufferOffset_0;
                                int wifiChannelMarshalSize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(DAP_wifi_channel_st));
                                if (destBuffLength == wifiChannelMarshalSize && Plugin.BridgeHidPackets != null)
                                {
                                    byte[] destArr = new byte[destBuffLength];
                                    Buffer.BlockCopy(buffer_appended[bridgeBufferIndex], srcBufferOffset_0, destArr, 0, destBuffLength);

                                    if (Plugin.BridgeHidPackets.ProcessWifiChannelPacket(destArr, destBuffLength))
                                    {
                                        bufferByteAssignedToStruct.AsSpan(srcBufferOffset_0, destBuffLength).Fill(true);
                                        bufferByteAssignedToStruct_class.AsSpan(srcBufferOffset_0, destBuffLength).Fill(6);
                                        lastTrueElementIndex = Math.Max(lastTrueElementIndex, srcBufferOffset_0 + destBuffLength);
                                    }
                                    else
                                    {
                                        bufferByteAssignedToStruct_class.AsSpan(srcBufferOffset_0, destBuffLength).Fill(0);
                                    }
                                }
                            }

                            //bridge states here
                            for (int pairId = 0; pairId < validPairsBridgeState.Count; pairId++)
                            {
                                int srcBufferOffset_0 = validPairsBridgeState[pairId].Item1;
                                int srcBufferOffset_1 = validPairsBridgeState[pairId].Item2;

                                int destBuffLength = srcBufferOffset_1 - srcBufferOffset_0;

                                if (destBuffLength == sizeof(DAP_bridge_state_st) && Plugin.BridgeHidPackets != null)
                                {
                                    Buffer.BlockCopy(buffer_appended[bridgeBufferIndex], srcBufferOffset_0, destinationArray, 0, sizeof(DAP_bridge_state_st));

                                    if (Plugin.BridgeHidPackets.ProcessBridgeStatePacket(
                                        destinationArray,
                                        PacketTransport.WirelessBridgeSerial,
                                        out DAP_bridge_state_st bridge_state))
                                    {
                                        bufferByteAssignedToStruct.AsSpan(srcBufferOffset_0, sizeof(DAP_bridge_state_st)).Fill(true);
                                        lastTrueElementIndex = Math.Max(lastTrueElementIndex, srcBufferOffset_0 + sizeof(DAP_bridge_state_st));

                                        string connection_tmp = "";
                                        bool wireless_connection_update = false;
                                        if (dap_bridge_state_st.payloadBridgeState_.Pedal_availability_0 != bridge_state.payloadBridgeState_.Pedal_availability_0)
                                        {
                                            if (dap_bridge_state_st.payloadBridgeState_.Pedal_availability_0 == 0)
                                            {
                                                connection_tmp += "Clutch Connected";
                                                Pedal_wireless_connection_update_b[0] = true;
                                            }
                                            else
                                            {
                                                connection_tmp += "Clutch Disconnected";
                                            }
                                            wireless_connection_update = true;
                                            dap_bridge_state_st.payloadBridgeState_.Pedal_availability_0 = bridge_state.payloadBridgeState_.Pedal_availability_0;
                                        }

                                        if (dap_bridge_state_st.payloadBridgeState_.Pedal_availability_1 != bridge_state.payloadBridgeState_.Pedal_availability_1)
                                        {
                                            if (dap_bridge_state_st.payloadBridgeState_.Pedal_availability_1 == 0)
                                            {
                                                connection_tmp += " Brake Connected";
                                                Pedal_wireless_connection_update_b[1] = true;
                                            }
                                            else
                                            {
                                                connection_tmp += " Brake Disconnected";
                                            }
                                            wireless_connection_update = true;
                                            dap_bridge_state_st.payloadBridgeState_.Pedal_availability_1 = bridge_state.payloadBridgeState_.Pedal_availability_1;
                                        }

                                        if (dap_bridge_state_st.payloadBridgeState_.Pedal_availability_2 != bridge_state.payloadBridgeState_.Pedal_availability_2)
                                        {
                                            if (dap_bridge_state_st.payloadBridgeState_.Pedal_availability_2 == 0)
                                            {
                                                connection_tmp += " Throttle Connected";
                                                Pedal_wireless_connection_update_b[2] = true;
                                            }
                                            else
                                            {
                                                connection_tmp += " Throttle Disconnected";
                                            }
                                            wireless_connection_update = true;
                                            dap_bridge_state_st.payloadBridgeState_.Pedal_availability_2 = bridge_state.payloadBridgeState_.Pedal_availability_2;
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

                                        if (wireless_connection_update)
                                        {
                                            ToastNotification("Wireless Connection", connection_tmp);
                                            updateTheGuiFromConfig();
                                        }

                                        for (int i = 0; i < 3; i++)
                                        {
                                            dap_bridge_state_st.payloadBridgeState_.Bridge_firmware_version_u8[i] =
                                                bridge_state.payloadBridgeState_.Bridge_firmware_version_u8[i];
                                        }
                                        continue;
                                    }
                                    else
                                    {
                                        bufferByteAssignedToStruct_class.AsSpan(srcBufferOffset_0, sizeof(DAP_bridge_state_st)).Fill(0);
                                    }
                                }
                            }




                            // Always capture [L] / E ( log lines into the background serial log buffer.
                            // Main bridge UI / SimHub log / Serial Monitor window updates follow existing visibility checks.
                            if (!sofHasBeenReceivedEofNotYet)
                            {
                                List<byte> filteredList = new List<byte>();

                                for (int i = 0; i < currentBufferLength; i++)
                                {
                                    if (bufferByteAssignedToStruct_class[i] == 0)  // copy only if not true
                                    {
                                        byte b = buffer_appended[3][i];
                                        // Nur druckbare ASCII-Zeichen und reguläre Leerzeichen/Zeilenumbrüche zulassen
                                        if ((b >= 32 && b <= 126) || b == '\r' || b == '\n' || b == '\t')
                                        {
                                            filteredList.Add(b);
                                        }
                                    }
                                }

                                byte[] newArray = filteredList.ToArray();
                                if (newArray.Length > 3)
                                {
                                    string resultString = Encoding.GetEncoding(28591).GetString(newArray);
                                    if (resultString.Length > 3)
                                    {
                                        bool emitToLiveOutputs = _serial_monitor_window != null || (Plugin._calculations != null && Plugin._calculations.WebSerialLogEnabled);
                                        string str_chk = resultString.Substring(0, 3);
                                        if (String.Equals(str_chk, "[L]"))
                                        {
                                            string temp = resultString.Substring(3, resultString.Length - 3) + "\n";
                                            Plugin._calculations?.AppendBridgeLog(temp);
                                            if (emitToLiveOutputs)
                                            {
                                                AppendBridgeLogImmediate(temp, recordToBuffer: false);
                                                if (_serial_monitor_window != null)
                                                {
                                                    AppendTextCapped(_serial_monitor_window.TextBox_SerialMonitor, temp, MaxBridgeLogChars);
                                                }
                                                SimHub.Logging.Current.Info(temp.TrimEnd('\n'));
                                            }
                                        }
                                        if (String.Equals(str_chk, "E ("))
                                        {
                                            string temp = resultString + "\n";
                                            Plugin._calculations?.AppendBridgeLog(temp);
                                            if (emitToLiveOutputs)
                                            {
                                                AppendBridgeLogImmediate(temp, recordToBuffer: false);
                                                SimHub.Logging.Current.Info(resultString);
                                                if (_serial_monitor_window != null)
                                                {
                                                    AppendTextCapped(_serial_monitor_window.TextBox_SerialMonitor, temp, MaxBridgeLogChars);
                                                }
                                            }
                                        }
                                    }
                                }
                            }


                            // remove elements from buffer
                            //lastTrueElementIndex
                            int lastTrueIndex = -1; // -1 means "not found"
                            for (int i = currentBufferLength - 1; i >= 0; i--)
                            {
                                //if (bufferByteAssignedToStruct[i])
                                //{
                                if ( (bufferByteAssignedToStruct_class[i] != 0) && (bufferByteAssignedToStruct_class[i] !=  255) )
                                {
                                        lastTrueIndex = i;
                                        break;
                                }
                            }

                            if (lastTrueIndex > (-1))
                            {
                                int remainingMessageLength = currentBufferLength - (lastTrueIndex + 1);
                                if (remainingMessageLength > 0)
                                {
                                    appendedBufferOffset[bridgeBufferIndex] = remainingMessageLength;

                                    Buffer.BlockCopy(buffer_appended[bridgeBufferIndex], lastTrueIndex + 1, buffer_appended[bridgeBufferIndex], 0, remainingMessageLength);
                                    Array.Clear(buffer_appended[bridgeBufferIndex], appendedBufferOffset[bridgeBufferIndex], bufferSize - appendedBufferOffset[bridgeBufferIndex]); // 120 - 20 + 1 = 101 elements



                                    if (!((buffer_appended[bridgeBufferIndex][0] == 170) && (buffer_appended[bridgeBufferIndex][1] == 85)))
                                    {
                                    }
                                }
                                else
                                {
                                    appendedBufferOffset[bridgeBufferIndex] = 0;
                                }
                            }
                            else
                            {
                                //appendedBufferOffset[pedalSelected] += receivedLength;
                                appendedBufferOffset[bridgeBufferIndex] = 0;
                            }




                        }
                        









                        // Stop the stopwatch
                        stopwatch.Stop();

                        // Get the elapsed time
                        /*
                        TimeSpan elapsedTime = stopwatch.Elapsed;

                        timeCollector[pedalSelected] += elapsedTime.TotalMilliseconds;

                        if (timeCntr[pedalSelected] >= 50)
                        {


                            double avgTime = timeCollector[pedalSelected] / timeCntr[pedalSelected];
                            TextBox_debugOutput.Text = "Serial callback time in ms: " + avgTime.ToString();
                            timeCntr[pedalSelected] = 0;
                            timeCollector[pedalSelected] = 0;
                        }
                        */
                    }
                    else
                    {
                        sp.DiscardInBuffer();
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
