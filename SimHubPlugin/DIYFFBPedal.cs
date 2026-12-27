using FMOD;
using GameReaderCommon;
using log4net.Plugin;
using NCalc;

//using log4net.Plugin;
using SimHub.Plugins;
using SimHub.Plugins.DataPlugins.DataCore;
using SimHub.Plugins.DataPlugins.RGBMatrixDriver.Settings;
using SimHub.Plugins.DataPlugins.ShakeItV3.UI.Effects;
using SimHub.Plugins.OutputPlugins.Dash.GLCDTemplating;
using System;
using System.Collections.Generic;
using System.IO.Ports;
using System.Linq;
using System.Media;
using System.Net.Configuration;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Windows.UI.Notifications;
using static System.Net.Mime.MediaTypeNames;
using IPlugin = SimHub.Plugins.IPlugin;





namespace DiyFfbPedal
{
    [PluginDescription("The Plugin was for FFB pedal, To tune the pedal parameters and communicates with the pedal over USB.")]
    [PluginAuthor("OpenSource")]
    [PluginName("DIY FFB pedal plugin")]
    public partial class DIY_FFB_Pedal : IPlugin, IDataPlugin, IWPFSettingsV2
    {
        public CalculationVariables _calculations;
        public PluginManager pluginHandle;// = this;

        public bool sendAbsSignal = false;
		public DAP_config_st dap_config_initial_st;
        public byte[] rpm_last_value = new byte[4] { 0, 0, 0, 0 };
        public double g_force_last_value = 128;
        public byte Road_impact_last = 0;
        public byte game_running_index = 0 ;
        public uint testValue = 0;
        public uint[] profile_flag = new uint[4] { 0,0,0,0};
        public uint[] select_button_flag = new uint[2] { 0, 0, };// define the up and down selection
        public uint slotA_flag = 0;
        public uint slotB_flag = 0;
        public uint slotC_flag = 0;
        public uint slotD_flag = 0;
        public uint sendconfig_flag = 0;
        public DIYFFBPedalControlUI wpfHandle;
        public uint in_game_flag = 0; // check current game is off or pause
        //public string current_profile = "NA" ;
        //public uint profile_index = 0;
        //public uint Page_update_flag = 0;
        public bool binding_check=false;
        public bool pedal_select_update_flag = false;
        public string current_pedal = "NA";
        public string current_action = "NA";
        public bool Page_update_flag =false;
        public uint overlay_display = 0;
        public string simhub_theme_color = "#7E87CEFA";
        public uint debug_value = 0;
        public bool Rudder_enable_flag=false;
        public bool clear_action = false;
        public bool Rudder_status = false;
        public bool Rudder_brake_enable_flag = false;
        public bool Rudder_brake_status = false;
        public byte pedal_state_in_ratio = 0;
        /// <summary>Pedal travel of each pedal (0..65535). The game output is in rawGameOutput.</summary>
        public ushort[] rawPedalPos = new ushort[3] { 0, 0, 0 };
        /// <summary>Value each pedal sends to the game, after max output and output curve (0..65535).</summary>
        public ushort[] rawGameOutput = new ushort[3] { 0, 0, 0 };
        //public bool Sync_esp_connection_flag=false;
        public byte PedalErrorCode = 0;
        public byte PedalErrorIndex = 0;
        public byte[] random_pedal_action_interval=new byte[3] { 50,51,53};
        public byte Rudder_RPM_Effect_last_value = 0;
        public byte Rudder_G_last_value = 0;
        public bool MSFS_status = false;
        public byte Rudder_Wind_Force_last_value = 0;
        public bool MSFS_Plugin_Status = false;
        public string Simhub_version = "";
        public bool Version_Check_Simhub_MSFS = false;
        public byte[] Rudder_Pedal_idx = new byte[2] { 1, 2 };

        /// <summary>
        /// Resolves the rudder pedal pair (left = lower pedal id, right = higher id) from the
        /// rudderPedalPair setting and the connected pedals (index 0 clutch, 1 brake, 2 throttle).
        /// Returns false if the chosen pair is not connected.
        /// </summary>
        public static bool ResolveRudderPedalPair(uint pairSetting, bool[] connected, out byte left, out byte right)
        {
            left = 1; right = 2;
            bool c = connected != null && connected.Length > 0 && connected[0];
            bool b = connected != null && connected.Length > 1 && connected[1];
            bool t = connected != null && connected.Length > 2 && connected[2];
            switch (pairSetting)
            {
                case 1: left = 0; right = 2; return c && t;
                case 2: left = 1; right = 2; return b && t;
                case 3: left = 0; right = 1; return c && b;
                default:
                    if (c && t) { left = 0; right = 2; return true; }
                    if (b && t) { left = 1; right = 2; return true; }
                    if (c && b) { left = 0; right = 1; return true; }
                    return false;
            }
        }

        /// <summary>Rudder enable action code for the current Rudder_Pedal_idx pair.</summary>
        public byte RudderEnableActionCode(bool helicopter)
        {
            byte left = Rudder_Pedal_idx[0];
            byte right = Rudder_Pedal_idx[1];
            if (right == 2 && left == 0)
                return (byte)(helicopter ? RudderAction.EnableHeliRudderThreePedals : RudderAction.EnableRudderThreePedals);
            if (right == 2 && left == 1)
                return (byte)(helicopter ? RudderAction.EnableHeliRudderTwoPedals : RudderAction.EnableRudderTwoPedals);
            return (byte)(helicopter ? RudderAction.EnableHeliRudderBrakeClutch : RudderAction.EnableRudderBrakeClutch);
        }
        public string Current_Game = "";
        public string Current_Car = "";
        private DateTime lastRunningGameSeenUtc = DateTime.MinValue;
        private bool autoProfileStateCleared = true;
        public byte TrackSurfaceCondition = 0;
        //public bool[] PedalConfigRead_b = new bool[3] { false, false, false };
        public bool[] isCdcSerial = new bool[3] { false, false, false };
        public List<VidPidResult> comportList = new List<VidPidResult>();
        private const float actionIntervalTolerance = 0.5f;
        public bool flightRpmEffectsStatus_last = false;
        public bool flightGforceEffects_last = false;
        public bool IsGameChanged = true;
        public ProfileService ProfileServicePlugin;
        public ConfigListService ConfigService;
        public ConfigLiveService ConfigLiveService;
        public HardwareGuardService HardwareGuard;
        public ServoService ServoService;
        public HidDeviceController BridgeHidService;
        public BridgeHidPacketService BridgeHidPackets;
        public ConnectionMonitorService ConnectionMonitor;
        public WebApiServer WebServer { get; private set; }
        public EffectPipelineUdpListener EffectUdpListener { get; private set; }
        // user effect scripts streamed as offset samples to the pedals
        public EffectPipelineEngine EffectPipelines;
        public string currentGame= null;
        public PedalStatus PedalStatusInstance = new PedalStatus();
        public DAP_config_st[] dap_config_st = new DAP_config_st[3];
        public bool[] dap_config_initialized = new bool[3];
        //public vJoyInterfaceWrap.vJoy joystick;

        //effect trigger timer
        DateTime[] Action_currentTime = new DateTime[3];
        DateTime[] Action_lastTime = new DateTime[3];
        

        // ABS trigger timer
        DateTime absTrigger_currentTime = DateTime.UtcNow;
        DateTime absTrigger_lastTime = DateTime.UtcNow;

        //G force timer
        DateTime GTrigger_currentTime = DateTime.UtcNow;
        DateTime GTrigger_lastTime = DateTime.UtcNow;

        //Road effect
        DateTime RoadTrigger_currentTime = DateTime.UtcNow;
        DateTime RoadTrigger_lastTime = DateTime.UtcNow;
        //Rudder update
        DateTime Rudder_Action_currentTime = DateTime.UtcNow;
        DateTime Rudder_Action_lastTime = DateTime.UtcNow;

        

        //https://www.c-sharpcorner.com/uploadfile/eclipsed4utoo/communicating-with-serial-port-in-C-Sharp/
        public SerialPort[] _serialPort = new SerialPort[4] {new SerialPort("COM7", 921600, Parity.None, 8, StopBits.One),
            new SerialPort("COM7", 921600, Parity.None, 8, StopBits.One),
            new SerialPort("COM7", 921600, Parity.None, 8, StopBits.One),new SerialPort("COM7", 921600, Parity.None, 8, StopBits.One)};

        public SerialPort ESPsync_serialPort = new SerialPort("COM7", 3000000, Parity.None, 8, StopBits.One);

        //for (byte pedalIdx_lcl = 0; pedalIdx_lcl< 3; pedalIdx_lcl++)
        //{
        //    _serialPortt[pedalIdx_lcl].RtsEnable = false;
        //    _serialPort[pedalIdx_lcl].DtrEnable = true;
        //}   




        public byte[] STARTOFFRAMCHAR = { 0xAA, 0x55 };
        public byte[] ENDOFFRAMCHAR = { 0xAA, 0x56 };


        public bool[] connectSerialPort = { false, false, false };


        public DIYFFBPedalSettings Settings { get; set; }



        /// <summary>
        /// Instance of the current plugin manager
        /// </summary>
        public PluginManager PluginManager { get; set; }

        /// <summary>
        /// Gets the left menu icon. Icon must be 24x24 and compatible with black and white display.
        /// </summary>
        public ImageSource PictureIcon => this.ToIcon(Properties.Resources.sdkmenuicon);

        /// <summary>
        /// Gets a short plugin title to show in left menu. Return null if you want to use the title as defined in PluginName attribute.
        /// </summary>
        public string LeftMenuTitle => "FFB Pedal Dashboard";
        //public string LeftMenuTitle => "DIY FFB Pedal";

