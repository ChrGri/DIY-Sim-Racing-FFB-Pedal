
/* Todo*/
// https://github.com/espressif/arduino-esp32/issues/7779

#include "esp_heap_caps.h"
#include "esp_mac.h"
#include "esp_partition.h"
#include "esp_timer.h" // Include the header for the high-resolution timer
#include <algorithm>
#include <cstring>

#define ESTIMATE_LOADCELL_VARIANCE_B
// #define PRINT_SERVO_STATES

#define DEBUG_INFO_0_CYCLE_TIMER_U8 1U
#define DEBUG_INFO_0_NET_RUNTIME_U8 2U
// together with DEBUG_INFO_0_STATE_EXTENDED_INFO_STRUCT_U8 (e.g. 64 + 4 = 68):
// send the state structs only every EXTENDED_STRUCT_DECIMATION_FACTOR_U8-th
// cycle (1 kHz at 4 kHz loop) to avoid USB CDC buffer overflows / trace gaps
#define DEBUG_INFO_0_EXTENDED_STRUCT_DECIMATED_U8 4U
#define EXTENDED_STRUCT_DECIMATION_FACTOR_U8 4U

// millis()-based oscillation effects (RPM, bite point, wheel slip, custom
// vibrations) are evaluated every Nth pedal cycle (1 kHz at 4 kHz)
#define OSCILLATION_EFFECTS_DECIMATION_U8 4U
#define DEBUG_INFO_0_SERVO_READINGS_U8 8U
#define DEBUG_INFO_0_RESET_ALL_SERVO_ALARMS_U8 16U
#define DEBUG_INFO_0_RESET_SERVO_TO_FACTORY_U8 32U
#define DEBUG_INFO_0_STATE_EXTENDED_INFO_STRUCT_U8 64U
// servo streams its feedback velocity instead of the current (extended state
// field servoVelocityRpm_i16; the current reads 0); overcurrent trip and crash
// relief are off while set
#define DEBUG_INFO_0_SERVO_VELOCITY_READOUT_U8 128U

#define EFFECT_SCALING_FACTOR_FL32 4.0f
#define EFFECT_POSITION_SCALING_FACTOR_FL32 0.1f

#define BAUD_3M_U32 3000000U
#define DEFAULT_BAUD_U32 921600U

#include "Arduino.h"
#include "Main.h"
#ifdef CONFIG_IDF_TARGET_ESP32S3
#include "soc/rtc_cntl_reg.h"
#include "soc/soc.h"

#endif
Stream *ActiveSerial = nullptr;

#include "PedalInfoBuilder.h"
#include "Version_Board.h"

#ifdef Using_analog_output_ESP32_S3
#include <Adafruit_MCP4725.h>
#include <Wire.h>
TwoWire MCP4725_I2C = TwoWire(1);
// MCP4725 MCP(0x60, &MCP4725_I2C);
Adafruit_MCP4725 dac;
int current_use_mcp_index;
bool MCP_status = false;
#endif

#include "FastTrig.h"

// #define ALLOW_SYSTEM_IDENTIFICATION

#include "DiyActivePedal_types.h"

/**********************************************************************************************/
/*                                                                                            */
/*                         variable declarations */
/*                                                                                            */
/**********************************************************************************************/
DapConfigClass global_dap_config_class;
DRAM_ATTR DapCalculationVariables_t dap_calculationVariables_st;
DapEspPairing_t dap_esppairing_st;  // saving
DapEspPairing_t dap_esppairing_lcl; // sending
DapActionOta_t dap_action_ota_st;   // OTA command(do not check version)
volatile uint8_t g_pedalOperationalState_u8 = (uint8_t)PEDAL_STATE_ACTIVE_E;
// Set at boot when the servo was not found: home as soon as it shows up
volatile bool g_homingAfterServoFound_b = false;
#ifdef SERVO_POWER_PIN
uint32_t g_servoPowerOffMs_u32 = 0; // millis() when setup() switched the servo off
#endif

/**********************************************************************************************/
/*                                                                                            */
/*                         struct definitions */
/*                                                                                            */
/**********************************************************************************************/
typedef struct {
  DapStateBasic_t basic_st;
  DapStateExtended_t extended_st;
  bool sendBasicFlag_b;
  bool sendExtendedFlag_b;
} PedalStatePackage_t;

typedef struct {
  uint16_t joystickNormalizedToUInt16;
  bool sendJoystickFlag_b;
} joystickDataPackage_t;

typedef struct {
  float loadcellReadingInKg_fl32;
} loadcellDataPackage_t;

typedef struct {
  DapConfig_t config_st;
} configDataPackage_t;

enum TxMessageType { TX_MSG_PEDAL_STATE, TX_MSG_CONFIG };

struct TxMessage_t {
  TxMessageType type;
  union {
    PedalStatePackage_t pedalState;
    DapConfig_t config;
  } payload;
};

/**********************************************************************************************/
/*                                                                                            */
/*                         function declarations */
/*                                                                                            */
/**********************************************************************************************/
void updatePedalCalcParameters(const DapConfig_t &newConfig);
void pedalUpdateTask(void *pvParameters);
void loadcellReadingTask(void *pvParameters);
void profilerTask(void *pvParameters);
void serialCommunicationTaskRx(void *pvParameters);
void serialCommunicationTaskTx(void *pvParameters);
void serialTxPumpTask(void *pvParameters);
void otaUpdateTask(void *pvParameters);
void espNowCommunicationTaskTx(void *pvParameters);
void miscTask(void *pvParameters);
void configUpdateTask(void *pvParameters);
void servoConfigHandlingTask(void *pvParameters);

#ifdef USB_JOYSTICK
void joystickOutputTask(void *pvParameters);
#endif

#define INCLUDE_vTaskDelete 1
// Optimized division-free Fletcher-16 checksum
inline uint16_t checksumCalculator_u16(uint8_t *data_pu8, uint16_t length_u16) {
  uint32_t sum1 = 0;
  uint32_t sum2 = 0;
  for (uint16_t i = 0; i < length_u16; i++) {
    sum1 += data_pu8[i];
    sum2 += sum1;
  }
  return (uint16_t)(((sum2 % 255U) << 8) | (sum1 % 255U));
}

// Plausibility check for pedal configuration
inline bool isPedalConfigPlausible(const DapConfig_t &config,
                                   Stream *serial = nullptr) {
  const PayloadPedalConfig_t &p = config.payloadPedalConfig_st;

  // Spindle pitch: plausible between 1 mm and 20 mm (standard: 5 mm)
  if (p.spindlePitch_mmPerRev_u8 < 1 || p.spindlePitch_mmPerRev_u8 > 20) {
    if (serial)
      serial->printf("Implausible spindle pitch: %u mm (expected 1-20)\n",
                     p.spindlePitch_mmPerRev_u8);
    return false;
  }

  // Pedal travel: plausible between 10 mm and 200 mm (standard: 100 mm)
  if (p.lengthPedalTravel_i16 < 10 || p.lengthPedalTravel_i16 > 200) {
    if (serial)
      serial->printf("Implausible pedal travel: %d mm (expected 10-200)\n",
                     p.lengthPedalTravel_i16);
    return false;
  }

  // Pedal start & end positions in percent (0 - 100%)
  if (p.pedalStartPosition_u8 >= 100 || p.pedalEndPosition_u8 > 100) {
    if (serial)
      serial->printf("Implausible pedal position bounds: start=%u%% end=%u%%\n",
                     p.pedalStartPosition_u8, p.pedalEndPosition_u8);
    return false;
  }
  if (p.pedalEndPosition_u8 <= p.pedalStartPosition_u8 ||
      (p.pedalEndPosition_u8 - p.pedalStartPosition_u8) < 5) {
    if (serial)
      serial->printf(
          "Implausible pedal travel delta: start=%u%% end=%u%% (delta < 5%%)\n",
          p.pedalStartPosition_u8, p.pedalEndPosition_u8);
    return false;
  }

  bool isFlightRudderConfig =
      dap_calculationVariables_st.rudderStatus_b ||
      dap_calculationVariables_st.helicopterRudderStatus_b ||
      (p.relativeForce01_u8 == 1) || (p.preloadForce_fl32 < 0.0f);

  if (isFlightRudderConfig) {
    // Flight Rudder Mode (Helicopter mode has 0 centering force; trim offset
    // can be signed ±50 kg)
    if (isnan(p.maxForce_fl32) || isinf(p.maxForce_fl32) ||
        p.maxForce_fl32 < 0.0f || p.maxForce_fl32 > 500.0f) {
      if (serial)
        serial->printf(
            "Implausible rudder max force: %.2f kg (expected 0-500)\n",
            p.maxForce_fl32);
      return false;
    }
    if (isnan(p.preloadForce_fl32) || isinf(p.preloadForce_fl32) ||
        p.preloadForce_fl32 < -50.0f || p.preloadForce_fl32 > 50.0f) {
      if (serial)
        serial->printf(
            "Implausible rudder trim force: %.2f kg (expected -50 to +50)\n",
            p.preloadForce_fl32);
      return false;
    }
  } else {
    // Standard Racing Pedals (Brake/Throttle/Clutch)
    if (isnan(p.maxForce_fl32) || isinf(p.maxForce_fl32) ||
        p.maxForce_fl32 < 1.0f || p.maxForce_fl32 > 500.0f) {
      if (serial)
        serial->printf("Implausible max force: %.2f kg (expected 1-500)\n",
                       p.maxForce_fl32);
      return false;
    }
    if (isnan(p.preloadForce_fl32) || isinf(p.preloadForce_fl32) ||
        p.preloadForce_fl32 < 0.0f || p.preloadForce_fl32 >= p.maxForce_fl32) {
      if (serial)
        serial->printf("Implausible preload force: %.2f kg (max=%.2f)\n",
                       p.preloadForce_fl32, p.maxForce_fl32);
      return false;
    }
  }

  // Loadcell rating
  if (p.loadcellRating_u8 < 10) {
    if (serial)
      serial->printf("Implausible loadcell rating: %u (expected >= 10)\n",
                     p.loadcellRating_u8);
    return false;
  }

  // Geometry lengths in mm
  if (p.lengthPedalA_i16 < 50 || p.lengthPedalA_i16 > 500) {
    if (serial)
      serial->printf("Implausible pedal length A: %d mm (expected 50-500)\n",
                     p.lengthPedalA_i16);
    return false;
  }
  if (p.lengthPedalB_i16 < 50 || p.lengthPedalB_i16 > 500) {
    if (serial)
      serial->printf("Implausible pedal length B: %d mm (expected 50-500)\n",
                     p.lengthPedalB_i16);
    return false;
  }
  if (p.lengthPedalCHorizontal_i16 < 50 || p.lengthPedalCHorizontal_i16 > 500) {
    if (serial)
      serial->printf(
          "Implausible pedal length C horiz: %d mm (expected 50-500)\n",
          p.lengthPedalCHorizontal_i16);
    return false;
  }
  if (p.lengthPedalD_i16 < -300 || p.lengthPedalD_i16 > 300) {
    if (serial)
      serial->printf("Implausible pedal length D: %d mm (expected -300-300)\n",
                     p.lengthPedalD_i16);
    return false;
  }

  // Pedal role
  if (p.pedalType_u8 > PEDAL_ID_UNKNOWN) {
    if (serial)
      serial->printf("Implausible pedal type: %u (expected <= %u)\n",
                     p.pedalType_u8, PEDAL_ID_UNKNOWN);
    return false;
  }

  return true;
}

unsigned long saveToEEPRomDuration = 0;

bool splineDebug_b = false;

#include <EEPROM.h>
#define EEPROM_OFFSET_U32 15U

#include "ABSOscillation.h"
#include "EffectPipeline.h"
#include "Rudder.h"
ABSOscillation absOscillation;
RpmOscillation_t g_rpmOscillation_st;
BitePointOscillation_t g_bitePointOscillation_st;
GForceEffect_t g_gForceEffect_st;
WsOscillation_t g_wsOscillation_st;
RoadImpactEffect_t g_roadImpactEffect_st;
CustomVibration_t g_customVibration1_st;
CustomVibration_t g_customVibration2_st;
CustomVibration_t g_customVibration3_st;
CustomVibration_t g_customVibration4_st;
// offset samples from the plugin effect scripts
EffectPipeline_t g_effectPipeline_st;
Rudder_t g_rudder_st;
HelicoptersRudder_t g_helicopterRudder_st;
RudderGForce_t g_rudderGForce_st;
MovingAverageFilter g_averageFilterJoystick_st(40);

/**********************************************************************************************/
/*                                                                                            */
/*                         Predictive Brake Controller */
/*                                                                                            */
/**********************************************************************************************/
#include "PredictiveBrakeController.h"
#include "BrakeResistorPwm.h"
PredictiveBrakeController brakeController;

/**********************************************************************************************/
/*                                                                                            */
/*                         iterpolation  definitions */
/*                                                                                            */
/**********************************************************************************************/

#include "ForceCurve.h"
ForceCurveInterpolated forceCurve;

/**********************************************************************************************/
/*                                                                                            */
/*                         multitasking  definitions */
/*                                                                                            */
/**********************************************************************************************/
#ifndef CONFIG_IDF_TARGET_ESP32S3
#include "rtc_wdt.h"
#endif

/**********************************************************************************************/
/*                                                                                            */
/*                         queue declarations */
/*                                                                                            */
/*                                                                                            */
/**********************************************************************************************/
// ADD THIS: The handle for our new FreeRTOS queue
static QueueHandle_t s_unifiedTxQueue = NULL;
#ifdef ESPNOW_Enable
static QueueHandle_t s_espnowStateQueue = NULL;
#endif
static QueueHandle_t s_joystickDataQueue = NULL;
static QueueHandle_t s_loadcellDataQueue = NULL;
static QueueHandle_t s_configUpdateAvailableQueue = NULL;
static QueueHandle_t s_configUpdateSendToPedalUpdateTaskQueue = NULL;
static QueueHandle_t s_configUpdateSendToLoadcellTaskQueue = NULL;
static QueueHandle_t s_actionCommandQueue = NULL;
static QueueHandle_t s_configUpdateSendToSerialRXTaskQueue = NULL;
static QueueHandle_t s_systemControlQueue = NULL;
QueueHandle_t s_servoConfigRxQueue = NULL;

/**********************************************************************************************/
/*                                                                                            */
/*                         target-specific  definitions */
/*                                                                                            */
/**********************************************************************************************/

/**********************************************************************************************/
/*                                                                                            */
/*                         controller  definitions */
/*                                                                                            */
/**********************************************************************************************/
#include "UsbComManager.h"
UsbComManager usbManager;

#if defined(USE_CDC_INSTEAD_OF_UART)
USBCDC customUsbSerial;
#endif

// One-shot helper to start the serial/USB stack on core 0 (see setup())
static SemaphoreHandle_t s_usbInitDone_sh = NULL;
static uint8_t s_usbInitPedalId_u8 = 0;
static void usbInitTask(void *pvParameters) {
  usbManager.begin(s_usbInitPedalId_u8);
  xSemaphoreGive(s_usbInitDone_sh);
  vTaskDelete(NULL);
}

/**********************************************************************************************/
/*                                                                                            */
/*                         pedal mechanics definitions */
/*                                                                                            */
/**********************************************************************************************/

#include "PedalGeometry.h"
float motorRevolutionsPerSteps_fl32 = 1.0f / 3200.0f;

/**********************************************************************************************/
/*                                                                                            */
/*                         Kalman filter definitions */
/*                                                                                            */
/**********************************************************************************************/

#include "SignalFilter_1st_order.h"
KalmanFilter1stOrder *kalman = NULL;

#include "SignalFilter_2nd_order.h"
KalmanFilter2ndOrder *kalman_2nd_order = NULL;


/**********************************************************************************************/
/*                                                                                            */
/*                         loadcell definitions */
/*                                                                                            */
/**********************************************************************************************/

#ifdef USES_ADS1220
/*  Uses ADS1220 */
#include "LoadCell_ads1220.h"
LoadCellAds1220 *loadcell = NULL;

#else
/*  Uses ADS1256 */
#include "LoadCell.h"
LoadCellAds1256 *loadcell = NULL;
#endif

/**********************************************************************************************/
/*                                                                                            */
/*                         stepper motor definitions */
/*                                                                                            */
/**********************************************************************************************/

#include "StepperWithLimits.h"
StepperWithLimits *stepper = NULL;
// static const int32_t MIN_STEPS = 5;

#include "ChatterReduction.h"
#include "StepperMovementStrategy.h"
#include "StepperMovementStrategy_MPC.h"
#include "StepperMovementStrategy_Rudder.h"

volatile bool moveSlowlyToPosition_b = true;
bool g_assignmentClear_b = false;
bool g_assignmentUpdate_b = false;
uint8_t g_newAssignedRole_u8 = PEDAL_ID_UNKNOWN;
/**********************************************************************************************/
/*                                                                                            */
/*                         OTA */
/*                                                                                            */
/**********************************************************************************************/
// OTA update
#ifdef OTA_update
// #include "ota.h"
#include "OTA_ArduinoOTA.h"

char *g_apHost_pc;
#endif
#ifdef OTA_update_ESP32
#include "ota.h"
// #include "OTA_Pull.h"
TaskHandle_t Task4;
char *g_apHost_pc;
#endif

#if !defined(OTA_update) && !defined(OTA_update_ESP32)
#include "ota.h"
#endif

// ESPNOW (shared MAC/role helpers are always included)
#include "WirelessCommunication_pedal.h"
#include <stdarg.h>

void sendEspNowLogMessage(const char *fmt, ...) {
#ifdef ESPNOW_Enable
  if (!wirelessComm.isStarted())
    return;
  char msgBuf[220];
  va_list args;
  va_start(args, fmt);
  int len = vsnprintf(msgBuf, sizeof(msgBuf), fmt, args);
  va_end(args);
  if (len <= 0)
    return;
  wirelessComm.sendLogToBridgeReliable("Pedal:%d %s", (int)s_localPedalType_u8,
                                       msgBuf);
#else
  (void)fmt;
#endif
}

void sendEspNowAlertLogMessage(const char *fmt, ...) {
#ifdef ESPNOW_Enable
  if (!wirelessComm.isStarted())
    return;
  char msgBuf[200];
  va_list args;
  va_start(args, fmt);
  int len = vsnprintf(msgBuf, sizeof(msgBuf), fmt, args);
  va_end(args);
  if (len <= 0)
    return;
  if (wirelessComm.hasHostMac()) {
    wirelessComm.sendLogToBridgeReliable("Pedal:%d %s",
                                         (int)s_localPedalType_u8, msgBuf);
  } else {
    const uint8_t *om = wirelessComm.getOwnMac();
    wirelessComm.sendLogToBridgeOrBroadcast(
        "Pedal:%d [Unassigned %02X:%02X:%02X] %s", (int)s_localPedalType_u8,
        om[3], om[4], om[5], msgBuf);
  }
#else
  (void)fmt;
#endif
}
#ifdef ESPNOW_Enable
TaskHandle_t Task6;
#endif

#include "PedalLED.h"
PedalLED pedalLED;

#include "Buzzer.h"
SimpleBuzzer Buzzer;
bool buzzerBeepAction_b = false;
#include <cstring>

/**********************************************************************************************/
/*                                                                                            */
/*                         profiler setup */
/*                                                                                            */
/**********************************************************************************************/
#include "FunctionProfiler.h"

/**********************************************************************************************/
/*                                                                                            */
/*                         config reading */
/*                                                                                            */
/**********************************************************************************************/
void IRAM_ATTR_FLAG configHandlingTask(void *pvParameters) {
  DapConfig_t dap_config_st_local;
  configDataPackage_t configPackage_st;

  for (;;) {

    // check if config update is available
    if (xQueueReceive(s_configUpdateAvailableQueue, &configPackage_st,
                      portMAX_DELAY) == pdPASS) {
      // Always enforce the locally stored assignment over what an incoming
      // config packet says. The bridge may send an outdated pedalType (e.g.
      // Clutch=0) which would silently overwrite the EEPROM-loaded Brake/
      // Throttle role. s_localPedalType_u8 is authoritative when valid (<3).
      // Explicit saves (storeToEeprom_u8 == 1) update the role from
      // DapConfig_t and override any previous MAC-table assignment.
      if (configPackage_st.config_st.payloadHeader_st.storeToEeprom_u8 == 1) {
        s_localPedalType_u8 =
            configPackage_st.config_st.payloadPedalConfig_st.pedalType_u8;
      } else if (s_localPedalType_u8 < 3) {
        configPackage_st.config_st.payloadPedalConfig_st.pedalType_u8 =
            s_localPedalType_u8;
      }

      // Enforce plausibility of configuration
      if (!isPedalConfigPlausible(configPackage_st.config_st, ActiveSerial)) {
        ActiveSerial->println("Config handling task: implausible config "
                              "received! Replacing with defaults.");
        uint8_t role =
            configPackage_st.config_st.payloadPedalConfig_st.pedalType_u8;
        configPackage_st.config_st.initializeDefaults();
        if (role <= PEDAL_ID_UNKNOWN) {
          configPackage_st.config_st.payloadPedalConfig_st.pedalType_u8 = role;
        }
      }

      global_dap_config_class.setConfig(configPackage_st.config_st);

      ActiveSerial->println("Config update received: config handling task");

      // send queues to other tasks with bounded timeout to prevent deadlock
      xQueueSend(s_configUpdateSendToPedalUpdateTaskQueue, &configPackage_st,
                 pdMS_TO_TICKS(50));
      xQueueSend(s_configUpdateSendToLoadcellTaskQueue, &configPackage_st,
                 pdMS_TO_TICKS(50));
      xQueueSend(s_configUpdateSendToSerialRXTaskQueue, &configPackage_st,
                 pdMS_TO_TICKS(50));
    }
  }
}

/**********************************************************************************************/
/*                                                                                            */
/*                         loadcell reading */
/*                                                                                            */
/**********************************************************************************************/
void IRAM_ATTR_FLAG loadcellReadingTask(void *pvParameters) {

  static FunctionProfiler profiler_loadcellReading;
  profiler_loadcellReading.setName("loadcellReading");
  profiler_loadcellReading.setNumberOfCalls(3000);

  static float loadcellReading_fl32 = 0.0f;
  static DapConfig_t loadcellTask_dap_config_st;
  configDataPackage_t configPackage_st;

  static float previousLoadcellReadingInKg_fl32 = 0.0f;

  for (;;) {

    if (loadcell != NULL) {

      // if new data package is available, update the local config
      if (xQueueReceive(s_configUpdateSendToLoadcellTaskQueue,
                        &configPackage_st, (TickType_t)0) == pdPASS) {
        loadcellTask_dap_config_st = configPackage_st.config_st;

        // activate profiler depending on pedal config
        if (loadcellTask_dap_config_st.payloadPedalConfig_st.debugFlags0_u8 &
            DEBUG_INFO_0_CYCLE_TIMER_U8) {
          profiler_loadcellReading.activate(true);
        } else {
          profiler_loadcellReading.activate(false);
        }

        ActiveSerial->println("Update config: loadcell task");
      }

      // Read loadcell weight (blocks on DRDY semaphore at 0% CPU until sample
      // is ready)
      loadcellReading_fl32 = loadcell->readLoadcellWeightInKg();

      // Start profiler 0 for active processing time
      profiler_loadcellReading.start(0);

      // Invert the loadcell reading digitally if desired
      if (loadcellTask_dap_config_st.payloadPedalConfig_st
              .invertLoadcellReading_u8 == 1) {
        loadcellReading_fl32 *= -1.0f;
      }

      // detect loadcell outlier
      float loadcellDifferenceToLastCycle_fl32 =
          loadcellReading_fl32 - previousLoadcellReadingInKg_fl32;
      previousLoadcellReadingInKg_fl32 = loadcellReading_fl32;

      if (fabsf(loadcellDifferenceToLastCycle_fl32) < 5.0f) {
        // reject update when loadcell reading likely outlier

        float medianReading_fl32;
#ifdef USE_MEDIAN_FILTER_FOR_LOADCELL_READING
        static const uint8_t filterLength_u8 = 15; // Parameterizable up to 16
        static float filterBuffer_fl32[16] = {0.0f};
        static uint8_t bufferIndex_u8 = 0;

        // Add new reading to circular buffer
        filterBuffer_fl32[bufferIndex_u8] = loadcellReading_fl32;
        bufferIndex_u8 = (bufferIndex_u8 + 1) % filterLength_u8;

        // Copy to temporary array for sorting
        float sortedBuffer_fl32[16];
        for (uint8_t i = 0; i < filterLength_u8; i++) {
          sortedBuffer_fl32[i] = filterBuffer_fl32[i];
        }

        // Simple insertion sort for up to 16 elements
        for (uint8_t i = 1; i < filterLength_u8; i++) {
          float key = sortedBuffer_fl32[i];
          int8_t j = i - 1;
          while (j >= 0 && sortedBuffer_fl32[j] > key) {
            sortedBuffer_fl32[j + 1] = sortedBuffer_fl32[j];
            j--;
          }
          sortedBuffer_fl32[j + 1] = key;
        }

        // Calculate median

        if (filterLength_u8 % 2 == 0) {
          medianReading_fl32 = (sortedBuffer_fl32[filterLength_u8 / 2 - 1] +
                                sortedBuffer_fl32[filterLength_u8 / 2]) /
                               2.0f;
        } else {
          medianReading_fl32 = sortedBuffer_fl32[filterLength_u8 / 2];
        }
#else
        medianReading_fl32 = loadcellReading_fl32;
#endif

        // send joystick data to queue
        if (s_loadcellDataQueue != NULL) {
          // Package the new state data into a single struct
          loadcellDataPackage_t newLoadcellPackage;
          newLoadcellPackage.loadcellReadingInKg_fl32 = medianReading_fl32;

          // Send the package to the queue (length 1). Overwrite instead of
          // send: if the previous sample was not consumed yet, the newest
          // sample wins. Never blocks this high-priority control task.
          xQueueOverwrite(s_loadcellDataQueue, &newLoadcellPackage);
        }
      }

      profiler_loadcellReading.end(0);

      // print profiler results
      // profiler_loadcellReading.report();
    }

    // force a context switch
    taskYIELD();
  }
}

// === Scheduler config ===
#define BASE_TICK_US                                                           \
  REPETITION_INTERVAL_PEDAL_UPDATE_TASK_IN_US_I64 // base tick in microseconds
#define MAX_TASKS 10                              // maximum tasks in scheduler

// Task entry struct
typedef struct {
  TaskHandle_t handle;
  const char *name;
  TaskFunction_t fn;
  uint16_t intervalTicks;
  uint16_t counter;
  uint32_t lastKick; // last time task ran (micros)
  UBaseType_t priority;
  BaseType_t core;
} SchedTask;

// Task table
DRAM_ATTR SchedTask tasks[MAX_TASKS];
uint8_t taskCount = 0;

// Timer handle
hw_timer_t *timer0 = NULL;

// === Scheduler ISR ===
void IRAM_ATTR_FLAG onTimer() {
  BaseType_t xHigherPriorityWoken = pdFALSE;

  for (int i = 0; i < taskCount; i++) {
    tasks[i].counter++;
    if (tasks[i].counter >= tasks[i].intervalTicks) {
      tasks[i].counter = 0;
      if (NULL != tasks[i].handle) {
        vTaskNotifyGiveFromISR(tasks[i].handle, &xHigherPriorityWoken);
      }
    }
  }

  // Yield if a higher-priority task was woken.
  if (xHigherPriorityWoken) {
    portYIELD_FROM_ISR();
  }
}

// === Scheduler API ===
void addScheduledTask(TaskFunction_t fn, const char *name, uint16_t intervalUs,
                      UBaseType_t priority, BaseType_t core,
                      uint32_t stackSize = 2048u) {
  if (taskCount >= MAX_TASKS)
    return; // limit reached

  uint16_t intervalTicks = intervalUs / BASE_TICK_US;
  if (intervalTicks == 0)
    intervalTicks = 1; // minimum 1 tick

  // Create task
  xTaskCreatePinnedToCore(fn, name, stackSize, NULL, priority,
                          &tasks[taskCount].handle, core);

  tasks[taskCount].intervalTicks = intervalTicks;
  tasks[taskCount].counter = 0;
  tasks[taskCount].name = name;
  taskCount++;
}

TaskHandle_t handle_pedalUpdateTask = NULL;
TaskHandle_t handle_joystickOutput = NULL;
TaskHandle_t handle_loadcellReadingTask = NULL;
TaskHandle_t handle_profilerTask = NULL;
TaskHandle_t handle_serialCommunicationRx = NULL;
TaskHandle_t handle_serialCommunicationTx = NULL;
TaskHandle_t handle_miscTask = NULL;
TaskHandle_t handle_otaTask = NULL;
TaskHandle_t handle_espnowTask = NULL;
TaskHandle_t handle_configHandlingTask = NULL;
TaskHandle_t handle_servoConfigHandlingTask = NULL;

#define COUNTER_SIZE_U32 4u
uint16_t tickCount_au16[COUNTER_SIZE_U32] = {0};

static uint16_t s_timerTicks_espNowTask_u16 =
    REPETITION_INTERVAL_ESPNOW_TASK_IN_US_I64 / BASE_TICK_US;

/**********************************************************************************************/
/*                                                                                            */
/*                         setup function */
/*                                                                                            */
/**********************************************************************************************/
// #define SERIAL_PATTERN_DETECTOR
#ifdef SERIAL_PATTERN_DETECTOR

#include "driver/uart.h"

// Structure to hold a complete UART packet
#define UART_RX_BUF_SIZE_U32 sizeof(DapConfig_t)
typedef struct {
  uint8_t data[UART_RX_BUF_SIZE_U32];
  size_t len;
} UartPacket_t;

// Queue to pass packets from the UART event task to the processing task
static QueueHandle_t s_serial_packet_queue;

// Queue to handle UART events
static QueueHandle_t s_uart_queue;

// --- ADD THIS LINE ---
#define TEMP_BUFFER_SIZE_U32 (UART_RX_BUF_SIZE_U32 * 2)

/**
 * @brief Task to handle UART events with persistent buffering.
 *
 * This task accumulates data in a static buffer. After new data arrives,
 * it scans the buffer for one or more complete packets ending in the
 * {EOF_BYTE_0_U8, EOF_BYTE_1_U8} sequence. Valid packets are extracted, queued
 * for processing, and removed from the buffer.
 */
static void uart_event_task(void *pvParameters) {
  uart_event_t event;

  // Persistent buffer to accumulate fragmented data
  static uint8_t temp_buffer[TEMP_BUFFER_SIZE_U32];
  static size_t temp_buffer_len = 0;

  for (;;) {
    // Wait for a UART event
    if (xQueueReceive(s_uart_queue, (void *)&event,
                      (TickType_t)portMAX_DELAY)) {

      ActiveSerial->println("UART event triggered");

      switch (event.type) {
      case UART_PATTERN_DET: {

        ActiveSerial->println("EOF1 detected");

        // // Read all available new data from the hardware buffer
        // uint8_t incoming_data[UART_RX_BUF_SIZE_U32];
        // size_t buffered_size;
        // uart_get_buffered_data_len(UART_NUM_0, &buffered_size);
        // int read_len = uart_read_bytes(UART_NUM_0, incoming_data,
        // buffered_size, pdMS_TO_TICKS(100));

        // if (read_len > 0) {
        //     // --- 1. Append new data, checking for overflow ---
        //     if (temp_buffer_len + read_len > TEMP_BUFFER_SIZE_U32) {
        //         ActiveSerial->println("ERROR: UART temporary buffer overflow.
        //         Discarding all data."); temp_buffer_len = 0; // Reset the
        //         buffer break;
        //     }
        //     memcpy(&temp_buffer[temp_buffer_len], incoming_data, read_len);
        //     temp_buffer_len += read_len;

        //     // --- 2. Scan buffer for complete packets and process them ---
        //     if (temp_buffer[temp_buffer_len-2] == EOF_BYTE_0_U8 &&
        //     temp_buffer[temp_buffer_len-1] == EOF_BYTE_1_U8) {

        //         // --- 3. Extract the packet and send it to the queue ---
        //         UartPacket_t packet_to_send;
        //         packet_to_send.len = temp_buffer_len;
        //         memcpy(packet_to_send.data, temp_buffer, temp_buffer_len);
        //         xQueueSend(s_serial_packet_queue, &packet_to_send,
        //         (TickType_t)0);

        //         // --- 4. Remove the processed packet by shifting the buffer
        //         --- size_t remaining_len = 0;//temp_buffer_len - packet_len;
        //         temp_buffer_len = remaining_len;
        //     }
        //   }
      } break;

      // --- Error handling cases remain the same ---
      case UART_FIFO_OVF:
        ActiveSerial->println("Hardware FIFO overflow");
        uart_flush_input(UART_NUM_0);
        xQueueReset(s_uart_queue);
        temp_buffer_len = 0; // Also clear our temp buffer
        break;

      case UART_BUFFER_FULL:
        ActiveSerial->println("Ring buffer full");
        uart_flush_input(UART_NUM_0);
        xQueueReset(s_uart_queue);
        temp_buffer_len = 0; // Also clear our temp buffer
        break;

      default:
        uart_flush_input(UART_NUM_0);
        break;
      }
    }
  }
  vTaskDelete(NULL);
}

