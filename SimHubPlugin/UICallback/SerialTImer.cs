﻿﻿﻿using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO.Ports;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using Newtonsoft.Json.Linq;







namespace DiyFfbPedal
{
    public partial class DIYFFBPedalControlUI : System.Windows.Controls.UserControl
    {
        int[] appendedBufferOffset = { 0, 0, 0, 0 };
        static int bufferSize = 20000;
        static int destBufferSize = 1000;
        byte[][] buffer_appended = { new byte[bufferSize], new byte[bufferSize], new byte[bufferSize], new byte[bufferSize] };
        byte[][] buffer_appended_clone = { new byte[bufferSize], new byte[bufferSize], new byte[bufferSize], new byte[bufferSize] };
        private readonly byte[] serial_bufferByteAssignedToStruct_class = new byte[bufferSize];
        private readonly bool[] serial_bufferByteAssignedToStruct = new bool[bufferSize];




        /// <summary>
        /// Finds valid start-of-frame (SOF) and end-of-frame (EOF) pairs for a specific message type.
        /// </summary>
        /// <param name="sofIndices">The list of SOF indices for this message type.</param>
        /// <param name="eofIndices">The list of all found EOF indices.</param>
        /// <param name="expectedLength">The expected size of the struct (e.g., sizeof(DAP_state_basic_st)).</param>
        /// <param name="validPairs">The list where valid (SOF, EOF) index pairs will be added.</param>
        /// <param name="sofReceivedWithoutEof">A flag that is set to true if the last SOF has no matching EOF.</param>
        /// <param name="bufferByteAssignedToStruct">A byte array, in which the span is flagged.</param>
        private void FindValidMessagePairs(
            List<int> sofIndices,
            List<int> eofIndices,
            int expectedLength,
            List<Tuple<int, int>> validPairs,
            ref bool sofReceivedWithoutEof,
            byte[] bufferByteAssignedToStruct,
            byte classId)
        {
            // Iterate through each potential start-of-frame for this message type
            for (int i = 0; i < sofIndices.Count; i++)
            {
                int indSof = sofIndices[i];
                bool pairFound = false;

                // Try to find a matching end-of-frame
                foreach (int indEof in eofIndices)
                {
                    // The data length is the distance between markers, plus EOF bytes
                    int dataLength = indEof - indSof + 2;

                    if (dataLength < 0)
                    {
                        // EOF is before SOF, so it can't be a match for this SOF.
                        // Continue to check the next EOF.
                        continue;
                    }

                    if (dataLength > expectedLength)
                    {
                        // This EOF is too far away. Since indices are sorted,
                        // no subsequent EOF will match either.
                        pairFound = true; // Prevents flagging 'sofReceivedWithoutEof' incorrectly
                        break;
                    }

                    if (dataLength == expectedLength)
                    {
                        // --- SUCCESS: Found a valid pair! ---
                        validPairs.Add(new Tuple<int, int>(indSof, indSof + dataLength));

                        // Mark the corresponding bytes in bufferByteAssignedToStruct as true
                        bufferByteAssignedToStruct
                            .AsSpan(indSof, expectedLength)
                            .Fill(classId);

                        pairFound = true;
                        // A SOF can only have one matching EOF, so we can stop searching.
                        break;
                    }
                }

                // Check if this was the last SOF index and it had no matching EOF
                if (!pairFound && i == sofIndices.Count - 1)
                {
                    // Mark the corresponding bytes in bufferByteAssignedToStruct as true
                    try
                    {
                        bufferByteAssignedToStruct
                        .AsSpan(indSof, expectedLength)
                        .Fill(255);
                    }
                    catch
                    { 
                    }
                    
                    sofReceivedWithoutEof = true;
                }
            }
        }

