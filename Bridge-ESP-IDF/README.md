# Bridge-ESP-IDF (`esp32s3usbotg`)

Pure ESP-IDF rewrite of the Bridge firmware, scoped strictly to the **`esp32s3usbotg` (`PCB_VERSION == 6`)** environment.

## Included Modules
- **USB HID (`esp_tinyusb`)**: Dual-interface HID device (3-axis Joystick + 63-byte bidirectional Vendor HID), no USB CDC.
- **ESP-NOW / Wi-Fi (`esp_wifi` + `esp_now`)**: Unicast pedal telemetry/config/action/servo-config/effect-pipeline/OTA forwarding, channel scan, and channel switching.
- **NVS Storage (`nvs_flash`)**: Replaces Arduino `EEPROM` for MAC table, Wi-Fi channel, and pairing registry persistence.
- **UART0 (`driver/uart`)**: 3,000,000 baud serial link for MAC/Wi-Fi channel provisioning and `[L]`-prefixed diagnostics.
- **Status LED (`espressif/led_strip`)**: RMT-driven WS2812 RGB LED on `GPIO 38`.
- **Shared Types & Scheduler**: Directly reuses `../Common_Libs/DiyActivePedal_types`, `TaskScheduler`, `MovingAverageFilter`, and `CubicInterpolatorFloat`.

## Excluded (Not Applicable to `esp32s3usbotg`)
- Fanatec wheelbase interface (`PCB_VERSION == 5`)
- External RP2040 UART joystick (`PCB_VERSION == 8`)
- Dongle 3-LED mode (`PCB_VERSION == 7`)
- Analog DAC / MCP4728 / Bluetooth gamepad / Arduino framework dependencies

## Supported Hardware Targets
- **`DevKit`** (`PCB_VERSION == 6`, default): ESP32-S3 DevKit, WS2812 RGB LED on `GPIO 38`, standard Wi-Fi TX power.
- **`pcbaV2.x-as-Bridge`** (`PCB_VERSION == 9`): ESP32-S3FH4R2 (PCBA V2.x), WS2812 RGB LED on `GPIO 12`, Wi-Fi TX power capped at `8.5 dBm` (`CONFIG_BRIDGE_LOWER_WIFI_TX_POWER=y`).

## Build & Flash (ESP-IDF >= 5.1)

### Default (`DevKit`)
```bash
cd bridge-esp-idf
idf.py set-target esp32s3
idf.py build
idf.py -p COMx flash monitor
```

### `pcbaV2.x-as-Bridge` (ESP32-S3FH4R2)
```bash
cd bridge-esp-idf
idf.py -B build_pcba_v2 -DIDF_TARGET=esp32s3 -DSDKCONFIG=build_pcba_v2/sdkconfig -DSDKCONFIG_DEFAULTS="sdkconfig.defaults;sdkconfig.defaults.pcba_v2" build
idf.py -B build_pcba_v2 -p COMx flash monitor
```