        /// <summary>
        /// Called one time per game data update, contains all normalized game data,
        /// raw data are intentionnally "hidden" under a generic object type (A plugin SHOULD NOT USE IT)
        ///
        /// This method is on the critical path, it must execute as fast as possible and avoid throwing any error
        ///
        /// </summary>
        /// <param name="pluginManager"></param>
        /// <param name="data">Current game data, including current and previous data frame.</param>
        /// 
        unsafe public UInt16 checksumCalc(byte* data, int length)
        {
            uint sum1 = 0;
            uint sum2 = 0;
            while (length > 0)
            {
                int block = length > 20 ? 20 : length;
                length -= block;
                while (block-- > 0)
                {
                    sum1 += *data++;
                    sum2 += sum1;
                }
                sum1 %= 255;
                sum2 %= 255;
            }
            return (UInt16)((sum2 << 8) | sum1);
        }

        unsafe public UInt16 checksumCalcArray(byte[] data, int length)
        {
            if (data == null || length == 0) return 0;
            fixed (byte* p = data)
            {
                return checksumCalc(p, length);
            }
        }
        unsafe public byte[] getBytesConfig(DAP_config_st aux)
        {
            byte[] myBuffer = new byte[sizeof(DAP_config_st)];
            fixed (byte* p = myBuffer) { *(DAP_config_st*)p = aux; }
            return myBuffer;
        }
        unsafe public byte[] getBytes_Action(DAP_action_st aux)
        {
            byte[] myBuffer = new byte[sizeof(DAP_action_st)];
            fixed (byte* p = myBuffer) { *(DAP_action_st*)p = aux; }
            return myBuffer;
        }
        unsafe public byte[] getBytes_Bridge(DAP_bridge_state_st aux)
        {
            byte[] myBuffer = new byte[sizeof(DAP_bridge_state_st)];
            fixed (byte* p = myBuffer) { *(DAP_bridge_state_st*)p = aux; }
            return myBuffer;
        }

        unsafe public byte[] getBytes_HidMessage(Dap_hidmessage_st aux)
        {
            byte[] myBuffer = new byte[sizeof(Dap_hidmessage_st)];
            fixed (byte* p = myBuffer) { *(Dap_hidmessage_st*)p = aux; }
            return myBuffer;
        }

        unsafe public byte[] getBytes_Action_Ota(DAP_action_ota_st aux)
        {
            byte[] myBuffer = new byte[sizeof(DAP_action_ota_st)];
            fixed (byte* p = myBuffer) { *(DAP_action_ota_st*)p = aux; }
            return myBuffer;
        }

        unsafe public byte[] getBytes_WifiChannel(DAP_wifi_channel_st aux)
        {
            byte[] myBuffer = new byte[sizeof(DAP_wifi_channel_st)];
            fixed (byte* p = myBuffer) { *(DAP_wifi_channel_st*)p = aux; }
            return myBuffer;
        }

        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, NCalc.Expression> _ncalcExpressionCache =
            new System.Collections.Concurrent.ConcurrentDictionary<string, NCalc.Expression>();

        public string Ncalc_reading(String expression)
        {
            if (string.IsNullOrWhiteSpace(expression)) return "0";
            string value = "Error";
            try
            {
                NCalc.Expression exp;
                if (!_ncalcExpressionCache.TryGetValue(expression, out exp))
                {
                    exp = new NCalc.Expression(expression);
                    exp.ResolveParameter += delegate (string name, ParameterResolveArgs rarg)
                    {
                        rarg.Result = () => PluginManager.GetPropertyValue(name);
                    };

                    if (!exp.HasErrors())
                    {
                        _ncalcExpressionCache.TryAdd(expression, exp);
                    }
                    else
                    {
                        return "Error";
                    }
                }

                object evalResult = exp.Evaluate();
                if (evalResult != null)
                {
                    value = evalResult.ToString();
                }
            }
            catch (Exception ex)
            {
                SimHub.Logging.Current.Error(ex.Message);
            }

            return value;
        }

        
        private readonly DateTime[] consoleLastEffectAt = new DateTime[3];
        private readonly long[] consoleQueuedActions = new long[3];
        private DateTime consoleLastUpdateAt;
        private DateTime consoleLastAbsAt = DateTime.MinValue;
        private DateTime consoleLastTcAt = DateTime.MinValue;
        private string consoleStatus = "";
        public string ConsoleEffectStatus => String.IsNullOrEmpty(consoleStatus) ? "" :
            (DateTime.UtcNow - consoleLastUpdateAt > TimeSpan.FromSeconds(2)
                ? "Console: no telemetry callbacks" : consoleStatus);

        private string ConsoleOutputRoute(int pedal)
        {
            string route = Settings.Pedal_ESPNow_Sync_flag[pedal]
                ? (BridgeHidService.IsConnected ? "HID bridge" : ESPsync_serialPort.IsOpen ? "COM bridge" : "Bridge disconnected")
                : (_serialPort[pedal].IsOpen ? "Pedal COM" : "Pedal disconnected");
            string effect = Settings.ABS_enable_flag[pedal] == 1 ? (pedal == 1 ? "ABS" : "TC") : "";
            if (Settings.RPM_enable_flag[pedal] == 1) effect += " RPM";
            if (String.IsNullOrWhiteSpace(effect)) effect = "Effects off";
            return Rudder_status ? "Rudder mode blocks effects" :
                $"{route} / {effect.Trim()} / TX queued {consoleQueuedActions[pedal]}";
        }

