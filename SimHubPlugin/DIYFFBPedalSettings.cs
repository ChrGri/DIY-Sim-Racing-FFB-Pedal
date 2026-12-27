using System.Linq.Expressions;
using System.Windows.Media.Converters;

namespace DiyFfbPedal
{
    /// <summary>
    /// Settings class, make sure it can be correctly serialized using JSON.net
    /// </summary>

    public class DIYFFBPedalSettings
    {
        //should change the variable name after array size change to updtae the config setting
        //public int SpeedWarningLevel = 100;
        public int[] selectedJsonIndexLast = new int[3] { 0, 3, 6 };
        public string[] selectedComPortNames = { "COM1", "COM1", "COM1" };
        public string[] autoconnectComPortNames = { "NA", "NA", "NA" };
        public string[] selectedJsonFileNames = { "1", "2", "3" };
        public int[] connect_status = new int[3] { 0, 0, 0 };
        public uint[] connect_flag = new uint[3] { 0, 0, 0 };
        public uint RPM_effect_type = 0;
        public uint table_selected = 0;
        // Main tab selection: 0 = Home, 1 = Pedals, 2 = Rudder, 3 = System, 4 = LivePlot
        public int main_tab_selected = 0;
        public int[] auto_connect_flag = new int[3] { 0, 0, 0 };
        public int[] selectedComPortNamesInt = new int[3] { -1, -1, -1 };
        public int[] ABS_enable_flag = new int[3] { 0, 0, 0 };
        public int[] RPM_enable_flag = new int[3] { 0, 0, 0 };
        public int[] WS_enable_flag = new int[3] { 0, 0, 0 };
        public int[] G_force_enable_flag = new int[3] { 0, 0, 0 };
        public int[] Road_impact_enable_flag = new int[3] { 0, 0, 0 };
        public int vjoy_output_flag = 0;
        public uint vjoy_order = 1;
        // Target ControlMapper virtual controller axis indices for [Clutch, Brake, Throttle] (0=X, 1=Y, 2=Z, 3=Rx, 4=Ry, 5=Rz)
        public int[] virtual_controller_axes = new int[3] { 3, 4, 5 };
        // Target ControlMapper virtual controller axis indices for Rudder yaw and Toe Brake (0=X, 1=Y, 2=Z, 3=Rx, 4=Ry, 5=Rz)
        public int virtual_controller_rudder_axis = 0;
        public int virtual_controller_toebrake_axis = 1;
        public string WSeffect_bind = "";
        public string Road_impact_bind = "";
        public int WS_trigger = 30;
        public string[] Profile_name = new string[6] { "", "", "", "", "", "" };
        public double kinematicDiagram_zeroPos_OX = 100;
        public double kinematicDiagram_zeroPos_OY = 20;
        public double kinematicDiagram_zeroPos_scale = 1.5;
        //public bool[] USING_ESP32S3 = new bool[3] { false, false, false };
        public bool[] CV1_enable_flag = new bool[3] { false, false, false };
        public int[] CV1_trigger = new int[3] { 0, 0, 0 };
        public string[] CV1_bindings = new string[3] { "", "", "" };
        public bool[] CV2_enable_flag = new bool[3] { false, false, false };
        public int[] CV2_trigger = new int[3] { 0, 0, 0 };
        public string[] CV2_bindings = new string[3] { "", "", "" };
        public bool[] CV3_enable_flag = new bool[3] { false, false, false };
        public int[] CV3_trigger = new int[3] { 0, 0, 0 };
        public string[] CV3_bindings = new string[3] { "", "", "" };
        public bool[] CV4_enable_flag = new bool[3] { false, false, false };
        public int[] CV4_trigger = new int[3] { 0, 0, 0 };
        public string[] CV4_bindings = new string[3] { "", "", "" };
        // Effect pipeline script slots (any number per pedal, see PipelineScriptSlot)
        public System.Collections.Generic.List<PipelineScriptSlot> Pipeline_slots = new System.Collections.Generic.List<PipelineScriptSlot>();
        public bool Pipeline_slots_migrated = false;
        // the user accepted the warning that scripts move the pedal actively; scripts only run after that
        public bool Pipeline_warning_ack = false;
        // Legacy: two fixed script channels per pedal (index = pedal * 2 + channel), only read once to migrate them into Pipeline_slots
        public bool[] Pipeline_enable_flag = new bool[6];
        public byte[] Pipeline_offset_type = new byte[6] { 2, 2, 2, 2, 2, 2 }; // EffectPipelineOffsetType, default position (mm)
        public double[] Pipeline_gain = new double[6] { 1, 1, 1, 1, 1, 1 };
        public string[] Pipeline_scripts = new string[6] { "", "", "", "", "", "" };
        public string[] Pipeline_freq_scripts = new string[6] { "", "", "", "", "", "" }; // Hz, drives the phase variable
        public string ESPNow_port = "";
        public bool[] Pedal_ESPNow_Sync_flag = new bool[3] { false, false, false };
        public bool[] PedalRegistered = new bool[3] { false, false, false };
        public bool PedalRegistered_migrated = false;
        public bool BridgeRegistered = false;
        public bool[] ServoConfigured = new bool[3] { false, false, false }; // servo registers written + all ACKs received (Config Editor step 2)
        public bool BridgeRegistered_migrated = false;
        public bool IsBridgeAutoConnect = false;
        public bool IsFanatecAndPicoSupport = false;
        public bool Serial_auto_clean = false; //clean serial monitor
        public bool Serial_auto_clean_bridge = false; //clean serial monitor bridge
        public bool BridgeLogOverlayMode = false; //transparent topmost overlay mode for Bridge Log Monitor
        public double BridgeLogOverlayOpacity = 0.35; //background opacity (0.05 - 1.0) in overlay mode
        public bool Using_CDC_bridge = false;
        public byte[] Pedal_action_fps = new byte[3] { 20, 20, 20 };
        public bool Rudder_RPM_effect_b = false;
        public bool Rudder_ACC_effect_b = false;
        public byte ActiveWifiChannel = 11;
        public string[] AssignedPedalMac = new string[4] { "", "", "", "" };
        public int[] PedalDetectedChannel = new int[4] { 0, 0, 0, 0 };
        public bool Rudder_ACC_WindForce = false;
        public string SSID_string = "";
        public string PASS_string = "";
        public float rudderMaxForce = 10;
        public float rudderMinForce = 0;
        public byte rudderMaxTravel = 95;
        public byte rudderMinTravel = 5;
        public byte[] rudderForce=new byte[11] { 0, 20, 40, 60, 80, 100, 0, 0, 0, 0, 0 };
        public byte[] rudderTravel = new byte[11] { 0, 20, 40, 60, 80, 100, 0, 0, 0, 0, 0 };
        public byte rudderControlQuantity = 6;
        public byte rudderDamping = 0;
        public byte rudderRPMAmp = 1;
        public byte rudderRPMMaxFrequency = 40;
        public byte rudderRPMMinFrequency = 15;
        // Rudder Mode: 0 = Airplane, 1 = Helicopter, 2 = Airplane with Toe Brake (Differential Braking)
        public uint rudderMode { get; set; } = 0;
        // Rudder pedal pair: 0 = Auto (clutch+throttle, else brake+throttle, else clutch+brake),
        // 1 = Clutch + Throttle, 2 = Brake + Throttle, 3 = Clutch + Brake
        public uint rudderPedalPair { get; set; } = 0;
        public string[] DefaultConfig = new string[3] { string.Empty, string.Empty, string.Empty };
        public bool profileAutoChange = false;
        public string[] ProfileShortcut { get; set; } = new string[6] { string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty };
        public string[] ProfileShortcutName { get; set; } = new string[6] { string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty };
        