#endif

// The pedal task (which sends the pedal state) is blocked while homing runs in
// it, so the plugin got no servo status for several seconds (its servo LEDs
// went off). This heartbeat keeps sending the last basic state with the
// current servo fields while homing.
static DapStateBasic_t s_lastBasicState_st = {};
static uint8_t s_homingHeartbeatPedalTag_u8 = 0;
#define HOMING_STATUS_HEARTBEAT_INTERVAL_US 100000

static void homingStatusHeartbeatCallback(void *arg) {
  (void)arg;
  if (stepper == nullptr) {
    return;
  }
  DapStateBasic_t st = s_lastBasicState_st;
  st.payloadHeader_st.startOfFrame0_u8 = SOF_BYTE_0_U8;
  st.payloadHeader_st.startOfFrame1_u8 = SOF_BYTE_1_U8;
  st.payloadFooter_st.enfOfFrame0_u8 = EOF_BYTE_0_U8;
  st.payloadFooter_st.enfOfFrame1_u8 = EOF_BYTE_1_U8;
  st.payloadHeader_st.payloadType_u8 = DAP_PAYLOAD_TYPE_STATE_BASIC_U8;
  st.payloadHeader_st.version_u8 = DAP_VERSION_CONFIG_U8;
  st.payloadHeader_st.pedalTag_u8 = s_homingHeartbeatPedalTag_u8;
  st.payloadPedalStateBasic_st.pedalFirmwareVersion_au8[0] = g_versionMajor;
  st.payloadPedalStateBasic_st.pedalFirmwareVersion_au8[1] = g_versionMinor;
  st.payloadPedalStateBasic_st.pedalFirmwareVersion_au8[2] = g_versionPatch;

  // same servo fields as in the pedal task
  st.payloadPedalStateBasic_st.servoStatus_u8 = stepper->servoStatus;
  st.payloadPedalStateBasic_st.servoAlarmCode_u16 = stepper->servoAlarmCode_u16;
  st.payloadPedalStateBasic_st.errorCode_u8 = 0;
  if ((stepper->servoAlarmCode_u16 != 0) &&
      (stepper->servoStatus != SERVO_IDLE_NOT_CONNECTED)) {
    st.payloadPedalStateBasic_st.errorCode_u8 = 13;
  }
  if ((stepper->getLifelineSignal() == false) &&
      (stepper->servoStatus != SERVO_IDLE_NOT_CONNECTED)) {
    st.payloadPedalStateBasic_st.errorCode_u8 = 12;
  }

  TxMessage_t txMsg;
  memset(&txMsg, 0, sizeof(txMsg));
  txMsg.type = TX_MSG_PEDAL_STATE;
  txMsg.payload.pedalState.basic_st = st;
  txMsg.payload.pedalState.sendBasicFlag_b = true;
  txMsg.payload.pedalState.sendExtendedFlag_b = false;
  if (s_unifiedTxQueue != NULL) {
    xQueueSend(s_unifiedTxQueue, &txMsg, (TickType_t)0);
  }
#ifdef ESPNOW_Enable
  if (s_espnowStateQueue != NULL) {
    xQueueOverwrite(s_espnowStateQueue, &txMsg.payload.pedalState);
  }
#endif
}

static void homingTimeoutCallback(void *arg) {
  if (ActiveSerial) {
    ActiveSerial->println("homing timeout");
  }
  sendEspNowLogMessage("Homing timeout, restarting...");
#ifdef ESPNOW_Enable
  wirelessComm.waitTxIdle(20);
#endif
  ESP.restart();
}

void performPedalHomingSequence(DapConfig_t dap_config_st_homing) {
  pedalLED.setPixelColor(0, 0x00, 0xFF, 0xFF); // Cyan / Aqua
  pedalLED.show();

#ifdef USB_JOYSTICK
  if (usbManager.isJoystickReady()) {
    if (dap_calculationVariables_st.rudderStatus_b == false) {
      usbManager.sendJoystickValue(0);
    }
  }
#endif

  // keep reporting the servo status to the plugin while homing blocks the
  // pedal task
  s_homingHeartbeatPedalTag_u8 =
      dap_config_st_homing.payloadPedalConfig_st.pedalType_u8;
  esp_timer_create_args_t heartbeatTimerArgs_st = {};
  heartbeatTimerArgs_st.callback = &homingStatusHeartbeatCallback;
  heartbeatTimerArgs_st.name = "homing_status";
  esp_timer_handle_t heartbeatTimer_st = NULL;
  if (esp_timer_create(&heartbeatTimerArgs_st, &heartbeatTimer_st) == ESP_OK) {
    esp_timer_start_periodic(heartbeatTimer_st,
                             HOMING_STATUS_HEARTBEAT_INTERVAL_US);
  }

  if (stepper != nullptr) {
    stepper->servoWakeAction();
    delay(100);
  }

  esp_timer_create_args_t homingTimerArgs_st = {};
  homingTimerArgs_st.callback = &homingTimeoutCallback;
  homingTimerArgs_st.name = "homing_timeout";
  esp_timer_handle_t homingTimer_st;
  esp_timer_create(&homingTimerArgs_st, &homingTimer_st);
  esp_timer_start_once(homingTimer_st, 20000000); // 20 seconds in microseconds

  // find the min & max endstops
  ActiveSerial->println("Start homing");
  sendEspNowLogMessage("Start homing");
  updatePedalCalcParameters(dap_config_st_homing);
  stepper->findMinMaxSensorless(dap_config_st_homing);

  esp_timer_stop(homingTimer_st);
  esp_timer_delete(homingTimer_st);
  ActiveSerial->print("Min Position is ");
  ActiveSerial->println(stepper->getLimitMin());
  ActiveSerial->print("Max Position is ");
  ActiveSerial->println(stepper->getLimitMax());
  sendEspNowLogMessage("Homing done: min=%d max=%d", stepper->getLimitMin(),
                       stepper->getLimitMax());

  pedalLED.setPixelColor(0, 0x80, 0x00, 0x80); // purple
  pedalLED.show();

  updatePedalCalcParameters(dap_config_st_homing);

  // move slowly to the configured soft min position
  stepper->moveSlowlyToPos(
      stepper->getMinPosition(),
      dap_config_st_homing.payloadPedalConfig_st.spindlePitch_mmPerRev_u8);

#ifdef USB_JOYSTICK
  if (usbManager.isJoystickReady()) {
    if (dap_calculationVariables_st.rudderStatus_b == false) {
      usbManager.sendJoystickValue(0);
    }
  }
#endif

  if (heartbeatTimer_st != NULL) {
    esp_timer_stop(heartbeatTimer_st);
    esp_timer_delete(heartbeatTimer_st);
  }

  pedalLED.setPixelColor(0, 0x00, 0xFF, 0x00); // Green (ready)
  pedalLED.show();
}

void setup() {
// 1. Immediately clamp all control pins to prevent floating state / glitches.
// The servo TX goes to its idle level right away on every board (Main.h,
// ISV57_UART_KEEP_TX_IDLE): LOW on boards with the servo wired directly (no
// back-feed into an unpowered servo), HIGH into the RS232 transceiver on the
// others (a floating transceiver input means an undefined line / break).
#if defined(ISV57_TXPIN) && (ISV57_TXPIN >= 0)
#ifdef ISV57_UART_KEEP_TX_IDLE
  // TX at its idle level as early as possible, e.g. a floating TX is a break
  // behind an inverting RS232 transceiver (see Main.h)
  pinMode(ISV57_TXPIN, OUTPUT);
  digitalWrite(ISV57_TXPIN, ISV57_TX_IDLE_LEVEL);
#else
  pinMode(ISV57_TXPIN, INPUT);
#endif
#endif
#ifdef SERVO_POWER_PIN
  // Boards with a servo power switch (PCBA V2): servo off as early as
  // possible (TX already at its idle level). StepperWithLimits powers it up ONCE per boot
  // from a defined state: >= SERVO_POWER_OFF_TIME_MS off, TX at its idle
  // level, then power on, then SERVO_BOOT_TIME_MS until the first UART
  // traffic. No power cycling on discovery retries.
  pinMode(SERVO_POWER_PIN, OUTPUT);
  digitalWrite(SERVO_POWER_PIN, LOW);
  g_servoPowerOffMs_u32 = millis();
#endif
#if defined(ISV57_RXPIN) && (ISV57_RXPIN >= 0)
  pinMode(ISV57_RXPIN, INPUT);
#endif
#if defined(STEP_PIN_STEPPER_U8) && (STEP_PIN_STEPPER_U8 >= 0)
  pinMode(STEP_PIN_STEPPER_U8, OUTPUT);
  digitalWrite(STEP_PIN_STEPPER_U8, LOW);
#endif
#if defined(DIR_PIN_STEPPER_U8) && (DIR_PIN_STEPPER_U8 >= 0)
  pinMode(DIR_PIN_STEPPER_U8, OUTPUT);
  digitalWrite(DIR_PIN_STEPPER_U8, LOW);
#endif
  brakeResistorPwmInit();
#if defined(ALM_PORT_GPIO) && (ALM_PORT_GPIO >= 0)
  pinMode(ALM_PORT_GPIO, INPUT_PULLUP);
#endif

#ifdef DEBUG_KEEP_USB_SERIAL_JTAG
  // For ESP32-S3, the USB Serial is shared with JTAG. To allow debugging via
  // JTAG while also using Serial for output, we can delay the start of Serial
  // until after the debugger has had time to connect. This is a workaround to
  // ensure that the USB Serial doesn't interfere with JTAG debugging during
  // startup.
  delay(5000); // Gibt dem Debugger 5 Sekunden Zeit, sich in Ruhe zu verbinden!
#endif

// disable WIFI & Bluetooth to improve loadcell reading.
// HINT: The ESP32 S3 zero board doen't have strong 5V signal smoothing hardware
// as the regular S3 devboard.
#ifdef WIFI_DISABLE
  WiFi.mode(WIFI_OFF);
  btStop();
#endif
  DapConfig_t dap_config_st_local = {};
  DapConfig_t dap_config_st_eeprom = {};

  // 1. EEPROM sehr früh laden, um den korrekten Pedal-Namen für das USB-Setup
  // zu ermitteln
  EEPROM.begin(DAP_EEPROM_SIZE_U32);
  global_dap_config_class.loadConfigFromEeprom();
  global_dap_config_class.getConfig(&dap_config_st_eeprom, 500);

  bool earlyConfigValid_b = true;
  if (dap_config_st_eeprom.payloadHeader_st.payloadType_u8 !=
      DAP_PAYLOAD_TYPE_CONFIG_U8)
    earlyConfigValid_b = false;
  if (dap_config_st_eeprom.payloadHeader_st.version_u8 != DAP_VERSION_CONFIG_U8)
    earlyConfigValid_b = false;
  uint16_t earlyCrc = checksumCalculator_u16(
      (uint8_t *)(&(dap_config_st_eeprom.payloadHeader_st)),
      sizeof(dap_config_st_eeprom.payloadHeader_st) +
          sizeof(dap_config_st_eeprom.payloadPedalConfig_st));
  if (earlyCrc != dap_config_st_eeprom.payloadFooter_st.checkSum_u16)
    earlyConfigValid_b = false;

  if (earlyConfigValid_b && !isPedalConfigPlausible(dap_config_st_eeprom)) {
    earlyConfigValid_b = false;
  }

  // Priority order for boot role:
  // 1) Version-independent MAC table (slot match first, then ownNodeType_u8)
  // 2) Valid EEPROM DapConfig_t pedalType_u8
  // 3) PEDAL_ID_UNKNOWN (4) for freshly erased flash
  {
    uint8_t recoveredRole = PEDAL_ID_UNKNOWN;
    uint8_t ownMac[6] = {0};
    esp_read_mac(ownMac, ESP_MAC_WIFI_STA);
    DapMacAddresses_t bootMacs = loadMacAddressesFromEeprom();
    recoveredRole = resolveRoleFromMacTable(bootMacs, ownMac);
    if (recoveredRole == PEDAL_ID_UNKNOWN &&
        bootMacs.payloadMacAddresses_st.ownNodeType_u8 < 3) {
      recoveredRole = bootMacs.payloadMacAddresses_st.ownNodeType_u8;
    }

    if (recoveredRole < 3) {
      dap_config_st_local.payloadPedalConfig_st.pedalType_u8 = recoveredRole;
    } else if (earlyConfigValid_b) {
      dap_config_st_local.payloadPedalConfig_st.pedalType_u8 =
          dap_config_st_eeprom.payloadPedalConfig_st.pedalType_u8;
    } else if (dap_config_st_eeprom.payloadPedalConfig_st.pedalType_u8 <=
               PEDAL_ID_UNKNOWN) {
      dap_config_st_local.payloadPedalConfig_st.pedalType_u8 =
          dap_config_st_eeprom.payloadPedalConfig_st.pedalType_u8;
    } else {
      // Erased flash reads 0xFF - without this the zero-initialized local
      // config keeps role 0, and every freshly erased pedal boots (and
      // persists its safe defaults) as the Clutch.
      dap_config_st_local.payloadPedalConfig_st.pedalType_u8 = PEDAL_ID_UNKNOWN;
    }
  }
  // Keep s_localPedalType_u8 in sync with the resolved boot role.
  s_localPedalType_u8 = dap_config_st_local.payloadPedalConfig_st.pedalType_u8;

#ifdef PEDAL_HARDWARE_ASSIGNMENT
  pinMode(CFG1_U8, INPUT_PULLUP);
  pinMode(CFG2_U8, INPUT_PULLUP);
  delay(50); // give the pin time to settle
  uint8_t CFG1_reading = digitalRead(CFG1_U8);
  uint8_t CFG2_reading = digitalRead(CFG2_U8);
  uint8_t Pedal_assignment =
      CFG1_reading * 2 + CFG2_reading * 1; // 00=clutch 01=brk  02=gas
  if (Pedal_assignment != PEDAL_ID_ASSIGNMENT_ERROR &&
      Pedal_assignment != PEDAL_ID_UNKNOWN) {
    dap_config_st_local.payloadPedalConfig_st.pedalType_u8 = Pedal_assignment;
  }
#endif

  // Manager starten (er übernimmt CDC und Controller-Setup mit der finalen
  // Identität)
  // Start the serial/USB stack from core 0: ESP-IDF allocates the USB (TinyUSB)
  // and UART interrupts on the core that initializes them, and the (unpinned,
  // max priority) usbd task is woken from that interrupt. setup() runs on
  // core 1 (ARDUINO_RUNNING_CORE=1), so streaming traffic used to preempt the
  // pedal and loadcell tasks on core 1 (loadcell samples dropped from
  // ~1900/s to 300-500/s while streaming the extended state).
  s_usbInitPedalId_u8 = dap_config_st_local.payloadPedalConfig_st.pedalType_u8;
  s_usbInitDone_sh = xSemaphoreCreateBinary();
  if ((s_usbInitDone_sh != NULL) &&
      (xTaskCreatePinnedToCore(usbInitTask, "usbInit", 6144, NULL, 2, NULL,
                               0) == pdPASS)) {
    xSemaphoreTake(s_usbInitDone_sh, portMAX_DELAY);
  } else {
    usbManager.begin(s_usbInitPedalId_u8); // fallback: init on this core
  }
  if (s_usbInitDone_sh != NULL) {
    vSemaphoreDelete(s_usbInitDone_sh);
    s_usbInitDone_sh = NULL;
  }

  // System-Pointer auf den Manager umbiegen
  ActiveSerial = &usbManager;

  // delay(5000);

  // One-time boot diagnostic: establishes the true heap baseline before any
  // tasks/WiFi/ESP-NOW are started, and whether PSRAM is present/enabled -
  // ESP.getPsramSize() returns 0 both when there's no PSRAM chip and when
  // it isn't enabled in the build, so this is safe to call unconditionally.
  ActiveSerial->printf("[Boot] Early heap: Free=%u Min=%u LargestFreeBlock=%u "
                       "PsramSize=%u PsramFree=%u\n",
                       esp_get_free_heap_size(),
                       esp_get_minimum_free_heap_size(),
                       heap_caps_get_largest_free_block(MALLOC_CAP_8BIT),
                       ESP.getPsramSize(), ESP.getFreePsram());

  // The queue can hold up to N state packages.
  // Depth = 200: holds 50 ms of 4 kHz production (4000 × 0.05 = 200 items)
  // giving ample margin even if the TX task is briefly delayed by USB activity.
  s_unifiedTxQueue = xQueueCreate(60, sizeof(TxMessage_t));
  if (s_unifiedTxQueue == NULL) {
    ActiveSerial->println("Error creating the unified TX queue!");
  }
  s_joystickDataQueue = xQueueCreate(1, sizeof(joystickDataPackage_t));
  if (s_joystickDataQueue == NULL) {
    ActiveSerial->println("Error creating the joystick data queue!");
  }
#ifdef USB_JOYSTICK
  xTaskCreatePinnedToCore(
      joystickOutputTask,                          /* Task function. */
      "joystickOutputTask",                        /* name of task. */
      4000,                                        /* Stack size of task */
      NULL,                                        /* parameter of the task */
      TASK_PRIORITY_JOYSTICKOUTPUT_TASK_UBASETYPE, /* priority of the task */
      &handle_joystickOutput,                      /* Task handle */
      CORE_ID_JOYSTICK_TASK_U8);                   /* pin task to core */
#endif
  s_loadcellDataQueue = xQueueCreate(1, sizeof(loadcellDataPackage_t));
  if (s_loadcellDataQueue == NULL) {
    ActiveSerial->println("Error creating the loadcell data queue!");
  }
  s_configUpdateAvailableQueue = xQueueCreate(1, sizeof(configDataPackage_t));
  if (s_configUpdateAvailableQueue == NULL) {
    ActiveSerial->println("Error creating the config data queue!");
  }
  s_configUpdateSendToPedalUpdateTaskQueue =
      xQueueCreate(1, sizeof(configDataPackage_t));
  if (s_configUpdateSendToPedalUpdateTaskQueue == NULL) {
    ActiveSerial->println("Error creating the config data queue!");
  }
  s_configUpdateSendToLoadcellTaskQueue =
      xQueueCreate(1, sizeof(configDataPackage_t));
  if (s_configUpdateSendToLoadcellTaskQueue == NULL) {
    ActiveSerial->println("Error creating the config data queue!");
  }
  // configUpdateSendToJoystickTaskQueue= xQueueCreate(1,
  // sizeof(configDataPackage_t)); if (configUpdateSendToJoystickTaskQueue ==
  // NULL) {
  //     ActiveSerial->println("Error creating the config data queue!");
  // }
  s_configUpdateSendToSerialRXTaskQueue =
      xQueueCreate(1, sizeof(configDataPackage_t));
  if (s_configUpdateSendToSerialRXTaskQueue == NULL) {
    ActiveSerial->println("Error creating the config data queue!");
  }
  s_actionCommandQueue = xQueueCreate(10, sizeof(DapActions_t));
  if (s_actionCommandQueue == NULL) {
    ActiveSerial->println("Error creating the action command queue!");
  }
  s_systemControlQueue = xQueueCreate(5, sizeof(uint8_t));
  if (s_systemControlQueue == NULL) {
    ActiveSerial->println("Error creating the system control queue!");
  }
  s_servoConfigRxQueue = xQueueCreate(5, sizeof(DAP_servo_config_st));
  if (s_servoConfigRxQueue == NULL) {
    ActiveSerial->println("Error creating the servo config rx queue!");
  }

  xTaskCreatePinnedToCore(
      configHandlingTask,                           /* Task function. */
      "configHandlingTask",                         /* name of task. */
      3000,                                         /* Stack size of task */
      NULL,                                         /* parameter of the task */
      TASK_PRIORITY_CONFIG_HANDLING_TASK_UBASETYPE, /* priority of the task */
      &handle_configHandlingTask, /* Task handle to keep track of created task
                                   */
      CORE_ID_CONFIG_HANDLING_TASK_U8); /* pin task to core 1 */

  xTaskCreatePinnedToCore(
      servoConfigHandlingTask,                      /* Task function. */
      "servoConfigHandlingTask",                    /* name of task. */
      3000,                                         /* Stack size of task */
      NULL,                                         /* parameter of the task */
      TASK_PRIORITY_CONFIG_HANDLING_TASK_UBASETYPE, /* priority of the task */
      &handle_servoConfigHandlingTask,              /* Task handle */
      CORE_ID_CONFIG_HANDLING_TASK_U8);             /* pin task to core 1 */

// setup brake resistor pin
  brakeResistorPwmInit();

#ifdef EMERGENCY_PIN_U8
  pinMode(EMERGENCY_PIN_U8, INPUT_PULLUP);
#endif

  pedalLED.begin();
  pedalLED.setBrightness(20);
  pedalLED.setPixelColor(0, 0xff, 0xff, 0xff);
  pedalLED.show();

  Buzzer.initialized(BUZZER_PIN_U8, 1);
  Buzzer.single_beep_tone(770, 100);

  parse_version(DAP_FIRMWARE_VERSION, &g_versionMajor, &g_versionMinor,
                &g_versionPatch);
  ActiveSerial->println(" ");
  ActiveSerial->println(" ");
  ActiveSerial->println(" ");
  // delay(3000);
  ActiveSerial->println(
      "This work is licensed under a Creative Commons "
      "Attribution-NonCommercial-ShareAlike 4.0 International License.");
  ActiveSerial->println("Please check github repo for more detail: "
                        "https://github.com/ChrGri/DIY-Sim-Racing-FFB-Pedal");
  // printout the github releasing version
  // #ifdef OTA_update
  ActiveSerial->print("Board: ");
  ActiveSerial->println(CONTROL_BOARD);
  ActiveSerial->print("Firmware Version:");
  ActiveSerial->println(DAP_FIRMWARE_VERSION);
// #endif
#ifdef PRINT_PARTITION_TABLE
  ActiveSerial->printf("========== Partition Table ==========\n");
  ActiveSerial->printf("| %-10s | %-4s | %-7s | %-8s | %-8s | %-5s |\n", "Name",
                       "Type", "SubType", "Offset", "Size", "Encrypted");
  ActiveSerial->printf("-------------------------------------------------------"
                       "-------------------------\n");
  esp_partition_iterator_t it = esp_partition_find(
      ESP_PARTITION_TYPE_ANY, ESP_PARTITION_SUBTYPE_ANY, NULL);
  while (it != NULL) {
    const esp_partition_t *part = esp_partition_get(it);
    ActiveSerial->printf(
        "| %-10s | 0x%02x | 0x%02x    | 0x%08x | 0x%08x | %-5s |\n",
        part->label, part->type, part->subtype, part->address, part->size,
        part->encrypted ? "true" : "false");
    it = esp_partition_next(it);
  }
  esp_partition_iterator_release(it);
  ActiveSerial->printf("=====================================\n");
#endif

#if defined(Hardware_Pairing_button)
  pinMode(PAIRING_GPIO_U8, INPUT_PULLUP);
#endif
#ifdef ESPNOW_Enable
  pinMode(0, INPUT_PULLUP); // ESP32-S3 physical BOOT button (GPIO 0)
#endif

  pedalLED.setPixelColor(0, 0xff, 0xff, 0xff);
  pedalLED.show();

  // Load config from EEPROM, if valid, overwrite initial config
  EEPROM.begin(DAP_EEPROM_SIZE_U32);
  global_dap_config_class.loadConfigFromEeprom();
  global_dap_config_class.getConfig(&dap_config_st_eeprom, 500);

  // check validity of data from EEPROM
  bool structChecker = true;
  uint16_t crc;
  if (dap_config_st_eeprom.payloadHeader_st.payloadType_u8 !=
      DAP_PAYLOAD_TYPE_CONFIG_U8) {
    structChecker = false;
    /*ActiveSerial->print("Payload type expected: ");
    ActiveSerial->print(DAP_PAYLOAD_TYPE_CONFIG_U8);
    ActiveSerial->print(",   Payload type received: ");
    ActiveSerial->println(dap_config_st_local.payloadHeader_st.payloadType_u8);*/
  }
  if (dap_config_st_eeprom.payloadHeader_st.version_u8 !=
      DAP_VERSION_CONFIG_U8) {
    structChecker = false;
    /*ActiveSerial->print("Config version expected: ");
    ActiveSerial->print(DAP_VERSION_CONFIG_U8);
    ActiveSerial->print(",   Config version received: ");
    ActiveSerial->println(dap_config_st_local.payloadHeader_st.version_u8);*/
  }
  // checksum validation
  crc = checksumCalculator_u16(
      (uint8_t *)(&(dap_config_st_eeprom.payloadHeader_st)),
      sizeof(dap_config_st_eeprom.payloadHeader_st) +
          sizeof(dap_config_st_eeprom.payloadPedalConfig_st));
  if (crc != dap_config_st_eeprom.payloadFooter_st.checkSum_u16) {
    structChecker = false;
    /*ActiveSerial->print("CRC expected: ");
    ActiveSerial->print(crc);
    ActiveSerial->print(",   CRC received: ");
    ActiveSerial->println(dap_config_st_local.payloadFooter_st.checkSum_u16);*/
  }

  // Plausibility check (spindle pitch, travel range, forces, geometry)
  if (structChecker &&
      !isPedalConfigPlausible(dap_config_st_eeprom, ActiveSerial)) {
    ActiveSerial->println(
        "EEPROM config failed plausibility check! Resetting to safe defaults.");
    structChecker = false;
  }

  // if checks are successfull, overwrite global configuration struct
  if (structChecker == true) {
    ActiveSerial->println("Updating pedal config from EEPROM");
    dap_config_st_local = dap_config_st_eeprom;
    global_dap_config_class.setConfig(dap_config_st_local);

    configDataPackage_t configPackage_st;
    configPackage_st.config_st = dap_config_st_local;
    // xQueueSend(configUpdateAvailableQueue, &configPackage_st, portMAX_DELAY);

  } else {

    ActiveSerial->println(
        "Couldn't load config from EEPROM due to mismatch or invalid values: ");

    ActiveSerial->print("Payload type expected: ");
    ActiveSerial->print(DAP_PAYLOAD_TYPE_CONFIG_U8);
    ActiveSerial->print(",   Payload type received: ");
    ActiveSerial->println(dap_config_st_eeprom.payloadHeader_st.payloadType_u8);

    ActiveSerial->print("Target version: ");
    ActiveSerial->print(DAP_VERSION_CONFIG_U8);
    ActiveSerial->print(",    Source version: ");
    ActiveSerial->println(dap_config_st_eeprom.payloadHeader_st.version_u8);

    ActiveSerial->print("CRC expected: ");
    ActiveSerial->print(crc);
    ActiveSerial->print(",   CRC received: ");
    ActiveSerial->println(dap_config_st_eeprom.payloadFooter_st.checkSum_u16);

    // Preserve pedal role if it was valid (e.g. 0=clutch, 1=brake, 2=gas,
    // 4=unassigned)
    uint8_t savedPedalType =
        dap_config_st_local.payloadPedalConfig_st.pedalType_u8;
    if (savedPedalType > PEDAL_ID_UNKNOWN &&
        dap_config_st_eeprom.payloadPedalConfig_st.pedalType_u8 <=
            PEDAL_ID_UNKNOWN) {
      savedPedalType = dap_config_st_eeprom.payloadPedalConfig_st.pedalType_u8;
    }

    // if the config check failed or values were unplausible, reinitialize with
    // safe default values
    ActiveSerial->println("Initializing safe default configuration...");
    global_dap_config_class.initializedConfig();
    global_dap_config_class.getConfig(&dap_config_st_local, 500);

    if (savedPedalType <= PEDAL_ID_UNKNOWN) {
      dap_config_st_local.payloadPedalConfig_st.pedalType_u8 = savedPedalType;
    }

    // Store safe defaults to EEPROM to heal corrupted storage
    global_dap_config_class.setConfig(dap_config_st_local);
    global_dap_config_class.storeConfigToEeprom();
    ActiveSerial->println("Safe default config successfully stored to EEPROM.");
  }

  ActiveSerial->println("Config sent successfully");
  // interprete config values
  dap_calculationVariables_st.updateFromConfig(dap_config_st_local);

  // Start Wi-Fi / ESP-NOW early so boot diagnostics (servo, ADC, homing) can
  // reach the Bridge immediately. The periodic 2ms TX task is still started
  // at the end of setup() after hardware & queues are ready, and no ESP-NOW
  // TX is emitted during loadcell bias/variance calibration.
#ifdef ESPNOW_Enable
  dap_calculationVariables_st.rudderStatus_b = false;
  dap_calculationVariables_st.helicopterRudderStatus_b = false;
  dap_calculationVariables_st.rudderBrakeStatus_b = false;
  ActiveSerial->println("Starting ESP-NOW early...");
  ActiveSerial->printf("[Boot] Heap before wirelessComm.begin(): Free=%u "
                       "Min=%u LargestFreeBlock=%u\n",
                       esp_get_free_heap_size(),
                       esp_get_minimum_free_heap_size(),
                       heap_caps_get_largest_free_block(MALLOC_CAP_8BIT));
  wirelessComm.begin(loadMacAddressesFromEeprom());
  ActiveSerial->printf("[Boot] Heap after wirelessComm.begin(): Free=%u Min=%u "
                       "LargestFreeBlock=%u\n",
                       esp_get_free_heap_size(),
                       esp_get_minimum_free_heap_size(),
                       heap_caps_get_largest_free_block(MALLOC_CAP_8BIT));
  // Stage 1 boot info via reliable ESP-NOW log
  wirelessComm.sendLogToBridgeReliable(
      "Pedal:%d DAP version: %d",
      (int)s_localPedalType_u8, DAP_VERSION_CONFIG_U8);
#ifdef LOWER_WIFI_TRANSMISSION_POWER
  wirelessComm.sendLogToBridgeReliable(
      "Pedal:%d WIFI TX Power set to 8.5dBm",
      (int)s_localPedalType_u8);
#endif
  wirelessComm.sendLogToBridgeReliable(
      "Pedal:%d Control Board: %s, Firmware: %s",
      (int)s_localPedalType_u8, CONTROL_BOARD, DAP_FIRMWARE_VERSION);
  {
    const uint8_t *om = wirelessComm.getOwnMac();
    const uint8_t *hm = wirelessComm.getHostMac();
    wirelessComm.sendLogToBridgeReliable(
        "Pedal:%d Own MAC: %02X:%02X:%02X:%02X:%02X:%02X, Bridge MAC: "
        "%02X:%02X:%02X:%02X:%02X:%02X, ch: %d",
        (int)s_localPedalType_u8, om[0], om[1], om[2], om[3], om[4], om[5],
        hm[0], hm[1], hm[2], hm[3], hm[4], hm[5], wirelessComm.getChannel());
  }
  wirelessComm.sendLogToBridgeReliable(
      "Pedal:%d Boot heap after wireless: Free=%u Min=%u Blk=%u",
      (int)s_localPedalType_u8, esp_get_free_heap_size(),
      esp_get_minimum_free_heap_size(),
      heap_caps_get_largest_free_block(MALLOC_CAP_8BIT));
#endif
  // updatePedalCalcParameters(dap_config_st_local);
  // loadcell
  /*
  #ifdef USES_ADS1220
    //Uses ADS1220
    loadcell = new LoadCellAds1220();

  #else
    //Uses ADS1256
    loadcell = new LoadCellAds1256();
  #endif

  loadcell->setLoadcellRating(dap_config_st_local.payloadPedalConfig_st.loadcellRating_u8);
  loadcell->estimateBiasAndVariance();
  */

  pedalLED.setPixelColor(0, 0x5f, 0x5f, 0x00); // yellow
  pedalLED.show();

  bool invMotorDir_b =
      dap_config_st_local.payloadPedalConfig_st.invertMotorDirection_u8 > 0;
  stepper = new StepperWithLimits(
      STEP_PIN_STEPPER_U8, DIR_PIN_STEPPER_U8, invMotorDir_b,
      dap_calculationVariables_st.stepsPerMotorRevolution_u32,
      dap_config_st_local.payloadPedalConfig_st.endstopDetectionThreshold_u8);
  // regen mode of the stored config, before the servo task configures the servo
  stepper->requestInternalBleederOff(
      dap_config_st_local.payloadPedalConfig_st.enableBrakeResistor_u8 ==
      BRAKE_RESISTOR_MODE_HARDWARE_CIRCUIT_U8);

  motorRevolutionsPerSteps_fl32 =
      1.0f / ((float)dap_calculationVariables_st.stepsPerMotorRevolution_u32);

#ifdef USES_ADS1220
  // Uses ADS1220
  loadcell = new LoadCellAds1220();
#else
  // Uses ADS1256
  loadcell = new LoadCellAds1256();
#endif

  loadcell->setLoadcellRating(
      dap_config_st_local.payloadPedalConfig_st.loadcellRating_u8);
  loadcell->estimateBiasAndVariance(); // automatically identify sensor noise
                                       // for KF parameterization

  // setup Kalman filters
  kalman = new KalmanFilter1stOrder(loadcell->getVarianceEstimate());
  kalman_2nd_order = new KalmanFilter2ndOrder(loadcell->getVarianceEstimate());

  // Servo not found (e.g. ESP32 on USB, servo powered later): wait in standby
  // instead of restarting the ESP. The servo task keeps looking for the servo,
  // the pedal task starts homing once it is found.
  if (!stepper->servoFound_b) {
    g_pedalOperationalState_u8 =
        (uint8_t)PEDAL_STATE_STANDBY_WAITING_FOR_WAKEUP_E;
    g_homingAfterServoFound_b =
        (dap_config_st_local.payloadPedalConfig_st.wakeOnPluginOnly_u8 != 1);
    pedalLED.setPixelColor(0, 0x80, 0x20, 0x00); // orange (waiting for servo)
    pedalLED.show();
    ActiveSerial->println("Pedal waiting for the servo...");
    sendEspNowLogMessage("Pedal waiting for the servo...");
  }
  // Check if wakeup only by plugin trigger is requested
  else if (dap_config_st_local.payloadPedalConfig_st.wakeOnPluginOnly_u8 == 1) {
    stepper->servoIdleAction();
    stepper->servoStatus = SERVO_IDLE_NOT_CONNECTED;
    g_pedalOperationalState_u8 =
        (uint8_t)PEDAL_STATE_STANDBY_WAITING_FOR_WAKEUP_E;
    pedalLED.setPixelColor(0, 0x00, 0x20, 0x80); // Soft Blue (standby)
    pedalLED.show();
    ActiveSerial->println("Pedal in STANDBY: Waiting for plugin wakeup trigger "
                          "or pedal press...");
    sendEspNowLogMessage("Pedal in STANDBY: waiting for wakeup or press");
  } else {
    g_pedalOperationalState_u8 = (uint8_t)PEDAL_STATE_ACTIVE_E;
    performPedalHomingSequence(dap_config_st_local);
  }

  // Re-read the latest config in case an ESP-NOW config packet arrived while
  // hardware initialization / homing was running, so we don't overwrite it.
  global_dap_config_class.getConfig(&dap_config_st_local, 500);
  // send to config handling task
  xQueueSend(s_configUpdateAvailableQueue, &dap_config_st_local, portMAX_DELAY);

// setup multi tasking
#ifdef ESPNOW_Enable
  s_espnowStateQueue = xQueueCreate(1, sizeof(PedalStatePackage_t));
#endif

  delay(10);

  // disableCore0WDT();
  // disableCore1WDT();

  ActiveSerial->println("Starting other tasks");

  // Register tasks
  addScheduledTask(pedalUpdateTask, "pedalUpdateTask",
                   REPETITION_INTERVAL_PEDAL_UPDATE_TASK_IN_US_I64,
                   TASK_PRIORITY_PEDAL_UPDATE_TASK_UBASETYPE,
                   CORE_ID_PEDAL_UPDATE_TASK_U8, 8000);
  addScheduledTask(serialCommunicationTaskRx, "serComRx",
                   REPETITION_INTERVAL_SERIALCOMMUNICATION_TASK_IN_US_I64,
                   TASK_PRIORITY_SERIALCOMMUNICATION_TASK_UBASETYPE,
                   CORE_ID_SERIAL_COMMUNICATION_TASK_U8, 6000);

  // === Scheduler timer (hw_timer, ISR dispatch) ===
  // timerBegin(1000000) ? 1 MHz counter, 1 tick = 1 µs.
  // timerAlarm fires every BASE_TICK_US ticks (= BASE_TICK_US µs), auto-reload.
  timer0 = timerBegin(1000000);
  timerAttachInterrupt(timer0, &onTimer);
  timerAlarm(timer0, BASE_TICK_US, true, 0);

  // the serialCommunicationTaskTx does not need a dedicated timer, since it
  // triggered by queue
  xTaskCreatePinnedToCore(
      serialCommunicationTaskTx, /* Task function. */
      "serComTx",                /* name of task. */
      3000,                      /* Stack size of task */
      NULL,                      /* parameter of the task */
      TASK_PRIORITY_SERIALCOMMUNICATION_TX_TASK_UBASETYPE, /* priority of the
                                                              task (e.g., 2,
                                                              slightly higher
                                                              than producer) */
      &handle_serialCommunicationTx,                       /* Task handle */
      CORE_ID_SERIAL_COMMUNICATION_TASK_U8); /* pin task to core */

  // the loadcell task does not need a dedicated timer, since it blocks by DRDY
  // ready ISR
  xTaskCreatePinnedToCore(
      loadcellReadingTask,                           /* Task function. */
      "loadcellReadingTask",                         /* name of task. */
      2500,                                          /* Stack size of task */
      NULL,                                          /* parameter of the task */
      TASK_PRIORITY_LOADCELL_READING_TASK_UBASETYPE, /* priority of the task */
      &handle_loadcellReadingTask, /* Task handle to keep track of created task
                                    */
      CORE_ID_LOADCELLREADING_TASK_U8); /* pin task to core 1 */

  // xTaskCreatePinnedToCore(
  //                   serialCommunicationTaskRx,   /* Task function. */
  //                   "serialCommunicationTaskRx",          /* name of task. */
  //                   5000,                      /* Stack size of task */
  //                   NULL,                      /* parameter of the task */
  //                   2,                         /* priority of the task */
  //                   &handle_serialCommunicationRx, /* Task handle to keep
  //                   track of created task */
  //                   CORE_ID_SERIAL_COMMUNICATION_TASK); /* pin task to core
  //                   */

  xTaskCreatePinnedToCore(
      profilerTask,                          /* Task function. */
      "profilerTask",                        /* name of task. */
      4000,                                  /* Stack size of task */
      NULL,                                  /* parameter of the task */
      TASK_PRIORITY_PROFILER_TASK_UBASETYPE, /* priority of the task */
      &handle_profilerTask,      /* Task handle to keep track of created task */
      CORE_ID_PROFILER_TASK_U8); /* pin task to core 1 */

  // 5000 bytes: miscTask persists role assignments (several DapConfig_t
  // copies on the stack + EEPROM.commit() -> NVS write). With 2000 bytes the
  // NVS write overflowed the stack and reset the pedal before the new role
  // reached flash, so every Sync-triggered assignment silently reverted.
  xTaskCreatePinnedToCore(miscTask, "miscTask", 5000, NULL,
                          TASK_PRIORITY_MISC_TASK_UBASETYPE, &handle_miscTask,
                          CORE_ID_MISC_TASK_U8);

#ifdef SERIAL_PATTERN_DETECTOR

  // --- ADD: Create the serialCommunicationTask as a standalone task ---
  // Create the queue to hold incoming serial packets
  s_serial_packet_queue =
      xQueueCreate(10, sizeof(UartPacket_t)); // Queue can hold 10 packets

  // This prevents the "UART driver already installed" error.
  uart_driver_delete(UART_NUM_0);

  // --- MODIFIED: Install driver over the existing UART0 ---
  // Note: This will reconfigure the port used by the Arduino `Serial` object.
  esp_err_t err = uart_driver_install(UART_NUM_0, UART_RX_BUF_SIZE_U32 * 2, 0,
                                      20, &s_uart_queue, 0);
  if (err != ESP_OK) {
    ActiveSerial->printf("Failed to install UART driver: %d\n", err);
    return;
  }

  // Configure UART parameters
  // SERIAL_8N1
  uart_config_t uart_config = {
      .baud_rate = BAUD_3M_U32,
      .data_bits = UART_DATA_8_BITS,
      .parity = UART_PARITY_DISABLE,
      .stop_bits = UART_STOP_BITS_1,
      .flow_ctrl = UART_HW_FLOWCTRL_DISABLE,
      .source_clk = UART_SCLK_XTAL,
  };

  // Apply the UART configuration
  uart_param_config(UART_NUM_0, &uart_config);

// --- NEW: Enable UART pattern detection ---
#define SERIAL_PATTERN_DETECTION_TIMEOUT_IN_US 100
  uart_enable_pattern_det_baud_intr(UART_NUM_0, EOF_BYTE_1_U8, 1,
                                    SERIAL_PATTERN_DETECTION_TIMEOUT_IN_US, 0,
                                    0);

  // Create the task that will handle UART events
  xTaskCreate(uart_event_task,   // Task function
              "uart_event_task", // Name of the task
              4096,              // Stack size
              NULL,              // Task input parameter
              12,                // Priority of the task
              NULL               // Task handle
  );

#endif

#if defined(OTA_update) || defined(OTA_update_ESP32)
  switch (dap_config_st_local.payloadPedalConfig_st.pedalType_u8) {
  case 0:
    g_apHost_pc = new char[strlen("FFBPedalClutch") + 1];
    strcpy(g_apHost_pc, "FFBPedalClutch");
    // APhost="FFBPedalClutch";
    break;
  case 1:
    g_apHost_pc = new char[strlen("FFBPedalBrake") + 1];
    strcpy(g_apHost_pc, "FFBPedalBrake");
    // APhost="FFBPedalBrake";
    break;
  case 2:
    g_apHost_pc = new char[strlen("FFBPedalGas") + 1];
    strcpy(g_apHost_pc, "FFBPedalGas");
    // APhost="FFBPedalGas";
    break;
  default:
    g_apHost_pc = new char[strlen("FFBPedal") + 1];
    strcpy(g_apHost_pc, "FFBPedal");
    // APhost="FFBPedal";
    break;
  }
  addScheduledTask(
      otaUpdateTask, "OTATask", REPETITION_INTERVAL_OTA_TASK_IN_US_I64,
      TASK_PRIORITY_OTA_TASK_UBASETYPE, CORE_ID_OTA_TASK_U8, 16000);
  delay(200);
#endif

  // print pedal role assignment
  if (dap_config_st_local.payloadPedalConfig_st.pedalType_u8 !=
      PEDAL_ID_UNKNOWN) {
    ActiveSerial->print("Pedal Assignment: ");
    ActiveSerial->println(
        dap_config_st_local.payloadPedalConfig_st.pedalType_u8);
  } else {
#ifdef PEDAL_HARDWARE_ASSIGNMENT
    ActiveSerial->println("Pedal Role Assignment:4, reading from CFG pins....");
#endif
  }

#ifdef PEDAL_HARDWARE_ASSIGNMENT
  pinMode(CFG1_U8, INPUT_PULLUP);
  pinMode(CFG2_U8, INPUT_PULLUP);
  delay(50); // give the pin time to settle
  ActiveSerial->println(
      "Overriding Pedal Role Assignment from Hardware switch......");
  uint8_t CFG1_reading = digitalRead(CFG1_U8);
  uint8_t CFG2_reading = digitalRead(CFG2_U8);
  uint8_t Pedal_assignment =
      CFG1_reading * 2 + CFG2_reading * 1; // 00=clutch 01=brk  02=gas
  if (Pedal_assignment == PEDAL_ID_ASSIGNMENT_ERROR) {
    ActiveSerial->println(
        "Pedal Type:3, assignment error, please finish role assignment.");
  } else {
    if (Pedal_assignment != PEDAL_ID_UNKNOWN) {
      // ActiveSerial->print("Pedal Type");
      // ActiveSerial->println(Pedal_assignment);
      if (Pedal_assignment == PEDAL_ID_CLUTCH)
        ActiveSerial->println("Overriding Pedal as Clutch.");
      if (Pedal_assignment == PEDAL_ID_BRAKE)
        ActiveSerial->println("Overriding Pedal as Brake.");
      if (Pedal_assignment == PEDAL_ID_THROTTLE)
        ActiveSerial->println("Overriding Pedal as Throttle.");
      DapConfig_t tmp;
      global_dap_config_class.getConfig(&tmp, 500);
      tmp.payloadPedalConfig_st.pedalType_u8 = Pedal_assignment;
      dap_config_st_local.payloadPedalConfig_st.pedalType_u8 = Pedal_assignment;
      // global_dap_config_class.setConfig(tmp);

      configDataPackage_t configPackage_st;
      configPackage_st.config_st = tmp;
      xQueueSend(s_configUpdateAvailableQueue, &configPackage_st,
                 portMAX_DELAY);
      delay(1000); // delay for writting config into global
    } else {
      ActiveSerial->println(
          "Asssignment error, defective pin connection, pelase connect USB and "
          "send a config to finish assignment");
    }
  }

#endif

  // start periodic ESP-NOW TX task (wirelessComm.begin() already ran early in setup())
#ifdef ESPNOW_Enable
  if (!wirelessComm.isInitialStatusDone()) {
    wirelessComm.begin(loadMacAddressesFromEeprom());
  }
  ActiveSerial->println("ESPNOW initialized, add task in");
  addScheduledTask(espNowCommunicationTaskTx, "ESPNOW_update_Task",
                   REPETITION_INTERVAL_ESPNOW_TASK_IN_US_I64,
                   TASK_PRIORITY_ESPNOW_TASK_UBASETYPE, CORE_ID_ESPNOW_TASK_U8,
                   10000);
  ActiveSerial->printf("[Boot] Heap after ESPNOW task created: Free=%u Min=%u "
                       "LargestFreeBlock=%u\n",
                       esp_get_free_heap_size(),
                       esp_get_minimum_free_heap_size(),
                       heap_caps_get_largest_free_block(MALLOC_CAP_8BIT));
  ActiveSerial->println("ESPNOW task added");
  // Stage 3 boot info (hardware-dependent values available after init/homing)
  wirelessComm.sendLogToBridgeReliable(
      "Pedal:%d Servo Voltage: %.0f V, Rail pitch set to %d mm.",
      dap_config_st_local.payloadPedalConfig_st.pedalType_u8,
      (float)stepper->getServosVoltage() / 10.0f,
      dap_config_st_local.payloadPedalConfig_st.spindlePitch_mmPerRev_u8);
  wirelessComm.sendLogToBridgeReliable(
      "Pedal:%d Loadcell shifting: %.3f kg, Stdev: %.4f",
      dap_config_st_local.payloadPedalConfig_st.pedalType_u8,
      loadcell->getBiasEstimate(), loadcell->getStandardDeviationEstimate());
  wirelessComm.sendLogToBridgeReliable(
      "Pedal:%d Min pos: %d, Max pos: %d, Current pos: %d",
      dap_config_st_local.payloadPedalConfig_st.pedalType_u8,
      stepper->getLimitMin(), stepper->getLimitMax(),
      stepper->getCurrentPosition());
  wirelessComm.sendLogToBridgeReliable(
      "Pedal:%d Setup end.",
      dap_config_st_local.payloadPedalConfig_st.pedalType_u8);
#endif
  ActiveSerial->println("Setup end");
  if (!stepper->servoFound_b) {
    pedalLED.setPixelColor(0, 0x80, 0x20, 0x00); // orange (waiting for servo)
  } else if (g_pedalOperationalState_u8 ==
      (uint8_t)PEDAL_STATE_STANDBY_WAITING_FOR_WAKEUP_E) {
    pedalLED.setPixelColor(0, 0x00, 0x20, 0x80); // Soft Blue (standby)
  } else {
    pedalLED.setPixelColor(0, 0x00, 0xff, 0x00); // Green (ready)
  }
  pedalLED.show();

  // set brake resistor voltage
  float servoOperationVoltageInVolt_fl32 =
      stepper->getBrakeResistorActivationVoltage();
  brakeController.setVoltageThreshold(servoOperationVoltageInVolt_fl32);

  Buzzer.InitializedSound(
      (int)dap_config_st_local.payloadPedalConfig_st.pedalType_u8);
}