        unsafe public void DataUpdate(PluginManager pluginManager, ref GameData data)
        {
			
			bool sendAbsSignal_local_b = false;
            bool sendTcSignal_local_b = false;
            double RPM_value =0;
            double RPM_MAX = 0;
            double _G_force = 128;
            byte WS_value = 0;
            byte Road_impact_value = 0;
            double CV1_value = 0;
            double CV2_value = 0;
            double MSFS_RPM_Value_Simhub = 0;
            double RUDDER_DEFLECTION_Simhub = 0;
            double RELATIVE_WIND_VELOCITY_BODY_Z_Simhub = 0;
            double ACCELERATION_BODY_Z_Simhub = 0;
            double ACCELERATION_BODY_Y_Simhub = 0;
            bool Flight_running_simhub = false;
            
            //bool WS_flag = false;

            string selectedGame = Convert.ToString(pluginManager.GetPropertyValue("DataCorePlugin.CurrentGame"));
            if (String.IsNullOrWhiteSpace(selectedGame)) selectedGame = data.GameName;
            // SimHub receives console telemetry without a local game process.
            // GT7 remains identifiable even while waiting for its first packet.
            bool isConsole = ConsoleEffectPolicy.IsConsoleSession(selectedGame, data.GameRunning,
                data.RunningGameProcessDetected, data.NewData != null, data.GameReplay);
            bool consoleActive = ConsoleEffectPolicy.IsActive(data.GameRunning, data.NewData != null,
                data.GamePaused, data.GameInMenu, data.GameReplay);
            bool localReplayActive = !ConsoleEffectPolicy.IsGt7(selectedGame) &&
                data.GameReplay && data.NewData != null && !data.GamePaused && !data.GameInMenu;
            bool effectTelemetryActive = (isConsole ? consoleActive : data.GameRunning) || localReplayActive;
            consoleLastUpdateAt = DateTime.UtcNow;
            if (isConsole && consoleActive)
            {
                if (data.NewData.ABSActive > 0) consoleLastAbsAt = consoleLastUpdateAt;
                if (data.NewData.TCActive > 0) consoleLastTcAt = consoleLastUpdateAt;
            }
            else
            {
                consoleLastAbsAt = consoleLastTcAt = DateTime.MinValue;
            }
            if (isConsole)
            {
                string state = consoleActive ? "Live" : data.GamePaused ? "Paused" :
                    data.GameReplay ? "Replay" : data.GameInMenu ? "Menu" : "Waiting for telemetry";
                string inputs = data.NewData == null ? "No data" :
                    $"ABS {data.NewData.ABSActive} / TC {data.NewData.TCActive} / RPM {data.NewData.Rpms:0}";
                consoleStatus = $"{selectedGame}: {state}\n{inputs}\nBrake: {ConsoleOutputRoute(1)}\nThrottle: {ConsoleOutputRoute(2)}";
            }
            else consoleStatus = "";

            string runningGame = null;
            bool gameProcessDetected = data.GameRunning || data.RunningGameProcessDetected || localReplayActive;
            if (gameProcessDetected)
            {
                runningGame = Convert.ToString(pluginManager.GetPropertyValue("DataCorePlugin.CurrentGame"));
                if (String.IsNullOrWhiteSpace(runningGame) && pluginManager.GameDescription != null)
                    runningGame = pluginManager.GameDescription.Code;
                if (String.IsNullOrWhiteSpace(runningGame)) runningGame = data.GameName;
                if (!String.IsNullOrWhiteSpace(runningGame))
                {
                    Current_Game = runningGame;
                    currentGame = runningGame;
                    lastRunningGameSeenUtc = DateTime.UtcNow;
                    autoProfileStateCleared = false;
                }
            }
            else if (!autoProfileStateCleared &&
                DateTime.UtcNow - lastRunningGameSeenUtc > TimeSpan.FromSeconds(2))
            {
                Current_Game = "";
                Current_Car = "";
                currentGame = null;
                ProfileServicePlugin.ClearAutoSwitchStatus();
                autoProfileStateCleared = true;
            }

            if (data.NewData != null && !String.IsNullOrWhiteSpace(data.NewData.CarId))
            {
                Current_Car = data.NewData.CarId.Trim();
            }

            if (Settings.profileAutoChange && (gameProcessDetected || effectTelemetryActive))
            {
                string carId = effectTelemetryActive && data.NewData != null ? data.NewData.CarId : null;
                ProfileServicePlugin.ApplyProfileAuto(runningGame ?? Current_Game, carId);
            }

            if (data.GamePaused || !effectTelemetryActive)
            {
                in_game_flag = 0;
            }
            else 
            {
                in_game_flag = 1;
            }
            //for (uint pedalIdx = 0; pedalIdx < 3; pedalIdx++)
            //{
            //    if (_serialPort[pedalIdx].IsOpen)
            //    {
            //        int receivedLength = _serialPort[pedalIdx].BytesToRead;

            //        settings.TextBox_debugOutput.Text = "Test";
            //    }
            //}


            // Send ABS signal when triggered by the game
            if (effectTelemetryActive)
            {
                //load surface condition
                TrackSurfaceCondition = 0;
                if (Current_Game == "IRacing")
                {
                    byte TrackCondition = Convert.ToByte(pluginManager.GetPropertyValue("DataCorePlugin.GameRawData.Telemetry.TrackWetness"));
                    switch (TrackCondition)
                    {
                        case 0:
                            TrackSurfaceCondition = 0;
                            break;
                        case 1:
                            TrackSurfaceCondition = (byte)TrackConditionEnum.Dry;
                            break;
                        case 2:
                            TrackSurfaceCondition = (byte)TrackConditionEnum.MostlyDry;
                            break;
                        case 3:
                            TrackSurfaceCondition = (byte)TrackConditionEnum.VeryLightWet;
                            break;
                        case 4:
                            TrackSurfaceCondition = (byte)TrackConditionEnum.LightWet;
                            break;
                        case 5:
                            TrackSurfaceCondition = (byte)TrackConditionEnum.ModeratelyWet;
                            break;
                        case 6:
                            TrackSurfaceCondition = (byte)TrackConditionEnum.VeryWet;
                            break;
                        case 7:
                            TrackSurfaceCondition = (byte)TrackConditionEnum.ExtremelyWet;
                            break;
                    }
                }
                if (Current_Game == "AssettoCorsaCompetizione")
                {
                    byte TrackCondition;
                    TrackCondition = Convert.ToByte(pluginManager.GetPropertyValue("DataCorePlugin.GameRawData.Graphics.trackGripStatus"));
                    switch (TrackCondition)
                    {
                        case 0:
                            TrackSurfaceCondition = 0;
                            break;
                        case 1:
                            TrackSurfaceCondition = (byte)TrackConditionEnum.Dry;
                            break;
                        case 2:
                            TrackSurfaceCondition = (byte)TrackConditionEnum.Dry;
                            break;
                        case 3:
                            TrackSurfaceCondition = (byte)TrackConditionEnum.LightWet;
                            break;
                        case 4:
                            TrackSurfaceCondition = (byte)TrackConditionEnum.ModeratelyWet;
                            break;
                        case 5:
                            TrackSurfaceCondition = (byte)TrackConditionEnum.VeryWet;
                            break;
                        case 6:
                            TrackSurfaceCondition = (byte)TrackConditionEnum.ExtremelyWet;
                            break;
                        default:
                            TrackSurfaceCondition = 0;
                            break;

                    }
                }

                if (data.NewData != null && (isConsole || data.OldData != null))
                {
                    if (data.NewData.ABSActive > 0)
                    {
                        sendAbsSignal_local_b = true;
                    }

                    if (data.NewData.TCActive > 0)
                    {
                        sendTcSignal_local_b = true;
                    }

                    if (isConsole)
                    {
                        // Keep short telemetry pulses across the 50 ms output interval.
                        sendAbsSignal_local_b = ConsoleEffectPolicy.HasRecentTrigger(consoleLastUpdateAt, consoleLastAbsAt);
                        sendTcSignal_local_b = ConsoleEffectPolicy.HasRecentTrigger(consoleLastUpdateAt, consoleLastTcAt);
                    }


                    // when test signal is activated, overwrite trigger signal
                    if (sendAbsSignal)
                    {
                        sendAbsSignal_local_b = true;
                        sendTcSignal_local_b = true;
                    }



                    //fill the RPM value
                    if (Settings.RPM_effect_type == 0)
                    {
                        if (data.NewData.CarSettings_MaxRPM == 0) RPM_MAX = 10000;
                        else RPM_MAX = data.NewData.CarSettings_MaxRPM;
                        RPM_value = (data.NewData.Rpms / RPM_MAX * 100);
                    }
                    else
                    {
                        if (data.NewData.MaxSpeedKmh == 0) RPM_MAX = 300;
                        else RPM_MAX = data.NewData.MaxSpeedKmh;
                        RPM_value = (data.NewData.SpeedKmh / RPM_MAX * 100);
                    }

                    
                    if (data.NewData.GlobalAccelerationG != 0)
                    {
                        _G_force = -1 * data.NewData.GlobalAccelerationG + 128;
                    }
                    else
                    {
                        _G_force = 128;
                    }

                    game_running_index = 1;
                    

                }
                else
                {
                    RPM_value = 0;
                    _G_force = 128;
                }
            }
            else
            {
                RPM_value = 0;
                _G_force = 128;
                
            }
			




            absTrigger_currentTime = DateTime.UtcNow;
            TimeSpan diff = absTrigger_currentTime - absTrigger_lastTime;
            int millisceonds = (int)diff.TotalMilliseconds;
            if (!isConsole && millisceonds <= 10)
            {
                sendAbsSignal_local_b = false;
                sendTcSignal_local_b = false;
                

            }
            else
            {
                absTrigger_lastTime = DateTime.UtcNow;
            }




            if (ConsoleEffectPolicy.ShouldProcess(isConsole, effectTelemetryActive, data.NewData != data.OldData))
            {
                // ABS/TC stays a firmware effect (time critical: triggered directly, played by the
                // pedal without the script playout delay). The other vehicle effects (engine/speed,
                // G-force, wheel slip, road impact, custom 1-4) are scripts now (effect library).
                // Bite point and the rudder effects are unchanged.
                for (uint pedalIdx = 0; pedalIdx < 3; pedalIdx++)
                {
                    bool update_flag = false;
                    DAP_action_st tmp;
                    tmp.payloadHeader_.version = (byte)Constants.pedalConfigPayload_version;
                    tmp.payloadHeader_.payloadType = (byte)Constants.pedalActionPayload_type;
                    tmp.payloadHeader_.PedalTag = (byte)pedalIdx;
                    tmp.payloadHeader_.storeToEeprom = 0;
                    tmp.payloadPedalAction_ = default;
                    tmp.payloadPedalAction_.G_value = 128;
                    tmp.payloadPedalAction_.Rudder_brake_action = (byte)(Rudder_status ? (Settings.rudderMode == 3 ? 2 : (Settings.rudderMode == 2 ? (Rudder_brake_status ? 2 : 3) : 0)) : 0);
                    if (Settings.rudderMode == 3)
                    {
                        Rudder_brake_status = Rudder_status;
                    }
                    else if (Settings.rudderMode != 2)
                    {
                        Rudder_brake_status = false;
                    }

                    //ABS on clutch/brake, TC on throttle
                    if (pedalIdx == 0 || pedalIdx == 1)
                    {
                        if (sendAbsSignal_local_b && Settings.ABS_enable_flag[pedalIdx] == 1)
                        {
                            tmp.payloadPedalAction_.triggerAbs_u8 = (byte)(TrackSurfaceCondition + 1);
                            update_flag = true;
                        }
                    }
                    if (pedalIdx == 2)
                    {
                        if (sendTcSignal_local_b && Settings.ABS_enable_flag[pedalIdx] == 1)
                        {
                            tmp.payloadPedalAction_.triggerAbs_u8 = 1;
                            update_flag = true;
                        }
                    }
                    if (isConsole && update_flag)
                    {
                        update_flag = ConsoleEffectPolicy.IsDue(DateTime.UtcNow, consoleLastEffectAt[pedalIdx]);
                    }
                    // check the update interval
                    // if connect with HID bridge, ignore the fps limit, update all the time.
                    if (update_flag && !isConsole && !BridgeHidService.IsConnected)
                    {
                        Action_currentTime[pedalIdx] = DateTime.UtcNow;
                        TimeSpan diff_action = Action_currentTime[pedalIdx] - Action_lastTime[pedalIdx];
                        int millisceonds_action = (int)diff_action.TotalMilliseconds;
                        float time_interval = (1000.0f / Settings.Pedal_action_fps[pedalIdx]) - actionIntervalTolerance;
                        if (millisceonds_action <= time_interval)
                        {
                            update_flag = false;
                        }
                        else
                        {
                            Action_lastTime[pedalIdx] = DateTime.UtcNow;
                        }
                    }

                    if (update_flag && !Rudder_status)
                    {
                        DAP_action_st* v = &tmp;
                        tmp.payloadFooter_.enfOfFrame0_u8 = ENDOFFRAMCHAR[0];
                        tmp.payloadFooter_.enfOfFrame1_u8 = ENDOFFRAMCHAR[1];
                        tmp.payloadHeader_.startOfFrame0_u8 = STARTOFFRAMCHAR[0];
                        tmp.payloadHeader_.startOfFrame1_u8 = STARTOFFRAMCHAR[1];

                        byte* p = (byte*)v;
                        tmp.payloadFooter_.checkSum = checksumCalc(p, sizeof(payloadHeader) + sizeof(payloadPedalAction));
                        bool queued = SendPedalAction(tmp, (byte)pedalIdx, isConsole);
                        if (isConsole)
                        {
                            consoleLastEffectAt[pedalIdx] = DateTime.UtcNow;
                            if (queued) consoleQueuedActions[pedalIdx]++;
                        }
                    }
                }

                // offset samples from the user effect scripts (effect pipelines)
                EffectPipelines?.Update(pluginManager,
                    effectTelemetryActive && !data.GamePaused && !data.GameInMenu);

                if (((string)pluginManager.GetPropertyValue("DataCorePlugin.CurrentGame")) == "FlightSimulator2020" || ((string)pluginManager.GetPropertyValue("DataCorePlugin.CurrentGame")) == "FlightSimulator2024"|| ((string)pluginManager.GetPropertyValue("DataCorePlugin.CurrentGame")) == "DCS")
                {
                    if (((string)pluginManager.GetPropertyValue("DataCorePlugin.CurrentGame")) == "FlightSimulator2020" || ((string)pluginManager.GetPropertyValue("DataCorePlugin.CurrentGame")) == "FlightSimulator2024")
                    {
                        MSFS_RPM_Value_Simhub = Convert.ToDouble(pluginManager.GetPropertyValue("DataCorePlugin.GameData.CarSettings_CurrentDisplayedRPMPercent"));
                        //RUDDER_DEFLECTION_Simhub = Convert.ToDouble(pluginManager.GetPropertyValue("DataCorePlugin.GameRawData.FSStatus.RUDDER_DEFLECTION")); 
                        RELATIVE_WIND_VELOCITY_BODY_Z_Simhub = Convert.ToDouble(pluginManager.GetPropertyValue("DataCorePlugin.GameRawData.FSStatus.AircraftWindZ"));
                        ACCELERATION_BODY_Z_Simhub = Convert.ToDouble(pluginManager.GetPropertyValue("DataCorePlugin.GameRawData.FSStatus.AccelerationBodyZ"));
                        ACCELERATION_BODY_Y_Simhub = Convert.ToDouble(pluginManager.GetPropertyValue("DataCorePlugin.GameRawData.FSStatus.AccelerationBodyY"));
                    }
                    else
                    {
                        MSFS_RPM_Value_Simhub = Convert.ToDouble(pluginManager.GetPropertyValue("DataCorePlugin.GameRawData.EngineInfo.Rpm.Left"));
                        //RUDDER_DEFLECTION_Simhub = Convert.ToDouble(pluginManager.GetPropertyValue("DataCorePlugin.GameRawData.FSStatus.RUDDER_DEFLECTION")); 
                        RELATIVE_WIND_VELOCITY_BODY_Z_Simhub = 0;
                        ACCELERATION_BODY_Z_Simhub = 0;
                        ACCELERATION_BODY_Y_Simhub = 0;
                    }

                    Flight_running_simhub = true;
                }
                else
                {
                    MSFS_RPM_Value_Simhub = 0;
                    //RUDDER_DEFLECTION_Simhub = 0; 
                    RELATIVE_WIND_VELOCITY_BODY_Z_Simhub = 0;
                    ACCELERATION_BODY_Z_Simhub = 0;
                    ACCELERATION_BODY_Y_Simhub = 0;
                    Flight_running_simhub = false;
                }
            }
            else
            {
                if (game_running_index == 1)
                {
                    game_running_index = 0;
                    clear_action = true;
                    if(!data.GamePaused && !data.GameInMenu && !data.GameReplay) ProfileServicePlugin.ClearAutoSwitchStatus();//clear auto profile switch status
                }
            }



            // Send ABS test signal if requested
            if (sendAbsSignal || _calculations.SendAbsSignal)
            {
                sendAbsSignal_local_b = true;
                sendTcSignal_local_b = true;
                
                DAP_action_st tmp;
                tmp.payloadHeader_.version = (byte)Constants.pedalConfigPayload_version;
                tmp.payloadHeader_.payloadType = (byte)Constants.pedalActionPayload_type;
                tmp.payloadPedalAction_.RPM_u8 = 0;
                tmp.payloadPedalAction_.G_value = 128;
                tmp.payloadPedalAction_.WS_u8 = 0;
                tmp.payloadPedalAction_.impact_value = 0;
                tmp.payloadPedalAction_.Trigger_CV_1 = 0;
                tmp.payloadPedalAction_.Trigger_CV_2 = 0;
                tmp.payloadPedalAction_.Trigger_CV_3 = 0;
                tmp.payloadPedalAction_.Trigger_CV_4 = 0;
                tmp.payloadPedalAction_.Rudder_action = 0;
                tmp.payloadPedalAction_.Rudder_brake_action = 0;

                for (uint PIDX = 0; PIDX < 3; PIDX++)
                {
                    bool update_b = false;
                    TimeSpan diff_action =  DateTime.UtcNow - Action_lastTime[PIDX];
                    int millisceonds_action = (int)diff_action.TotalMilliseconds;
                    float time_interval = (1000.0f / Settings.Pedal_action_fps[PIDX]) - actionIntervalTolerance;
                    if ( millisceonds_action> 30)
                    {
                        Action_lastTime[PIDX] = DateTime.UtcNow;
                        update_b = true;
                    }

                    if (update_b)
                    {
                        tmp.payloadHeader_.PedalTag = (byte)PIDX;
                        tmp.payloadPedalAction_.triggerAbs_u8 = (byte)(PIDX == Settings.table_selected ? 1 : 0);
                        tmp.payloadFooter_.enfOfFrame0_u8 = ENDOFFRAMCHAR[0];
                        tmp.payloadFooter_.enfOfFrame1_u8 = ENDOFFRAMCHAR[1];
                        tmp.payloadHeader_.startOfFrame0_u8 = STARTOFFRAMCHAR[0];
                        tmp.payloadHeader_.startOfFrame1_u8 = STARTOFFRAMCHAR[1];

                        DAP_action_st* v = &tmp;
                        byte* p = (byte*)v;
                        tmp.payloadFooter_.checkSum = checksumCalc(p, sizeof(payloadHeader) + sizeof(payloadPedalAction));
                        SendPedalAction(tmp, (byte)PIDX);
                    }

                }
                    

            }
            if (Rudder_enable_flag)
            {
                if (Rudder_status == false)
                {
                    Rudder_status = true;
                }
                else
                {
                    Rudder_status = false;
                }
                if (_calculations.Rudder_status == false)
                {
                    _calculations.Rudder_status = true;
                }
                else
                {
                    _calculations.Rudder_status = false;
                }
                DAP_action_st tmp;
                tmp.payloadHeader_.version = (byte)Constants.pedalConfigPayload_version;
                tmp.payloadHeader_.payloadType = (byte)Constants.pedalActionPayload_type;                    
                tmp.payloadPedalAction_.triggerAbs_u8 = 0;
                tmp.payloadPedalAction_.RPM_u8 = 0;
                tmp.payloadPedalAction_.G_value = 128;
                tmp.payloadPedalAction_.WS_u8 = 0;
                tmp.payloadPedalAction_.impact_value = 0;
                tmp.payloadPedalAction_.Trigger_CV_1 = 0;
                tmp.payloadPedalAction_.Trigger_CV_2 = 0;
                tmp.payloadPedalAction_.Trigger_CV_3 = 0;
                tmp.payloadPedalAction_.Trigger_CV_4 = 0;
                if (!Rudder_status)
                {
                    tmp.payloadPedalAction_.Rudder_action = (byte)RudderAction.ClearRudderStatus;
                    Rudder_brake_status = false;
                }
                else
                {
                    tmp.payloadPedalAction_.Rudder_action = RudderEnableActionCode(Settings.rudderMode == 1);
                }

                
                if (Settings.rudderMode == 3)
                {
                    Rudder_brake_status = Rudder_status;
                    tmp.payloadPedalAction_.Rudder_brake_action = 2;
                }
                else if (Settings.rudderMode == 2)
                {
                    tmp.payloadPedalAction_.Rudder_brake_action = (byte)(Rudder_brake_status ? 2 : 3);
                }
                else
                {
                    Rudder_brake_status = false;
                    tmp.payloadPedalAction_.Rudder_brake_action = 0;
                }

                for (uint i = 0; i < 2; i++)
                {
                    uint PIDX = Rudder_Pedal_idx[i];
                    tmp.payloadHeader_.PedalTag = (byte)PIDX;
                    DAP_action_st* v = &tmp;
                    tmp.payloadFooter_.enfOfFrame0_u8 = ENDOFFRAMCHAR[0];
                    tmp.payloadFooter_.enfOfFrame1_u8 = ENDOFFRAMCHAR[1];
                    tmp.payloadHeader_.startOfFrame0_u8 = STARTOFFRAMCHAR[0];
                    tmp.payloadHeader_.startOfFrame1_u8 = STARTOFFRAMCHAR[1];
                    byte* p = (byte*)v;
                    tmp.payloadFooter_.checkSum = checksumCalc(p, sizeof(payloadHeader) + sizeof(payloadPedalAction));
                    SendPedalAction(tmp, (byte)PIDX);
                    System.Threading.Thread.Sleep(100);
                }
                Rudder_enable_flag = false;
                SystemSounds.Beep.Play();

            }

            //Rudder effect runtine
            //check MSFS plugin version
            if (((string)pluginManager.GetPropertyValue("FlightPlugin.MSFS_PLUGIN_VERSION")) == "1.0.0.0")
            {
                MSFS_Plugin_Status = true;
            }
            else
            {
                MSFS_Plugin_Status = false;
            }

            if (Rudder_status)
            {
                if (MSFS_Plugin_Status || Flight_running_simhub)
                {
                    if (Convert.ToByte(pluginManager.GetPropertyValue("FlightPlugin.IS_MSFS_DATA_UPDATING")) == 1)
                    {
                        MSFS_status = true;

                    }
                    else
                    {
                        if (MSFS_status)
                        {
                            clear_action = true;
                            MSFS_status = false;
                        }
                    }
                    if (MSFS_status || Flight_running_simhub)
                    {
                        Rudder_Action_currentTime = DateTime.UtcNow;
                        TimeSpan diff_action = Rudder_Action_currentTime - Rudder_Action_lastTime;
                        int millisceonds_action = (int)diff_action.TotalMilliseconds;
                        
                        if (millisceonds_action > 40)
                        {
                            bool Rudder_Effect_update_b = false;
                            DAP_action_st tmp;
                            tmp.payloadHeader_.version = (byte)Constants.pedalConfigPayload_version;
                            tmp.payloadHeader_.payloadType = (byte)Constants.pedalActionPayload_type;
                            tmp.payloadPedalAction_.triggerAbs_u8 = 0;
                            tmp.payloadPedalAction_.RPM_u8 = Rudder_RPM_Effect_last_value;
                            tmp.payloadPedalAction_.G_value = 128;
                            tmp.payloadPedalAction_.WS_u8 = 0;
                            tmp.payloadPedalAction_.impact_value = Rudder_G_last_value;
                            //tmp.payloadPedalAction_.impact_value = 0;
                            tmp.payloadPedalAction_.Trigger_CV_1 = 0;
                            tmp.payloadPedalAction_.Trigger_CV_2 = 0;
                            tmp.payloadPedalAction_.Trigger_CV_3 = 0;
                            tmp.payloadPedalAction_.Trigger_CV_4 = 0;
                            tmp.payloadPedalAction_.Rudder_action = 0;
                            tmp.payloadPedalAction_.Rudder_brake_action = 0;
                            //action here

                            //RPM effect
                            if (Settings.Rudder_RPM_effect_b)
                            {
                                flightRpmEffectsStatus_last = true;
                                byte Rudder_RPM_value = 0;
                                if (MSFS_Plugin_Status)
                                {
                                    Rudder_RPM_value = Convert.ToByte(pluginManager.GetPropertyValue("FlightPlugin.FlightData.GENERAL_ENG_PCT_MAX_RPM_1"));
                                }
                                else
                                {
                                    if (Flight_running_simhub)
                                    {
                                        Rudder_RPM_value = (byte)MSFS_RPM_Value_Simhub;
                                    }
                                }




                                if (Math.Abs(Rudder_RPM_value - Rudder_RPM_Effect_last_value) > 3)
                                {
                                    tmp.payloadPedalAction_.RPM_u8 = Rudder_RPM_value;
                                    Rudder_Effect_update_b = true;
                                    Rudder_Action_lastTime = DateTime.UtcNow;
                                    Rudder_RPM_Effect_last_value = Rudder_RPM_value;
                                }
                            }
                            else
                            {
                                if (Rudder_RPM_Effect_last_value!=0)
                                {
                                    Rudder_RPM_Effect_last_value = 0;
                                    Rudder_Effect_update_b = true;
                                    tmp.payloadPedalAction_.RPM_u8 = Rudder_RPM_Effect_last_value;
                                }
                                Rudder_RPM_Effect_last_value = 0;
                            }

                            if (Settings.Rudder_ACC_effect_b)
                            {
                                flightGforceEffects_last = true;
                                double Rudder_Wind_Froce_Ratio = 0;

                                double RELATIVE_WIND_VELOCITY_BODY_Z = 0;
                                double Rudder_Radians = 0;
                                double Rudder_G_value_dz = 0;
                                double Rudder_G_value_dy = 0;
                                if (MSFS_Plugin_Status)
                                {
                                    Rudder_G_value_dz = Convert.ToDouble(pluginManager.GetPropertyValue("FlightPlugin.FlightData.ACCELERATION_BODY_Z"));
                                    Rudder_G_value_dy = Convert.ToDouble(pluginManager.GetPropertyValue("FlightPlugin.FlightData.ACCELERATION_BODY_Y"));
                                    RELATIVE_WIND_VELOCITY_BODY_Z = Math.Abs(Convert.ToDouble(pluginManager.GetPropertyValue("FlightPlugin.FlightData.RELATIVE_WIND_VELOCITY_BODY_Z")));
                                    Rudder_Radians = Math.Abs(Convert.ToDouble(pluginManager.GetPropertyValue("FlightPlugin.FlightData.RUDDER_DEFLECTION")));
                                }
                                if (Flight_running_simhub && !MSFS_Plugin_Status)
                                {
                                    Rudder_G_value_dz = ACCELERATION_BODY_Z_Simhub;
                                    Rudder_G_value_dy = ACCELERATION_BODY_Y_Simhub;
                                    RELATIVE_WIND_VELOCITY_BODY_Z = RELATIVE_WIND_VELOCITY_BODY_Z_Simhub;
                                    Rudder_Radians = RUDDER_DEFLECTION_Simhub;
                                }
                                if (Settings.Rudder_ACC_WindForce)
                                {

                                    double Rudder_Wind_Force = Math.Sin(Rudder_Radians) * RELATIVE_WIND_VELOCITY_BODY_Z;
                                    Rudder_Wind_Force_last_value = (Byte)Rudder_Wind_Force;
                                    double Max_Wind_Force = 100;
                                    Rudder_Wind_Force = Math.Min(Max_Wind_Force, Rudder_Wind_Force);//clipping max force
                                    Rudder_Wind_Froce_Ratio = 0.5 * 100 * (Rudder_Wind_Force / Max_Wind_Force);
                                }
                                //G-effect
                                double Rudder_G_percent = 0;
                                double max_G = 100;

                                double Rudder_G_value_combined = Math.Sqrt(Rudder_G_value_dz * Rudder_G_value_dz + Rudder_G_value_dy * Rudder_G_value_dy);
                                double Rudder_G_constrain = Math.Min(Rudder_G_value_combined, max_G);
                                Rudder_G_percent = Rudder_G_constrain / max_G * 100.0d;
                                double Rudder_G_Wind_combined = Math.Min(Rudder_G_percent + Rudder_Wind_Froce_Ratio, max_G);

                                if (Math.Abs(Rudder_G_last_value - Rudder_G_percent) > 2)
                                {
                                    tmp.payloadPedalAction_.impact_value = (Byte)Rudder_G_Wind_combined;
                                    Rudder_Effect_update_b = true;
                                    Rudder_Action_lastTime = DateTime.UtcNow;
                                    Rudder_G_last_value = (Byte)Rudder_G_Wind_combined;
                                }
                            }
                            else
                            {
                                if (Rudder_G_last_value!=0)
                                {
                                    Rudder_G_last_value = 0;
                                    tmp.payloadPedalAction_.impact_value = Rudder_G_last_value;
                                    Rudder_Effect_update_b = true;
                                }
                                Rudder_G_last_value = 0;

                            }




                            //Write to Pedal
                            if (Rudder_Effect_update_b)
                            {
                                for (uint i = 0; i < 2; i++)
                                {
                                    uint PIDX = Rudder_Pedal_idx[i];
                                    tmp.payloadHeader_.PedalTag = (byte)PIDX;
                                    tmp.payloadFooter_.enfOfFrame0_u8 = ENDOFFRAMCHAR[0];
                                    tmp.payloadFooter_.enfOfFrame1_u8 = ENDOFFRAMCHAR[1];
                                    tmp.payloadHeader_.startOfFrame0_u8 = STARTOFFRAMCHAR[0];
                                    tmp.payloadHeader_.startOfFrame1_u8 = STARTOFFRAMCHAR[1];
                                    DAP_action_st* v = &tmp;
                                    byte* p = (byte*)v;
                                    tmp.payloadFooter_.checkSum = checksumCalc(p, sizeof(payloadHeader) + sizeof(payloadPedalAction));
                                    SendPedalAction(tmp, (byte)PIDX);
                                }
                                Rudder_Effect_update_b = false;
                            }
                        }
                    }
                }
                
                

            }



            if (Rudder_brake_enable_flag)
            {
                if (Rudder_brake_status == false)
                {
                    Rudder_brake_status = true;
                    
                }
                else
                {
                    Rudder_brake_status = false;
                }
                SystemSounds.Beep.Play();
                DAP_action_st tmp;
                tmp.payloadHeader_.version = (byte)Constants.pedalConfigPayload_version;
                tmp.payloadHeader_.payloadType = (byte)Constants.pedalActionPayload_type;
                tmp.payloadPedalAction_.triggerAbs_u8 = 0;
                tmp.payloadPedalAction_.RPM_u8 = 0;
                tmp.payloadPedalAction_.G_value = 128;
                tmp.payloadPedalAction_.WS_u8 = 0;
                tmp.payloadPedalAction_.impact_value = 0;
                tmp.payloadPedalAction_.Trigger_CV_1 = 0;
                tmp.payloadPedalAction_.Trigger_CV_2 = 0;
                tmp.payloadPedalAction_.Trigger_CV_3 = 0;
                tmp.payloadPedalAction_.Trigger_CV_4 = 0;
                tmp.payloadPedalAction_.Rudder_action = 0;
                tmp.payloadPedalAction_.Rudder_brake_action = (byte)(Rudder_brake_status ? 2 : 3);

                for (uint i = 0; i < 2; i++)
                {
                    uint PIDX = Rudder_Pedal_idx[i];
                    tmp.payloadHeader_.PedalTag = (byte)PIDX;
                    DAP_action_st* v = &tmp;
                    tmp.payloadFooter_.enfOfFrame0_u8 = ENDOFFRAMCHAR[0];
                    tmp.payloadFooter_.enfOfFrame1_u8 = ENDOFFRAMCHAR[1];
                    tmp.payloadHeader_.startOfFrame0_u8 = STARTOFFRAMCHAR[0];
                    tmp.payloadHeader_.startOfFrame1_u8 = STARTOFFRAMCHAR[1];
                    byte* p = (byte*)v;
                    tmp.payloadFooter_.checkSum = checksumCalc(p, sizeof(payloadHeader) + sizeof(payloadPedalAction));
                    SendPedalAction(tmp, (byte)PIDX);
                }
                Rudder_brake_enable_flag = false;

            }


            if (clear_action)
            {
                
                DAP_action_st tmp;
                tmp.payloadHeader_.version = (byte)Constants.pedalConfigPayload_version;
                tmp.payloadHeader_.payloadType = (byte)Constants.pedalActionPayload_type;
                tmp.payloadPedalAction_.triggerAbs_u8 = 0;
                tmp.payloadPedalAction_.RPM_u8 = 0;
                tmp.payloadPedalAction_.G_value = 128;
                tmp.payloadPedalAction_.WS_u8 = 0;
                tmp.payloadPedalAction_.impact_value = 0;
                tmp.payloadPedalAction_.Trigger_CV_1 = 0;
                tmp.payloadPedalAction_.Trigger_CV_2 = 0;
                tmp.payloadPedalAction_.Trigger_CV_3 = 0;
                tmp.payloadPedalAction_.Trigger_CV_4 = 0;
                tmp.payloadPedalAction_.Rudder_action = 0;
                tmp.payloadPedalAction_.Rudder_brake_action = 0;
                
                Road_impact_last = 0;
                debug_value = 0;

                for (uint pedalIdx = 0; pedalIdx < 3; pedalIdx++)
                {
                    rpm_last_value[pedalIdx] = 0;

                    tmp.payloadHeader_.PedalTag = (byte)pedalIdx;
                    DAP_action_st* v = &tmp;
                    tmp.payloadFooter_.enfOfFrame0_u8 = ENDOFFRAMCHAR[0];
                    tmp.payloadFooter_.enfOfFrame1_u8 = ENDOFFRAMCHAR[1];
                    tmp.payloadHeader_.startOfFrame0_u8 = STARTOFFRAMCHAR[0];
                    tmp.payloadHeader_.startOfFrame1_u8 = STARTOFFRAMCHAR[1];
                    byte* p = (byte*)v;
                    tmp.payloadFooter_.checkSum = checksumCalc(p, sizeof(payloadHeader) + sizeof(payloadPedalAction));
                    SendPedalAction(tmp, (byte)pedalIdx);
                }
                clear_action = false;
            }

            //config sending queue function
            ConfigLiveService?.ProcessQueue(data.GameRunning);
            
            this.AttachDelegate("CurrentProfile", () => _calculations.ProfileSelected);
            pluginManager.SetPropertyValue("SelectedPedal", this.GetType(), current_pedal);
            pluginManager.SetPropertyValue("Action", this.GetType(), current_action);
            pluginManager.SetPropertyValue("ABS_effect_status", this.GetType(), Settings.ABS_enable_flag[Settings.table_selected]);
            pluginManager.SetPropertyValue("RPM_effect_status", this.GetType(), Settings.RPM_enable_flag[Settings.table_selected]);
            pluginManager.SetPropertyValue("Gforce_effect_status", this.GetType(), Settings.G_force_enable_flag[Settings.table_selected]);
            pluginManager.SetPropertyValue("WheelSlip_effect_status", this.GetType(), Settings.WS_enable_flag[Settings.table_selected]);
            pluginManager.SetPropertyValue("RoadImpact_effect_status", this.GetType(), Settings.Road_impact_enable_flag[Settings.table_selected]);
            pluginManager.SetPropertyValue("Overlay_display", this.GetType(), overlay_display);
            pluginManager.SetPropertyValue("Theme_color", this.GetType(), simhub_theme_color);
            pluginManager.SetPropertyValue("ProfileIndex", this.GetType(), _calculations.ProfileIndex);
            pluginManager.SetPropertyValue("debugvalue", this.GetType(), debug_value);
            pluginManager.SetPropertyValue("rudder_status", this.GetType(), Rudder_status);
            pluginManager.SetPropertyValue("rudder_brake_status", this.GetType(), Rudder_brake_status);
            pluginManager.SetPropertyValue("rudder_mode", this.GetType(), Settings.rudderMode);
            pluginManager.SetPropertyValue("pedal_position", this.GetType(), pedal_state_in_ratio);
            pluginManager.SetPropertyValue("PedalErrorIndex", this.GetType(), PedalErrorIndex);
            pluginManager.SetPropertyValue("PedalErrorCode", this.GetType(), PedalErrorCode);
            pluginManager.SetPropertyValue("FlightRudder_G", this.GetType(), Rudder_G_last_value);
            pluginManager.SetPropertyValue("FlightRudder_Wind_Force", this.GetType(), Rudder_Wind_Force_last_value);
            PedalStatusInstance.UpdatePluginProperties(pluginManager, PedalStatusInstance, this);
            this.AttachDelegate("CustomEffectTirggerReading1", () => CV1_value);
            this.AttachDelegate("CustomEffectTirggerReading2", () => CV2_value);
            this.AttachDelegate("WheelSlipEffectReading", () => WS_value);
            this.AttachDelegate("RoadImpactEffectReading", () => Road_impact_value);
        }