        // Rudder Dynamics & Flight Parameters
        public byte rudderVirtualPedalMass = 100;
        public byte rudderCoulombFriction = 30;
        public byte rudderVirtualDamping = 100;
        public byte rudderDampingProgression = 0;
        public byte rudderEndstopTravelRange = 0;
        public byte rudderEndstopStiffness = 10;
        
        // Mode 1: Airplane Centering Dynamics
        public float rudderCenteringForce = 10.0f;
        public uint rudderCenteringProfile = 0; // 0 = Linear, 1 = Progressive, 2 = S-Curve
        public float rudderDeadzone = 0.0f;      // 0.0% to 5.0%
        public float rudderTrimOffset = 0.0f;   // -50.0% to +50.0%
        public bool rudderAeroQScaling = false; // Dynamic Q-Feel based on Airspeed
        public byte rudderAeroQGain = 50;        // Q-Feel gain (0-100%)

        // Mode 2: Helicopter Anti-Torque Dynamics
        public float rudderHeliFriction = 3.0f; // Coulomb friction in N (0-10 N)
        public byte rudderHeliDamping = 45;     // Viscous damping (0-100%)

        // Shared Bilateral Push-Pull Kinematics
        public float rudderBilateralSyncForce = 80.0f; // Push-pull sync stiffness in N (20-150 N)