/**********************************************************************************************/
/*                                                                                            */
/*                         Calc update function */
/*                                                                                            */
/**********************************************************************************************/
void updatePedalCalcParameters(const DapConfig_t &newConfig) {
  DapConfig_t dap_config_st_local = newConfig;

  dap_calculationVariables_st.updateFromConfig(dap_config_st_local);
  dap_calculationVariables_st.updateEndstops(stepper->getLimitMin(),
                                             stepper->getLimitMax());
  stepper->updatePedalMinMaxPos(
      dap_config_st_local.payloadPedalConfig_st.pedalStartPosition_u8,
      dap_config_st_local.payloadPedalConfig_st.pedalEndPosition_u8);
  dap_calculationVariables_st.updateStiffness();

  // tune the PID settings
  // tunePidValues(dap_config_st_local);
}

/**********************************************************************************************/
/*                                                                                            */
/*                         Main function */
/*                                                                                            */
/**********************************************************************************************/

void printTaskStats() {
  // Static variables to persist between calls
  static TaskStatus_t *pxPreviousTaskArray = NULL;
  static uint32_t ulPreviousTotalRunTime = 0;
  static UBaseType_t uxPreviousArraySize = 0;

  TaskStatus_t *pxCurrentTaskArray;
  volatile UBaseType_t uxCurrentArraySize;
  uint32_t ulCurrentTotalRunTime;

  // Allocate memory for the current snapshot
  uxCurrentArraySize = uxTaskGetNumberOfTasks();
  pxCurrentTaskArray =
      (TaskStatus_t *)pvPortMalloc(uxCurrentArraySize * sizeof(TaskStatus_t));

  // Get the current system state
  if (pxCurrentTaskArray != NULL) {
    uxCurrentArraySize = uxTaskGetSystemState(
        pxCurrentTaskArray, uxCurrentArraySize, &ulCurrentTotalRunTime);

    // Check if this is the first run
    if (pxPreviousTaskArray != NULL) {
      // Calculate the time difference over the last second
      uint32_t ulTotalRunTimeDelta =
          ulCurrentTotalRunTime - ulPreviousTotalRunTime;

      if (ulTotalRunTimeDelta > 0) {
        // Sort tasks alphabetically by task name
        std::sort(pxCurrentTaskArray, pxCurrentTaskArray + uxCurrentArraySize,
                  [](const TaskStatus_t &a, const TaskStatus_t &b) {
                    return strcmp(a.pcTaskName, b.pcTaskName) < 0;
                  });

        ActiveSerial->println("\n--- Task CPU Usage (Last Second) ---");
        ActiveSerial->printf("%-25s %10s %15s %14s %30s\n", "Task", "Core ID",
                             "Runtime [us]", "CPU %",
                             "Free stack space [byte]");

        for (uint8_t coreIdx = 0; coreIdx < 2; coreIdx++) {

          for (UBaseType_t i = 0; i < uxCurrentArraySize; i++) {

            if (pxCurrentTaskArray[i].xCoreID == coreIdx) {
              // Find the matching task in the previous snapshot
              for (UBaseType_t j = 0; j < uxPreviousArraySize; j++) {
                if (pxCurrentTaskArray[i].xHandle ==
                    pxPreviousTaskArray[j].xHandle) {
                  uint32_t ulRunTimeDelta =
                      pxCurrentTaskArray[i].ulRunTimeCounter -
                      pxPreviousTaskArray[j].ulRunTimeCounter;
                  float cpuPercent = (100.0f * (float)ulRunTimeDelta) /
                                     (float)ulTotalRunTimeDelta;

                  ActiveSerial->printf(
                      "%-25s %10lu %15lu %14.2f %30lu\n",
                      pxCurrentTaskArray[i].pcTaskName,
                      pxCurrentTaskArray[i].xCoreID,
                      (unsigned long)ulRunTimeDelta, cpuPercent,
                      pxCurrentTaskArray[i].usStackHighWaterMark);
                  break;
                }
              }
            }
          }
        }

        ActiveSerial->println("-----------------------\n");
      }
    }

    // Free the previous snapshot and save the current one for the next cycle
    if (pxPreviousTaskArray != NULL) {
      vPortFree(pxPreviousTaskArray);
    }
    pxPreviousTaskArray = pxCurrentTaskArray;
    ulPreviousTotalRunTime = ulCurrentTotalRunTime;
    uxPreviousArraySize = uxCurrentArraySize;
  } else {
    ActiveSerial->println("Failed to allocate memory for task stats.");
  }
}

void profilerTask(void *pvParameters) {
  for (;;) {
    // copy global struct to local for faster and safe executiion
    DapConfig_t dap_config_profilerTask_st;
    global_dap_config_class.getConfig(&dap_config_profilerTask_st, 500);

    // activate profiler depending on pedal config
    if (dap_config_profilerTask_st.payloadPedalConfig_st.debugFlags0_u8 &
        DEBUG_INFO_0_NET_RUNTIME_U8) {
      printTaskStats();
    }

    delay(5000);
    taskYIELD();
  }
}

void loop() {
  // vTaskDelete(NULL);  // Kill the Arduino loop task

  delay(5000);
  taskYIELD();
}

void IRAM_ATTR_FLAG handleIncomingActions(const DapActions_t &action,
                                          bool &systemIdentificationMode) {
  if (action.payloadPedalAction_st.triggerAbs_u8 > 0) {
    absOscillation.trigger();
    dap_calculationVariables_st.trackCondition_u8 =
        (action.payloadPedalAction_st.triggerAbs_u8 > 1)
            ? (action.payloadPedalAction_st.triggerAbs_u8 - 1)
            : 0;
  }
  g_rpmOscillation_st.rpmValue_fl32 = action.payloadPedalAction_st.rpm_u8;
  g_gForceEffect_st.gValue_fl32 = action.payloadPedalAction_st.gValue_u8 - 128;
  if (action.payloadPedalAction_st.wheelSlip_u8)
    g_wsOscillation_st.trigger();
  if (!dap_calculationVariables_st.rudderStatus_b) {
    g_roadImpactEffect_st.roadImpactValue_u8 =
        action.payloadPedalAction_st.impactValue_u8;
  }
  if (action.payloadPedalAction_st.startSystemIdentification_u8) {
    systemIdentificationMode = true;
  }
  if (action.payloadPedalAction_st.triggerCv1_u8)
    g_customVibration1_st.trigger();
  if (action.payloadPedalAction_st.triggerCv2_u8)
    g_customVibration2_st.trigger();
  if (action.payloadPedalAction_st.triggerCv3_u8)
    g_customVibration3_st.trigger();
  if (action.payloadPedalAction_st.triggerCv4_u8)
    g_customVibration4_st.trigger();
  if (action.payloadPedalAction_st.systemAction_u8 ==
      (uint8_t)PedalSystemAction::WAKEUP_PEDAL) {
    if (g_pedalOperationalState_u8 ==
        (uint8_t)PEDAL_STATE_STANDBY_WAITING_FOR_WAKEUP_E) {
      g_pedalOperationalState_u8 = (uint8_t)PEDAL_STATE_HOMING_E;
    }
  }
}

/**********************************************************************************************/
/*                                                                                            */
/*                         pedal update task */
/*                                                                                            */
/**********************************************************************************************/
// #define ESPNow_debugg_rudder_st

#ifdef ESPNow_debugg_rudder_st
unsigned long debugMessageLast = 0;
#endif

