#pragma once

#include <cstdint>
#include <cstdio>
#include "freertos/FreeRTOS.h"
#include "sdkconfig.h"

#if defined(CONFIG_BRIDGE_BOARD_PCBA_V2)
// Hardware / Board configuration: pcbaV2.x-as-Bridge (ESP32-S3FH4R2, PCB_VERSION == 9)
#define PCB_VERSION 9
#ifndef BRIDGE_FIRMWARE_VERSION
#define BRIDGE_FIRMWARE_VERSION "26.51.04"
#endif
#define BRIDGE_BOARD "pcbaV2.x-as-Bridge"

#define DEVICE_ID 99
#define LED_GPIO 12
#define PAIRING_GPIO 33
#else
// Hardware / Board configuration: esp32s3usbotg (PCB_VERSION == 6)
#define PCB_VERSION 6
#ifndef BRIDGE_FIRMWARE_VERSION
#define BRIDGE_FIRMWARE_VERSION "26.51.04"
#endif
#define BRIDGE_BOARD "DevKit"

#define DEVICE_ID 99
#define LED_GPIO 38
#define PAIRING_GPIO 12
#endif
#define UART_BAUD_RATE 3000000

// USB VID / PID for DIY FFB Pedal Joystick
#define BRIDGE_USB_VID 0x303A
#define BRIDGE_USB_PID 0x8331

// Task definitions (esp32s3usbotg)
#define CORE_ID_HID_TX_TASK           (BaseType_t)0
#define CORE_ID_HID_RX_TASK           (BaseType_t)0
#define CORE_ID_ESPNOW_TX_TASK        (BaseType_t)0
#define CORE_ID_JOYSTICK_UPDATE_TASK  (BaseType_t)0
#define CORE_ID_LED_UPDATE_TASK       (BaseType_t)1
#define CORE_ID_MISC_TASK             (BaseType_t)1

#define REPETITION_INTERVAL_HID_TX_TASK           (uint16_t)1000
#define REPETITION_INTERVAL_HID_RX_TASK           (uint16_t)1000
#define REPETITION_INTERVAL_ESPNOW_TX_TASK        (uint16_t)2000
#define REPETITION_INTERVAL_JOYSTICK_UPDATE_TASK  (uint16_t)2000
#define REPETITION_INTERVAL_LED_UPDATE_TASK       (uint16_t)10000
#define REPETITION_INTERVAL_MISC_TASK             (uint16_t)50000

#define TASK_PRIORITY_HID_TX_TASK           (UBaseType_t)1
#define TASK_PRIORITY_HID_RX_TASK           (UBaseType_t)1
#define TASK_PRIORITY_ESPNOW_TX_TASK        (UBaseType_t)1
#define TASK_PRIORITY_JOYSTICK_UPDATE_TASK  (UBaseType_t)1
#define TASK_PRIORITY_LED_UPDATE_TASK       (UBaseType_t)1
#define TASK_PRIORITY_MISC_TASK             (UBaseType_t)1

#define STACK_SIZE_HID_TX_TASK           (uint32_t)5000
#define STACK_SIZE_HID_RX_TASK           (uint32_t)5000
#define STACK_SIZE_ESPNOW_TX_TASK        (uint32_t)10000
#define STACK_SIZE_JOYSTICK_UPDATE_TASK  (uint32_t)10000
#define STACK_SIZE_LED_UPDATE_TASK       (uint32_t)3000
#define STACK_SIZE_MISC_TASK             (uint32_t)5000

static inline void parseBridgeVersion(const char *version, uint8_t *major, uint8_t *minor, uint8_t *patch)
{
    int imajor = 0, iminor = 0, ipatch = 0;
    sscanf(version, "%d.%d.%d", &imajor, &iminor, &ipatch);
    *major = (uint8_t)imajor;
    *minor = (uint8_t)iminor;
    *patch = (uint8_t)ipatch;
}
