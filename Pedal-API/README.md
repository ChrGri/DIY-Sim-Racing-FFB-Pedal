# Pedal-API — External Control Protocol & Test Client

This folder provides a standalone Python test client (`test_pedal_api.py`) and full protocol reference for the **DIY Sim Racing FFB Pedal** external API.

The API is split into two independent channels and **requires no pedal firmware changes**:
1. **Control Plane (HTTP JSON, default `http://127.0.0.1:8085`)**: Pedal state queries, **explicit per-pedal live config read/write/apply** (no disk save / no EEPROM writes), and EffectPipeline output/status queries.
2. **Data Plane (JSON UDP, localhost-only `udp://127.0.0.1:8086`)**: Bypasses SimHub's 60 Hz `DataUpdate` loop to receive high-rate external force/angle/relative-force offsets and pack them into the existing `DAP_effect_pipeline_st` packet (500 Hz / up to 21 samples per packet).

---

## Quick Start (Standalone Python Test Client)

`test_pedal_api.py` uses only the Python standard library (`urllib`, `socket`, `json`) — **no `pip install` required**.

### Prerequisites
1. Launch SimHub with the plugin built to include `WebApiServer` and `EffectPipelineUdpListener`.
2. For UDP vibration/position injection tests, `Pipeline_warning_ack` must be accepted in the plugin settings (check `pipelineWarningAck` via `GET /api/state`), and the target pedal must be connected.

### Common Test Commands

```bash
# 1. Query real-time status of all 3 pedals plus API/protocol versions
python Pedal-API/test_pedal_api.py state

# 2. Read current config for a specific pedal (0=clutch, 1=brake, 2=throttle)
python Pedal-API/test_pedal_api.py config-get --pedal brake

# 3. Run round-trip config validation (checks missing-pedal HTTP 400, updates maxForce, verifies readback, restores)
python Pedal-API/test_pedal_api.py config-test --pedal brake

# 4. Update specific config fields for a pedal (partial JSON patch; live RAM only)
python Pedal-API/test_pedal_api.py config-set --pedal throttle --json '{"maxForce": 25, "preloadForce": 3}'

# 5. List config files / apply (live RAM only)
python Pedal-API/test_pedal_api.py configs --pedal brake
python Pedal-API/test_pedal_api.py config-apply --pedal brake --file-name GT3.json

# 6. Inspect EffectPipeline script slots and external UDP channel status
python Pedal-API/test_pedal_api.py outputs

# 7. UDP single-value angle vibration test (200 Hz send rate, 5 Hz sine, +/-0.5 deg, 3 seconds)
python Pedal-API/test_pedal_api.py udp-stream --pedal brake --type angle --mode single --rate 200 --freq 5 --amp 0.5 --duration 3

# 8. UDP batch sample-array test (500 Hz samples packed at 100 Hz packet rate, +/-5 N force, 10 Hz sine)
python Pedal-API/test_pedal_api.py udp-stream --pedal brake --type force --mode batch --rate 100 --freq 10 --amp 5.0 --duration 3
```

---

## HTTP JSON API Specification (default `127.0.0.1:8085`)

### General Rules
- All responses use `application/json; charset=utf-8` with CORS headers (`Access-Control-Allow-Origin: *`).
- **Explicit `pedal` targeting**: Every single-pedal endpoint **requires** an explicit `pedal` value:
  - `0` or `"clutch"`
  - `1` or `"brake"`
  - `2` or `"throttle"`
  - Case-insensitive. Missing or invalid values return `400 Bad Request` (never defaults silently to Brake).