void IRAM_ATTR_FLAG pedalUpdateTask(void *pvParameters) {

  static DRAM_ATTR DapStateExtended_t dap_state_extended_st_lcl_pedalUpdateTask;
  static DRAM_ATTR DapStateBasic_t dap_state_basic_st_lcl_pedalUpdateTask;
  static DRAM_ATTR DapConfig_t dap_config_pedalUpdateTask_st;

  static loadcellDataPackage_t loadcellDataReceived_st;
  static configDataPackage_t configPackage_st;

  FunctionProfiler profiler_pedalUpdateTask;
  profiler_pedalUpdateTask.setName("PedalUpdate");

  static DRAM_ATTR float loadcellReading = 0.0f;
  float filteredReading_exp_filter = 0.0f;
  static DRAM_ATTR float filteredReading = 0.0f;

  unsigned long servoActionLast = millis();

  uint32_t controlTask_stackSizeIdx_u32 = 0;
  float previousLoadcellReadingInKg_fl32 = 0.0f;

  float effect_force_fl32;
  float effect_pos_fl32;
  EffectOffsets_t effectOffsets_st;
  EndstopBehavior_t endstopBehavior_st;
  RudderOffsets_t rudderOffsets_st;
  int32_t Position_effect;
  int32_t bpTriggerValue_u8;
  int32_t BP_trigger_min;
  int32_t BP_trigger_max;
  int32_t Position_check;
  int32_t Rudder_real_poisiton;
  float joystickNormalizedToInt32_orig;
  float joystickfrac;
  float joystickNormalizedToInt32_eval;
  uint16_t joystickNormalizedToUInt16 = 0;
  int32_t ABS_trigger_value;

  // Post-curve joystick HID denoise state (see "compute joystick value").
  bool joystickDenoiseInit_b = false;
  float joystickDenoisedPercent_fl32 = 0.0f;

  // Preload gate latch for travel-as-joystick (see "compute joystick value").
  bool travelJoystickGateOpen_b = false;
  uint32_t joystickDenoiseLastMicros_u32 = 0;

  uint8_t sendPedalStructsViaSerialCounter_u8 = 0;
  uint8_t sendJoystickDataCounter_u8 = 0;

  global_dap_config_class.getConfig(&dap_config_pedalUpdateTask_st, 500);

  static const uint8_t joystickSendCounterMax_u8 =
      (REPETITION_INTERVAL_JOYSTICKOUTPUT_TASK_IN_US_I64) /
      (REPETITION_INTERVAL_PEDAL_UPDATE_TASK_IN_US_I64);
  static const uint8_t serialSendCounterMax_u8 =
      (REPETITION_INTERVAL_SERIALCOMMUNICATION_TASK_IN_US_I64) /
      (REPETITION_INTERVAL_PEDAL_UPDATE_TASK_IN_US_I64);

  static float changeVelocity = 0.0f;
  static float normalizedPedalReading_fl32 = 0.0f;
  static float stepperPosFraction_fl32 = 0.0f;
  static bool sendBasicFlag_b = false;
  static bool sendExtendedFlag_b = false;
  static int32_t stepperPosCurrent_i32;
  static uint32_t cycleCount_u32 = 0;

  // Deferred EEPROM save: flash writes stall the other core via the ipc1 task.
  // If stepper PCNT interrupts fire during the cache-disable window, the ipc1
  // stack can overflow (stack canary panic). Therefore the EEPROM commit is
  // deferred until the motor is idle instead of writing immediately.
  static bool eepromSavePending_b = false;
  static uint32_t eepromSaveRequestTimeInMs_u32 = 0;

  bool local_systemIdentificationMode_b = false;
  bool local_OTA_status_b = false;

  AdmittanceDebugState_t admittanceDebugInfo_st;
  AdmittanceStates_t admittanceStates_st = {};

  for (;;) {

    // trigger task
    if (ulTaskNotifyTake(pdTRUE, portMAX_DELAY) > 0) {
      DapActions_t incomingAction;
      if (xQueueReceive(s_actionCommandQueue, &incomingAction, 0) == pdPASS) {
        handleIncomingActions(incomingAction, local_systemIdentificationMode_b);
      }

      uint8_t systemControlEvent;
      if (xQueueReceive(s_systemControlQueue, &systemControlEvent, 0) ==
          pdPASS) {
        if (systemControlEvent == 1) { // 1 = OTA Start / Stop Motor
          local_OTA_status_b = true;
        }
      }
      // if new data package is available, update the local config
      if (xQueueReceive(s_configUpdateSendToPedalUpdateTaskQueue,
                        &configPackage_st, (TickType_t)0) == pdPASS) {
        dap_config_pedalUpdateTask_st = configPackage_st.config_st;
        ActiveSerial->printf(
            "[pedalTask] debugFlags0=%d\n",
            dap_config_pedalUpdateTask_st.payloadPedalConfig_st.debugFlags0_u8);

        // activate profiler depending on pedal config
        if (dap_config_pedalUpdateTask_st.payloadPedalConfig_st.debugFlags0_u8 &
            DEBUG_INFO_0_CYCLE_TIMER_U8) {
          profiler_pedalUpdateTask.activate(true);
        } else {
          profiler_pedalUpdateTask.activate(false);
        }

        ActiveSerial->println("Update config: pedal update task");

        // update the calc params
        ActiveSerial->println("Updating the calc params");
        // ActiveSerial->print("save to eeprom tag:");
        // ActiveSerial->println(dap_config_pedalUpdateTask_st.payloadHeader_st.storeToEeprom_u8);
        saveToEEPRomDuration = millis();

        if (true ==
            dap_config_pedalUpdateTask_st.payloadHeader_st.storeToEeprom_u8) {
          dap_config_pedalUpdateTask_st.payloadHeader_st.storeToEeprom_u8 =
              false; // set to false, thus at restart existing EEPROM config
                     // isn't restored to EEPROM
          uint16_t crc = checksumCalculator_u16(
              (uint8_t *)(&(dap_config_pedalUpdateTask_st.payloadHeader_st)),
              sizeof(dap_config_pedalUpdateTask_st.payloadHeader_st) +
                  sizeof(dap_config_pedalUpdateTask_st.payloadPedalConfig_st));
          dap_config_pedalUpdateTask_st.payloadFooter_st.checkSum_u16 = crc;
          global_dap_config_class.setConfig(dap_config_pedalUpdateTask_st);

          // Do NOT write to flash here: the pedal may still be moving (homing /
          // slow reposition after config update). Schedule the write instead.
          eepromSavePending_b = true;
          eepromSaveRequestTimeInMs_u32 = millis();
          ActiveSerial->println(
              "EEPROM save scheduled (deferred until motor is idle)");

          saveToEEPRomDuration = 0;
        }

        updatePedalCalcParameters(
            dap_config_pedalUpdateTask_st); // update the calc parameters
        moveSlowlyToPosition_b = true;

        // enable/disable step loss recovery and crash
        stepper->configSteplossRecovAndCrashDetection(
            dap_config_pedalUpdateTask_st.payloadPedalConfig_st
                .stepLossFunctionFlags_u8);
        // regen mode: servo internal bleeder off for the hardware circuit, on otherwise
        // and always in rudder mode
        stepper->requestInternalBleederOff(
            !(dap_calculationVariables_st.rudderStatus_b ||
              dap_calculationVariables_st.helicopterRudderStatus_b) &&
            (dap_config_pedalUpdateTask_st.payloadPedalConfig_st.enableBrakeResistor_u8 ==
             BRAKE_RESISTOR_MODE_HARDWARE_CIRCUIT_U8));
        stepper->configSetProfilingFlag((
            dap_config_pedalUpdateTask_st.payloadPedalConfig_st.debugFlags0_u8 &
            DEBUG_INFO_0_CYCLE_TIMER_U8));

        // reset all servo alarms
        if ((dap_config_pedalUpdateTask_st.payloadPedalConfig_st
                 .debugFlags0_u8 &
             DEBUG_INFO_0_RESET_ALL_SERVO_ALARMS_U8)) {
          ActiveSerial->println("Set clear alarm history flag");
          stepper->clearAllServoAlarms();
          delay(1000); // makes sure the routine has finished

          DapConfig_t tmp;
          global_dap_config_class.getConfig(&tmp, 500);
          tmp.payloadPedalConfig_st.debugFlags0_u8 &=
              (~(uint8_t)DEBUG_INFO_0_RESET_ALL_SERVO_ALARMS_U8); // clear the
                                                                  // debug bit
          // global_dap_config_class.setConfig(tmp);

          configDataPackage_t configPackage_st;
          configPackage_st.config_st = tmp;
          xQueueSend(s_configUpdateAvailableQueue, &configPackage_st,
                     portMAX_DELAY);
        }

        // reset all servo alarms
        if ((dap_config_pedalUpdateTask_st.payloadPedalConfig_st
                 .debugFlags0_u8 &
             DEBUG_INFO_0_RESET_SERVO_TO_FACTORY_U8)) {
          DapConfig_t tmp;
          global_dap_config_class.getConfig(&tmp, 500);
          tmp.payloadPedalConfig_st.debugFlags0_u8 &=
              (~(uint8_t)DEBUG_INFO_0_RESET_SERVO_TO_FACTORY_U8); // clear the
                                                                  // debug bit
          tmp.payloadHeader_st.storeToEeprom_u8 = 1;
          // global_dap_config_class.setConfig(tmp);

          configDataPackage_t configPackage_st;
          configPackage_st.config_st = tmp;
          xQueueSend(s_configUpdateAvailableQueue, &configPackage_st,
                     portMAX_DELAY);

          delay(500);

          global_dap_config_class.storeConfigToEeprom();

          ActiveSerial->println("Resetting servo parameters to factory values");
          stepper->resetServoParametersToFactoryValues();
        }

        // ActiveSerial->printf("Abs ampl.: %0.3f\n",
        // (float)dap_calculationVariables_st.absAmplitude_fl32);
        // ActiveSerial->printf("force range.: %0.3f\n",
        // (float)dap_calculationVariables_st.forceRange_fl32);
        // ActiveSerial->printf("pos range: %0.3f\n",
        // (float)dap_calculationVariables_st.stepperPosRange_fl32);

        // bitepoint trigger
        bpTriggerValue_u8 = dap_config_pedalUpdateTask_st.payloadPedalConfig_st
                                .bpTriggerValue_u8;
        BP_trigger_min = (bpTriggerValue_u8 - 4);
        BP_trigger_max = (bpTriggerValue_u8 + 4);
      }

      // Slow return to the start position before the movement strategy runs,
      // after a config update or when rudder mode was left. Otherwise the
      // admittance strategy anchors its model at the current position (inside
      // the travel) and the return stroke drives the pedal back at full model
      // speed. Not in rudder mode: never block the physics loop there (the
      // rudder strategy limits its speed after activation itself).
      {
        static bool s_wasRudderModeActive_b = false;
        const bool rudderModeActive_b =
            dap_calculationVariables_st.rudderStatus_b ||
            dap_calculationVariables_st.helicopterRudderStatus_b;
        const bool leftRudderMode_b =
            s_wasRudderModeActive_b && !rudderModeActive_b;
        s_wasRudderModeActive_b = rudderModeActive_b;

        if (!rudderModeActive_b && (moveSlowlyToPosition_b || leftRudderMode_b) &&
            (stepper->getCurrentPosition() > stepper->getMinPosition())) {
          stepper->moveSlowlyToPos(
              stepper->getMinPosition(),
              dap_config_pedalUpdateTask_st.payloadPedalConfig_st
                  .spindlePitch_mmPerRev_u8);
        }
        if (leftRudderMode_b) {
          // the admittance model still holds its state from before rudder mode
          g_admittanceReanchorRequest_b = true;
        }
      }

      // Deferred EEPROM commit: only write to flash when the stepper is idle,
      // so the ipc1 cache-disable window cannot collide with step/PCNT
      // interrupts.
      if (eepromSavePending_b) {
        bool motorIdle_b = (stepper != NULL) && (!stepper->isRunning());
        bool saveTimeout_b =
            (millis() - eepromSaveRequestTimeInMs_u32) > 10000u;

        if (motorIdle_b || saveTimeout_b) {
          if (!motorIdle_b && (stepper != NULL)) {
            // Failsafe: motor never became idle. Stop pulse generation briefly
            // so the flash write cannot be interrupted; motion resumes with the
            // next moveTo() command in the following cycle.
            stepper->forceStop();
          }
          ActiveSerial->println("Saving into EEPROM");
          global_dap_config_class.storeConfigToEeprom();
          eepromSavePending_b = false;
        }
      }

      // start profiler 0, overall function
      profiler_pedalUpdateTask.start(0);

      uint32_t cycleCallTimeInUs_u32 = micros();
      cycleCount_u32++;

      // Measured cycle time: the admittance model and the step command use
      // the real elapsed time, so late cycles (task jitter) do not turn into
      // start-stop motion. Clamped, so blocking phases (config update, slow
      // repositioning) do not cause large integration steps.
      static uint32_t s_lastCycleCallTimeInUs_u32 = 0;
      const float nominalCycleTime_s_fl32 =
          ((float)REPETITION_INTERVAL_PEDAL_UPDATE_TASK_IN_US_I64) * 1e-6f;
      float cycleTime_s_fl32 = nominalCycleTime_s_fl32;
      if (s_lastCycleCallTimeInUs_u32 != 0) {
        cycleTime_s_fl32 = constrain(
            (float)(cycleCallTimeInUs_u32 - s_lastCycleCallTimeInUs_u32) * 1e-6f,
            0.5f * nominalCycleTime_s_fl32, 3.0f * nominalCycleTime_s_fl32);
      }
      s_lastCycleCallTimeInUs_u32 = cycleCallTimeInUs_u32;

      // get current position
      stepperPosFraction_fl32 = stepper->getCurrentPositionFraction();
      stepperPosCurrent_i32 = stepper->getCurrentPosition();

// system identification mode
#ifdef ALLOW_SYSTEM_IDENTIFICATION
      if (systemIdentificationMode_b == true) {
        measureStepResponse(stepper, &dap_calculationVariables_st,
                            &dap_config_pedalUpdateTask_st, loadcell);
        systemIdentificationMode_b = false;
      }
#endif

// #define RECALIBRATE_POSITION
#ifdef RECALIBRATE_POSITION
      stepper->checkLimitsAndResetIfNecessary();
#endif

      // start profiler 1, effects
      profiler_pedalUpdateTask.start(1);

      // bitepoint helper
      Position_check = (int32_t)(stepperPosFraction_fl32 * 100.0f);

      // compute pedal oscillation, when ABS is active
      dap_calculationVariables_st.setDefaultPos();

      // trigger and compute effects
      // Every cycle: ABS (its release decay advances per call), g-force and
      // road impact (moving averages over a number of calls).
      absOscillation.forceOffset(
          &dap_calculationVariables_st,
          dap_config_pedalUpdateTask_st.payloadPedalConfig_st.absPattern_u8,
          dap_config_pedalUpdateTask_st.payloadPedalConfig_st
              .absForceOrTarvelBit_u8);
      g_gForceEffect_st.forceOffset(
          &dap_calculationVariables_st,
          dap_config_pedalUpdateTask_st.payloadPedalConfig_st.gMulti_u8);
      g_roadImpactEffect_st.forceOffset(
          &dap_calculationVariables_st,
          dap_config_pedalUpdateTask_st.payloadPedalConfig_st.roadMulti_u8);

      // The oscillation effects below derive their time base from millis()
      // differences, so their output changes at most once per millisecond:
      // evaluating them every OSCILLATION_EFFECTS_DECIMATION_U8-th cycle
      // (1 kHz at 4 kHz) gives the same waveform and frees CPU time for the
      // control loop.
      static uint8_t s_oscillationEffectsCounter_u8 = 0;
      if (s_oscillationEffectsCounter_u8 == 0) {
        g_rpmOscillation_st.trigger();
        g_rpmOscillation_st.forceOffset(&dap_calculationVariables_st);
        g_bitePointOscillation_st.forceOffset(&dap_calculationVariables_st);
        g_wsOscillation_st.forceOffset(&dap_calculationVariables_st);
        g_customVibration1_st.forceOffset(
            dap_config_pedalUpdateTask_st.payloadPedalConfig_st.cvFreq1_u8,
            dap_config_pedalUpdateTask_st.payloadPedalConfig_st.cvAmp1_u8,
            dap_calculationVariables_st.stepperPosRange_fl32);
        g_customVibration2_st.forceOffset(
            dap_config_pedalUpdateTask_st.payloadPedalConfig_st.cvFreq2_u8,
            dap_config_pedalUpdateTask_st.payloadPedalConfig_st.cvAmp2_u8,
            dap_calculationVariables_st.stepperPosRange_fl32);
        g_customVibration3_st.forceOffset(
            dap_config_pedalUpdateTask_st.payloadPedalConfig_st.cvFreq3_u8,
            dap_config_pedalUpdateTask_st.payloadPedalConfig_st.cvAmp3_u8,
            dap_calculationVariables_st.stepperPosRange_fl32);
        g_customVibration4_st.forceOffset(
            dap_config_pedalUpdateTask_st.payloadPedalConfig_st.cvFreq4_u8,
            dap_config_pedalUpdateTask_st.payloadPedalConfig_st.cvAmp4_u8,
            dap_calculationVariables_st.stepperPosRange_fl32);
        if (dap_config_pedalUpdateTask_st.payloadPedalConfig_st.bpTrigger_u8 ==
            1) {
          if (Position_check > BP_trigger_min) {
            if (Position_check < BP_trigger_max) {
              g_bitePointOscillation_st.trigger();
            }
          }
        }
      }
      s_oscillationEffectsCounter_u8 =
          (s_oscillationEffectsCounter_u8 + 1) % OSCILLATION_EFFECTS_DECIMATION_U8;

      // In admittance rudder mode, endstops remain at physical bounds.
      // Force coupling and centering are handled natively by
      // MoveByAdmittanceStrategy.
#ifdef ESPNow_debugg_rudder_st
      if (dap_calculationVariables_st.rudderStatus_b ||
          dap_calculationVariables_st.helicopterRudderStatus_b) {
        if (millis() - debugMessageLast > 500) {
          debugMessageLast = millis();
          ActiveSerial->print("Center offset:");
          ActiveSerial->println(g_rudder_st.offsetFilter_i32);
          ActiveSerial->print("pos min:");
          ActiveSerial->println(
              dap_calculationVariables_st.softEndstopMinStepperPos_i32);
          ActiveSerial->print("pos max:");
          ActiveSerial->println(
              dap_calculationVariables_st.softEndstopMaxStepperPos_i32);
          ActiveSerial->print("max Force:");
          ActiveSerial->print("max Force:");
          ActiveSerial->print(dap_calculationVariables_st.forceMax_fl32);
          ActiveSerial->print(" min Force:");
          ActiveSerial->println(dap_calculationVariables_st.forceMin_fl32);
          ActiveSerial->print("Force:");
          ActiveSerial->println(filteredReading);
        }
      }
#endif

      // g_rudder_st.forceOffsetCalculate(&dap_calculationVariables_st);

      // update max force with G force effect
      g_movingAverageFilter_st.dataPointsCount_i32 =
          dap_config_pedalUpdateTask_st.payloadPedalConfig_st.gWindow_u8;
      g_movingAverageFilterRoadImpact_st.dataPointsCount_i32 =
          dap_config_pedalUpdateTask_st.payloadPedalConfig_st.roadWindow_u8;
      dap_calculationVariables_st.resetMaxForce();
      dap_calculationVariables_st.forceMax_fl32 +=
          g_gForceEffect_st.gForce_fl32;
      dap_calculationVariables_st.forceMax_fl32 +=
          g_roadImpactEffect_st.roadImpactForce_fl32;
      dap_calculationVariables_st.dynamicUpdate();
      dap_calculationVariables_st.updateStiffness();

      // end profiler 1, effects
      profiler_pedalUpdateTask.end(1);

      // read loadcell data, when available
      profiler_pedalUpdateTask.start(2);
      bool newLoadcellSample_b = false;
      if (xQueueReceive(s_loadcellDataQueue, &loadcellDataReceived_st,
                        (TickType_t)0) == pdPASS) {
        loadcellReading = loadcellDataReceived_st.loadcellReadingInKg_fl32;
        newLoadcellSample_b = true;
      }

      // 1 Hz debug print of the number of fresh loadcell samples per second
#ifdef PRINT_LOADCELL_READING_FREQUENCY
      static uint32_t s_freshLoadcellSamples_u32 = 0;
      static uint32_t s_lastLoadcellRatePrintMs_u32 = 0;
      if (newLoadcellSample_b) {
        s_freshLoadcellSamples_u32++;
      }
      if (millis() - s_lastLoadcellRatePrintMs_u32 >= 1000u) {
        if (1/*dap_config_pedalUpdateTask_st.payloadPedalConfig_st.debugFlags0_u8 &
            DEBUG_INFO_0_STATE_EXTENDED_INFO_STRUCT_U8*/) {
          ActiveSerial->printf(
              "[LC] %lu fresh samples/s\n",
              (unsigned long)(s_freshLoadcellSamples_u32 * 1000u /
                              (millis() - s_lastLoadcellRatePrintMs_u32)));
        }
        s_freshLoadcellSamples_u32 = 0;
        s_lastLoadcellRatePrintMs_u32 = millis();
      }
#endif
      profiler_pedalUpdateTask.end(2);

      // start profiler 3, loadcell reading conversion
      profiler_pedalUpdateTask.start(3);

      // Convert loadcell reading to pedal force
      float sledPosition =
          sledPositionInMM(stepper, &dap_config_pedalUpdateTask_st,
                           motorRevolutionsPerSteps_fl32);
      float pedalInclineAngleInDeg_fl32 =
          pedalInclineAngleDeg(sledPosition, &dap_config_pedalUpdateTask_st);
      float pedalForce_fl32 = convertToPedalForce(
          loadcellReading, sledPosition, &dap_config_pedalUpdateTask_st);
      float pedalArcPercentage_fl32 = pedalArcPercentage(
          stepper, &dap_config_pedalUpdateTask_st,
          motorRevolutionsPerSteps_fl32, &dap_calculationVariables_st);

      // compute gain for horizontal foot model
      float b = (float)dap_config_pedalUpdateTask_st.payloadPedalConfig_st
                    .lengthPedalB_i16;
      float d = (float)dap_config_pedalUpdateTask_st.payloadPedalConfig_st
                    .lengthPedalD_i16;
      float d_x_hor_d_phi = -(float)(b + d) * isin(pedalInclineAngleInDeg_fl32);
      d_x_hor_d_phi *= DEG_TO_RAD_FL32; // inner derivative

      // start profiler 3, loadcell reading conversion
      profiler_pedalUpdateTask.end(3);

      // start profiler 4, loadcell reading filtering
      profiler_pedalUpdateTask.start(4);

      // Do the loadcell signal filtering
      float alpha_exp_filter =
          1.0f - ((float)dap_config_pedalUpdateTask_st.payloadPedalConfig_st
                      .kfModelNoise_u8) /
                     5000.0f;
      static float lastPedalForce_fl32 = 0.0f;
      uint8_t kfModelOrder_u8 =
          dap_config_pedalUpdateTask_st.payloadPedalConfig_st.kfModelOrder_u8;
      // 4 was the removed IMM filter: old configs fall back to the default filter
      if (kfModelOrder_u8 > 3) {
        kfModelOrder_u8 = 0;
      }
      // const velocity model denoising filter
      switch (kfModelOrder_u8) {
      case 0: // const. velocity Kalman filter
        filteredReading =
            kalman->filteredValue(pedalForce_fl32, 0.0f,
                                  dap_config_pedalUpdateTask_st
                                      .payloadPedalConfig_st.kfModelNoise_u8);
        changeVelocity = kalman->changeVelocity();
        break;
      case 1: // const. accel. Kalman filter
        filteredReading = kalman_2nd_order->filteredValue(
            pedalForce_fl32, 0.0f,
            dap_config_pedalUpdateTask_st.payloadPedalConfig_st
                .kfModelNoise_u8);
        changeVelocity = kalman_2nd_order->changeVelocity();
        break;
      case 2: // exponential filter
        filteredReading_exp_filter =
            filteredReading_exp_filter * alpha_exp_filter +
            pedalForce_fl32 * (1.0f - alpha_exp_filter);
        filteredReading = filteredReading_exp_filter;
        changeVelocity =
            (filteredReading - lastPedalForce_fl32) /
            ((float)REPETITION_INTERVAL_PEDAL_UPDATE_TASK_IN_US_I64 * 1e-6f);
        lastPedalForce_fl32 = filteredReading;
        break;
      default: // No filter
        filteredReading = pedalForce_fl32;
        changeVelocity =
            (filteredReading - lastPedalForce_fl32) /
            ((float)REPETITION_INTERVAL_PEDAL_UPDATE_TASK_IN_US_I64 * 1e-6f);
        lastPedalForce_fl32 = filteredReading;
      }
      // write filter reading into calculation_st
      dap_calculationVariables_st.currentForceReading_fl32 = filteredReading;

      // end profiler 4, loadcell reading filtering
      profiler_pedalUpdateTask.end(4);

      // Joystick HID denoise (kfJoystick_u8/kfModelNoiseJoystick_u8) is now
      // applied once, post-curve, to the final 0-100% eval value below -- see
      // "compute joystick value". That covers force-as-joystick,
      // travel-as-joystick and rudder yaw/toe-brake uniformly, unlike the old
      // pre-curve Kalman filter which only ever touched the force-as-joystick
      // path.

      // if filtered reading > min force, mark the servo was in aciton
      if (filteredReading > dap_config_pedalUpdateTask_st.payloadPedalConfig_st
                                .preloadForce_fl32) {
        servoActionLast = millis();
      }

      // Check if pedal needs to wake up from standby / homing request.
      // Wait for ESP-NOW/Wi-Fi init to finish first: it runs concurrently on
      // another core during boot and its driver init + task stack alone eat
      // most of the free heap, so starting homing (esp_timer_create +
      // stepper motion-planner state) at the same moment can push free heap
      // low enough that esp_now_send() starts failing with
      // ESP_ERR_ESPNOW_NO_MEM. Re-checked every tick, so this just delays
      // homing start by however long Wi-Fi/ESP-NOW init takes (a few
      // hundred ms), not indefinitely.
#ifdef ESPNOW_Enable
      bool wirelessReadyForHoming_b = wirelessComm.isInitialStatusDone();
#else
      bool wirelessReadyForHoming_b = true;
#endif
      // servo showed up after boot -> start the homing that was skipped
      if (g_homingAfterServoFound_b && stepper->servoFound_b) {
        g_homingAfterServoFound_b = false;
        if (g_pedalOperationalState_u8 ==
            (uint8_t)PEDAL_STATE_STANDBY_WAITING_FOR_WAKEUP_E) {
          g_pedalOperationalState_u8 = (uint8_t)PEDAL_STATE_HOMING_E;
        }
      }
      // homing needs the servo; a wakeup request without servo waits for it
      if (g_pedalOperationalState_u8 == (uint8_t)PEDAL_STATE_HOMING_E &&
          wirelessReadyForHoming_b && stepper->servoFound_b) {
        Buzzer.single_beep_tone(770, 100);
        delay(300);
        Buzzer.single_beep_tone(770, 100);
        delay(100);
        ActiveSerial->println("Waking up pedal -> running homing sequence");
        performPedalHomingSequence(dap_config_pedalUpdateTask_st);
        stepper->servoStatus = SERVO_CONNECTED;
        g_pedalOperationalState_u8 = (uint8_t)PEDAL_STATE_ACTIVE_E;
        servoActionLast = millis();
      }

      // wakeup process on physical force
      float forceWakeupThreshold_fl32 =
          max(STEPPER_WAKEUP_FORCE,
              dap_config_pedalUpdateTask_st.payloadPedalConfig_st
                      .preloadForce_fl32 +
                  STEPPER_WAKEUP_FORCE);

      if ((filteredReading > forceWakeupThreshold_fl32) &&
          (stepper->servoStatus == SERVO_IDLE_NOT_CONNECTED)) {
        ActiveSerial->println(
            "Physical pedal press detected -> waking up servo");
        delay(500);
        g_pedalOperationalState_u8 = (uint8_t)PEDAL_STATE_HOMING_E;
      }

      // pedal not in action, disable pedal power
      uint32_t pedalIdleTimout =
          dap_config_pedalUpdateTask_st.payloadPedalConfig_st
              .servoIdleTimeout_u8 *
          60 * 1000; // timeout in ms
      if ((stepper->servoStatus == SERVO_CONNECTED) &&
          ((millis() - servoActionLast) > pedalIdleTimout) &&
          (dap_config_pedalUpdateTask_st.payloadPedalConfig_st
               .servoIdleTimeout_u8 != 0)) {
        stepper->servoIdleAction();
        stepper->servoStatus = SERVO_IDLE_NOT_CONNECTED;
        Buzzer.single_beep_tone(770, 100);
        delay(300);
        pedalLED.setPixelColor(0, 0xff, 0x00, 0x00); // show red
        pedalLED.show();
        Buzzer.single_beep_tone(770, 100);
        ActiveSerial->println("Servo idle timeout reached. To wake up pedal, "
                              "please apply pressure.");
      }
      // emergency button

#ifdef EMERGENCY_PIN_U8
      if ((stepper->servoStatus == SERVO_CONNECTED) &&
          (stepper->servoStatus != SERVO_FORCE_STOP) &&
          (digitalRead(EMERGENCY_PIN_U8) == LOW)) {
        stepper->servoIdleAction();
        stepper->servoStatus = SERVO_FORCE_STOP;
        Buzzer.single_beep_tone(770, 100);
        delay(300);
        pedalLED.setPixelColor(0, 0xff, 0x00, 0x00); // show red
        pedalLED.show();
        Buzzer.single_beep_tone(770, 100);
        ActiveSerial->println("Servo force Stoped.");
      }
#endif

      // Sustained servo overcurrent protection. The actual axis shutdown
      // already happened inside StepperWithLimits::performSafetyChecks() (on
      // the servo communication task, so it can't be delayed by anything
      // going on here); this just surfaces it to the user once.
      if (stepper->consumeOvercurrentTripFlag()) {
        Buzzer.single_beep_tone(770, 100);
        delay(300);
        pedalLED.setPixelColor(0, 0xff, 0x00, 0x00); // show red
        pedalLED.show();
        Buzzer.single_beep_tone(770, 100);
        ActiveSerial->println(
            "Servo overcurrent protection triggered - motor disabled to "
            "prevent overheating. Restart the pedal to clear.");
      }

      // float
      // FilterReadingJoystick=g_averageFilterJoystick_st.process(filteredReading);

      // start profiler 4, movement strategy
      profiler_pedalUpdateTask.start(5);

      int32_t Position_Next = 0;
      float Position_Next_fl32 = 0.0f;

      // Adding effects
      effect_pos_fl32 = 0.0f;
      effect_force_fl32 = 0.0f;
      bool effectsCalculated_b = false;
      // only add force when not at min position
      if (dap_config_pedalUpdateTask_st.payloadPedalConfig_st
              .minForceForEffects_u8 != 0) {
        if (filteredReading >=
            (float)dap_config_pedalUpdateTask_st.payloadPedalConfig_st
                .minForceForEffects_u8) {
          effectsCalculated_b = true;
        }
      } else {
        // accumulate force offsets
        effectsCalculated_b = true;
        // effect_pos_fl32 += g_rpmOscillation_st.RPM_position_offset;
      }
      if (effectsCalculated_b) {
        effect_force_fl32 += absOscillation.absOscillationForceOffset_fl32;
        // accumulate position offsets
        effect_pos_fl32 += absOscillation.absOscillationPositionOffset_fl32;
        effect_pos_fl32 += g_wsOscillation_st.wheelSlipOffset_fl32;
        effect_pos_fl32 += g_bitePointOscillation_st.bitePointOffset_fl32;
        effect_pos_fl32 += g_customVibration1_st.customVibrationOffset_fl32;
        effect_pos_fl32 += g_customVibration2_st.customVibrationOffset_fl32;
        effect_pos_fl32 += g_customVibration3_st.customVibrationOffset_fl32;
        effect_pos_fl32 += g_customVibration4_st.customVibrationOffset_fl32;
        effect_pos_fl32 += g_rpmOscillation_st.rpmPositionOffset_i32;

        // offsets computed by the plugin effect scripts
        float stepsPerMm_fl32 = 0.0f;
        if (dap_config_pedalUpdateTask_st.payloadPedalConfig_st
                .spindlePitch_mmPerRev_u8 > 0) {
          stepsPerMm_fl32 =
              (float)dap_calculationVariables_st.stepsPerMotorRevolution_u32 /
              (float)dap_config_pedalUpdateTask_st.payloadPedalConfig_st
                  .spindlePitch_mmPerRev_u8;
        }
        // local sled travel per degree pedal angle (central difference, +-0.5 mm)
        float sledMmPerDeg_fl32 = 0.0f;
        if (g_effectPipeline_st.hasAngleChannel()) {
          float degPerMm_fl32 = fabsf(
              pedalInclineAngleDeg(sledPosition + 0.5f,
                                   &dap_config_pedalUpdateTask_st) -
              pedalInclineAngleDeg(sledPosition - 0.5f,
                                   &dap_config_pedalUpdateTask_st));
          if (degPerMm_fl32 > 0.01f) sledMmPerDeg_fl32 = 1.0f / degPerMm_fl32;
        }
        g_effectPipeline_st.addOffsets(filteredReading, stepsPerMm_fl32,
                                       sledMmPerDeg_fl32, effect_force_fl32,
                                       effect_pos_fl32);
      }
      // effect_pos_fl32 *= EFFECT_POSITION_SCALING_FACTOR_FL32;
      // write the effect offsets into a struct for debug output and potential
      // use in other functions like the effect offset PID
      effectOffsets_st.forceOffset_kg_fl32 = effect_force_fl32;
      effectOffsets_st.forceOffset_Steps_fl32 = effect_pos_fl32;

      // chatter reduction gain, reduce the gain when chatter happened
      /*
      if (chatterReduction.checkForChatter(stepperPosCurrent_i32,
      esp_timer_get_time(), false))
      {
        effect_pos_fl32 *= chatterReduction.DynamicEffectGain();
      }
      */

      // Debug velocity readout (flag 128), only while the pedal is active: homing
      // needs the current reading and switches it back itself
      stepper->requestServoVelocityReadout(
          ((dap_config_pedalUpdateTask_st.payloadPedalConfig_st.debugFlags0_u8 &
            DEBUG_INFO_0_SERVO_VELOCITY_READOUT_U8) != 0) &&
          (g_pedalOperationalState_u8 == (uint8_t)PEDAL_STATE_ACTIVE_E));

      // --- Predictive Brake Resistor Activator ---
      // Cache servo state once per cycle; reused in extended debug struct
      // to avoid duplicate ISR-spinlock-contending calls later.
      const int32_t cached_servosPosError_i32 = stepper->getServosPosError();
      const int32_t cached_currentSpeedInHz_i32 =
          stepper->getCurrentSpeedInHz();
      const int16_t cached_servosVoltage_i16 = stepper->getServosVoltage();
      const int16_t cached_servosCurrent_i16 = stepper->getServosCurrent();
      // 0 unless the debug velocity readout (flag 128) is active
      const int16_t cached_servosVelocityRpm_i16 =
          (int16_t)stepper->getServosVelocityRpm();
      const uint32_t cached_servoCycleCounter_u32 =
          stepper->getServoCycleCounter();
      const int32_t cached_servosInternalPosCorrected_i32 =
          stepper->getServosInternalPositionCorrected();
      uint32_t current_time_us = micros();

      float brakeResistorDuty_01 = 0.0f;
      // duty requested by the admittance strategy in the previous cycle: the regen
      // power above the servo's own share (see CalcRegenVelocityLimit)
      static float s_brakeResistorDutyRequest_01 = 0.0f;
      const bool isRudderModeActive_b =
          dap_calculationVariables_st.rudderStatus_b ||
          dap_calculationVariables_st.helicopterRudderStatus_b;
      // only mode 1 switches the brake resistor from software; mode 2 (hardware circuit)
      // keeps the pin LOW, mode 0 relies on the servo's internal bleeder. Rudder mode
      // relies on the internal bleeder only, whatever the configured mode: the rudder
      // strategy keeps the regen power within the servo's own budget.
      const bool brakeResistorEnabled_b =
          !isRudderModeActive_b &&
          (dap_config_pedalUpdateTask_st.payloadPedalConfig_st.enableBrakeResistor_u8 ==
           BRAKE_RESISTOR_MODE_SERVO_BLEEDER_AND_EXTERNAL_U8);
      // internal bleeder off only for the hardware circuit outside rudder mode (the servo
      // task applies a change within ~1 s; the rudder status can change at runtime)
      stepper->requestInternalBleederOff(
          !isRudderModeActive_b &&
          (dap_config_pedalUpdateTask_st.payloadPedalConfig_st.enableBrakeResistor_u8 ==
           BRAKE_RESISTOR_MODE_HARDWARE_CIRCUIT_U8));
      // fitted resistance for the thermal model (Ohm, 0 = BRAKE_RESISTOR_OHMS)
      brakeController.setResistanceOhm(
          (dap_config_pedalUpdateTask_st.payloadPedalConfig_st
               .brakeResistorResistance_Ohm_u8 > 0)
              ? (float)dap_config_pedalUpdateTask_st.payloadPedalConfig_st
                        .brakeResistorResistance_Ohm_u8
              : BRAKE_RESISTOR_OHMS);

      // Servo data freshness: the bus voltage is the value of the last valid servo
      // packet and stays at that value when the communication breaks off (cable, servo
      // powered off). The servo cycle counter only advances on CRC-valid packets
      // (~100 Hz); without a new packet for SERVO_DATA_TIMEOUT_US the resistor stays off
      // and the controller is not updated, so a stale voltage cannot trigger the backstop.
      const uint32_t SERVO_DATA_TIMEOUT_US = 50000;
      static uint32_t s_lastServoCycleCounter_u32 = 0;
      static uint32_t s_lastServoCycleChangeUs_u32 = 0;
      static bool s_servoDataStale_b = true; // until the first valid packet
      if (cached_servoCycleCounter_u32 != s_lastServoCycleCounter_u32) {
        s_lastServoCycleCounter_u32 = cached_servoCycleCounter_u32;
        s_lastServoCycleChangeUs_u32 = current_time_us;
        s_servoDataStale_b = false;
      } else if ((uint32_t)(current_time_us - s_lastServoCycleChangeUs_u32) >=
                 SERVO_DATA_TIMEOUT_US) {
        // unsigned difference: correct across the micros() wraparound. Sticky until the
        // next packet, so a frozen counter cannot look fresh again when the difference
        // wraps after 71.6 min.
        s_servoDataStale_b = true;
      }
      const bool servoDataFresh_b = !s_servoDataStale_b;

      if (!servoDataFresh_b || isRudderModeActive_b) {
        // rudder: internal bleeder only
        brakeResistorDuty_01 = 0.0f;
      } else {
        // admittance: PWM feedforward from the regen governor, reactive backstop
        // and thermal model in the controller
        brakeResistorDuty_01 = brakeController.updateDuty(
            brakeResistorEnabled_b ? s_brakeResistorDutyRequest_01 : 0.0f,
            ((float)cached_servosVoltage_i16) * 0.1f, current_time_us,
            cached_currentSpeedInHz_i32, cached_servoCycleCounter_u32);
      }

      // Config-driven brake resistor mode. Mode 0: the regen governor keeps the power
      // within what the servo absorbs itself. Mode 2: the hardware circuit clamps the
      // bus on its own, the software pin stays LOW. Rudder mode: always LOW.
      if (!brakeResistorEnabled_b) {
        brakeResistorDuty_01 = 0.0f;
      }
      brakeResistorPwmWrite(brakeResistorDuty_01);
      // consumed; only a strategy run in this cycle requests it again (not in rudder
      // mode, homing, ...)
      s_brakeResistorDutyRequest_01 = 0.0f;

      // regen budget the admittance strategy may route into the resistor
      const float brakeResistorAvailable_01 =
          (brakeResistorEnabled_b && servoDataFresh_b) ? brakeController.availableFraction() : 0.0f;

      // compute next position with PID strategy
      // MPC control strataegy for rudder
      int32_t positionWithoutEffect = 0;
      if (dap_calculationVariables_st.rudderStatus_b ||
          dap_calculationVariables_st.helicopterRudderStatus_b) {
        //
        endstopBehavior_st.stiffnessAtMaxTravel_Npermm_fl32 =
            dap_config_pedalUpdateTask_st.payloadPedalConfig_st
                .endstopStiffness_kg_mm_u8 *
            9.81f;
        endstopBehavior_st.travelRange_mm_fl32 =
            dap_config_pedalUpdateTask_st.payloadPedalConfig_st
                .endstopTravelRange_mm_u8;
        endstopBehavior_st.stiffnessAtMaxTravel_Npermm_fl32 = constrain(
            endstopBehavior_st.stiffnessAtMaxTravel_Npermm_fl32, 0.0f,
            500.0f); // constrain the stiffness to a max value for safety
        endstopBehavior_st.travelRange_mm_fl32 = constrain(
            endstopBehavior_st.travelRange_mm_fl32, 0.0f,
            10.0f); // constrain the stiffness to a max value for safety

        // rudder variables
        rudderOffsets_st.isRudderMode = true;
        float trim_01 = dap_config_pedalUpdateTask_st.payloadPedalConfig_st
                            .preloadForce_fl32 /
                        100.0f;
        float deadzone_01 = ((float)dap_config_pedalUpdateTask_st
                                 .payloadPedalConfig_st.dampingProgression_u8) /
                            1000.0f;
        float centerForce_kg = ((float)dap_config_pedalUpdateTask_st
                                    .payloadPedalConfig_st.relativeForce00_u8) *
                               0.1f;

        rudderOffsets_st.centerPosition_01 = 0.50f;
        rudderOffsets_st.trimOffset_01 = constrain(trim_01, -0.45f, 0.45f);
        rudderOffsets_st.deadzone_01 = constrain(deadzone_01, 0.0f, 0.10f);
        rudderOffsets_st.centerForce_kg = centerForce_kg;

        uint8_t rf2 = dap_config_pedalUpdateTask_st.payloadPedalConfig_st
                          .relativeForce02_u8;
        uint8_t rf4 = dap_config_pedalUpdateTask_st.payloadPedalConfig_st
                          .relativeForce04_u8;
        uint8_t centeringProfile = 0; // default linear
        if (rf2 == 1 || (rf2 > 2 && rf4 <= 72 && rf4 > 0)) {
          centeringProfile = 1; // Progressive
        } else if (rf2 == 2 || (rf2 > 2 && rf4 >= 86)) {
          centeringProfile = 2; // S-Curve
        }
        rudderOffsets_st.centeringProfile_u8 = centeringProfile;

        uint8_t cfgMode = dap_config_pedalUpdateTask_st.payloadPedalConfig_st
                              .relativeForce01_u8;
        if (cfgMode == 1 ||
            dap_calculationVariables_st.helicopterRudderStatus_b) {
          rudderOffsets_st.rudderMode_u8 = RUDDER_MODE_HELICOPTER;
          dap_calculationVariables_st.rudderBrakeStatus_b = false;
        } else if (cfgMode == 3) {
          // Mode 3: Dedicated Toe Brake (Permanently independent differential
          // wheel brakes)
          rudderOffsets_st.rudderMode_u8 = RUDDER_MODE_TOE_BRAKE;
          dap_calculationVariables_st.rudderBrakeStatus_b = true;
        } else if (cfgMode == 2) {
          // Mode 2: Airplane with Toe Brake (Switchable between Yaw and Toe
          // Brake via keybind/action with 250ms blend)
          rudderOffsets_st.rudderMode_u8 = RUDDER_MODE_PLANE;
        } else {
          // Mode 0: Standard Airplane Rudder
          rudderOffsets_st.rudderMode_u8 = RUDDER_MODE_PLANE;
          dap_calculationVariables_st.rudderBrakeStatus_b = false;
        }

        // Flight Rudder control algorithm
        Position_Next_fl32 = MoveByRudderStrategy(
            filteredReading, stepper, &dap_calculationVariables_st,
            &dap_config_pedalUpdateTask_st, effectOffsets_st,
            endstopBehavior_st, rudderOffsets_st, &admittanceDebugInfo_st,
            &admittanceStates_st, cycleTime_s_fl32);

        positionWithoutEffect = Position_Next_fl32;
        if (effectsCalculated_b) {
          Position_Next_fl32 -= effect_pos_fl32;
        }
      } else {

        endstopBehavior_st.stiffnessAtMaxTravel_Npermm_fl32 =
            dap_config_pedalUpdateTask_st.payloadPedalConfig_st
                .endstopStiffness_kg_mm_u8 *
            9.81f;
        endstopBehavior_st.travelRange_mm_fl32 =
            dap_config_pedalUpdateTask_st.payloadPedalConfig_st
                .endstopTravelRange_mm_u8;

        endstopBehavior_st.stiffnessAtMaxTravel_Npermm_fl32 = constrain(
            endstopBehavior_st.stiffnessAtMaxTravel_Npermm_fl32, 0.0f,
            500.0f); // constrain the stiffness to a max value for safety
        endstopBehavior_st.travelRange_mm_fl32 = constrain(
            endstopBehavior_st.travelRange_mm_fl32, 0.0f,
            10.0f); // constrain the stiffness to a max value for safety

        // Racing Pedal control algorithm (Throttle / Brake / Clutch)
        // debug telemetry (incl. the Landi detector) only when the extended
        // state is streamed; admittanceStates_st is always needed
        bool extendedTelemetry_b =
            (dap_config_pedalUpdateTask_st.payloadPedalConfig_st.debugFlags0_u8 &
             DEBUG_INFO_0_STATE_EXTENDED_INFO_STRUCT_U8) != 0;
        Position_Next_fl32 = MoveByAdmittanceStrategy(
            filteredReading, stepper, &forceCurve, &dap_calculationVariables_st,
            &dap_config_pedalUpdateTask_st, effectOffsets_st, endstopBehavior_st,
            extendedTelemetry_b ? &admittanceDebugInfo_st : nullptr,
            &admittanceStates_st, cycleTime_s_fl32,
            brakeResistorAvailable_01,
            stepper->getBrakeResistorActivationVoltage(),
            &s_brakeResistorDutyRequest_01);
        positionWithoutEffect = (int32_t)Position_Next_fl32;
      }

      // end profiler 4, movement strategy
      profiler_pedalUpdateTask.end(5);

      // start profiler 6, ...
      profiler_pedalUpdateTask.start(6);

      // clip target position to hard endstops (strict, no expansion)
      Position_Next_fl32 =
          constrain(Position_Next_fl32, stepper->getHardEndstopMinPosition(),
                    stepper->getHardEndstopMaxPosition());
      Position_Next = (int32_t)Position_Next_fl32;

      // rudder helper
      Rudder_real_poisiton =
          100.0f *
          ((float)(positionWithoutEffect -
                   dap_calculationVariables_st.stepperPosMinDefault_i32) /
           dap_calculationVariables_st.stepperPosRangeDefault_fl32);

      dap_calculationVariables_st.currentPedalPosition_u32 =
          positionWithoutEffect;
      dap_calculationVariables_st.currentPedalPositionRatio_fl32 =
          ((float)(dap_calculationVariables_st.currentPedalPosition_u32 -
                   dap_calculationVariables_st.stepperPosMinDefault_i32)) /
          ((float)dap_calculationVariables_st.stepperPosRangeDefault_fl32);
      // Admittance model natively handles centering and transitions at 4000 Hz

      // if pedal in min position, recalibrate position --> automatic step loss
      // compensation
      // stepper->configSteplossRecovAndCrashDetection(dap_config_pedalUpdateTask_st.payloadPedalConfig_st.stepLossFunctionFlags_u8);
      if ((stepper->getLifelineSignal() == true) &&
          (stepper->servoStatus == SERVO_CONNECTED)) {
        // if (stepper->isAtMinPos())
        {
#if defined(OTA_update_ESP32) || defined(OTA_update)
          if (local_OTA_status_b == false) {
            stepper->correctPos();
          }
#else
          stepper->correctPos();
#endif
        }
      }

      // stop movement, when OTA is in progres
      bool doMovement_b = true;
#if defined(OTA_update_ESP32) || defined(OTA_update)
      if (local_OTA_status_b == true) {
        doMovement_b = false;
      }
#endif

      // Move to new position
      if (doMovement_b) {
        static float Position_Last_fl32 = (float)stepper->getMinPosition();
        if (!moveSlowlyToPosition_b) {
          // Jitter-tolerant step command:
          // - speed = model velocity (feed-forward) + position correction
          // - target = new setpoint + a lead of STEP_COMMAND_LEAD_S of travel,
          //   so a late next cycle does not stop the pulses at the setpoint
          //   (start-stop "grain"). On time, the next cycle retargets before
          //   the lead is reached. No lead at standstill (exact positioning).
          //   3 cycles (750 us): a logic analyzer + log session showed single
          //   cycles of up to 713 us; with a 2-cycle lead these stopped the
          //   pulses for 0.1-0.3 ms at 5-18 kHz.
          const float STEP_COMMAND_LEAD_S = 3.0f * nominalCycleTime_s_fl32;
          // time within which a standstill correction is completed (unchanged
          // 2 cycles, independent of the motion lead)
          const float STANDSTILL_REACH_S = 2.0f * nominalCycleTime_s_fl32;
          const float STANDSTILL_SPEED_HZ = 10.0f;

          float previousSetpoint_fl32 = Position_Last_fl32;
          float distanceToMove = Position_Next_fl32 - Position_Last_fl32;
          Position_Last_fl32 = Position_Next_fl32;

          // model velocity over the model step just computed (steps/s, signed)
          float feedForwardSpeedHz_fl32 = distanceToMove / cycleTime_s_fl32;
          bool isStandstill_b =
              fabsf(feedForwardSpeedHz_fl32) < STANDSTILL_SPEED_HZ;

          // Position correction: the servo should now be at the previous
          // setpoint. Standstill uses a high gain; in motion a milder gain, so
          // lag is bled off during the stroke instead of dumped when the model
          // slows (that dump is the felt jerk).
          float currentPos_fl32 = (float)stepper->getCurrentPosition();
          float positionError_fl32 = previousSetpoint_fl32 - currentPos_fl32;
          float targetPosFraction_fl32 =
              stepper->getCurrentPositionFractionFromExternalPos(
                  Position_Next_fl32 - stepper->getMinPosition());
          bool isRudderModeActive =
              dap_calculationVariables_st.rudderStatus_b ||
              dap_calculationVariables_st.helicopterRudderStatus_b;
          bool nearEndstop = (targetPosFraction_fl32 <= 0.02f ||
                              targetPosFraction_fl32 >= 0.98f);
          float correctionSpeedHz_fl32 = 0.0f;
          const float correctionDeadband_fl32 = isStandstill_b ? 1.0f : 4.0f;
          if ((fabsf(positionError_fl32) > correctionDeadband_fl32) &&
              (!isRudderModeActive || !nearEndstop)) {
            float errorOutsideDeadband_fl32 =
                positionError_fl32 -
                copysignf(correctionDeadband_fl32, positionError_fl32);
            if (isStandstill_b) {
              correctionSpeedHz_fl32 = 400.0f * errorOutsideDeadband_fl32;
            } else {
              correctionSpeedHz_fl32 = constrain(
                  80.0f * errorOutsideDeadband_fl32, -12000.0f, 12000.0f);
            }
          }

          // target with lead, clipped to the hard endstops. At slow speed
          // (< 1 step per cycle) the time-based lead is below one step, so
          // keep at least MIN_LEAD_STEPS: the stepper ignores targets within
          // 1 step, which made slow motion start-stop (logic analyzer: gaps
          // after 10 % of the pulses at 2-3.3 kHz).
          const float MIN_LEAD_STEPS = 2.0f;
          float leadSteps_fl32 = 0.0f;
          if (!isStandstill_b) {
            leadSteps_fl32 = feedForwardSpeedHz_fl32 * STEP_COMMAND_LEAD_S;
            if (fabsf(leadSteps_fl32) < MIN_LEAD_STEPS) {
              leadSteps_fl32 = copysignf(MIN_LEAD_STEPS, feedForwardSpeedHz_fl32);
            }
          }
          // The lead must not carry the target past the end of the travel range:
          // when the model runs into full travel it stops within ~1 ms, and the
          // pulses already sent ahead overshot by 2-3 steps and then reversed
          // (a small knock at every full press). A setpoint that is itself
          // beyond the range (effects) is still followed. The soft endstop is
          // part of the range: without a lead inside it the pulses stopped at
          // every setpoint (start-stop while pressing into the endstop).
          float endOfRange_fl32 =
              (float)dap_calculationVariables_st.softEndstopMaxStepperPos_i32;
          if (!isRudderModeActive) { // the rudder strategy does not provide it
            endOfRange_fl32 = max(endOfRange_fl32,
                                  admittanceStates_st.softEndstopMaxTargetPos_fl32);
          }
          float leadUpperLimit_fl32 = max(Position_Next_fl32, endOfRange_fl32);
          float leadLowerLimit_fl32 =
              min(Position_Next_fl32,
                  (float)dap_calculationVariables_st.softEndstopMinStepperPos_i32);
          float target_fl32 = constrain(Position_Next_fl32 + leadSteps_fl32,
                                        leadLowerLimit_fl32, leadUpperLimit_fl32);
          target_fl32 = constrain(target_fl32,
                                  (float)stepper->getHardEndstopMinPosition(),
                                  (float)stepper->getHardEndstopMaxPosition());
          float distanceToTarget_fl32 = fabsf(target_fl32 - currentPos_fl32);

          if (distanceToTarget_fl32 > 1.0f) {
            float requiredSpeed =
                fabsf(feedForwardSpeedHz_fl32 + correctionSpeedHz_fl32);
            // at standstill never crawl: reach the target within
            // (1 cycle + STANDSTILL_REACH_S) at least. Not while moving: there
            // the target lies ahead on purpose and the speed must follow the model.
            if (isStandstill_b) {
              requiredSpeed = max(requiredSpeed,
                                  distanceToTarget_fl32 /
                                      (nominalCycleTime_s_fl32 + STANDSTILL_REACH_S));
            }
            if (requiredSpeed > (float)MAXIMUM_STEPPER_SPEED_U32) {
              requiredSpeed = (float)MAXIMUM_STEPPER_SPEED_U32;
            }
            stepper->moveToWithSpeed((int32_t)lroundf(target_fl32),
                                     (uint32_t)requiredSpeed);
          } else if (isStandstill_b && stepper->isRunning()) {
            // model stopped and at the setpoint while still running toward
            // an earlier lead target: stop here instead of overshooting.
            // Not while moving: that stopped slow motion every few cycles.
            stepper->forceStop();
          }
        } else {
          moveSlowlyToPosition_b = false;
          bool isRudderModeActive =
              dap_calculationVariables_st.rudderStatus_b ||
              dap_calculationVariables_st.helicopterRudderStatus_b;
          if (isRudderModeActive) {
            // Non-blocking reposition in rudder mode: never block the 4kHz
            // physics loop or stall telemetry!
            stepper->moveToWithSpeed((int32_t)Position_Next_fl32,
                                     (uint32_t)(MAXIMUM_STEPPER_SPEED_U32 / 4));
          } else {
            stepper->moveSlowlyToPos(
                (int32_t)Position_Next_fl32,
                dap_config_pedalUpdateTask_st.payloadPedalConfig_st
                    .spindlePitch_mmPerRev_u8);
          }
          Position_Last_fl32 = Position_Next_fl32;
        }
      }

      // compute controller output
      dap_calculationVariables_st.stepperPosSetback();
      dap_calculationVariables_st.resetMaxForce();
      dap_calculationVariables_st.dynamicUpdate();
      dap_calculationVariables_st.updateStiffness();

      // compute joystick value
      if (g_pedalOperationalState_u8 != (uint8_t)PEDAL_STATE_ACTIVE_E) {
        joystickNormalizedToUInt16 = 0;
        // Force a fresh (non-smoothed) start next time the pedal re-activates,
        // instead of slowly ramping in from whatever was smoothed last.
        joystickDenoiseInit_b = false;
        travelJoystickGateOpen_b = false;
      } else {
        // Load whichever joystick curve (yaw/regular vs toe-brake) the
        // upcoming EvalJoystickCubicSpline() calls below need. No-ops unless
        // rudderBrakeStatus_b just changed since the last tick.
        dap_calculationVariables_st.refreshActiveJoystickCurve(
            dap_calculationVariables_st.rudderBrakeStatus_b);

        if (dap_calculationVariables_st.rudderStatus_b &&
            dap_calculationVariables_st.rudderBrakeStatus_b) {
          if (1 == dap_config_pedalUpdateTask_st.payloadPedalConfig_st
                       .travelAsJoystickOutput_u8) {
            joystickNormalizedToInt32_orig = NormalizeControllerOutputValue(
                (stepperPosCurrent_i32 -
                 dap_calculationVariables_st.stepperPosRange_fl32 / 2),
                dap_calculationVariables_st.softEndstopMinStepperPos_i32,
                dap_calculationVariables_st.softEndstopMinStepperPos_i32 +
                    dap_calculationVariables_st.stepperPosRange_fl32 / 2.0f);
          } else {
            joystickNormalizedToInt32_orig = NormalizeControllerOutputValue(
                filteredReading,
                dap_calculationVariables_st.forceMin_fl32,
                dap_calculationVariables_st.forceMax_fl32);
          }
        } else {
          if (1 == dap_config_pedalUpdateTask_st.payloadPedalConfig_st
                       .travelAsJoystickOutput_u8) {
            // Preload gate: travel alone can't tell idle servo
            // hunting/vibration from real pedal input, so the travel output
            // stays a clean 0 until the force has reached forceMin once.
            // Latched, i.e. it only closes again once the pedal is back in
            // the 0.5% start deadzone of NormalizeControllerOutputValue():
            // just above preload the expected force rises by only
            // range/100 per % travel (0.03kg for a 3kg range), well below
            // the loadcell noise (~0.1kg), so a force-based close made the
            // output chatter between 0 and the travel value on release.
            float travelJoystick_01 =
                constrain(pedalArcPercentage_fl32, 0.0f, 1.0f);
            if (filteredReading >= dap_calculationVariables_st.forceMin_fl32) {
              travelJoystickGateOpen_b = true;
            } else if (travelJoystick_01 <= 0.005f) {
              travelJoystickGateOpen_b = false;
            }
            if (!travelJoystickGateOpen_b) {
              travelJoystick_01 = 0.0f;
            }
            joystickNormalizedToInt32_orig = NormalizeControllerOutputValue(
                travelJoystick_01, 0.0f, 1.0f);
          } else {
            joystickNormalizedToInt32_orig = NormalizeControllerOutputValue(
                filteredReading,
                dap_calculationVariables_st.forceMin_fl32,
                dap_calculationVariables_st.forceMax_fl32);
          }
        }
        if ((dap_calculationVariables_st.rudderStatus_b ||
             dap_calculationVariables_st.helicopterRudderStatus_b) &&
            !dap_calculationVariables_st.rudderBrakeStatus_b) {
          // Symmetrical Yaw Mapping around 50% (neutral position anchored at
          // 50%)
          float yawFrac = constrain(pedalArcPercentage_fl32, 0.0f, 1.0f);
          if (yawFrac >= 0.5f) {
            joystickNormalizedToInt32_eval = forceCurve.EvalJoystickCubicSpline(
                &dap_config_pedalUpdateTask_st, &dap_calculationVariables_st,
                yawFrac);
          } else {
            // Mirror left deflection around 50% center
            float mirroredFrac = 1.0f - yawFrac;
            float evalRight = forceCurve.EvalJoystickCubicSpline(
                &dap_config_pedalUpdateTask_st, &dap_calculationVariables_st,
                mirroredFrac);
            joystickNormalizedToInt32_eval = 50.0f - (evalRight - 50.0f);
          }
        } else {
          joystickfrac = (float)joystickNormalizedToInt32_orig /
                         (float)s_JOYSTICK_MAX_VALUE_U16;
          joystickNormalizedToInt32_eval = forceCurve.EvalJoystickCubicSpline(
              &dap_config_pedalUpdateTask_st, &dap_calculationVariables_st,
              joystickfrac);
          // Limit after the curve: max game output is the highest value the game
          // ever sees, whatever the shape of the curve.
          joystickNormalizedToInt32_eval =
              fminf(joystickNormalizedToInt32_eval,
                    (float)dap_config_pedalUpdateTask_st.payloadPedalConfig_st
                        .maxGameOutput_u8);
        }

        // Clamp before anything else touches this value: the cubic-spline
        // eval can overshoot slightly outside [0,100], and casting an
        // out-of-range float straight to uint16_t further down would wrap
        // (e.g. a hair below 0% wrapping to ~65535, i.e. ~100%).
        joystickNormalizedToInt32_eval =
            constrain(joystickNormalizedToInt32_eval, 0.0f, 100.0f);

        // Joystick HID denoise: exponential smoothing on the final 0-100%
        // value, using the actual measured cycle time so filter strength
        // doesn't drift with scheduling jitter. Applied here (post-curve,
        // after the branches above converge) it uniformly covers
        // force-as-joystick, travel-as-joystick and rudder yaw/toe-brake --
        // unlike the old pre-curve Kalman filter, which only ever touched
        // the force-as-joystick path and left travel/rudder unfiltered.
        if (dap_config_pedalUpdateTask_st.payloadPedalConfig_st.kfJoystick_u8 ==
            1) {
          uint32_t nowMicros_u32 = micros();
          uint32_t elapsedMicros_u32 =
              nowMicros_u32 - joystickDenoiseLastMicros_u32;
          joystickDenoiseLastMicros_u32 = nowMicros_u32;
          // Guard against a stale/huge first-sample delta and against a
          // zero delta (both would otherwise skew the exponent below).
          elapsedMicros_u32 = constrain(elapsedMicros_u32, 1u, 50000u);

          // kfModelNoiseJoystick_u8 (1-255, UI slider "KF for Joystick
          // Denoise") keeps its existing "higher = less lag" direction from
          // the old Kalman filter, mapped log-scale onto a tau (time
          // constant) between ~2 ms (barely any smoothing) and ~125 ms
          // (heavy smoothing) so the full slider range stays useful. Capped
          // at 125ms (rather than 500ms) because the lower half of the
          // slider range above that is unusable lag in practice.
          const float tauMin_ms_fl32 = 2.0f;
          const float tauMax_ms_fl32 = 125.0f;
          float sliderFrac_fl32 =
              (float)(dap_config_pedalUpdateTask_st.payloadPedalConfig_st
                          .kfModelNoiseJoystick_u8 -
                      1) /
              254.0f;
          sliderFrac_fl32 = constrain(sliderFrac_fl32, 0.0f, 1.0f);
          float tau_ms_fl32 =
              tauMax_ms_fl32 *
              powf(tauMin_ms_fl32 / tauMax_ms_fl32, sliderFrac_fl32);

          float alpha_fl32 =
              expf(-((float)elapsedMicros_u32 * 0.001f) / tau_ms_fl32);

          if (!joystickDenoiseInit_b) {
            joystickDenoisedPercent_fl32 = joystickNormalizedToInt32_eval;
            joystickDenoiseInit_b = true;
          } else {
            float denoiseDelta_fl32 =
                joystickNormalizedToInt32_eval - joystickDenoisedPercent_fl32;
            // Snap once within 0.01% (~6 HID counts): with heavy smoothing
            // the per-step increment drops below float32 resolution near the
            // target and the EMA stalls short of it (e.g. 65532 instead of
            // 65535 at full press).
            if (fabsf(denoiseDelta_fl32) < 0.01f) {
              joystickDenoisedPercent_fl32 = joystickNormalizedToInt32_eval;
            } else {
              joystickDenoisedPercent_fl32 +=
                  (1.0f - alpha_fl32) * denoiseDelta_fl32;
            }
          }
          joystickNormalizedToInt32_eval = joystickDenoisedPercent_fl32;
        } else {
          joystickDenoiseInit_b = false;
        }

        float joystickRaw_fl32 = joystickNormalizedToInt32_eval / 100.0f *
                                  (float)s_JOYSTICK_MAX_VALUE_U16 +
                                  0.5f; // round, don't truncate
        joystickNormalizedToUInt16 = (uint16_t)constrain(
            joystickRaw_fl32, (float)s_JOYSTICK_MIN_VALUE_U16,
            (float)s_JOYSTICK_MAX_VALUE_U16);
      }

      // send joystick data to queue
      if (s_joystickDataQueue != NULL) {

        // send data every N-th frame
        sendJoystickDataCounter_u8++;
        if (sendJoystickDataCounter_u8 >= joystickSendCounterMax_u8)
          sendJoystickDataCounter_u8 =
              0; // use instead of modulo due to runtime efficiency

        if (sendJoystickDataCounter_u8 == 0) {
          // Package the new state data into a single struct
          joystickDataPackage_t newJoystickPackage;
          newJoystickPackage.sendJoystickFlag_b = true;
          newJoystickPackage.joystickNormalizedToUInt16 =
              joystickNormalizedToUInt16;

          // Send the package to the queue. Use a timeout of 0 (non-blocking).
          // If the queue is full, the data is simply dropped. This prevents
          // this high-priority control task from ever blocking on a full serial
          // buffer.
          xQueueSend(s_joystickDataQueue, &newJoystickPackage, (TickType_t)0);
        }
      }

// provide joystick output on PIN
#ifdef Using_analog_output
      int dac_value = (int)(joystickNormalizedToInt32 * 255 / 10000);
      dacWrite(DAC_OUTPUT_PIN_U8, dac_value);
#endif

#ifdef Using_analog_output_ESP32_S3
      if (MCP_status) {
        int dac_value = (int)(joystickNormalizedToInt32 * 4096 * 0.9 /
                              10000); // limit the max to 5V*0.9=4.5V to prevent
                                      // the overvolatage
        dac.setVoltage(dac_value, false);
      }
#endif

      if (fabsf(dap_calculationVariables_st.forceRange_fl32) > 0.01f) {
        normalizedPedalReading_fl32 = constrain(
            (filteredReading - dap_calculationVariables_st.forceMin_fl32) /
                dap_calculationVariables_st.forceRange_fl32,
            0.0f, 1.0f);
      }

      // simulate ABS trigger
      if (dap_config_pedalUpdateTask_st.payloadPedalConfig_st
              .simulateAbsTrigger_u8 == 1) {
        ABS_trigger_value = dap_config_pedalUpdateTask_st.payloadPedalConfig_st
                                .simulateAbsValue_u8;
        if ((normalizedPedalReading_fl32 * 100.0f) > ABS_trigger_value) {
          absOscillation.trigger();
        }
      }

      // end profiler 6, ...
      profiler_pedalUpdateTask.end(6);

      // start profiler 8, struct exchange
      profiler_pedalUpdateTask.start(7);

      // update pedal states
      // check if data needs to be send
      if ((dap_config_pedalUpdateTask_st.payloadPedalConfig_st.debugFlags0_u8 &
           DEBUG_INFO_0_STATE_EXTENDED_INFO_STRUCT_U8)) {
        if (dap_config_pedalUpdateTask_st.payloadPedalConfig_st.debugFlags0_u8 &
            DEBUG_INFO_0_EXTENDED_STRUCT_DECIMATED_U8) {
          // send data every N-th frame only, so the USB CDC buffer does not
          // overflow and the trace has no gaps
          sendPedalStructsViaSerialCounter_u8++;
          bool sendNow_b = (sendPedalStructsViaSerialCounter_u8 >=
                            EXTENDED_STRUCT_DECIMATION_FACTOR_U8);
          if (sendNow_b) {
            sendPedalStructsViaSerialCounter_u8 = 0;
          }
          sendBasicFlag_b = sendNow_b;
          sendExtendedFlag_b = sendNow_b;
        } else {
          // send data every frame
          sendPedalStructsViaSerialCounter_u8 = 0;
          sendBasicFlag_b = true;
          sendExtendedFlag_b = true;
        }
      } else {
        // send data every N-th frame
        sendPedalStructsViaSerialCounter_u8++;
        if (sendPedalStructsViaSerialCounter_u8 >= serialSendCounterMax_u8) {
          sendPedalStructsViaSerialCounter_u8 = 0;
          sendBasicFlag_b = true;
        } else {
          sendBasicFlag_b = false;
        }
        sendExtendedFlag_b = false;
      }

      if (sendBasicFlag_b) {
        dap_state_basic_st_lcl_pedalUpdateTask.payloadPedalStateBasic_st
            .pedalForce_u16 = normalizedPedalReading_fl32 * 65535.0f;
        // dap_state_basic_st_lcl_pedalUpdateTask.payloadPedalStateBasic_st.pedalPosition_u16
        // = constrain(stepperPosFraction_fl32, 0.0f, 1.0f) * 65535.0f;
        dap_state_basic_st_lcl_pedalUpdateTask.payloadPedalStateBasic_st
            .pedalPosition_u16 =
            constrain(pedalArcPercentage_fl32, 0.0f, 1.0f) * 65535.0f;
        dap_state_basic_st_lcl_pedalUpdateTask.payloadPedalStateBasic_st
            .joystickOutput_u16 = joystickNormalizedToUInt16;
        dap_state_basic_st_lcl_pedalUpdateTask.payloadPedalStateBasic_st
            .pedalFirmwareVersion_au8[0] = g_versionMajor;
        dap_state_basic_st_lcl_pedalUpdateTask.payloadPedalStateBasic_st
            .pedalFirmwareVersion_au8[1] = g_versionMinor;
        dap_state_basic_st_lcl_pedalUpdateTask.payloadPedalStateBasic_st
            .pedalFirmwareVersion_au8[2] = g_versionPatch;
        // error code
        dap_state_basic_st_lcl_pedalUpdateTask.payloadPedalStateBasic_st
            .errorCode_u8 = 0;
        // pedal status update
        if (dap_calculationVariables_st.rudderStatus_b ||
            dap_calculationVariables_st.helicopterRudderStatus_b) {
          if (dap_calculationVariables_st.rudderBrakeStatus_b)
            dap_state_basic_st_lcl_pedalUpdateTask.payloadPedalStateBasic_st
                .pedalStatus_u8 = PEDAL_STATUS_RUDDERBRAKE;
          else
            dap_state_basic_st_lcl_pedalUpdateTask.payloadPedalStateBasic_st
                .pedalStatus_u8 = PEDAL_STATUS_RUDDER;
        } else
          dap_state_basic_st_lcl_pedalUpdateTask.payloadPedalStateBasic_st
              .pedalStatus_u8 = PEDAL_STATUS_NORMAL;
        // servo status update
        dap_state_basic_st_lcl_pedalUpdateTask.payloadPedalStateBasic_st
            .servoStatus_u8 = stepper->servoStatus;
        dap_state_basic_st_lcl_pedalUpdateTask.payloadPedalStateBasic_st
            .servoAlarmCode_u16 = stepper->servoAlarmCode_u16;

#ifdef ESPNOW_Enable
        dap_state_basic_st_lcl_pedalUpdateTask.payloadPedalStateBasic_st
            .rudderSyncDelay_ms = g_currentSyncDelay_ms;
        if (g_espNowErrorCode_u8 != 0) {
          dap_state_basic_st_lcl_pedalUpdateTask.payloadPedalStateBasic_st
              .errorCode_u8 = g_espNowErrorCode_u8;
          g_espNowErrorCode_u8 = 0;
        }
#else
        dap_state_basic_st_lcl_pedalUpdateTask.payloadPedalStateBasic_st
            .rudderSyncDelay_ms = 0;
#endif

        // servo reports an active alarm (red ALM LED on the drive); one-shot
        // communication error codes take precedence, the alarm is repeated in
        // every packet anyway
        if ((stepper->servoAlarmCode_u16 != 0) &&
            (stepper->servoStatus != SERVO_IDLE_NOT_CONNECTED) &&
            (dap_state_basic_st_lcl_pedalUpdateTask.payloadPedalStateBasic_st
                 .errorCode_u8 == 0)) {
          dap_state_basic_st_lcl_pedalUpdateTask.payloadPedalStateBasic_st
              .errorCode_u8 = 13;
        }

        if ((stepper->getLifelineSignal() == false) &&
            (stepper->servoStatus != SERVO_IDLE_NOT_CONNECTED)) {
          dap_state_basic_st_lcl_pedalUpdateTask.payloadPedalStateBasic_st
              .errorCode_u8 = 12;
        }

        // fill the header
        dap_state_basic_st_lcl_pedalUpdateTask.payloadHeader_st
            .startOfFrame0_u8 = SOF_BYTE_0_U8;
        dap_state_basic_st_lcl_pedalUpdateTask.payloadHeader_st
            .startOfFrame1_u8 = SOF_BYTE_1_U8;
        dap_state_basic_st_lcl_pedalUpdateTask.payloadFooter_st.enfOfFrame0_u8 =
            EOF_BYTE_0_U8;
        dap_state_basic_st_lcl_pedalUpdateTask.payloadFooter_st.enfOfFrame1_u8 =
            EOF_BYTE_1_U8;

        dap_state_basic_st_lcl_pedalUpdateTask.payloadHeader_st.payloadType_u8 =
            DAP_PAYLOAD_TYPE_STATE_BASIC_U8;
        dap_state_basic_st_lcl_pedalUpdateTask.payloadHeader_st.version_u8 =
            DAP_VERSION_CONFIG_U8;
        dap_state_basic_st_lcl_pedalUpdateTask.payloadHeader_st.pedalTag_u8 =
            dap_config_pedalUpdateTask_st.payloadPedalConfig_st.pedalType_u8;
      }

      if (sendExtendedFlag_b) {
        // update extended pedal structures
        dap_state_extended_st_lcl_pedalUpdateTask.payloadHeader_st
            .startOfFrame0_u8 = SOF_BYTE_0_U8; // 170
        dap_state_extended_st_lcl_pedalUpdateTask.payloadHeader_st
            .startOfFrame1_u8 = SOF_BYTE_1_U8; // 85

        dap_state_extended_st_lcl_pedalUpdateTask.payloadFooter_st
            .enfOfFrame0_u8 = EOF_BYTE_0_U8; // 170
        dap_state_extended_st_lcl_pedalUpdateTask.payloadFooter_st
            .enfOfFrame1_u8 = EOF_BYTE_1_U8; // 86

        dap_state_extended_st_lcl_pedalUpdateTask.payloadHeader_st.pedalTag_u8 =
            dap_config_pedalUpdateTask_st.payloadPedalConfig_st.pedalType_u8;
        dap_state_extended_st_lcl_pedalUpdateTask.payloadHeader_st
            .payloadType_u8 = DAP_PAYLOAD_TYPE_STATE_EXTENDED_U8;
        dap_state_extended_st_lcl_pedalUpdateTask.payloadHeader_st.version_u8 =
            DAP_VERSION_CONFIG_U8;

        // update extended struct
        int32_t minPos = 0; // stepper->getMinPosition();

        // Servo states (values cached earlier in the cycle)
        dap_state_extended_st_lcl_pedalUpdateTask.payloadPedalStateExtended_st
            .servoStateCycleCount_u32 = cached_servoCycleCounter_u32;
        dap_state_extended_st_lcl_pedalUpdateTask.payloadPedalStateExtended_st
            .servoPositionTarget_i32 = cached_servosInternalPosCorrected_i32;
        dap_state_extended_st_lcl_pedalUpdateTask.payloadPedalStateExtended_st
            .servoPositionFeedback_i32 = cached_servosInternalPosCorrected_i32 +
                                         cached_servosPosError_i32 - minPos;
        dap_state_extended_st_lcl_pedalUpdateTask.payloadPedalStateExtended_st
            .servoPositionError_i16 = cached_servosPosError_i32;
        dap_state_extended_st_lcl_pedalUpdateTask.payloadPedalStateExtended_st
            .servoVoltage0p1V_i16 = cached_servosVoltage_i16;
        dap_state_extended_st_lcl_pedalUpdateTask.payloadPedalStateExtended_st
            .servoCurrentPercent_i16 = cached_servosCurrent_i16;
        dap_state_extended_st_lcl_pedalUpdateTask.payloadPedalStateExtended_st
            .servoVelocityRpm_i16 = cached_servosVelocityRpm_i16;

        // ESP states
        dap_state_extended_st_lcl_pedalUpdateTask.payloadPedalStateExtended_st
            .timeInUs_u32 = cycleCallTimeInUs_u32; // micros();
        dap_state_extended_st_lcl_pedalUpdateTask.payloadPedalStateExtended_st
            .cycleCount_u32 = cycleCount_u32;
        dap_state_extended_st_lcl_pedalUpdateTask.payloadPedalStateExtended_st
            .pedalForceRaw_fl32 = loadcellReading;
        dap_state_extended_st_lcl_pedalUpdateTask.payloadPedalStateExtended_st
            .pedalForceFiltered_fl32 = filteredReading;
        dap_state_extended_st_lcl_pedalUpdateTask.payloadPedalStateExtended_st
            .forceVelEst_fl32 = changeVelocity;
        dap_state_extended_st_lcl_pedalUpdateTask.payloadPedalStateExtended_st
            .targetPosition_i32 = stepperPosCurrent_i32 - minPos;
        dap_state_extended_st_lcl_pedalUpdateTask.payloadPedalStateExtended_st
            .currentSpeedInHz_i32 = cached_currentSpeedInHz_i32;
        dap_state_extended_st_lcl_pedalUpdateTask.payloadPedalStateExtended_st
            .brakeResistorState_b =
            (uint8_t)lroundf(brakeResistorDuty_01 * 255.0f); // PWM duty
        dap_state_extended_st_lcl_pedalUpdateTask.payloadPedalStateExtended_st
            .oscillationMonitorValue_u8 = 0.0f;

        dap_state_extended_st_lcl_pedalUpdateTask.payloadPedalStateExtended_st
            .admittance_expectedForce_N =
            admittanceDebugInfo_st.expectedForce_N;
        dap_state_extended_st_lcl_pedalUpdateTask.payloadPedalStateExtended_st
            .admittance_isOscillating = admittanceDebugInfo_st.isOscillating;
        dap_state_extended_st_lcl_pedalUpdateTask.payloadPedalStateExtended_st
            .admittance_admittancePsi_N =
            admittanceDebugInfo_st.admittancePsi_N;
        dap_state_extended_st_lcl_pedalUpdateTask.payloadPedalStateExtended_st
            .admittance_virtualMass_kg =
            admittanceDebugInfo_st.activeVirtualMass_kg;
        dap_state_extended_st_lcl_pedalUpdateTask.payloadPedalStateExtended_st
            .admittance_virtualDamping_Ns_m =
            admittanceDebugInfo_st.activeDamping_Ns_m;

        dap_state_extended_st_lcl_pedalUpdateTask.payloadPedalStateExtended_st
            .admittance_virtualPosition_m = admittanceStates_st.physicalPos_m;
        dap_state_extended_st_lcl_pedalUpdateTask.payloadPedalStateExtended_st
            .admittance_virtualVelocity_mps =
            admittanceStates_st.virtualVel_mps;
        dap_state_extended_st_lcl_pedalUpdateTask.payloadPedalStateExtended_st
            .admittance_virtualAcceleration_mps2 =
            admittanceStates_st.virtualAcc_mps2;

        dap_state_extended_st_lcl_pedalUpdateTask.payloadPedalStateExtended_st
            .joystickOutput_u16 = joystickNormalizedToUInt16;
        dap_state_extended_st_lcl_pedalUpdateTask.payloadPedalStateExtended_st
            .joystickPreCurve_u16 =
            (g_pedalOperationalState_u8 == (uint8_t)PEDAL_STATE_ACTIVE_E)
                ? (uint16_t)joystickNormalizedToInt32_orig
                : 0;
        dap_state_extended_st_lcl_pedalUpdateTask.payloadPedalStateExtended_st
            .pedalTravel_fl32 = pedalArcPercentage_fl32;
      }

      // Package the new state data into a unified struct
      TxMessage_t txMsg;
      txMsg.type = TX_MSG_PEDAL_STATE;
      txMsg.payload.pedalState.basic_st =
          dap_state_basic_st_lcl_pedalUpdateTask;
      txMsg.payload.pedalState.extended_st =
          dap_state_extended_st_lcl_pedalUpdateTask;
      txMsg.payload.pedalState.sendBasicFlag_b = sendBasicFlag_b;
      txMsg.payload.pedalState.sendExtendedFlag_b = sendExtendedFlag_b;
      if (sendBasicFlag_b) {
        // template for the status heartbeat while homing blocks this task
        s_lastBasicState_st = dap_state_basic_st_lcl_pedalUpdateTask;
      }

      if (sendBasicFlag_b || sendExtendedFlag_b) {
        if (s_unifiedTxQueue != NULL) {
          // Send the package to the unified queue. Use a timeout of 0
          // (non-blocking).
          xQueueSend(s_unifiedTxQueue, &txMsg, (TickType_t)0);
        }
      }

#ifdef ESPNOW_Enable
      if (s_espnowStateQueue != NULL) {
        // Overwrite the single-element mailbox queue with the latest state
        xQueueOverwrite(s_espnowStateQueue, &txMsg.payload.pedalState);
      }
#endif

      profiler_pedalUpdateTask.end(7);
      profiler_pedalUpdateTask.end(0);
    }
  }
}

