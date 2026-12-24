#pragma once
#include <Arduino.h>
#include <stdint.h>

// #include <task.h>

#define PI_FL32 3.1415926535897932384626433832795f
#define DEG_TO_RAD_FL32 0.017453292519943295769236907684886f
#define RAD_TO_DEG_FL32 57.295779513082320876798154814105f

/********************************************************************/
/*                      Select the PCB      */
/********************************************************************/
#ifndef PCB_VERSION
// #define PCB_VERSION 1 // V1 for regular ESP32
// #define PCB_VERSION 2 // V1 for ESP32 S2 mini
#define PCB_VERSION 3 // V3 for regular ESP32
// #define PCB_VERSION 4 // speedcrafter PCB V1.3
// #define PCB_VERSION 5 // speedcrafter PCB V1.4
// #define PCB_VERSION 6 // V1 for ESP32 S3
// #define PCB_VERSION 15 // V8 for ESP32-S3-Zero
#endif

/********************************************************************/
/*                      Other defines       */
/********************************************************************/

// target cycle time for pedal update task, to get constant cycle times,
// required for FIR filtering
#define DAP_MICROSECONDS_PER_SECOND_U32 1000000U

// 15kHz
// #define ADC_SAMPLE_RATE ADS1256_DRATE_15000SPS
// #define PUT_TARGET_CYCLE_TIME_IN_US DAP_MICROSECONDS_PER_SECOND / 15000

// 7.5kHz
// #define ADC_SAMPLE_RATE ADS1256_DRATE_7500SPS
// #define PUT_TARGET_CYCLE_TIME_IN_US DAP_MICROSECONDS_PER_SECOND / 7500

// 3.75kHz
// #define ADC_SAMPLE_RATE ADS1256_DRATE_3750SPS
// #define PUT_TARGET_CYCLE_TIME_IN_US DAP_MICROSECONDS_PER_SECOND / 3750

// 2.0kHz
#define ADC_SAMPLE_RATE_U32 ADS1256_DRATE_2000SPS
#define PUT_TARGET_CYCLE_TIME_IN_US_U32                                        \
  (DAP_MICROSECONDS_PER_SECOND_U32 / 2000U)

// #define PUT_TARGET_CYCLE_TIME_IN_US 300

// 1.0kHz
// #define ADC_SAMPLE_RATE ADS1256_DRATE_1000SPS
// #define PUT_TARGET_CYCLE_TIME_IN_US DAP_MICROSECONDS_PER_SECOND / 1000

#define SERVO_MAX_VOLTAGE_IN_V_36V 38.0f
#define SERVO_MAX_VOLTAGE_IN_V_48V 50.0f
// Pr7.32 while the internal bleeder is off (regen mode "hardware brake resistor
// circuit only"): above the hardware circuit's clamp level, so the servo leaves the
// regen energy to the circuit
#define INTERNAL_BLEEDER_OFF_THRESHOLD_V 60.0f

/********************************************************************/
/*                      Loadcell defines                            */
/********************************************************************/
#define LOADCELL_WEIGHT_RATING_KG 300.0f
#define LOADCELL_EXCITATION_V 5.0f
#define LOADCELL_SENSITIVITY_MV_V 2.0f

/********************************************************************/
/*                      Motor defines                            */
/********************************************************************/
// #define MOTOR_INVERT_MOTOR_DIR false
static const uint32_t s_maximumStepperRpm_u32 = 4000;
static const uint32_t s_secondsPerMinute_u32 = 60;
#define MAXIMUM_STEPPER_SPEED_U32                                              \
  (uint32_t)MAX_SPEED_IN_HZ // 100000//  max steps per second, see
                            // https://github.com/gin66/FastAccelStepper
// sled speed for repositioning after a config change or a rudder mode change
#define SLOW_REPOSITION_SPEED_MM_PER_S_FL32 25.0f

/********************************************************************/
/*                      PIN defines                                 */
/********************************************************************/
// Servo UART options per board:
// ISV57_UART_INVERTED      the servo RX is wired directly to the ESP32 TX, the
//                          UART runs inverted (TX idles LOW). Without it the
//                          board has an inverting RS232 transceiver (TX idles
//                          HIGH).
// The servo TX is driven at its idle level at all times on every board
// (ISV57_UART_KEEP_TX_IDLE, set for all boards below the board list):
// - inverted boards (servo wired directly) idle LOW: 0 V cannot back-feed an
//   unpowered servo (the back-feed came from TX driven HIGH there)
// - boards with an RS232 transceiver (MAX3232 / SP3232 / RS232 module) idle
//   HIGH into the transceiver, which decouples the servo. A released TX left
//   the transceiver input floating: undefined output / permanent break, the
//   servo powered up into alarm, and the input may oscillate (load on 3.3 V,
//   noise on the board).

