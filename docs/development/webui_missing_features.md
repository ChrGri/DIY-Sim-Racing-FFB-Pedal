# WebAPI / WebUI Gap Checklist for Removing WPF UI

This document tracks the remaining **architectural coupling** and **missing features** in the DIY FFB Pedal SimHub plugin required to completely remove the WPF UI (`DIYFFBPedalControlUI`, `UICallback`, `UIFunction`, `UIElement`) and run solely on the WebAPI / WebUI.

---

## Completed

- [x] **Pedal Hardware Mechanics & Safety Settings** (mirrors `GeneralSetting_PedalSetting.xaml`)
  - Added the `hardware` object to `GET/POST /api/config` and the **Hardware (Mechanics & Safety)** card in WebUI Config Editor → Settings, integrated with `HardwareLocked` and `HardwareGuard`:
    - `loadcell_rating` (Load cell capacity, 2–510 kg in 2 kg steps)
    - `spindlePitch_mmPerRev_u8` (Spindle pitch, 1–10 mm/rev)
    - `invertLoadcellReading_u8` (Invert load cell signal)
    - `invertMotorDirection_u8` (Invert servo direction)
    - `enableBrakeResistor_u8` / `brakeResistorResistance_Ohm_u8` (Regen handling mode & resistance in Ohm)
    - `stepLossFunctionFlags_u8` (Step loss recovery & endstop crash protection)
    - `wakeOnPluginOnly_u8` (Wait for SimHub before homing)

---

## 1. Core Architectural Coupling (Required Before Removing WPF UI)

Several non-UI hardware communication loops and background services are currently owned by `DIYFFBPedalControlUI` and `UICallback/`. Removing WPF UI without decoupling these will break hardware I/O or cause runtime exceptions.

### 1.1 Hardware Communication & Background Timers
- [ ] **Auto-connect timer (`connect_timer`)**: Move out of `DIYFFBPedalControlUI.xaml.cs` / `UICallback/AutoConnectTimer.cs` into a headless service under `PluginCallback/` (replace `System.Windows.Forms.Timer` with `System.Threading.Timer` or a background `Task`).
- [ ] **Pedal serial read loop (`pedal_serial_read_timer`)**: Extract from `UICallback/SerialTImer.cs` into a headless background service.
- [ ] **Bridge serial read loop (`ESP_host_serial_timer`)**: Extract from `UICallback/BridgeSerialTimer.cs` into a headless background service.
- [ ] **Bridge HID receive subscription**: `Plugin.BridgeHidService.OnDataReceived += HidRecieveCallback;` is currently only subscribed in the `DIYFFBPedalControlUI` constructor. Move subscription into `DIY_FFB_Pedal.Init()` and decouple `UICallback/HidRecieveCallback.cs` from WPF controls.

### 1.2 vJoy Lifecycle & Axis Output
- [ ] **vJoy Acquire / Relinquish**: Move `AcquireVJD()` / `RelinquishVJD()` out of `UIFunction/SettingSection_System.xaml.cs` and `DIYFFBPedal.cs` (`wpfHandle.PedalSettingsSection._joystick`) into a standalone service so toggling `vjoyOutput` / `vjoyOrder` via `POST /api/system/settings` takes effect immediately.
- [ ] **vJoy axis updates**: Ensure vJoy axis writes remain active once `SerialTImer` and `BridgeSerialTimer` are extracted.

### 1.3 `wpfHandle` Null-Safety & Shared Helper Relocation
- [ ] **SimHub Actions null-safety**: `DIYFFBPedal.cs` calls `wpfHandle` without null checks in `ApplyProfile`, the 6 Profile Shortcut actions, and `Log Pedal State`. Guard or remove WPF calls.
- [ ] **Decouple I/O error reporting**: `PluginCallback/PedalIoCallback.cs` writes directly to `wpfHandle.TextBox2.Text` on errors; redirect to plugin logging or a shared status buffer.
- [ ] **Relocate `ServoLedIndicator`**: `PluginCallback/EffectPipelineEngine.cs` and `PluginCallback/WebApiServer.cs` reference `UIFunction.ServoLedIndicator`; move it into `PluginCallback/` or `VariablesStruct/`.

### 1.4 Existing WebAPI Endpoints Still Dependent on `wpfHandle`
- [ ] `POST /api/pedal/connect`: Extract `ConnectPedalSerial` / `DisconnectPedalSerial` from WPF (currently returns `409 Conflict` when `wpfHandle == null`).
- [ ] `POST /api/bridge/connect`: Extract `ConnectBridgeSerial` / `DisconnectBridgeSerial` from WPF (currently returns `409 Conflict` when `wpfHandle == null`).
- [ ] `GET /api/bridge/log` & `POST /api/bridge/log/clear`: Store Bridge serial logs in a headless ring buffer (e.g., in `CalculationVariables`) instead of reading `wpf.TextBox_serialMonitor_bridge`.
- [ ] `GET /api/wireless/telemetry`: Move ESP-NOW delay / packet rate / jitter tracking out of `DIYFFBPedalControlUI.UpdateRudderLatency` into a background service (and remove the `Tab_Rudder.IsSelected` gate).
- [ ] `GET /api/wireless/spectrum` & `POST /api/wireless/scan`: Move Wi-Fi spectrum snapshot storage and `SendWifiChannelCommand` out of `DIYFFBPedalControlUI`.
- [ ] `POST /api/rudder/toggle` & `POST /api/rudder`: Move `RudderActions()` (2/3-pedal detection, sending rudder config, restoring original pedal configs on disable) and `RudderParameterLiveUpdate()` into a headless service.
- [ ] `GetThemeAccentHex()`: Remove dependency on `System.Windows.Application.Current` or replace with a settings-based accent color fallback.

