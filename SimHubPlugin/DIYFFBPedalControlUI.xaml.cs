//using SimHub.Plugins.OutputPlugins.Dash.GLCDTemplating;
using System;
using System.Collections.Generic;
using System.IO.Ports;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;

using System.Windows.Media.TextFormatting;
using FMOD;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.IO;
using System.Text;
using System.Web;
using MahApps.Metro.Controls;
using System.Runtime.CompilerServices;
using System.CodeDom.Compiler;
using System.Windows.Forms;
using static System.Net.Mime.MediaTypeNames;
using System.Runtime.InteropServices.ComTypes;
using Microsoft.Win32;
using static System.Windows.Forms.VisualStyles.VisualStyleElement;
using System.Windows.Input;
using System.Windows.Shapes;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using SimHub.Plugins.OutputPlugins.GraphicalDash.PSE;
using SimHub.Plugins.Styles;
using System.Windows.Media;
using System.Runtime.Remoting.Messaging;
using SimHub.Plugins.OutputPlugins.GraphicalDash.Behaviors.DoubleText.Imp;
using System.Reflection;
using Newtonsoft.Json;
using System.Threading;
using System.Text.RegularExpressions;
using SimHub.Plugins;
using log4net.Plugin;
//using System.Drawing;

using vJoyInterfaceWrap;
//using vJoy.Wrapper;
using System.Runtime;
using SimHub.Plugins.DataPlugins.ShakeItV3.Settings;
using System.Windows.Media.Effects;
using System.Diagnostics;
using System.Collections;
using System.Linq;
using Windows.UI.Notifications;
//using System.Diagnostics;
using System.Windows.Navigation;
using System.CodeDom;
using System.Media;
using System.Windows.Threading;
using System.Net.Http;
using System.Threading.Tasks;
using static DiyFfbPedal.DIY_FFB_Pedal;
using DiyFfbPedal.UIFunction;
using Windows.UI.ViewManagement;
using WoteverLocalization;



// Win 11 install, see https://github.com/jshafer817/vJoy/releases
//using vJoy.Wrapper;



namespace DiyFfbPedal
{
    /// <summary>
    /// Logique d'interaction pour SettingsControlDemo.xaml
    /// </summary>
    public partial class DIYFFBPedalControlUI : System.Windows.Controls.UserControl
    {


        // payload revisiom
        //public uint pedalConfigPayload_version = 110;
        //public uint pedalConfigPayload_type = 100;
        //public uint pedalActionPayload_type = 110;

        public uint indexOfSelectedPedal_u = 1;
        public uint profile_select = 0;
        public DIY_FFB_Pedal Plugin { get; }
        private DAP_config_st[] _fallbackDapConfigSt = new DAP_config_st[3];
        public DAP_config_st[] dap_config_st => Plugin != null ? Plugin.dap_config_st : _fallbackDapConfigSt;
        public DAP_config_st dap_config_st_rudder;


        public DAP_bridge_state_st dap_bridge_state_st;
        private bool _updatingFanatecVibrationToggle;
        public Basic_WIfi_info _basic_wifi_info;
        //private string stringValue;
        public bool[] waiting_for_pedal_config = new bool[3];
        public System.Windows.Forms.Timer[] pedal_serial_read_timer = new System.Windows.Forms.Timer[3];
        public System.Windows.Forms.Timer connect_timer;
        public System.Windows.Forms.Timer ESP_host_serial_timer;
        private SolidColorBrush defaultcolor;
        private SolidColorBrush lightcolor;
        private SolidColorBrush redcolor;
        private SolidColorBrush color_RSSI_1;
        private SolidColorBrush color_RSSI_2;
        private SolidColorBrush color_RSSI_3;
        private SolidColorBrush color_RSSI_4;
        private SolidColorBrush Red_Warning;
        private SolidColorBrush White_Default;
        private int current_pedal_travel_state= 0;
        //private int gridline_kinematic_count_original = 0;
        private double[] Pedal_position_reading=new double[3];
        private bool[] Serial_connect_status = new bool[3] { false,false,false};
        //public byte Bridge_RSSI = 0;
        public bool[] Pedal_wireless_connection_update_b = new bool[3] { false,false,false};
        public int Bridge_baudrate = 3000000;
        public bool[] Version_error_warning_b = new bool[3] { false, false, false };
        public bool[] Version_warning_first_show_b= new bool[3] { false, false, false };
        public bool Version_warning_first_show_b_bridge = false;
        public byte[] Pedal_version = new byte[3];
        public SerialMonitor_Window _serial_monitor_window;
        public ServoRegisterPanel _servoRegisterPanel; // set by ConfigEditorWindow (Servo step)
        public bool Pedal_Log_warning_1st_show_b = true;
        private string[] Rudder_Pedal_idx_Name= new string[3] {"Clutch", "Brake","Throttle"};
        public byte Pedal_connect_status = 0;
        //public byte[,] PedalFirmwareVersion = new byte[3, 3] { { 0, 0, 0}, { 0, 0, 0 }, { 0, 0, 0 } };
        private bool firstAssignPlugin = true;
        private bool manualDisconnect_b = false;


        /// <summary>Connected pedals (index 0 clutch, 1 brake, 2 throttle) from Pedal_connect_status.</summary>
        internal bool[] ConnectedPedals
        {
            get
            {
                switch ((PedalAvailability)Pedal_connect_status)
                {
                    case PedalAvailability.SinglePedalClutch: return new[] { true, false, false };
                    case PedalAvailability.SinglePedalBrake: return new[] { false, true, false };
                    case PedalAvailability.SinglePedalThrottle: return new[] { false, false, true };
                    case PedalAvailability.TwoPedalConnectClutchBrake: return new[] { true, true, false };
                    case PedalAvailability.TwoPedalConnectClutchThrottle: return new[] { true, false, true };
                    case PedalAvailability.TwoPedalConnectBrakeThrottle: return new[] { false, true, true };
                    case PedalAvailability.ThreePedalConnect: return new[] { true, true, true };
                    default: return new[] { false, false, false };
                }
            }
        }

        /// <summary>Rudder needs the pedal pair chosen in the rudder window (Auto: clutch+throttle, else brake+throttle, else clutch+brake).</summary>
        internal bool IsRudderPedalPairAvailable =>
            DIY_FFB_Pedal.ResolveRudderPedalPair(Plugin?.Settings?.rudderPedalPair ?? 0, ConnectedPedals, out _, out _);

        /// <summary>True if any two pedals usable for rudder are connected (the pair itself is chosen in the rudder window).</summary>
        internal bool IsAnyRudderPedalPairAvailable =>
            DIY_FFB_Pedal.ResolveRudderPedalPair(0, ConnectedPedals, out _, out _);

        /// <summary>Copies the resolved rudder pair into Plugin.Rudder_Pedal_idx (left, right).</summary>
        internal void ApplyRudderPedalPair()
        {
            if (Plugin == null) return;
            byte left, right;
            DIY_FFB_Pedal.ResolveRudderPedalPair(Plugin.Settings?.rudderPedalPair ?? 0, ConnectedPedals, out left, out right);
            Plugin.Rudder_Pedal_idx[0] = left;
            Plugin.Rudder_Pedal_idx[1] = right;
        }

        public enum PedalAvailability        
        {
            NopedalConnect,
            SinglePedalClutch,
            SinglePedalBrake,
            SinglePedalThrottle,
            TwoPedalConnectClutchBrake,
            TwoPedalConnectClutchThrottle,
            TwoPedalConnectBrakeThrottle,
            ThreePedalConnect
        }
        


