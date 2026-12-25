using log4net.Core;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;

namespace DiyFfbPedal
{
    public class CalculationVariables : INotifyPropertyChanged
    {
        public int PedalCurrentTravel { get; set; }
        public int PedalCurrentForce { get; set; }
        public bool SendAbsSignal { get; set; }
        public bool IsUIRefreshNeeded { get; set; }
        public bool Update_CV1_textbox { get; set; }
        public bool Update_CV2_textbox { get; set; }
        public bool Update_CV3_textbox { get; set; }
        public bool Update_CV4_textbox { get; set; }

        public double[] Force_curve_Y = new double[101];

        public int current_pedal_travel_state { get; set; }
        public byte pedal_state_in_ratio { get; set; }
        public bool isDragging { get; set; }
        public int unassignedPedalCount { get; set; }
        public bool[] IsModifiedConfigNotSave { get; set; } = new bool[3] { false, false, false };
        public bool IsApplyingConfig { get; set; } = false;
        public Point offset;

        public SolidColorBrush lightcolor;
        public SolidColorBrush defaultcolor;
        public SolidColorBrush Red_Warning;
        public SolidColorBrush White_Default;
        public string btn_SendConfig_Content;
        public string btn_SendConfig_tooltip;
        public bool[] dumpPedalToResponseFile_clearFile;
        public bool[] dumpPedalToResponseFile;
        public string current_profile = "NA";

        public DAP_state_extended_st[] pedalState_extended = new DAP_state_extended_st[3];
        public long[] pedalState_extended_counter = new long[3] { 0, 0, 0 };
        public Action<int, DAP_state_extended_st> OnExtendedStateReceived;
        //public uint UpdateChannel;
        public uint _rssi_value;
        public byte[,] PedalFirmwareVersion;
        public byte[] BridgeFirmwareVersion;
        //public bool[] PedalAvailability;//wireless
        //public bool[] PedalSerialAvailability;
        public bool Rudder_status;
        public bool BridgeSerialAvailability;
        public bool OTASettingUpdate_b;
        public int[] rssi;
        public byte[] ServoStatus;
        // UTC ticks of the last pedal state packet reporting a lost servo connection (error code 12), per pedal.
        public long[] ServoErrorLastTicks;
        // UTC ticks of the last pedal state packet reporting an active servo alarm (error code 13), per pedal.
        public long[] ServoAlarmLastTicks;
        // Last active servo alarm code reported by each pedal (lower 12 bits, 0 = none).
        public ushort[] ServoAlarmCode;
        public string[] pluginVersionReading;
        public string[] updateChannelString = new[] { "main", "dev-build", "daily-build" };
        public bool versionCheck_b;
        public bool verisonCreate_b;
        public Version pluginVersion;
        public Version updateVerison;
        public PluginCallback.SimHubVirtualControllerOutputService _virtualController;
        public bool IsJoystickInitialized = false;
        public uint rudderType;
        //public bool IsTestBuild = false;
        public bool IsOtaUploadFromPlatformIO = false;
        public byte[][] unassignedPedalMacaddress;
        public BridgeConnectStateEnum bridgeConnectionStatus= BridgeConnectStateEnum.BRIDGE_DISCONNECT;
        public WirelessConnectStateEnum[] pedalWirelessStatus = new WirelessConnectStateEnum[3] { WirelessConnectStateEnum.PEDAL_DISCONNECT, WirelessConnectStateEnum.PEDAL_DISCONNECT, WirelessConnectStateEnum.PEDAL_DISCONNECT};
        public ConnectStateEnum[] pedalSerialStatus = new ConnectStateEnum[3] { ConnectStateEnum.PEDAL_DISCONNECT, ConnectStateEnum.PEDAL_DISCONNECT, ConnectStateEnum.PEDAL_DISCONNECT };
        public DateTime[] pedalWirelessConnetionlastTime = new DateTime[3];
        public DateTime[] pedalSerialConnetionlastTime = new DateTime[3];
        public DateTime bridgeConnetionlastTime = DateTime.Now;
        public bool[] configPreviewLock = new bool[3] { false, false, false};
        public DateTime[] configPreviewLockLast = new DateTime[3];
        public DateTime configApplyLockLast = DateTime.UtcNow;
        public string[] ConfigEditing = new string[3] { string.Empty, string.Empty, string.Empty};
        public string ProfileEditing = string.Empty;
        public string ProfileSelected = string.Empty;
        public int ProfileIndex = -1;
        public string logDateTime =  string.Empty;
        public uint RSSI_Value
        {
            get => _rssi_value;
            set { _rssi_value = value; OnPropertyChanged(nameof(RSSI_Value)); }
        }