// initial version of dev PCB for regular ESP32
#if PCB_VERSION == 1
// ADC defines
#define PIN_DRDY_U8 17 // 17 --> DRDY
#define PIN_RST_U8 16  // X --> X
#define PIN_SCK_U8 18  // 18 -->SCLK
#define PIN_MISO_U8 19 // 19 --> DOUT
#define PIN_MOSI_U8 23 // 23 --> DIN
#define PIN_CS_U8 5    // 5 --> CS

// stepper pins
#define DIR_PIN_STEPPER_U8 0
#define STEP_PIN_STEPPER_U8 4

// #define USB_JOYSTICK
#define RUN_IN_CACHE
#endif

// initial version of dev PCB for ESP32 S2 mini
#if PCB_VERSION == 2
// ADC defines
#define PIN_DRDY_U8 37 // 37 --> DRDY
#define PIN_RST_U8 16  // X --> X
#define PIN_SCK_U8 18  // 18 -->SCLK
#define PIN_MISO_U8 35 // 35 --> DOUT
#define PIN_MOSI_U8 33 // 33 --> DIN
#define PIN_CS_U8 39   // 39 --> CS

// stepper pins
#define DIR_PIN_STEPPER_U8 8
#define STEP_PIN_STEPPER_U8 9

#define USB_JOYSTICK
#define RUN_IN_CACHE
#endif

// V3 version of dev PCB for regular ESP32
#if PCB_VERSION == 3
// ADC defines
#define PIN_DRDY_U8 19 // 19 --> DRDY
#define PIN_RST_U8 15  // X --> X
#define PIN_SCK_U8 16  // 16 -->SCLK
#define PIN_MISO_U8 18 // 18 --> DOUT
#define PIN_MOSI_U8 17 // 17 --> DIN
#define PIN_CS_U8 21   // 21 --> CS

// stepper pins
#define DIR_PIN_STEPPER_U8 22
#define STEP_PIN_STEPPER_U8 23
// analog output pin
#define DAC_OUTPUT_PIN_U8 25
// I2Cpins
#define I2C_SDA 32
#define I2C_SCL 33

#define ISV57_TXPIN 27 // 17
#define ISV57_RXPIN 26 // 16
#define ISV57_UART_INVERTED // servo RX wired directly: UART inverted, TX idles LOW
// pedal assignment
//  #define PEDAL_ASSIGNMENT
//  #define CFG1 15
//  #define CFG2 12
// #define Using_analog_output
// #define Using_I2C_Sync
#define ESPNOW_Enable
#define ESPNow_ESP32
// #define I2C_slave_address 0x15
// #define USB_JOYSTICK
// #define ESPNow_Pairing_function
// #define Pairing_GPIO 13
// #define ESPNow_debugg_rudder_st
#define OTA_update
// #define BRAKE_RESISTOR_PIN 13
// #define OTA_update_ESP32
#define RUN_IN_CACHE
#endif

// speedcrafter PCB V1.3
#if PCB_VERSION == 4
// ADC defines
#define PIN_DRDY_U8 27 // 19 --> DRDY
#define PIN_RST_U8 5   // X --> X
#define PIN_SCK_U8 14  // 16 -->SCLK
#define PIN_MISO_U8 12 // 18 --> DOUT
#define PIN_MOSI_U8 13 // 17 --> DIN
#define PIN_CS_U8 15   // 21 --> CS

// stepper pins
#define DIR_PIN_STEPPER_U8 32
#define STEP_PIN_STEPPER_U8 33

#define ISV57_TXPIN 27 // 17
#define ISV57_RXPIN 26 // 16
#define ISV57_UART_INVERTED // servo RX wired directly: UART inverted, TX idles LOW

// #define USB_JOYSTICK

// #define Pairing_GPIO 0
// #define ESPNow_Pairing_function
#define ESPNow_ESP32
#define RUN_IN_CACHE
#endif