- **Versioning**: `/api/state`, `/api/config`, `/api/configs`, and `/api/scripts/outputs` include `protocolVersion` (the plugin's `Constants.pedalConfigPayload_version`).

### Endpoints

| Method | Path | Parameters / Request Body | Description |
| :--- | :--- | :--- | :--- |
| `GET` | `/api/state` | None | Connection state, force, travel, angle, active config name for all 3 pedals, UDP port, and `pipelineWarningAck` |
| `GET` | `/api/config` | `?pedal={0\|1\|2\|name}` | Read the raw `payloadPedalConfig_` struct JSON for the specified pedal |
| `POST` | `/api/config` | `?pedal=...` (or `pedal` in body) + partial `payloadPedalConfig_` JSON patch (flat or nested under `"config"`) | Patch `payloadPedalConfig_` directly via `JsonConvert.PopulateObject`, apply live via `ConfigLiveService.QueueDirect` (RAM only; never writes EEPROM or disk) |
| `GET` | `/api/configs` | `?pedal=...` (optional) | List available config files (includes `activeConfig` when `pedal` is provided) |
| `POST` | `/api/configs/apply` | `{ "pedal": ..., "fileName": "..." }` | Apply a saved config file to the specified pedal (live RAM only) |
| `GET` | `/api/scripts/outputs` | None | Query EffectPipeline script slot outputs and external UDP channel status for all 3 pedals |

### `GET/POST /api/config` Schema (Single Source of Truth)
`GET /api/config` and `POST /api/config` directly serialize/patch `DAP_config_st.payloadPedalConfig_` from `SimHubPlugin/VariablesStruct/payloadPedalConfig.cs` — no separate DTO mapping is maintained.

- **`GET /api/config?pedal=2` response envelope** (full `protocolVersion: 177` example):
  ```json
  {
    "protocolVersion": 177,
    "pedal": 2,
    "pedalName": "Throttle",
    "config": {
      "pedalStartPosition": 19,
      "pedalEndPosition": 77,
      "maxForce": 6.9999814,
      "preloadForce": 1.99999988,
      "quantityOfControl": 6,
      "relativeForce00": 0,
      "relativeForce01": 20,
      "relativeForce02": 40,
      "relativeForce03": 60,
      "relativeForce04": 80,
      "relativeForce05": 100,
      "relativeForce06": 0,
      "relativeForce07": 0,
      "relativeForce08": 0,
      "relativeForce09": 0,
      "relativeForce10": 0,
      "relativeTravel00": 0,
      "relativeTravel01": 20,
      "relativeTravel02": 40,
      "relativeTravel03": 60,
      "relativeTravel04": 80,
      "relativeTravel05": 100,
      "relativeTravel06": 0,
      "relativeTravel07": 0,
      "relativeTravel08": 0,
      "relativeTravel09": 0,
      "relativeTravel10": 0,
      "numOfJoystickMapControl": 6,
      "joystickMapOrig00": 0,
      "joystickMapOrig01": 20,
      "joystickMapOrig02": 40,
      "joystickMapOrig03": 60,
      "joystickMapOrig04": 80,
      "joystickMapOrig05": 100,
      "joystickMapOrig06": 0,
      "joystickMapOrig07": 0,
      "joystickMapOrig08": 0,
      "joystickMapOrig09": 0,
      "joystickMapOrig10": 0,
      "joystickMapMapped00": 0,
      "joystickMapMapped01": 20,
      "joystickMapMapped02": 40,
      "joystickMapMapped03": 60,
      "joystickMapMapped04": 80,
      "joystickMapMapped05": 100,
      "joystickMapMapped06": 0,
      "joystickMapMapped07": 0,
      "joystickMapMapped08": 0,
      "joystickMapMapped09": 0,
      "joystickMapMapped10": 0,
      "absFrequency": 30,
      "absAmplitude": 51,
      "absPattern": 1,
      "absForceOrTarvelBit": 1,
      "lengthPedal_a": 255,
      "lengthPedal_b": 160,
      "lengthPedal_d": 10,
      "lengthPedal_c_horizontal": 259,
      "lengthPedal_c_vertical": 57,
      "lengthPedal_travel": 68,
      "Simulate_ABS_trigger": 0,
      "Simulate_ABS_value": 100,
      "RPM_max_freq": 40,
      "RPM_min_freq": 10,
      "RPM_AMP": 23,
      "BP_trigger_value": 60,
      "BP_amp": 54,
      "BP_freq": 15,
      "BP_trigger": 0,
      "G_multi": 50,
      "G_window": 10,
      "WS_amp": 0,
      "WS_freq": 15,
      "Impact_multi": 35,
      "Impact_window": 30,
      "CV_amp_1": 70,
      "CV_freq_1": 44,
      "CV_amp_2": 0,
      "CV_freq_2": 10,
      "CV_amp_3": 0,
      "CV_freq_3": 0,
      "CV_amp_4": 0,
      "CV_freq_4": 0,
      "maxGameOutput": 100,
      "kf_modelNoise": 255,
      "kf_modelOrder": 0,
      "debug_flags_0": 0,
      "loadcell_rating": 25,
      "travelAsJoystickOutput_u8": 1,
      "invertLoadcellReading_u8": 0,
      "invertMotorDirection_u8": 0,
      "spindlePitch_mmPerRev_u8": 5,
      "pedal_type": 2,
      "stepLossFunctionFlags_u8": 3,
      "kf_Joystick_u8": 1,
      "kf_modelNoise_joystick": 1,
      "servoIdleTimeout": 30,
      "minForceForEffects": 2,
      "configHash_u32": 3269637405,
      "endstopDetectionThreshold": 10,
      "virtualPedalMass_u8": 200,
      "virtualPedalDamping_u8": 100,
      "endstopStiffness_kg_mm_u8": 10,
      "endstopTravelRange_mm_u8": 0,
      "dampingProgression_u8": 0,
      "coulombFrictionIn0p1N_u8": 85,
      "wakeOnPluginOnly_u8": 0,
      "numOfJoystickMapControlToe": 0,
      "joystickMapOrigToe00": 0,
      "joystickMapOrigToe01": 0,
      "joystickMapOrigToe02": 0,
      "joystickMapOrigToe03": 0,
      "joystickMapOrigToe04": 0,
      "joystickMapOrigToe05": 0,
      "joystickMapOrigToe06": 0,
      "joystickMapOrigToe07": 0,
      "joystickMapOrigToe08": 0,
      "joystickMapOrigToe09": 0,
      "joystickMapOrigToe10": 0,
      "joystickMapMappedToe00": 0,
      "joystickMapMappedToe01": 0,
      "joystickMapMappedToe02": 0,
      "joystickMapMappedToe03": 0,
      "joystickMapMappedToe04": 0,
      "joystickMapMappedToe05": 0,
      "joystickMapMappedToe06": 0,
      "joystickMapMappedToe07": 0,
      "joystickMapMappedToe08": 0,
      "joystickMapMappedToe09": 0,
      "joystickMapMappedToe10": 0,
      "enableBrakeResistor_u8": 1,
      "brakeResistorResistance_Ohm_u8": 5
    }
  }
  ```
- **`POST /api/config` accepts both formats** (`pedal` is always required — via URL query string or JSON body; if both are present, query string wins):
  - **Flat partial patch via query string** (`POST /api/config?pedal=2`):
    ```json
    { "maxForce": 20.0 }
    ```
  - **Flat partial patch with `pedal` in body** (`POST /api/config`):
    ```json
    { "pedal": 2, "maxForce": 20.0 }
    ```
  - **Full `GET` envelope echoed back** (`POST /api/config`; only the nested `"config"` object is applied):
    ```json
    { "pedal": 2, "config": { "maxForce": 20.0 } }
    ```
- `payloadHeader_` and `payloadFooter_` are excluded.
- On `POST`, unknown fields are ignored, `pedalEndPosition > pedalStartPosition`, `maxForce` (`1..250`), and `preloadForce` (`0..maxForce`) invariants are enforced, `pedal_type` / `PedalTag` are locked to the target pedal, and `HardwareGuard.Protect()` still guards locked hardware fields.
- Updating `WebApiServer` is no longer required when fields are added or removed from `payloadPedalConfig`.

---

## JSON UDP Protocol Specification (`127.0.0.1:8086`, localhost-only)

Send UTF-8 JSON datagrams directly to `127.0.0.1:8086`.

### Payload Examples
- **Single-value mode** (recommended for most games):
  ```json
  { "pedal": 1, "type": "angle", "value": 0.5 }
  ```
- **Sample-array mode** (1–21 samples at 500 Hz):
  ```json
  { "pedal": "brake", "type": "force", "samples": [0.0, 1.5, 3.0, 1.5, 0.0] }
  ```

### Fields

| Field | Accepted Values | Description |
| :--- | :--- | :--- |
| `pedal` | `0` / `1` / `2` or `"clutch"` / `"brake"` / `"throttle"` | Target pedal (case-insensitive) |
| `type` (or `offsetType`) | `1` / `"force"` / `"force_n"`, `2` / `"angle"` / `"angle_deg"`, `3` / `"rel"` / `"relative"` / `"forcerelative"` | Offset unit type |
| `value` | `float` | Single immediate offset value |
| `samples` | `float[1..21]` | Array of consecutive 500 Hz offset samples |

### Behavior, Priority & Safety Limits
- **External override**: While a `(pedal, offsetType)` channel has received a UDP packet within the last **150 ms**, its external values **override** any NCalc/JavaScript script targeting that same channel.
- **Independent high-rate sender**: `EffectPipelineEngine` runs a dedicated 4 ms timer (up to ~250 Hz) while any external channel is active, independent of SimHub's 60 Hz `DataUpdate`. The timer automatically stops when idle.
- **Hard safety clamps** (matching firmware):
  - `Force_N`: `±60.0 N` (LSB `0.01 N`)
  - `Angle_deg`: `±2.0°` (LSB `0.001°`)
  - `ForceRelative`: `±0.8` (LSB `0.0001`)
- **Timeout fade-out**: After **150 ms** without UDP packets on a channel, the plugin clears the external channel and stops sending it so the pedal firmware fades out smoothly (or hands control back to scripts).
- **Firmware/hardware note**: The pedal firmware retains its existing `500 Hz` sample grid, `25 ms` playout delay, and ~`40 Hz` effective vibration bandwidth (due to servo response and 5 ms smoothing).

### Integration Best Practice
- **Only update Config via HTTP when entering a session or switching cars.** The pedal firmware unconditionally sets `moveSlowlyToPosition_b = true` on every received config packet (`ESP32/src/Main.cpp`), which makes the pedal move back to its soft Min position before resuming normal force feedback.
- **During active driving, send only UDP JSON packets** to `127.0.0.1:8086`. EffectPipeline updates never trigger `moveSlowlyToPosition_b`.
