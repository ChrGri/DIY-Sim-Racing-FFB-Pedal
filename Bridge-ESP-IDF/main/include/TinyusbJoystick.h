#pragma once

#include <cstdint>
#include <cstddef>
#include <DiyActivePedal_types.h>
#include "freertos/FreeRTOS.h"
#include "freertos/semphr.h"
#include "freertos/queue.h"
#include "freertos/task.h"
#include "class/hid/hid.h"

enum HidReportId {
    NONE = 0,
    JOYSTICK_STRUCT = 1,
    HID_PAYLOAD_INPUT = 2,
    HID_PAYLOAD_OUTPUT = 3
};

#define PACKET_SIZE 63
#define PACKET_SIZE_GET 64
#define HEADER_SIZE 3
#define HEADER_SIZE_GET 4
#define PAYLOAD_SIZE (PACKET_SIZE - HEADER_SIZE)
#define PKT_TYPE_START 0x01
#define PKT_TYPE_CONT 0x02
#define PKT_TYPE_END 0x03

extern uint8_t const desc_hid_gamepad[];
extern const size_t desc_hid_gamepad_len;
extern uint8_t const desc_hid_vendor[];
extern const size_t desc_hid_vendor_len;

class TinyusbJoystick {
public:
    static TinyusbJoystick *instance;

    TinyusbJoystick();

    void begin(uint16_t vid, uint16_t pid);
    void setRxAxis(int32_t value);
    void setRyAxis(int32_t value);
    void setRzAxis(int32_t value);
    void sendState();
    bool IsReady();
    bool sendData(const uint8_t *data, size_t totalLen);
    void printf(const char *log, ...);

    void setRxTaskHandle(TaskHandle_t handle);
    void notifyTxComplete();
    void onHIDReceived(uint8_t itf, uint8_t report_id, hid_report_type_t report_type, uint8_t const *buffer, uint16_t bufsize);

    bool isBridgeActionGet = false;
    bool isMacAddressesGet = false;
    bool isOtaActionGet = false;
    bool isWifiChannelGet = false;

    DapBridgeState_t tmpBridgeAction = {};
    DapMacAddresses_t tmpMacAddresses = {};
    DapActionOta_t tmpOtaAction = {};
    DapWifiChannel_t tmpWifiChannel = {};

    QueueHandle_t actionQueue = nullptr;
    QueueHandle_t configQueue = nullptr;

private:
    typedef struct __attribute__((packed)) {
        uint16_t rx;
        uint16_t ry;
        uint16_t rz;
    } hid_gamepad_report_custom_t;

    hid_gamepad_report_custom_t hid_report = {0, 0, 0};

    uint8_t rxBuffer[256] = {0};
    uint8_t rxIndex = 0;
    uint8_t rawLength = 0;
    bool isReceiving = false;

    SemaphoreHandle_t txMutex = nullptr;
    SemaphoreHandle_t txCompleteSem = nullptr;
    TaskHandle_t rxTaskHandle = nullptr;

    void ProcessFullData(uint8_t *buf, uint8_t totalLen);
    static uint16_t checksumCal(const uint8_t *data, uint16_t length);
};