// Speedcrafters PCB V1.4
#if PCB_VERSION == 5
// ADC defines
#define PIN_DRDY_U8 19 // 19 --> DRDY
#define PIN_RST_U8 34  // X --> X
#define PIN_SCK_U8 15  // 16 -->SCLK
#define PIN_MISO_U8 18 // 18 --> DOUT
#define PIN_MOSI_U8 13 // 17 --> DIN
#define PIN_CS_U8 21   // 21 --> CS

// stepper pins
#define DIR_PIN_STEPPER_U8 22
#define STEP_PIN_STEPPER_U8 23

#define ISV57_TXPIN 26 // 17
#define ISV57_RXPIN 27 // 16
#define ISV57_UART_INVERTED // servo RX wired directly: UART inverted, TX idles LOW
#define ESPNOW_Enable
// #define USB_JOYSTICK
#define PAIRING_GPIO_U8 0
// #define ESPNow_Pairing_function
#define ESPNow_ESP32
#define OTA_update
#define RUN_IN_CACHE
#endif

// V4 version of dev PCB for ESP32 S3
// flash instructions, see https://hutscape.com/tutorials/hello-arduino-esp32s3
// 1. ESP32S3 Dev Module
// 2. USB CDC On Boot Enabled
#if PCB_VERSION == 6
// ADC defines
#define PIN_DRDY_U8 15 // 19// 19 --> DRDY
#define PIN_RST_U8 6   // X --> X
#define PIN_SCK_U8 16  // 16 // 16 -->SCLK
#define PIN_MISO_U8 18 // 18 --> DOUT
#define PIN_MOSI_U8 17 // 17 --> DIN
#define PIN_CS_U8 7    // 21 // 21 --> CS

// stepper pins
#define DIR_PIN_STEPPER_U8 37  // 22
#define STEP_PIN_STEPPER_U8 38 // 23

// analog output pin
// #define D_O 25
// MCP4725 SDA SCL
#define MCP_SDA_U8 48
#define MCP_SCL_U8 47

#define ISV57_TXPIN 10 // 27 //17
#define ISV57_RXPIN 9  // 26 // 16
#define ISV57_UART_INVERTED // servo RX wired directly: UART inverted, TX idles LOW

// #define Using_analog_output_ESP32_S3

#define USB_JOYSTICK
#define ESPNOW_Enable
#define ESPNow_S3
// #define ESPNow_Pairing_function
// #define Pairing_GPIO 0
#define OTA_update
#define CONTROLLER_SPECIFIC_VIDPID
#define BAUDRATE3M
#define PEDAL_SOFTWARE_ASSIGNMENT
#define USE_CDC_INSTEAD_OF_UART // serial over native USB (TinyUSB CDC), like V7/V8
#endif

// For Gilphilbert PCBA design
// flash instructions, see https://hutscape.com/tutorials/hello-arduino-esp32s3
// 1. USB CDC On Boot Enabled
#if PCB_VERSION == 7
// ADC defines
#define PIN_DRDY_U8 15 // 19// 19 --> DRDY
#define PIN_RST_U8 6   // X --> X
#define PIN_SCK_U8 16  // 16 // 16 -->SCLK
#define PIN_MISO_U8 18 // 18 --> DOUT
#define PIN_MOSI_U8 17 // 17 --> DIN
#define PIN_CS_U8 7    // 21 // 21 --> CS

// stepper pins
#define DIR_PIN_STEPPER_U8 37  // 22
#define STEP_PIN_STEPPER_U8 38 // 23

// analog output pin
// #define D_O 25
// MCP4725 SDA SCL
#define MCP_SDA_U8 5
#define MCP_SCL_U8 4

// Pedal assignment pin
// #define PEDAL_HARDWARE_ASSIGNMENT
#define PEDAL_SOFTWARE_ASSIGNMENT
#define CFG1_U8 1
#define CFG2_U8 2

#define EMERGENCY_BUTTON
#define BUZZER_PIN_U8 6

#define ISV57_TXPIN 10 // 27 //17
#define ISV57_RXPIN 9  // 26 // 16
#define ISV57_UART_INVERTED // servo RX wired directly: UART inverted, TX idles LOW

#define USB_JOYSTICK

// #define ESPNow_Pairing_function
// #define Hardware_Pairing_button
#define PAIRING_GPIO_U8 0
// #define ESPNow_debugg_rudder_st
#define USING_LED
#define LED_GPIO_U8 12
#define OTA_update
#define USING_BUZZER
#define USE_CDC_INSTEAD_OF_UART
#define CONTROLLER_SPECIFIC_VIDPID
#endif