/**********************************************************************************************/
/*                                                                                            */
/*                         joystick output task */
/*                                                                                            */
/**********************************************************************************************/

#ifdef USB_JOYSTICK
// USB state/recovery lines of the joystick also go to the bridge log, so they
// are visible even when the pedal's own USB (CDC) is the thing that dropped.
static void usbDiagToBridgeLog(const char *msg) {
#ifdef ESPNOW_Enable
  wirelessComm.sendLogToBridge("Pedal:%d %s", (int)s_usbInitPedalId_u8, msg);
#else
  (void)msg; // no bridge without ESP-NOW; the line already went to serial
#endif
}

void IRAM_ATTR_FLAG joystickOutputTask(void *pvParameters) {
  SetControllerUsbLogHook(usbDiagToBridgeLog);

  // Ensure HID gamepad is immediately initialized to 0% as soon as task starts
  if (usbManager.isJoystickReady()) {
    if (dap_calculationVariables_st.rudderStatus_b == false &&
        dap_calculationVariables_st.helicopterRudderStatus_b == false) {
      usbManager.sendJoystickValue(0);
    }
  }

  // This task now waits for a complete package of data from the queue.
  joystickDataPackage_t receivedJoystickData;
  bool wasReady_b = false;

  // pedalUpdateTask posts to the queue every
  // REPETITION_INTERVAL_JOYSTICKOUTPUT_TASK_IN_US_I64 (currently 10ms),
  // driven by a hardware timer with very little jitter. If this task's
  // receive timeout is set to that same 10ms, the two periods aren't
  // phase-locked and drift against each other: the receive window
  // periodically closes just before the new value arrives, times out, and
  // this task (wrongly) treats that as "pedal task stopped feeding data"
  // and forces a spurious 0% report -- even while the pedal is held
  // steady. Give the timeout a comfortable multiple of the feed period so
  // ordinary scheduling jitter can't trip the stall-detection fallback,
  // while a genuine stall (boot/homing/standby/pause) is still caught
  // quickly.
  const TickType_t joystickQueueTimeoutTicks_st = pdMS_TO_TICKS(
      (REPETITION_INTERVAL_JOYSTICKOUTPUT_TASK_IN_US_I64 / 1000) * 3);

  for (;;) {
    // Host lost the joystick (port reset / glitch, "device descriptor
    // request failed")? Re-enumerate instead of staying gone until replug.
    RecoverControllerUsbIfStuck();
    bool isReady_b = usbManager.isJoystickReady();

    // If USB just transitioned to ready (e.g. host enumeration completed),
    // force 0% report immediately
    if (isReady_b && !wasReady_b) {
      wasReady_b = true;
      if (dap_calculationVariables_st.rudderStatus_b == false &&
          dap_calculationVariables_st.helicopterRudderStatus_b == false) {
        usbManager.sendJoystickValue(0);
      }
    } else if (!isReady_b) {
      wasReady_b = false;
    }

    if (xQueueReceive(s_joystickDataQueue, &receivedJoystickData,
                      joystickQueueTimeoutTicks_st) == pdPASS) {

      uint16_t joystickData_u16 =
          receivedJoystickData.joystickNormalizedToUInt16;
      bool sendFlag_b = receivedJoystickData.sendJoystickFlag_b;

      if (sendFlag_b && isReady_b) {
        if (dap_calculationVariables_st.rudderStatus_b == false &&
            dap_calculationVariables_st.helicopterRudderStatus_b == false) {
          usbManager.sendJoystickValue(joystickData_u16);
        }
      }

    } else {
      // Timeout: pedalUpdateTask is not actively feeding queue (e.g. during
      // boot, endstop detection / homing, standby, or pause). Maintain 0%
      // output.
      if (isReady_b) {
        if (dap_calculationVariables_st.rudderStatus_b == false &&
            dap_calculationVariables_st.helicopterRudderStatus_b == false) {
          usbManager.sendJoystickValue(0);
        }
      }
    }
  }
}
#endif
/**********************************************************************************************/
/*                                                                                            */
/*                         communication task */
/*                                                                                            */
/**********************************************************************************************/