---

## 2. Missing Features in WebAPI / WebUI

### 2.1 Pedal Dynamics & Advanced ABS Parameters
- [ ] **Soft Endstop dynamics** (mirrors `UIFunction/GeneralSetting_Dynamics.xaml`)
  - `endstopTravelRange_mm_u8` (Soft endstop travel, 0–10 mm)
  - `endstopStiffness_kg_mm_u8` (Soft endstop stiffness, 10–200 kg/mm)
- [ ] **ABS/TC test & force-threshold simulation** (mirrors `UIFunction/EffectsTab_ABS.xaml`)
  - `Test ABS/TC` live vibration test toggle
  - `Simulate_ABS_trigger` (ABS above force threshold) and `Simulate_ABS_value`

### 2.2 Servo Modbus Register Management
(Mirrors `UIFunction/ServoRegisterWindow.xaml.cs`, `UICallback/ServoCallbacks.cs`)
- [ ] Read / batch-read servo Modbus registers
- [ ] Write / batch-write servo Modbus registers
- [ ] Apply recommended parameter presets (e.g., Smooth / Standard)
- [ ] Flash parameters to servo EEPROM (`FlashToServo`)
- [ ] Clear servo alarms (`ClearServoAlarms`)
- [ ] Reset servo to factory defaults (`ResetToFactory`)
- [ ] Import / export servo parameter sets

### 2.3 Live Telemetry Plotter (Extended State Oscilloscope)
(Mirrors `UIFunction/LivePlot_ExtendedState.xaml`)
- [ ] Stream Extended State telemetry via WebSocket or dedicated endpoint (servo current, velocity, target position, raw/filtered force, bus voltage, regen power, etc.)
- [ ] WebUI live oscilloscope view (signal selector, zoom/pan, Latency Check & Power presets with trigger markers)
- [ ] Export displayed time window in pedal state log format (`.txt` + config `.json`)

### 2.4 Advanced Config File Management
(Mirrors `UIFunction/Listbox_PedalConfig.xaml`, `UICallback/btnCallbacks.cs`)
- [ ] Delete config file
- [ ] Rename config file
- [ ] Read current config from pedal (`ReadConfigFromPedal`)
- [ ] Reset active config to defaults (`Reset to Default`)
- [ ] Import / export individual pedal config JSON files
- [ ] Import / export rudder config files
- [ ] Batch legacy config upgrade tool (mirrors `ConfigUpdateWIndow.xaml`)

### 2.5 Bridge Advanced Features & Firmware Flashing Gaps
(Mirrors `UICallback/btnCallbacks.cs`, `UIFunction/SettingSection_System.xaml`)
- [ ] **Fanatec Vibration toggle**: Read/write Bridge Fanatec vibration setting (`FanatecVibrationToggle`)
- [ ] **Bridge OTA update**: Update Bridge firmware over Wi-Fi
- [ ] **Bridge bootloader mode**: Reboot Bridge into download/bootloader mode
- [ ] **Bridge debug log print**: Trigger Bridge debug info printout
- [ ] **Bridge joystick flashing & debug**
- [ ] **Custom local USB firmware flashing**: `POST /api/firmware/usb/flash` currently rejects `board == "CUSTOM_LOCAL"`; add support for uploading custom `.bin` files

### 2.6 Script Pipeline Helper Tools
(Mirrors `UIFunction/EffectPipelinePlotWindow.cs`, `EffectTestWindow.cs`, `AskAiScriptWindow.cs`)
- [ ] Real-time effect pipeline waveform plot
- [ ] Built-in test scenario simulator (`EffectTestScenarios` continuous simulation; `/api/scripts/test` currently only performs a single static evaluation)
- [ ] AI script generation helper (`AskAiScriptWindow`)

### 2.7 Plugin System & Online Features
- [ ] **WebServer configuration**: Port, Localhost-only toggle, mDNS hostname, enable/disable toggle (needed in WebUI or standalone config once WPF is removed)
- [ ] **Plugin self-updater & update settings** (mirrors `PluginUpdaterWindow.xaml`, `UpdateSettingWindow.xaml`)
- [ ] **Online Profiles browser, preview & download** (mirrors `OnlineProfile.xaml`)
- [ ] **Language pack download & localization switching** (mirrors `LanguageDownloadWindow.xaml`)