        /// <summary>
        /// Returns the settings control, return null if no settings control is required
        /// </summary>
        /// <param name="pluginManager"></param>
        /// <returns></returns>
        public System.Windows.Controls.Control GetWPFSettingsControl(PluginManager pluginManager)
        {

            return new DIYFFBPedalControlUI(this);
        }


        /// <summary>
        /// Called at plugin manager stop, close/dispose anything needed here !
        /// Plugins are rebuilt at game change
        /// </summary>
        /// <param name="pluginManager"></param>
        public void End(PluginManager pluginManager)
        {
            //disable rudder once rudder is in aciton
            if (Rudder_status)
            {
                if (wpfHandle != null)
                {
                    try
                    {
                        PedalRestartAction();
                    }
                    catch (Exception)
                    {
                    }
                }

            }
            // Save settings
            this.SaveCommonSettings("GeneralSettings", Settings);
            try { EffectUdpListener?.Dispose(); } catch { }
            try { EffectPipelines?.DisposeExternalTimer(); } catch { }
            try { WebServer?.Dispose(); } catch { }
            try { ConnectionMonitor?.Dispose(); } catch { }
            try { BridgeHidPackets?.Dispose(); } catch { }
            BridgeHidService.Dispose();
            // close serial communication
            if (wpfHandle != null)
            {
                
                try
                {
                    _calculations?._virtualController?.Dispose();
                }
                catch (Exception)
                {
                }
                
                

                for (uint pedalIdx = 0; pedalIdx < 3; pedalIdx++)
                {
                    wpfHandle.closeSerialAndStopReadCallback(pedalIdx);
                }
            }
            /*
            if (ToastNotificationManager.History.GetHistory("Pedal_notification").Count != 0)
            {
                ToastNotificationManager.History.Remove("Pedal_notification");
            }
            */
            

        }



