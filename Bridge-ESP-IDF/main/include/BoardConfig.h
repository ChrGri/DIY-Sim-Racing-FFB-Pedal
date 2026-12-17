#pragma once

#include <cstdint>
#include <cstdio>
#include "freertos/FreeRTOS.h"

// Hardware / Board configuration: strictly esp32s3usbotg (PCB_VERSION == 6)
#define PCB_VERSION 6
#ifndef BRIDGE_FIRMWARE_VERSION
#define BRIDGE_FIRMWARE_VERSION "26.51.02"
#endif
#define BRIDGE_BOARD "DevKit"

#define DEVICE_ID 99
#define LED_GPIO 38
#define PAIRING_GPIO 12
#define SERIAL_COMMUNICATION_TASK_DELAY_IN_MS 5
#define UART_BAUD_RATE 3000000

// USB VID / PID for DIY FFB Pedal Joystick
#define BRIDGE_USB_VID 0x303A
#define BRIDGE_USB_PID 0x8331

// Task definitions (matching ESP32_master)
#define CORE_ID_SERIAL_TX_TASK        (BaseType_t)1
#define CORE_ID_SERIAL_RX_TASK        (BaseType_t)1
#define CORE_ID_HID_TX_TASK           (BaseType_t)0
#define CORE_ID_HID_RX_TASK           (BaseType_t)0
#define CORE_ID_ESPNOW_TX_TASK        (BaseType_t)0
#define CORE_ID_JOYSTICK_UPDATE_TASK  (BaseType_t)0
#define CORE_ID_LED_UPDATE_TASK       (BaseType_t)1
#define CORE_ID_MISC_TASK             (BaseType_t)1

#define REPETITION_INTERVAL_SERIAL_TX_TASK        (uint16_t)2000
#define REPETITION_INTERVAL_SERIAL_RX_TASK        (uint16_t)2000
#define REPETITION_INTERVAL_HID_TX_TASK           (uint16_t)1000
#define REPETITION_INTERVAL_HID_RX_TASK           (uint16_t)1000
#define REPETITION_INTERVAL_ESPNOW_TX_TASK        (uint16_t)2000
#define REPETITION_INTERVAL_JOYSTICK_UPDATE_TASK  (uint16_t)2000
#define REPETITION_INTERVAL_LED_UPDATE_TASK       (uint16_t)10000
#define REPETITION_INTERVAL_MISC_TASK             (uint16_t)50000

#define TASK_PRIORITY_SERIAL_TX_TASK        (UBaseType_t)1
#define TASK_PRIORITY_SERIAL_RX_TASK        (UBaseType_t)1
#define TASK_PRIORITY_HID_TX_TASK           (UBaseType_t)1
#define TASK_PRIORITY_HID_RX_TASK           (UBaseType_t)1
#define TASK_PRIORITY_ESPNOW_TX_TASK        (UBaseType_t)1
#define TASK_PRIORITY_JOYSTICK_UPDATE_TASK  (UBaseType_t)1
#define TASK_PRIORITY_LED_UPDATE_TASK       (UBaseType_t)1
#define TASK_PRIORITY_MISC_TASK             (UBaseType_t)1

#define STACK_SIZE_SERIAL_TX_TASK        (uint32_t)5000
#define STACK_SIZE_SERIAL_RX_TASK        (uint32_t)5000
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
