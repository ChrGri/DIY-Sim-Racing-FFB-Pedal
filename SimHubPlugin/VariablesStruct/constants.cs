using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace DiyFfbPedal
{
    static class Constants
    {
        // payload revisiom
        public const uint pedalConfigPayload_version = 177;


        // pyload types
        public const uint pedalConfigPayload_type = 100;
        public const uint pedalActionPayload_type = 110;
        public const uint pedalStateBasicPayload_type = 120;
        public const uint pedalStateExtendedPayload_type = 130;
        public const uint servoConfigPayload_type = 170;
        public const uint effectPipelinePayload_type = 240;
        // effect pipelines (PayloadEffectPipeline.h)
        public const int effectPipelineChannels = 3; // one channel per offset type (channel = type - 1)
        public const int effectPipelineSamplesPerPacket = 21;
        public const double effectPipelineSamplePeriod_s = 0.002; // 500 Hz
        public const uint bridgeStatePayloadType = 210;
        public const uint OtaPayloadType = 220;
        public const uint pedalHidMessage_type = 225;
        public const uint wifiChannelPayloadType = 180;
        public const uint macAddressesPayload_type = 190;
        public const uint macAddressesPayload_version = 1;
        public const byte NODE_CLUTCH_IDX = 0;
        public const byte NODE_BRAKE_IDX = 1;
        public const byte NODE_THROTTLE_IDX = 2;
        public const byte NODE_BRIDGE_IDX = 3;
        public const byte WIFI_CH_CMD_SCAN_REQ = 1;
        public const byte WIFI_CH_CMD_SCAN_RES = 2;
        public const byte WIFI_CH_CMD_SET_REQ = 3;
        public const byte WIFI_CH_CMD_SET_ACK = 4;
        public const byte WIFI_CH_CMD_BEACON = 5;
        public const string pluginVersion = "26.51.03";
        public const string version_control_url = "https://raw.githubusercontent.com/ChrGri/DIY-Sim-Racing-FFB-Pedal/develop/OTA/version_control.json";
        public const int DEFAULTBAUD = 921600;
        public const int BAUD3M = 3000000;
        public const int VendorId = 0x303A;
        public const int BridgePid = 0x8331;
        public const ushort TargetUsagePage = 0xFF00;
        public const byte ESPNOW_LOG_MAGIC_KEY = 0x99;
        public const byte ESPNOW_LOG_MAGIC_KEY_2 = 0x97;

    }

    public enum enumServoStatus
    {
        Off,
        On,
        Idle,
        ForceStop
    }
    public enum bridgeAction
    {
        BRIDGE_ACTION_NONE,
        BRIDGE_ACTION_ENABLE_PAIRING,
        BRIDGE_ACTION_RESTART,
        BRIDGE_ACTION_DOWNLOAD_MODE,
        BRIDGE_ACTION_DEBUG,
        BRIDGE_ACTION_JOYSTICK_FLASHING_MODE,
        BRIDGE_ACTION_JOYSTICK_DEBUG,
        BRIDGE_ACTION_SET_PEDAL_WIRELESS_SYNC,
        BRIDGE_ACTION_FANATEC_VIBRATION_ON,
        BRIDGE_ACTION_FANATEC_VIBRATION_OFF
    };
    public enum otaAction
    {
        OTA_ACTION_NORMAL,
        OTA_ACTION_FORCE_UPDATE,
        OTA_ACTION_UPLOAD_FROM_PLATFORMIO,
        OTA_ACTION_ESP_BOOT_INTO_DOWNLOAD_MODE,
        OTA_ACTION_FLASH_FROM_PIO,
        OTA_ACTION_FLASH_FROM_PLUGIN_OTA
    };

    public enum PedalSystemAction
    {
        NONE,
        RESET_PEDAL_POSITION,//not in use
        PEDAL_RESTART,
        ENABLE_OTA,//not in use
        ENABLE_PAIRING,//not in use
        ESP_BOOT_INTO_DOWNLOAD_MODE,
        PRINT_PEDAL_INFO,
        SET_ASSIGNMENT_0,
        SET_ASSIGNMENT_1,
        SET_ASSIGNMENT_2,
        CLEAR_ASSIGNMENT,
        ASSIGNMENT_CHECK_BEEP,
        WAKEUP_PEDAL
    };
    public enum RudderAction
    {
        None,
        EnableRudderTwoPedals,
        ClearRudderStatus,
        EnableRudderThreePedals,
        EnableHeliRudderTwoPedals,
        EnableHeliRudderThreePedals,
        EnableRudderBrakeClutch,
        EnableHeliRudderBrakeClutch

    };

    public enum TrackConditionEnum
    {
        Dry,
        MostlyDry,
        VeryLightWet,
        LightWet,
        ModeratelyWet,
        VeryWet,
        ExtremelyWet,
        DIRT,
        ICED
    };

    public enum PedalIdEnum
    {
        PEDAL_ID_CLUTCH,
        PEDAL_ID_BRAKE,
        PEDAL_ID_THROTTLE,
        PEDAL_ID_ASSIGNMENT_ERROR,
        PEDAL_ID_UNKNOWN,
        PEDAL_ID_TEMP_1,
        PEDAL_ID_TEMP_2,
        PEDAL_ID_TEMP_3
    };

    public enum ConnectStateEnum:uint
    {
        PEDAL_DISCONNECT,
        PEDAL_ENTRY_CONNECT,
        PEDAL_GET_BASIC_PACKETS,
        PEDAL_IS_READY
    };
    public enum WirelessConnectStateEnum:uint
    {
        PEDAL_DISCONNECT,
        PEDAL_BRIDGE_ENTRY_CONNECT,
        PEDAL_GET_BASIC_PACKETS_OVER_ESPNOW,
        PEDAL_WIRELESS_IS_READY
    };
    public enum BridgeConnectStateEnum:uint
    {
        BRIDGE_DISCONNECT,
        BRIDGE_ENTRY_CONNECT,
        BRIDGE_IS_READY
    };

    static class PedalConstStrings 
    {
        public static readonly string[] ConnectState = new string[] { "Disconnected", "Connecting", "Read Pedal Config", "Connected" };
        public static readonly string[] WirelessConnectState = new string[] { "Disconnected", "Connecting", "Read Pedal Config", "Wireless" };
        public static readonly string[] BridgeConnectState = new string[] { "Disconnected", "Connecting", "Connected"};
        public static readonly string[] PedalID = new string[] { "Clutch", "Brake", "Throttle", "None", "Bridge" };
        public static readonly string[] ServoStatus = new string[] { "Off", "On", "Idle", "Force Stop" };
        public static readonly List<string> AutoProfileSwitchGameList = new List<string>()
        {
            "AssettoCorsaEVO",
            "AssettoCorsa",
            "AssettoCorsaCompetizione",
            "AssettoCorsaRally",
            "IRacing",
            "LMU",
            "EAWRC23",
            "ProjectMotorRacing",
            "CodemastersDirtRally2",
            "FM8",
            "FH4",
            "FH5",
            "FH6",
            "BeamNgDrive",
            "GranTurismo7",
            "RBR",
            "Automobilista2",
            "Automobilista",
            "RRRE"

        };
    }
}