typedef struct {
  uint16_t startBytePos_u16;
  uint16_t endBytePos_u16;
  uint16_t payloadType_u16;
  bool validFlag_b;
} structChecker_st;

// Helper function to determine expected packet size from payload type
// Returns 0 if the payload type is unknown.
static inline size_t getExpectedPacketSize(uint8_t payloadType) {
  switch (payloadType) {
  case DAP_PAYLOAD_TYPE_CONFIG_U8:
    return sizeof(DapConfig_t);
  case DAP_PAYLOAD_TYPE_ACTION_U8:
    return sizeof(DapActions_t);
  case DAP_PAYLOAD_TYPE_ACTION_OTA_U8:
    return sizeof(DapActionOta_t);
  case DAP_PAYLOAD_TYPE_SERVO_CONFIG_U8:
    return sizeof(DAP_servo_config_st);
  case DAP_PAYLOAD_TYPE_WIFI_CHANNEL_U8:
    return sizeof(DapWifiChannel_t);
  case DAP_PAYLOAD_TYPE_MAC_ADDRESSES_U8:
    return sizeof(DapMacAddresses_t);
  case DAP_PAYLOAD_TYPE_EFFECT_PIPELINE_U8:
    return sizeof(DapEffectPipeline_t);
  // Add other packet types here in the future
  default:
    return 0;
  }
}

// NOTE: The IRAM_ATTR attribute has been removed as it is not needed for a
// FreeRTOS task function.
void IRAM_ATTR_FLAG serialCommunicationTaskRx(void *pvParameters) {
  FunctionProfiler profiler_serialCommunicationTask;
  profiler_serialCommunicationTask.setName("SerialCommunicationRx");
  profiler_serialCommunicationTask.setNumberOfCalls(500);

  static DapConfig_t sct_dap_config_st;

  // Buffer to accumulate incoming serial data
  const size_t RX_BUFFER_SIZE =
      1028; // Should be at least 2x the largest possible packet
  static uint8_t rx_buffer[RX_BUFFER_SIZE];
  static size_t buffer_len = 0;

  configDataPackage_t configPackage_st;

  for (;;) {
    // Wait for a notification that data might be available
    if (ulTaskNotifyTake(pdTRUE, portMAX_DELAY) > 0) {

      // if new data package is available, update the local config
      if (xQueueReceive(s_configUpdateSendToSerialRXTaskQueue,
                        &configPackage_st, (TickType_t)0) == pdPASS) {
        sct_dap_config_st = configPackage_st.config_st;

        // activate profiler depending on pedal config
        if (sct_dap_config_st.payloadPedalConfig_st.debugFlags0_u8 &
            DEBUG_INFO_0_CYCLE_TIMER_U8) {
          profiler_serialCommunicationTask.activate(true);
        } else {
          profiler_serialCommunicationTask.activate(false);
        }

        ActiveSerial->println("Update config: serial RX");
      }

      // Activate profiler based on config
      profiler_serialCommunicationTask.start(0);

      // --- 1. Read all available data into our buffer ---
      if (ActiveSerial->available()) {
        // Prevent buffer overflow by only reading what fits
        size_t bytesToRead =
            min((size_t)ActiveSerial->available(), RX_BUFFER_SIZE - buffer_len);
        if (bytesToRead > 0) {
          ActiveSerial->readBytes(&rx_buffer[buffer_len], bytesToRead);
          buffer_len += bytesToRead;
        }

        // ActiveSerial->println("Serial data available");
      }

      // --- 2. Process all complete packets in the buffer ---
      size_t buffer_idx = 0;
      while (buffer_idx < buffer_len) {
        // A. Find the next valid Start-of-Frame (SOF)
        if (rx_buffer[buffer_idx] != SOF_BYTE_0_U8 ||
            (buffer_idx + 1 < buffer_len &&
             rx_buffer[buffer_idx + 1] != SOF_BYTE_1_U8)) {
          buffer_idx++;
          continue; // Keep scanning for a SOF
        }

        // ActiveSerial->println("1st check passed");

        // SOF found at buffer_idx. Check if we have enough data for a header.
        if (buffer_len < buffer_idx + 3) {
          // Not enough data for a full header, stop parsing for now
          break;
        }

        // B. Get expected packet size from payload type
        uint8_t payloadType = rx_buffer[buffer_idx + 2];
        size_t expectedSize = getExpectedPacketSize(payloadType);

        if (expectedSize == 0) {
          // Unknown payload type, this SOF is corrupt. Skip it and continue
          // scanning.
          buffer_idx++;
          continue;
        }

        // ActiveSerial->println("2nd check passed");

        // C. Check if the full packet has arrived
        if (buffer_len < buffer_idx + expectedSize) {
          // Full packet is not yet in the buffer, wait for more data
          break;
        }

        // D. Check for valid End-of-Frame (EOF)
        if (rx_buffer[buffer_idx + expectedSize - 2] != EOF_BYTE_0_U8 ||
            rx_buffer[buffer_idx + expectedSize - 1] != EOF_BYTE_1_U8) {
          // EOF is wrong, this packet is corrupt. Skip the SOF and continue
          // scanning.
          buffer_idx++;
          continue;
        }

        // --- We have a candidate packet! Now validate and process it. ---
        uint8_t *packet_start = &rx_buffer[buffer_idx];
        bool structIsValid = true;
        uint16_t received_crc = 0;
        uint16_t calculated_crc = 0;

        switch (payloadType) {
        case DAP_PAYLOAD_TYPE_CONFIG_U8: {
          DapConfig_t received_config;
          memcpy(&received_config, packet_start, sizeof(DapConfig_t));

          calculated_crc = checksumCalculator_u16(
              (uint8_t *)(&(received_config.payloadHeader_st)),
              sizeof(received_config.payloadHeader_st) +
                  sizeof(received_config.payloadPedalConfig_st));
          received_crc = received_config.payloadFooter_st.checkSum_u16;

          if (calculated_crc != received_crc ||
              received_config.payloadHeader_st.version_u8 !=
                  DAP_VERSION_CONFIG_U8 ||
              !isPedalConfigPlausible(received_config, ActiveSerial)) {
            structIsValid = false;
          } else {
            // --- VALID CONFIG PACKET ---
            ActiveSerial->println("Updating pedal config from serial");
            // global_dap_config_class.setConfig(received_config);

            configDataPackage_t configPackage_st;
            configPackage_st.config_st = received_config;
            xQueueSend(s_configUpdateAvailableQueue, &configPackage_st,
                       portMAX_DELAY);

            if (received_config.payloadHeader_st.storeToEeprom_u8 == 1) {
              Buzzer.single_beep_tone(700, 100);
            }
          }
          break;
        }
        case DAP_PAYLOAD_TYPE_ACTION_U8: {
          DapActions_t received_action;
          memcpy(&received_action, packet_start, sizeof(DapActions_t));

          // ActiveSerial->println("Action received");

          calculated_crc = checksumCalculator_u16(
              (uint8_t *)(&(received_action.payloadHeader_st)),
              sizeof(received_action.payloadHeader_st) +
                  sizeof(received_action.payloadPedalAction_st));
          received_crc = received_action.payloadFooter_st.checkSum_u16;

          if (calculated_crc != received_crc ||
              received_action.payloadHeader_st.version_u8 !=
                  DAP_VERSION_CONFIG_U8) {
            structIsValid = false;
          } else {
            // --- VALID ACTION PACKET ---
            // Place your extensive action handling logic here
            // For clarity, this could be moved to its own function:
            // handleActionPacket(received_action);
            if (received_action.payloadPedalAction_st.systemAction_u8 == 2) {
              ActiveSerial->println("ESP restart by user request");
              ESP.restart();
            }

// 3= Wifi OTA
#ifdef ESPNOW_Enable
            if (received_action.payloadPedalAction_st.systemAction_u8 ==
                (uint8_t)PedalSystemAction::ENABLE_OTA) {
              ActiveSerial->println("Get OTA command");
              g_OTA_enable_b = true;
              // g_OTA_enable_start=true;
              g_espNowOtaEnable_b = false;
            }
#endif
            // 4 Enable pairing
            if (received_action.payloadPedalAction_st.systemAction_u8 == 4) {
#ifdef ESPNow_Pairing_function
              ActiveSerial->println("Get Pairing command");
              g_softwarePairingAction_b = true;
#endif
#ifndef ESPNow_Pairing_function
              ActiveSerial->println("no supporting command");
#endif
            }

            if (received_action.payloadPedalAction_st.systemAction_u8 ==
                (uint8_t)PedalSystemAction::ESP_BOOT_INTO_DOWNLOAD_MODE) {
#ifdef ESPNow_S3
              ActiveSerial->println("Restart into Download mode");
              Buzzer.single_beep_tone(700, 100);
              ActiveSerial->println("Restart into Download mode");
              pedalLED.setPixelColor(0, 0x00, 0xFF, 0xFF); // Cyan / Aqua
              pedalLED.show();
              delay(1000);
              REG_WRITE(RTC_CNTL_OPTION1_REG, RTC_CNTL_FORCE_DOWNLOAD_BOOT);
              ESP.restart();
#else
              ActiveSerial->println("Command not supported");
              delay(1000);
#endif
              // g_espNowBootIntoDownloadMode_b = false;
            }
            if (received_action.payloadPedalAction_st.systemAction_u8 ==
                (uint8_t)PedalSystemAction::PRINT_PEDAL_INFO) {
              char logString[200];
              snprintf(logString, sizeof(logString),
                       "Pedal ID: %d\nBoard: %s\nLoadcell shift= %.3f "
                       "kg\nLoadcell variance= %.3f kg\nPSU voltage:%.1f "
                       "V\nMax endstop:%lu\nCurrentPos:%lu\n\0",
                       sct_dap_config_st.payloadPedalConfig_st.pedalType_u8,
                       CONTROL_BOARD, loadcell->getBiasEstimate(),
                       loadcell->getStandardDeviationEstimate(),
                       ((float)stepper->getServosVoltage() / 10.0f),
                       dap_calculationVariables_st.stepperPosMaxEndstop_i32,
                       dap_calculationVariables_st.currentPedalPosition_u32);
              ActiveSerial->println(logString);
            }

            if (received_action.payloadPedalAction_st.systemAction_u8 ==
                (uint8_t)PedalSystemAction::WAKEUP_PEDAL) {
              if (g_pedalOperationalState_u8 ==
                  (uint8_t)PEDAL_STATE_STANDBY_WAITING_FOR_WAKEUP_E) {
                ActiveSerial->println("Wakeup command received from plugin");
                g_pedalOperationalState_u8 = (uint8_t)PEDAL_STATE_HOMING_E;
              }
            }

            // Send action to pedalUpdateTask via Queue
            xQueueSend(s_actionCommandQueue, &received_action, (TickType_t)0);
            // trigger return pedal position
            if (received_action.payloadPedalAction_st.returnPedalConfig_u8) {

              sct_dap_config_st.payloadHeader_st.startOfFrame0_u8 =
                  SOF_BYTE_0_U8;
              sct_dap_config_st.payloadHeader_st.startOfFrame1_u8 =
                  SOF_BYTE_1_U8;
              sct_dap_config_st.payloadFooter_st.enfOfFrame0_u8 = EOF_BYTE_0_U8;
              sct_dap_config_st.payloadFooter_st.enfOfFrame1_u8 = EOF_BYTE_1_U8;
              uint16_t crc = checksumCalculator_u16(
                  (uint8_t *)(&(sct_dap_config_st.payloadHeader_st)),
                  sizeof(sct_dap_config_st.payloadHeader_st) +
                      sizeof(sct_dap_config_st.payloadPedalConfig_st));
              sct_dap_config_st.payloadFooter_st.checkSum_u16 = crc;

              // Sende die Konfiguration völlig asynchron an den Sende-Task
              if (s_unifiedTxQueue != NULL) {
                TxMessage_t txMsg;
                txMsg.type = TX_MSG_CONFIG;
                txMsg.payload.config = sct_dap_config_st;
                xQueueSend(s_unifiedTxQueue, &txMsg, (TickType_t)0);
              }
            }

#ifdef ESPNOW_Enable
            uint8_t rudderAct =
                received_action.payloadPedalAction_st.rudderAction_u8;

            // Rudder relay is broadcast now, so there is no unicast partner
            // MAC to resolve here any more - just flip the mode flags. The
            // wireless receive path accepts DapRudder_t packets from any
            // configured sibling pedal.
            if (isAirplaneRudderAction(rudderAct)) {
              dap_calculationVariables_st.rudderStatus_b = true;
              dap_calculationVariables_st.helicopterRudderStatus_b = false;
              ActiveSerial->println("Rudder Plane on");
            } else if (isHelicopterRudderAction(rudderAct)) {
              dap_calculationVariables_st.helicopterRudderStatus_b = true;
              dap_calculationVariables_st.rudderStatus_b = false;
              ActiveSerial->println("Rudder Helicopter on");
            } else if (rudderAct ==
                       (uint8_t)RudderAction::RUDDER_CLEAR_RUDDER_STATUS) {
              dap_calculationVariables_st.rudderStatus_b = false;
              dap_calculationVariables_st.helicopterRudderStatus_b = false;
              dap_calculationVariables_st.rudderBrakeStatus_b = false;
              moveSlowlyToPosition_b = true;
              ResetRudderStrategyState();
              ActiveSerial->println("Rudder Status Clear");
            }

            uint8_t brakeAct =
                received_action.payloadPedalAction_st.rudderBrakeAction_u8;
            if (brakeAct == 1) {
              if (dap_calculationVariables_st.rudderBrakeStatus_b == false &&
                  (dap_calculationVariables_st.rudderStatus_b == true ||
                   dap_calculationVariables_st.helicopterRudderStatus_b ==
                       true)) {
                dap_calculationVariables_st.rudderBrakeStatus_b = true;
                ActiveSerial->println("Rudder brake on (toggle)");
              } else {
                dap_calculationVariables_st.rudderBrakeStatus_b = false;
                ActiveSerial->println("Rudder brake off (toggle)");
              }
            } else if (brakeAct == 2) {
              if (dap_calculationVariables_st.rudderStatus_b == true ||
                  dap_calculationVariables_st.helicopterRudderStatus_b ==
                      true) {
                dap_calculationVariables_st.rudderBrakeStatus_b = true;
                ActiveSerial->println("Rudder brake on (explicit)");
              }
            } else if (brakeAct == 3) {
              dap_calculationVariables_st.rudderBrakeStatus_b = false;
              ActiveSerial->println("Rudder brake off (explicit)");
            }
#endif
          }
          break;
        }
        case DAP_PAYLOAD_TYPE_ACTION_OTA_U8: {
          memcpy(&dap_action_ota_st, packet_start, sizeof(DapActionOta_t));
          ActiveSerial->println("Get OTA command");
          buzzerBeepAction_b = true;

// ActiveSerial->readBytes((char*)&dap_action_ota_st, sizeof(DapActionOta_t));
#ifdef OTA_update
          if (dap_action_ota_st.payloadHeader_st.payloadType_u8 ==
              DAP_PAYLOAD_TYPE_ACTION_OTA_U8) {
            g_SSID =
                new char[dap_action_ota_st.payloadOtaInfo_st.ssidLength_u8 +
                         1];
            g_PASS =
                new char[dap_action_ota_st.payloadOtaInfo_st.passLength_u8 +
                         1];
            memcpy(g_SSID, dap_action_ota_st.payloadOtaInfo_st.wifiSsid_au8,
                   dap_action_ota_st.payloadOtaInfo_st.ssidLength_u8);
            memcpy(g_PASS, dap_action_ota_st.payloadOtaInfo_st.wifiPass_au8,
                   dap_action_ota_st.payloadOtaInfo_st.passLength_u8);
            g_SSID[dap_action_ota_st.payloadOtaInfo_st.ssidLength_u8] = 0;
            g_PASS[dap_action_ota_st.payloadOtaInfo_st.passLength_u8] = 0;
            g_OTA_enable_b = true;
            g_OTA_enable_start = true;
#ifdef ESPNOW_Enable
            g_espNowOtaEnable_b = false;
#endif
          }
#else
          ActiveSerial->println("The command is not supported");
#endif
          break;
        }
        case DAP_PAYLOAD_TYPE_SERVO_CONFIG_U8: {
          DAP_servo_config_st received_servo_config;
          memcpy(&received_servo_config, packet_start,
                 sizeof(DAP_servo_config_st));

          calculated_crc = checksumCalculator_u16(
              (uint8_t *)(&(received_servo_config.payloadHeader_st)),
              sizeof(received_servo_config.payloadHeader_st) +
                  sizeof(received_servo_config.payloadServoConfig_st));
          received_crc = received_servo_config.payloadFooter_st.checkSum_u16;

          if (calculated_crc != received_crc ||
              received_servo_config.payloadHeader_st.version_u8 !=
                  DAP_VERSION_CONFIG_U8) {
            structIsValid = false;
          } else {
            ActiveSerial->println("Valid servo config packet received");
            if (s_servoConfigRxQueue != NULL) {
              xQueueSend(s_servoConfigRxQueue, &received_servo_config,
                         (TickType_t)0);
            }
          }
          break;
        }
        case DAP_PAYLOAD_TYPE_EFFECT_PIPELINE_U8: {
          DapEffectPipeline_t received_pipeline;
          memcpy(&received_pipeline, packet_start, sizeof(DapEffectPipeline_t));
          calculated_crc = checksumCalculator_u16(
              (uint8_t *)(&(received_pipeline.payloadHeader_st)),
              sizeof(received_pipeline.payloadHeader_st) +
                  sizeof(received_pipeline.payloadEffectPipeline_st));
          received_crc = received_pipeline.payloadFooter_st.checkSum_u16;
          if (calculated_crc != received_crc ||
              received_pipeline.payloadHeader_st.version_u8 !=
                  DAP_VERSION_CONFIG_U8) {
            structIsValid = false;
          } else {
            g_effectPipeline_st.receive(
                received_pipeline.payloadEffectPipeline_st);
          }
          break;
        }
        case DAP_PAYLOAD_TYPE_WIFI_CHANNEL_U8: {
          DapWifiChannel_t received_wifi_channel;
          memcpy(&received_wifi_channel, packet_start,
                 sizeof(DapWifiChannel_t));
          calculated_crc = checksumCalculator_u16(
              (uint8_t *)(&(received_wifi_channel.payloadHeader_st)),
              sizeof(received_wifi_channel.payloadHeader_st) +
                  sizeof(received_wifi_channel.payloadWifiChannel_st));
          received_crc = received_wifi_channel.payloadFooter_st.checkSum_u16;

          if (calculated_crc != received_crc ||
              received_wifi_channel.payloadHeader_st.version_u8 !=
                  DAP_VERSION_CONFIG_U8) {
            structIsValid = false;
          } else {
#ifdef ESPNOW_Enable
            if (received_wifi_channel.payloadWifiChannel_st.command_u8 ==
                WIFI_CH_CMD_SET_REQ) {
              uint8_t newCh =
                  received_wifi_channel.payloadWifiChannel_st.currentChannel_u8;
              if (newCh >= 1 && newCh <= 14) {
                wirelessComm.setChannel(newCh);
                saveWifiChannelToEeprom(newCh);
                esp_wifi_set_channel(newCh, WIFI_SECOND_CHAN_NONE);
                ActiveSerial->printf("Wi-Fi channel set to %d via Serial\n",
                                     newCh);
              }
            }
#endif
          }
          break;
        }
        case DAP_PAYLOAD_TYPE_MAC_ADDRESSES_U8: {
          DapMacAddresses_t received_macs;
          memcpy(&received_macs, &rx_buffer[buffer_idx],
                 sizeof(DapMacAddresses_t));
          calculated_crc = checksumCalculator_u16(
              (uint8_t *)(&(received_macs.payloadHeader_st)),
              sizeof(received_macs.payloadHeader_st) +
                  sizeof(received_macs.payloadMacAddresses_st));
          received_crc = received_macs.payloadFooter_st.checkSum_u16;

          if (calculated_crc != received_crc ||
              received_macs.payloadHeader_st.version_u8 !=
                  DAP_VERSION_MAC_ADDRESSES_U8) {
            structIsValid = false;
          } else {
            if (received_macs.payloadHeader_st.storeToEeprom_u8 == 1) {
              storeMacAddressesToEeprom(received_macs);
              wirelessComm.applyMacConfig(received_macs);
              ActiveSerial->printf(
                  "[MAC] Stored & Applied MAC Addresses table via Serial COM. "
                  "Channel: %d\n",
                  received_macs.payloadMacAddresses_st.wifiChannel_u8);

              // applyMacConfig() only updates who our peers are (host +
              // siblings), never who WE are - a pedal's own role
              // (s_localPedalType_u8) was previously only ever taught by an
              // explicit config commit (storeToEeprom=1 DapConfig_t) or the
              // dedicated assignment mechanism below, never by "Sync to All
              // Devices" alone. That's why users had to manually push a
              // config after pairing before a pedal was recognized as the
              // right role. Close that gap here: if our own hardware MAC is
              // in this table under a role slot that differs from our
              // current role, drive it through the same
              // persist-and-restart path SET_ASSIGNMENT_x already uses.
              // Read the hardware STA MAC directly: wirelessComm.getOwnMac()
              // is only filled in begin(), which runs at the very end of
              // setup() - a Sync clicked before that would never match.
              uint8_t ownMac[6] = {0};
              esp_read_mac(ownMac, ESP_MAC_WIFI_STA);
              int matchedSlot = -1;
              bool roleUpdate = false;
              for (int slot = 0; slot < 3; slot++) {
                if (macCheck(ownMac, received_macs.payloadMacAddresses_st
                                          .macAddress_aau8[slot])) {
                  matchedSlot = slot;
                  if (s_localPedalType_u8 != (uint8_t)slot) {
                    g_newAssignedRole_u8 = (uint8_t)slot;
                    g_assignmentUpdate_b = true;
                    roleUpdate = true;
                  }
                  break;
                }
              }

              const uint8_t *hostMac =
                  received_macs.payloadMacAddresses_st.macAddress_aau8[3];
              const char *syncResult =
                  roleUpdate ? "role update, restarting"
                             : (matchedSlot < 0 ? "own MAC not in table"
                                                : "role unchanged");
              ActiveSerial->printf(
                  "[MAC] Sync summary: host=%02X:%02X:%02X:%02X:%02X:%02X "
                  "ch=%d own=%02X:%02X:%02X:%02X:%02X:%02X slot=%d "
                  "role=%d -> %s\n",
                  hostMac[0], hostMac[1], hostMac[2], hostMac[3], hostMac[4],
                  hostMac[5],
                  received_macs.payloadMacAddresses_st.wifiChannel_u8,
                  ownMac[0], ownMac[1], ownMac[2], ownMac[3], ownMac[4],
                  ownMac[5], matchedSlot, s_localPedalType_u8, syncResult);
              // Also relay it to the bridge log (the host MAC was just
              // applied), where users usually look.
              wirelessComm.sendLogToBridge(
                  "Pedal:%d [MAC] Sync: own=%02X:%02X:%02X:%02X:%02X:%02X "
                  "slot=%d ch=%d -> %s",
                  s_localPedalType_u8, ownMac[0], ownMac[1], ownMac[2],
                  ownMac[3], ownMac[4], ownMac[5], matchedSlot,
                  received_macs.payloadMacAddresses_st.wifiChannel_u8,
                  syncResult);
            }

            // Always reply with current MAC table + own hardware MAC & node
            // type
            DapMacAddresses_t replyMacs = loadMacAddressesFromEeprom();
            replyMacs.payloadHeader_st.startOfFrame0_u8 = SOF_BYTE_0_U8;
            replyMacs.payloadHeader_st.startOfFrame1_u8 = SOF_BYTE_1_U8;
            replyMacs.payloadHeader_st.payloadType_u8 =
                DAP_PAYLOAD_TYPE_MAC_ADDRESSES_U8;
            replyMacs.payloadHeader_st.version_u8 =
                DAP_VERSION_MAC_ADDRESSES_U8;
            replyMacs.payloadHeader_st.pedalTag_u8 = s_localPedalType_u8;
            replyMacs.payloadMacAddresses_st.ownNodeType_u8 =
                s_localPedalType_u8;
            esp_read_mac(replyMacs.payloadMacAddresses_st.ownMacAddress_au8,
                         ESP_MAC_WIFI_STA);
            replyMacs.payloadFooter_st.enfOfFrame0_u8 = EOF_BYTE_0_U8;
            replyMacs.payloadFooter_st.enfOfFrame1_u8 = EOF_BYTE_1_U8;
            replyMacs.payloadFooter_st.checkSum_u16 = checksumCalculator_u16(
                (uint8_t *)(&(replyMacs.payloadHeader_st)),
                sizeof(replyMacs.payloadHeader_st) +
                    sizeof(replyMacs.payloadMacAddresses_st));
            usbManager.write((const uint8_t *)&replyMacs,
                             sizeof(DapMacAddresses_t));
          }
          break;
        }
        } // end switch

        if (!structIsValid) {
          ActiveSerial->printf(
              "Invalid packet detected (Type: %d). Skipping SOF.\n",
              payloadType);
          buffer_idx++; // Skip the failed SOF and continue scanning
        } else {
          // Packet was valid and processed, advance index past this packet
          buffer_idx += expectedSize;
        }
      } // end while

      // --- 3. Clean up the buffer ---
      if (buffer_idx > 0) {
        size_t remaining_len = buffer_len - buffer_idx;
        if (remaining_len > 0) {
          memmove(rx_buffer, &rx_buffer[buffer_idx], remaining_len);
        }
        buffer_len = remaining_len;
      }

      profiler_serialCommunicationTask.end(0);
      profiler_serialCommunicationTask.report();
    } // end if TaskNotifyTake
  } // end for(;;)
}