// PCBA V2
#if PCB_VERSION == 9
// ADC defines
#define PIN_DRDY_U8 15 //--> DRDY
#define PIN_RST_U8 6   //--> X
#define PIN_SCK_U8 16  //-->SCLK
#define PIN_MISO_U8 18 //--> DOUT
#define PIN_MOSI_U8 17 //--> DIN
#define PIN_CS_U8 7    //--> CS

// stepper pins
#define DIR_PIN_STEPPER_U8 37  // 22
#define STEP_PIN_STEPPER_U8 38 // 23

// MCP4725 pins removed on PCBA V2 as GPIO 4 is dedicated to
// BRAKE_RESISTOR_PIN_U8

// Pedal assignment pin
// #define PEDAL_HARDWARE_ASSIGNMENT
#define PEDAL_SOFTWARE_ASSIGNMENT
#define CFG1_U8 1
#define CFG2_U8 2

// #define EMERGENCY_BUTTON
// #define ShutdownPin 6
#define BUZZER_PIN_U8 21

#define ISV57_TXPIN 10 // 27 //17
#define ISV57_RXPIN 9  // 26 // 16

#define USB_JOYSTICK

// #define ESPNow_Pairing_function
// #define Hardware_Pairing_button
#define PAIRING_GPIO_U8 33
// #define ESPNow_debugg_rudder_st
#define CONTROLLER_SPECIFIC_VIDPID
#define USING_LED
#define LED_GPIO_U8 12
#define OTA_update
#define USING_BUZZER
#define BRAKE_RESISTOR_PIN_U8 4
#define SERVO_POWER_PIN 3
// #define EMERGENCY_PIN_U8 6
#define BAUDRATE3M
#endif
// Switch-!t PCB for Waveshare ESP32-S3-DEV-KIT-N8R8
// More information at https://github.com/gaggi/ActivePedalPCB
#if PCB_VERSION == 11
// ADC defines
#define PIN_DRDY_U8 15 // 19// 19 --> DRDY
#define PIN_RST_U8 6   // X --> X
#define PIN_SCK_U8 16  // 16 // 16 -->SCLK
#define PIN_MISO_U8 18 // 18 --> DOUT
#define PIN_MOSI_U8 17 // 17 --> DIN
#define PIN_CS_U8 7    // 21 // 21 --> CS

// stepper pins
#define DIR_PIN_STEPPER_U8 37  // 22
#define STEP_PIN_STEPPER_U8 36 // 23

// analog output pin
// #define D_O 25
// MCP4725 SDA SCL
#define MCP_SDA_U8 5
#define MCP_SCL_U8 4

// endstop pins
#define MIN_PIN_U8 12
#define MAX_PIN_U8 13
// Pedal assignment pin
#define PEDAL_HARDWARE_ASSIGNMENT
#define CFG1_U8 2
#define CFG2_U8 1

#define EMERGENCY_BUTTON
#define BUZZER_PIN_U8 5

#define ISV57_TXPIN 10 // 27 //17
#define ISV57_RXPIN 9  // 26 // 16
#define ISV57_UART_INVERTED // servo RX wired directly: UART inverted, TX idles LOW

// #define Using_analog_output_ESP32_S3
#define ESPNOW_Enable
#define ESPNow_S3
#define USB_JOYSTICK

// #define ESPNow_Pairing_function
#define Hardware_Pairing_button
#define PAIRING_GPIO_U8 33
// #define ESPNow_debugg_rudder_st
#define CONTROLLER_SPECIFIC_VIDPID
#define USING_LED
#define LED_GPIO_U8 38
#define LED_ENABLE_RGB
#define OTA_update
#define USING_BUZZER
#define PEDAL_SOFTWARE_ASSIGNMENT
#endif

// V5 version of dev PCB for ESP32 S3
// flash instructions, see https://hutscape.com/tutorials/hello-arduino-esp32s3
// 1. ESP32S3 Dev Module
// 2. USB CDC On Boot Enabled
#if PCB_VERSION == 12
// ADC defines
#define PIN_DRDY_U8 16 //--> DRDY
#define PIN_RST_U8 18  // X --> X
#define PIN_SCK_U8 6   //-->SCLK
#define PIN_MISO_U8 15 //--> DOUT
#define PIN_MOSI_U8 7  //--> DIN
#define PIN_CS_U8 17   //--> CS

