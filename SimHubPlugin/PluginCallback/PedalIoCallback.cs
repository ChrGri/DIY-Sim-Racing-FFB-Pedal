using log4net.Plugin;
using SimHub.Plugins;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using IPlugin = SimHub.Plugins.IPlugin;

namespace DiyFfbPedal
{
    public partial class DIY_FFB_Pedal : IPlugin, IDataPlugin, IWPFSettingsV2
    {
                unsafe public byte[] getBytes_MacAddresses(DAP_mac_addresses_st aux)
        {
            byte[] myBuffer = new byte[sizeof(DAP_mac_addresses_st)];
            fixed (byte* p = myBuffer) { *(DAP_mac_addresses_st*)p = aux; }
            return myBuffer;
        }

        unsafe public DAP_mac_addresses_st getMacAddressesFromBytes(byte[] myBuffer)
        {
            if (myBuffer == null || myBuffer.Length < sizeof(DAP_mac_addresses_st)) return default(DAP_mac_addresses_st);
            fixed (byte* p = myBuffer) { return *(DAP_mac_addresses_st*)p; }
        }

        // Effect actions (ABS, RPM, custom effects, ...) are streamed every frame while active, but one
        // HID send takes ~16 ms (Task.Delay timer resolution). Queuing every packet built up a backlog
        // that kept delivering stale triggers long after the effect ended. Keep only the newest
        // pending effect packet per pedal and let a single pump drain the slots.
        private readonly byte[][] _pendingHidAction = new byte[3][];
        private int _hidActionPumpRunning = 0;

        private static bool IsRegularEffectAction(DAP_action_st action)
        {
            // one-shot requests must never be overwritten by a newer effect packet
            return action.payloadPedalAction_.system_action_u8 == 0
                && action.payloadPedalAction_.startSystemIdentification_u8 == 0
                && action.payloadPedalAction_.returnPedalConfig_u8 == 0;
        }

        private void SendPedalActionHid(byte[] buffer, byte PedalID, bool coalesce)
        {
            if (!coalesce || PedalID >= _pendingHidAction.Length)
            {
                Task.Run(async () =>
                {
                    if (await BridgeHidService.SendLargeDataAsync(buffer) && PedalID < _calculations.PedalHidTxCount.Length)
                    {
                        Interlocked.Increment(ref _calculations.PedalHidTxCount[PedalID]);
                    }
                });
                return;
            }

            Interlocked.Exchange(ref _pendingHidAction[PedalID], buffer);
            if (Interlocked.CompareExchange(ref _hidActionPumpRunning, 1, 0) == 0)
            {
                Task.Run(PumpPendingHidActions);
            }
        }

        private async Task PumpPendingHidActions()
        {
            while (true)
            {
                try
                {
                    bool sentAny = true;
                    while (sentAny)
                    {
                        sentAny = false;
                        for (int i = 0; i < _pendingHidAction.Length; i++)
                        {
                            byte[] buffer = Interlocked.Exchange(ref _pendingHidAction[i], null);
                            if (buffer == null) continue;
                            if (await BridgeHidService.SendLargeDataAsync(buffer))
                            {
                                Interlocked.Increment(ref _calculations.PedalHidTxCount[i]);
                            }
                            sentAny = true;
                        }
                    }
                }
                catch (Exception caughtEx)
                {
                    SimHub.Logging.Current.Error("FFB_Pedal_Action_Hid_Pump_error:" + caughtEx.Message);
                }

                Volatile.Write(ref _hidActionPumpRunning, 0);

                // a packet may have been queued after the last scan but before the flag was cleared
                bool pending = false;
                for (int i = 0; i < _pendingHidAction.Length; i++)
                {
                    if (Volatile.Read(ref _pendingHidAction[i]) != null) { pending = true; break; }
                }
                if (!pending || Interlocked.CompareExchange(ref _hidActionPumpRunning, 1, 0) != 0)
                {
                    return;
                }
            }
        }

