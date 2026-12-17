#include "TinyusbJoystick.h"
#include "UartBridge.h"

#include <cstdarg>
#include <cstdio>
#include <cstring>
#include "esp_mac.h"
#include "esp_timer.h"
#include "tinyusb.h"
#include "class/hid/hid_device.h"

#define ESPNOW_LOG_MAGIC_KEY 0x99
#define ESPNOW_LOG_MAGIC_KEY_2 0x97

extern DAP_servo_config_st_t dap_servo_config_st[3];
extern bool update_servo_config[3];
extern void storeEffectPipelineFromHost(const DapEffectPipeline_t &pkt);

// HID Interface indices
#define ITF_NUM_HID_GAMEPAD 0
#define ITF_NUM_HID_VENDOR  1
#define ITF_NUM_TOTAL       2

#define EPNUM_HID_GAMEPAD_IN 0x81
#define EPNUM_HID_VENDOR_OUT 0x02
#define EPNUM_HID_VENDOR_IN  0x82

uint8_t const desc_hid_gamepad[] = {
    HID_USAGE_PAGE(HID_USAGE_PAGE_DESKTOP),
    HID_USAGE(HID_USAGE_DESKTOP_JOYSTICK),
    HID_COLLECTION(HID_COLLECTION_APPLICATION),
        HID_REPORT_ID(JOYSTICK_STRUCT)
        HID_USAGE_PAGE(HID_USAGE_PAGE_DESKTOP),
        HID_LOGICAL_MIN(0),
        HID_LOGICAL_MAX_N(65535, 3),
        HID_REPORT_SIZE(16),
        HID_REPORT_COUNT(3),
        HID_USAGE(HID_USAGE_DESKTOP_RX),
        HID_USAGE(HID_USAGE_DESKTOP_RY),
        HID_USAGE(HID_USAGE_DESKTOP_RZ),
        HID_INPUT(HID_DATA | HID_VARIABLE | HID_ABSOLUTE),
    HID_COLLECTION_END
};
const size_t desc_hid_gamepad_len = sizeof(desc_hid_gamepad);

uint8_t const desc_hid_vendor[] = {
    HID_USAGE_PAGE_N(HID_USAGE_PAGE_VENDOR, 2),
    HID_USAGE(0x01),
    HID_COLLECTION(HID_COLLECTION_APPLICATION),
        HID_REPORT_ID(HID_PAYLOAD_INPUT)
        HID_USAGE(0x10),
        HID_REPORT_SIZE(8),
        HID_REPORT_COUNT(63),
        HID_INPUT(HID_DATA | HID_VARIABLE | HID_ABSOLUTE),
        HID_REPORT_ID(HID_PAYLOAD_OUTPUT)
        HID_USAGE(0x10),
        HID_REPORT_SIZE(8),
        HID_REPORT_COUNT(63),
        HID_OUTPUT(HID_DATA | HID_VARIABLE | HID_ABSOLUTE),
    HID_COLLECTION_END
};
const size_t desc_hid_vendor_len = sizeof(desc_hid_vendor);

#define TUSB_DESC_TOTAL_LEN (TUD_CONFIG_DESC_LEN + TUD_HID_DESC_LEN + TUD_HID_INOUT_DESC_LEN)

static uint8_t const s_hid_cfg_descriptor[] = {
    // Config number, interface count, string index, total length, attribute, power in mA
    TUD_CONFIG_DESCRIPTOR(1, ITF_NUM_TOTAL, 0, TUSB_DESC_TOTAL_LEN, TUSB_DESC_CONFIG_ATT_REMOTE_WAKEUP, 100),

    // Interface 0: Joystick (IN only, 1 ms polling)
    TUD_HID_DESCRIPTOR(ITF_NUM_HID_GAMEPAD, 4, false, sizeof(desc_hid_gamepad), EPNUM_HID_GAMEPAD_IN, 16, 1),

    // Interface 1: Vendor HID (IN + OUT, 1 ms polling)
    TUD_HID_INOUT_DESCRIPTOR(ITF_NUM_HID_VENDOR, 5, false, sizeof(desc_hid_vendor), EPNUM_HID_VENDOR_OUT, EPNUM_HID_VENDOR_IN, 64, 1),
};

static tusb_desc_device_t s_device_descriptor = {
    .bLength = sizeof(tusb_desc_device_t),
    .bDescriptorType = TUSB_DESC_DEVICE,
    .bcdUSB = 0x0200,
    .bDeviceClass = 0x00,
    .bDeviceSubClass = 0x00,
    .bDeviceProtocol = 0x00,
    .bMaxPacketSize0 = CFG_TUD_ENDPOINT0_SIZE,
    .idVendor = 0x303A,
    .idProduct = 0x8331,
    .bcdDevice = 0x0101,
    .iManufacturer = 0x01,
    .iProduct = 0x02,
    .iSerialNumber = 0x03,
    .bNumConfigurations = 0x01,
};