        private string _systemStatusString;
        public string SystemStatusString
        {
            get => _systemStatusString;
            set { _systemStatusString = value; OnPropertyChanged(nameof(SystemStatusString)); }
        }
        private string _pedalStatusString;
        public string PedalStatusString
        {
            get => _pedalStatusString;
            set { _pedalStatusString = value; OnPropertyChanged(nameof(PedalStatusString)); }
        }
        private string _rudderStatusString;
        public string RudderStatusString
        {
            get => _rudderStatusString;
            set { _rudderStatusString = value; OnPropertyChanged(nameof(RudderStatusString)); }
        }
        private bool _bridgeSerialConnecitonStatus;
        public bool BridgeSerialConnectionStatus
        {
            get => _bridgeSerialConnecitonStatus;
            set { _bridgeSerialConnecitonStatus = value; OnPropertyChanged(nameof(BridgeSerialConnectionStatus)); }
        }
        private string _bridgeConnectingString;
        public string BridgeConnetingString
        {
            get => _bridgeConnectingString;
            set { _bridgeConnectingString = value; OnPropertyChanged(nameof(BridgeConnetingString)); }
        }
        public int HidRxRateHz { get; set; }
        public int HidTxRateHz { get; set; }
        public long[] PedalHidRxCount = new long[3];
        public long[] PedalHidTxCount = new long[3];
        public int[] PedalHidRxRateHz = new int[3];
        public int[] PedalHidTxRateHz = new int[3];
        private string _pedalConnectingString;
        public string PedalConnetingString
        {
            get => _pedalConnectingString;
            set { _pedalConnectingString = value; OnPropertyChanged(nameof(PedalConnetingString)); }
        }

        public CalculationVariables()
        {
            PedalCurrentForce = 0;
            PedalCurrentTravel = 0;
            SendAbsSignal = false;
            IsUIRefreshNeeded = false;
            Update_CV1_textbox = false;
            Update_CV2_textbox = false;
            pedal_state_in_ratio = 0;
            current_pedal_travel_state = 0;
            isDragging = false;
            lightcolor = new SolidColorBrush();
            defaultcolor = new SolidColorBrush();
            Red_Warning = new SolidColorBrush(Color.FromArgb(255, 244, 67, 67));
            White_Default = new SolidColorBrush(Color.FromArgb(255, 255, 255, 255));
            offset = new Point();
            btn_SendConfig_Content = "Send Config to Pedal";
            btn_SendConfig_tooltip = "Send Config to Pedal and save in storage";
            dumpPedalToResponseFile_clearFile = new bool[3] { false, false, false };
            dumpPedalToResponseFile = new bool[3] { false, false, false };
            //UpdateChannel = 0;
            _rssi_value = 0;
            _systemStatusString = "";
            _bridgeSerialConnecitonStatus = false;
            _pedalStatusString = "";
            PedalFirmwareVersion = new byte[3, 3] { { 0, 0, 0 }, { 0, 0, 0 }, { 0, 0, 0 } };
            BridgeFirmwareVersion = new byte[3] { 0, 0, 0 };
            //PedalAvailability = new bool[3] { false, false, false };
            //PedalSerialAvailability = new bool[3] { false, false, false };
            Rudder_status = false;
            BridgeSerialAvailability = false;
            _pedalConnectingString = "";
            _bridgeConnectingString = "";
            OTASettingUpdate_b = false;
            rssi = new int[3] { 0, 0, 0 };
            ServoStatus = new byte[3] { 0, 0, 0 };
            ServoErrorLastTicks = new long[3] { 0, 0, 0 };
            ServoAlarmLastTicks = new long[3] { 0, 0, 0 };
            ServoAlarmCode = new ushort[3] { 0, 0, 0 };
            pluginVersionReading = new string[3] { "", "", ""};
            versionCheck_b = false;
            verisonCreate_b = false;
            _virtualController = new PluginCallback.SimHubVirtualControllerOutputService();
            rudderType = 0;
            unassignedPedalCount = 0;
            unassignedPedalMacaddress = new byte[3][];
            for (int i = 0; i < 3; i++)
            {
                unassignedPedalMacaddress[i]=new byte[6] { 0, 0, 0, 0, 0, 0};
            }
            

        }
        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged(string propertyName)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }


    

        // Pedal error code sent while the pedal gets no answer from the servo (see firmware getLifelineSignal()).
        public const byte ServoLostConnectionErrorCode = 12;
        // Pedal error code sent while the servo drive reports an active alarm (red ALM LED on the drive).
        public const byte ServoAlarmErrorCode = 13;

        public void UpdateServoErrorState(int pedal, byte errorCode, ushort servoAlarmCode)
        {
            if (ServoErrorLastTicks == null || ServoAlarmLastTicks == null || pedal < 0 || pedal >= ServoErrorLastTicks.Length) return;
            if (ServoAlarmCode != null) ServoAlarmCode[pedal] = (ushort)(servoAlarmCode & 0x0FFF);
            if (errorCode == ServoLostConnectionErrorCode)
            {
                System.Threading.Interlocked.Exchange(ref ServoErrorLastTicks[pedal], DateTime.UtcNow.Ticks);
            }
            else if (errorCode == ServoAlarmErrorCode)
            {
                System.Threading.Interlocked.Exchange(ref ServoAlarmLastTicks[pedal], DateTime.UtcNow.Ticks);
            }
        }

