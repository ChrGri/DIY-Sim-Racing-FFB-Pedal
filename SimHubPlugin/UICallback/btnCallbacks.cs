using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Ports;
using System.Linq;
using System.Media;
using System.Net.Http;
using System.Reflection;
using System.Runtime.Serialization.Json;
using System.Security.Policy;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Forms;
using DiyFfbPedal.UIFunction;
using static DiyFfbPedal.DIY_FFB_Pedal;
using MessageBox = System.Windows.MessageBox;

namespace DiyFfbPedal
{
    public partial class DIYFFBPedalControlUI : System.Windows.Controls.UserControl
    {
        unsafe public void ReadConfigFromPedal_click(object sender, RoutedEventArgs e)
        {
            Reading_config_auto(indexOfSelectedPedal_u);
        }
        unsafe private void btn_Bridge_boot_restart_Click(object sender, RoutedEventArgs e)
        {
            DAP_bridge_state_st tmp_2;
            int length;
            tmp_2.payLoadHeader_.version = (byte)Constants.pedalConfigPayload_version;
            tmp_2.payLoadHeader_.payloadType = (byte)Constants.bridgeStatePayloadType;
            tmp_2.payLoadHeader_.PedalTag = (byte)indexOfSelectedPedal_u;
            tmp_2.payloadFooter_.enfOfFrame0_u8 = ENDOFFRAMCHAR[0];
            tmp_2.payloadFooter_.enfOfFrame1_u8 = ENDOFFRAMCHAR[1];
            tmp_2.payLoadHeader_.startOfFrame0_u8 = STARTOFFRAMCHAR[0];
            tmp_2.payLoadHeader_.startOfFrame1_u8 = STARTOFFRAMCHAR[1];
            tmp_2.payloadBridgeState_.unassignedPedalCount = 0;
            tmp_2.payloadBridgeState_.Pedal_availability_0 = 0;
            tmp_2.payloadBridgeState_.Pedal_availability_1 = 0;
            tmp_2.payloadBridgeState_.Pedal_availability_2 = 0;
            tmp_2.payloadBridgeState_.Bridge_action = (byte)bridgeAction.BRIDGE_ACTION_DOWNLOAD_MODE; //restart bridge into boot mode
            DAP_bridge_state_st* v_2 = &tmp_2;
            byte* p_2 = (byte*)v_2;
            tmp_2.payloadFooter_.checkSum = Plugin.checksumCalc(p_2, sizeof(payloadHeader) + sizeof(payloadBridgeState));
            length = sizeof(DAP_bridge_state_st);
            byte[] newBuffer_2 = new byte[length];
            newBuffer_2 = Plugin.getBytes_Bridge(tmp_2);
            if (Plugin.ESPsync_serialPort.IsOpen)
            {
                try
                {
                    // clear inbuffer 
                    Plugin.ESPsync_serialPort.DiscardInBuffer();
                    // send query command
                    Plugin.ESPsync_serialPort.Write(newBuffer_2, 0, newBuffer_2.Length);
                }
                catch (Exception caughtEx)
                {
                    string errorMessage = caughtEx.Message;
                    TextBox2.Text = errorMessage;
                }
            }
        }

        unsafe private void btn_Bridge_OTA_Click(object sender, RoutedEventArgs e)
        {
            // Status-Flags für das Update zurücksetzen
            Plugin._calculations.IsOtaUploadFromPlatformIO = false;

            // Öffnet das neue OTA-Flasher Fenster und übergibt die Plugin-Referenz
            var otaWindow = new DiyFfbPedal.UIFunction.OtaFlasherWindow(Plugin);
            otaWindow.ShowDialog();
        }
        /*
        unsafe private void btn_Bridge_OTA_Click(object sender, RoutedEventArgs e)
        {
            UpdateSettingWindow sideWindow = new UpdateSettingWindow(Plugin.Settings, Plugin._calculations);
            double screenWidth = SystemParameters.PrimaryScreenWidth;
            double screenHeight = SystemParameters.PrimaryScreenHeight;
            sideWindow.Left = screenWidth / 2 - sideWindow.Width / 2;
            sideWindow.Top = screenHeight / 2 - sideWindow.Height / 2;
            if (sideWindow.ShowDialog() == true)
            {
                DAP_action_ota_st tmp_2 = default;
                int length;
                string SSID = Plugin.Settings.SSID_string;
                string PASS = Plugin.Settings.PASS_string;
                bool SSID_PASS_check = true;
                tmp_2.payloadOtaInfo_.mode_select = 0;
                if (Plugin._calculations.ForceUpdate_b == true)
                {
                    tmp_2.payloadOtaInfo_.ota_action = 1;
                }
                if (SSID.Length > 64 || PASS.Length > 64)
                {
                    SSID_PASS_check = false;
                    String MSG_tmp;
                    MSG_tmp = "ERROR! SSID or Password length larger than 64 bytes";
                    System.Windows.MessageBox.Show(MSG_tmp, "Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                }

                if (SSID_PASS_check)
                {
                    tmp_2.payloadOtaInfo_.SSID_Length = (byte)SSID.Length;
                    tmp_2.payloadOtaInfo_.PASS_Length = (byte)PASS.Length;
                    tmp_2.payloadOtaInfo_.device_ID = 99;
                    tmp_2.payloadHeader_.payloadType = (Byte)Constants.OtaPayloadType;
                    tmp_2.payloadFooter_.enfOfFrame0_u8 = ENDOFFRAMCHAR[0];
                    tmp_2.payloadFooter_.enfOfFrame1_u8 = ENDOFFRAMCHAR[1];
                    tmp_2.payloadHeader_.startOfFrame0_u8 = STARTOFFRAMCHAR[0];
                    tmp_2.payloadHeader_.startOfFrame1_u8 = STARTOFFRAMCHAR[1];
                    byte[] array_ssid = Encoding.ASCII.GetBytes(SSID);
                    for (int i = 0; i < SSID.Length; i++)
                    {
                        tmp_2.payloadOtaInfo_.WIFI_SSID[i] = array_ssid[i];
                    }
                    byte[] array_pass = Encoding.ASCII.GetBytes(PASS);
                    for (int i = 0; i < PASS.Length; i++)
                    {
                        tmp_2.payloadOtaInfo_.WIFI_PASS[i] = array_pass[i];
                    }
                    if (Plugin.ESPsync_serialPort.IsOpen)  Plugin.SendOTAActionBridge(tmp_2);
                    
                }
            }
            

        }
        */