static char s_serial_str[32] = "DIY_PEDAL_000000000000";
static const char *s_string_descriptors[] = {
    (const char[]){0x09, 0x04},       // 0: English (0x0409)
    "OPENSOURCE",                     // 1: Manufacturer
    "DIY_FFB_PEDAL_JOYSTICK",         // 2: Product
    s_serial_str,                     // 3: Serial
    "DIY_FFB_PEDAL_JOYSTICK_HID",     // 4: Interface 0
    "DIY_FFB_PEDAL_VENDOR_HID",       // 5: Interface 1
};

TinyusbJoystick *TinyusbJoystick::instance = nullptr;

// --- TinyUSB C Callbacks ---
extern "C" uint8_t const *tud_hid_descriptor_report_cb(uint8_t instance)
{
    if (instance == ITF_NUM_HID_GAMEPAD) {
        return desc_hid_gamepad;
    }
    if (instance == ITF_NUM_HID_VENDOR) {
        return desc_hid_vendor;
    }
    return nullptr;
}

extern "C" uint16_t tud_hid_get_report_cb(uint8_t instance, uint8_t report_id,
                                          hid_report_type_t report_type,
                                          uint8_t *buffer, uint16_t reqlen)
{
    (void)instance;
    (void)report_id;
    (void)report_type;
    (void)buffer;
    (void)reqlen;
    return 0;
}

extern "C" void tud_hid_set_report_cb(uint8_t instance, uint8_t report_id,
                                      hid_report_type_t report_type,
                                      uint8_t const *buffer, uint16_t bufsize)
{
    if (TinyusbJoystick::instance != nullptr) {
        TinyusbJoystick::instance->onHIDReceived(instance, report_id, report_type, buffer, bufsize);
    }
}

extern "C" void tud_hid_report_complete_cb(uint8_t itf, uint8_t const *report, uint16_t len)
{
    (void)itf;
    (void)report;
    (void)len;
    if (TinyusbJoystick::instance != nullptr) {
        TinyusbJoystick::instance->notifyTxComplete();
    }
}

TinyusbJoystick::TinyusbJoystick() = default;

void TinyusbJoystick::setRxTaskHandle(TaskHandle_t handle)
{
    rxTaskHandle = handle;
}

void TinyusbJoystick::notifyTxComplete()
{
    if (txCompleteSem == nullptr) return;
    if (xPortInIsrContext()) {
        BaseType_t woken = pdFALSE;
        xSemaphoreGiveFromISR(txCompleteSem, &woken);
        if (woken == pdTRUE) {
            portYIELD_FROM_ISR();
        }
    } else {
        xSemaphoreGive(txCompleteSem);
    }
}

bool TinyusbJoystick::IsReady()
{
    return tud_mounted() && tud_hid_n_ready(ITF_NUM_HID_GAMEPAD) && tud_hid_n_ready(ITF_NUM_HID_VENDOR);
}

void TinyusbJoystick::begin(uint16_t vid, uint16_t pid)
{
    instance = this;
    if (txMutex == nullptr) txMutex = xSemaphoreCreateMutex();
    if (txCompleteSem == nullptr) txCompleteSem = xSemaphoreCreateBinary();
    if (actionQueue == nullptr) actionQueue = xQueueCreate(16, sizeof(DapActions_t));
    if (configQueue == nullptr) configQueue = xQueueCreate(6, sizeof(DapConfig_t));

    s_device_descriptor.idVendor = vid;
    s_device_descriptor.idProduct = pid;

    uint8_t mac[6] = {0};
    esp_read_mac(mac, ESP_MAC_WIFI_STA);
    snprintf(s_serial_str, sizeof(s_serial_str), "DIY_PEDAL_%02X%02X%02X%02X%02X%02X",
             mac[0], mac[1], mac[2], mac[3], mac[4], mac[5]);

    tinyusb_config_t tusb_cfg = {};
    tusb_cfg.device_descriptor = &s_device_descriptor;
    tusb_cfg.string_descriptor = s_string_descriptors;
    tusb_cfg.string_descriptor_count = sizeof(s_string_descriptors) / sizeof(s_string_descriptors[0]);
    tusb_cfg.external_phy = false;
    tusb_cfg.configuration_descriptor = s_hid_cfg_descriptor;
    tusb_cfg.self_powered = false;
    tusb_cfg.vbus_monitor_io = -1;

    ESP_ERROR_CHECK(tinyusb_driver_install(&tusb_cfg));
}