// stepper pins
#define DIR_PIN_STEPPER_U8 36
#define STEP_PIN_STEPPER_U8 37

#define ISV57_TXPIN 2
#define ISV57_RXPIN 1

#define BRAKE_RESISTOR_PIN_U8 35

#ifndef DEBUG_KEEP_USB_SERIAL_JTAG
#define USB_JOYSTICK
#endif
// #define ESPNOW_Enable
// #define ESPNow_S3
// #define ESPNow_Pairing_function
#define PAIRING_GPIO_U8 0
#define OTA_update
#ifndef DEBUG_KEEP_USB_SERIAL_JTAG
#define CONTROLLER_SPECIFIC_VIDPID
#endif
#define BAUDRATE3M
#define PEDAL_SOFTWARE_ASSIGNMENT
#define USE_CDC_INSTEAD_OF_UART // serial over native USB (TinyUSB CDC), like V7/V8
#endif

// V6 version of dev PCB for ESP32 S3
// flash instructions, see https://hutscape.com/tutorials/hello-arduino-esp32s3
// 1. ESP32S3 Dev Module
#if PCB_VERSION == 13
// ADC defines
#define USES_ADS1220
#define FFB_ADS1220_SCLK 6
#define FFB_ADS1220_DIN 7   // MOSI
#define FFB_ADS1220_DOUT 15 // MISO
#define FFB_ADS1220_DRDY 16
#define FFB_ADS1220_CS 17

// stepper pins
#define DIR_PIN_STEPPER_U8 36
#define STEP_PIN_STEPPER_U8 37

#define ISV57_TXPIN 2
#define ISV57_RXPIN 1

#define BRAKE_RESISTOR_PIN_U8 35

#ifndef DEBUG_KEEP_USB_SERIAL_JTAG
#define USB_JOYSTICK
#endif
// #define ESPNOW_Enable
// #define ESPNow_S3
// #define ESPNow_Pairing_function
#define PAIRING_GPIO_U8 0
#define OTA_update
#ifndef DEBUG_KEEP_USB_SERIAL_JTAG
#define CONTROLLER_SPECIFIC_VIDPID
#endif
#define BAUDRATE3M
#define PEDAL_SOFTWARE_ASSIGNMENT

#define ALM_PORT_GPIO 11

#define USE_CDC_INSTEAD_OF_UART // serial over native USB (TinyUSB CDC), like V7/V8
#endif

// V7 version of dev PCB for ESP32-S3-Zero
#if PCB_VERSION == 14
// ADC defines (ADS1220)
#define USES_ADS1220
#define FFB_ADS1220_SCLK 9
#define FFB_ADS1220_DIN 10  // MOSI
#define FFB_ADS1220_DOUT 11 // MISO
#define FFB_ADS1220_DRDY 12
#define FFB_ADS1220_CS 8
#define FFB_ADS1220_CLK                                                        \
  7 // Takt-Signal laut Schaltplan (falls in Software genutzt)

// stepper pins
#define DIR_PIN_STEPPER_U8 5
#define STEP_PIN_STEPPER_U8 4

// UART Kommunikation zum Servo
#define ISV57_TXPIN 2
#define ISV57_RXPIN 3

// Bremswiderstand
#define BRAKE_RESISTOR_PIN_U8 1

#ifndef DEBUG_KEEP_USB_SERIAL_JTAG
#define USB_JOYSTICK
#endif

#define PAIRING_GPIO_U8 0 // Boot-Button des S3-Zero

#ifndef DEBUG_KEEP_USB_SERIAL_JTAG
#define CONTROLLER_SPECIFIC_VIDPID
#endif

#define BAUDRATE3M
#define PEDAL_SOFTWARE_ASSIGNMENT

// Alarm Pin vom Servo
#define ALM_PORT_GPIO 6

#define USING_LED
#define LED_GPIO_U8 21

#define USE_CDC_INSTEAD_OF_UART
#endif

// V8 version of dev PCB for ESP32-S3-Zero
#if PCB_VERSION == 15
// ADC defines (ADS1220)
#define USES_ADS1220
#define FFB_ADS1220_SCLK 9
#define FFB_ADS1220_DIN 10  // MOSI
#define FFB_ADS1220_DOUT 11 // MISO
#define FFB_ADS1220_DRDY 12
#define FFB_ADS1220_CS 8
#define FFB_ADS1220_CLK 7