void IRAM_ATTR_FLAG serialCommunicationTaskTx(void *pvParameters) {
  TxMessage_t msg;

  for (;;) {
    uint16_t itemsProcessed = 0;

    // 1. Unabhängiges Polling der Modbus-Antwort direkt vorm Queue-Lesen
    if (stepper != nullptr) {
      uint16_t addr_u16 = 0;
      int16_t vals[10] = {};
      uint16_t addrs[10] = {};
      uint8_t cnt_u8 = 0;
      if (stepper->tryGetServoModbusReadResult(addr_u16, vals, cnt_u8, addrs) &&
          cnt_u8 > 0) {
        DapConfig_t tmpConf;
        global_dap_config_class.getConfig(&tmpConf, 50);

        DAP_servo_config_st_t resp = {};
        resp.payloadHeader_st.startOfFrame0_u8 = SOF_BYTE_0_U8;
        resp.payloadHeader_st.startOfFrame1_u8 = SOF_BYTE_1_U8;
        resp.payloadHeader_st.payloadType_u8 = DAP_PAYLOAD_TYPE_SERVO_CONFIG_U8;
        resp.payloadHeader_st.version_u8 = DAP_VERSION_CONFIG_U8;
        resp.payloadHeader_st.storeToEeprom_u8 = 0;
        resp.payloadHeader_st.pedalTag_u8 =
            tmpConf.payloadPedalConfig_st.pedalType_u8;
        resp.payloadServoConfig_st.readWriteFlag = 0;
        resp.payloadServoConfig_st.numValidFields = cnt_u8;
        for (uint8_t i = 0; i < cnt_u8; i++) {
          resp.payloadServoConfig_st.registerAddresses[i] = addrs[i];
          resp.payloadServoConfig_st.registerValues[i] = (uint16_t)vals[i];
        }
        resp.payloadFooter_st.checkSum_u16 = checksumCalculator_u16(
            (uint8_t *)(&resp.payloadHeader_st),
            sizeof(resp.payloadHeader_st) + sizeof(resp.payloadServoConfig_st));
        resp.payloadFooter_st.enfOfFrame0_u8 = EOF_BYTE_0_U8;
        resp.payloadFooter_st.enfOfFrame1_u8 = EOF_BYTE_1_U8;
        usbManager.write((const uint8_t *)&resp, sizeof(DAP_servo_config_st_t));

#ifdef ESPNOW_Enable
        wirelessComm.sendServoConfigResponseToBridge(resp);
#endif
      }
    }

    // 2. Warte auf Daten (max 2ms blockieren, falls Queue leer ist)
    if (xQueueReceive(s_unifiedTxQueue, &msg, pdMS_TO_TICKS(2)) == pdPASS) {
      // Schleife, um Pakete im Batch abzuarbeiten
      do {
        if (msg.type == TX_MSG_PEDAL_STATE) {
          PedalStatePackage_t &receivedState = msg.payload.pedalState;
          DapStateBasic_t basic_to_send = receivedState.basic_st;
          DapStateExtended_t extended_to_send = receivedState.extended_st;

          if (receivedState.sendBasicFlag_b) {
            basic_to_send.payloadFooter_st.checkSum_u16 =
                checksumCalculator_u16(
                    (uint8_t *)(&(basic_to_send.payloadHeader_st)),
                    sizeof(basic_to_send.payloadHeader_st) +
                        sizeof(basic_to_send.payloadPedalStateBasic_st));
            usbManager.write((const uint8_t *)&basic_to_send,
                             sizeof(DapStateBasic_t));
          }

          if (receivedState.sendExtendedFlag_b) {
            extended_to_send.payloadFooter_st.checkSum_u16 =
                checksumCalculator_u16(
                    (uint8_t *)(&(extended_to_send.payloadHeader_st)),
                    sizeof(extended_to_send.payloadHeader_st) +
                        sizeof(extended_to_send.payloadPedalStateExtended_st));
            usbManager.write((const uint8_t *)&extended_to_send,
                             sizeof(DapStateExtended_t));
          }
        } else if (msg.type == TX_MSG_CONFIG) {
          usbManager.write((const uint8_t *)&msg.payload.config,
                           sizeof(DapConfig_t));
          ActiveSerial->print("Return pedal config");
        }

        itemsProcessed++;
        if (itemsProcessed >= 60) {
          break; // Maximale Batch-Größe erreicht!
        }
      } while (xQueueReceive(s_unifiedTxQueue, &msg, 0) == pdPASS);
    }

    if (itemsProcessed >= 60) {
      // Watchdog-Feeder: CPU kurz abgeben, falls sehr viel los war
      vTaskDelay(pdMS_TO_TICKS(1));
    }

    usbManager.processTxBatch();
    taskYIELD(); // Force context switch to prevent Core 0 starvation

  } // <-- Ende der for(;;) Schleife
}

/**********************************************************************************************/

/**********************************************************************************************/
/*                                                                                            */
/*                         servo config handling */
/*                                                                                            */
/**********************************************************************************************/
void IRAM_ATTR_FLAG servoConfigHandlingTask(void *pvParameters) {
  DAP_servo_config_st received_servo_config;

  for (;;) {
    if (xQueueReceive(s_servoConfigRxQueue, &received_servo_config,
                      portMAX_DELAY) == pdPASS) {
      uint8_t validFields =
          received_servo_config.payloadServoConfig_st.numValidFields;
      if (validFields > 10)
        validFields = 10;

      if (validFields > 0 && stepper != nullptr) {
        ServoModbusCmd_t cmd = {};
        cmd.count_u8 = validFields;
        cmd.isWrite_b =
            (received_servo_config.payloadServoConfig_st.readWriteFlag == 1);
        for (uint8_t i = 0; i < cmd.count_u8; i++) {
          cmd.readAddresses[i] =
              received_servo_config.payloadServoConfig_st.registerAddresses[i];
          cmd.values[i] =
              received_servo_config.payloadServoConfig_st.registerValues[i];
        }
        stepper->scheduleServoModbusCmd(cmd);
      }
    }
  }
}

// OTA multitask
void otaUpdateTask(void *pvParameters) {
  uint16_t OTA_count = 0;
  unsigned long ota_debug_messaage_last = 0;
  bool message_out_b = false;

  for (;;) {
    if (ulTaskNotifyTake(pdTRUE, portMAX_DELAY) > 0) {

      if (OTA_count > 200) {
        message_out_b = true;
        OTA_count = 0;
      } else {
        OTA_count++;
      }

#if defined(OTA_update) || defined(OTA_update_ESP32)
      if (g_OTA_enable_b) {
        DapConfig_t ota_dap_config_st;
        global_dap_config_class.getConfig(&ota_dap_config_st, 50);
        if (message_out_b) {
          message_out_b = false;
          Serial1.println("OTA enable flag on");
        }
        if (g_OTA_status) {
#ifdef OTA_update_ESP32
          server.handleClient();
#endif
#ifdef OTA_update
          if (dap_action_ota_st.payloadOtaInfo_st.otaAction_u8 ==
                  OTA_ACTION_PLATFORMIO_DIRECT_UPLOAD ||
              dap_action_ota_st.payloadOtaInfo_st.otaAction_u8 ==
                  OTA_ACTION_FLASH_FROM_PIO ||
              dap_action_ota_st.payloadOtaInfo_st.otaAction_u8 ==
                  OTA_ACTION_FLASH_FROM_PLUGIN_OTA) {
            ActiveSerial->println(
                "Entering dedicated OTA mode... stopping hardware tasks.");
            // (Optional, aber empfohlen: Hier den Motor einmalig disablen,
            // damit das Pedal nicht unerwartet zuckt, während der Chip
            // blockiert ist)

            // Wir fangen das Programm in einer Endlosschleife.
            // KEINE Sensor- oder FFB-Logik wird ab hier mehr ausgeführt!
            while (true) {
              ArduinoOTA.handle();

              if (millis() - ota_debug_messaage_last > 1000) {
                ActiveSerial->println("Wait for ota update...");
                ota_debug_messaage_last = millis();
              }

              // LEBENSWICHTIG: Gibt dem FreeRTOS-Betriebssystem 10
              // Millisekunden Zeit, um die WLAN-Pakete vom PC fehlerfrei in
              // den Flash-Speicher zu schreiben.
              delay(10);
            }
          } else {
            // show ota error
            Buzzer.single_beep_tone(770, 100);
            pedalLED.setPixelColor(0, 0xff, 0x00, 0x00);
            pedalLED.show();
            delay(500);
            pedalLED.setPixelColor(0, 0x00, 0x00, 0x00);
            pedalLED.show();
            delay(500);
          }

#endif

        } else {
          if (dap_action_ota_st.payloadOtaInfo_st.otaAction_u8 ==
              OTA_ACTION_ESP_BOOT_INTO_DOWNLOAD_MODE) {
#ifdef ESPNow_S3
            ActiveSerial->println("Restart into Download mode");
            Buzzer.single_beep_tone(700, 100);
            pedalLED.setPixelColor(0, 0x00, 0xFF, 0xFF); // Cyan / Aqua
            pedalLED.show();
            wirelessComm.sendLogToBridge(
                "Pedal:%d restart into Download mode",
                ota_dap_config_st.payloadPedalConfig_st.pedalType_u8);
            delay(1000);
            REG_WRITE(RTC_CNTL_OPTION1_REG, RTC_CNTL_FORCE_DOWNLOAD_BOOT);
            ESP.restart();
#else
            ActiveSerial->println("Command not supported");
            delay(1000);
            ESP.restart();
#endif
          }
#ifdef OTA_update
          const char *otaHost = "pedal_ota";
          if (dap_action_ota_st.payloadOtaInfo_st.otaAction_u8 ==
              OTA_ACTION_FLASH_FROM_PLUGIN_OTA) {
            uint8_t targetRole = (dap_action_ota_st.payloadOtaInfo_st.deviceId_u8 <= PEDAL_ID_THROTTLE)
                                     ? dap_action_ota_st.payloadOtaInfo_st.deviceId_u8
                                     : ota_dap_config_st.payloadPedalConfig_st.pedalType_u8;
            otaHost = get_ota_hostname(targetRole);
          } else {
            otaHost = get_ota_hostname_pio();
          }
#else
          const char *otaHost = (dap_action_ota_st.payloadOtaInfo_st.otaAction_u8 == OTA_ACTION_FLASH_FROM_PLUGIN_OTA) ? "pedal" : "pedal_ota";
#endif
          ActiveSerial->printf("OTA mDNS address: %s.local (http://%s.local)\n", otaHost, otaHost);
#ifdef ESPNOW_Enable
          wirelessComm.sendLogToBridge("OTA mDNS address: %s.local (http://%s.local)", otaHost, otaHost);
          delay(100);
#endif
          esp_err_t result;
          ActiveSerial->println("de-initialize espnow");
          ActiveSerial->println("wait...");
#ifdef ESPNOW_Enable
          wirelessComm.sendLogToBridge("OTA enabled, de-initialize espnow");
          wirelessComm.sendLogToBridge("wait...");
          delay(1000);
          result = wirelessComm.deinit();
#else
          result = ESP_OK;
#endif
          // result = ESP_OK;
          delay(3000);
          if (result == ESP_OK) {
            g_OTA_status = true;
            // notify pedal task to stop movement
            uint8_t ota_event = 1;
            xQueueSend(s_systemControlQueue, &ota_event, (TickType_t)0);
            Buzzer.single_beep_tone(700, 100);
            delay(1000);
#ifdef OTA_update_ESP32
            ota_wifi_initialize(g_apHost_pc);
#endif
            pedalLED.setPixelColor(0, 0x00, 0x00, 0xff);
            pedalLED.show();
#ifdef OTA_update
            wifi_initialized(g_SSID, g_PASS);
            delay(2000);
            // initialize ota for platformIO or plugin upload
            if (dap_action_ota_st.payloadOtaInfo_st.otaAction_u8 ==
                OTA_ACTION_FLASH_FROM_PLUGIN_OTA) {
              ActiveSerial->println("OTA from plugin OTA");
              uint8_t targetRole = (dap_action_ota_st.payloadOtaInfo_st.deviceId_u8 <= PEDAL_ID_THROTTLE)
                                       ? dap_action_ota_st.payloadOtaInfo_st.deviceId_u8
                                       : ota_dap_config_st.payloadPedalConfig_st.pedalType_u8;
              ota_arduinoota_initialize(targetRole);
            } else {
              ActiveSerial->println("OTA from platformIO");
              ota_arduinoota_initialize_pio();
            }
#endif
            delay(3000);
          }
        }
      }

#endif
    }

    // force a context switch
    taskYIELD();
  }
}

#ifdef ESPNOW_Enable