        public bool SendPedalAction(DAP_action_st action_tmp, Byte PedalID, bool preserveIncomingData = false)
        {

            action_tmp.payloadFooter_.enfOfFrame0_u8 = ENDOFFRAMCHAR[0];
            action_tmp.payloadFooter_.enfOfFrame1_u8 = ENDOFFRAMCHAR[1];
            action_tmp.payloadHeader_.startOfFrame0_u8 = STARTOFFRAMCHAR[0];
            action_tmp.payloadHeader_.startOfFrame1_u8 = STARTOFFRAMCHAR[1];
            action_tmp.payloadHeader_.PedalTag = PedalID;
            action_tmp.payloadHeader_.version = (byte)Constants.pedalConfigPayload_version;
            action_tmp.payloadHeader_.payloadType = (byte)Constants.pedalActionPayload_type;

            byte[] newBuffer;
            unsafe
            {
                DAP_action_st* v = &action_tmp;
                byte* p = (byte*)v;
                action_tmp.payloadFooter_.checkSum = checksumCalc(p, sizeof(payloadHeader) + sizeof(payloadPedalAction));
                newBuffer = getBytes_Action(action_tmp);
            }
            try
            {
                if (Settings.Pedal_ESPNow_Sync_flag[PedalID])
                {
                    if (BridgeHidService.IsConnected)
                    {
                        SendPedalActionHid(newBuffer, PedalID, IsRegularEffectAction(action_tmp));
                        return true;
                    }
                    else
                    {
                        if (ESPsync_serialPort.IsOpen)
                        {
                            if (!preserveIncomingData) ESPsync_serialPort.DiscardInBuffer();
                            if (!preserveIncomingData) ESPsync_serialPort.DiscardOutBuffer();
                            ESPsync_serialPort.Write(newBuffer, 0, newBuffer.Length);
                            return true;
                        }
                    }
                }
                else
                {

                    if (_serialPort[PedalID].IsOpen)
                    {

                        // clear inbuffer 
                        if (!preserveIncomingData) _serialPort[PedalID].DiscardInBuffer();
                        if (!preserveIncomingData) _serialPort[PedalID].DiscardOutBuffer();
                        // send data
                        _serialPort[PedalID].Write(newBuffer, 0, newBuffer.Length);
                        return true;
                    }
                }
            }
            catch (Exception caughtEx)
            {
                string errorMessage = caughtEx.Message;
                SimHub.Logging.Current.Error("FFB_Pedal_Action_Sending_error:" + errorMessage);
            }
            return false;
        }
        public void SendPedalActionWireless(DAP_action_st action_tmp, Byte PedalID)
        {

            action_tmp.payloadFooter_.enfOfFrame0_u8 = ENDOFFRAMCHAR[0];
            action_tmp.payloadFooter_.enfOfFrame1_u8 = ENDOFFRAMCHAR[1];
            action_tmp.payloadHeader_.startOfFrame0_u8 = STARTOFFRAMCHAR[0];
            action_tmp.payloadHeader_.startOfFrame1_u8 = STARTOFFRAMCHAR[1];
            action_tmp.payloadHeader_.PedalTag = PedalID;
            action_tmp.payloadHeader_.version = (byte)Constants.pedalConfigPayload_version;
            action_tmp.payloadHeader_.payloadType = (byte)Constants.pedalActionPayload_type;
            byte[] newBuffer;
            unsafe
            {
                DAP_action_st* v = &action_tmp;
                byte* p = (byte*)v;
                action_tmp.payloadFooter_.checkSum = checksumCalc(p, sizeof(payloadHeader) + sizeof(payloadPedalAction));
                newBuffer = getBytes_Action(action_tmp);
            }

            try
            {
                if (BridgeHidService.IsConnected)
                {
                    SendPedalActionHid(newBuffer, PedalID, IsRegularEffectAction(action_tmp));
                }
                else
                {
                    if (ESPsync_serialPort.IsOpen)
                    {
                        ESPsync_serialPort.DiscardInBuffer();
                        ESPsync_serialPort.DiscardOutBuffer();
                        ESPsync_serialPort.Write(newBuffer, 0, newBuffer.Length);
                    }
                }

            }
            catch (Exception caughtEx)
            {
                string errorMessage = caughtEx.Message;
                SimHub.Logging.Current.Error("FFB_Pedal_Action_Sending_Wireless_error:" + errorMessage);
            }

        }