// stepper pins
#define DIR_PIN_STEPPER_U8 3
#define STEP_PIN_STEPPER_U8 4

// servo UART (via TTL-RS232 SP3232)
#define ISV57_TXPIN 5
#define ISV57_RXPIN 6
// The SP3232 inverts TX: an undriven or LOW TX pin puts about +5 V (permanent
// break) on the servo RX, and a servo powered up in that state stays in alarm
// (both LEDs on). The transceiver also decouples the servo from the ESP32, so
// there is no back-feed: keep TX driven at its idle level at all times.
#define ISV57_UART_KEEP_TX_IDLE

// no brake resistor on V8

// servo alarm pin
#define ALM_PORT_GPIO 2

// debug header pins (Servo_Pul/Dir/Alm1 connector)
#define DEBUG_PIN_1_U8 1
#define DEBUG_PIN_2_U8 44 // RX
#define DEBUG_PIN_3_U8 43 // TX

#ifndef DEBUG_KEEP_USB_SERIAL_JTAG
#define USB_JOYSTICK
#endif

#define PAIRING_GPIO_U8 0 // boot button of the S3-Zero

#ifndef DEBUG_KEEP_USB_SERIAL_JTAG
#define CONTROLLER_SPECIFIC_VIDPID
#endif

#define BAUDRATE3M
#define PEDAL_SOFTWARE_ASSIGNMENT

#define USING_LED
#define LED_GPIO_U8 21

#define USE_CDC_INSTEAD_OF_UART
#endif

#ifdef ENABLE_ESP_NOW
#define ESPNOW_Enable
#define ESPNow_S3
#endif

// IRAM switch flag
#ifdef RUN_IN_CACHE
#define IRAM_ATTR_FLAG
#else
#define IRAM_ATTR_FLAG IRAM_ATTR
#endif

/********************************************************************/
/*                      Task defines                                */
/********************************************************************/
#define CORE_ID_PEDAL_UPDATE_TASK_U8 (uint8_t)1
#define CORE_ID_SERIAL_COMMUNICATION_TASK_U8 (uint8_t)0
#define CORE_ID_JOYSTICK_TASK_U8                                               \
  (uint8_t)0 // TinyUSB runs on Core0, keep it here, otherwise race condition
#define CORE_ID_MISC_TASK_U8 (uint8_t)0
#define CORE_ID_OTA_TASK_U8 (uint8_t)0
#define CORE_ID_SERVO_COMMUNICATION_TASK_U8 (uint8_t)0
#define CORE_ID_ESPNOW_TASK_U8 (uint8_t)0
#define CORE_ID_LOADCELLREADING_TASK_U8 (uint8_t)1
#define CORE_ID_PROFILER_TASK_U8 (uint8_t)0
#define CORE_ID_CONFIG_HANDLING_TASK_U8 (uint8_t)0

// #define CORE_ID_PEDAL_UPDATE_TASK ( 0x7FFFFFFF )
// #define CORE_ID_SERIAL_COMMUNICATION_TASK ( 0x7FFFFFFF )
// #define CORE_ID_JOYSTICK_TASK ( 0x7FFFFFFF )
// #define CORE_ID_MISC_TASK ( 0x7FFFFFFF )
// #define CORE_ID_OTA_TASK ( 0x7FFFFFFF )
// #define CORE_ID_SERVO_COMMUNICATION_TASK ( 0x7FFFFFFF )
// #define CORE_ID_ESPNOW_TASK ( 0x7FFFFFFF )
// #define CORE_ID_STEPPER_TASK ( 0x7FFFFFFF )
// #define CORE_ID_LOADCELLREADING_TASK ( 0x7FFFFFFF )

#ifdef RUN_IN_CACHE
#define REPETITION_INTERVAL_PEDAL_UPDATE_TASK_IN_US_I64 (int64_t)600
#else
#define REPETITION_INTERVAL_PEDAL_UPDATE_TASK_IN_US_I64                        \
  (int64_t)250 // multiple of loadcell reading task to reduce clock-jitter
#endif

#define REPETITION_INTERVAL_JOYSTICKOUTPUT_TASK_IN_US_I64 (int64_t)10000
#define REPETITION_INTERVAL_SERIALCOMMUNICATION_TASK_IN_US_I64 (int64_t)10000
#define REPETITION_INTERVAL_ESPNOW_TASK_IN_US_I64 (int64_t)2000
#define REPETITION_INTERVAL_OTA_TASK_IN_US_I64 (int64_t)10000
#define REPETITION_INTERVAL_SERVO_COMMUNICATION_TASK_IN_US_I64 (int64_t)10000