void IRAM_ATTR_FLAG espNowCommunicationTaskTx(void *pvParameters) {
  FunctionProfiler profiler_espNow;
  profiler_espNow.setName("EspNow");

  uint Pairing_timeout = 20000;
  uint rudderPacketInterval = 2;
  uint joystickPacketInterval = 3;
  uint basicStateUpdateIntervalBase[3] = {8, 7, 6};
  uint extendStateUpdateInterval = 10;
  bool Pairing_timeout_status = false;
  bool building_dap_esppairing_lcl = false;
  unsigned long Pairing_state_start;
  unsigned long Pairing_state_last_sending;
  unsigned long Debugg_rudder_st_last = 0;
  unsigned long basic_state_update_last = 0;
  unsigned long extend_state_update_last = 0;
  unsigned long rudderPacketsUpdateLast = 0;
  unsigned long joystickPacketsUpdateLast = 0;
  uint32_t espNowTask_stackSizeIdx_u32 = 0;

  int error_count = 0;
  int print_count = 0;
  int ESPNow_no_device_count = 0;
  bool basic_state_send_b = false;
  bool extend_state_send_b = false;
  uint8_t error_out;

  for (;;) {
    if (ulTaskNotifyTake(pdTRUE, portMAX_DELAY) > 0) {
      bool packetSentThisCycle = false;

      DapConfig_t espnow_dap_config_st = {};
      if (!global_dap_config_class.getConfig(&espnow_dap_config_st, 50)) {
        espnow_dap_config_st.payloadPedalConfig_st.pedalType_u8 =
            s_localPedalType_u8;
      }

      // overwrite for debug pruposes
      // espnow_dap_config_st.payloadPedalConfig_st.pedalType_u8 =
      // PEDAL_ID_BRAKE;

      if (espnow_dap_config_st.payloadPedalConfig_st.pedalType_u8 ==
              PEDAL_ID_UNKNOWN ||
          espnow_dap_config_st.payloadPedalConfig_st.pedalType_u8 > 2) {
        if (s_localPedalType_u8 < 3) {
          espnow_dap_config_st.payloadPedalConfig_st.pedalType_u8 =
              s_localPedalType_u8;
        }
      }
      // basic state sendout interval
      uint basicStateUpdateInterval = 8;
      int pedalId = espnow_dap_config_st.payloadPedalConfig_st.pedalType_u8;
      if (pedalId < 3)
        basicStateUpdateInterval = basicStateUpdateIntervalBase[pedalId];
      if (millis() - basic_state_update_last > basicStateUpdateInterval) {
        basic_state_send_b = true;
        basic_state_update_last = millis();
      }

      // restart from espnow
      if (g_espNowRestart_b) {
        ActiveSerial->println("ESP restart by ESPnow request");
        wirelessComm.sendLogToBridge(
            "Pedal:%d restarted by request",
            espnow_dap_config_st.payloadPedalConfig_st.pedalType_u8);
        delay(2);
        ESP.restart();
      }
      // entend state send out interval
      if ((millis() - extend_state_update_last > extendStateUpdateInterval) &&
          (espnow_dap_config_st.payloadPedalConfig_st.debugFlags0_u8 &
           DEBUG_INFO_0_STATE_EXTENDED_INFO_STRUCT_U8)) {
        extend_state_send_b = true;
        extend_state_update_last = millis();
      }

      // activate profiler depending on pedal config
      if (espnow_dap_config_st.payloadPedalConfig_st.debugFlags0_u8 &
          DEBUG_INFO_0_CYCLE_TIMER_U8) {
        profiler_espNow.activate(true);
      } else {
        profiler_espNow.activate(false);
      }

      // start profiler 0, overall function
      profiler_espNow.start(0);

      if (!wirelessComm.isInitialStatusDone()) {
        if (g_OTA_enable_b == false) {
          wirelessComm.begin(loadMacAddressesFromEeprom());
        }

      } else {
#ifdef ESPNow_Pairing_function
#ifdef Hardware_Pairing_button
        if (digitalRead(PAIRING_GPIO_U8) == LOW) {
          g_hardwarePairingAction_b = true;
        }
#endif
        if (g_hardwarePairingAction_b || g_softwarePairingAction_b) {
          ActiveSerial->println("Pedal Pairing.....");
          delay(1000);
          Pairing_state_start = millis();
          Pairing_state_last_sending = millis();
          g_espNowPairingAction_b = true;
          building_dap_esppairing_lcl = true;
          g_softwarePairingAction_b = false;
          g_hardwarePairingAction_b = false;
        }
        if (g_espNowPairingAction_b) {
          unsigned long now = millis();
          // sending package
          if (building_dap_esppairing_lcl) {
            uint16_t crc = 0;
            building_dap_esppairing_lcl = false;
            dap_esppairing_lcl.payloadEspnowInfo_st.deviceId_u8 =
                espnow_dap_config_st.payloadPedalConfig_st.pedalType_u8;
            dap_esppairing_lcl.payloadHeader_st.payloadType_u8 =
                DAP_PAYLOAD_TYPE_ESPNOW_PAIRING_U8;
            dap_esppairing_lcl.payloadHeader_st.pedalTag_u8 =
                espnow_dap_config_st.payloadPedalConfig_st.pedalType_u8;
            dap_esppairing_lcl.payloadHeader_st.version_u8 =
                DAP_VERSION_CONFIG_U8;
            crc = checksumCalculator_u16(
                (uint8_t *)(&(dap_esppairing_lcl.payloadHeader_st)),
                sizeof(dap_esppairing_lcl.payloadHeader_st) +
                    sizeof(dap_esppairing_lcl.payloadEspnowInfo_st));
            dap_esppairing_lcl.payloadFooter_st.checkSum_u16 = crc;
          }
          if (now - Pairing_state_last_sending > 400) {
            Pairing_state_last_sending = now;
            ESPNow.send_message(g_broadcastMac_au8,
                                (uint8_t *)&dap_esppairing_lcl,
                                sizeof(dap_esppairing_lcl));
          }

          // timeout check
          if (now - Pairing_state_start > Pairing_timeout) {
            g_espNowPairingAction_b = false;
            ActiveSerial->print("Pedal: ");
            ActiveSerial->print(
                espnow_dap_config_st.payloadPedalConfig_st.pedalType_u8);
            ActiveSerial->println(" timeout.");
            Buzzer.single_beep_tone(700, 100);
            g_updatePairingToEeprom_b = false;
          }
        }
#endif

        profiler_espNow.start(1);

        // joystick value broadcast
        /*
        if((millis() - joystickPacketsUpdateLast)>joystickPacketInterval)
        {
          ESPNow_Joystick_Broadcast(joystickNormalizedToInt32);
          joystickPacketsUpdateLast=millis();
        }
        */

        profiler_espNow.end(1);

        profiler_espNow.start(2);

        // basic state packet send out
        if (basic_state_send_b &&
            (pedalId < 3 || pedalId == PEDAL_ID_UNKNOWN)) {

          // update pedal states
          DapStateBasic_t dap_state_basic_st_lcl;
          // initialize with zeros in case semaphore couldn't be aquired
          memset(&dap_state_basic_st_lcl, 0, sizeof(dap_state_basic_st_lcl));

          PedalStatePackage_t statePkg;
          if (s_espnowStateQueue != NULL &&
              xQueuePeek(s_espnowStateQueue, &statePkg, 0) == pdTRUE) {
            dap_state_basic_st_lcl = statePkg.basic_st;

            // FIX: Erzwinge den korrekten Tag, falls er im Main-Task noch 4
            // war!
            dap_state_basic_st_lcl.payloadHeader_st.pedalTag_u8 =
                espnow_dap_config_st.payloadPedalConfig_st.pedalType_u8;

            dap_state_basic_st_lcl.payloadFooter_st.checkSum_u16 =
                checksumCalculator_u16(
                    (uint8_t *)(&(dap_state_basic_st_lcl.payloadHeader_st)),
                    sizeof(dap_state_basic_st_lcl.payloadHeader_st) +
                        sizeof(
                            dap_state_basic_st_lcl.payloadPedalStateBasic_st));
            esp_err_t res =
                wirelessComm.sendBasicStateToBridge(dap_state_basic_st_lcl);

            // static uint32_t lastTxDiagTime = 0;
            // if (millis() - lastTxDiagTime > 3000) {
            //   lastTxDiagTime = millis();
            //   const uint8_t *hostMac = wirelessComm.getHostMac();
            //   ActiveSerial->printf(
            //       "[ESPNOW TX] Sent basic state to Bridge "
            //       "%02X:%02X:%02X:%02X:%02X:%02X, res=%s (ch=%d) [Sent:%u, "
            //       "Fail:%u, Err:%u, NoMem:%u, BusySkip:%u]\n",
            //       hostMac[0], hostMac[1], hostMac[2], hostMac[3], hostMac[4],
            //       hostMac[5], esp_err_to_name(res), wirelessComm.getChannel(),
            //       wirelessComm.getTxSuccessCount(),
            //       wirelessComm.getTxFailCount(), wirelessComm.getTxErrCount(),
            //       wirelessComm.getTxNoMemCount(), wirelessComm.getTxBusySkipCount());
            // }

            if (res == ESP_OK) {
              packetSentThisCycle = true;
            }
          }
          basic_state_send_b = false;
        }

        // Failure-only TX health: print only when there is no host MAC or
        // TX fail/err counts increased since the last check. Distinguishes
        // "not transmitting" from "transmitting but not ACKed" (wrong
        // channel / wrong host MAC) without flooding the log when healthy.
        {
          static uint32_t lastTxHealthCheck_u32 = 0;
          static uint32_t lastTxFail_u32 = 0;
          static uint32_t lastTxErr_u32 = 0;
          static uint32_t lastHeapLog_u32 = 0;
          if (!packetSentThisCycle && millis() - lastTxHealthCheck_u32 > 5000) {
            lastTxHealthCheck_u32 = millis();
            // Heap state, to tell a leak (free/min falling over the session)
            // from fragmentation (free fine, largest block small) - both make
            // esp_now_send() fail with ESP_ERR_ESPNOW_NO_MEM.
            uint32_t heapFree = esp_get_free_heap_size();
            uint32_t heapMin = esp_get_minimum_free_heap_size();
            uint32_t heapBlock =
                heap_caps_get_largest_free_block(MALLOC_CAP_8BIT);
            const uint8_t *hostMac = wirelessComm.getHostMac();
            bool hostMacEmpty = true;
            for (int i = 0; i < 6; i++) {
              if (hostMac[i] != 0) {
                hostMacEmpty = false;
                break;
              }
            }
            uint32_t txFail = wirelessComm.getTxFailCount();
            uint32_t txErr = wirelessComm.getTxErrCount();
            if (hostMacEmpty || txFail != lastTxFail_u32 ||
                txErr != lastTxErr_u32) {
              ActiveSerial->printf(
                  "[ESPNOW TX] Unhealthy: host=%02X:%02X:%02X:%02X:%02X:%02X%s "
                  "ch=%d role=%d Sent=%u Fail=%u(+%u) Err=%u(+%u) lastErr=%s "
                  "noMem=%u heap=%u min=%u blk=%u\n",
                  hostMac[0], hostMac[1], hostMac[2], hostMac[3], hostMac[4],
                  hostMac[5], hostMacEmpty ? " (EMPTY)" : "",
                  wirelessComm.getChannel(), pedalId,
                  wirelessComm.getTxSuccessCount(), txFail,
                  txFail - lastTxFail_u32, txErr, txErr - lastTxErr_u32,
                  wirelessComm.getLastTxErrName(),
                  wirelessComm.getTxNoMemCount(), heapFree, heapMin, heapBlock);
              wirelessComm.sendLogToBridge(
                  "Pedal:%d [ESPNOW TX] Unhealthy: ch=%d Sent=%u Fail=%u(+%u) "
                  "Err=%u(+%u) lastErr=%s noMem=%u rudderPartner=%u "
                  "peerAddFail=%u heap=%u min=%u blk=%u",
                  pedalId, wirelessComm.getChannel(),
                  wirelessComm.getTxSuccessCount(), txFail,
                  txFail - lastTxFail_u32, txErr, txErr - lastTxErr_u32,
                  wirelessComm.getLastTxErrName(),
                  wirelessComm.getTxNoMemCount(),
                  wirelessComm.getRudderPartnerId(),
                  wirelessComm.getRudderTxPeerAddFailCount(), heapFree,
                  heapMin, heapBlock);
              lastHeapLog_u32 = millis();
              packetSentThisCycle = true;
            } else if (millis() - lastHeapLog_u32 > 60000) {
              // healthy: heap once a minute, so a slow leak shows up in the
              // bridge log before sending starts to fail
              lastHeapLog_u32 = millis();
              wirelessComm.sendLogToBridge(
                  "Pedal:%d [HEAP] free=%u min=%u blk=%u Sent=%u", pedalId,
                  heapFree, heapMin, heapBlock,
                  wirelessComm.getTxSuccessCount());
              packetSentThisCycle = true;
            }
            lastTxFail_u32 = txFail;
            lastTxErr_u32 = txErr;
          }
        }

        profiler_espNow.end(2);

        profiler_espNow.start(3);

        if (extend_state_send_b &&
            (pedalId < 3 || pedalId == PEDAL_ID_UNKNOWN) &&
            !packetSentThisCycle) {
          // update pedal states
          DapStateExtended_t dap_state_extended_st_espNow;
          // initialize with zeros in case semaphore couldn't be aquired
          memset(&dap_state_extended_st_espNow, 0,
                 sizeof(dap_state_extended_st_espNow));

          PedalStatePackage_t statePkg;
          if (s_espnowStateQueue != NULL &&
              xQueuePeek(s_espnowStateQueue, &statePkg, 0) == pdTRUE) {
            dap_state_extended_st_espNow = statePkg.extended_st;

            // FIX: Erzwinge den korrekten Tag, falls er im Main-Task noch 4
            // war!
            dap_state_extended_st_espNow.payloadHeader_st.pedalTag_u8 =
                espnow_dap_config_st.payloadPedalConfig_st.pedalType_u8;

            dap_state_extended_st_espNow.payloadFooter_st.checkSum_u16 =
                checksumCalculator_u16(
                    (uint8_t *)(&(
                        dap_state_extended_st_espNow.payloadHeader_st)),
                    sizeof(dap_state_extended_st_espNow.payloadHeader_st) +
                        sizeof(dap_state_extended_st_espNow
                                   .payloadPedalStateExtended_st));
            esp_err_t res = wirelessComm.sendExtendedStateToBridge(
                dap_state_extended_st_espNow);
            if (res == ESP_OK) {
              packetSentThisCycle = true;
            }
          }
          extend_state_send_b = false;
        }

        profiler_espNow.end(3);

        // TEMP DIAGNOSTIC: g_espNowConfigRequest_b getting set (confirmed by
        // the pedal-side [DIAG] logs in WirelessCommunication_pedal.h) but
        // never reaching the send below would otherwise be a silent gap -
        // this closes it. Edge-triggered (static latch) so a stuck gate logs
        // once instead of spamming this hot loop. Remove once the root
        // cause is confirmed.
        static bool s_diagConfigReqGateBlockedLogged = false;
        if (g_espNowConfigRequest_b && !(pedalId < 3 || pedalId == PEDAL_ID_UNKNOWN)) {
          if (!s_diagConfigReqGateBlockedLogged) {
            s_diagConfigReqGateBlockedLogged = true;
            wirelessComm.sendLogToBridge(
                "[DIAG] ConfigReq set but BLOCKED by pedalId gate, pedalId=%d",
                (int)pedalId);
          }
        } else {
          s_diagConfigReqGateBlockedLogged = false;
        }

        if (g_espNowConfigRequest_b &&
            (pedalId < 3 || pedalId == PEDAL_ID_UNKNOWN)) {
          DapConfig_t *dap_config_st_local_ptr;
          dap_config_st_local_ptr = &espnow_dap_config_st;
          dap_config_st_local_ptr->payloadHeader_st.startOfFrame0_u8 =
              SOF_BYTE_0_U8;
          dap_config_st_local_ptr->payloadHeader_st.startOfFrame1_u8 =
              SOF_BYTE_1_U8;
          dap_config_st_local_ptr->payloadFooter_st.enfOfFrame0_u8 =
              EOF_BYTE_0_U8;
          dap_config_st_local_ptr->payloadFooter_st.enfOfFrame1_u8 =
              EOF_BYTE_1_U8;
          dap_config_st_local_ptr->payloadHeader_st.pedalTag_u8 =
              dap_config_st_local_ptr->payloadPedalConfig_st.pedalType_u8;

          uint16_t crc = 0;
          crc = checksumCalculator_u16(
              (uint8_t *)(&(espnow_dap_config_st.payloadHeader_st)),
              sizeof(espnow_dap_config_st.payloadHeader_st) +
                  sizeof(espnow_dap_config_st.payloadPedalConfig_st));
          dap_config_st_local_ptr->payloadFooter_st.checkSum_u16 = crc;
          esp_err_t echoRes =
              wirelessComm.sendConfigEchoToBridge(espnow_dap_config_st);
          g_espNowConfigRequest_b = false;
          vTaskDelay(pdMS_TO_TICKS(10));
          wirelessComm.sendLogToBridge(
              "Pedal:%d Config returned by user request, CRC:%d, send:%s",
              espnow_dap_config_st.payloadPedalConfig_st.pedalType_u8, crc,
              esp_err_to_name(echoRes));
        }

        if (g_espNowOtaEnable_b) {
          ActiveSerial->println("Get OTA command");
          g_OTA_enable_b = true;
          g_OTA_enable_start = true;
          g_espNowOtaEnable_b = false;
        }

        if (g_otaUpdateAction_b) {
          ActiveSerial->println("Starting Pedal OTA");
          buzzerBeepAction_b = true;
          g_espNowOtaEnable_b = false;
          g_otaUpdateAction_b = false;
// ActiveSerial->println("get basic wifi info");
// ActiveSerial->readBytes((char*)&dap_action_ota_st, sizeof(DapActionOta_t));
#ifdef OTA_update
          if (dap_action_ota_st.payloadHeader_st.payloadType_u8 ==
              DAP_PAYLOAD_TYPE_ACTION_OTA_U8) {
            g_SSID =
                new char[dap_action_ota_st.payloadOtaInfo_st.ssidLength_u8 +
                         1];
            g_PASS =
                new char[dap_action_ota_st.payloadOtaInfo_st.passLength_u8 +
                         1];
            memcpy(g_SSID, dap_action_ota_st.payloadOtaInfo_st.wifiSsid_au8,
                   dap_action_ota_st.payloadOtaInfo_st.ssidLength_u8);
            memcpy(g_PASS, dap_action_ota_st.payloadOtaInfo_st.wifiPass_au8,
                   dap_action_ota_st.payloadOtaInfo_st.passLength_u8);
            g_SSID[dap_action_ota_st.payloadOtaInfo_st.ssidLength_u8] = 0;
            g_PASS[dap_action_ota_st.payloadOtaInfo_st.passLength_u8] = 0;
            g_OTA_enable_b = true;
            g_OTA_enable_start = true;
          }
#else
          g_OTA_enable_b = true;
          g_OTA_enable_start = true;
#endif
        }

        static bool s_printEspnowInfoPending = false;
        if (g_printPedalInfo_b) {
          g_printPedalInfo_b = false;
          buzzerBeepAction_b = true;
          pedalInfoBuilder.BuildInfoString(
              espnow_dap_config_st.payloadPedalConfig_st.pedalType_u8,
              CONTROL_BOARD, loadcell->getBiasEstimate(),
              loadcell->getStandardDeviationEstimate(),
              ((float)stepper->getServosVoltage() / 10.0f),
              dap_calculationVariables_st.stepperPosMaxEndstop_i32,
              dap_calculationVariables_st.currentPedalPosition_u32);
          wirelessComm.sendLogToBridge("%s", pedalInfoBuilder.logString);
          ActiveSerial->println(pedalInfoBuilder.logString);
          pedalInfoBuilder.BuildESPNOWInfo(
              espnow_dap_config_st.payloadPedalConfig_st.pedalType_u8,
              wirelessComm.getRssiArray());
          s_printEspnowInfoPending = true;
        }

        if (s_printEspnowInfoPending) {
          wirelessComm.sendLogToBridge("%s", pedalInfoBuilder.logESPNOWString);
          ActiveSerial->println(pedalInfoBuilder.logESPNOWString);
          s_printEspnowInfoPending = false;
        }
        if (g_getRudderAction_b) {
          g_getRudderAction_b = false;
          Buzzer.single_beep_tone(700, 100);
        }
        if (g_getHeliRudderAction_b) {
          g_getHeliRudderAction_b = false;
          Buzzer.single_beep_tone(700, 100);
        }
        // report servo alarm changes in the bridge log
        if (stepper != NULL) {
          static uint16_t s_lastReportedServoAlarm_u16 = 0;
          uint16_t servoAlarm_u16 = stepper->servoAlarmCode_u16;
          if (servoAlarm_u16 != s_lastReportedServoAlarm_u16) {
            s_lastReportedServoAlarm_u16 = servoAlarm_u16;
            if (servoAlarm_u16 != 0) {
              wirelessComm.sendLogToBridge(
                  "Pedal:%d Servo alarm Er.%03X - %s",
                  espnow_dap_config_st.payloadPedalConfig_st.pedalType_u8,
                  servoAlarm_u16, decodeServoAlarmString(servoAlarm_u16));
            } else {
              wirelessComm.sendLogToBridge(
                  "Pedal:%d Servo alarm cleared",
                  espnow_dap_config_st.payloadPedalConfig_st.pedalType_u8);
            }
          }
        }
        if (g_espNowBootIntoDownloadMode_b) {
#ifdef ESPNow_S3
          ActiveSerial->println("Restart into Download mode");
          Buzzer.single_beep_tone(700, 100);
          pedalLED.setPixelColor(0, 0x00, 0xFF, 0xFF); // Cyan / Aqua
          pedalLED.show();
          wirelessComm.sendLogToBridge(
              "Pedal:%d restart into Download mode",
              espnow_dap_config_st.payloadPedalConfig_st.pedalType_u8);
          delay(1000);
          REG_WRITE(RTC_CNTL_OPTION1_REG, RTC_CNTL_FORCE_DOWNLOAD_BOOT);
          ESP.restart();
#else
          ActiveSerial->println("Command not supported");
          delay(1000);
#endif
          g_espNowBootIntoDownloadMode_b = false;
        }
        // send out rudder packet after rudder initialized
        if (millis() - rudderPacketsUpdateLast > rudderPacketInterval &&
            (pedalId < 3)) {
          if (dap_calculationVariables_st.rudderStatus_b ||
              dap_calculationVariables_st.helicopterRudderStatus_b) {
            // Rudder sync is the exact packet type that historically stalled
            // the WiFi TX FIFO under unicast (see the history note on
            // WirelessCommunicationPedal::sendTo()) - if the driver is still
            // busy with a prior send, skip building/sending this sample
            // entirely rather than queue it. Deliberately don't touch
            // rudderPacketsUpdateLast here, so the very next 2ms wake
            // retries immediately (with a fresh sample) once the driver is
            // free again, instead of waiting out a full stale interval.
            if (!packetSentThisCycle && !wirelessComm.shouldSkipRudderSyncForBusy()) {
              rudderPacketsUpdateLast = millis();
              DapRudder_t rudderTxLocal;
              memset(&rudderTxLocal, 0, sizeof(rudderTxLocal));
              rudderTxLocal.payloadRudderState_st.pedalPositionRatio_fl32 =
                  dap_calculationVariables_st.currentPedalPositionRatio_fl32;
              rudderTxLocal.payloadRudderState_st.pedalPosition_u16 =
                  dap_calculationVariables_st.currentPedalPosition_u32;
              rudderTxLocal.payloadRudderState_st.pedalForce_N_fl32 =
                  dap_calculationVariables_st.currentPedalForce_N_fl32;
              rudderTxLocal.payloadRudderState_st.sendTimestamp_ms = millis();
              rudderTxLocal.payloadRudderState_st.echoTimestamp_ms =
                  g_lastPartnerTimestamp_ms;
              rudderTxLocal.payloadHeader_st.payloadType_u8 =
                  DAP_PAYLOAD_TYPE_ESPNOW_RUDDER_U8;
              rudderTxLocal.payloadHeader_st.pedalTag_u8 =
                  espnow_dap_config_st.payloadPedalConfig_st.pedalType_u8;
              rudderTxLocal.payloadHeader_st.version_u8 = DAP_VERSION_CONFIG_U8;
              rudderTxLocal.payloadFooter_st.checkSum_u16 =
                  checksumCalculator_u16(
                      (uint8_t *)(&(rudderTxLocal.payloadHeader_st)),
                      sizeof(rudderTxLocal.payloadHeader_st) +
                          sizeof(rudderTxLocal.payloadRudderState_st));
              // Unicasts to whichever sibling handleActionsPacket resolved
              // as our rudder partner (see resolveRudderPartnerId()); safe
              // no-op if no partner is currently resolved.
              esp_err_t res = wirelessComm.sendRudderSync(rudderTxLocal);
              if (res == ESP_OK) {
                packetSentThisCycle = true;
              }
            }
            if (g_espNowRudderUpdate_b &&
                millis() - g_lastRudderEchoOk_ms < RUDDER_SYNC_TIMEOUT_MS) {
              const DapRudder_t &rudderRx = wirelessComm.getRudderRx();
              dap_calculationVariables_st.syncPedalPosition_u32 =
                  rudderRx.payloadRudderState_st.pedalPosition_u16;
              dap_calculationVariables_st.syncPedalPositionRatio_fl32 =
                  rudderRx.payloadRudderState_st.pedalPositionRatio_fl32;
              dap_calculationVariables_st.syncPedalForce_N_fl32 =
                  rudderRx.payloadRudderState_st.pedalForce_N_fl32;
              g_espNowRudderUpdate_b = false;
            }
            // No sync from the partner pedal (never received, partner off,
            // version mismatch, MAC unknown, radio trouble): mark the
            // partner data invalid. The rudder model then decouples and
            // the pedal behaves like a single pedal with centering spring.
            // Without this, the initial/last partner position stayed
            // "valid" forever and the coupling pulled the pedal towards a
            // phantom partner (e.g. 0 = released -> this pedal driven deep,
            // little travel left). rudderSyncDelay_ms = 255 tells the
            // plugin that the sync is missing.
            // Same when only one direction works (partner does not echo our
            // packets): both pedals must decouple, otherwise this pedal
            // fights a partner that does not follow and feels very stiff.
            g_espNowRudderUpdate_b = false;
            if (millis() - g_lastRudderSyncRx_ms > RUDDER_SYNC_TIMEOUT_MS ||
                millis() - g_lastRudderEchoOk_ms > RUDDER_SYNC_TIMEOUT_MS) {
              dap_calculationVariables_st.syncPedalPositionRatio_fl32 = -1.0f;
              dap_calculationVariables_st.syncPedalForce_N_fl32 = 0.0f;
              g_currentSyncDelay_ms = RUDDER_SYNC_LOST_DELAY_MS;
            }
          } else {
            rudderPacketsUpdateLast = millis();
          }

          // TEMP DIAGNOSTIC: rudder sync is the newest unicast-specific
          // logic (partner resolution + busy-skip) and the exact packet
          // type/cadence that historically stalled this repo's earlier
          // unicast attempt - this tells apart "partner never resolved" vs
          // "stuck busy every attempt" vs "sends fine but never gets
          // accepted on the other end" without needing hardware access to
          // guess. Rate-limited to every 2s (rudder fires every 2ms, so an
          // unconditional log here would flood the link). Remove once
          // rudder sync is confirmed working again.
#ifdef WIRELESS_DEBUG_INFO
          static uint32_t s_lastRudderDiagLogTime = 0;
          if ((dap_calculationVariables_st.rudderStatus_b ||
               dap_calculationVariables_st.helicopterRudderStatus_b) &&
              millis() - s_lastRudderDiagLogTime > 2000) {
            s_lastRudderDiagLogTime = millis();
            wirelessComm.sendLogToBridge(
                "[DIAG] Rudder: partner=%u TxOk=%u TxSkipNoPartner=%u "
                "TxSkipBusy=%u RxAccepted=%u RxRejected=%u",
                wirelessComm.getRudderPartnerId(), wirelessComm.getRudderTxOkCount(),
                wirelessComm.getRudderTxSkipNoPartnerCount(),
                wirelessComm.getRudderTxSkipBusyCount(),
                wirelessComm.getRudderRxAcceptedCount(),
                wirelessComm.getRudderRxRejectedCount());
          }
#endif
        }

        // Periodically broadcast a 4-byte RSSI probe so sibling pedals update
        // their peer RSSI table even when Rudder sync is disabled.
        if (pedalId < 3 && !packetSentThisCycle) {
          static constexpr uint32_t kRssiProbeIntervalMs = 60000;
          static bool s_rssiProbeInit_b = false;
          static uint32_t s_lastRssiProbeMs = 0;
          uint32_t nowMs = millis();
          if (!s_rssiProbeInit_b) {
            s_rssiProbeInit_b = true;
            // Stagger first probe shortly after boot: 3s, 4s, 5s
            uint32_t firstDelayMs = 3000U + (uint32_t)pedalId * 1000U;
            s_lastRssiProbeMs = nowMs - (kRssiProbeIntervalMs - firstDelayMs);
          }
          if ((uint32_t)(nowMs - s_lastRssiProbeMs) >= kRssiProbeIntervalMs) {
            if (wirelessComm.sendRssiProbeBroadcast() == ESP_OK) {
              s_lastRssiProbeMs = nowMs;
              packetSentThisCycle = true;
            }
          }
        }

#ifdef WIRELESS_DEBUG_INFO
        // TEMP DIAGNOSTIC: wireless link status every 5s, see printDiag().
        static uint32_t s_lastLinkDiagLogTime = 0;
        if (millis() - s_lastLinkDiagLogTime > 5000) {
          s_lastLinkDiagLogTime = millis();
          wirelessComm.printDiag(
              espnow_dap_config_st.payloadPedalConfig_st.pedalType_u8);
        }

        // Periodic diagnostic telemetry: Report RF health and heap to SimHub
        // every 60s
        static uint32_t s_lastEspnowDiagLogTime = 0;
        if (millis() - s_lastEspnowDiagLogTime > 60000) {
          s_lastEspnowDiagLogTime = millis();
          uint32_t freeHeap = esp_get_free_heap_size();
          uint32_t minHeap = esp_get_minimum_free_heap_size();
          uint32_t largestBlock =
              heap_caps_get_largest_free_block(MALLOC_CAP_8BIT);
          // Printed locally too (not just sent wirelessly) since once
          // ESP-NOW is failing, sendLogToBridge() can't reach the bridge
          // either - the local serial log is the only place this is
          // guaranteed to show up.
          ActiveSerial->printf(
              "Pedal:%d Diag: Heap=%u MinHeap=%u LargestFreeBlock=%u TxFail=%u "
              "TxErr=%u TxNoMem=%u TxBusySkip=%u RTT=%u\n",
              espnow_dap_config_st.payloadPedalConfig_st.pedalType_u8, freeHeap,
              minHeap, largestBlock, wirelessComm.getTxFailCount(),
              wirelessComm.getTxErrCount(), wirelessComm.getTxNoMemCount(),
              wirelessComm.getTxBusySkipCount(),
              (uint32_t)g_currentSyncDelay_ms * 2);
          wirelessComm.sendLogToBridge(
              "Pedal:%d Diag: Heap=%u MinHeap=%u LargestFreeBlock=%u TxFail=%u "
              "TxErr=%u TxNoMem=%u TxBusySkip=%u RTT=%u",
              espnow_dap_config_st.payloadPedalConfig_st.pedalType_u8, freeHeap,
              minHeap, largestBlock, wirelessComm.getTxFailCount(),
              wirelessComm.getTxErrCount(), wirelessComm.getTxNoMemCount(),
              wirelessComm.getTxBusySkipCount(),
              (uint32_t)g_currentSyncDelay_ms * 2);
        }
#endif
      }

#ifdef ESPNow_debugg_rudder_st
      if (print_count > 1000) {
        if (dap_calculationVariables_st.rudderStatus_b) {
          ActiveSerial->print("Pedal:");
          ActiveSerial->print(
              espnow_dap_config_st.payloadPedalConfig_st.pedalType_u8);
          ActiveSerial->print(", Send %: ");
          ActiveSerial->print(g_dapRudderSending_st.payloadRudderState_st
                                  .pedalPositionRatio_fl32);
          ActiveSerial->print(", Recieve %:");
          ActiveSerial->print(g_dapRudderReceiving_st.payloadRudderState_st
                                  .pedalPositionRatio_fl32);
          ActiveSerial->print(", Send Position: ");
          ActiveSerial->print(
              dap_calculationVariables_st.currentPedalPosition_u32);
          ActiveSerial->print(", % in cal: ");
          ActiveSerial->print(
              dap_calculationVariables_st.currentPedalPositionRatio_fl32);
          ActiveSerial->print(", min cal: ");
          ActiveSerial->print(
              dap_calculationVariables_st.stepperPosMinDefault_i32);
          ActiveSerial->print(", max cal: ");
          ActiveSerial->print(
              dap_calculationVariables_st.stepperPosMaxDefault_i32);
          ActiveSerial->print(", range in cal: ");
          ActiveSerial->println(
              dap_calculationVariables_st.stepperPosRangeDefault_fl32);
        }

        // Debugg_rudder_st_last=nowg_rudder_st;
        // ActiveSerial->println(dap_calculationVariables_st.currentPedalPosition_u32);

        print_count = 0;
      } else {
        print_count++;
      }

#endif
    }

    profiler_espNow.end(0);

    // print profiler results
    profiler_espNow.report();

    // Yield 1 tick to prevent Core 0 starvation and allow Wi-Fi driver to flush
    // descriptors
    vTaskDelay(pdMS_TO_TICKS(1));
  }
}
#endif

void miscTask(void *pvParameters) {
  static DapConfig_t misc_dap_config_st;
  // for the task no need complete asap, ex buzzer, led
  for (;;) {
    global_dap_config_class.getConfig(&misc_dap_config_st, 500);

#ifdef ESPNOW_Enable
    wirelessComm.pollWirelessDiscoveryAndRecovery();
#endif

    // No servo connected: periodically report to Serial (so late-attached USB
    // serial monitors see it) and, if unpaired, broadcast over ESP-NOW across
    // channels so the Bridge Log Monitor reports it too. Runs in miscTask
    // alongside pollWirelessDiscoveryAndRecovery() so channel switching never
    // races across tasks.
    {
      static uint32_t s_lastNoServoLog_ms = millis();
      static bool s_wasWaitingForServo_b = false;
      if (stepper != NULL) {
        if (!stepper->servoFound_b) {
          s_wasWaitingForServo_b = true;
          uint32_t now_ms = millis();
          if (now_ms - s_lastNoServoLog_ms >= 10000) {
            s_lastNoServoLog_ms = now_ms;
            if (ActiveSerial) {
              ActiveSerial->println("No servo found. Waiting for the servo...");
            }
#ifdef ESPNOW_Enable
            if (!wirelessComm.hasHostMac()) {
              sendEspNowAlertLogMessage("No servo found. Waiting for the servo...");
            }
#endif
          }
        } else if (s_wasWaitingForServo_b) {
          s_wasWaitingForServo_b = false;
#ifdef ESPNOW_Enable
          if (!wirelessComm.hasHostMac()) {
            sendEspNowAlertLogMessage("Servo found -> continuing pedal startup");
          }
#endif
        }
      }
    }

    // Triple long-press physical BOOT button (GPIO 0):
    // 1/3: 880Hz 1 beep | 2/3: 1100Hz 1 beep | 3/3: 1500Hz 2 beeps & clear pairing (15s window after release)
    static uint32_t bootBtnDownSince_ms = 0;
    static uint32_t bootLastRelease_ms = 0;
    static bool bootHoldCounted_b = false;
    static uint8_t bootHoldCount_u8 = 0;
    static bool bootClearSkipExtraBeep_b = false;
    uint32_t bootNow_ms = millis();
    if (bootNow_ms > 3000 && digitalRead(0) == LOW) {
      if (bootBtnDownSince_ms == 0) {
        bootBtnDownSince_ms = bootNow_ms;
        bootHoldCounted_b = false;
      } else if (!bootHoldCounted_b &&
                 bootNow_ms - bootBtnDownSince_ms >= 3000) {
        bootHoldCounted_b = true;
        bootHoldCount_u8++;
        bootLastRelease_ms = bootNow_ms;
        if (bootHoldCount_u8 == 1) {
          ActiveSerial->println("[PAIR] BOOT hold 3s (1/3)");
          Buzzer.single_beep_tone(880, 120);
#ifdef USING_LED
          pedalLED.setPixelColor(0, 0xFF, 0xFF, 0xFF);
          pedalLED.show();
          delay(120);
          pedalLED.setPixelColor(0, 0x00, 0x00, 0x00);
          pedalLED.show();
#endif
        } else if (bootHoldCount_u8 == 2) {
          ActiveSerial->println("[PAIR] BOOT hold 3s (2/3)");
          Buzzer.single_beep_tone(1100, 120);
#ifdef USING_LED
          pedalLED.setPixelColor(0, 0xFF, 0xFF, 0xFF);
          pedalLED.show();
          delay(120);
          pedalLED.setPixelColor(0, 0x00, 0x00, 0x00);
          pedalLED.show();
#endif
        } else {
          bootHoldCount_u8 = 0;
          ActiveSerial->println("[PAIR] BOOT hold 3s x3 -> clearing pairing / assignment...");
          Buzzer.single_beep_tone(1500, 180);
#ifdef USING_LED
          pedalLED.setPixelColor(0, 0xFF, 0xFF, 0xFF);
          pedalLED.show();
          delay(150);
          pedalLED.setPixelColor(0, 0x00, 0x00, 0x00);
          pedalLED.show();
#else
          delay(150);
#endif
          Buzzer.single_beep_tone(1500, 180);
#ifdef USING_LED
          pedalLED.setPixelColor(0, 0xFF, 0xFF, 0xFF);
          pedalLED.show();
          delay(150);
          pedalLED.setPixelColor(0, 0x00, 0x00, 0x00);
          pedalLED.show();
#endif
          bootClearSkipExtraBeep_b = true;
          g_assignmentClear_b = true;
        }
      }
    } else {
      if (bootHoldCounted_b) {
        // Measure the 15s window starting when the button is released
        bootLastRelease_ms = bootNow_ms;
      }
      bootBtnDownSince_ms = 0;
      bootHoldCounted_b = false;
      if (bootHoldCount_u8 > 0 && bootNow_ms - bootLastRelease_ms > 15000) {
        bootHoldCount_u8 = 0;
      }
    }

#ifdef ESPNOW_Enable
    // Must run BEFORE g_assignmentUpdate_b (which calls ESP.restart())
    if (g_saveMacTableDeferred_b) {
      DapMacAddresses_t macCfg = wirelessComm.buildCurrentMacConfig();
      storeMacAddressesToEeprom(macCfg);
      g_saveMacTableDeferred_b = false;
      ActiveSerial->printf(
          "[PAIR] Saved full MAC table & ch=%u to EEPROM\n",
          macCfg.payloadMacAddresses_st.wifiChannel_u8);
    }

    if (g_saveWifiChannelDeferred_b) {
      saveWifiChannelToEeprom(wirelessComm.getChannel());
      g_saveWifiChannelDeferred_b = false;
      ActiveSerial->printf("Saved Wi-Fi channel %d to EEPROM\n",
                           wirelessComm.getChannel());
    }
#endif

    // Assignment clear/update persistence (enabled with or without ESP-NOW)
    if (g_assignmentClear_b) {
      g_assignmentClear_b = false;
      ActiveSerial->println("Processing CLEAR_ASSIGNMENT in miscTask...");
      DapMacAddresses_t emptyMac = loadMacAddressesFromEeprom();
      memset(emptyMac.payloadMacAddresses_st.macAddress_aau8, 0,
             sizeof(emptyMac.payloadMacAddresses_st.macAddress_aau8));
      emptyMac.payloadMacAddresses_st.ownNodeType_u8 = PEDAL_ID_UNKNOWN;
      storeMacAddressesToEeprom(emptyMac);

      DapConfig_t myCfg;
      if (!global_dap_config_class.getConfig(&myCfg, 500) ||
          !isPedalConfigPlausible(myCfg)) {
        myCfg.initializeDefaults();
      }
      myCfg.payloadPedalConfig_st.pedalType_u8 = PEDAL_ID_UNKNOWN;
      myCfg.payloadHeader_st.storeToEeprom_u8 = 0;
      uint16_t newCrc = checksumCalculator_u16(
          (uint8_t *)(&(myCfg.payloadHeader_st)),
          sizeof(myCfg.payloadHeader_st) + sizeof(myCfg.payloadPedalConfig_st));
      myCfg.payloadFooter_st.checkSum_u16 = newCrc;
      global_dap_config_class.setConfig(myCfg);
      global_dap_config_class.storeConfigToEeprom();
      s_localPedalType_u8 = PEDAL_ID_UNKNOWN;
      if (!bootClearSkipExtraBeep_b) {
        Buzzer.single_beep_tone(1000, 100);
      }
      bootClearSkipExtraBeep_b = false;
      delay(300);
      ESP.restart();
    }

    if (g_assignmentUpdate_b) {
      g_assignmentUpdate_b = false;
      ActiveSerial->printf(
          "Processing SET_ASSIGNMENT to role %d in miscTask...\n",
          g_newAssignedRole_u8);
      DapConfig_t myCfg;
      if (!global_dap_config_class.getConfig(&myCfg, 500) ||
          !isPedalConfigPlausible(myCfg)) {
        myCfg.initializeDefaults();
      }
      myCfg.payloadPedalConfig_st.pedalType_u8 = g_newAssignedRole_u8;
      myCfg.payloadHeader_st.storeToEeprom_u8 = 0;
      uint16_t newCrc = checksumCalculator_u16(
          (uint8_t *)(&(myCfg.payloadHeader_st)),
          sizeof(myCfg.payloadHeader_st) + sizeof(myCfg.payloadPedalConfig_st));
      myCfg.payloadFooter_st.checkSum_u16 = newCrc;
      global_dap_config_class.setConfig(myCfg);
      global_dap_config_class.storeConfigToEeprom();
      s_localPedalType_u8 = g_newAssignedRole_u8;
      Buzzer.single_beep_tone(1500, 100);
      delay(300);
      ESP.restart();
    }

#ifdef ESPNOW_Enable
    if (g_configUpdateBuzzer_b) {
      Buzzer.single_beep_tone(700, 50);
      g_configUpdateBuzzer_b = false;
    }
    if (buzzerBeepAction_b) {
      Buzzer.single_beep_tone(700, 50);
      buzzerBeepAction_b = false;
    }
#endif
    delay(50);
  }
}