        public void SendConfig(DAP_config_st tmp, byte PedalIDX)
        {
            byte[] newBuffer;
            unsafe
            {
                tmp.payloadHeader_.PedalTag = PedalIDX;
                tmp.payloadHeader_.payloadType = (byte)Constants.pedalConfigPayload_type;
                tmp.payloadHeader_.version = (byte)Constants.pedalConfigPayload_version;
                tmp.payloadFooter_.enfOfFrame0_u8 = ENDOFFRAMCHAR[0];
                tmp.payloadFooter_.enfOfFrame1_u8 = ENDOFFRAMCHAR[1];
                tmp.payloadHeader_.startOfFrame0_u8 = STARTOFFRAMCHAR[0];
                tmp.payloadHeader_.startOfFrame1_u8 = STARTOFFRAMCHAR[1];
                tmp.payloadPedalConfig_.pedal_type = PedalIDX;

                DAP_config_st* v = &tmp;
                byte* p = (byte*)v;
                tmp.payloadFooter_.checkSum = checksumCalc(p, sizeof(payloadHeader) + sizeof(payloadPedalConfig));

                newBuffer = getBytesConfig(tmp);
            }
            if (Settings.Pedal_ESPNow_Sync_flag[PedalIDX])
            {
                try
                {
                    if (BridgeHidService.IsConnected)
                    {
                        // Configs are sent once (e.g. rudder enable). A lost config leaves the pedal running
                        // with the wrong parameters, so use the reliable (retrying) transfer.
                        Task.Run(async () =>
                        {
                            if (await BridgeHidService.SendLargeDataAsync(newBuffer, reliable: true) && PedalIDX < _calculations.PedalHidTxCount.Length)
                            {
                                Interlocked.Increment(ref _calculations.PedalHidTxCount[PedalIDX]);
                            }
                        });
                    }
                    else
                    {
                        if (ESPsync_serialPort.IsOpen)
                        {
                            ESPsync_serialPort.DiscardInBuffer();
                            ESPsync_serialPort.DiscardOutBuffer();
                            // send data
                            ESPsync_serialPort.Write(newBuffer, 0, newBuffer.Length);
                        }

                    }
                    //Plugin._serialPort[indexOfSelectedPedal_u].Write("\n");
                }
                catch (Exception caughtEx)
                {
                    string errorMessage = caughtEx.Message;
                    SimHub.Logging.Current.Error("FFB_Pedal_Config_Sending_error:" + errorMessage);
                }

            }
            else
            {
                if (_serialPort[PedalIDX].IsOpen)
                {

                    // clear inbuffer 
                    _serialPort[PedalIDX].DiscardInBuffer();
                    _serialPort[PedalIDX].DiscardOutBuffer();
                    // send data
                    _serialPort[PedalIDX].Write(newBuffer, 0, newBuffer.Length);
                }
            }
        }