void TinyusbJoystick::setRxAxis(int32_t value)
{
    hid_report.rx = (uint16_t)value;
}

void TinyusbJoystick::setRyAxis(int32_t value)
{
    hid_report.ry = (uint16_t)value;
}

void TinyusbJoystick::setRzAxis(int32_t value)
{
    hid_report.rz = (uint16_t)value;
}

void TinyusbJoystick::sendState()
{
    if (tud_mounted() && tud_hid_n_ready(ITF_NUM_HID_GAMEPAD)) {
        tud_hid_n_report(ITF_NUM_HID_GAMEPAD, JOYSTICK_STRUCT, &hid_report, sizeof(hid_report));
    }
}

bool TinyusbJoystick::sendData(const uint8_t *data, size_t totalLen)
{
    if (data == nullptr || totalLen == 0 || !tud_mounted()) {
        return false;
    }

    if (txMutex != nullptr && xSemaphoreTake(txMutex, pdMS_TO_TICKS(50)) != pdTRUE) {
        return false;
    }

    bool success = true;
    size_t offset = 0;
    const uint32_t timeout_ms = 20;

    while (offset < totalLen) {
        uint8_t report[PACKET_SIZE];
        memset(report, 0, PACKET_SIZE);
        size_t chunkLen = totalLen - offset;
        if (chunkLen > PAYLOAD_SIZE) chunkLen = PAYLOAD_SIZE;

        uint8_t type = (offset == 0) ? PKT_TYPE_START : PKT_TYPE_CONT;
        report[0] = type;
        report[1] = (uint8_t)totalLen;
        report[2] = (uint8_t)chunkLen;
        memcpy(&report[3], &data[offset], chunkLen);

        uint32_t start_ms = (uint32_t)(esp_timer_get_time() / 1000ULL);
        while (!tud_hid_n_ready(ITF_NUM_HID_VENDOR)) {
            uint32_t now_ms = (uint32_t)(esp_timer_get_time() / 1000ULL);
            if (now_ms - start_ms >= timeout_ms) {
                success = false;
                break;
            }
            if (txCompleteSem != nullptr) {
                xSemaphoreTake(txCompleteSem, pdMS_TO_TICKS(2));
            } else {
                taskYIELD();
            }
        }

        if (!success) break;

        if (txCompleteSem != nullptr) {
            xSemaphoreTake(txCompleteSem, 0);
        }

        if (!tud_hid_n_report(ITF_NUM_HID_VENDOR, HID_PAYLOAD_INPUT, report, PACKET_SIZE)) {
            success = false;
            break;
        }
        offset += chunkLen;
    }

    if (txMutex != nullptr) {
        xSemaphoreGive(txMutex);
    }
    return success;
}

void TinyusbJoystick::onHIDReceived(uint8_t itf, uint8_t report_id, hid_report_type_t report_type,
                                    uint8_t const *buffer, uint16_t bufsize)
{
    if (itf != ITF_NUM_HID_VENDOR || buffer == nullptr) return;
    if (report_type != HID_REPORT_TYPE_OUTPUT && report_type != HID_REPORT_TYPE_INVALID) return;

    // Interrupt OUT endpoint passes report_id == 0 with buffer[0] == HID_PAYLOAD_OUTPUT.
    // Control SET_REPORT passes report_id == HID_PAYLOAD_OUTPUT with payload at buffer[0].
    uint8_t const *payload = nullptr;
    uint16_t payloadLen = 0;

    if (report_id == HID_PAYLOAD_OUTPUT && bufsize >= HEADER_SIZE) {
        payload = buffer;
        payloadLen = bufsize;
    } else if (report_id == 0 && bufsize >= HEADER_SIZE_GET && buffer[0] == HID_PAYLOAD_OUTPUT) {
        payload = buffer + 1;
        payloadLen = bufsize - 1;
    } else {
        return;
    }

    uint8_t type = payload[0];
    uint8_t totallen = payload[1];
    uint8_t len = payload[2];
    if (payloadLen < (uint16_t)(3 + len)) return;

    if (type == PKT_TYPE_START) {
        rxIndex = 0;
        rawLength = totallen;
        isReceiving = true;
    }

    if (isReceiving) {
        if (rxIndex + len > sizeof(rxBuffer)) {
            isReceiving = false;
            return;
        }
        if (len > 0) {
            memcpy(&rxBuffer[rxIndex], &payload[3], len);
            rxIndex += len;
        }
        if (rxIndex >= rawLength) {
            isReceiving = false;
            ProcessFullData(rxBuffer, rawLength);
        }
    }
}