#ifdef RUN_IN_CACHE
// equal task priority --> round robin
#define TASK_PRIORITY_PEDAL_UPDATE_TASK_UBASETYPE (UBaseType_t)1
#define TASK_PRIORITY_JOYSTICKOUTPUT_TASK_UBASETYPE (UBaseType_t)1
#define TASK_PRIORITY_LOADCELL_READING_TASK_UBASETYPE (UBaseType_t)1
#define TASK_PRIORITY_SERIALCOMMUNICATION_TASK_UBASETYPE (UBaseType_t)1
#define TASK_PRIORITY_SERIALCOMMUNICATION_TX_TASK_UBASETYPE (UBaseType_t)1
#define TASK_PRIORITY_ESPNOW_TASK_UBASETYPE (UBaseType_t)1
#define TASK_PRIORITY_OTA_TASK_UBASETYPE (UBaseType_t)1
#define TASK_PRIORITY_SERVO_COMMUNICATION_TASK_UBASETYPE (UBaseType_t)1
#define TASK_PRIORITY_CONFIG_HANDLING_TASK_UBASETYPE (UBaseType_t)1
#define TASK_PRIORITY_PROFILER_TASK_UBASETYPE (UBaseType_t)1
#define TASK_PRIORITY_MISC_TASK_UBASETYPE (UBaseType_t)1
#else
#define TASK_PRIORITY_PEDAL_UPDATE_TASK_UBASETYPE (UBaseType_t)3
#define TASK_PRIORITY_JOYSTICKOUTPUT_TASK_UBASETYPE (UBaseType_t)1
// Above the pedal update task (same core): the loadcell task blocks on the
// ADC's DRDY interrupt and only runs a few us per sample. Below the pedal task
// it was starved whenever the pedal task got busy (e.g. streaming the extended
// state every cycle): ~300-500 instead of ~1900 samples/s.
#define TASK_PRIORITY_LOADCELL_READING_TASK_UBASETYPE (UBaseType_t)4
#define TASK_PRIORITY_SERIALCOMMUNICATION_TASK_UBASETYPE (UBaseType_t)1
#define TASK_PRIORITY_SERIALCOMMUNICATION_TX_TASK_UBASETYPE (UBaseType_t)1
#define TASK_PRIORITY_ESPNOW_TASK_UBASETYPE (UBaseType_t)2
#define TASK_PRIORITY_OTA_TASK_UBASETYPE (UBaseType_t)1
#define TASK_PRIORITY_SERVO_COMMUNICATION_TASK_UBASETYPE (UBaseType_t)1
#define TASK_PRIORITY_CONFIG_HANDLING_TASK_UBASETYPE (UBaseType_t)1
#define TASK_PRIORITY_PROFILER_TASK_UBASETYPE (UBaseType_t)1
#define TASK_PRIORITY_MISC_TASK_UBASETYPE (UBaseType_t)1
#endif

// alias to serial stream, thus it can dynamically switch depending on board
extern Stream *ActiveSerial;

// Cross-module boot/diagnostic ESP-NOW log helper (no-op when ESPNOW_Enable is off)
void sendEspNowLogMessage(const char *fmt, ...);
// Same as sendEspNowLogMessage(), but falls back to an all-channel broadcast
// when the pedal is unpaired (no Bridge MAC yet), for critical hardware alerts.
void sendEspNowAlertLogMessage(const char *fmt, ...);

#define BAUDRATE_U32 3000000U

// Servo TX is never released, on all boards (see "Servo UART options" above)
#ifndef ISV57_UART_KEEP_TX_IDLE
#define ISV57_UART_KEEP_TX_IDLE
#endif

// Servo UART idle level and inversion, derived from the board options above
#ifdef ISV57_UART_INVERTED
#define ISV57_TX_IDLE_LEVEL LOW
#define ISV57_UART_INVERT_FLAG true
#else
#define ISV57_TX_IDLE_LEVEL HIGH
#define ISV57_UART_INVERT_FLAG false
#endif

enum PedalOperationalState_e {
  PEDAL_STATE_STANDBY_WAITING_FOR_WAKEUP_E = 0,
  PEDAL_STATE_HOMING_E,
  PEDAL_STATE_ACTIVE_E
};