        unsafe public void SendConfigWithoutSaveToEEPROM(DAP_config_st tmp, byte PedalIDX)
        {
            tmp.payloadHeader_.storeToEeprom = 0;
            tmp.payloadHeader_.PedalTag = PedalIDX;
            tmp.payloadHeader_.payloadType = (byte)Constants.pedalConfigPayload_type;
            tmp.payloadHeader_.version = (byte)Constants.pedalConfigPayload_version;
            tmp.payloadFooter_.enfOfFrame0_u8 = ENDOFFRAMCHAR[0];
            tmp.payloadFooter_.enfOfFrame1_u8 = ENDOFFRAMCHAR[1];
            tmp.payloadHeader_.startOfFrame0_u8 = STARTOFFRAMCHAR[0];
            tmp.payloadHeader_.startOfFrame1_u8 = STARTOFFRAMCHAR[1];
            tmp.payloadPedalConfig_.pedal_type = PedalIDX;
            DAP_config_st* v = &tmp;
            byte* p = (byte*)v;
            tmp.payloadFooter_.checkSum = checksumCalc(p, sizeof(payloadHeader) + sizeof(payloadPedalConfig));
            bool wirelessUpdate = false;
            bool serialUpdate = false;
            if (_calculations.pedalWirelessStatus[PedalIDX] == WirelessConnectStateEnum.PEDAL_WIRELESS_IS_READY)
            {
                wirelessUpdate = true;
            }
            if (!wirelessUpdate && _calculations.pedalSerialStatus[PedalIDX] == ConnectStateEnum.PEDAL_IS_READY)
            {
                serialUpdate = true;
            }
            if (serialUpdate || wirelessUpdate || Rudder_status || _calculations.Rudder_status) SendConfig(tmp, PedalIDX);
        }
        public void SendBridgeWirelessSyncConfig()
        {
            try
            {
                DAP_bridge_state_st tmp = new DAP_bridge_state_st();
                tmp.payloadBridgeState_.Bridge_action = (byte)bridgeAction.BRIDGE_ACTION_SET_PEDAL_WIRELESS_SYNC;
                tmp.payloadBridgeState_.unassignedPedalCount = 0;
                tmp.payloadBridgeState_.Pedal_availability_0 = (byte)(Settings.Pedal_ESPNow_Sync_flag[0] ? 1 : 0);
                tmp.payloadBridgeState_.Pedal_availability_1 = (byte)(Settings.Pedal_ESPNow_Sync_flag[1] ? 1 : 0);
                tmp.payloadBridgeState_.Pedal_availability_2 = (byte)(Settings.Pedal_ESPNow_Sync_flag[2] ? 1 : 0);
                SendBridgeAction(tmp);
            }
            catch { }
        }

        public void SendBridgeAction(DAP_bridge_state_st tmp)
        {
            int length;
            tmp.payLoadHeader_.version = (byte)Constants.pedalConfigPayload_version;
            tmp.payLoadHeader_.payloadType = (byte)Constants.bridgeStatePayloadType;
            tmp.payLoadHeader_.PedalTag = (byte)99;
            tmp.payloadFooter_.enfOfFrame0_u8 = ENDOFFRAMCHAR[0];
            tmp.payloadFooter_.enfOfFrame1_u8 = ENDOFFRAMCHAR[1];
            tmp.payLoadHeader_.startOfFrame0_u8 = STARTOFFRAMCHAR[0];
            tmp.payLoadHeader_.startOfFrame1_u8 = STARTOFFRAMCHAR[1];
            if (tmp.payloadBridgeState_.Bridge_action != (byte)bridgeAction.BRIDGE_ACTION_SET_PEDAL_WIRELESS_SYNC)
            {
                tmp.payloadBridgeState_.unassignedPedalCount = 0;
                tmp.payloadBridgeState_.Pedal_availability_0 = 0;
                tmp.payloadBridgeState_.Pedal_availability_1 = 0;
                tmp.payloadBridgeState_.Pedal_availability_2 = 0;
            }


            byte[] newBuffer_2;
            unsafe
            {
                DAP_bridge_state_st* v_2 = &tmp;
                byte* p_2 = (byte*)v_2;
                tmp.payloadFooter_.checkSum = checksumCalc(p_2, sizeof(payloadHeader) + sizeof(payloadBridgeState));
            }
            newBuffer_2 = getBytes_Bridge(tmp);
            try
            {
                if (BridgeHidService.IsConnected)
                {
                    Task.Run(() => BridgeHidService.SendLargeDataAsync(newBuffer_2));
                }
                else
                {
                    if (ESPsync_serialPort.IsOpen)
                    {
                        // clear inbuffer 
                        ESPsync_serialPort.DiscardInBuffer();
                        // send query command
                        ESPsync_serialPort.Write(newBuffer_2, 0, newBuffer_2.Length);
                    }

                }

            }
            catch (Exception caughtEx)
            {
                string errorMessage = caughtEx.Message;
                wpfHandle.TextBox2.Text = errorMessage;
            }

        }