void TinyusbJoystick::ProcessFullData(uint8_t *buf, uint8_t totalLen)
{
    bool packetQueued = false;

    if (totalLen == sizeof(DapActions_t)) {
        DapActions_t tmp;
        memcpy(&tmp, buf, totalLen);
        bool structChecker = (tmp.payloadHeader_st.payloadType_u8 == DAP_PAYLOAD_TYPE_ACTION_U8) &&
                             (tmp.payloadHeader_st.version_u8 == DAP_VERSION_CONFIG_U8);
        uint16_t crc = checksumCal((const uint8_t *)&tmp.payloadHeader_st,
                                   sizeof(tmp.payloadHeader_st) + sizeof(tmp.payloadPedalAction_st));
        if (crc != tmp.payloadFooter_st.checkSum_u16) structChecker = false;
        if (structChecker && tmp.payloadHeader_st.pedalTag_u8 < 8 && actionQueue != nullptr) {
            xQueueSend(actionQueue, &tmp, 0);
            packetQueued = true;
        }
    } else if (totalLen == sizeof(DapConfig_t)) {
        DapConfig_t tmp;
        memcpy(&tmp, buf, totalLen);
        bool structChecker = (tmp.payloadHeader_st.payloadType_u8 == DAP_PAYLOAD_TYPE_CONFIG_U8) &&
                             (tmp.payloadHeader_st.version_u8 == DAP_VERSION_CONFIG_U8);
        uint16_t crc = checksumCal((const uint8_t *)&tmp.payloadHeader_st,
                                   sizeof(tmp.payloadHeader_st) + sizeof(tmp.payloadPedalConfig_st));
        if (crc != tmp.payloadFooter_st.checkSum_u16) structChecker = false;
        if (structChecker && tmp.payloadHeader_st.pedalTag_u8 < 3 && configQueue != nullptr) {
            xQueueSend(configQueue, &tmp, 0);
            packetQueued = true;
        }
    } else if (totalLen == sizeof(DapBridgeState_t) && buf[2] == DAP_PAYLOAD_TYPE_BRIDGE_STATE_U8) {
        DapBridgeState_t tmp;
        memcpy(&tmp, buf, totalLen);
        bool structChecker = (tmp.payloadHeader_st.payloadType_u8 == DAP_PAYLOAD_TYPE_BRIDGE_STATE_U8) &&
                             (tmp.payloadHeader_st.version_u8 == DAP_VERSION_CONFIG_U8);
        uint16_t crc = checksumCal((const uint8_t *)&tmp.payloadHeader_st,
                                   sizeof(tmp.payloadHeader_st) + sizeof(tmp.payloadBridgeState_st));
        if (crc != tmp.payloadFooter_st.checkSum_u16) structChecker = false;
        if (structChecker) {
            memcpy(&tmpBridgeAction, &tmp, totalLen);
            isBridgeActionGet = true;
            packetQueued = true;
        }
    } else if (totalLen == sizeof(DapMacAddresses_t) && buf[2] == DAP_PAYLOAD_TYPE_MAC_ADDRESSES_U8) {
        DapMacAddresses_t tmp;
        memcpy(&tmp, buf, totalLen);
        bool structChecker = (tmp.payloadHeader_st.payloadType_u8 == DAP_PAYLOAD_TYPE_MAC_ADDRESSES_U8) &&
                             (tmp.payloadHeader_st.version_u8 == DAP_VERSION_MAC_ADDRESSES_U8);
        uint16_t crc = checksumCal((const uint8_t *)&tmp.payloadHeader_st,
                                   sizeof(tmp.payloadHeader_st) + sizeof(tmp.payloadMacAddresses_st));
        if (crc != tmp.payloadFooter_st.checkSum_u16) structChecker = false;
        if (structChecker) {
            memcpy(&tmpMacAddresses, &tmp, totalLen);
            isMacAddressesGet = true;
            packetQueued = true;
        }
    } else if (totalLen == sizeof(DapActionOta_t)) {
        DapActionOta_t tmp;
        memcpy(&tmp, buf, totalLen);
        if (tmp.payloadHeader_st.payloadType_u8 == DAP_PAYLOAD_TYPE_ACTION_OTA_U8) {
            memcpy(&tmpOtaAction, &tmp, totalLen);
            isOtaActionGet = true;
            packetQueued = true;
        }
    } else if (totalLen == sizeof(DapWifiChannel_t) && buf[2] == DAP_PAYLOAD_TYPE_WIFI_CHANNEL_U8) {
        DapWifiChannel_t tmp;
        memcpy(&tmp, buf, totalLen);
        bool structChecker = (tmp.payloadHeader_st.payloadType_u8 == DAP_PAYLOAD_TYPE_WIFI_CHANNEL_U8) &&
                             (tmp.payloadHeader_st.version_u8 == DAP_VERSION_CONFIG_U8);
        uint16_t crc = checksumCal((const uint8_t *)&tmp.payloadHeader_st,
                                   sizeof(tmp.payloadHeader_st) + sizeof(tmp.payloadWifiChannel_st));
        if (crc != tmp.payloadFooter_st.checkSum_u16) structChecker = false;
        if (structChecker) {
            memcpy(&tmpWifiChannel, &tmp, totalLen);
            isWifiChannelGet = true;
            packetQueued = true;
        }
    } else if (totalLen == sizeof(DapEffectPipeline_t)) {
        DapEffectPipeline_t tmp;
        memcpy(&tmp, buf, totalLen);
        bool structChecker = (tmp.payloadHeader_st.payloadType_u8 == DAP_PAYLOAD_TYPE_EFFECT_PIPELINE_U8) &&
                             (tmp.payloadHeader_st.version_u8 == DAP_VERSION_CONFIG_U8);
        uint16_t crc = checksumCal((const uint8_t *)&tmp.payloadHeader_st,
                                   sizeof(tmp.payloadHeader_st) + sizeof(tmp.payloadEffectPipeline_st));
        if (crc != tmp.payloadFooter_st.checkSum_u16) structChecker = false;
        if (structChecker) {
            storeEffectPipelineFromHost(tmp);
        }
    } else if (totalLen == sizeof(DAP_servo_config_st_t) && buf[2] == DAP_PAYLOAD_TYPE_SERVO_CONFIG_U8) {
        DAP_servo_config_st_t tmp;
        memcpy(&tmp, buf, totalLen);
        bool structChecker = (tmp.payloadHeader_st.payloadType_u8 == DAP_PAYLOAD_TYPE_SERVO_CONFIG_U8) &&
                             (tmp.payloadHeader_st.version_u8 == DAP_VERSION_CONFIG_U8);
        uint16_t crc = checksumCal((const uint8_t *)&tmp.payloadHeader_st,
                                   sizeof(tmp.payloadHeader_st) + sizeof(tmp.payloadServoConfig_st));
        if (crc != tmp.payloadFooter_st.checkSum_u16) structChecker = false;
        if (structChecker) {
            uint8_t pedalTag = tmp.payloadHeader_st.pedalTag_u8;
            if (pedalTag < 3) {
                memcpy(&dap_servo_config_st[pedalTag], &tmp, totalLen);
                update_servo_config[pedalTag] = true;
                packetQueued = true;
                UartBridge::printf("[L][DIAG] ServoConfig RX from host for Pedal #%d\n", pedalTag);
            }
        } else {
            UartBridge::println("[L][DIAG] ServoConfig RX from host: structChecker FAILED");
        }
    }

    if (packetQueued && rxTaskHandle != nullptr) {
        xTaskNotifyGive(rxTaskHandle);
    }
}