        // Rudder Dedicated Joystick Mapping
        public byte[] rudderJoystickMapOrig = new byte[11] { 0, 20, 40, 60, 80, 100, 0, 0, 0, 0, 0 };
        public byte[] rudderJoystickMapMapped = new byte[11] { 0, 20, 40, 60, 80, 100, 0, 0, 0, 0, 0 };
        public byte rudderNumOfJoystickMapControl = 6;

        // Rudder Dedicated Dual Mapping: Yaw (50% - 100% Symmetrical) & Toe Brake (0% - 100% Unipolar)
        public byte[] rudderYawJoystickMapOrig = new byte[11] { 50, 60, 70, 80, 90, 100, 0, 0, 0, 0, 0 };
        public byte[] rudderYawJoystickMapMapped = new byte[11] { 50, 60, 70, 80, 90, 100, 0, 0, 0, 0, 0 };
        public byte rudderYawNumOfJoystickMapControl = 6;

        public byte[] rudderToeJoystickMapOrig = new byte[11] { 0, 20, 40, 60, 80, 100, 0, 0, 0, 0, 0 };
        public byte[] rudderToeJoystickMapMapped = new byte[11] { 0, 20, 40, 60, 80, 100, 0, 0, 0, 0, 0 };
        public byte rudderToeNumOfJoystickMapControl = 6;

        // Guided pedal page: selected step (0 = Connect ... 6 = Effects)
        public int pedal_step_selected = 0;
        // Hardware values per pedal (load cell, spindle, directions, regen, kinematics, homing/safety).
        // Kept when configs/profiles are applied, see HardwareGuardService.
        public bool KeepHardwareOnConfigApply = true;
        public PedalHardwareSnapshot[] PedalHardware = new PedalHardwareSnapshot[3] { new PedalHardwareSnapshot(), new PedalHardwareSnapshot(), new PedalHardwareSnapshot() };
        // User confirmed the hardware values of a pedal; locks the hardware inputs against accidental edits
        public bool[] HardwareLocked = new bool[3] { false, false, false };

        // Hide left-side device images on Home dashboard cards for a more compact layout
        public bool HideDashboardCardImages = false;

        // Embedded HTTP JSON API server (config & status)
        public bool ApiServerEnabled = true;
        public int ApiServerPort = 8085;
        public bool ApiServerLocalhostOnly = true;

        // Localhost-only binary UDP receiver for EffectPipeline external override
        public bool EffectUdpEnabled = true;
        public int EffectUdpPort = 8086;

    }
        

}