        private ConfigEditorWindow _configEditorWindow;
        private BridgeEditorWindow _bridgeEditorWindow;
        private WirelessDiscoveryPairingWindow _wirelessDiscoveryWindow;
        private WiredAssignmentWindow _wiredAssignmentWindow;
        private RoleSelectionWindow _roleSelectionWindow;
        private BridgeLogMonitorWindow _bridgeLogMonitorWindow;
        private ProfileEditorWindow _profileEditorWindow;
        private RudderEditorWindow _rudderEditorWindow;
        internal SystemSetting_ProfilesNew SystemProfile_TabNew => _profileEditorWindow.SystemProfile_TabNew;
        internal SystemSetting_Shortcut SystemShortcut_Tab => _profileEditorWindow.SystemShortcut_Tab;
        internal InfoSection_Rudder RudderInfo => _rudderEditorWindow.RudderInfo;
        internal System.Windows.Controls.Button btn_SidebarRudderDocs => _rudderEditorWindow.btn_SidebarRudderDocs;
        internal System.Windows.Controls.ComboBox combo_rudderMode => _rudderEditorWindow.combo_rudderMode;
        internal System.Windows.Controls.ComboBox combo_rudderPedalPair => _rudderEditorWindow?.combo_rudderPedalPair;
        internal System.Windows.Controls.Button btn_rudder_initialize => _rudderEditorWindow.btn_rudder_initialize;
        internal System.Windows.Controls.Button btn_rudder_brake => _rudderEditorWindow.btn_rudder_brake;
        internal System.Windows.Controls.TextBox text_rudder_log => _rudderEditorWindow.text_rudder_log;
        internal CurveTab_Rudder CurveRudderForce_Tab => _rudderEditorWindow.CurveRudderForce_Tab;
        internal TabItem rudderJoystickTab => _rudderEditorWindow.rudderJoystickTab;
        internal CurveTab_RudderJoystickMapping RudderJoystick_Tab => _rudderEditorWindow.RudderJoystick_Tab;
        internal GeneralSetting_RudderDynamics RudderDynamics_Tab => _rudderEditorWindow.RudderDynamics_Tab;
        internal EffectsTab_RPMRudder EffectsRPMRudder_Tab => _rudderEditorWindow.EffectsRPMRudder_Tab;
        internal EffectsTab_RudderACC EffectRudderACC_Tab => _rudderEditorWindow.EffectRudderACC_Tab;
        internal SystemSetting_Wireless SystemWireless_Tab => _bridgeEditorWindow?.SystemWireless_Tab;
        // SYSTEM sidebar + wireless live in the Bridge Editor window; Bridge Log Monitor has its own window
        internal InfoSection_System SystemInfo => _bridgeEditorWindow.SystemInfo;
        internal SettingSection_System SystemSetting_Section => _bridgeEditorWindow.SystemSetting_Section;
        internal System.Windows.Controls.ComboBox SerialPortSelection_ESPNow => _bridgeEditorWindow.SerialPortSelection_ESPNow;
        internal System.Windows.Controls.Button btn_connect_espnow_port => _bridgeEditorWindow.btn_connect_espnow_port;
        internal System.Windows.Controls.Button btn_serial_clear_bridge => _bridgeLogMonitorWindow.btn_serial_clear_bridge;
        internal System.Windows.Controls.Label text_serial_bridge => _bridgeLogMonitorWindow.text_serial_bridge;
        internal SimHub.Plugins.Styles.SHToggleButton Checkbox_auto_remove_serial_line_bridge => _bridgeLogMonitorWindow.Checkbox_auto_remove_serial_line_bridge;
        internal System.Windows.Controls.TextBox TextBox_serialMonitor_bridge => _bridgeLogMonitorWindow.TextBox_serialMonitor_bridge;
        internal System.Windows.Controls.TextBlock tb_rudder_sync_delay => _bridgeEditorWindow.tb_rudder_sync_delay;
        internal System.Windows.Controls.TextBlock tb_rudder_sync_rate => _bridgeEditorWindow.tb_rudder_sync_rate;
        internal System.Windows.Controls.TextBlock tb_rudder_sync_jitter => _bridgeEditorWindow.tb_rudder_sync_jitter;
        internal System.Windows.Controls.Canvas canvas_rudder_latency_graph => _bridgeEditorWindow.canvas_rudder_latency_graph;
        internal System.Windows.Shapes.Polygon poly_rudder_latency_fill => _bridgeEditorWindow.poly_rudder_latency_fill;
        internal System.Windows.Shapes.Polyline poly_rudder_latency_trace => _bridgeEditorWindow.poly_rudder_latency_trace;
        internal System.Windows.Controls.Canvas canvas_rudder_rssi_graph => _bridgeEditorWindow.canvas_rudder_rssi_graph;
        internal System.Windows.Controls.TextBlock tb_rssi_clutch_val => _bridgeEditorWindow.tb_rssi_clutch_val;
        internal System.Windows.Controls.TextBlock tb_rssi_brake_val => _bridgeEditorWindow.tb_rssi_brake_val;
        internal System.Windows.Controls.TextBlock tb_rssi_throttle_val => _bridgeEditorWindow.tb_rssi_throttle_val;
        internal System.Windows.Shapes.Polyline poly_rssi_clutch => _bridgeEditorWindow.poly_rssi_clutch;
        internal System.Windows.Shapes.Polyline poly_rssi_brake => _bridgeEditorWindow.poly_rssi_brake;
        internal System.Windows.Shapes.Polyline poly_rssi_throttle => _bridgeEditorWindow.poly_rssi_throttle;
        internal System.Windows.Controls.Canvas canvas_rudder_xaxis => _bridgeEditorWindow.canvas_rudder_xaxis;
        internal System.Windows.Controls.Button btn_scan_wifi_channels => _bridgeEditorWindow.btn_scan_wifi_channels;
        internal System.Windows.Controls.TextBlock tb_wifi_ch_active => _bridgeEditorWindow.tb_wifi_ch_active;
        internal System.Windows.Controls.TextBlock tb_wifi_ch_rec => _bridgeEditorWindow.tb_wifi_ch_rec;
        internal System.Windows.Controls.ItemsControl ic_wifi_channel_bars => _bridgeEditorWindow.ic_wifi_channel_bars;
        internal System.Windows.Controls.TextBlock tb_wifi_scan_status => _bridgeEditorWindow.tb_wifi_scan_status;

        internal Listbox_PedalConfig Listbox_PedalConfig => _configEditorWindow.Listbox_PedalConfig;
        internal System.Windows.Controls.TextBox TextBox2 => _configEditorWindow.TextBox2;
        internal CurveTab_PedalForceTravel_Modified PedalForceTravel_Tab => _configEditorWindow.PedalForceTravel_Tab;
        internal CurveTab_JoystickMapping PedalJoystick_Tab => _configEditorWindow.PedalJoystick_Tab;
        internal GeneralSetting_Dynamics Dynamics_Tab => _configEditorWindow.Dynamics_Tab;
        internal GeneralSetting_KF KF_Tab => _configEditorWindow.KF_Tab;
        internal GeneralSetting_GameOutput GameOutput_Tab => _configEditorWindow.GameOutput_Tab;
        internal KinematicsTab_Pedal PedalKinematics_Tab => _configEditorWindow.PedalKinematics_Tab;
        internal EffectsTab_ABS EffectsABS_Tab => _configEditorWindow.EffectsABS_Tab;
        internal EffectsTab_BitePoint EffectsBitePoint_Tab => _configEditorWindow.EffectsBitePoint_Tab;
        internal GeneralSetting_GlobalEffects GlobalEffects_Tab => _configEditorWindow.GlobalEffects_Tab;
        internal PipelineScriptPanel ScriptEffects_Panel => _configEditorWindow.ScriptEffects_Panel;
        internal GeneralSetting_PedalSetting Misc_Tab => _configEditorWindow.Misc_Tab;
        internal GeneralSetting_Servo Servo_Tab => _configEditorWindow.Servo_Tab;
        internal TabItem pedalKinematicTab => _configEditorWindow.pedalKinematicTab;
        internal StackPanel HardwareInputsPanel => _configEditorWindow.HardwareInputsPanel;
        internal SimHub.Plugins.Styles.SHToggleButton Toggle_KeepHardware => _configEditorWindow.Toggle_KeepHardware;
        internal SimHub.Plugins.Styles.SHToggleButton Toggle_HardwareLock => _configEditorWindow.Toggle_HardwareLock;
        internal System.Windows.Controls.TextBlock EditorPedalName => _configEditorWindow.EditorPedalName;
        internal System.Windows.Controls.TextBlock EditorConfigBadge => _configEditorWindow.EditorConfigBadge;
        internal System.Windows.Controls.TextBlock EditorConnectionText => _configEditorWindow.EditorConnectionText;
        internal System.Windows.Controls.TabControl StepTabs => _configEditorWindow.StepTabs;
        internal TextBlock GuideStepCaption => _configEditorWindow.GuideStepCaption;
        internal TextBlock GuideTitle => _configEditorWindow.GuideTitle;
        internal TextBlock GuideText => _configEditorWindow.GuideText;
        internal System.Windows.Controls.Button GuideBackButton => _configEditorWindow.GuideBackButton;
        internal System.Windows.Controls.Button GuideNextButton => _configEditorWindow.GuideNextButton;
        internal System.Windows.Controls.Button BtnOverwriteConfig => _configEditorWindow.BtnOverwriteConfig;
        internal System.Windows.Controls.Button BtnSetStartup => _configEditorWindow.BtnSetStartup;
        internal TextBlock StepStatus_0 => _configEditorWindow.StepStatus_0;
        internal TextBlock StepStatus_1 => _configEditorWindow.StepStatus_1;
        internal TextBlock StepStatus_2 => _configEditorWindow.StepStatus_2;
        internal TextBlock StepStatus_3 => _configEditorWindow.StepStatus_3;
        internal TextBlock StepStatus_4 => _configEditorWindow.StepStatus_4;
        internal TextBlock StepStatus_5 => _configEditorWindow.StepStatus_5;
        internal TextBlock StepStatus_6 => _configEditorWindow.StepStatus_6;