uint16_t TinyusbJoystick::checksumCal(const uint8_t *data, uint16_t length)
{
    uint16_t curr_crc = 0x0000;
    uint8_t sum1 = (uint8_t)curr_crc;
    uint8_t sum2 = (uint8_t)(curr_crc >> 8);
    for (uint16_t index = 0; index < length; index++) {
        sum1 = (sum1 + data[index]) % 255;
        sum2 = (sum2 + sum1) % 255;
    }
    return (uint16_t)((sum2 << 8) | sum1);
}

void TinyusbJoystick::printf(const char *log, ...)
{
    char buffer[235];
    va_list args;
    va_start(args, log);
    int logLen = vsnprintf(buffer, sizeof(buffer), log, args);
    va_end(args);
    if (logLen <= 0) return;
    if (logLen >= (int)sizeof(buffer)) {
        logLen = sizeof(buffer) - 1;
    }

    PayloadHidMessage_t message = {};
    message.payloadType_u8 = DAP_PAYLOAD_TYPE_ESPNOW_LOG_U8;
    message.magicKey1_u8 = ESPNOW_LOG_MAGIC_KEY;
    message.magicKey2_u8 = ESPNOW_LOG_MAGIC_KEY_2;
    message.length_u8 = (uint8_t)logLen;
    memcpy(&message.text_ac, buffer, logLen);
    sendData((const uint8_t *)&message, sizeof(PayloadHidMessage_t));
}