        public bool HasRecentServoAlarm(int pedal, TimeSpan holdTime)
        {
            if (ServoAlarmLastTicks == null || pedal < 0 || pedal >= ServoAlarmLastTicks.Length) return false;
            long last = System.Threading.Interlocked.Read(ref ServoAlarmLastTicks[pedal]);
            return last != 0 && (DateTime.UtcNow.Ticks - last) < holdTime.Ticks;
        }

        // The error code is repeated in every state packet while the fault persists, so a short hold time
        // bridges single lost packets without keeping the fault alive after it has cleared.
        public bool HasRecentServoError(int pedal, TimeSpan holdTime)
        {
            if (ServoErrorLastTicks == null || pedal < 0 || pedal >= ServoErrorLastTicks.Length) return false;
            long last = System.Threading.Interlocked.Read(ref ServoErrorLastTicks[pedal]);
            return last != 0 && (DateTime.UtcNow.Ticks - last) < holdTime.Ticks;
        }

        public volatile bool WebSerialLogEnabled = false;
        private readonly object[] _pedalSerialLogLocks = new object[] { new object(), new object(), new object() };
        private readonly StringBuilder[] _pedalSerialLogs = new StringBuilder[] { new StringBuilder(), new StringBuilder(), new StringBuilder() };
        private readonly object _bridgeLogBufferLock = new object();
        private readonly StringBuilder _bridgeLogBuffer = new StringBuilder();
        private const int MaxPedalSerialLogChars = 2 * 1024 * 1024; // ~4 MB RAM per buffer for export

        private static void AppendToRingBuffer(StringBuilder sb, object syncLock, string text, int maxChars)
        {
            if (string.IsNullOrEmpty(text)) return;
            lock (syncLock)
            {
                sb.Append(text);
                if (sb.Length > maxChars)
                {
                    // Drop the oldest ~25% in one chunk (aligned to a newline when possible) to keep appends fast.
                    int targetDrop = sb.Length - (maxChars * 3 / 4);
                    int cut = targetDrop;
                    int searchEnd = Math.Min(sb.Length, targetDrop + 512);
                    for (int i = targetDrop; i < searchEnd; i++)
                    {
                        if (sb[i] == '\n')
                        {
                            cut = i + 1;
                            break;
                        }
                    }
                    sb.Remove(0, Math.Min(cut, sb.Length));
                }
            }
        }

        private static string ReadFromRingBuffer(StringBuilder sb, object syncLock, int maxChars)
        {
            lock (syncLock)
            {
                if (maxChars <= 0 || sb.Length <= maxChars)
                {
                    return sb.ToString();
                }

                int start = sb.Length - maxChars;
                int searchEnd = Math.Min(sb.Length, start + 512);
                for (int i = start; i < searchEnd; i++)
                {
                    if (sb[i] == '\n')
                    {
                        if (i + 1 < sb.Length) start = i + 1;
                        break;
                    }
                }
                return sb.ToString(start, sb.Length - start);
            }
        }

        public void AppendPedalSerialLog(int pedalIndex, string text)
        {
            if (pedalIndex < 0 || pedalIndex >= _pedalSerialLogs.Length) return;
            AppendToRingBuffer(_pedalSerialLogs[pedalIndex], _pedalSerialLogLocks[pedalIndex], text, MaxPedalSerialLogChars);
        }

        public string GetPedalSerialLog(int pedalIndex, int maxChars = 0)
        {
            if (pedalIndex < 0 || pedalIndex >= _pedalSerialLogs.Length) return string.Empty;
            return ReadFromRingBuffer(_pedalSerialLogs[pedalIndex], _pedalSerialLogLocks[pedalIndex], maxChars);
        }

        public void ClearPedalSerialLog(int pedalIndex)
        {
            if (pedalIndex < 0 || pedalIndex >= _pedalSerialLogs.Length) return;
            lock (_pedalSerialLogLocks[pedalIndex])
            {
                _pedalSerialLogs[pedalIndex].Clear();
            }
        }

        public void AppendBridgeLog(string text)
        {
            AppendToRingBuffer(_bridgeLogBuffer, _bridgeLogBufferLock, text, MaxPedalSerialLogChars);
        }

        public string GetBridgeLog(int maxChars = 0)
        {
            return ReadFromRingBuffer(_bridgeLogBuffer, _bridgeLogBufferLock, maxChars);
        }

        public void ClearBridgeLog()
        {
            lock (_bridgeLogBufferLock)
            {
                _bridgeLogBuffer.Clear();
            }
        }
    }
}