        unsafe public DIYFFBPedalControlUI()
        {
            
            DAP_config_set_default_rudder();

            for (uint i = 0; i < 30; i++)
            {
                _basic_wifi_info.WIFI_PASS[i] = 0;
                _basic_wifi_info.WIFI_SSID[i] = 0;
            }
            InitializeComponent();
            _configEditorWindow = new ConfigEditorWindow(this);
            _bridgeEditorWindow = new BridgeEditorWindow(this);
            _bridgeLogMonitorWindow = new BridgeLogMonitorWindow(this);
            _profileEditorWindow = new ProfileEditorWindow(this);
            _rudderEditorWindow = new RudderEditorWindow(this);
            SystemSetting_Section.FanatecVibrationToggle.Checked += FanatecVibrationToggle_Changed;
            SystemSetting_Section.FanatecVibrationToggle.Unchecked += FanatecVibrationToggle_Changed;
            this.Loaded += RootLayout_Loaded;
            this.SizeChanged += RootLayout_SizeChanged;
            InitRudderTelemetryTimer();
            InitBridgeLogFlushTimer();

            //setting drawing color with Simhub theme workaround
            Color baseColor = Color.FromRgb(42, 42, 42);
            Color color = Color.FromArgb(150, baseColor.R, baseColor.G, baseColor.B);
            Color color_2 = Color.FromArgb(200, baseColor.R, baseColor.G, baseColor.B);
            Color color_3 = Color.FromArgb(255, baseColor.R, baseColor.G, baseColor.B);
            Color RED_color = Color.FromArgb(60, 139, 0, 0);
            redcolor = new SolidColorBrush(RED_color);
            SolidColorBrush Line_fill = new SolidColorBrush(color_2);
            
            //SolidColorBrush rect_fill = new SolidColorBrush(color);
            defaultcolor = new SolidColorBrush(color);
            
            lightcolor = new SolidColorBrush(color_3);
            
            color_RSSI_1 = new SolidColorBrush(Color.FromArgb(150, baseColor.R, baseColor.G, baseColor.B));
            color_RSSI_2 = new SolidColorBrush(Color.FromArgb(180, baseColor.R, baseColor.G, baseColor.B));
            color_RSSI_3 = new SolidColorBrush(Color.FromArgb(210, baseColor.R, baseColor.G, baseColor.B));
            color_RSSI_4 = new SolidColorBrush(Color.FromArgb(255, baseColor.R, baseColor.G, baseColor.B));
            Red_Warning = new SolidColorBrush(Color.FromArgb(255, 244, 67, 67));
            White_Default = new SolidColorBrush(Color.FromArgb(255, 255, 255, 255));
            this.DataContext = this;
            CheckForUpdateAsync();
        }

        private void RootLayout_Loaded(object sender, RoutedEventArgs e)
        {
            UpdateLayoutWidth();
        }

        private void RootLayout_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            UpdateLayoutWidth();
        }

        private System.Windows.Window _layoutHostWindow;