        public void SendOTAActionPedal(DAP_action_ota_st tmp, byte deviceID)
        {
            int length;
            tmp.payloadHeader_.PedalTag = deviceID;
            // the pedal's ESP-NOW receiver drops OTA packets whose header version mismatches
            tmp.payloadHeader_.version = (byte)Constants.pedalConfigPayload_version;
            byte[] newBuffer_2;
            unsafe
            {
                DAP_action_ota_st* v_2 = &tmp;
                byte* p_2 = (byte*)v_2;
                tmp.payloadFooter_.checkSum = checksumCalc(p_2, sizeof(payloadHeader) + sizeof(payloadOtaInfo));
            }
            newBuffer_2 = getBytes_Action_Ota(tmp);
            try
            {
                if ((BridgeHidService.IsConnected || ESPsync_serialPort.IsOpen) && Settings.Pedal_ESPNow_Sync_flag[deviceID])
                {
                    if (BridgeHidService.IsConnected)
                    {
                        Task.Run(async () =>
                        {
                            if (await BridgeHidService.SendLargeDataAsync(newBuffer_2) && deviceID < _calculations.PedalHidTxCount.Length)
                            {
                                Interlocked.Increment(ref _calculations.PedalHidTxCount[deviceID]);
                            }
                        });
                    }
                    else if (ESPsync_serialPort.IsOpen)
                    {
                        ESPsync_serialPort.DiscardInBuffer();
                        ESPsync_serialPort.Write(newBuffer_2, 0, newBuffer_2.Length);
                    }
                }
                else
                {
                    if (_serialPort[deviceID].IsOpen && deviceID != 99)
                    {
                        // clear inbuffer 
                        _serialPort[deviceID].DiscardInBuffer();
                        // send query command
                        _serialPort[deviceID].Write(newBuffer_2, 0, newBuffer_2.Length);
                    }
                }

            }
            catch (Exception caughtEx)
            {
                string errorMessage = caughtEx.Message;
                wpfHandle.TextBox2.Text = errorMessage;
            }

        }
        public void SendOTAActionBridge(DAP_action_ota_st tmp)
        {
            int length;
            tmp.payloadHeader_.version = (byte)Constants.pedalConfigPayload_version;
            byte[] newBuffer_2;
            unsafe
            {
                DAP_action_ota_st* v_2 = &tmp;
                byte* p_2 = (byte*)v_2;
                tmp.payloadFooter_.checkSum = checksumCalc(p_2, sizeof(payloadHeader) + sizeof(payloadOtaInfo));
            }
            newBuffer_2 = getBytes_Action_Ota(tmp);
            try
            {
                if (BridgeHidService.IsConnected)
                {
                    Task.Run(() => BridgeHidService.SendLargeDataAsync(newBuffer_2));
                }
                else
                {
                    if (ESPsync_serialPort.IsOpen)
                    {
                        // clear inbuffer 
                        ESPsync_serialPort.DiscardInBuffer();
                        // send query command
                        ESPsync_serialPort.Write(newBuffer_2, 0, newBuffer_2.Length);
                    }
                }

            }
            catch (Exception caughtEx)
            {
                string errorMessage = caughtEx.Message;
                wpfHandle.TextBox2.Text = errorMessage;
            }

        }
    }
}