        private async void btn_OnlineProfile_Click(object sender, RoutedEventArgs e)
        {
            System.Windows.MessageBox.Show("Please make sure you already set the correct Pedal kinematics and Pedal start position(min pos)", "Warning", MessageBoxButton.OK, MessageBoxImage.Warning);
            OnlineProfile sideWindow = new OnlineProfile();
            double screenWidth = SystemParameters.PrimaryScreenWidth;
            double screenHeight = SystemParameters.PrimaryScreenHeight;
            sideWindow.Left = screenWidth / 2 - sideWindow.Width / 2;
            sideWindow.Top = screenHeight / 2 - sideWindow.Height / 2;
            if (sideWindow.ShowDialog() == true)
            {

                string jsonUrl = "https://raw.githubusercontent.com/tcfshcrw/FFB_PEDAL_PROFILE/master/Profiles/" + sideWindow.SelectedFileName;

                try
                {
                    bool compatibleMode_150 = false;
                    bool compatibleMode_160 = false;
                    DAP_config_st tmp_config;
                    int version = 0;
                    byte[] compatibleForce = new byte[6];
                    tmp_config = await GetProfileDataAsync(jsonUrl);
                    if (tmp_config.payloadHeader_.version < 150)
                    {
                        compatibleMode_150 = true;
                        System.Windows.MessageBox.Show($"This config created in DAP{tmp_config.payloadHeader_.version}, compatible mode is on", "Error", MessageBoxButton.OK, MessageBoxImage.Warning);

                        try
                        {
                            string jsonString;
                            using (HttpClient client = new HttpClient())
                            {
                                jsonString = await client.GetStringAsync(jsonUrl);
                                //return JsonConvert.DeserializeObject<Profile_Online>(jsonString);
                            }
                            dynamic data = JsonConvert.DeserializeObject(jsonString);
                            version = (int)data["payloadHeader_"]["version"];

                            if (version < 150)
                            {
                                //MessageBox.Show($"This config is created in DAP{version}, Compatible Mode on");
                                compatibleMode_150 = true;
                                compatibleForce[0] = (byte)data["payloadPedalConfig_"]["relativeForce_p000"];
                                compatibleForce[1] = (byte)data["payloadPedalConfig_"]["relativeForce_p020"];
                                compatibleForce[2] = (byte)data["payloadPedalConfig_"]["relativeForce_p040"];
                                compatibleForce[3] = (byte)data["payloadPedalConfig_"]["relativeForce_p060"];
                                compatibleForce[4] = (byte)data["payloadPedalConfig_"]["relativeForce_p080"];
                                compatibleForce[5] = (byte)data["payloadPedalConfig_"]["relativeForce_p100"];
                            }

                        }
                        catch (Exception)
                        {

                        }
                    }
                    if (tmp_config.payloadHeader_.version < 160)
                    {
                        compatibleMode_160 = true;

                    }
                    float travel = (tmp_config.payloadPedalConfig_.pedalEndPosition - tmp_config.payloadPedalConfig_.pedalStartPosition) / 100.0f * (float)tmp_config.payloadPedalConfig_.lengthPedal_travel;
                    byte max_pos = (byte)(dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.pedalStartPosition + (travel / (float)dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.lengthPedal_travel * 100.0f));
                    if (max_pos > 95)
                    {
                        System.Windows.MessageBox.Show("Pedal max position calculation error(max position out of travel), please adjust Pedal min position.", "Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                    }
                    else
                    {
                        dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.maxForce = tmp_config.payloadPedalConfig_.maxForce;
                        dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.preloadForce = tmp_config.payloadPedalConfig_.preloadForce;
                        /*
                        dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce_p000 = tmp_config.payloadPedalConfig_.relativeForce_p000;
                        dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce_p020 = tmp_config.payloadPedalConfig_.relativeForce_p020;
                        dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce_p040 = tmp_config.payloadPedalConfig_.relativeForce_p040;
                        dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce_p060 = tmp_config.payloadPedalConfig_.relativeForce_p060;
                        dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce_p080 = tmp_config.payloadPedalConfig_.relativeForce_p080;
                        dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce_p100 = tmp_config.payloadPedalConfig_.relativeForce_p100;
                        */
                        dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.pedalEndPosition = max_pos;
                        dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.kf_modelNoise = tmp_config.payloadPedalConfig_.kf_modelNoise;
                        dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.kf_modelOrder = tmp_config.payloadPedalConfig_.kf_modelOrder;

                        if (tmp_config.payloadPedalConfig_.quantityOfControl < 6) tmp_config.payloadPedalConfig_.quantityOfControl = 6;
                        dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.quantityOfControl = tmp_config.payloadPedalConfig_.quantityOfControl;
                        dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce00 = tmp_config.payloadPedalConfig_.relativeForce00;
                        dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce01 = tmp_config.payloadPedalConfig_.relativeForce01;
                        dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce02 = tmp_config.payloadPedalConfig_.relativeForce02;
                        dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce03 = tmp_config.payloadPedalConfig_.relativeForce03;
                        dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce04 = tmp_config.payloadPedalConfig_.relativeForce04;
                        dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce05 = tmp_config.payloadPedalConfig_.relativeForce05;
                        dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce06 = tmp_config.payloadPedalConfig_.relativeForce06;
                        dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce07 = tmp_config.payloadPedalConfig_.relativeForce07;
                        dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce08 = tmp_config.payloadPedalConfig_.relativeForce08;
                        dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce09 = tmp_config.payloadPedalConfig_.relativeForce09;
                        dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce10 = tmp_config.payloadPedalConfig_.relativeForce10;

                        dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeTravel00 = tmp_config.payloadPedalConfig_.relativeTravel00;
                        dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeTravel01 = tmp_config.payloadPedalConfig_.relativeTravel01;
                        dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeTravel02 = tmp_config.payloadPedalConfig_.relativeTravel02;
                        dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeTravel03 = tmp_config.payloadPedalConfig_.relativeTravel03;
                        dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeTravel04 = tmp_config.payloadPedalConfig_.relativeTravel04;
                        dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeTravel05 = tmp_config.payloadPedalConfig_.relativeTravel05;
                        dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeTravel06 = tmp_config.payloadPedalConfig_.relativeTravel06;
                        dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeTravel07 = tmp_config.payloadPedalConfig_.relativeTravel07;
                        dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeTravel08 = tmp_config.payloadPedalConfig_.relativeTravel08;
                        dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeTravel09 = tmp_config.payloadPedalConfig_.relativeTravel09;
                        dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeTravel10 = tmp_config.payloadPedalConfig_.relativeTravel10;

                        if (compatibleMode_150)
                        {
                            //get old verison file, auto convert to new config
                            compatibleMode_150 = false;
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.quantityOfControl = 6;
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce00 = compatibleForce[0];
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce01 = compatibleForce[1];
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce02 = compatibleForce[2];
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce03 = compatibleForce[3];
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce04 = compatibleForce[4];
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce05 = compatibleForce[5];
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeTravel00 = 0;
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeTravel01 = 20;
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeTravel02 = 40;
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeTravel03 = 60;
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeTravel04 = 80;
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeTravel05 = 100;
                        }
                        if (compatibleMode_160)
                        {
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.virtualPedalMass_u8 = Plugin.DefaultConfig.payloadPedalConfig_.virtualPedalMass_u8;
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.virtualPedalDamping_u8 = Plugin.DefaultConfig.payloadPedalConfig_.virtualPedalDamping_u8;
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.endstopStiffness_kg_mm_u8 = Plugin.DefaultConfig.payloadPedalConfig_.endstopStiffness_kg_mm_u8;
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.endstopTravelRange_mm_u8 = Plugin.DefaultConfig.payloadPedalConfig_.endstopTravelRange_mm_u8;
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.dampingProgression_u8 = Plugin.DefaultConfig.payloadPedalConfig_.dampingProgression_u8;
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.coulombFrictionIn0p1N_u8 = Plugin.DefaultConfig.payloadPedalConfig_.coulombFrictionIn0p1N_u8;
                        }
                        else
                        {
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.virtualPedalMass_u8 = tmp_config.payloadPedalConfig_.virtualPedalMass_u8;
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.virtualPedalDamping_u8 = tmp_config.payloadPedalConfig_.virtualPedalDamping_u8;
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.endstopStiffness_kg_mm_u8 = tmp_config.payloadPedalConfig_.endstopStiffness_kg_mm_u8;
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.endstopTravelRange_mm_u8 = tmp_config.payloadPedalConfig_.endstopTravelRange_mm_u8;
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.dampingProgression_u8 = tmp_config.payloadPedalConfig_.dampingProgression_u8;
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.coulombFrictionIn0p1N_u8 = tmp_config.payloadPedalConfig_.coulombFrictionIn0p1N_u8;
                        }
                        updateTheGuiFromConfig();
                    }

                }
                catch (Exception ex)
                {
                    System.Windows.MessageBox.Show($"Error loading JSON: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Warning);

                }
            }
        }
        private void btn_SerialMonitorWindow_Click(object sender, RoutedEventArgs e)
        {
            if (_serial_monitor_window == null || !_serial_monitor_window.IsVisible)
            {

                if (Pedal_Log_warning_1st_show_b && Plugin._calculations.BridgeSerialConnectionStatus)
                {
                    System.Windows.MessageBox.Show("Please connect Pedal via USB to Simhub to get Logs");
                    Pedal_Log_warning_1st_show_b = false;
                }

                _serial_monitor_window = new SerialMonitor_Window(this); // Create a new side window
                double screenWidth = SystemParameters.PrimaryScreenWidth;
                double screenHeight = SystemParameters.PrimaryScreenHeight;
                _serial_monitor_window.Left = screenWidth / 2 - _serial_monitor_window.Width / 2;
                _serial_monitor_window.Top = screenHeight / 2 - _serial_monitor_window.Height / 2;
                _serial_monitor_window.Show(); // Show the side window

            }
        }


        unsafe private void btn_PedalBootMode_Click(object sender, RoutedEventArgs e)
        {
            System.Windows.MessageBox.Show("Pedal will restart into download mode, only support V4/V5/V6/pcba V2.x board. After restart, an Esp32S3 port will popup, you can flash from this port.");
            /*
            DAP_action_st tmp;
            tmp.payloadHeader_.version = (byte)Constants.pedalConfigPayload_version;
            tmp.payloadHeader_.payloadType = (byte)Constants.pedalActionPayload_type;
            tmp.payloadPedalAction_.system_action_u8 = (byte)PedalSystemAction.ESP_BOOT_INTO_DOWNLOAD_MODE;
            tmp.payloadHeader_.PedalTag = (byte)indexOfSelectedPedal_u;
            DAP_action_st* v = &tmp;
            tmp.payloadFooter_.enfOfFrame0_u8 = ENDOFFRAMCHAR[0];
            tmp.payloadFooter_.enfOfFrame1_u8 = ENDOFFRAMCHAR[1];
            tmp.payloadHeader_.startOfFrame0_u8 = STARTOFFRAMCHAR[0];
            tmp.payloadHeader_.startOfFrame1_u8 = STARTOFFRAMCHAR[1];
            byte* p = (byte*)v;
            tmp.payloadFooter_.checkSum = Plugin.checksumCalc(p, sizeof(payloadHeader) + sizeof(payloadPedalAction));
            Plugin.SendPedalAction(tmp, (byte)indexOfSelectedPedal_u);
            */
            DAP_action_ota_st tmp_st = default;
            tmp_st.payloadOtaInfo_.SSID_Length = (byte)1;
            tmp_st.payloadOtaInfo_.PASS_Length = (byte)1;
            tmp_st.payloadOtaInfo_.device_ID = (byte)indexOfSelectedPedal_u;
            tmp_st.payloadHeader_.payloadType = (Byte)Constants.OtaPayloadType;
            tmp_st.payloadFooter_.enfOfFrame0_u8 = ENDOFFRAMCHAR[0];
            tmp_st.payloadFooter_.enfOfFrame1_u8 = ENDOFFRAMCHAR[1];
            tmp_st.payloadHeader_.startOfFrame0_u8 = STARTOFFRAMCHAR[0];
            tmp_st.payloadHeader_.startOfFrame1_u8 = STARTOFFRAMCHAR[1];
            tmp_st.payloadOtaInfo_.ota_action = (byte)otaAction.OTA_ACTION_ESP_BOOT_INTO_DOWNLOAD_MODE;
            string timestamp = DateTime.Now.ToString("HH:mm:ss");
            TextBox_serialMonitor_bridge.Text += "[" + timestamp + "] SYSTEM: Restart " + PedalConstStrings.PedalID[indexOfSelectedPedal_u] + " into Download mode\n";
            Plugin.SendOTAActionPedal(tmp_st, (byte)indexOfSelectedPedal_u);


        }

        public void ConnectPedalSerial(int pedal, string port)
        {
            if (pedal < 0 || pedal > 2) return;
            if (!string.IsNullOrEmpty(port) && port != "NA")
            {
                Plugin.Settings.selectedComPortNames[pedal] = port;
                Plugin._serialPort[pedal].PortName = port;
            }
            Plugin.Settings.connect_flag[pedal] = 1;
            dap_config_st[pedal].payloadPedalConfig_.pedal_type = (byte)pedal;
            if (!Plugin._serialPort[pedal].IsOpen)
            {
                openSerialAndAddReadCallback((uint)pedal);
                if (Plugin._serialPort[pedal].IsOpen)
                {
                    Plugin.Settings.connect_status[pedal] = 1;
                    if (indexOfSelectedPedal_u == (uint)pedal)
                    {
                        ConnectToPedal.IsChecked = true;
                        btn_pedal_connect.Content = "Disconnect";
                    }
                }
            }
            updateTheGuiFromConfig();
        }

        public void DisconnectPedalSerial(int pedal)
        {
            if (pedal < 0 || pedal > 2) return;
            manualDisconnect_b = true;
            closeSerialAndStopReadCallback((uint)pedal);
            Plugin.connectSerialPort[pedal] = false;
            Plugin.Settings.connect_status[pedal] = 0;
            Plugin.Settings.connect_flag[pedal] = 0;
            if (indexOfSelectedPedal_u == (uint)pedal)
            {
                ConnectToPedal.IsChecked = false;
                btn_pedal_connect.Content = "Connect";
            }
            updateTheGuiFromConfig();
        }

        unsafe public void ConnectToPedal_click(object sender, RoutedEventArgs e)
        {

            Plugin.Settings.connect_flag[indexOfSelectedPedal_u] = 1;
            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.pedal_type = (byte)indexOfSelectedPedal_u;
            if (ConnectToPedal.IsChecked == false)
            {
                if (Plugin._serialPort[indexOfSelectedPedal_u].IsOpen == false)
                {
                    try
                    {
                        openSerialAndAddReadCallback(indexOfSelectedPedal_u);
                        //TextBox_debugOutput.Text = "Serialport open";
                        ConnectToPedal.IsChecked = true;
                        btn_pedal_connect.Content = "Disconnect";

                        // register a callback that is triggered when serial data is received
                        // see https://gist.github.com/mini-emmy/9617732
                        //Plugin._serialPort[indexOfSelectedPedal_u].DataReceived += new SerialDataReceivedEventHandler(sp_DataReceived);

                        System.Threading.Thread.Sleep(100);

                        Plugin.Settings.connect_status[indexOfSelectedPedal_u] = 1;

                    }
                    catch (Exception ex)
                    {
                        TextBox2.Text = ex.Message;
                        ConnectToPedal.IsChecked = false;
                    }

                }
                else
                {
                    manualDisconnect_b = true;
                    closeSerialAndStopReadCallback(indexOfSelectedPedal_u);

                    //Plugin._serialPort[indexOfSelectedPedal_u].DataReceived -= sp_DataReceived;

                    ConnectToPedal.IsChecked = false;
                    TextBox2.Text = "Serialport already open, close it";
                    Plugin.Settings.connect_status[indexOfSelectedPedal_u] = 0;
                    Plugin.Settings.connect_flag[indexOfSelectedPedal_u] = 0;
                    Plugin.connectSerialPort[indexOfSelectedPedal_u] = false;
                    btn_pedal_connect.Content = "Connect";

                    
                }
            }
            else
            {
                ConnectToPedal.IsChecked = false;
                manualDisconnect_b = true;
                closeSerialAndStopReadCallback(indexOfSelectedPedal_u);
                TextBox2.Text = "Serialport close";
                Plugin.connectSerialPort[indexOfSelectedPedal_u] = false;
                Plugin.Settings.connect_status[indexOfSelectedPedal_u] = 0;
                Plugin.Settings.connect_flag[indexOfSelectedPedal_u] = 0;
                btn_pedal_connect.Content = "Connect";

            }
            updateTheGuiFromConfig();
        }

        public void UpdateSerialPortList_click(object sender, RoutedEventArgs e)
        {
            UpdateSerialPortList_click();
        }

        unsafe private void RestartPedal_click(object sender, RoutedEventArgs e)
        {
            DAP_action_st tmp = default;
            tmp.payloadPedalAction_.system_action_u8 = (byte)PedalSystemAction.PEDAL_RESTART; //1=reset pedal position, 2 =restart esp.
            Plugin.SendPedalAction(tmp, (byte)indexOfSelectedPedal_u);

        }

        private void OpenButton_Click(object sender, EventArgs e)
        {
            using (System.Windows.Forms.OpenFileDialog openFileDialog = new System.Windows.Forms.OpenFileDialog())
            {
                openFileDialog.Title = "Datei auswählen";
                openFileDialog.Filter = "Configdateien (*.json)|*.json";
                string currentDirectory = Directory.GetCurrentDirectory();
                openFileDialog.InitialDirectory = currentDirectory + "\\PluginsData\\Common";
                bool compatibleMode = false;
                if (openFileDialog.ShowDialog() == DialogResult.OK)
                {
                    string content = (string)openFileDialog.FileName;
                    //TextBox_debugOutput.Text = content;

                    string filePath = openFileDialog.FileName;


                    #if false
                    if (false)
                    {
                        string text1 = System.IO.File.ReadAllText(filePath);
                        DataContractJsonSerializer deserializer = new DataContractJsonSerializer(typeof(DAP_config_st));
                        var ms = new MemoryStream(Encoding.UTF8.GetBytes(text1));
                        dap_config_st[indexOfSelectedPedal_u] = (DAP_config_st)deserializer.ReadObject(ms);
                    }
                    else
#endif
                    {
                        // https://learn.microsoft.com/en-us/dotnet/standard/serialization/system-text-json/deserialization


                        // c# code to iterate over all fields of struct and set values from json file

                        // Read the entire JSON file
                        string jsonString = File.ReadAllText(filePath);

                        // Parse all of the JSON.
                        //JsonNode forecastNode = JsonNode.Parse(jsonString);
                        dynamic data = JsonConvert.DeserializeObject(jsonString);
                        int version = 0;
                        byte[] compatibleForce = new byte[6];
                        try
                        {
                            version = (int)data["payloadHeader_"]["version"];
                            
                            if (version < 150)
                            {
                                MessageBox.Show($"This config is created in DAP{version}, Compatible Mode on");
                                compatibleMode = true;
                                compatibleForce[0]= (byte)data["payloadPedalConfig_"]["relativeForce_p000"];
                                compatibleForce[1] = (byte)data["payloadPedalConfig_"]["relativeForce_p020"];
                                compatibleForce[2] = (byte)data["payloadPedalConfig_"]["relativeForce_p040"];
                                compatibleForce[3] = (byte)data["payloadPedalConfig_"]["relativeForce_p060"];
                                compatibleForce[4] = (byte)data["payloadPedalConfig_"]["relativeForce_p080"];
                                compatibleForce[5] = (byte)data["payloadPedalConfig_"]["relativeForce_p100"];
                            }
                        }
                        catch (Exception)
                        {
                            
                        }


                        payloadPedalConfig payloadPedalConfig_fromJson_st = dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_;
                        //var s = default(payloadPedalConfig);
                        Object obj = payloadPedalConfig_fromJson_st;// s;



                        FieldInfo[] fi = payloadPedalConfig_fromJson_st.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance);

                        // Iterate over each field and print its name and value
                        foreach (var field in fi)
                        {

                            if (data["payloadPedalConfig_"][field.Name] != null)
                            //if (forecastNode["payloadPedalConfig_"][field.Name] != null)
                            {
                                try
                                {
                                    if (field.FieldType == typeof(float))
                                    {
                                        //float value = forecastNode["payloadPedalConfig_"][field.Name].GetValue<float>();
                                        float value = (float)data["payloadPedalConfig_"][field.Name];
                                        field.SetValue(obj, value);
                                    }

                                    if (field.FieldType == typeof(byte))
                                    {
                                        //byte value = forecastNode["payloadPedalConfig_"][field.Name].GetValue<byte>();
                                        byte value = (byte)data["payloadPedalConfig_"][field.Name];
                                        field.SetValue(obj, value);
                                    }

                                    if (field.FieldType == typeof(Int16))
                                    {
                                        //byte value = forecastNode["payloadPedalConfig_"][field.Name].GetValue<byte>();
                                        Int16 value = (Int16)data["payloadPedalConfig_"][field.Name];
                                        field.SetValue(obj, value);
                                    }


                                }
                                catch (Exception)
                                {

                                }

                            }
                        }

                        // set values in global structure
                        dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_ = (payloadPedalConfig)obj;// payloadPedalConfig_fromJson_st;
                        if (dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.spindlePitch_mmPerRev_u8 == 0)
                        {
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.spindlePitch_mmPerRev_u8 = 5;
                        }
                        if (dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.kf_modelNoise == 0)
                        {
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.kf_modelNoise = 5;
                        }
                        if (dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.pedal_type != indexOfSelectedPedal_u)
                        {
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.pedal_type = (byte)indexOfSelectedPedal_u;

                        }
                        if (dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.lengthPedal_a == 0)
                        {
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.lengthPedal_a = 205;
                        }
                        if (dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.lengthPedal_b == 0)
                        {
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.lengthPedal_b = 220;
                        }
                        if (dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.lengthPedal_d < 0)
                        {
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.lengthPedal_d = 60;
                        }
                        if (dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.lengthPedal_c_horizontal == 0)
                        {
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.lengthPedal_c_horizontal = 215;
                        }
                        if (dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.lengthPedal_c_vertical == 0)
                        {
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.lengthPedal_c_vertical = 60;
                        }
                        if (dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.lengthPedal_travel == 0)
                        {
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.lengthPedal_travel = 100;
                        }
                        if (dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.pedalStartPosition < 5)
                        {
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.pedalStartPosition = 5;
                        }
                        if (dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.pedalEndPosition > 95)
                        {
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.pedalEndPosition = 95;
                        }

                        if (compatibleMode)
                        {
                            //get old verison file, auto convert to new config
                            compatibleMode = false;
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.quantityOfControl = 6;
                            /*
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce00 = dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce_p000;
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce01 = dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce_p020;
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce02 = dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce_p040;
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce03 = dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce_p060;
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce04 = dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce_p080;
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce05 = dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce_p100;
                            */
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce00 = compatibleForce[0];
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce01 = compatibleForce[1];
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce02 = compatibleForce[2];
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce03 = compatibleForce[3];
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce04 = compatibleForce[4];
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce05 = compatibleForce[5];
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeTravel00 = 0;
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeTravel01 = 20;
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeTravel02 = 40;
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeTravel03 = 60;
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeTravel04 = 80;
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeTravel05 = 100;
                        }
                    }

                    if (Plugin?.HardwareGuard != null) dap_config_st[indexOfSelectedPedal_u] = Plugin.HardwareGuard.Protect((int)indexOfSelectedPedal_u, dap_config_st[indexOfSelectedPedal_u]);
                    updateTheGuiFromConfig();
                    //TextBox_debugOutput.Text = "Config new imported!";
                    TextBox2.Text = "Open " + openFileDialog.FileName;
                }
            }

        }

        private void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            using (System.Windows.Forms.SaveFileDialog saveFileDialog = new System.Windows.Forms.SaveFileDialog())
            {
                saveFileDialog.Title = "Datei speichern";
                saveFileDialog.Filter = "Textdateien (*.json)|*.json";
                string currentDirectory = Directory.GetCurrentDirectory();
                saveFileDialog.InitialDirectory = currentDirectory + "\\PluginsData\\Common";

                if (saveFileDialog.ShowDialog() == DialogResult.OK)
                {
                    string fileName = saveFileDialog.FileName;


                    dap_config_st[indexOfSelectedPedal_u].payloadHeader_.version = (byte)Constants.pedalConfigPayload_version;

                    // https://stackoverflow.com/questions/3275863/does-net-4-have-a-built-in-json-serializer-deserializer
                    // https://learn.microsoft.com/en-us/dotnet/framework/wcf/feature-details/how-to-serialize-and-deserialize-json-data?redirectedfrom=MSDN
                    var stream1 = new MemoryStream();
                    //var ser = new DataContractJsonSerializer(typeof(DAP_config_st));
                    //ser.WriteObject(stream1, dap_config_st[indexOfSelectedPedal_u]);


                    // formatted JSON see https://stackoverflow.com/a/38538454
                    var writer = JsonReaderWriterFactory.CreateJsonWriter(stream1, Encoding.UTF8, true, true, "  ");
                    var serializer = new DataContractJsonSerializer(typeof(DAP_config_st));
                    serializer.WriteObject(writer, dap_config_st[indexOfSelectedPedal_u]);
                    writer.Flush();

                    stream1.Position = 0;
                    StreamReader sr = new StreamReader(stream1);
                    string jsonString = sr.ReadToEnd();

                    // Check if file already exists. If yes, delete it.     
                    if (File.Exists(fileName))
                    {
                        File.Delete(fileName);
                    }


                    System.IO.File.WriteAllText(fileName, jsonString);
                    //TextBox_debugOutput.Text = "Config new exported!";
                    TextBox2.Text = "Save " + saveFileDialog.FileName;
                }
            }
        }

        // Writes the pedal config next to a pedal trace log (same name, .json extension),
        // so each trace can be analysed together with the settings it was recorded with.
        // Unix time in ms (invariant culture), written per state-log row so a
        // trace can be aligned with an external log of the Windows joystick axes.
        internal static string HostTimeUnixMsForTrace()
        {
            double unixMs = (DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
            return unixMs.ToString("F3", System.Globalization.CultureInfo.InvariantCulture);
        }

        // Column header of the pedal state trace log (wired, wireless and the live plot export).
        // joystickOutput_u16/_pct is the last basic-state joystick value seen by the host,
        // joystickOutputCycle_u16 the joystick value of this very cycle from the extended state.
        internal const string PedalTraceHeader =
            "WriterIdx" +
            ", servoStateCycleCount_u32" +
            ", servoPositionTarget_i32" +
            ", servoPositionFeedback_i32" +
            ", servoPositionError_i16" +
            ", servoVoltage_fl32" +
            ", servoCurrentPercent_i16" +
            ", servoVelocityRpm_i16" +

            ", timeInUs_u32" +
            ", cycleCount_u32" +
            ", pedalForceRaw_fl32" +
            ", pedalForceFiltered_fl32" +
            ", forceVelEst_fl32" +
            ", targetPosition_i32" +
            ", currentSpeedInHz_i32" +
            ", brakeResistorState_b" +
            ", oscillationMonitorValue_u8" +

            ", admittance_expectedForce_N" +
            ", admittance_isOscillating" +
            ", admittance_admittancePsi_N" +
            ", admittance_virtualMass_kg" +
            ", admittance_virtualDamping_Ns_m" +

            ", admittance_virtualPosition_m" +
            ", admittance_virtualVelocity_mps" +
            ", admittance_virtualAcceleration_mps2" +
            ", joystickOutput_u16" +
            ", joystickOutput_pct" +
            ", joystickOutputCycle_u16" +
            ", joystickPreCurve_u16" +
            ", pedalTravel_pct" +
            // host wall-clock, to align with the Windows-side joystick log
            ", hostTimeUnixMs";

        internal static string FormatPedalTraceRow(Int64 writerIdx, payloadPedalState_Extended state, double joystickReading, string hostTimeUnixMs)
        {
            return
                $"{writerIdx}" +

                $",{state.servoStateCycleCount_u32}" +
                $",{state.servoPositionTarget_i32}" +
                $",{state.servoPositionFeedback_i32}" +
                $",{state.servoPositionError_i16}" +
                $",{state.servoVoltage0p1V_i16 / 10.0f}" +
                $",{state.servoCurrentPercent_i16}" +
                $",{state.servoVelocityRpm_i16}" +

                $",{state.timeInUs_u32}" +
                $",{state.cycleCount_u32}" +
                $",{state.pedalForceRaw_fl32}" +
                $",{state.pedalForceFiltered_fl32}" +
                $",{state.forceVelEst_fl32}" +
                $",{state.targetPosition_i32}" +
                $",{state.currentSpeedInHz_i32}" +
                $",{state.brakeResistorState_b}" +
                $",{state.oscillationMonitorValue_u8}" +
                $",{state.admittance_expectedForce_N}" +
                $",{state.admittance_isOscillating}" +
                $",{state.admittance_admittancePsi_N}" +
                $",{state.admittance_virtualMass_kg}" +
                $",{state.admittance_virtualDamping_Ns_m}" +
                $",{state.admittance_virtualPosition_m}" +
                $",{state.admittance_virtualVelocity_mps}" +
                $",{state.admittance_virtualAcceleration_mps2}" +
                $",{(UInt16)joystickReading}" +
                $",{(joystickReading / 65535.0 * 100.0).ToString("G9")}" +
                $",{state.joystickOutput_u16}" +
                $",{state.joystickPreCurve_u16}" +
                $",{state.pedalTravel_fl32 * 100.0f}" +
                $",{hostTimeUnixMs}";
        }

        // Last basic-state joystick value received for a pedal (logged alongside the extended state)
        internal double GetPedalPositionReading(int pedalIdx)
        {
            return pedalIdx >= 0 && pedalIdx < Pedal_position_reading.Length ? Pedal_position_reading[pedalIdx] : 0.0;
        }

        internal void WritePedalConfigForTrace(string traceFilePath, int pedalIdx)
        {
            if (pedalIdx < 0 || pedalIdx >= dap_config_st.Length)
            {
                return;
            }

            try
            {
                DAP_config_st config = dap_config_st[pedalIdx];
                config.payloadHeader_.version = (byte)Constants.pedalConfigPayload_version;

                using (var stream = new MemoryStream())
                {
                    var writer = JsonReaderWriterFactory.CreateJsonWriter(stream, Encoding.UTF8, true, true, "  ");
                    var serializer = new DataContractJsonSerializer(typeof(DAP_config_st));
                    serializer.WriteObject(writer, config);
                    writer.Flush();

                    string jsonPath = Path.ChangeExtension(traceFilePath, ".json");
                    File.WriteAllBytes(jsonPath, stream.ToArray());
                }
            }
            catch (Exception ex)
            {
                SimHub.Logging.Current.Error("Failed to write pedal config for trace: " + ex.Message);
            }
        }
        private void btn_reset_default_Click(object sender, RoutedEventArgs e)
        {
            DAP_config_set_default(indexOfSelectedPedal_u);
            updateTheGuiFromConfig();
        }

        public void DisconnectBridgeSerial()
        {
            if (Plugin.ESPsync_serialPort.IsOpen)
            {
                if (ESP_host_serial_timer != null)
                {
                    ESP_host_serial_timer.Stop();
                    ESP_host_serial_timer.Dispose();
                }
                Plugin.ESPsync_serialPort.DiscardInBuffer();
                Plugin.ESPsync_serialPort.DiscardOutBuffer();
                Plugin.ESPsync_serialPort.Close();
                btn_connect_espnow_port.Content = "Connect";
                SystemSounds.Beep.Play();
                Plugin.Settings.IsBridgeAutoConnect = false;
                if (Plugin._calculations.bridgeConnectionStatus != BridgeConnectStateEnum.BRIDGE_DISCONNECT)
                {
                    updateTheGuiFromConfig();
                    Plugin._calculations.bridgeConnectionStatus = BridgeConnectStateEnum.BRIDGE_DISCONNECT;
                }
            }
        }

        public void ConnectBridgeSerial(string port)
        {
            if (Plugin.ESPsync_serialPort.IsOpen)
            {
                DisconnectBridgeSerial();
            }
            if (!string.IsNullOrEmpty(port) && port != "NA")
            {
                Plugin.Settings.ESPNow_port = port;
                Plugin.ESPsync_serialPort.PortName = port;
            }
            btn_connect_espnow_port_Click(this, new RoutedEventArgs());
        }

        private void btn_connect_espnow_port_Click(object sender, RoutedEventArgs e)
        {
            
            /*if (Plugin.Sync_esp_connection_flag)
            {
                
            }
            */
            if (Plugin.ESPsync_serialPort.IsOpen)
            {
                if (ESP_host_serial_timer != null)
                {
                    ESP_host_serial_timer.Stop();
                    ESP_host_serial_timer.Dispose();
                }
                Plugin.ESPsync_serialPort.DiscardInBuffer();
                Plugin.ESPsync_serialPort.DiscardOutBuffer();
                Plugin.ESPsync_serialPort.Close();
                //Plugin.Sync_esp_connection_flag = false;
                btn_connect_espnow_port.Content = "Connect";
                SystemSounds.Beep.Play();
                Plugin.Settings.IsBridgeAutoConnect = false;
                if (Plugin._calculations.bridgeConnectionStatus != BridgeConnectStateEnum.BRIDGE_DISCONNECT)
                {
                    updateTheGuiFromConfig();
                    Plugin._calculations.bridgeConnectionStatus = BridgeConnectStateEnum.BRIDGE_DISCONNECT;
                }
            }
            else
            {
                try
                {
                    // serial port settings
                    Plugin.ESPsync_serialPort.Handshake = Handshake.None;
                    Plugin.ESPsync_serialPort.Parity = Parity.None;
                    //_serialPort[pedalIdx].StopBits = StopBits.None;
                    Plugin.ESPsync_serialPort.BaudRate = Bridge_baudrate;

                    // Non-blocking timeouts: Timer runs on WPF UI thread; keep timeouts low (50ms)
                    // to prevent SimHub from freezing ('Not Responding') if serial packets are delayed.
                    Plugin.ESPsync_serialPort.ReadTimeout = 50;
                    Plugin.ESPsync_serialPort.WriteTimeout = 50;

                    // https://stackoverflow.com/questions/7178655/serialport-encoding-how-do-i-get-8-bit-ascii
                    Plugin.ESPsync_serialPort.Encoding = System.Text.Encoding.GetEncoding(28591);
                    Plugin.ESPsync_serialPort.NewLine = "\r\n";
                    Plugin.ESPsync_serialPort.ReadBufferSize = 40960;
                    if (Plugin.PortExists(Plugin.ESPsync_serialPort.PortName))
                    {
                        try
                        {
                            Plugin.ESPsync_serialPort.Open();
                            ComPortHelper.DisableReceiveEvents(Plugin.ESPsync_serialPort);
                            Plugin.ESPsync_serialPort.RtsEnable = false;
                            Plugin.ESPsync_serialPort.DtrEnable = false;

                            SystemSounds.Beep.Play();
                            //Plugin.Sync_esp_connection_flag = true;
                            btn_connect_espnow_port.Content = "Disconnect";
                            ESP_host_serial_timer = new System.Windows.Forms.Timer();
                            ESP_host_serial_timer.Tick += new EventHandler(timerCallback_serial_esphost_orig);
                            ESP_host_serial_timer.Tag = 3;
                            ESP_host_serial_timer.Interval = 8; // in miliseconds
                            ESP_host_serial_timer.Start();
                            if (Plugin.Settings.IsBridgeAutoConnect)
                            {
                                Plugin.Settings.ESPNow_port = Plugin.ESPsync_serialPort.PortName;
                            }
                            if (Plugin._calculations.bridgeConnectionStatus == BridgeConnectStateEnum.BRIDGE_DISCONNECT)
                            {
                                Plugin._calculations.bridgeConnectionStatus = BridgeConnectStateEnum.BRIDGE_ENTRY_CONNECT;
                                updateTheGuiFromConfig();
                            }


                        }
                        catch (Exception ex)
                        {
                            TextBox2.Text = ex.Message;
                            //Serial_connect_status[3] = false;
                        }


                    }
                    else
                    {
                        //Plugin.Settings.connect_status[pedalIdx] = 0;
                        //Plugin.connectSerialPort[pedalIdx] = false;
                        //Serial_connect_status[pedalIdx] = false;

                    }
                }
                catch (Exception ex)
                {
                    TextBox2.Text = ex.Message;
                }
            }

        }
        private string ExtractEmbeddedFirmware(string fileName)
        {
            // Der Namespace-Pfad zur Ressource. Ordner-Slashes werden in C# zu Punkten!
            // Beispiel: Resources\Firmware\update.bin -> DiyFfbPedal.Resources.Firmware.update.bin
            string resourceName = $"DiyFfbPedal.Resources.Firmware.{fileName}";

            string tempFolder = Path.GetTempPath();
            string binPath = Path.Combine(tempFolder, fileName);

            var assembly = Assembly.GetExecutingAssembly();
            using (Stream stream = assembly.GetManifestResourceStream(resourceName))
            {
                if (stream == null)
                    throw new FileNotFoundException($"Die eingebettete Firmware '{resourceName}' wurde nicht gefunden.");

                using (FileStream fileStream = new FileStream(binPath, FileMode.Create, FileAccess.Write))
                {
                    stream.CopyTo(fileStream);
                }
            }

            return binPath;
        }


        //private void btn_OTA_enable_Click(object sender, RoutedEventArgs e)
        //{
        //    // Öffnet das neue OTA-Flasher Fenster und übergibt die Plugin-Referenz
        //    var otaWindow = new DiyFfbPedal.UIFunction.OtaFlasherWindow(Plugin);
        //    otaWindow.ShowDialog();
        //}

        private void btn_OTA_enable_Click(object sender, RoutedEventArgs e)
        {
            // Status-Flags für das Update zurücksetzen
            Plugin._calculations.IsOtaUploadFromPlatformIO = false;

            // Öffnet das neue OTA-Flasher Fenster und übergibt die Plugin-Referenz und Pedal-Index
            uint selectedPedal = GetSelectedPedalIndex();
            var otaWindow = new DiyFfbPedal.UIFunction.OtaFlasherWindow(Plugin, (byte)selectedPedal);
            otaWindow.ShowDialog();
        }

        unsafe private void btn_OtaHidden_Click(object sender, RoutedEventArgs e)
        //unsafe private void btn_OtaTest_Click(object sender, EventArgs e)
        {
            Plugin._calculations.IsOtaUploadFromPlatformIO = true;
            UpdateSettingWindow sideWindow = new UpdateSettingWindow(Plugin.Settings, Plugin._calculations);
            double screenWidth = SystemParameters.PrimaryScreenWidth;
            double screenHeight = SystemParameters.PrimaryScreenHeight;
            sideWindow.Left = screenWidth / 2 - sideWindow.Width / 2;
            sideWindow.Top = screenHeight / 2 - sideWindow.Height / 2;
            if (sideWindow.ShowDialog() == true)
            {
                DAP_action_ota_st tmp_2 = default;
                string SSID = Plugin.Settings.SSID_string;
                string PASS = Plugin.Settings.PASS_string;
                string MSG_tmp = "";
                bool SSID_PASS_check = true;
                tmp_2.payloadOtaInfo_.ota_action = Plugin._calculations.IsOtaUploadFromPlatformIO
                    ? (byte)otaAction.OTA_ACTION_FLASH_FROM_PIO
                    : (byte)otaAction.OTA_ACTION_FLASH_FROM_PLUGIN_OTA;
                tmp_2.payloadOtaInfo_.mode_select = 1;
                if (SSID.Length > 64 || PASS.Length > 64)
                {
                    SSID_PASS_check = false;

                    MSG_tmp = "ERROR! SSID or Password length must less than 30 bytes";
                    System.Windows.MessageBox.Show(MSG_tmp, "Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                //MSG_tmp = "OTA action:" + tmp_2.payloadOtaInfo_.ota_action;
                MSG_tmp = "Please confirm whether you want to proceed with the OTA update.";
                //System.Windows.MessageBox.Show(MSG_tmp, "OTA warning", MessageBoxButton.OK, MessageBoxImage.Warning);
                var result = System.Windows.MessageBox.Show(MSG_tmp, "Warning", MessageBoxButton.OKCancel, MessageBoxImage.Question);
                if (result == MessageBoxResult.OK)
                {
                    if (SSID_PASS_check)
                    {
                        tmp_2.payloadOtaInfo_.SSID_Length = (byte)SSID.Length;
                        tmp_2.payloadOtaInfo_.PASS_Length = (byte)PASS.Length;
                        tmp_2.payloadOtaInfo_.device_ID = (byte)indexOfSelectedPedal_u;
                        tmp_2.payloadHeader_.payloadType = (Byte)Constants.OtaPayloadType;
                        tmp_2.payloadFooter_.enfOfFrame0_u8 = ENDOFFRAMCHAR[0];
                        tmp_2.payloadFooter_.enfOfFrame1_u8 = ENDOFFRAMCHAR[1];
                        tmp_2.payloadHeader_.startOfFrame0_u8 = STARTOFFRAMCHAR[0];
                        tmp_2.payloadHeader_.startOfFrame1_u8 = STARTOFFRAMCHAR[1];
                        byte[] array_ssid = Encoding.ASCII.GetBytes(SSID);
                        //TextBox_serialMonitor_bridge.Text += "SSID:";
                        for (int i = 0; i < SSID.Length; i++)
                        {
                            tmp_2.payloadOtaInfo_.WIFI_SSID[i] = array_ssid[i];
                            //TextBox_serialMonitor_bridge.Text += tmp_2.WIFI_SSID[i] + ",";
                        }
                        //TextBox_serialMonitor_bridge.Text += "\nPASS:";
                        byte[] array_pass = Encoding.ASCII.GetBytes(PASS);
                        for (int i = 0; i < PASS.Length; i++)
                        {
                            tmp_2.payloadOtaInfo_.WIFI_PASS[i] = array_pass[i];
                            //TextBox_serialMonitor_bridge.Text += tmp_2.WIFI_PASS[i] + ",";
                        }
                        TextBox_serialMonitor_bridge.Text += "\nSending OTA info to Pedal:" + indexOfSelectedPedal_u + "\n";
                        Plugin.SendOTAActionPedal(tmp_2, (byte)indexOfSelectedPedal_u);
                    }
                }
            }
        }

        private void UpdateFanatecVibrationStatus(byte status)
        {
            bool supported = (status & 0x40) != 0;
            SystemSetting_Section.FanatecVibrationPanel.Visibility = supported ? Visibility.Visible : Visibility.Collapsed;
            _updatingFanatecVibrationToggle = true;
            try
            {
                SystemSetting_Section.FanatecVibrationToggle.IsChecked = supported && (status & 0x80) != 0;
            }
            finally { _updatingFanatecVibrationToggle = false; }
        }

        private void FanatecVibrationToggle_Changed(object sender, RoutedEventArgs e)
        {
            if (_updatingFanatecVibrationToggle || Plugin == null) return;
            DAP_bridge_state_st command = default;
            command.payloadBridgeState_.Bridge_action = (byte)(SystemSetting_Section.FanatecVibrationToggle.IsChecked == true ?
                bridgeAction.BRIDGE_ACTION_FANATEC_VIBRATION_ON : bridgeAction.BRIDGE_ACTION_FANATEC_VIBRATION_OFF);
            Plugin.SendBridgeAction(command);
        }

        public void btn_Bridge_restart_Click(object sender, RoutedEventArgs e)
        {
            //write to bridge
            DAP_bridge_state_st tmp_2 = default;

            tmp_2.payloadBridgeState_.Bridge_action = (byte)bridgeAction.BRIDGE_ACTION_RESTART; //restart bridge
            Plugin.SendBridgeAction(tmp_2);

        }
        private void btn_rudder_brake_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            try
            {
                if (Plugin != null)
                {
                    Plugin.Rudder_brake_enable_flag = true;
                }
            }
            catch { }
        }

        private void RudderMode_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            try
            {
                uint mode = 0;
                if (combo_rudderMode != null)
                {
                    if (combo_rudderMode.SelectedIndex >= 0)
                        mode = (uint)combo_rudderMode.SelectedIndex;
                    else if (combo_rudderMode.SelectedValue != null)
                        mode = Convert.ToUInt32(combo_rudderMode.SelectedValue);
                }
                if (Plugin?.Settings != null)
                {
                    Plugin.Settings.rudderMode = mode;
                }
                if (CurveRudderForce_Tab != null)
                {
                    if (Plugin?.Settings != null) CurveRudderForce_Tab.Settings = Plugin.Settings;
                    CurveRudderForce_Tab.updateUI();
                }
                if (RudderDynamics_Tab != null)
                {
                    if (Plugin?.Settings != null) RudderDynamics_Tab.Settings = Plugin.Settings;
                    RudderDynamics_Tab.updateUI();
                }
                if (Plugin?.Rudder_status == true)
                {
                    Plugin.Rudder_brake_status = (mode == 3);
                    Plugin.Rudder_brake_enable_flag = (mode == 3);

                    // Live notify pedals of the new rudder action
                    byte rudderActionCode = 0;
                    if (mode == 1) // Helicopter
                    {
                        rudderActionCode = (byte)((Plugin.Rudder_Pedal_idx[0] == 0)
                            ? RudderAction.EnableHeliRudderThreePedals
                            : RudderAction.EnableHeliRudderTwoPedals);
                    }
                    else // Airplane / Toe brake
                    {
                        rudderActionCode = (byte)((Plugin.Rudder_Pedal_idx[0] == 0)
                            ? RudderAction.EnableRudderThreePedals
                            : RudderAction.EnableRudderTwoPedals);
                    }

                    DAP_action_st actionPacket = default;
                    actionPacket.payloadHeader_.version = (byte)Constants.pedalConfigPayload_version;
                    actionPacket.payloadHeader_.payloadType = (byte)Constants.pedalActionPayload_type;
                    actionPacket.payloadPedalAction_.Rudder_action = rudderActionCode;
                    actionPacket.payloadPedalAction_.Rudder_brake_action = (byte)(mode == 3 ? 2 : (mode == 2 ? (Plugin.Rudder_brake_status ? 2 : 3) : 0));
                    actionPacket.payloadFooter_.enfOfFrame0_u8 = ENDOFFRAMCHAR[0];
                    actionPacket.payloadFooter_.enfOfFrame1_u8 = ENDOFFRAMCHAR[1];
                    actionPacket.payloadHeader_.startOfFrame0_u8 = STARTOFFRAMCHAR[0];
                    actionPacket.payloadHeader_.startOfFrame1_u8 = STARTOFFRAMCHAR[1];

                    for (uint i = 0; i < 2; i++)
                    {
                        uint pidx = Plugin.Rudder_Pedal_idx[i];
                        actionPacket.payloadHeader_.PedalTag = (byte)pidx;
                        unsafe
                        {
                            DAP_action_st* ptr = &actionPacket;
                            actionPacket.payloadFooter_.checkSum = Plugin.checksumCalc((byte*)ptr, sizeof(payloadHeader) + sizeof(payloadPedalAction));
                        }
                        Plugin.SendPedalAction(actionPacket, (byte)pidx);
                    }

                    RudderParameterLiveUpdate();
                }
            }
            catch { }
        }


        unsafe private void btn_rudder_initialize_Click(object sender, RoutedEventArgs e)
        {
            
            RudderActions();

        }

        
        unsafe public void RudderActions()
        {
            if (Plugin.ESPsync_serialPort.IsOpen || Plugin.BridgeHidService.IsConnected)
            {

                if (Pedal_connect_status == (byte)PedalAvailability.ThreePedalConnect)
                {
                    Plugin.Rudder_Pedal_idx[0] = 0;
                    Plugin.Rudder_Pedal_idx[1] = 2;
                }
                else
                {
                    Plugin.Rudder_Pedal_idx[0] = 1;
                    Plugin.Rudder_Pedal_idx[1] = 2;
                }
                if (Pedal_connect_status == (byte)PedalAvailability.TwoPedalConnectBrakeThrottle || Pedal_connect_status == (byte)PedalAvailability.ThreePedalConnect)
                {
                    if (Plugin.Rudder_status)
                    {


                        text_rudder_log.Clear();
                        text_rudder_log.Visibility = Visibility.Visible;
                        Plugin.Rudder_enable_flag = true;
                        //Plugin.Rudder_status = false;
                        text_rudder_log.Text += "Disabling Rudder\n";
                        btn_rudder_initialize.Content = "Enable";

                        DelayCall(300, () =>
                        {
                            text_rudder_log.Visibility = Visibility.Visible;

                            DAP_config_st tmp = dap_config_st[Plugin.Rudder_Pedal_idx[0]];
                            tmp.payloadHeader_.storeToEeprom = 0;
                            DAP_config_st* v = &tmp;
                            tmp.payloadFooter_.enfOfFrame0_u8 = ENDOFFRAMCHAR[0];
                            tmp.payloadFooter_.enfOfFrame1_u8 = ENDOFFRAMCHAR[1];
                            tmp.payloadHeader_.startOfFrame0_u8 = STARTOFFRAMCHAR[0];
                            tmp.payloadHeader_.startOfFrame1_u8 = STARTOFFRAMCHAR[1];
                            byte* p = (byte*)v;
                            tmp.payloadFooter_.checkSum = Plugin.checksumCalc(p, sizeof(payloadHeader) + sizeof(payloadPedalConfig));
                            Plugin.SendConfigWithoutSaveToEEPROM(tmp, Plugin.Rudder_Pedal_idx[0]);
                            //Sendconfig(Plugin.Rudder_Pedal_idx[0]);

                            text_rudder_log.Text += "Send Original config back to" + Rudder_Pedal_idx_Name[Plugin.Rudder_Pedal_idx[0]] + "\n";

                        });
                        DelayCall(600, () =>
                        {
                            text_rudder_log.Visibility = Visibility.Visible;
                            DAP_config_st tmp = dap_config_st[Plugin.Rudder_Pedal_idx[1]];
                            tmp.payloadHeader_.storeToEeprom = 0;
                            DAP_config_st* v = &tmp;
                            tmp.payloadFooter_.enfOfFrame0_u8 = ENDOFFRAMCHAR[0];
                            tmp.payloadFooter_.enfOfFrame1_u8 = ENDOFFRAMCHAR[1];
                            tmp.payloadHeader_.startOfFrame0_u8 = STARTOFFRAMCHAR[0];
                            tmp.payloadHeader_.startOfFrame1_u8 = STARTOFFRAMCHAR[1];
                            byte* p = (byte*)v;
                            tmp.payloadFooter_.checkSum = Plugin.checksumCalc(p, sizeof(payloadHeader) + sizeof(payloadPedalConfig));
                            Plugin.SendConfigWithoutSaveToEEPROM(tmp, Plugin.Rudder_Pedal_idx[1]);
                            //Sendconfig(Plugin.Rudder_Pedal_idx[1]);

                            text_rudder_log.Text += "Send Original config back to" + Rudder_Pedal_idx_Name[Plugin.Rudder_Pedal_idx[1]] + "\n";

                        });
                        DelayCall(1600, () =>
                        {
                            text_rudder_log.Text += "Rudder Disabled.\n";
                        });

                    }
                    else
                    {


                        if (Plugin.MSFS_Plugin_Status == false && Plugin.Version_Check_Simhub_MSFS == false)
                        {
                            String MSG_tmp;
                            MSG_tmp = "No MSFS simconnect plugin detected, please install the plugin or update simhub verison above 9.6.0 then try again.";
                            System.Windows.MessageBox.Show(MSG_tmp, "Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                        }

                        // Save current Rudder Joystick mapping into settings before initialization
                        if (RudderJoystick_Tab != null)
                        {
                            dap_config_st_rudder.payloadPedalConfig_.numOfJoystickMapControl = RudderJoystick_Tab.dap_config_st.payloadPedalConfig_.numOfJoystickMapControl;
                            dap_config_st_rudder.payloadPedalConfig_.joystickMapOrig00 = RudderJoystick_Tab.dap_config_st.payloadPedalConfig_.joystickMapOrig00;
                            dap_config_st_rudder.payloadPedalConfig_.joystickMapOrig01 = RudderJoystick_Tab.dap_config_st.payloadPedalConfig_.joystickMapOrig01;
                            dap_config_st_rudder.payloadPedalConfig_.joystickMapOrig02 = RudderJoystick_Tab.dap_config_st.payloadPedalConfig_.joystickMapOrig02;
                            dap_config_st_rudder.payloadPedalConfig_.joystickMapOrig03 = RudderJoystick_Tab.dap_config_st.payloadPedalConfig_.joystickMapOrig03;
                            dap_config_st_rudder.payloadPedalConfig_.joystickMapOrig04 = RudderJoystick_Tab.dap_config_st.payloadPedalConfig_.joystickMapOrig04;
                            dap_config_st_rudder.payloadPedalConfig_.joystickMapOrig05 = RudderJoystick_Tab.dap_config_st.payloadPedalConfig_.joystickMapOrig05;
                            dap_config_st_rudder.payloadPedalConfig_.joystickMapOrig06 = RudderJoystick_Tab.dap_config_st.payloadPedalConfig_.joystickMapOrig06;
                            dap_config_st_rudder.payloadPedalConfig_.joystickMapOrig07 = RudderJoystick_Tab.dap_config_st.payloadPedalConfig_.joystickMapOrig07;
                            dap_config_st_rudder.payloadPedalConfig_.joystickMapOrig08 = RudderJoystick_Tab.dap_config_st.payloadPedalConfig_.joystickMapOrig08;
                            dap_config_st_rudder.payloadPedalConfig_.joystickMapOrig09 = RudderJoystick_Tab.dap_config_st.payloadPedalConfig_.joystickMapOrig09;
                            dap_config_st_rudder.payloadPedalConfig_.joystickMapOrig10 = RudderJoystick_Tab.dap_config_st.payloadPedalConfig_.joystickMapOrig10;

                            dap_config_st_rudder.payloadPedalConfig_.joystickMapMapped00 = RudderJoystick_Tab.dap_config_st.payloadPedalConfig_.joystickMapMapped00;
                            dap_config_st_rudder.payloadPedalConfig_.joystickMapMapped01 = RudderJoystick_Tab.dap_config_st.payloadPedalConfig_.joystickMapMapped01;
                            dap_config_st_rudder.payloadPedalConfig_.joystickMapMapped02 = RudderJoystick_Tab.dap_config_st.payloadPedalConfig_.joystickMapMapped02;
                            dap_config_st_rudder.payloadPedalConfig_.joystickMapMapped03 = RudderJoystick_Tab.dap_config_st.payloadPedalConfig_.joystickMapMapped03;
                            dap_config_st_rudder.payloadPedalConfig_.joystickMapMapped04 = RudderJoystick_Tab.dap_config_st.payloadPedalConfig_.joystickMapMapped04;
                            dap_config_st_rudder.payloadPedalConfig_.joystickMapMapped05 = RudderJoystick_Tab.dap_config_st.payloadPedalConfig_.joystickMapMapped05;
                            dap_config_st_rudder.payloadPedalConfig_.joystickMapMapped06 = RudderJoystick_Tab.dap_config_st.payloadPedalConfig_.joystickMapMapped06;
                            dap_config_st_rudder.payloadPedalConfig_.joystickMapMapped07 = RudderJoystick_Tab.dap_config_st.payloadPedalConfig_.joystickMapMapped07;
                            dap_config_st_rudder.payloadPedalConfig_.joystickMapMapped08 = RudderJoystick_Tab.dap_config_st.payloadPedalConfig_.joystickMapMapped08;
                            dap_config_st_rudder.payloadPedalConfig_.joystickMapMapped09 = RudderJoystick_Tab.dap_config_st.payloadPedalConfig_.joystickMapMapped09;
                            dap_config_st_rudder.payloadPedalConfig_.joystickMapMapped10 = RudderJoystick_Tab.dap_config_st.payloadPedalConfig_.joystickMapMapped10;

                            dap_config_st_rudder.payloadPedalConfig_.numOfJoystickMapControlToe = RudderJoystick_Tab.dap_config_st.payloadPedalConfig_.numOfJoystickMapControlToe;
                            dap_config_st_rudder.payloadPedalConfig_.joystickMapOrigToe00 = RudderJoystick_Tab.dap_config_st.payloadPedalConfig_.joystickMapOrigToe00;
                            dap_config_st_rudder.payloadPedalConfig_.joystickMapOrigToe01 = RudderJoystick_Tab.dap_config_st.payloadPedalConfig_.joystickMapOrigToe01;
                            dap_config_st_rudder.payloadPedalConfig_.joystickMapOrigToe02 = RudderJoystick_Tab.dap_config_st.payloadPedalConfig_.joystickMapOrigToe02;
                            dap_config_st_rudder.payloadPedalConfig_.joystickMapOrigToe03 = RudderJoystick_Tab.dap_config_st.payloadPedalConfig_.joystickMapOrigToe03;
                            dap_config_st_rudder.payloadPedalConfig_.joystickMapOrigToe04 = RudderJoystick_Tab.dap_config_st.payloadPedalConfig_.joystickMapOrigToe04;
                            dap_config_st_rudder.payloadPedalConfig_.joystickMapOrigToe05 = RudderJoystick_Tab.dap_config_st.payloadPedalConfig_.joystickMapOrigToe05;
                            dap_config_st_rudder.payloadPedalConfig_.joystickMapOrigToe06 = RudderJoystick_Tab.dap_config_st.payloadPedalConfig_.joystickMapOrigToe06;
                            dap_config_st_rudder.payloadPedalConfig_.joystickMapOrigToe07 = RudderJoystick_Tab.dap_config_st.payloadPedalConfig_.joystickMapOrigToe07;
                            dap_config_st_rudder.payloadPedalConfig_.joystickMapOrigToe08 = RudderJoystick_Tab.dap_config_st.payloadPedalConfig_.joystickMapOrigToe08;
                            dap_config_st_rudder.payloadPedalConfig_.joystickMapOrigToe09 = RudderJoystick_Tab.dap_config_st.payloadPedalConfig_.joystickMapOrigToe09;
                            dap_config_st_rudder.payloadPedalConfig_.joystickMapOrigToe10 = RudderJoystick_Tab.dap_config_st.payloadPedalConfig_.joystickMapOrigToe10;

                            dap_config_st_rudder.payloadPedalConfig_.joystickMapMappedToe00 = RudderJoystick_Tab.dap_config_st.payloadPedalConfig_.joystickMapMappedToe00;
                            dap_config_st_rudder.payloadPedalConfig_.joystickMapMappedToe01 = RudderJoystick_Tab.dap_config_st.payloadPedalConfig_.joystickMapMappedToe01;
                            dap_config_st_rudder.payloadPedalConfig_.joystickMapMappedToe02 = RudderJoystick_Tab.dap_config_st.payloadPedalConfig_.joystickMapMappedToe02;
                            dap_config_st_rudder.payloadPedalConfig_.joystickMapMappedToe03 = RudderJoystick_Tab.dap_config_st.payloadPedalConfig_.joystickMapMappedToe03;
                            dap_config_st_rudder.payloadPedalConfig_.joystickMapMappedToe04 = RudderJoystick_Tab.dap_config_st.payloadPedalConfig_.joystickMapMappedToe04;
                            dap_config_st_rudder.payloadPedalConfig_.joystickMapMappedToe05 = RudderJoystick_Tab.dap_config_st.payloadPedalConfig_.joystickMapMappedToe05;
                            dap_config_st_rudder.payloadPedalConfig_.joystickMapMappedToe06 = RudderJoystick_Tab.dap_config_st.payloadPedalConfig_.joystickMapMappedToe06;
                            dap_config_st_rudder.payloadPedalConfig_.joystickMapMappedToe07 = RudderJoystick_Tab.dap_config_st.payloadPedalConfig_.joystickMapMappedToe07;
                            dap_config_st_rudder.payloadPedalConfig_.joystickMapMappedToe08 = RudderJoystick_Tab.dap_config_st.payloadPedalConfig_.joystickMapMappedToe08;
                            dap_config_st_rudder.payloadPedalConfig_.joystickMapMappedToe09 = RudderJoystick_Tab.dap_config_st.payloadPedalConfig_.joystickMapMappedToe09;
                            dap_config_st_rudder.payloadPedalConfig_.joystickMapMappedToe10 = RudderJoystick_Tab.dap_config_st.payloadPedalConfig_.joystickMapMappedToe10;

                            writeRudderConfigToSetting();
                            Plugin.SavePluginSettings();
                        }

                        text_rudder_log.Clear();
                        text_rudder_log.Visibility = Visibility.Visible;
                        DelayCall(100, () =>
                        {
                            text_rudder_log.Visibility = Visibility.Visible;
                            text_rudder_log.Text += "Initializing Rudder\n";
                        });
                        Rudder_Initialized();
                        DelayCall(1800, () =>
                        {
                            text_rudder_log.Visibility = Visibility.Visible;
                            text_rudder_log.Text += "Rudder initialized\n";
                            Plugin.Rudder_enable_flag = true;
                            //Plugin.Rudder_status = true;
                            btn_rudder_initialize.Content = "Disable";
                        });


                    }
                }
                else
                {
                    String MSG_tmp;
                    MSG_tmp = "Pedal didnt connect to Bridge, please connect pedal to via Bridge then try again.";
                    System.Windows.MessageBox.Show(MSG_tmp, "Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                }

            }
            else
            {
                String MSG_tmp;
                MSG_tmp = "No Bridge conneted, please connect to Bridge and try again.";
                System.Windows.MessageBox.Show(MSG_tmp, "Error", MessageBoxButton.OK, MessageBoxImage.Warning);

            }
        }

        private void btn_Rudder_load_config_Click(object sender, RoutedEventArgs e)
        {
            using (System.Windows.Forms.OpenFileDialog openFileDialog = new System.Windows.Forms.OpenFileDialog())
            {
                openFileDialog.Title = "Datei auswählen";
                openFileDialog.Filter = "Configdateien (*.json)|*.json";
                string currentDirectory = Directory.GetCurrentDirectory();
                openFileDialog.InitialDirectory = currentDirectory + "\\PluginsData\\Common";

                if (openFileDialog.ShowDialog() == DialogResult.OK)
                {
                    string content = (string)openFileDialog.FileName;
                    //TextBox_debugOutput.Text = content;

                    string filePath = openFileDialog.FileName;


                    #if false
                    if (false)
                    {
                        string text1 = System.IO.File.ReadAllText(filePath);
                        DataContractJsonSerializer deserializer = new DataContractJsonSerializer(typeof(DAP_config_st));
                        var ms = new MemoryStream(Encoding.UTF8.GetBytes(text1));
                        dap_config_st_rudder = (DAP_config_st)deserializer.ReadObject(ms);
                    }
                    else
#endif
                    {
                        // https://learn.microsoft.com/en-us/dotnet/standard/serialization/system-text-json/deserialization


                        // c# code to iterate over all fields of struct and set values from json file

                        // Read the entire JSON file
                        string jsonString = File.ReadAllText(filePath);

                        // Parse all of the JSON.
                        //JsonNode forecastNode = JsonNode.Parse(jsonString);
                        dynamic data = JsonConvert.DeserializeObject(jsonString);
                        bool compatibleMode = false;
                        int version = 0;
                        byte[] compatibleForce = new byte[6];
                        try
                        {
                            version = (int)data["payloadHeader_"]["version"];

                            if (version < 150)
                            {
                                MessageBox.Show($"This config is created in DAP{version}, Compatible Mode on");
                                compatibleMode = true;
                                compatibleForce[0] = (byte)data["payloadPedalConfig_"]["relativeForce_p000"];
                                compatibleForce[1] = (byte)data["payloadPedalConfig_"]["relativeForce_p020"];
                                compatibleForce[2] = (byte)data["payloadPedalConfig_"]["relativeForce_p040"];
                                compatibleForce[3] = (byte)data["payloadPedalConfig_"]["relativeForce_p060"];
                                compatibleForce[4] = (byte)data["payloadPedalConfig_"]["relativeForce_p080"];
                                compatibleForce[5] = (byte)data["payloadPedalConfig_"]["relativeForce_p100"];
                            }
                        }
                        catch (Exception)
                        {

                        }


                        payloadPedalConfig payloadPedalConfig_fromJson_st = dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_;
                        //var s = default(payloadPedalConfig);
                        Object obj = payloadPedalConfig_fromJson_st;// s;



                        FieldInfo[] fi = payloadPedalConfig_fromJson_st.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance);

                        // Iterate over each field and print its name and value
                        foreach (var field in fi)
                        {

                            if (data["payloadPedalConfig_"][field.Name] != null)
                            //if (forecastNode["payloadPedalConfig_"][field.Name] != null)
                            {
                                try
                                {
                                    if (field.FieldType == typeof(float))
                                    {
                                        //float value = forecastNode["payloadPedalConfig_"][field.Name].GetValue<float>();
                                        float value = (float)data["payloadPedalConfig_"][field.Name];
                                        field.SetValue(obj, value);
                                    }

                                    if (field.FieldType == typeof(byte))
                                    {
                                        //byte value = forecastNode["payloadPedalConfig_"][field.Name].GetValue<byte>();
                                        byte value = (byte)data["payloadPedalConfig_"][field.Name];
                                        field.SetValue(obj, value);
                                    }

                                    if (field.FieldType == typeof(Int16))
                                    {
                                        //byte value = forecastNode["payloadPedalConfig_"][field.Name].GetValue<byte>();
                                        Int16 value = (Int16)data["payloadPedalConfig_"][field.Name];
                                        field.SetValue(obj, value);
                                    }


                                }
                                catch (Exception)
                                {

                                }

                            }
                        }

                        // set values in global structure
                        dap_config_st_rudder.payloadPedalConfig_ = (payloadPedalConfig)obj;// payloadPedalConfig_fromJson_st;
                        if (dap_config_st_rudder.payloadPedalConfig_.spindlePitch_mmPerRev_u8 == 0)
                        {
                            dap_config_st_rudder.payloadPedalConfig_.spindlePitch_mmPerRev_u8 = 5;
                        }
                        if (dap_config_st_rudder.payloadPedalConfig_.kf_modelNoise == 0)
                        {
                            dap_config_st_rudder.payloadPedalConfig_.kf_modelNoise = 5;
                        }
                        if (dap_config_st_rudder.payloadPedalConfig_.lengthPedal_a == 0)
                        {
                            dap_config_st_rudder.payloadPedalConfig_.lengthPedal_a = 205;
                        }
                        if (dap_config_st_rudder.payloadPedalConfig_.lengthPedal_b == 0)
                        {
                            dap_config_st_rudder.payloadPedalConfig_.lengthPedal_b = 220;
                        }
                        if (dap_config_st_rudder.payloadPedalConfig_.lengthPedal_d < 0)
                        {
                            dap_config_st_rudder.payloadPedalConfig_.lengthPedal_d = 60;
                        }
                        if (dap_config_st_rudder.payloadPedalConfig_.lengthPedal_c_horizontal == 0)
                        {
                            dap_config_st_rudder.payloadPedalConfig_.lengthPedal_c_horizontal = 215;
                        }
                        if (dap_config_st_rudder.payloadPedalConfig_.lengthPedal_c_vertical == 0)
                        {
                            dap_config_st_rudder.payloadPedalConfig_.lengthPedal_c_vertical = 60;
                        }
                        if (dap_config_st_rudder.payloadPedalConfig_.lengthPedal_travel == 0)
                        {
                            dap_config_st_rudder.payloadPedalConfig_.lengthPedal_travel = 100;
                        }
                        if (dap_config_st_rudder.payloadPedalConfig_.pedalStartPosition < 5)
                        {
                            dap_config_st_rudder.payloadPedalConfig_.pedalStartPosition = 5;
                        }
                        if (dap_config_st_rudder.payloadPedalConfig_.pedalEndPosition > 95)
                        {
                            dap_config_st_rudder.payloadPedalConfig_.pedalEndPosition = 95;
                        }

                        if (compatibleMode)
                        {
                            //get old verison file, auto convert to new config
                            compatibleMode = false;
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.quantityOfControl = 6;
                            /*
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce00 = dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce_p000;
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce01 = dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce_p020;
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce02 = dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce_p040;
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce03 = dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce_p060;
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce04 = dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce_p080;
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce05 = dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce_p100;
                            */
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce00 = compatibleForce[0];
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce01 = compatibleForce[1];
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce02 = compatibleForce[2];
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce03 = compatibleForce[3];
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce04 = compatibleForce[4];
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeForce05 = compatibleForce[5];
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeTravel00 = 0;
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeTravel01 = 20;
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeTravel02 = 40;
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeTravel03 = 60;
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeTravel04 = 80;
                            dap_config_st[indexOfSelectedPedal_u].payloadPedalConfig_.relativeTravel05 = 100;
                        }
                    }
                    writeRudderConfigToSetting();
                    updateTheGuiFromConfig();
                    /*
                    TextBox_debugOutput.Text = "Config new imported!";
                    TextBox2.Text = "Open " + openFileDialog.FileName;
                    */
                }
            }
        }
        unsafe public void SendConfigToPedal_click(object sender, RoutedEventArgs e)
        {
            Sendconfig(indexOfSelectedPedal_u);
        }

        private void btn_serial_clear_bridge_Click(object sender, RoutedEventArgs e)
        {
            TextBox_serialMonitor_bridge.Clear();
        }

        unsafe private void btn_Bridge_print_debug_Click(object sender, RoutedEventArgs e)
        {
            DAP_bridge_state_st tmp_2 = default;
            tmp_2.payloadBridgeState_.Bridge_action = (byte)bridgeAction.BRIDGE_ACTION_DEBUG; //print out debug message
            Plugin.SendBridgeAction(tmp_2);
        }
        unsafe private void btn_Bridge_joystick_flashing_Click(object sender, RoutedEventArgs e)
        {
            DAP_bridge_state_st tmp_2;
            int length;
            tmp_2.payLoadHeader_.version = (byte)Constants.pedalConfigPayload_version;
            tmp_2.payLoadHeader_.payloadType = (byte)Constants.bridgeStatePayloadType;
            tmp_2.payLoadHeader_.PedalTag = (byte)indexOfSelectedPedal_u;
            tmp_2.payloadFooter_.enfOfFrame0_u8 = ENDOFFRAMCHAR[0];
            tmp_2.payloadFooter_.enfOfFrame1_u8 = ENDOFFRAMCHAR[1];
            tmp_2.payLoadHeader_.startOfFrame0_u8 = STARTOFFRAMCHAR[0];
            tmp_2.payLoadHeader_.startOfFrame1_u8 = STARTOFFRAMCHAR[1];
            tmp_2.payloadBridgeState_.unassignedPedalCount = 0;
            tmp_2.payloadBridgeState_.Pedal_availability_0 = 0;
            tmp_2.payloadBridgeState_.Pedal_availability_1 = 0;
            tmp_2.payloadBridgeState_.Pedal_availability_2 = 0;
            tmp_2.payloadBridgeState_.Bridge_action = (byte)bridgeAction.BRIDGE_ACTION_JOYSTICK_FLASHING_MODE; 
            DAP_bridge_state_st* v_2 = &tmp_2;
            byte* p_2 = (byte*)v_2;
            tmp_2.payloadFooter_.checkSum = Plugin.checksumCalc(p_2, sizeof(payloadHeader) + sizeof(payloadBridgeState));
            length = sizeof(DAP_bridge_state_st);
            byte[] newBuffer_2 = new byte[length];
            newBuffer_2 = Plugin.getBytes_Bridge(tmp_2);
            if (Plugin.ESPsync_serialPort.IsOpen)
            {
                try
                {
                    // clear inbuffer 
                    Plugin.ESPsync_serialPort.DiscardInBuffer();
                    // send query command
                    Plugin.ESPsync_serialPort.Write(newBuffer_2, 0, newBuffer_2.Length);
                }
                catch (Exception caughtEx)
                {
                    string errorMessage = caughtEx.Message;
                    TextBox2.Text = errorMessage;
                }
            }
        }

        unsafe private void btn_Bridge_joysitck_debug_Click(object sender, RoutedEventArgs e)
        {
            DAP_bridge_state_st tmp_2;
            int length;
            tmp_2.payLoadHeader_.version = (byte)Constants.pedalConfigPayload_version;
            tmp_2.payLoadHeader_.payloadType = (byte)Constants.bridgeStatePayloadType;
            tmp_2.payLoadHeader_.PedalTag = (byte)indexOfSelectedPedal_u;
            tmp_2.payloadFooter_.enfOfFrame0_u8 = ENDOFFRAMCHAR[0];
            tmp_2.payloadFooter_.enfOfFrame1_u8 = ENDOFFRAMCHAR[1];
            tmp_2.payLoadHeader_.startOfFrame0_u8 = STARTOFFRAMCHAR[0];
            tmp_2.payLoadHeader_.startOfFrame1_u8 = STARTOFFRAMCHAR[1];
            tmp_2.payloadBridgeState_.unassignedPedalCount = 0;
            tmp_2.payloadBridgeState_.Pedal_availability_0 = 0;
            tmp_2.payloadBridgeState_.Pedal_availability_1 = 0;
            tmp_2.payloadBridgeState_.Pedal_availability_2 = 0;
            tmp_2.payloadBridgeState_.Bridge_action = (byte)bridgeAction.BRIDGE_ACTION_JOYSTICK_DEBUG; //print out debug message
            DAP_bridge_state_st* v_2 = &tmp_2;
            byte* p_2 = (byte*)v_2;
            tmp_2.payloadFooter_.checkSum = Plugin.checksumCalc(p_2, sizeof(payloadHeader) + sizeof(payloadBridgeState));
            length = sizeof(DAP_bridge_state_st);
            byte[] newBuffer_2 = new byte[length];
            newBuffer_2 = Plugin.getBytes_Bridge(tmp_2);
            if (Plugin.ESPsync_serialPort.IsOpen)
            {
                try
                {
                    // clear inbuffer 
                    Plugin.ESPsync_serialPort.DiscardInBuffer();
                    // send query command
                    Plugin.ESPsync_serialPort.Write(newBuffer_2, 0, newBuffer_2.Length);
                }
                catch (Exception caughtEx)
                {
                    string errorMessage = caughtEx.Message;
                    TextBox2.Text = errorMessage;
                }
            }
        }
        unsafe private void btn_Printlog_Click(object sender, RoutedEventArgs e)
        {

            if (_serial_monitor_window == null || !_serial_monitor_window.IsVisible)
            {

                _serial_monitor_window = new SerialMonitor_Window(this); // Create a new side window
                double screenWidth = SystemParameters.PrimaryScreenWidth;
                double screenHeight = SystemParameters.PrimaryScreenHeight;
                _serial_monitor_window.Left = screenWidth / 2 - _serial_monitor_window.Width / 2;
                _serial_monitor_window.Top = screenHeight / 2 - _serial_monitor_window.Height / 2;
                _serial_monitor_window.Show(); // Show the side window

            }

            DAP_action_st tmp = default;
            tmp.payloadHeader_.version = (byte)Constants.pedalConfigPayload_version;
            tmp.payloadHeader_.payloadType = (byte)Constants.pedalActionPayload_type;
            tmp.payloadPedalAction_.system_action_u8 = (byte)PedalSystemAction.PRINT_PEDAL_INFO;
            tmp.payloadHeader_.PedalTag = (byte)indexOfSelectedPedal_u;
            DAP_action_st* v = &tmp;
            tmp.payloadFooter_.enfOfFrame0_u8 = ENDOFFRAMCHAR[0];
            tmp.payloadFooter_.enfOfFrame1_u8 = ENDOFFRAMCHAR[1];
            tmp.payloadHeader_.startOfFrame0_u8 = STARTOFFRAMCHAR[0];
            tmp.payloadHeader_.startOfFrame1_u8 = STARTOFFRAMCHAR[1];
            byte* p = (byte*)v;
            tmp.payloadFooter_.checkSum = Plugin.checksumCalc(p, sizeof(payloadHeader) + sizeof(payloadPedalAction));
            Plugin.SendPedalAction(tmp, (byte)indexOfSelectedPedal_u);
        }

        private async void btn_Plugin_OTA_Click(object sender, RoutedEventArgs e)
        {
            UpdateSettingWindow sideWindow = new UpdateSettingWindow(Plugin.Settings, Plugin._calculations);
            double screenWidth = SystemParameters.PrimaryScreenWidth;
            double screenHeight = SystemParameters.PrimaryScreenHeight;
            sideWindow.Label_PassName.Visibility= Visibility.Hidden;
            sideWindow.textbox_PASS.Visibility= Visibility.Hidden;
            sideWindow.Label_PASS.Visibility= Visibility.Hidden;
            sideWindow.Label_SsidName.Visibility= Visibility.Hidden;
            sideWindow.textbox_SSID.Visibility= Visibility.Hidden;
            sideWindow.Label_SSID.Visibility= Visibility.Hidden;
            sideWindow.Left = screenWidth / 2 - sideWindow.Width / 2;
            sideWindow.Top = screenHeight / 2 - sideWindow.Height / 2;
            if (sideWindow.ShowDialog() == true)
            {
                string downloadUrl;
                string rsexDownloadUrl = "https://raw.githubusercontent.com/ChrGri/DIY-Sim-Racing-FFB-Pedal/develop/SimHubPlugin/Language/DiyFfbPedal.resx";
                downloadUrl = "https://github.com/ChrGri/DIY-Sim-Racing-FFB-Pedal/releases/latest/download/DiyFfbPedal.dll";
                string MSG_tmp = "Plugin will update to the latest release version";
                /*
                switch (Plugin.Settings.updateChannel)
                {
                    case 0:
                        downloadUrl = "https://raw.githubusercontent.com/ChrGri/DIY-Sim-Racing-FFB-Pedal/develop/OTA/ReleaseBuild/Plugin/DiyFfbPedal.dll";
                        rsexDownloadUrl = "https://raw.githubusercontent.com/ChrGri/DIY-Sim-Racing-FFB-Pedal/develop/OTA/ReleaseBuild/Plugin/DiyFfbPedal.resx";
                        MSG_tmp += "Stable release channel. ";
                        break;
                    case 1:
                        downloadUrl = "https://raw.githubusercontent.com/ChrGri/DIY-Sim-Racing-FFB-Pedal/develop/OTA/DevBuild/plugin/DiyFfbPedal.dll";
                        rsexDownloadUrl = "https://raw.githubusercontent.com/ChrGri/DIY-Sim-Racing-FFB-Pedal/develop/OTA/DevBuild/plugin/DiyFfbPedal.resx";
                        MSG_tmp += "Dev-Build channel. ";
                        break;
                    default:
                        downloadUrl = "https://raw.githubusercontent.com/ChrGri/DIY-Sim-Racing-FFB-Pedal/develop/OTA/ReleaseBuild/Plugin/DiyFfbPedal.dll";
                        rsexDownloadUrl = "https://raw.githubusercontent.com/ChrGri/DIY-Sim-Racing-FFB-Pedal/develop/OTA/ReleaseBuild/Plugin/DiyFfbPedal.resx";
                        MSG_tmp += "Mainline release channel. ";
                        break;
                }
                */

                MSG_tmp += "The update requires administrators permission to delete the original plugin and download the new one. If you agree, please click OK.";
                var result = System.Windows.MessageBox.Show(MSG_tmp, "Warning", MessageBoxButton.OKCancel, MessageBoxImage.Question);
                if (result == MessageBoxResult.OK)
                {
                    System.Windows.Input.Mouse.OverrideCursor = System.Windows.Input.Cursors.Wait;
                    try
                    {
                        await PluginUpdateHelper.DownloadAsync(downloadUrl, rsexDownloadUrl);
                    }
                    catch (Exception ex)
                    {
                        System.Windows.MessageBox.Show("The update could not be downloaded: " + ex.Message, "Warning", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                    finally
                    {
                        System.Windows.Input.Mouse.OverrideCursor = null;
                    }
                    System.Windows.MessageBox.Show("The update was downloaded. SimHub will now restart to install it.", "Plugin update", MessageBoxButton.OK, MessageBoxImage.Information);

                    try
                    {
                        PluginUpdateHelper.InstallAndRestart();
                    }
                    catch (Exception)
                    {
                        MSG_tmp = "The update not completed, please try again";
                        result = System.Windows.MessageBox.Show(MSG_tmp, "Warning", MessageBoxButton.OKCancel, MessageBoxImage.Question);
                    }
                }
            }
            
            
        }

        private void btn_rudder_export_config_Click(object sender, RoutedEventArgs e)
        {
            using (System.Windows.Forms.SaveFileDialog saveFileDialog = new System.Windows.Forms.SaveFileDialog())
            {
                readRudderSettingToConfig();
                saveFileDialog.Title = "Datei speichern";
                saveFileDialog.Filter = "Textdateien (*.json)|*.json";
                string currentDirectory = Directory.GetCurrentDirectory();
                saveFileDialog.InitialDirectory = currentDirectory + "\\PluginsData\\Common";

                if (saveFileDialog.ShowDialog() == DialogResult.OK)
                {
                    string fileName = saveFileDialog.FileName;
                    dap_config_st_rudder.payloadHeader_.version = (byte)Constants.pedalConfigPayload_version;
                    var stream1 = new MemoryStream();
                    var writer = JsonReaderWriterFactory.CreateJsonWriter(stream1, Encoding.UTF8, true, true, "  ");
                    var serializer = new DataContractJsonSerializer(typeof(DAP_config_st));
                    serializer.WriteObject(writer, dap_config_st_rudder);
                    writer.Flush();

                    stream1.Position = 0;
                    StreamReader sr = new StreamReader(stream1);
                    string jsonString = sr.ReadToEnd();

                    // Check if file already exists. If yes, delete it.     
                    if (File.Exists(fileName))
                    {
                        File.Delete(fileName);
                    }
                    System.IO.File.WriteAllText(fileName, jsonString);
                    TextBox2.Text = "Save " + saveFileDialog.FileName;
                }
            }
        }
        private void btn_Assignment_Click(object sender, RoutedEventArgs e)
        {
            NavigateToSystemWirelessTab();
        }
        private void Btn_OpenLanguageDownload_Click(object sender, RoutedEventArgs e)
        {
            var languageWindow = new DiyFfbPedal.UIElement.LanguageDownloadWindow();
            
            languageWindow.ShowDialog();
        }

        private void btn_USB_Flash_Click(object sender, RoutedEventArgs e)
        {
            // Open the new flasher window and pass the plugin reference to handle serial port locks
            var flasherWindow = new DiyFfbPedal.UIFunction.FirmwareFlasherWindow(Plugin);
            flasherWindow.ShowDialog();
        }

        private void btn_PluginUpdate_Click(object sender, RoutedEventArgs e)
        {
            var updaterWindow = new DiyFfbPedal.UIFunction.PluginUpdaterWindow(Plugin);
            updaterWindow.ShowDialog();
        }
    }
}