        private void LayoutHostWindow_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            UpdateLayoutWidth();
        }

        // No scaling, like SimHub's own pages: controls keep their size and the main column grows with
        // the width SimHub gives the plugin (capped at 1400 px by SimHub). See UIStyles/LayoutMetrics.cs.

        private void UpdateLayoutWidth()
        {
            double available_d = this.ActualWidth;

            // SimHub can give the plugin more width than is visible (the page then scrolls sideways),
            // so also limit to the part of the window right of the plugin's left edge.
            System.Windows.Window window = System.Windows.Window.GetWindow(this);
            if (window != _layoutHostWindow)
            {
                if (_layoutHostWindow != null) _layoutHostWindow.SizeChanged -= LayoutHostWindow_SizeChanged;
                _layoutHostWindow = window;
                if (_layoutHostWindow != null) _layoutHostWindow.SizeChanged += LayoutHostWindow_SizeChanged;
            }
            if (window != null && window.IsAncestorOf(this))
            {
                double left_d = Math.Max(0.0, this.TransformToAncestor(window).Transform(new Point(0, 0)).X);
                const double windowEdge_d = 8.0; // window border / resize frame
                double visible_d = window.ActualWidth - left_d - windowEdge_d;
                if (visible_d > 0 && visible_d < available_d) available_d = visible_d;
            }

            // Always reserve the vertical scroll bar, otherwise showing/hiding it would resize the layout in a loop.
            UIStyles.LayoutMetrics.Current.SetAvailableWidth(available_d - SystemParameters.VerticalScrollBarWidth);
        }

        // The rudder telemetry canvases stretch with the tile. Their static grid lines and tick labels are
        // laid out for 624 px in XAML; scale their X positions to the actual width (the traces already use ActualWidth).
        private const double RudderTelemetryDesignWidth_d = 624.0;
        private readonly Dictionary<System.Windows.UIElement, double[]> _rudderTelemetryDesignX = new Dictionary<System.Windows.UIElement, double[]>();

        internal void RudderTelemetryCanvas_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            System.Windows.Controls.Canvas canvas = sender as System.Windows.Controls.Canvas;
            if (canvas == null || !e.WidthChanged || canvas.ActualWidth <= 0) return;
            double factor_d = canvas.ActualWidth / RudderTelemetryDesignWidth_d;

            foreach (System.Windows.UIElement child in canvas.Children)
            {
                if (child is System.Windows.Shapes.Line line)
                {
                    if (!_rudderTelemetryDesignX.TryGetValue(line, out double[] x))
                    {
                        x = new[] { line.X1, line.X2 };
                        _rudderTelemetryDesignX[line] = x;
                    }
                    // keep the last tick inside the canvas
                    line.X1 = Math.Min(x[0] * factor_d, canvas.ActualWidth - 1);
                    line.X2 = Math.Min(x[1] * factor_d, canvas.ActualWidth - 1);
                    if (x[1] >= RudderTelemetryDesignWidth_d) line.X2 = canvas.ActualWidth; // full-width grid lines
                }
                else if (child is System.Windows.Controls.TextBlock text)
                {
                    double left_d = Canvas.GetLeft(text);
                    if (double.IsNaN(left_d)) continue;
                    if (!_rudderTelemetryDesignX.TryGetValue(text, out double[] x))
                    {
                        x = new[] { left_d };
                        _rudderTelemetryDesignX[text] = x;
                    }
                    if (x[0] < 20) continue; // axis value labels at the left edge stay there
                    Canvas.SetLeft(text, x[0] * factor_d);
                }
            }
        }



        



        public DiyFfbPedal.UIFunction.LivePlotWindow _livePlotWindow;

        public void OpenLivePlotWindow()
        {
            if (_livePlotWindow == null || !_livePlotWindow.IsLoaded)
            {
                _livePlotWindow = new DiyFfbPedal.UIFunction.LivePlotWindow(Plugin, this);
                _livePlotWindow.Closed += (s, e) =>
                {
                    _livePlotWindow = null;
                };
                _livePlotWindow.Show();
            }
            else
            {
                if (_livePlotWindow.WindowState == WindowState.Minimized)
                {
                    _livePlotWindow.WindowState = WindowState.Normal;
                }
                _livePlotWindow.Activate();
            }
        }

        private void BtnOpenLivePlotWindow_Click(object sender, RoutedEventArgs e)
        {
            OpenLivePlotWindow();
        }

        public DIYFFBPedalControlUI(DIY_FFB_Pedal plugin) : this()
        {
            this.Plugin = plugin;
            if (CurveRudderForce_Tab != null && plugin?.Settings != null) CurveRudderForce_Tab.Settings = plugin.Settings;
            if (RudderDynamics_Tab != null)
            {
                if (plugin?.Settings != null) RudderDynamics_Tab.Settings = plugin.Settings;
                RudderDynamics_Tab.Plugin = plugin;
            }
            plugin.testValue = 1;
            plugin.wpfHandle = this;
            UpdateSerialPortList_click();
            
            indexOfSelectedPedal_u = plugin.Settings.table_selected;
            SelectPedalTab(indexOfSelectedPedal_u);
            if (HomeDashboardSection != null)
            {
                HomeDashboardSection.Initialize(plugin, this);
            }
            for (uint pedalIdx = 0; pedalIdx < 3; pedalIdx++)
            {
                if (plugin == null || plugin.dap_config_initialized == null || !plugin.dap_config_initialized[pedalIdx])
                {
                    DAP_config_set_default(pedalIdx);
                }
            }

            if (plugin?.Settings != null && plugin.Settings.ActiveWifiChannel >= 1 && plugin.Settings.ActiveWifiChannel <= 14)
            {
                if (tb_wifi_ch_active != null) tb_wifi_ch_active.Text = $"Active: Ch {plugin.Settings.ActiveWifiChannel}";
            }
            InitWifiChannelBars();

            if (SystemWireless_Tab != null)
            {
                SystemWireless_Tab.Plugin = plugin;
                SystemWireless_Tab.ParentUI = this;
            }

            // WICHTIG: Hier abonnieren wir die neuen Batch-Events für den Servo-Tab,
            // damit die UI-Events auch wirklich an die C#-Methoden weitergeleitet werden!
            if (Servo_Tab != null)
            {
                Servo_Tab.OpenServoRegisterWindowRequested -= Servo_Tab_OpenServoRegisterWindowRequested;
                Servo_Tab.OpenServoRegisterWindowRequested += Servo_Tab_OpenServoRegisterWindowRequested;
            }

            //auto connection with timer (managed by ConnectionMonitorService)
            AttachConnectionMonitorEvents();
            Plugin.ConnectionMonitor.StartAutoConnectTimer(connection_timmer_tick, 1000);
            System.Threading.Thread.Sleep(50);
            EnsureCurveRedrawTimer();
            AttachBridgeHidPacketEvents();
            updateTheGuiFromConfig();
            InitPedalStepFlow();
        }

        public bool IsHomePedalConnected(int pedal)
        {
            return Plugin != null && pedal >= 0 && pedal < 3 &&
                (Plugin._calculations.pedalWirelessStatus[pedal] == WirelessConnectStateEnum.PEDAL_WIRELESS_IS_READY ||
                 Plugin._calculations.pedalSerialStatus[pedal] == ConnectStateEnum.PEDAL_IS_READY);
        }

        public double GetHomeGameOutputPercent(int pedal)
        {
            if (Plugin == null || pedal < 0 || pedal >= Plugin.rawGameOutput.Length) return 0;
            return Plugin.rawGameOutput[pedal] * 100.0 / UInt16.MaxValue;
        }

        public void ShowHomeTarget(bool system)
        {
            if (system)
            {
                OpenProfileEditor();
            }
        }

        public void OpenRudderEditor()
        {
            if (_rudderEditorWindow == null) return;
            System.Windows.Window owner = System.Windows.Window.GetWindow(this);
            if (owner != null && _rudderEditorWindow.Owner == null)
            {
                _rudderEditorWindow.Owner = owner;
            }
            if (_rudderEditorWindow.WindowState == WindowState.Minimized)
            {
                _rudderEditorWindow.WindowState = WindowState.Normal;
            }
            _rudderEditorWindow.Show();
            _rudderEditorWindow.Activate();
        }



        

        public class SerialPortChoice
        {
            public SerialPortChoice(string display, string value)
            {
                Display = display;
                Value = value;
            }

            public string Value { get; set; }
            public string Display { get; set; }
        }

        



        

        Int64 writeCntr = 0;

        int[] timeCntr = { 0, 0, 0,0 };

        double[] timeCollector = { 0, 0, 0,0 };



        public void OpenConfigEditorForPedal(uint pedalIndex)
        {
            SelectPedalTab(pedalIndex);
            if (_configEditorWindow != null)
            {
                System.Windows.Window owner = System.Windows.Window.GetWindow(this);
                if (owner != null && _configEditorWindow.Owner == null)
                {
                    _configEditorWindow.Owner = owner;
                }
                if (_configEditorWindow.WindowState == WindowState.Minimized)
                {
                    _configEditorWindow.WindowState = WindowState.Normal;
                }
                _configEditorWindow.Show();
                _configEditorWindow.Activate();
            }
        }

        private void LicenseLink_Click(object sender, RoutedEventArgs e)
        {
            var win = new LicenseWindow { Owner = System.Windows.Window.GetWindow(this) };
            win.ShowDialog();
        }

        public void OpenRoleSelectionWindow(int initialTabIndex = 0)
        {
            if (_wiredAssignmentWindow == null)
            {
                _wiredAssignmentWindow = new WiredAssignmentWindow(this);
            }
            if (_bridgeEditorWindow == null)
            {
                _bridgeEditorWindow = new BridgeEditorWindow(this);
            }
            if (_wirelessDiscoveryWindow == null)
            {
                _wirelessDiscoveryWindow = new WirelessDiscoveryPairingWindow(this);
            }

            _wiredAssignmentWindow.Plugin = Plugin;
            _wiredAssignmentWindow.RefreshStatus();
            if (SystemWireless_Tab != null)
            {
                SystemWireless_Tab.Plugin = Plugin;
                SystemWireless_Tab.ParentUI = this;
                SystemWireless_Tab.UpdateLiveTable();
            }
            _wirelessDiscoveryWindow.Plugin = Plugin;
            _wirelessDiscoveryWindow.RefreshExistingTable();

            if (_roleSelectionWindow == null)
            {
                _roleSelectionWindow = new RoleSelectionWindow(
                    _wiredAssignmentWindow,
                    _bridgeEditorWindow,
                    _wirelessDiscoveryWindow);
            }

            _roleSelectionWindow.SelectTab(initialTabIndex);

            System.Windows.Window owner = System.Windows.Window.GetWindow(this);
            if (owner != null && _roleSelectionWindow.Owner == null)
            {
                _roleSelectionWindow.Owner = owner;
            }
            if (_roleSelectionWindow.WindowState == WindowState.Minimized)
            {
                _roleSelectionWindow.WindowState = WindowState.Normal;
            }
            _roleSelectionWindow.Show();
            _roleSelectionWindow.Activate();
        }

        public void OpenBridgeEditor()
        {
            OpenRoleSelectionWindow(1);
        }

        public void OpenWiredAssignmentWindow()
        {
            OpenRoleSelectionWindow(0);
        }

        public void OpenWirelessDiscoveryWindow()
        {
            OpenRoleSelectionWindow(2);
        }

        internal void NotifyBridgePairingMessage(string msg)
        {
            if (_wirelessDiscoveryWindow == null) return;
            Dispatcher.InvokeAsync(() => _wirelessDiscoveryWindow?.OnBridgePairingMessage(msg));
        }

        public void OpenProfileEditor()
        {
            if (_profileEditorWindow == null) return;
            if (Plugin != null)
            {
                if (SystemProfile_TabNew != null) SystemProfile_TabNew.Plugin = Plugin;
                if (SystemShortcut_Tab != null) SystemShortcut_Tab.Plugin = Plugin;
            }
            System.Windows.Window owner = System.Windows.Window.GetWindow(this);
            if (owner != null && _profileEditorWindow.Owner == null)
            {
                _profileEditorWindow.Owner = owner;
            }
            if (_profileEditorWindow.WindowState == WindowState.Minimized)
            {
                _profileEditorWindow.WindowState = WindowState.Normal;
            }
            _profileEditorWindow.Show();
            _profileEditorWindow.Activate();
        }

        internal void RefreshHomeProfiles()
        {
            HomeDashboardSection?.RefreshProfileList();
        }

        // Bridge card (HOME): same behaviour as the bridge COM selection / Connect button in the SYSTEM sidebar
        public void SelectBridgePort(string port)
        {
            if (Plugin == null || string.IsNullOrEmpty(port) || port == "NA") return;
            if (!Plugin.ESPsync_serialPort.IsOpen)
            {
                Plugin.Settings.ESPNow_port = port;
                Plugin.ESPsync_serialPort.PortName = port;
            }
        }

        public void ToggleBridgeConnection()
        {
            if (Plugin == null) return;
            btn_connect_espnow_port_Click(null, null);
        }

        public void OpenBridgeLogMonitor()
        {
            if (_bridgeLogMonitorWindow == null) return;
            if (Plugin?.Settings != null)
            {
                _bridgeLogMonitorWindow.ApplyOverlaySettings(
                    Plugin.Settings.BridgeLogOverlayMode,
                    Plugin.Settings.BridgeLogOverlayOpacity);
            }
            System.Windows.Window owner = System.Windows.Window.GetWindow(this);
            if (owner != null && _bridgeLogMonitorWindow.Owner == null && !_bridgeLogMonitorWindow.IsOverlayMode)
            {
                _bridgeLogMonitorWindow.Owner = owner;
            }
            if (_bridgeLogMonitorWindow.WindowState == WindowState.Minimized)
            {
                _bridgeLogMonitorWindow.WindowState = WindowState.Normal;
            }
            _bridgeLogMonitorWindow.Show();
            _bridgeLogMonitorWindow.Activate();
        }

        internal bool TryGetNewPluginVersion(out string latestVersion)
        {
            latestVersion = null;
            if (Plugin?._calculations == null || !Plugin._calculations.versionCheck_b) return false;
            string raw = Plugin._calculations.pluginVersionReading != null && Plugin._calculations.pluginVersionReading.Length > 0
                ? Plugin._calculations.pluginVersionReading[0]
                : null;
            if (Version.TryParse(raw, out Version latest) &&
                Version.TryParse(Constants.pluginVersion, out Version current) &&
                latest > current)
            {
                latestVersion = raw;
                return true;
            }
            return false;
        }

        public void ShowInlineSubPage(System.Windows.UIElement content)
        {
            if (InlineSubPageHost == null || HomeDashboardSection == null) return;
            InlineSubPageHost.Content = content;
            HomeDashboardSection.Visibility = Visibility.Collapsed;
            InlineSubPageHost.Visibility = Visibility.Visible;
        }

        public void CloseInlineSubPage()
        {
            if (InlineSubPageHost == null || HomeDashboardSection == null) return;
            InlineSubPageHost.Visibility = Visibility.Collapsed;
            InlineSubPageHost.Content = null;
            HomeDashboardSection.Visibility = Visibility.Visible;
        }

        public void OpenPluginUpdater()
        {
            if (Plugin == null) return;
            var updaterWindow = new PluginUpdaterWindow(Plugin)
            {
                Owner = System.Windows.Window.GetWindow(this)
            };
            updaterWindow.ShowDialog();
        }

        public void ExecuteBridgeTool(string tool)
        {
            if (Plugin == null) return;
            switch (tool)
            {
                case "restart":
                    btn_Bridge_restart_Click(null, null);
                    break;
                case "debug":
                    btn_Bridge_print_debug_Click(null, null);
                    break;
                case "logs":
                    OpenBridgeLogMonitor();
                    break;
                case "usb":
                    btn_Bridge_Flash_Click(null, null);
                    break;
            }
        }

        public void ExecutePedalTool(uint pedalIndex, string tool)
        {
            if (pedalIndex > 2 || Plugin == null) return;
            indexOfSelectedPedal_u = pedalIndex;
            Plugin.Settings.table_selected = pedalIndex;
            switch (tool)
            {
                case "restart":
                    RestartPedal_click(null, null);
                    break;
                case "info":
                    btn_Printlog_Click(null, null);
                    break;
                case "logs":
                    btn_SerialMonitorWindow_Click(null, null);
                    break;
                case "bootloader":
                    btn_PedalBootMode_Click(null, null);
                    break;
                case "ota":
                    btn_OTA_enable_Click(null, null);
                    break;
                case "usb":
                    btn_USB_Flash_Click(null, null);
                    break;
            }
        }

        internal void ESPNow_SerialPortSelection_DropDownOpened(object sender, EventArgs e)
        {
            // 1. Store the currently selected value, if any.
            var currentSelectedValue = SerialPortSelection_ESPNow.SelectedValue;

            // 2. Your logic to get the updated list of items.
            //    For example, querying for available serial ports.
            var updatedPortList = GetAvailableSerialPorts(); // This is your custom method.

            //UpdateSerialPortList_click();

            // 3. Assign the new list to the ComboBox's ItemsSource.
            SerialPortSelection_ESPNow.ItemsSource = updatedPortList;

            // 4. (Optional but recommended) Restore the previous selection 
            //    if it still exists in the new list.
            if (currentSelectedValue != null)
            {
                SerialPortSelection_ESPNow.SelectedValue = currentSelectedValue;
            }
        }

        // The method that gets called from the DropDownOpened event
        private List<SerialPortChoice> GetAvailableSerialPorts()
        {
            // This is the list we will return
            var portChoices = new List<SerialPortChoice>();

            // Only ports of devices that are actually connected (sorted by number) -
            // SerialPort.GetPortNames() also returns stale registry entries of
            // unplugged devices, which showed up as "COMx ()".
            var presentPorts = ComPortHelper.GetPresentPorts(forceRefresh: true);
            if (presentPorts.Count > 0)
            {
                foreach (var port in presentPorts)
                {
                    portChoices.Add(new SerialPortChoice(ComPortHelper.DisplayName(port), port.ComPortName));
                }
            }
            else
            {
                // Handle the case where no ports are found
                portChoices.Add(new SerialPortChoice("No ports found", "NA"));
            }

            return portChoices;
        }


        // NOTE: You will also need your ComPortHelper class and any other
        // dependencies like the `Plugin.comportList` if you still need it for other purposes.

        public void ESPNow_SerialPortSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            string tmp = (string)SerialPortSelection_ESPNow.SelectedValue;
            if (string.IsNullOrEmpty(tmp) || tmp == "NA") return;
            try
            {
                //if (Plugin.Settings.connect_status[indexOfSelectedPedal_u] == 0)
                if (Plugin.ESPsync_serialPort.IsOpen == false)
                {
                    Plugin.Settings.ESPNow_port = tmp;
                    Plugin.ESPsync_serialPort.PortName = tmp;
                }
                //TextBox_debugOutput.Text = "COM port selected: " + Plugin.Settings.ESPNow_port;

            }
            catch (Exception caughtEx)
            {
                string errorMessage = caughtEx.Message;
                TextBox2.Text = errorMessage;
            }



        }

        internal void Checkbox_auto_remove_serial_line_bridge_Checked(object sender, RoutedEventArgs e)
        {
            if (Plugin != null)
            {
                Plugin.Settings.Serial_auto_clean_bridge = true;
            }
        }

        internal void Checkbox_auto_remove_serial_line_bridge_Unchecked(object sender, RoutedEventArgs e)
        {
            if (Plugin != null)
            {
                Plugin.Settings.Serial_auto_clean_bridge = false;
            }
        }

        
        internal void Tab_ConfigChanged(object sender, DAP_config_st e)
        {
            if (_isUpdatingUiFromConfig) return;
            if (Plugin != null)
            {
                dap_config_st[indexOfSelectedPedal_u] = e;
                SyncControlsOnSamePage(sender, e);
                if (Plugin._calculations.IsUIRefreshNeeded)
                {
                    updateTheGuiFromConfig();
                    Plugin._calculations.IsUIRefreshNeeded = false;
                }
                if (!Plugin.Rudder_status && !Plugin._calculations.Rudder_status)
                {
                    PedalParameterLiveUpdate();
                }
            }
            
        }

        /// <summary>
        /// Each control of the Config Editor holds its own copy of the whole config. Pass an edit on to the other
        /// controls on the same page, so their next edit does not bring back the old value.
        /// Other pages are refilled when the step changes.
        /// </summary>
        private void SyncControlsOnSamePage(object sender, DAP_config_st config)
        {
            _isUpdatingUiFromConfig = true;
            try
            {
                if (ReferenceEquals(sender, Misc_Tab)) PedalKinematics_Tab.dap_config_st = config;
                else if (ReferenceEquals(sender, PedalKinematics_Tab)) Misc_Tab.dap_config_st = config;
                else if (ReferenceEquals(sender, Dynamics_Tab)) KF_Tab.dap_config_st = config;
                else if (ReferenceEquals(sender, KF_Tab)) Dynamics_Tab.dap_config_st = config;
                else if (ReferenceEquals(sender, PedalJoystick_Tab)) GameOutput_Tab.dap_config_st = config;
                else if (ReferenceEquals(sender, GameOutput_Tab)) PedalJoystick_Tab.dap_config_st = config;
                else if (ReferenceEquals(sender, EffectsABS_Tab) || ReferenceEquals(sender, EffectsBitePoint_Tab) || ReferenceEquals(sender, GlobalEffects_Tab))
                {
                    if (!ReferenceEquals(sender, EffectsABS_Tab)) EffectsABS_Tab.dap_config_st = config;
                    if (!ReferenceEquals(sender, EffectsBitePoint_Tab)) EffectsBitePoint_Tab.dap_config_st = config;
                    if (!ReferenceEquals(sender, GlobalEffects_Tab)) GlobalEffects_Tab.dap_config_st = config;
                }
            }
            finally
            {
                _isUpdatingUiFromConfig = false;
            }
        }

        internal void Tab_SettingsChanged(object sender, DIYFFBPedalSettings e)
        {
            if (Plugin != null)
            {
                Plugin.Settings = e;
                Plugin.SendBridgeWirelessSyncConfig();
                if (Plugin.Rudder_status || Plugin._calculations.Rudder_status)
                {
                    RudderParameterLiveUpdate();
                }
                else
                {
                    updateTheGuiFromConfig();
                }
            }
        }

        internal void Tab_CalculationChanged(object sender, CalculationVariables e)
        {
            if (Plugin != null)
            {
                Plugin._calculations = e;
                updateTheGuiFromConfig();
            }
        }

        internal void Rudder_ConfigChanged(object sender, DAP_config_st e)
        {
            if (Plugin != null)
            {
                // Synchronize joystick mapping parameters to dap_config_st_rudder
                dap_config_st_rudder.payloadPedalConfig_.numOfJoystickMapControl = e.payloadPedalConfig_.numOfJoystickMapControl;
                dap_config_st_rudder.payloadPedalConfig_.joystickMapOrig00 = e.payloadPedalConfig_.joystickMapOrig00;
                dap_config_st_rudder.payloadPedalConfig_.joystickMapOrig01 = e.payloadPedalConfig_.joystickMapOrig01;
                dap_config_st_rudder.payloadPedalConfig_.joystickMapOrig02 = e.payloadPedalConfig_.joystickMapOrig02;
                dap_config_st_rudder.payloadPedalConfig_.joystickMapOrig03 = e.payloadPedalConfig_.joystickMapOrig03;
                dap_config_st_rudder.payloadPedalConfig_.joystickMapOrig04 = e.payloadPedalConfig_.joystickMapOrig04;
                dap_config_st_rudder.payloadPedalConfig_.joystickMapOrig05 = e.payloadPedalConfig_.joystickMapOrig05;
                dap_config_st_rudder.payloadPedalConfig_.joystickMapOrig06 = e.payloadPedalConfig_.joystickMapOrig06;
                dap_config_st_rudder.payloadPedalConfig_.joystickMapOrig07 = e.payloadPedalConfig_.joystickMapOrig07;
                dap_config_st_rudder.payloadPedalConfig_.joystickMapOrig08 = e.payloadPedalConfig_.joystickMapOrig08;
                dap_config_st_rudder.payloadPedalConfig_.joystickMapOrig09 = e.payloadPedalConfig_.joystickMapOrig09;
                dap_config_st_rudder.payloadPedalConfig_.joystickMapOrig10 = e.payloadPedalConfig_.joystickMapOrig10;

                dap_config_st_rudder.payloadPedalConfig_.joystickMapMapped00 = e.payloadPedalConfig_.joystickMapMapped00;
                dap_config_st_rudder.payloadPedalConfig_.joystickMapMapped01 = e.payloadPedalConfig_.joystickMapMapped01;
                dap_config_st_rudder.payloadPedalConfig_.joystickMapMapped02 = e.payloadPedalConfig_.joystickMapMapped02;
                dap_config_st_rudder.payloadPedalConfig_.joystickMapMapped03 = e.payloadPedalConfig_.joystickMapMapped03;
                dap_config_st_rudder.payloadPedalConfig_.joystickMapMapped04 = e.payloadPedalConfig_.joystickMapMapped04;
                dap_config_st_rudder.payloadPedalConfig_.joystickMapMapped05 = e.payloadPedalConfig_.joystickMapMapped05;
                dap_config_st_rudder.payloadPedalConfig_.joystickMapMapped06 = e.payloadPedalConfig_.joystickMapMapped06;
                dap_config_st_rudder.payloadPedalConfig_.joystickMapMapped07 = e.payloadPedalConfig_.joystickMapMapped07;
                dap_config_st_rudder.payloadPedalConfig_.joystickMapMapped08 = e.payloadPedalConfig_.joystickMapMapped08;
                dap_config_st_rudder.payloadPedalConfig_.joystickMapMapped09 = e.payloadPedalConfig_.joystickMapMapped09;
                dap_config_st_rudder.payloadPedalConfig_.joystickMapMapped10 = e.payloadPedalConfig_.joystickMapMapped10;

                dap_config_st_rudder.payloadPedalConfig_.numOfJoystickMapControlToe = e.payloadPedalConfig_.numOfJoystickMapControlToe;
                dap_config_st_rudder.payloadPedalConfig_.joystickMapOrigToe00 = e.payloadPedalConfig_.joystickMapOrigToe00;
                dap_config_st_rudder.payloadPedalConfig_.joystickMapOrigToe01 = e.payloadPedalConfig_.joystickMapOrigToe01;
                dap_config_st_rudder.payloadPedalConfig_.joystickMapOrigToe02 = e.payloadPedalConfig_.joystickMapOrigToe02;
                dap_config_st_rudder.payloadPedalConfig_.joystickMapOrigToe03 = e.payloadPedalConfig_.joystickMapOrigToe03;
                dap_config_st_rudder.payloadPedalConfig_.joystickMapOrigToe04 = e.payloadPedalConfig_.joystickMapOrigToe04;
                dap_config_st_rudder.payloadPedalConfig_.joystickMapOrigToe05 = e.payloadPedalConfig_.joystickMapOrigToe05;
                dap_config_st_rudder.payloadPedalConfig_.joystickMapOrigToe06 = e.payloadPedalConfig_.joystickMapOrigToe06;
                dap_config_st_rudder.payloadPedalConfig_.joystickMapOrigToe07 = e.payloadPedalConfig_.joystickMapOrigToe07;
                dap_config_st_rudder.payloadPedalConfig_.joystickMapOrigToe08 = e.payloadPedalConfig_.joystickMapOrigToe08;
                dap_config_st_rudder.payloadPedalConfig_.joystickMapOrigToe09 = e.payloadPedalConfig_.joystickMapOrigToe09;
                dap_config_st_rudder.payloadPedalConfig_.joystickMapOrigToe10 = e.payloadPedalConfig_.joystickMapOrigToe10;

                dap_config_st_rudder.payloadPedalConfig_.joystickMapMappedToe00 = e.payloadPedalConfig_.joystickMapMappedToe00;
                dap_config_st_rudder.payloadPedalConfig_.joystickMapMappedToe01 = e.payloadPedalConfig_.joystickMapMappedToe01;
                dap_config_st_rudder.payloadPedalConfig_.joystickMapMappedToe02 = e.payloadPedalConfig_.joystickMapMappedToe02;
                dap_config_st_rudder.payloadPedalConfig_.joystickMapMappedToe03 = e.payloadPedalConfig_.joystickMapMappedToe03;
                dap_config_st_rudder.payloadPedalConfig_.joystickMapMappedToe04 = e.payloadPedalConfig_.joystickMapMappedToe04;
                dap_config_st_rudder.payloadPedalConfig_.joystickMapMappedToe05 = e.payloadPedalConfig_.joystickMapMappedToe05;
                dap_config_st_rudder.payloadPedalConfig_.joystickMapMappedToe06 = e.payloadPedalConfig_.joystickMapMappedToe06;
                dap_config_st_rudder.payloadPedalConfig_.joystickMapMappedToe07 = e.payloadPedalConfig_.joystickMapMappedToe07;
                dap_config_st_rudder.payloadPedalConfig_.joystickMapMappedToe08 = e.payloadPedalConfig_.joystickMapMappedToe08;
                dap_config_st_rudder.payloadPedalConfig_.joystickMapMappedToe09 = e.payloadPedalConfig_.joystickMapMappedToe09;
                dap_config_st_rudder.payloadPedalConfig_.joystickMapMappedToe10 = e.payloadPedalConfig_.joystickMapMappedToe10;

                writeRudderConfigToSetting();
                Plugin.SavePluginSettings();

                if (Plugin._calculations.IsUIRefreshNeeded)
                {
                    updateTheGuiFromConfig();
                    Plugin._calculations.IsUIRefreshNeeded = false;
                }
                if (Plugin.Rudder_status || Plugin._calculations.Rudder_status)
                {
                    RudderParameterLiveUpdate();
                }
            }
        }




        internal void btn_RudderDocs_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://github.com/ChrGri/DIY-Sim-Racing-FFB-Pedal/blob/develop/docs/rudder_modes_flight_dynamics.md") { UseShellExecute = true });
            }
            catch { }
        }

        #region Rudder ESP-NOW Latency, Stability & Pedal RSSI Telemetry Monitor
        private struct RudderTelemetrySample
        {
            public DateTime Timestamp;
            public double DelayMs;
            public double ClutchRssi;
            public double BrakeRssi;
            public double ThrottleRssi;
        }

        private readonly List<RudderTelemetrySample> _telemetryHistory = new List<RudderTelemetrySample>();
        private const double TELEMETRY_WINDOW_SECONDS = 5.0;
        private const int MAX_TELEMETRY_POINTS = 600;
        private DateTime _lastLatencyPacketTime = DateTime.MinValue;
        private DateTime _lastSampleHistoryTime = DateTime.MinValue;
        private double _smoothedJitter_ms = 0.0;
        private double _smoothedRate_hz = 0.0;
        private double _prevDelay_ms = 0.0;
        private volatile byte _pendingPacketDelay_ms = 0;
        private volatile bool _hasPendingPacket = false;
        private System.Windows.Threading.DispatcherTimer _rudderTelemetryTimer;

        /// <summary>Pedal reports this sync delay when it gets no rudder sync from its partner (firmware RUDDER_SYNC_LOST_DELAY_MS).</summary>
        internal const byte RudderSyncLostDelay_ms = 255;
        // per pedal: null = unknown, true = sync ok, false = sync missing
        private readonly bool?[] _rudderSyncOk = new bool?[3];
        private readonly DateTime[] _rudderSyncLostSince = new DateTime[3];

        /// <summary>Forget the sync state, so a new rudder session reports it again.</summary>
        internal void ResetRudderSyncState()
        {
            for (int i = 0; i < 3; i++)
            {
                _rudderSyncOk[i] = null;
                _rudderSyncLostSince[i] = DateTime.MinValue;
            }
        }

        /// <summary>
        /// Rudder sync delay from a pedal state packet (UI thread). 0 = no measurement yet,
        /// RudderSyncLostDelay_ms = no sync packets from the partner pedal (the pedal then runs
        /// without coupling). Logs changes of the sync state in the rudder log.
        /// </summary>
        public void ReportRudderSyncDelay(byte pedalIdx, byte delay_ms)
        {
            if (pedalIdx >= 3 || delay_ms == 0) return;
            if (Plugin == null || !Plugin.Rudder_status) return;

            bool ok = delay_ms != RudderSyncLostDelay_ms;
            if (ok)
            {
                UpdateRudderLatency(delay_ms);
                _rudderSyncLostSince[pedalIdx] = DateTime.MinValue;
            }
            if (_rudderSyncOk[pedalIdx] == ok) return;

            // A short gap right after enabling is normal (partner still starting); report a
            // missing sync only once it lasts, but report a recovery right away.
            if (!ok)
            {
                if (_rudderSyncLostSince[pedalIdx] == DateTime.MinValue) _rudderSyncLostSince[pedalIdx] = DateTime.UtcNow;
                if ((DateTime.UtcNow - _rudderSyncLostSince[pedalIdx]).TotalSeconds < 2.0) return;
            }

            bool hadState = _rudderSyncOk[pedalIdx].HasValue;
            _rudderSyncOk[pedalIdx] = ok;
            if (text_rudder_log == null) return;
            if (!ok)
            {
                text_rudder_log.Visibility = System.Windows.Visibility.Visible;
                text_rudder_log.Text += "\u26A0 No pedal sync: " + Rudder_Pedal_idx_Name[pedalIdx]
                    + " has no two-way link to its partner pedal, the pedals are not coupled. Check that both pedals run the same firmware version and are paired, and check the radio link between the two pedals (antennas, placement).\n";
            }
            else if (hadState)
            {
                text_rudder_log.Text += "Pedal sync OK: " + Rudder_Pedal_idx_Name[pedalIdx] + "\n";
            }
        }

        public void UpdateRudderLatency(byte delay_ms)
        {
            if (_bridgeEditorWindow == null || !_bridgeEditorWindow.IsVisible) return;

            DateTime now = DateTime.UtcNow;
            double d = (double)delay_ms;

            // Compute rate & jitter immediately on packet arrival (extremely cheap math in memory)
            if (_lastLatencyPacketTime != DateTime.MinValue)
            {
                double dtSec = (now - _lastLatencyPacketTime).TotalSeconds;
                if (dtSec > 0.0005 && dtSec < 1.0)
                {
                    double instRate = 1.0 / dtSec;
                    _smoothedRate_hz = (_smoothedRate_hz == 0.0) ? instRate : (_smoothedRate_hz * 0.9 + instRate * 0.1);
                }
            }
            _lastLatencyPacketTime = now;

            double delta = Math.Abs(d - _prevDelay_ms);
            _smoothedJitter_ms = (_smoothedJitter_ms == 0.0) ? delta : (_smoothedJitter_ms * 0.92 + delta * 0.08);
            _prevDelay_ms = d;

            _pendingPacketDelay_ms = delay_ms;
            _hasPendingPacket = true;
            // No Dispatcher.InvokeAsync here! Graph rendering is throttled to 25Hz via _rudderTelemetryTimer
        }

        public void GetWirelessTelemetrySnapshot(out double delayMs, out double rateHz, out double jitterMs)
        {
            delayMs = _prevDelay_ms;
            rateHz = _smoothedRate_hz;
            jitterMs = _smoothedJitter_ms;
        }

        private void InitRudderTelemetryTimer()
        {
            if (_rudderTelemetryTimer != null) return;
            _rudderTelemetryTimer = new System.Windows.Threading.DispatcherTimer();
            _rudderTelemetryTimer.Interval = TimeSpan.FromMilliseconds(40); // 25 Hz periodic refresh
            _rudderTelemetryTimer.Tick += (s, e) =>
            {
                if (_bridgeEditorWindow != null && _bridgeEditorWindow.IsVisible)
                {
                    int c = 0, b = 0, t = 0;
                    try
                    {
                        if (Plugin != null && Plugin._calculations != null && Plugin._calculations.rssi != null && Plugin._calculations.rssi.Length >= 3)
                        {
                            c = Plugin._calculations.rssi[0];
                            b = Plugin._calculations.rssi[1];
                            t = Plugin._calculations.rssi[2];
                        }
                    }
                    catch { }

                    bool isPacket = _hasPendingPacket;
                    byte d = _pendingPacketDelay_ms;
                    _hasPendingPacket = false;

                    UpdateRudderTelemetryInternal(d, c, b, t, isPacket);
                }
            };
            _rudderTelemetryTimer.Start();
        }

        private void UpdateRudderTelemetryInternal(byte delay_ms, int clutchRssi, int brakeRssi, int throttleRssi, bool isPacket)
        {
            if (_bridgeEditorWindow == null || !_bridgeEditorWindow.IsVisible) return;
            if (poly_rudder_latency_trace == null || canvas_rudder_latency_graph == null) return;

            DateTime now = DateTime.UtcNow;
            double d = (double)delay_ms;

            if (isPacket)
            {
                // Update Text Badges
                if (tb_rudder_sync_delay != null)
                {
                    tb_rudder_sync_delay.Text = $"Delay: {d:F0} ms";
                    if (d <= 10.0)
                        tb_rudder_sync_delay.Foreground = new SolidColorBrush(Color.FromRgb(0x00, 0xFF, 0xCC));
                    else if (d <= 20.0)
                        tb_rudder_sync_delay.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xD7, 0x00));
                    else
                        tb_rudder_sync_delay.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x55, 0x55));
                }

                if (tb_rudder_sync_rate != null)
                {
                    tb_rudder_sync_rate.Text = $"Rate: {_smoothedRate_hz:F0} Hz";
                }

                if (tb_rudder_sync_jitter != null)
                {
                    tb_rudder_sync_jitter.Text = $"Jitter: \u00B1{_smoothedJitter_ms:F1} ms";
                }
            }
            else
            {
                // Decay rate if packets paused
                if ((now - _lastLatencyPacketTime).TotalSeconds > 1.0)
                {
                    _smoothedRate_hz = Math.Max(0.0, _smoothedRate_hz * 0.85);
                    if (tb_rudder_sync_rate != null) tb_rudder_sync_rate.Text = $"Rate: {_smoothedRate_hz:F0} Hz";
                    if (tb_rudder_sync_delay != null && _smoothedRate_hz < 1.0) tb_rudder_sync_delay.Text = "Delay: -- ms";
                }
            }

            // Update Live RSSI text readouts in legend
            if (tb_rssi_clutch_val != null) tb_rssi_clutch_val.Text = FormatRssiString(clutchRssi);
            if (tb_rssi_brake_val != null) tb_rssi_brake_val.Text = FormatRssiString(brakeRssi);
            if (tb_rssi_throttle_val != null) tb_rssi_throttle_val.Text = FormatRssiString(throttleRssi);

            // Throttle adding history points to ~66Hz (at most once every 15ms) so high packet rate (e.g. 267Hz)
            // does NOT fill or crop the 5-second buffer prematurely!
            double msSinceLastSample = (now - _lastSampleHistoryTime).TotalMilliseconds;
            if (msSinceLastSample >= 15.0 || _telemetryHistory.Count == 0)
            {
                _lastSampleHistoryTime = now;
                _telemetryHistory.Add(new RudderTelemetrySample
                {
                    Timestamp = now,
                    DelayMs = (isPacket ? d : _prevDelay_ms),
                    ClutchRssi = (double)clutchRssi,
                    BrakeRssi = (double)brakeRssi,
                    ThrottleRssi = (double)throttleRssi
                });
            }

            // Purge samples older than TELEMETRY_WINDOW_SECONDS (5.0s)
            DateTime cutoff = now.AddSeconds(-TELEMETRY_WINDOW_SECONDS);
            while (_telemetryHistory.Count > 1 && _telemetryHistory[1].Timestamp < cutoff)
            {
                _telemetryHistory.RemoveAt(0);
            }
            if (_telemetryHistory.Count > MAX_TELEMETRY_POINTS)
            {
                _telemetryHistory.RemoveAt(0);
            }

            // Draw Graphs
            double canvasWidth = canvas_rudder_latency_graph.ActualWidth;
            if (canvasWidth <= 0) canvasWidth = 624;

            double latHeight = canvas_rudder_latency_graph.ActualHeight;
            if (latHeight <= 0) latHeight = 70;

            double rssiHeight = (canvas_rudder_rssi_graph != null && canvas_rudder_rssi_graph.ActualHeight > 0)
                ? canvas_rudder_rssi_graph.ActualHeight : 70;

            const double MAX_DISPLAY_MS = 30.0;
            const double RSSI_MAX = -30.0;
            const double RSSI_MIN = -100.0;

            PointCollection latPoints = new PointCollection();
            PointCollection fillPoints = new PointCollection();
            PointCollection clutchPoints = new PointCollection();
            PointCollection brakePoints = new PointCollection();
            PointCollection throttlePoints = new PointCollection();

            for (int i = 0; i < _telemetryHistory.Count; i++)
            {
                var pt = _telemetryHistory[i];
                double ageSec = (now - pt.Timestamp).TotalSeconds;
                if (ageSec < 0) ageSec = 0;
                // 0s is at canvasWidth (right edge), 5s is at 0 (left edge)
                double x = canvasWidth * (1.0 - (ageSec / TELEMETRY_WINDOW_SECONDS));
                x = Math.Max(0.0, Math.Min(canvasWidth, x));

                // Latency Y coordinate
                double clampedLat = Math.Min(Math.Max(pt.DelayMs, 0.0), MAX_DISPLAY_MS);
                double yLat = latHeight - 5.0 - (clampedLat / MAX_DISPLAY_MS * (latHeight - 12.0));
                Point pLat = new Point(x, yLat);
                latPoints.Add(pLat);

                // RSSI Y coordinates (Clutch Red, Brake Green, Throttle Blue)
                clutchPoints.Add(new Point(x, MapRssiToY(pt.ClutchRssi, rssiHeight, RSSI_MIN, RSSI_MAX)));
                brakePoints.Add(new Point(x, MapRssiToY(pt.BrakeRssi, rssiHeight, RSSI_MIN, RSSI_MAX)));
                throttlePoints.Add(new Point(x, MapRssiToY(pt.ThrottleRssi, rssiHeight, RSSI_MIN, RSSI_MAX)));
            }

            // Form clean fill polygon under the latency curve only where data exists
            if (latPoints.Count > 0)
            {
                fillPoints.Add(new Point(latPoints[0].X, latHeight));
                for (int i = 0; i < latPoints.Count; i++)
                {
                    fillPoints.Add(latPoints[i]);
                }
                fillPoints.Add(new Point(latPoints[latPoints.Count - 1].X, latHeight));
            }

            poly_rudder_latency_trace.Points = latPoints;
            if (poly_rudder_latency_fill != null) poly_rudder_latency_fill.Points = fillPoints;
            if (poly_rssi_clutch != null) poly_rssi_clutch.Points = clutchPoints;
            if (poly_rssi_brake != null) poly_rssi_brake.Points = brakePoints;
            if (poly_rssi_throttle != null) poly_rssi_throttle.Points = throttlePoints;
        }

        private static double MapRssiToY(double val, double h, double minRssi, double maxRssi)
        {
            if (val >= 0 || val < -110.0) val = minRssi; // Disconnected or invalid mapped to bottom
            else if (val > maxRssi) val = maxRssi;
            else if (val < minRssi) val = minRssi;
            double norm = (val - minRssi) / (maxRssi - minRssi); // 0.0 at -100dBm, 1.0 at -30dBm
            return h - 5.0 - (norm * (h - 12.0));
        }

        private static string FormatRssiString(int val)
        {
            if (val < -20 && val > -105) return $"{val}dBm";
            return "--";
        }
        #endregion
    
        // The servo register editor is embedded in the Servo step of the Config Editor (no separate window anymore).
        public void OpenServoRegisterWindow()
        {
            _servoRegisterPanel?.BringIntoView();
        }

        internal void Servo_Tab_OpenServoRegisterWindowRequested(object sender, EventArgs e)
        {
            OpenServoRegisterWindow();
        }

        internal const int MaxBridgeLogChars = 32768;
        private readonly object _bridgeLogLock = new object();
        private readonly StringBuilder _pendingBridgeLog = new StringBuilder();
        private readonly StringBuilder _pendingPedalMirrorLog = new StringBuilder();
        private System.Windows.Threading.DispatcherTimer _bridgeLogFlushTimer;

        private void InitBridgeLogFlushTimer()
        {
            if (_bridgeLogFlushTimer != null) return;
            _bridgeLogFlushTimer = new System.Windows.Threading.DispatcherTimer();
            _bridgeLogFlushTimer.Interval = TimeSpan.FromMilliseconds(50);
            _bridgeLogFlushTimer.Tick += (s, e) => FlushBridgeLog();
        }

        internal void QueueBridgeLog(string text, bool mirrorToPedalSerialMonitor = false)
        {
            if (string.IsNullOrEmpty(text)) return;
            Plugin?._calculations?.AppendBridgeLog(text);
            lock (_bridgeLogLock)
            {
                _pendingBridgeLog.Append(text);
                if (_pendingBridgeLog.Length > MaxBridgeLogChars)
                {
                    _pendingBridgeLog.Remove(0, _pendingBridgeLog.Length - MaxBridgeLogChars);
                }
                if (mirrorToPedalSerialMonitor)
                {
                    _pendingPedalMirrorLog.Append(text);
                    if (_pendingPedalMirrorLog.Length > MaxBridgeLogChars)
                    {
                        _pendingPedalMirrorLog.Remove(0, _pendingPedalMirrorLog.Length - MaxBridgeLogChars);
                    }
                }
            }
            if (_bridgeLogFlushTimer != null && !_bridgeLogFlushTimer.IsEnabled)
            {
                if (Dispatcher.CheckAccess())
                {
                    _bridgeLogFlushTimer.Start();
                }
                else
                {
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (_bridgeLogFlushTimer != null && !_bridgeLogFlushTimer.IsEnabled)
                            _bridgeLogFlushTimer.Start();
                    }));
                }
            }
        }

        private void FlushBridgeLog()
        {
            string bridgeBatch;
            string pedalBatch;
            lock (_bridgeLogLock)
            {
                if (_pendingBridgeLog.Length == 0 && _pendingPedalMirrorLog.Length == 0)
                {
                    _bridgeLogFlushTimer?.Stop();
                    return;
                }
                bridgeBatch = _pendingBridgeLog.ToString();
                _pendingBridgeLog.Clear();
                pedalBatch = _pendingPedalMirrorLog.ToString();
                _pendingPedalMirrorLog.Clear();
            }

            if (!string.IsNullOrEmpty(bridgeBatch))
            {
                AppendBridgeLogImmediate(bridgeBatch, recordToBuffer: false);
            }
            if (!string.IsNullOrEmpty(pedalBatch) && _serial_monitor_window != null && _serial_monitor_window.IsLoaded)
            {
                try
                {
                    AppendTextCapped(_serial_monitor_window.TextBox_SerialMonitor, pedalBatch, MaxBridgeLogChars);
                }
                catch { }
            }
        }

        internal void AppendBridgeLogImmediate(string text, bool recordToBuffer = true)
        {
            if (string.IsNullOrEmpty(text)) return;
            if (recordToBuffer)
            {
                Plugin?._calculations?.AppendBridgeLog(text);
            }
            if (TextBox_serialMonitor_bridge == null) return;
            if (Plugin?.Settings != null && Plugin.Settings.Serial_auto_clean_bridge && TextBox_serialMonitor_bridge.LineCount > 100)
            {
                TextBox_serialMonitor_bridge.Clear();
            }
            AppendTextCapped(TextBox_serialMonitor_bridge, text, MaxBridgeLogChars);
        }

        internal void ExportLogToFile(string logText, string fallbackText, string defaultPrefix, string dialogTitle)
        {
            string raw = string.IsNullOrEmpty(logText) ? fallbackText : logText;
            if (string.IsNullOrEmpty(raw))
            {
                System.Windows.MessageBox.Show("No log data to export.", dialogTitle, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            // Normalize mixed \r\n, \r, \n line endings to Windows CRLF so .txt files display proper line breaks everywhere.
            string normalized = raw.Replace("\r\n", "\n").Replace("\r", "\n").Replace("\n", "\r\n");

            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = dialogTitle,
                Filter = "Text files (*.txt)|*.txt|All files (*.*)|*.*",
                FileName = $"{defaultPrefix}_{DateTime.Now:yyyyMMdd_HHmmss}.txt"
            };
            if (Plugin != null && !string.IsNullOrEmpty(Plugin.logFolderPath))
            {
                try
                {
                    if (!System.IO.Directory.Exists(Plugin.logFolderPath))
                    {
                        System.IO.Directory.CreateDirectory(Plugin.logFolderPath);
                    }
                    dlg.InitialDirectory = Plugin.logFolderPath;
                }
                catch
                {
                    // Fallback to dialog default directory if log folder cannot be created/accessed.
                }
            }
            if (dlg.ShowDialog() == true)
            {
                try
                {
                    System.IO.File.WriteAllText(dlg.FileName, normalized, Encoding.UTF8);
                }
                catch (Exception ex)
                {
                    System.Windows.MessageBox.Show($"Failed to export log:\n{ex.Message}", dialogTitle, MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private static void AppendTextCapped(System.Windows.Controls.TextBox tb, string text, int maxChars)
        {
            if (tb == null || string.IsNullOrEmpty(text)) return;
            string current = tb.Text;
            if (current.Length + text.Length > maxChars)
            {
                int keepLen = maxChars / 2;
                int start = Math.Max(0, current.Length - keepLen);
                int nl = current.IndexOf('\n', start);
                if (nl >= 0 && nl + 1 < current.Length) start = nl + 1;
                tb.Text = current.Substring(start) + text;
            }
            else
            {
                tb.AppendText(text);
            }
            tb.ScrollToEnd();
        }

    }
}