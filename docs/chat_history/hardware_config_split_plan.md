# Plan: Split `DapConfig` into Hardware Config (Boot-Only) and Runtime Config

## 1. Objective & Scope
Separate the current monolithic `PayloadPedalConfig_t` / `DapConfig_t` into two distinct configuration structures, protocol payloads, and EEPROM regions:
1. **Hardware Config (`PayloadHardwareConfig_t` / `DapHardwareConfig_t`)**: Parameters that are only applied during `setup()` or define fixed physical/mechanical hardware properties (requiring a reboot—and re-homing—to take effect).
2. **Runtime Config (`PayloadPedalConfig_t` / `DapConfig_t`)**: All remaining tuning, force/travel curve, filter, and effect parameters that update dynamically at runtime without restarting.

---

## 2. Parameter Classification

### A. Hardware Config (`PayloadHardwareConfig_t`) — Boot / Reboot-Required
| Field | Type | Current Source | Role & Rationale |
| :--- | :--- | :--- | :--- |
| `pedalType_u8` | `uint8_t` | `PayloadPedalConfig.h` | Sets USB HID PID/device name (`SetupController_USB`), OTA AP hostname (`g_apHost_pc`), boot sound, and `s_localPedalType_u8`. *(Assigned by SimHub's existing role-assignment flow; not displayed in the `ConfigEditorWindow` Hardware UI.)* |
| `loadcellRating_u8` | `uint8_t` | `PayloadPedalConfig.h` | Only applied once in `setup()` via `loadcell->setLoadcellRating()`. |
| `invertMotorDirection_u8` | `uint8_t` | `PayloadPedalConfig.h` | Only passed once in `setup()` to `StepperWithLimits` constructor (`FastNonAccelStepper` + `invertMotorDir_global_b`). |
| `endstopDetectionThreshold_u8` | `uint8_t` | `PayloadPedalConfig.h` | Only passed once in `setup()` to `StepperWithLimits` constructor. *(Also fix the existing bug in `StepperWithLimits.cpp` line 108 where `constrain(endstopDetectionThreshold_u8, 10, 50)` ignores the constructor parameter `_endstopDetectionThreshold`.)* |
| `wakeOnPluginOnly_u8` | `uint8_t` | `PayloadPedalConfig.h` | Evaluated once in `setup()` to decide between auto-homing vs. standby (`PEDAL_STATE_STANDBY_WAITING_FOR_WAKEUP_E`). |
| `spindlePitch_mmPerRev_u8` | `uint8_t` | `PayloadPedalConfig.h` | Physical ball-screw lead/pitch (mm/rev); defines step-to-mm kinematics and homing travel. |
| `lengthPedalA_i16` | `int16_t` | `PayloadPedalConfig.h` | Physical pedal arm geometry (mm). |
| `lengthPedalB_i16` | `int16_t` | `PayloadPedalConfig.h` | Physical pedal linkage geometry (mm). |
| `lengthPedalD_i16` | `int16_t` | `PayloadPedalConfig.h` | Physical pedal linkage geometry (mm). |
| `lengthPedalCHorizontal_i16` | `int16_t` | `PayloadPedalConfig.h` | Physical horizontal mounting offset (mm). |
| `lengthPedalCVertical_i16` | `int16_t` | `PayloadPedalConfig.h` | Physical vertical mounting offset (mm). |
| `lengthPedalTravel_i16` | `int16_t` | `PayloadPedalConfig.h` | Physical maximum pedal travel (mm). |
| `isConfigured_u8` | `uint8_t` | *(New)* | `0` = factory/default unconfirmed config; `1` = user-confirmed (or legacy-migrated) hardware config. |

### B. Runtime Config (`PayloadPedalConfig_t`) — Live-Updatable
All remaining fields currently in `Common_Libs/DiyActivePedal_types/src/PayloadPedalConfig.h`:
- **Travel & Force Limits**: `pedalStartPosition_u8`, `pedalEndPosition_u8`, `maxForce_fl32`, `preloadForce_fl32`
- **Force vs. Travel Curve**: `quantityOfControl_u8`, `relativeForce00~10_u8`, `relativeTravel00~10_u8`
- **Joystick & Toe-Brake Mapping**: `numOfJoystickMapControl_u8`, `joystickMapOrig00~10_u8`, `joystickMapMapped00~10_u8`, `numOfJoystickMapControlToe_u8`, `joystickMapOrigToe00~10_u8`, `joystickMapMappedToe00~10_u8`
- **Effects**:
  - ABS (`absFrequency_u8`, `absAmplitude_u8`, `absPattern_u8`, `absForceOrTarvelBit_u8`, `simulateAbsTrigger_u8`, `simulateAbsValue_u8`)
  - RPM (`rpmMaxFreq_u8`, `rpmMinFreq_u8`, `rpmAmp_u8`)
  - Bite Point (`bpTriggerValue_u8`, `bpAmp_u8`, `bpFreq_u8`, `bpTrigger_u8`)
  - G-Force (`gMulti_u8`, `gWindow_u8`)
  - Wheel Slip (`wsAmp_u8`, `wsFreq_u8`)
  - Road Impact (`roadMulti_u8`, `roadWindow_u8`)
  - Custom Vibrations 1–4 (`cvAmp1~4_u8`, `cvFreq1~4_u8`)
- **Filters & Control**: `maxGameOutput_u8`, `kfModelNoise_u8`, `kfModelOrder_u8`, `kfJoystick_u8`, `kfModelNoiseJoystick_u8`, `travelAsJoystickOutput_u8`, `invertLoadcellReading_u8`, `stepLossFunctionFlags_u8`, `servoIdleTimeout_u8`, `minForceForEffects_u8`, `virtualPedalMassInPercent_u8`, `virtualPedalDampingInPercent_u8`, `endstopStiffness_kg_mm_u8`, `endstopTravelRange_mm_u8`, `dampingProgression_u8`, `coulombFrictionIn0p1N_u8`
- **Regen / Brake Resistor**: `enableBrakeResistor_u8`, `brakeResistorResistance_Ohm_u8`
- **Debug & Metadata**: `debugFlags0_u8`, `configHash_u32`

---

## 3. Implementation Plan by Component

### Phase 1: Shared Types & Protocol (`Common_Libs/DiyActivePedal_types/`)
1. **Define New Payload Type & Version** in `src/PedalDefine.h`:
   - Add `DAP_PAYLOAD_TYPE_HARDWARE_CONFIG_U8` (e.g., `105U`) and `DAP_VERSION_HARDWARE_CONFIG_U8` (e.g., `1U`).
   - Bump `DAP_VERSION_CONFIG_U8` (from `177U` to `178U`) since `PayloadPedalConfig_t` layout will shrink.
2. **Define EEPROM Layout** in `src/PedalDefine.h` (total `DAP_EEPROM_SIZE_U32 = 2048U`):
   - `0 .. 127`: MAC table (`DAP_MAC_ADDRESSES_EEPROM_OFFSET_U32 = 0U`)
   - `128 .. 255`: Hardware Config (`DAP_HW_CONFIG_EEPROM_OFFSET_U32 = 128U`)
   - `256 .. 2047`: Runtime Pedal Config (`DAP_CONFIG_EEPROM_OFFSET_U32 = 256U`, keeping `128U` as `DAP_CONFIG_EEPROM_LEGACY_OFFSET_U32` for one-time boot migration).
3. **Create `PayloadHardwareConfig.h`**:
   - Define `PayloadHardwareConfig_t` (`__attribute__((packed))`) containing the 13 boot/hardware fields listed in Section 2A (including `pedalType_u8` and `isConfigured_u8`).
   - Add `DapHardwareConfig_t` (`PayloadHeader_t` + `PayloadHardwareConfig_t` + `PayloadFooter_t`) to `DiyActivePedal_types.h` with `initializeDefaults()` (setting `isConfigured_u8 = 0` and `pedalType_u8 = PEDAL_ID_UNKNOWN`), `loadFromEeprom()`, and `storeToEeprom()`.
4. **Update `PayloadPedalConfig.h`**:
   - Remove the 12 hardware fields moved to `PayloadHardwareConfig_t`.
   - Update `DapConfig_t::initializeDefaults()` and `DapCalculationVariables_t::updateFromConfig(...)` in `ESP32/src/DiyActivePedal_types.cpp` so `pedalType_u8`, geometry, and `spindlePitch_mmPerRev_u8` are sourced from `DapHardwareConfig_t` (e.g., pass `const DapHardwareConfig_t&` into `updateFromConfig()` or initialize them once from boot-loaded `DapHardwareConfig_t`).
   - Update `static_assert` bounds checks for both structs against `DAP_EEPROM_SIZE_U32`.

### Phase 2: Pedal Firmware (`ESP32/`)
1. **Global Storage & Thread-Safe Access**:
   - Introduce a global `DapHardwareConfig_t` holder (similar to `global_dap_config_class`) or extend the config manager to hold both `DapHardwareConfig_t` and `DapConfig_t`.
2. **Refactor `setup()` in `ESP32/src/Main.cpp`**:
   - Load and validate `DapHardwareConfig_t` from `DAP_HW_CONFIG_EEPROM_OFFSET_U32` first (header type, version, CRC16, plausibility). On failure, initialize safe defaults and heal EEPROM.
   - If `PEDAL_HARDWARE_ASSIGNMENT` is enabled, apply CFG1/CFG2 pin override to `DapHardwareConfig_t.payloadHardwareConfig_st.pedalType_u8`.
   - Feed `DapHardwareConfig_t` into:
     - `usbManager.begin(...)` / `SetupController_USB()`
     - `StepperWithLimits` constructor (`invertMotorDirection_u8`, `endstopDetectionThreshold_u8`) — and fix `StepperWithLimits.cpp` line 108 to constrain `_endstopDetectionThreshold`.
     - `loadcell->setLoadcellRating(...)`
     - `wakeOnPluginOnly_u8` standby/homing decision
     - `g_apHost_pc` (OTA hostname) & `Buzzer.InitializedSound()`
   - Load and validate `DapConfig_t` from `DAP_CONFIG_EEPROM_OFFSET_U32` independently, then call `dap_calculationVariables_st.updateFromConfig(...)` and `performPedalHomingSequence(...)`.
   - **Unconfigured Safety Guard**: If `isConfigured_u8 == 0`, optionally hold the pedal in standby (skipping auto-homing) with a distinct LED indicator until the user completes Hardware Config and reboots, preventing incorrect motor direction or spindle pitch from causing endstop crashes.
3. **Update Geometry & Kinematics Call Sites**:
   - Update `PedalGeometry.h`, `StepperMovementStrategy.h`, `StepperMovementStrategy_MPC.h`, `StepperMovementStrategy_Rudder.h`, `StepperWithLimits.cpp`, and `Main.cpp` to read `spindlePitch_mmPerRev_u8` and `lengthPedalA/B/D/CHorizontal/CVertical/Travel_i16` from the boot-loaded `DapHardwareConfig_t` (or cached fields on `DapCalculationVariables_t`) instead of `DapConfig_t`.
4. **Serial RX / ESP-NOW / Readback & Config Handling**:
   - Add `case DAP_PAYLOAD_TYPE_HARDWARE_CONFIG_U8:` in:
     - `ESP32/src/Main.cpp` (serial RX parser, expected packet length lookup, and echo/get-config responses)
     - `ESP32/include/WirelessCommunication_pedal.h` (ESP-NOW RX handler & echo to bridge)
   - **Readback Action**: Add `returnHardwareConfig_u8` to `PayloadPedalAction_t` (`Common_Libs/DiyActivePedal_types/src/PayloadAction.h`) — and/or send `DapHardwareConfig_t` alongside `DapConfig_t` when `returnPedalConfig_u8` is set — so SimHub can request and read the current Hardware Config from the pedal at any time.
   - When a valid `DapHardwareConfig_t` is received:
     - Validate CRC & plausibility, set `isConfigured_u8 = 1`, store to EEPROM (`DAP_HW_CONFIG_EEPROM_OFFSET_U32`), and send an echo/ACK back to the host/bridge.
     - Do **not** hot-apply boot-only fields mid-run; require/trigger a reboot (`ESP.restart()` or UI reboot prompt) so the pedal cleanly re-initializes USB, stepper, loadcell, and homing.
   - *(Optional telemetry bit)*: Expose an unconfigured flag bit in `PayloadPedalStateBasic_t::pedalStatus_u8` when `isConfigured_u8 == 0` so the plugin detects it immediately from state packets.
   - Split `isPedalConfigPlausible()` in `Main.cpp` into `isHardwareConfigPlausible()` (checking `spindlePitch_mmPerRev_u8`, `lengthPedal*`, `loadcellRating_u8`, `endstopDetectionThreshold_u8`, etc.) and `isPedalConfigPlausible()` (checking runtime forces, curves, etc.).
   - Retain the existing `DapConfig_t` runtime update and **Set as Startup** (`storeToEeprom_u8`) flow: runtime changes apply immediately, and when `storeToEeprom_u8` is set, `DapConfig_t` is persisted to EEPROM (`DAP_CONFIG_EEPROM_OFFSET_U32`) as the startup profile without affecting `DapHardwareConfig_t`.
   - Update role assignment (`miscTask`, `WirelessCommunication_pedal.h`) to persist `pedalType_u8` in `DapHardwareConfig_t` instead of `DapConfig_t`.

### Phase 3: Bridge Firmware (`ESP32_master/`)
1. **Packet Routing & Caching**:
   - Add `DapHardwareConfig_t` storage per pedal (`dap_hw_config_st[3]`) in `ESP32_master/src/Main.cpp`.
   - Register `DAP_PAYLOAD_TYPE_HARDWARE_CONFIG_U8` in packet length calculation (`sizeof(DapHardwareConfig_t)`), USB CDC RX (`Main.cpp`), USB HID (`TinyusbJoystick.cpp`), and ESP-NOW TX/RX (`WirelessCommunication_bridge.h`).
   - Forward `DapHardwareConfig_t` between PC/SimHub and the target pedal by `pedalTag_u8` just like `DapConfig_t`.

### Phase 4: SimHub Plugin (`SimHubPlugin/`)
1. **C# Data Structures & Serialization**:
   - Create `payloadHardwareConfig.cs` and `DAP_hardware_config_st.cs` in `SimHubPlugin/VariablesStruct/` matching the packed C++ layout (`StructLayout(LayoutKind.Sequential, Pack = 1)`).
   - Remove the 12 hardware fields from `SimHubPlugin/VariablesStruct/payloadPedalConfig.cs` and bump `DAP_VERSION_CONFIG_U8` in `DAP_config_st.cs` to match firmware.
   - Update JSON profile load/save (`PluginCallback/ConfigListService.cs` and migration logic) so existing user profiles seamlessly extract or ignore legacy hardware fields when loading runtime profiles.
   - **Hardware Config File Storage (`hw_config/`)**:
     - Add a `hw_config` directory under `PluginsData\Common\<baseFolderName>\hw_config` (alongside the existing config/profile folders in `ConfigListService.cs`).
     - Implement **Export** (serialize `DAP_hardware_config_st` to `.json` via `Newtonsoft.Json` into `hw_config\`) and **Load / Import** (enumerate/select `.json` files from `hw_config\`, deserialize, and populate the Hardware Settings UI while preserving the target pedal's assigned `pedalType_u8`).
2. **Readback, Communication & `ConfigEditorWindow` Display**:
   - Add send/receive handlers for `DAP_PAYLOAD_TYPE_HARDWARE_CONFIG_U8` in the serial/USB communication layer, and trigger a Hardware Config readback on pedal connect and on "Read from pedal" alongside `DapConfig_t`.
   - Bind `DapHardwareConfig_t` readback values to the **Config Editor** (`UIFunction/ConfigEditorWindow.xaml`, `ConfigEditorWindow.xaml.cs`, and `UICallback/updateUIfromConfig.cs`) so the Hardware Config parameters (Loadcell Rating, Invert Motor Direction, Endstop Threshold, Wake on Plugin Only, Spindle Pitch, Pedal Geometry, and `isConfigured_u8` status) are displayed and editable in the Hardware section of `ConfigEditorWindow`. *(`pedalType_u8` is kept in `DapHardwareConfig_t` for firmware/assignment use and is not displayed in the SimHub Hardware UI.)*
   - Add **Export HW Config** and **Load HW Config** UI actions in `ConfigEditorWindow` (reading/writing `.json` files in `hw_config\`).
   - Separate UI save actions:
     - **Hardware Settings** (`StoreHardwareOnPedal_Click`, `CopyHardwareToOtherPedals_Click`) → Saving sets `isConfigured_u8 = 1`, writes `DapHardwareConfig_t` to EEPROM, and prompts/triggers a **Pedal Reboot** so changes take effect.
     - **Pedal / Profile Settings** (Travel %, Force, Curves, Effects, Filters, Brake Resistor) →
       - **Config List Apply / Save into RAM** (`storeToEeprom_u8 = false`): Retain the existing Config List Apply action so users can apply any Runtime Config profile from the list directly into pedal RAM for immediate live use without writing to EEPROM or rebooting.
       - **Set as Startup / Save to pedal** (`storeToEeprom_u8 = true`, `BtnSetStartup_Click`): Retain the existing action to persist the active Runtime Config (`DapConfig_t`) to EEPROM (`DAP_CONFIG_EEPROM_OFFSET_U32`) for subsequent boots.
   - **Unconfigured Prompt / Guided Setup**: When a pedal connects, check `DapHardwareConfig_t.isConfigured_u8 == 0` (via initial config readback or the `pedalStatus_u8` flag) and automatically open the Guided Setup / Hardware Config prompt in `ConfigEditorWindow` so the user confirms and saves the correct hardware settings.

---

## 4. Migration & Verification Checklist
- **Backward Compatibility**: During firmware boot, if `DAP_HW_CONFIG_EEPROM_OFFSET_U32` is empty/invalid while a legacy v177 `DapConfig_t` exists at `128U`, migrate the 12 hardware fields into `DapHardwareConfig_t` once with `isConfigured_u8 = 1` (so existing users are not prompted again) before resetting `DapConfig_t` to defaults at `256U`.
- **Verification**:
  - Verify `sizeof(DapHardwareConfig_t)` and `sizeof(DapConfig_t)` match identically between C++ (`ESP32`, `ESP32_master`) and C# (`SimHubPlugin`).
  - Test modifying a Runtime Config parameter (e.g., `maxForce_fl32`, `absAmplitude_u8`) and confirm immediate effect without reboot.
  - Test modifying a Hardware Config parameter (e.g., `loadcellRating_u8`, `invertMotorDirection_u8`, `spindlePitch_mmPerRev_u8`) and confirm EEPROM persistence + application after reboot.