                public void SavePluginSettings()
        {
            try { this.SaveCommonSettings("GeneralSettings", Settings); }
            catch (Exception ex) { SimHub.Logging.Current.Error("Error saving settings: " + ex.Message); }
        }

        public bool PortExists(string portName)
        {
            string[] portNames = SerialPort.GetPortNames();
            return Array.Exists(portNames, name => name.Equals(portName, StringComparison.OrdinalIgnoreCase));
        }





        /// <summary>
        /// Called once after plugins startup
        /// Plugins are rebuilt at game change
        /// </summary>
        /// <param name="pluginManager"></param>
        public void Init(PluginManager pluginManager)
        {

            pluginHandle = pluginManager;
            _calculations = new CalculationVariables();
            EffectPipelines = new EffectPipelineEngine(this);
            SimHub.Logging.Current.Info("Starting DIY FFB pedal plugin");

            // Load settings
            Settings = this.ReadCommonSettings<DIYFFBPedalSettings>("GeneralSettings", () => new DIYFFBPedalSettings());
            if (Settings.AssignedPedalMac == null || Settings.AssignedPedalMac.Length < 4)
            {
                string[] newMacs = new string[4] { "", "", "", "" };
                if (Settings.AssignedPedalMac != null)
                {
                    Array.Copy(Settings.AssignedPedalMac, newMacs, Math.Min(Settings.AssignedPedalMac.Length, 4));
                }
                Settings.AssignedPedalMac = newMacs;
            }
            if (Settings.PedalDetectedChannel == null || Settings.PedalDetectedChannel.Length < 4)
            {
                int[] newChs = new int[4] { 0, 0, 0, 0 };
                if (Settings.PedalDetectedChannel != null)
                {
                    Array.Copy(Settings.PedalDetectedChannel, newChs, Math.Min(Settings.PedalDetectedChannel.Length, 4));
                }
                Settings.PedalDetectedChannel = newChs;
            }
            PipelineScriptSlot.MigrateLegacySettings(Settings);
            EffectPresetFiles.SyncSlotsFromFiles(Settings);
            if (Settings.virtual_controller_axes == null || Settings.virtual_controller_axes.Length < 3)
            {
                Settings.virtual_controller_axes = new int[3] { 3, 4, 5 };
            }
            _calculations._virtualController?.SetAxisMapping(Settings.virtual_controller_axes);
            _calculations._virtualController?.SetRudderAxisIndex(Settings.virtual_controller_rudder_axis);
            _calculations._virtualController?.SetToeBrakeAxisIndex(Settings.virtual_controller_toebrake_axis);
            if (Settings.vjoy_output_flag == 1)
            {
                uint maxSlot = (uint)Math.Max(1, PluginCallback.SimHubVirtualControllerOutputService.MaxSlot);
                Settings.vjoy_order = Math.Max(1u, Math.Min(Settings.vjoy_order, maxSlot));
                _calculations._virtualController?.EnableAndConnect((int)Settings.vjoy_order);
            }
            Simhub_version = (String)pluginManager.GetPropertyValue("DataCorePlugin.SimHubVersion");
            // Declare a property available in the property list, this gets evaluated "on demand" (when shown or used in formulas)
            //this.AttachDelegate("CurrentDateTime", () => DateTime.Now);
            pluginManager.AddProperty("ProfileIndex", this.GetType(), _calculations.ProfileIndex);
            pluginManager.AddProperty("SelectedPedal", this.GetType(), current_pedal);
            pluginManager.AddProperty("Action", this.GetType(), current_action);
            pluginManager.AddProperty("ABS_effect_status", this.GetType(), Settings.ABS_enable_flag[Settings.table_selected]);
            pluginManager.AddProperty("RPM_effect_status", this.GetType(), Settings.RPM_enable_flag[Settings.table_selected]);
            pluginManager.AddProperty("Gforce_effect_status", this.GetType(), Settings.G_force_enable_flag[Settings.table_selected]);
            pluginManager.AddProperty("WheelSlip_effect_status", this.GetType(), Settings.WS_enable_flag[Settings.table_selected]);
            pluginManager.AddProperty("RoadImpact_effect_status", this.GetType(), Settings.Road_impact_enable_flag[Settings.table_selected]);
            pluginManager.AddProperty("Overlay_display", this.GetType(), overlay_display);
            pluginManager.AddProperty("Theme_color", this.GetType(), simhub_theme_color);
            pluginManager.AddProperty("debugvalue", this.GetType(), debug_value);
            pluginManager.AddProperty("rudder_status", this.GetType(), Rudder_status);
            pluginManager.AddProperty("rudder_brake_status", this.GetType(), Rudder_brake_status);
            pluginManager.AddProperty("rudder_mode", this.GetType(), Settings.rudderMode);
            pluginManager.AddProperty("pedal_position", this.GetType(), pedal_state_in_ratio);
            pluginManager.AddProperty("PedalErrorIndex", this.GetType(), PedalErrorIndex);
            pluginManager.AddProperty("PedalErrorCode", this.GetType(), PedalErrorCode);
            pluginManager.AddProperty("FlightRudder_G", this.GetType(), Rudder_G_last_value);
            pluginManager.AddProperty("FlightRudder_Wind_Force", this.GetType(), Rudder_Wind_Force_last_value);
            PedalStatusInstance.AddPluginProperties(pluginManager, PedalStatusInstance, this);

            ProfileServicePlugin = new ProfileService(this);
            ConfigService = new ConfigListService(this);
            ConfigLiveService = new ConfigLiveService(this);
            HardwareGuard = new HardwareGuardService(this);
            ServoService = new ServoService(this);
            BridgeHidService = new HidDeviceController(Constants.VendorId, Constants.BridgePid, Constants.TargetUsagePage);
            BridgeHidPackets = new BridgeHidPacketService(this);
            ConnectionMonitor = new ConnectionMonitorService(this);
            try
            {
                WebServer = new WebApiServer(this);
                WebServer.Start();
            }
            catch (Exception ex)
            {
                SimHub.Logging.Current.Warn("Failed to start WebApiServer: " + ex.Message);
            }
            try
            {
                EffectUdpListener = new EffectPipelineUdpListener(this);
                EffectUdpListener.Start();
            }
            catch (Exception ex)
            {
                SimHub.Logging.Current.Warn("Failed to start EffectPipelineUdpListener: " + ex.Message);
            }
            EnsureFolderExistsAndProcess();
            DefaultConfigInitializing();
            for (uint pedalIdx = 0; pedalIdx < 3; pedalIdx++)
            {
                dap_config_st[pedalIdx] = DefaultConfig;
                dap_config_st[pedalIdx].payloadPedalConfig_.pedal_type = (byte)pedalIdx;
                dap_config_st[pedalIdx].payloadHeader_.PedalTag = (byte)pedalIdx;
                if (HardwareGuard != null)
                {
                    dap_config_st[pedalIdx] = HardwareGuard.Protect((int)pedalIdx, dap_config_st[pedalIdx], notify: false);
                }
                dap_config_initialized[pedalIdx] = true;
            }
            DefaultProfile = new DAP_system_profile_cls();

            for (uint pedali = 0; pedali < 3; pedali++)
            {
                Action_currentTime[pedali] = new DateTime();
                Action_currentTime[pedali] = DateTime.UtcNow;
                Action_lastTime[pedali] = new DateTime();
                Action_lastTime[pedali] = DateTime.UtcNow;
            }

            //get version length
            int Version_text_length = Simhub_version.Length;
            //if (Simhub_version[Version_text_length - 2] == 'b')
            if (Simhub_version.Contains("b"))
            {
                Version_Check_Simhub_MSFS = false;
            }
            else
            {
                Version inputVersion = new Version(Simhub_version);
                string MSFS_Version_Above = "9.5.99";
                Version versionThreshold = new Version(MSFS_Version_Above);
                if (inputVersion > versionThreshold)
                {
                    Version_Check_Simhub_MSFS = true;
                }
                else
                {
                    Version_Check_Simhub_MSFS = false;
                }
            }


            Version_Check_Simhub_MSFS = true;

            this.AddAction("ApplyProfile", (a, b) =>
            {
                var foundItem = this.ProfileServicePlugin.ProfileList.FirstOrDefault(item => item.FileName == _calculations.ProfileSelected);
                if (foundItem != null) ProfileServicePlugin.ApplyProfile(foundItem.FullPath);
                _calculations.ProfileEditing = _calculations.ProfileSelected;
                wpfHandle.SystemProfile_TabNew.ApplyProfileOnUiWithPath(foundItem.FullPath);
                SimHub.Logging.Current.Info("Apply Profile");
                current_action = "Apply Profile";
            });
            for (int i = 0; i < 6; i++)
            {
                int index = i;
                if (Settings.ProfileShortcutName[index] != string.Empty)
                {
                    this.AddAction(Settings.ProfileShortcutName[index], (a, b) =>
                    {
                        var foundItem = this.ProfileServicePlugin.ProfileList.FirstOrDefault(item => item.FileName == Settings.ProfileShortcut[index]);
                        if (foundItem != null)
                        {
                            _calculations.ProfileIndex = this.ProfileServicePlugin.ProfileList.IndexOf(foundItem);
                            ProfileServicePlugin.ApplyProfile(foundItem.FullPath);
                            _calculations.ProfileEditing = foundItem.FileName;
                            _calculations.ProfileSelected = _calculations.ProfileEditing;
                            wpfHandle.SystemProfile_TabNew.ApplyProfileOnUiWithPath(foundItem.FullPath);
                            wpfHandle.ToastNotification("Profile:"+ foundItem.FileName,"Applied");
                        }

                        SimHub.Logging.Current.Info("Apply" + Settings.ProfileShortcutName[index]);
                        current_action = "Apply" + Settings.ProfileShortcutName[index];
                    });
                }
            }


            this.AddAction("PreviousProfile", (a, b) =>
            {
                if(ProfileServicePlugin.ProfileList.Count() > 0)
                {
                    if (_calculations.ProfileIndex == -1)
                    {
                        if (_calculations.ProfileEditing != string.Empty)
                        {
                            var foundItem = this.ProfileServicePlugin.ProfileList.FirstOrDefault(item => item.FileName == _calculations.ProfileEditing);
                            _calculations.ProfileIndex = this.ProfileServicePlugin.ProfileList.IndexOf(foundItem);

                        }
                        else
                        {
                            _calculations.ProfileIndex = 0;

                        }
                    }
                    else
                    {
                        var foundItem = this.ProfileServicePlugin.ProfileList.FirstOrDefault(item => item.FileName == _calculations.ProfileEditing);
                        _calculations.ProfileIndex = this.ProfileServicePlugin.ProfileList.IndexOf(foundItem);
                        if (_calculations.ProfileIndex == 0)
                        {
                            _calculations.ProfileIndex = ProfileServicePlugin.ProfileList.Count()-1;
                        }
                        else
                        {
                            _calculations.ProfileIndex--;
                        }
                    }
                    //ApplyProfile(ProfileList[_calculations.ProfileIndex].FullPath);
                    _calculations.ProfileEditing = ProfileServicePlugin.ProfileList[_calculations.ProfileIndex].FileName;
                    _calculations.ProfileSelected = _calculations.ProfileEditing;
                }
                SimHub.Logging.Current.Info("PreviousProfile");
                current_action = "Previous Profile";
            });

            this.AddAction("NextProfile", (a, b) =>
            {
                if (ProfileServicePlugin.ProfileList.Count() > 0)
                {
                    if (_calculations.ProfileIndex == -1)
                    {
                        if (_calculations.ProfileEditing != string.Empty)
                        {
                            var foundItem = this.ProfileServicePlugin.ProfileList.FirstOrDefault(item => item.FileName == _calculations.ProfileEditing);
                            _calculations.ProfileIndex = this.ProfileServicePlugin.ProfileList.IndexOf(foundItem);

                        }
                        else
                        {
                            _calculations.ProfileIndex = 0;

                        }
                    }
                    else
                    {
                        var foundItem = this.ProfileServicePlugin.ProfileList.FirstOrDefault(item => item.FileName == _calculations.ProfileEditing);
                        _calculations.ProfileIndex = this.ProfileServicePlugin.ProfileList.IndexOf(foundItem);
                        _calculations.ProfileIndex++;
                        if (_calculations.ProfileIndex > ProfileServicePlugin.ProfileList.Count - 1) _calculations.ProfileIndex = 0;
                    }
                    //ApplyProfile(ProfileList[_calculations.ProfileIndex].FullPath);
                    _calculations.ProfileEditing = ProfileServicePlugin.ProfileList[_calculations.ProfileIndex].FileName;
                    _calculations.ProfileSelected = _calculations.ProfileEditing;
                }
                SimHub.Logging.Current.Info("NextProfile");
                current_action = "Next Profile";
            });
            this.AddAction("NextPedal", (a, b) =>
            {
                Settings.table_selected++;
                if (Settings.table_selected > 2)
                {
                    Settings.table_selected = 0;
                }
                Page_update_flag = true;
                SimHub.Logging.Current.Info("NextPedal");
                current_action = "Next Pedal";
            });
            this.AddAction("PreviousPedal", (a, b) =>
            {
                
                if (Settings.table_selected == 0)
                {
                    Settings.table_selected = 2;
                }
                else
                {
                    Settings.table_selected--;
                }
                Page_update_flag = true;
                SimHub.Logging.Current.Info("PreviousPedal");
                current_action = "Previous Pedal";
            });
            this.AddAction("ABStoggle", (a, b) =>
            {
                if (Settings.ABS_enable_flag[Settings.table_selected] == 0)
                {
                    Settings.ABS_enable_flag[Settings.table_selected] = 1;
                    SimHub.Logging.Current.Info("ABS on");
                    current_action = "ABS On";
                }
                else
                {
                    Settings.ABS_enable_flag[Settings.table_selected] = 0;
                    SimHub.Logging.Current.Info("ABS off");
                    current_action = "ABS Off";
                }
                Page_update_flag = true;
            });
            this.AddAction("RPMtoggle", (a, b) =>
            {
                if (Settings.RPM_enable_flag[Settings.table_selected] == 0)
                {
                    Settings.RPM_enable_flag[Settings.table_selected] = 1;
                    SimHub.Logging.Current.Info("RPM on");
                    current_action = "RPM On";
                }
                else
                {
                    Settings.RPM_enable_flag[Settings.table_selected] = 0;
                    SimHub.Logging.Current.Info("RPM off");
                    current_action = "RPM Off";
                }
                Page_update_flag = true;
            });
            this.AddAction("GforceToggle", (a, b) =>
            {
                if (Settings.table_selected == 1)
                {
                    if (Settings.G_force_enable_flag[Settings.table_selected] == 0)
                    {
                        Settings.G_force_enable_flag[Settings.table_selected] = 1;
                        SimHub.Logging.Current.Info("Gforce on");
                        current_action = "Gforce On";
                    }
                    else
                    {
                        Settings.G_force_enable_flag[Settings.table_selected] = 0;
                        SimHub.Logging.Current.Info("Gforce off");
                        current_action = "Gforce Off";
                    }
                    Page_update_flag = true;
                }

            });
            this.AddAction("WheelSliptoggle", (a, b) =>
            {
                if (Settings.WS_enable_flag[Settings.table_selected] == 0)
                {
                    Settings.WS_enable_flag[Settings.table_selected] = 1;
                    SimHub.Logging.Current.Info("WheelSlip on");
                    current_action = "Wheel Slip On";
                }
                else
                {
                    Settings.WS_enable_flag[Settings.table_selected] = 0;
                    SimHub.Logging.Current.Info("WheelSlip off");
                    current_action = "Wheel Slip Off";
                }
                Page_update_flag = true;
            });

            this.AddAction("RoadImpacttoggle", (a, b) =>
            {
                if (Settings.Road_impact_enable_flag[Settings.table_selected] == 0)
                {
                    Settings.Road_impact_enable_flag[Settings.table_selected] = 1;
                    SimHub.Logging.Current.Info("RoadImpact on");
                    current_action = "Wheel Slip On";
                }
                else
                {
                    Settings.Road_impact_enable_flag[Settings.table_selected] = 0;
                    SimHub.Logging.Current.Info("RoadImpact off");
                    current_action = "RoadImpact Off";
                }
                Page_update_flag = true;
            });

            this.AddAction("OverlayToggle", (a, b) =>
            {
                Page_update_flag = true;
                SimHub.Logging.Current.Info("OverlayToggle");               
                current_action = "OverlayToggle";
                if (overlay_display == 1)
                {
                    overlay_display = 0;
                }
                else
                {
                    overlay_display = 1;
                }
            });
            this.AddAction("Rudder Brake", (a, b) =>
            {
                Rudder_brake_enable_flag = true;
                SimHub.Logging.Current.Info("Rudder Brake");

            });
            this.AddAction("Toe Brake", (a, b) =>
            {
                Rudder_brake_enable_flag = true;
                SimHub.Logging.Current.Info("Toe Brake");

            });
            this.AddAction("Toe Brake On", (a, b) =>
            {
                if (!Rudder_brake_status)
                {
                    Rudder_brake_enable_flag = true;
                }
                SimHub.Logging.Current.Info("Toe Brake On");
            });
            this.AddAction("Toe Brake Off", (a, b) =>
            {
                if (Rudder_brake_status)
                {
                    Rudder_brake_enable_flag = true;
                }
                SimHub.Logging.Current.Info("Toe Brake Off");
            });
            this.AddAction("Airplane with Toe Brake", (a, b) =>
            {
                Rudder_brake_enable_flag = true;
                SimHub.Logging.Current.Info("Airplane with Toe Brake");

            });
            this.AddAction("Log Pedal State", (a, b) =>
            {
                if (!_calculations.dumpPedalToResponseFile[Settings.table_selected])
                {
                    _calculations.dumpPedalToResponseFile[Settings.table_selected] = true;
                }
                else
                {
                    _calculations.dumpPedalToResponseFile[Settings.table_selected] = false;
                }
                wpfHandle.ToastNotification("Log Pedal State:"+ _calculations.dumpPedalToResponseFile[Settings.table_selected], "Pedal:" + Settings.table_selected);
                SimHub.Logging.Current.Info("Log pedal state for pedal: " + Settings.table_selected);

            });




            // get WPF handler
            //wpfHandler = (SettingsControlDemo)GetWPFSettingsControl(pluginManager);

            //if (wpfHandler.)
            {
                // prepare serial port interfaces
                for (uint pedalIdx = 0; pedalIdx < 3; pedalIdx++)
                {

                    _serialPort[pedalIdx].Handshake = Handshake.None;
                    /*
                    _serialPort[pedalIdx].RtsEnable = false;
                    _serialPort[pedalIdx].DtrEnable = false;
                    */


                    if (_serialPort[pedalIdx].IsOpen)
                    {
                        System.Threading.Thread.Sleep(300);
                    }


                    try
                    {
                        _serialPort[pedalIdx].PortName = Settings.selectedComPortNames[pedalIdx];
                    }
                    catch (Exception)
                    {
                    }
                    
                    //try connect back to com port
                    if (Settings.auto_connect_flag[pedalIdx] == 1)
                    {

                        if (Settings.connect_status[pedalIdx] == 1)
                        {
                            //_serialPort[pedalIdx].PortName = Settings.selectedComPortNames[pedalIdx];
                            //SerialPort.GetPortNames
                            if (PortExists(_serialPort[pedalIdx].PortName))
                            {
                                if (_serialPort[pedalIdx].IsOpen == false)
                                {
                                    //if (wpfHandle != null)
                                    //{
                                    //    wpfHandle.openSerialAndAddReadCallback(pedalIdx);
                                    //}

                                    connectSerialPort[pedalIdx] = true;
                                }
                                else
                                {
                                    //if (wpfHandle != null)
                                    //{
                                    //    wpfHandle.closeSerialAndStopReadCallback(pedalIdx);
                                    //}
                                    //ConnectToPedal.IsChecked = false;
                                    //TextBox_debugOutput.Text = "Serialport already open, close it";
                                    //Settings.connect_status[pedalIdx] = 0;
                                    connectSerialPort[pedalIdx] = false;
                                }


                            }
                            else
                            {
                                //Settings.connect_status[pedalIdx] = 0;
                                connectSerialPort[pedalIdx] = false;
                            }
                        }
                        else
                        {
                            //Settings.connect_status[pedalIdx] = 0;
                            connectSerialPort[pedalIdx] = false;
                        }

                    }
                    

                }

            }

            
            
            

         


            //// check if Json config files are present, otherwise create new ones
            //for (uint jsonIndex = 0; jsonIndex < ComboBox_JsonFileSelected.Items.Count; jsonIndex++)
            //{
            //	// which config file is seleced
            //	string currentDirectory = Directory.GetCurrentDirectory();
            //	string dirName = currentDirectory + "\\PluginsData\\Common";
            //	string jsonFileName = ComboBox_JsonFileSelected(ComboBox_JsonFileSelected.Items[jsonIndex]).Text;
            //	string fileName = dirName + "\\" + jsonFileName + ".json";


            //	// Check if file already exists, otherwise create    
            //	if (!File.Exists(fileName))
            //	{
            //		// create default config
            //		// https://stackoverflow.com/questions/3275863/does-net-4-have-a-built-in-json-serializer-deserializer
            //		// https://learn.microsoft.com/en-us/dotnet/framework/wcf/feature-details/how-to-serialize-and-deserialize-json-data?redirectedfrom=MSDN
            //		var stream1 = new MemoryStream();
            //		var ser = new DataContractJsonSerializer(typeof(DAP_config_st));
            //		ser.WriteObject(stream1, dap_config_initial_st);

            //		stream1.Position = 0;
            //		StreamReader sr = new StreamReader(stream1);
            //		string jsonString = sr.ReadToEnd();

            //		System.IO.File.WriteAllText(fileName, jsonString);
            //	}
            //}



            








        }
    }
}