        unsafe public void timerCallback_serial(object sender, EventArgs e)
        {

            //action here 
            Simhub_action_update();




            int pedalSelected = Int32.Parse((sender as System.Windows.Forms.Timer).Tag.ToString());
            //int pedalSelected = (int)(sender as System.Windows.Forms.Timer).Tag;

            bool pedalStateHasAlreadyBeenUpdated_b = false;

            // once the pedal has identified, go ahead
            if (pedalSelected < 3)
            //if (Plugin._serialPort[indexOfSelectedPedal_u].IsOpen)
            {



                // Create a Stopwatch instance
                Stopwatch stopwatch = new Stopwatch();

                // Start the stopwatch
                stopwatch.Start();



                SerialPort sp = Plugin._serialPort[pedalSelected];



                // https://stackoverflow.com/questions/9732709/the-calling-thread-cannot-access-this-object-because-a-different-thread-owns-it


                //int length = sizeof(DAP_config_st);




                // port failed and is being closed in the background: don't touch it
                if (SerialPortGuard.IsFaulted(sp)) return;

                if (sp.IsOpen)
                {
                    if (Plugin.Settings.Serial_auto_clean)
                    {
                        /*
                        if (TextBox_serialMonitor.LineCount > 300)
                        {
                            TextBox_serialMonitor.Clear();
                        }
                        */
                        if (_serial_monitor_window != null && _serial_monitor_window.TextBox_SerialMonitor.LineCount > 300)
                        {
                            _serial_monitor_window.TextBox_SerialMonitor.Clear();
                        }
                    }

                    int receivedLength = 0;
                    try
                    {
                        //receivedLength = sp.BytesToRead;
                        receivedLength = Math.Min(sp.BytesToRead, bufferSize);
                    }
                    catch (Exception ex)
                    {
                        TextBox2.Text = ex.Message;
                        //ConnectToPedal.IsChecked = false;
                        // The port is gone (device unplugged or tty hung up), but SerialPort stays
                        // IsOpen, so every tick would throw again. Close it, so that
                        // connection_timmer_tick reopens it once the pedal is back.
                        // Close on a worker thread: Close() on a vanished USB device can hang,
                        // and this timer runs on the UI thread (SimHub would freeze).
                        SerialPortGuard.CloseInBackground(sp, "read error: " + ex.Message);
                        return;
                    }
                    





                    if ((receivedLength > 0) && (receivedLength < bufferSize))
                    {

                        //TextBox_serialMonitor.Text += "Received:" + receivedLength + "\n";
                        //TextBox_serialMonitor.ScrollToEnd();


                        timeCntr[pedalSelected] += 1;


                        // determine byte sequence which is defined as message end --> crlf
                        byte[] byteToFind = System.Text.Encoding.GetEncoding(28591).GetBytes(STOPCHAR[0].ToCharArray());
                        int stop_char_length = byteToFind.Length;

                        // check if buffer is large enough otherwise discard in buffer and set offset to 0
                        //if ((bufferSize > currentBufferLength) && (appendedBufferOffset[pedalSelected] >= 0))
                        // Copy all bytes
                        Buffer.BlockCopy(buffer_appended[pedalSelected], 0, buffer_appended_clone[pedalSelected], 0, bufferSize);

                        int prevOffset = appendedBufferOffset[pedalSelected];

                        if (appendedBufferOffset[pedalSelected] > 0)
                        {
                        }

                        int currentBufferLength = appendedBufferOffset[pedalSelected];
                        if (bufferSize > (currentBufferLength + receivedLength) )
                        {
                            sp.Read(buffer_appended[pedalSelected], appendedBufferOffset[pedalSelected], receivedLength);

                            // calculate current buffer length
                            appendedBufferOffset[pedalSelected] += receivedLength;
                            currentBufferLength = appendedBufferOffset[pedalSelected];

                            //Array.Clear(buffer_appended[pedalSelected], currentBufferLength, bufferSize - currentBufferLength);
                        }
                        else
                        {
                            sp.DiscardInBuffer();
                            appendedBufferOffset[pedalSelected] = 0;
                            return;
                        }


                        if (!((buffer_appended[pedalSelected][0] == 170) && (buffer_appended[pedalSelected][1] == 85)))
                        {
                        }





                        // copy to local buffer
                        //byte[] localBuffer = new byte[currentBufferLength];

                        //Buffer.BlockCopy(buffer_appended[pedalSelected], 0, localBuffer, 0, currentBufferLength);


                        // find all occurences of crlf as they indicate message end
                        List<int> indices = FindAllOccurrences(buffer_appended[pedalSelected], byteToFind, currentBufferLength);


                        List<int> indices_sof = FindAllOccurrences(buffer_appended[pedalSelected], STARTOFFRAMCHAR, currentBufferLength);
                        List<int> indices_sof_extended_struct = FindAllOccurrences(buffer_appended[pedalSelected], STARTOFFRAME_EXTENDED_STRUCT, currentBufferLength);
                        List<int> indices_sof_basic_struct = FindAllOccurrences(buffer_appended[pedalSelected], STARTOFFRAME_BASIC_STRUCT, currentBufferLength);
                        List<int> indices_sof_config = FindAllOccurrences(buffer_appended[pedalSelected], STARTOFFRAME_CONFIG, currentBufferLength);
                        List<int> indices_sof_servo_config = FindAllOccurrences(buffer_appended[pedalSelected], STARTOFFRAME_SERVO_CONFIG, currentBufferLength);
                        List<int> indices_sof_mac_addresses = FindAllOccurrences(buffer_appended[pedalSelected], STARTOFFRAME_MAC_ADDRESSES, currentBufferLength);
                        List<int> indices_eof = FindAllOccurrences(buffer_appended[pedalSelected], ENDOFFRAMCHAR, currentBufferLength);

                        var validPairsExtendedStruct = new List<Tuple<int, int>>();
                        var validPairsBasicStruct = new List<Tuple<int, int>>();
                        var validPairsConfig = new List<Tuple<int, int>>();
                        var validPairsServoConfig = new List<Tuple<int, int>>();
                        var validPairsMacAddresses = new List<Tuple<int, int>>();

                        bool sofHasBeenReceivedEofNotYet = false;
                        byte[] bufferByteAssignedToStruct_class = serial_bufferByteAssignedToStruct_class;
                        bool[] bufferByteAssignedToStruct = serial_bufferByteAssignedToStruct;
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

                        // Search for the servo config struct
                        FindValidMessagePairs(
                            indices_sof_servo_config,
                            indices_eof,
                            System.Runtime.InteropServices.Marshal.SizeOf(typeof(DAP_servo_config_st)),
                            validPairsServoConfig,
                            ref sofHasBeenReceivedEofNotYet,
                            bufferByteAssignedToStruct_class,
                            5); // classId=5: servo config (1=basic, 2=extended, 3=config, 4=bridge)

                        // Search for the mac addresses struct
                        FindValidMessagePairs(
                            indices_sof_mac_addresses,
                            indices_eof,
                            sizeof(DAP_mac_addresses_st),
                            validPairsMacAddresses,
                            ref sofHasBeenReceivedEofNotYet,
                            bufferByteAssignedToStruct_class,
                            6);

                        // check if at least SOF1 byte was received, but EOF was not for last packet
                        List<int> indices_sof1 = FindAllOccurrences(buffer_appended[pedalSelected], STARTOFFRAMCHAR_SOF_byte0, currentBufferLength);
                        List<int> indices_sof1_and_sof2 = FindAllOccurrences(buffer_appended[pedalSelected], STARTOFFRAMCHAR, currentBufferLength);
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

                        // mac addresses struct
                        for (int pairId = 0; pairId < validPairsMacAddresses.Count; pairId++)
                        {
                            int srcBufferOffset_0 = validPairsMacAddresses[pairId].Item1;
                            int srcBufferOffset_1 = validPairsMacAddresses[pairId].Item2;
                            Buffer.BlockCopy(buffer_appended[pedalSelected], srcBufferOffset_0, destinationArray, 0, sizeof(DAP_mac_addresses_st));
                            int destBuffLength = srcBufferOffset_1 - srcBufferOffset_0;
                            if (destBuffLength == sizeof(DAP_mac_addresses_st) &&
                                Plugin.BridgeHidPackets != null &&
                                Plugin.BridgeHidPackets.ProcessWiredMacAddressesPacket(destinationArray, (ushort)pedalSelected))
                            {
                                bufferByteAssignedToStruct.AsSpan(srcBufferOffset_0, sizeof(DAP_mac_addresses_st)).Fill(true);
                                lastTrueElementIndex = Math.Max(lastTrueElementIndex, srcBufferOffset_0 + sizeof(DAP_mac_addresses_st));
                            }
                        }




                        if (true)
                        {
                            // extended struct
                            for (int pairId = 0; pairId < validPairsExtendedStruct.Count; pairId++)
                            {
                                int srcBufferOffset_0 = validPairsExtendedStruct[pairId].Item1;
                                int srcBufferOffset_1 = validPairsExtendedStruct[pairId].Item2;

                                // copy bytes to subarray
                                Buffer.BlockCopy(buffer_appended[pedalSelected], srcBufferOffset_0, destinationArray, 0, sizeof(DAP_state_extended_st));

                                int destBuffLength = srcBufferOffset_1 - srcBufferOffset_0;

                                // check for pedal extended state struct
                                if (destBuffLength == sizeof(DAP_state_extended_st) && Plugin.BridgeHidPackets != null)
                                {
                                    if (Plugin.BridgeHidPackets.ProcessExtendedStatePacket(
                                        destinationArray,
                                        PacketTransport.WiredSerial,
                                        (ushort)pedalSelected,
                                        out DAP_state_extended_st pedalState_ext_read_st))
                                    {
                                        bufferByteAssignedToStruct.AsSpan(srcBufferOffset_0, sizeof(DAP_state_extended_st)).Fill(true);
                                        bufferByteAssignedToStruct_class.AsSpan(srcBufferOffset_0, sizeof(DAP_state_extended_st)).Fill(2);
                                        lastTrueElementIndex = Math.Max(lastTrueElementIndex, srcBufferOffset_0 + sizeof(DAP_state_extended_st));

                                        if (indexOfSelectedPedal_u == pedalSelected &&
                                            Plugin._calculations.dumpPedalToResponseFile[indexOfSelectedPedal_u])
                                        {
                                            string filePath = Plugin.logFolderPath + "\\DiyFfbPedalStateLog_" + PedalConstStrings.PedalID[pedalSelected] + "_Wired" + Plugin._calculations.logDateTime + ".txt";

                                            if (Plugin._calculations.dumpPedalToResponseFile_clearFile[indexOfSelectedPedal_u])
                                            {
                                                Plugin._calculations.dumpPedalToResponseFile_clearFile[indexOfSelectedPedal_u] = false;
                                                File.Delete(filePath);
                                            }
                                            if (!File.Exists(filePath))
                                            {
                                                WritePedalConfigForTrace(filePath, pedalSelected);
                                                using (StreamWriter writer = new StreamWriter(filePath, true))
                                                {
                                                    writer.Write(PedalTraceHeader + "\n");
                                                }
                                            }

                                            using (StreamWriter writer = new StreamWriter(filePath, true))
                                            {
                                                var state = pedalState_ext_read_st.payloadPedalExtendedState_;
                                                writeCntr++;
                                                writer.WriteLine(FormatPedalTraceRow(writeCntr, state, Pedal_position_reading[indexOfSelectedPedal_u], HostTimeUnixMsForTrace()));
                                            }
                                        }
                                    }
                                    else
                                    {
                                        bufferByteAssignedToStruct_class.AsSpan(srcBufferOffset_0, sizeof(DAP_state_basic_st)).Fill(0);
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
                                    Buffer.BlockCopy(buffer_appended[pedalSelected], srcBufferOffset_0, destinationArray, 0, sizeof(DAP_state_basic_st));

                                    if (Plugin.BridgeHidPackets.ProcessBasicStatePacket(
                                        destinationArray,
                                        PacketTransport.WiredSerial,
                                        (ushort)pedalSelected,
                                        out DAP_state_basic_st pedalState_read_st))
                                    {
                                        Pedal_version[pedalSelected] = pedalState_read_st.payloadHeader_.version;
                                        Pedal_position_reading[pedalSelected] = Plugin.BridgeHidPackets.PedalPositionReading[pedalSelected];

                                        bufferByteAssignedToStruct.AsSpan(srcBufferOffset_0, sizeof(DAP_state_basic_st)).Fill(true);
                                        lastTrueElementIndex = Math.Max(lastTrueElementIndex, srcBufferOffset_0 + sizeof(DAP_state_basic_st));

                                        if (_rudderEditorWindow != null && _rudderEditorWindow.IsVisible)
                                        {
                                            bool isRudderActive = Plugin != null && (Plugin.Rudder_status || Plugin._calculations.Rudder_status);
                                            if (isRudderActive)
                                            {
                                                uint leftIdx = (Plugin.Rudder_Pedal_idx != null && Plugin.Rudder_Pedal_idx.Length > 0) ? (uint)Plugin.Rudder_Pedal_idx[0] : 1;
                                                uint rightIdx = (Plugin.Rudder_Pedal_idx != null && Plugin.Rudder_Pedal_idx.Length > 1) ? (uint)Plugin.Rudder_Pedal_idx[1] : 2;
                                                double leftRel = Math.Max(0.0, Math.Min(1.0, (double)Plugin.rawPedalPos[leftIdx] / 65535.0));
                                                double rightRel = Math.Max(0.0, Math.Min(1.0, (double)Plugin.rawPedalPos[rightIdx] / 65535.0));
                                                bool isToeBrakeMode = (Plugin.Settings.rudderMode == 3 || (Plugin.Settings.rudderMode == 2 && (Plugin.Rudder_brake_status || (leftRel > 0.52 && rightRel > 0.52))));

                                                if (CurveRudderForce_Tab != null)
                                                {
                                                    if (isToeBrakeMode)
                                                    {
                                                        CurveRudderForce_Tab.UpdateLiveDeflection((float)rightRel, (float)(1.0 - leftRel));
                                                    }
                                                    else
                                                    {
                                                        CurveRudderForce_Tab.UpdateLiveDeflection((float)Math.Max(0.0, Math.Min(1.0, 0.5 + 0.5 * (rightRel - leftRel))), -1f);
                                                    }
                                                }

                                                if (RudderJoystick_Tab != null)
                                                {
                                                    if (isToeBrakeMode)
                                                    {
                                                        double toeRatio = Math.Max(0.0, Math.Min(1.0, (Math.Max(leftRel, rightRel) - 0.5) * 2.0));
                                                        RudderJoystick_Tab.UpdateYawState(0.5);
                                                        RudderJoystick_Tab.UpdateToeBrakeState(toeRatio);
                                                    }
                                                    else
                                                    {
                                                        double rudderRatio = Math.Max(0.0, Math.Min(1.0, 0.5 + 0.5 * (rightRel - leftRel)));
                                                        RudderJoystick_Tab.UpdateYawState(rudderRatio);
                                                        RudderJoystick_Tab.UpdateToeBrakeState(0.0);
                                                    }
                                                }
                                            }
                                            else
                                            {
                                                RudderJoystick_Tab?.UpdateYawState(0.5);
                                                RudderJoystick_Tab?.UpdateToeBrakeState(0.0);
                                                CurveRudderForce_Tab?.UpdateLiveDeflection(0.5f, -1f);
                                            }

                                            if (Plugin.Rudder_status)
                                            {
                                                uint leftIdx = (Plugin.Rudder_Pedal_idx != null && Plugin.Rudder_Pedal_idx.Length > 0) ? (uint)Plugin.Rudder_Pedal_idx[0] : 1;
                                                uint rightIdx = (Plugin.Rudder_Pedal_idx != null && Plugin.Rudder_Pedal_idx.Length > 1) ? (uint)Plugin.Rudder_Pedal_idx[1] : 2;
                                                if (pedalSelected == leftIdx || pedalSelected == rightIdx)
                                                {
                                                    byte syncDelay = pedalState_read_st.payloadPedalBasicState_.rudderSyncDelay_ms;
                                                    byte syncPedal = (byte)pedalSelected;
                                                    Dispatcher.InvokeAsync(() => ReportRudderSyncDelay(syncPedal, syncDelay));
                                                }
                                            }
                                        }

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
                                Buffer.BlockCopy(buffer_appended[pedalSelected], srcBufferOffset_0, destinationArray, 0, sizeof(DAP_config_st));

                                int destBuffLength = srcBufferOffset_1 - srcBufferOffset_0;

                                // decode into config struct
                                if (destBuffLength == sizeof(DAP_config_st) && Plugin.BridgeHidPackets != null)
                                {
                                    bool validConfig = Plugin.BridgeHidPackets.ProcessConfigPacket(
                                        destinationArray,
                                        PacketTransport.WiredSerial,
                                        (ushort)pedalSelected,
                                        out DAP_config_st pedalConfig_read_st,
                                        out string configDiagnostics);

                                    if (validConfig)
                                    {
                                        bufferByteAssignedToStruct.AsSpan(srcBufferOffset_0, sizeof(DAP_config_st)).Fill(true);
                                        lastTrueElementIndex = Math.Max(lastTrueElementIndex, srcBufferOffset_0 + sizeof(DAP_config_st));
                                        TextBox_serialMonitor_bridge.Text += configDiagnostics;
                                        waiting_for_pedal_config[pedalSelected] = false;
                                        dap_config_st[pedalSelected] = pedalConfig_read_st;
                                        Plugin.ConfigService.UpdateConfigLabelDefaultAndEditing();
                                        updateTheGuiFromConfig();
                                        continue;
                                    }
                                    else
                                    {
                                        bufferByteAssignedToStruct_class.AsSpan(srcBufferOffset_0, sizeof(DAP_config_st)).Fill(0);
                                        TextBox2.Text = "Payload config validation failed";
                                        TextBox_serialMonitor_bridge.Text += configDiagnostics;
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
                                    Buffer.BlockCopy(buffer_appended[pedalSelected], srcBufferOffset_0, destArr, 0, destBuffLength);

                                    if (Plugin.BridgeHidPackets.ProcessServoConfigPacket(destArr, destBuffLength))
                                    {
                                        // Mark bytes in BOTH tracking arrays so buffer cleanup and
                                        // serial-monitor filter both skip these bytes correctly
                                        bufferByteAssignedToStruct.AsSpan(srcBufferOffset_0, destBuffLength).Fill(true);
                                        bufferByteAssignedToStruct_class.AsSpan(srcBufferOffset_0, destBuffLength).Fill(4); // class 4 = servo config
                                        lastTrueElementIndex = Math.Max(lastTrueElementIndex, srcBufferOffset_0 + destBuffLength);
                                    }
                                }
                            }

                            // --- GENERIC BINARY SWEEPER ---
                            // Fängt übrig gebliebene Binär-Frames ab (z.B. DAP_action_st Echoes oder fehlerhafte Pakete)
                            // damit diese nicht als ASCII-Text fehlinterpretiert werden.
                            List<int> indices_sof_all = FindAllOccurrences(buffer_appended[pedalSelected], STARTOFFRAMCHAR, currentBufferLength);
                            List<int> indices_eof_all = FindAllOccurrences(buffer_appended[pedalSelected], ENDOFFRAMCHAR, currentBufferLength);
                            for (int i = 0; i < indices_sof_all.Count; i++)
                            {
                                int sof = indices_sof_all[i];
                                int next_sof = (i + 1 < indices_sof_all.Count) ? indices_sof_all[i + 1] : currentBufferLength;
                                foreach (int eof in indices_eof_all)
                                {
                                    if (eof > sof && eof < next_sof && (eof - sof) <= 250) 
                                    {
                                        for (int j = sof; j <= eof + 1 && j < currentBufferLength; j++)
                                        {
                                            if (bufferByteAssignedToStruct_class[j] == 0)
                                                bufferByteAssignedToStruct_class[j] = 254; // 254 = Ignorierte Binärdaten
                                        }
                                        break;
                                    }
                                }
                            }




                            // Always capture unassigned printable ASCII bytes into the background serial log buffer.
                            // UI auto-clear and TextBox rendering only run when the Serial Monitor window is open.
                            if (!sofHasBeenReceivedEofNotYet)
                            {
                                // Create a list to hold filtered elements
                                List<byte> filteredList = new List<byte>();

                                for (int i = 0; i < currentBufferLength; i++)
                                {
                                    if (bufferByteAssignedToStruct_class[i] == 0)  // copy only if not true
                                    {
                                        byte b = buffer_appended[pedalSelected][i];
                                        // Nur druckbare ASCII-Zeichen und reguläre Leerzeichen/Zeilenumbrüche zulassen
                                        if ((b >= 32 && b <= 126) || b == '\r' || b == '\n' || b == '\t')
                                        {
                                            filteredList.Add(b);
                                        }
                                    }
                                }

                                byte[] newArray = filteredList.ToArray();
                                int size = newArray.Length;
                                if (size > 0)
                                {
                                    string resultString = Encoding.GetEncoding(28591).GetString(newArray);
                                    Plugin._calculations?.AppendPedalSerialLog(pedalSelected, resultString);
                                    if (_serial_monitor_window != null && _serial_monitor_window.PedalIndex == pedalSelected)
                                    {
                                        AppendTextCapped(_serial_monitor_window.TextBox_SerialMonitor, resultString, MaxBridgeLogChars);
                                    }
                                }
                            }


                            // Find the start of the first incomplete struct
                            int firstIncompleteIndex = currentBufferLength;
                            for (int i = 0; i < currentBufferLength; i++)
                            {
                                if (bufferByteAssignedToStruct_class[i] == 255)
                                {
                                    firstIncompleteIndex = i;
                                    break;
                                }
                            }

                            // Find end of last CRLF message that is BEFORE the incomplete struct
                            int lastCrlfEnd = -1;
                            foreach (int idx in indices)
                            {
                                int crlfEnd = idx + stop_char_length - 1;
                                if (crlfEnd < firstIncompleteIndex) lastCrlfEnd = crlfEnd;
                            }

                            // Find end of last binary struct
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

                            int bytesToDiscard = Math.Max(lastTrueIndex, lastCrlfEnd) + 1;
                            
                            // Ultimate safety net to protect incomplete structs from fragmentation truncation
                            if (bytesToDiscard > firstIncompleteIndex)
                            {
                                bytesToDiscard = firstIncompleteIndex;
                            }
                            
                            if (bytesToDiscard > 0)
                            {
                                int remainingMessageLength = currentBufferLength - bytesToDiscard;
                                if (remainingMessageLength > 0)
                                {
                                    appendedBufferOffset[pedalSelected] = remainingMessageLength;
                                    Buffer.BlockCopy(buffer_appended[pedalSelected], bytesToDiscard, buffer_appended[pedalSelected], 0, remainingMessageLength);
                                    Array.Clear(buffer_appended[pedalSelected], remainingMessageLength, bufferSize - remainingMessageLength);
                                }
                                else
                                {
                                    appendedBufferOffset[pedalSelected] = 0;
                                }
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
            if (Plugin._calculations.pedalSerialStatus[pedalSelected] == ConnectStateEnum.PEDAL_IS_READY)
            {
                TimeSpan diff = DateTime.Now - Plugin._calculations.pedalSerialConnetionlastTime[pedalSelected];
                if (diff.TotalMilliseconds > 1000)
                {
                    if (Plugin.PortExists(Plugin._serialPort[pedalSelected].PortName))
                    {
                        Plugin._calculations.pedalSerialStatus[pedalSelected] = ConnectStateEnum.PEDAL_ENTRY_CONNECT;
                    }
                    else
                    {
                        Plugin._calculations.pedalSerialStatus[pedalSelected] = ConnectStateEnum.PEDAL_DISCONNECT;
                    }
                        
                }
            }
        }
    }
}
