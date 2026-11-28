using System;
using System.Collections.Generic;
using System.IO.Ports;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace DiyFfbPedal
{
    public partial class DIYFFBPedalControlUI : System.Windows.Controls.UserControl
    {
        private uint count_timmer_count = 0;
        private WirelessConnectStateEnum[] pedalWirelessStatusLast = new WirelessConnectStateEnum[3] { WirelessConnectStateEnum.PEDAL_DISCONNECT, WirelessConnectStateEnum.PEDAL_DISCONNECT, WirelessConnectStateEnum.PEDAL_DISCONNECT };
        private ConnectStateEnum[] pedalSerialStatusLast = new ConnectStateEnum[3] { ConnectStateEnum.PEDAL_DISCONNECT, ConnectStateEnum.PEDAL_DISCONNECT, ConnectStateEnum.PEDAL_DISCONNECT };
        private DateTime lastBridgeWirelessSyncResend = DateTime.MinValue;
        private DateTime _lastHidRateSampleUtc = DateTime.UtcNow;
        public void connection_timmer_tick(object sender, EventArgs e)
        {
            if (Plugin?.BridgeHidService != null && Plugin._calculations != null)
            {
                DateTime nowUtc = DateTime.UtcNow;
                double elapsedSec = (nowUtc - _lastHidRateSampleUtc).TotalSeconds;
                if (elapsedSec >= 0.2)
                {
                    Plugin.BridgeHidService.TakeIoCounts(out long rxCount, out long txCount);
                    Plugin._calculations.HidRxRateHz = (int)Math.Round(rxCount / elapsedSec);
                    Plugin._calculations.HidTxRateHz = (int)Math.Round(txCount / elapsedSec);
                    for (int i = 0; i < 3; i++)
                    {
                        long pRx = System.Threading.Interlocked.Exchange(ref Plugin._calculations.PedalHidRxCount[i], 0);
                        long pTx = System.Threading.Interlocked.Exchange(ref Plugin._calculations.PedalHidTxCount[i], 0);
                        Plugin._calculations.PedalHidRxRateHz[i] = (int)Math.Round(pRx / elapsedSec);
                        Plugin._calculations.PedalHidTxRateHz[i] = (int)Math.Round(pTx / elapsedSec);
                    }
                    _lastHidRateSampleUtc = nowUtc;
                    SystemInfo?.RefreshUI();
                }
            }
            //simhub action for debug
            Simhub_action_update();

            // The bridge drops all traffic from a pedal whose wireless-sync flag it
            // holds as off, and only learns the flags on a settings change or HID
            // connect - a lost update leaves the pedal invisible until the user
            // toggles something. Re-assert them while any enabled pedal isn't ready.
            bool bridgeLinkUp = Plugin.BridgeHidService.IsConnected || Plugin.ESPsync_serialPort.IsOpen;
            bool anyEnabledPedalNotReady = false;
            for (int i = 0; i < 3; i++)
            {
                if (Plugin.Settings.Pedal_ESPNow_Sync_flag[i] &&
                    Plugin._calculations.pedalWirelessStatus[i] != WirelessConnectStateEnum.PEDAL_WIRELESS_IS_READY)
                {
                    anyEnabledPedalNotReady = true;
                }
            }
            if (bridgeLinkUp && anyEnabledPedalNotReady &&
                (DateTime.Now - lastBridgeWirelessSyncResend).TotalMilliseconds > 2000)
            {
                lastBridgeWirelessSyncResend = DateTime.Now;
                Plugin.SendBridgeWirelessSyncConfig();
            }


            for (uint pedalIdx = 0; pedalIdx < 3; pedalIdx++)
            {
                if (Plugin._calculations.pedalWirelessStatus[pedalIdx] == WirelessConnectStateEnum.PEDAL_GET_BASIC_PACKETS_OVER_ESPNOW)
                {
                    Reading_config_auto_wireless(pedalIdx);
                    
                }
                if (Plugin._calculations.pedalSerialStatus[pedalIdx] == ConnectStateEnum.PEDAL_GET_BASIC_PACKETS && !Plugin.Settings.Pedal_ESPNow_Sync_flag[pedalIdx])
                {
                    Reading_config_auto(pedalIdx);
                    
                }
                
                
            }




            count_timmer_count++;
            if (count_timmer_count > 1)
            {
                
                if (Plugin.BridgeHidService.IsConnected)
                {
                    if ((Plugin._calculations.bridgeConnectionStatus == BridgeConnectStateEnum.BRIDGE_DISCONNECT))
                    {
                        Plugin._calculations.bridgeConnectionStatus = BridgeConnectStateEnum.BRIDGE_ENTRY_CONNECT;
                        for (uint i = 0; i < 3; i++)
                        {
                            if (Plugin.Settings.Pedal_ESPNow_Sync_flag[i] && Plugin._calculations.pedalWirelessStatus[(uint)i] == WirelessConnectStateEnum.PEDAL_DISCONNECT)
                            {
                                Plugin._calculations.pedalWirelessStatus[(uint)i] = WirelessConnectStateEnum.PEDAL_BRIDGE_ENTRY_CONNECT;
                            }

                        }
                        Plugin.SendBridgeWirelessSyncConfig();
                        //ToastNotification("Pedal Wireless Bridge", "Connection initialized");
                        //updateTheGuiFromConfig();
                    }

                }
                
                
                if (Plugin.Settings.IsBridgeAutoConnect)
                {

                    if (Plugin.PortExists(Plugin.Settings.ESPNow_port))
                    {
                        if (OpenBridgeSerialConnection())
                        {
                            if (!Plugin.BridgeHidService.IsConnected)
                            {
                                Plugin._calculations.bridgeConnectionStatus = BridgeConnectStateEnum.BRIDGE_ENTRY_CONNECT;
                                for (uint i = 0; i < 3; i++)
                                {
                                    if (Plugin._calculations.pedalWirelessStatus[(uint)i] == WirelessConnectStateEnum.PEDAL_DISCONNECT)
                                    {
                                        Plugin._calculations.pedalWirelessStatus[(uint)i] = WirelessConnectStateEnum.PEDAL_BRIDGE_ENTRY_CONNECT;
                                    }

                                }
                                ToastNotification("Pedal Wireless Bridge", "Connection initialized");
                                updateTheGuiFromConfig();
                            }
                            

                            btn_connect_espnow_port.Content = "Disconnect";

                        }
                    }
                    else
                    {
                        /*
                        if (Plugin.Sync_esp_connection_flag)
                        {
                            Plugin.Sync_esp_connection_flag = false;
                        }
                        */


                        if (ESP_host_serial_timer != null)
                        {
                            ESP_host_serial_timer.Stop();
                            ESP_host_serial_timer.Dispose();

                        }
                        btn_connect_espnow_port.Content = "Connect";
                        if (Plugin._calculations.bridgeConnectionStatus != BridgeConnectStateEnum.BRIDGE_DISCONNECT)
                        {
                            updateTheGuiFromConfig();
                            Plugin._calculations.bridgeConnectionStatus = BridgeConnectStateEnum.BRIDGE_DISCONNECT;
                            for (int i = 0; i < 3; i++) Plugin._calculations.pedalWirelessStatus[i] = WirelessConnectStateEnum.PEDAL_DISCONNECT;

                        }
                    }

                }

                for (uint pedalIdx = 0; pedalIdx < 3; pedalIdx++)
                {
                    if (Plugin.Settings.auto_connect_flag[pedalIdx] == 1)
                    {

                        if (Plugin.Settings.connect_flag[pedalIdx] == 1)
                        {
                            if (Plugin.PortExists(Plugin._serialPort[pedalIdx].PortName))
                            {
                                if (Plugin._serialPort[pedalIdx].IsOpen == false)
                                {
                                    //UpdateSerialPortList_click();
                                    openSerialAndAddReadCallback(pedalIdx);
                                    /*
                                    System.Threading.Thread.Sleep(200);
                                    if (Serial_connect_status[pedalIdx])
                                    {
                                        if (Plugin.Settings.reading_config == 1)
                                        {
                                            Reading_config_auto(pedalIdx);
                                        }
                                        System.Threading.Thread.Sleep(100);
                                        //add toast notificaiton
                                        switch (pedalIdx)
                                        {
                                            case 0:
                                                Toast_tmp = "Clutch Pedal:" + Plugin.Settings.autoconnectComPortNames[pedalIdx];
                                                break;
                                            case 1:
                                                Toast_tmp = "Brake Pedal:" + Plugin.Settings.autoconnectComPortNames[pedalIdx];
                                                break;
                                            case 2:
                                                Toast_tmp = "Throttle Pedal:" + Plugin.Settings.autoconnectComPortNames[pedalIdx];
                                                break;
                                        }
                                        Toast_tmp = PedalConstStrings.PedalID[pedalIdx] + " Connected";
                                        ToastNotification(Toast_tmp, "Connected");
                                        updateTheGuiFromConfig();
                                        //System.Threading.Thread.Sleep(2000);
                                        //ToastNotificationManager.History.Clear("FFB Pedal Dashboard");
                                    }
                                    */



                                }
                            }
                            else
                            {
                                Plugin.connectSerialPort[pedalIdx] = false;
                                Plugin.Settings.connect_status[pedalIdx] = 0;
                                Plugin._calculations.ServoStatus[pedalIdx] = 0;
                                updateTheGuiFromConfig();
                            }




                        }
                    }
                }
            }
            if (count_timmer_count > 200)
            {
                count_timmer_count = 2;
            }
            // game config auto switch
            for (int i = 0; i < 3; i++)
            {
                if (Plugin.ProfileServicePlugin.GamePofileConfigChange_b[i]
                    && (Plugin._calculations.pedalWirelessStatus[i] == WirelessConnectStateEnum.PEDAL_WIRELESS_IS_READY ||
                    Plugin._calculations.pedalSerialStatus[i] == ConnectStateEnum.PEDAL_IS_READY))
                {
                    Plugin.SendConfigWithoutSaveToEEPROM(Plugin.ProfileServicePlugin.ConfigBuffer[i], (byte)i);
                    dap_config_st[i] = Plugin.ProfileServicePlugin.ConfigBuffer[i];
                    var matchedConfig = Plugin.ConfigService.ConfigList.FirstOrDefault(item => item.FullPath == Plugin.ProfileServicePlugin.GameConfigPathBuffer[i]);
                    if (matchedConfig != null)
                    {
                        Plugin._calculations.ConfigEditing[i] = matchedConfig.FileName;
                    }
                    Plugin.ProfileServicePlugin.GamePofileConfigChange_b[i] = false;
                }
            }


            updateTheGuiFromConfig();
            string tmpPedalStatusChange = "";
            bool pedalConnectedToast = false;
            
            for (int i = 0; i < 3; i++)
            {
                if (pedalWirelessStatusLast[i] != WirelessConnectStateEnum.PEDAL_WIRELESS_IS_READY && Plugin._calculations.pedalWirelessStatus[i] == WirelessConnectStateEnum.PEDAL_WIRELESS_IS_READY)
                {
                    pedalConnectedToast = true;
                    tmpPedalStatusChange += PedalConstStrings.PedalID[i] + " ";
                }
                if (pedalSerialStatusLast[i] != ConnectStateEnum.PEDAL_IS_READY && Plugin._calculations.pedalSerialStatus[i] == ConnectStateEnum.PEDAL_IS_READY)
                {
                    pedalConnectedToast = true;
                    tmpPedalStatusChange += PedalConstStrings.PedalID[i] + " ";
                }
            }
            if (pedalConnectedToast)
            {
                tmpPedalStatusChange += "Connected";
                ToastNotification("Pedal connection status", tmpPedalStatusChange);
            }
            tmpPedalStatusChange = "";
            pedalConnectedToast = false;
            for (int i = 0; i < 3; i++)
            {    
                if (pedalSerialStatusLast[i] == ConnectStateEnum.PEDAL_IS_READY && Plugin._calculations.pedalSerialStatus[i] == ConnectStateEnum.PEDAL_DISCONNECT)
                {
                    pedalConnectedToast = true;
                    tmpPedalStatusChange += PedalConstStrings.PedalID[i] + " ";
                }
                pedalWirelessStatusLast[i] = Plugin._calculations.pedalWirelessStatus[i];
                pedalSerialStatusLast[i] = Plugin._calculations.pedalSerialStatus[i];
            }
            if (pedalConnectedToast)
            {
                tmpPedalStatusChange += "Disconnected";
                ToastNotification("Pedal connection status", tmpPedalStatusChange);
            }



            TimeSpan diff_bridge = DateTime.Now - Plugin._calculations.bridgeConnetionlastTime;
            if (diff_bridge.TotalMilliseconds > BridgeDisconnectTimeOutInMs && Plugin._calculations.bridgeConnectionStatus == BridgeConnectStateEnum.BRIDGE_IS_READY)
            {
                if (Plugin.PortExists(Plugin.ESPsync_serialPort.PortName))
                {
                    Plugin._calculations.bridgeConnectionStatus = BridgeConnectStateEnum.BRIDGE_ENTRY_CONNECT;
                    for (int i = 0; i < 3; i++)
                    {
                        if (Plugin.Settings.Pedal_ESPNow_Sync_flag[i])
                        {
                            Plugin._calculations.pedalWirelessStatus[i] = WirelessConnectStateEnum.PEDAL_BRIDGE_ENTRY_CONNECT;
                        }
                        else
                        {
                            Plugin._calculations.pedalWirelessStatus[i] = WirelessConnectStateEnum.PEDAL_DISCONNECT;
                        }
                    }
                }
                else
                {
                    Plugin._calculations.bridgeConnectionStatus = BridgeConnectStateEnum.BRIDGE_DISCONNECT;
                    for (int i = 0; i < 3; i++)
                    {
                        Plugin._calculations.pedalWirelessStatus[i] = WirelessConnectStateEnum.PEDAL_DISCONNECT;
                    }

                }
                updateTheGuiFromConfig();

                ToastNotification("Wireless Connection", "Bridge disconnected");

            }
            bool toastPedalStatusChange = false;
            string tmpStringPedalStatusChange = "";
            for (int i = 0; i < 3; i++)
            {

                if (Plugin._calculations.pedalWirelessStatus[i] == WirelessConnectStateEnum.PEDAL_WIRELESS_IS_READY)
                {
                    TimeSpan diff = DateTime.Now - Plugin._calculations.pedalWirelessConnetionlastTime[i];
                    if (diff.TotalMilliseconds > 1000)
                    {
                        if (Plugin._calculations.bridgeConnectionStatus == BridgeConnectStateEnum.BRIDGE_IS_READY || Plugin.PortExists(Plugin.ESPsync_serialPort.PortName))
                        {
                            Plugin._calculations.pedalWirelessStatus[i] = WirelessConnectStateEnum.PEDAL_BRIDGE_ENTRY_CONNECT;
                        }
                        else
                        {
                            Plugin._calculations.pedalWirelessStatus[i] = WirelessConnectStateEnum.PEDAL_DISCONNECT;
                        }
                        toastPedalStatusChange = true;
                        tmpStringPedalStatusChange += PedalConstStrings.PedalID[i] + " ";

                    }
                }
            }
            //prevent config read be sent back to pedal
            for (int i = 0; i < 3; i++)
            {
                TimeSpan diff_configPreviewLock = DateTime.Now - Plugin._calculations.configPreviewLockLast[i];
                if (diff_configPreviewLock.TotalMilliseconds > 500 && Plugin._calculations.configPreviewLock[i])
                {
                    Plugin._calculations.configPreviewLock[i] = false;
                }
            }
 

            if (toastPedalStatusChange)
            {
                updateTheGuiFromConfig();
                tmpStringPedalStatusChange += "disconnected";
                ToastNotification("Wireless Connection", tmpStringPedalStatusChange);
            }

        }
    }
}
