#include "TinyusbJoystick.h"
#if defined(ARDUINO_ARCH_ESP32)
#include "USB.h"
#endif
#include <cstdint>
#include <cstring>
#include <cstdarg>
#define ESPNOW_LOG_MAGIC_KEY 0x99
#define ESPNOW_LOG_MAGIC_KEY_2 0x97

extern DAP_servo_config_st_t dap_servo_config_st[3];
extern bool update_servo_config[3];
extern void storeEffectPipelineFromHost(const DapEffectPipeline_t &pkt);

TinyusbJoystick* TinyusbJoystick::instance = nullptr;

extern "C" void tud_hid_report_complete_cb(uint8_t itf, uint8_t const* report, uint16_t len)
{
    (void)itf;
    (void)report;
    (void)len;
    if (TinyusbJoystick::instance != nullptr)
    {
        TinyusbJoystick::instance->notifyTxComplete();
    }
}

TinyusbJoystick::TinyusbJoystick() 
{    
    isBridgeActionGet=false;
    isMacAddressesGet=false;
    isOtaActionGet=false;
    isWifiChannelGet=false;
}

void TinyusbJoystick::setRxTaskHandle(TaskHandle_t handle)
{
    rxTaskHandle = handle;
}

void TinyusbJoystick::notifyTxComplete()
{
    if (txCompleteSem == nullptr) return;
    if (xPortInIsrContext())
    {
        BaseType_t woken = pdFALSE;
        xSemaphoreGiveFromISR(txCompleteSem, &woken);
        if (woken == pdTRUE)
        {
            portYIELD_FROM_ISR();
        }
    }
    else
    {
        xSemaphoreGive(txCompleteSem);
    }
}

bool TinyusbJoystick::IsReady()
{
    bool returnValue_b = true;
    if (!TinyUSBDevice.mounted())
    {
        returnValue_b = false;
    }
    if (!usb_hid.ready() || !usb_hid_vendor.ready())
    {
        returnValue_b = false;
    }

    return returnValue_b;
}

void TinyusbJoystick::begin(int VID, int PID)
{
    instance=this;
    if (txMutex == nullptr) txMutex = xSemaphoreCreateMutex();
    if (txCompleteSem == nullptr) txCompleteSem = xSemaphoreCreateBinary();
    if (actionQueue == nullptr) actionQueue = xQueueCreate(16, sizeof(DapActions_t));
    if (configQueue == nullptr) configQueue = xQueueCreate(6, sizeof(DapConfig_t));
    //Serial.println("[L]starting USB joystick");

    // Manual begin() is required on core without built-in support e.g. mbed rp2040
    if (!TinyUSBDevice.isInitialized())
    {
        TinyUSBDevice.begin(0);
    }

    // Clear configuration to ensure no CDC descriptor is included and bDeviceClass is 0
    TinyUSBDevice.clearConfiguration();

    TinyUSBDevice.setID(VID, PID);
    TinyUSBDevice.setDeviceVersion(0x0101);
    TinyUSBDevice.setProductDescriptor("DIY_FFB_PEDAL_JOYSTICK");
    TinyUSBDevice.setManufacturerDescriptor("OPENSOURCE");
    
    static char serialStr[32];
    uint64_t chipid = ESP.getEfuseMac();
    snprintf(serialStr, sizeof(serialStr), "DIY_PEDAL_%04X%08X", (uint16_t)(chipid >> 32), (uint32_t)chipid);
    TinyUSBDevice.setSerialDescriptor(serialStr);

    // Setup HID Gamepad
    usb_hid.setPollInterval(1); // time in ms
    usb_hid.setReportDescriptor(desc_hid_gamepad, sizeof(desc_hid_gamepad));
    usb_hid.begin();

    // Setup HID Vendor
    usb_hid_vendor.enableOutEndpoint(true); 
    usb_hid_vendor.setPollInterval(1); // time in ms
    usb_hid_vendor.setReportDescriptor(desc_hid_vendor, sizeof(desc_hid_vendor));
    usb_hid_vendor.begin();
    usb_hid_vendor.setReportCallback(NULL, TinyusbJoystick::context_callback);

#if defined(ARDUINO_ARCH_ESP32)
    if (!TinyUSBDevice.isInitialized())
    {
        USB.begin();
    }
#endif

    // If already enumerated, additional class driverr begin() e.g msc, hid, midi won't take effect until re-enumeration
    if (TinyUSBDevice.mounted())
    {
        TinyUSBDevice.detach();
        delay(10);
        TinyUSBDevice.attach();
        
    }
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
    usb_hid.sendReport(JOYSTICK_STRUCT, &hid_report, sizeof(hid_report));
}

bool TinyusbJoystick::sendData(uint8_t* data, size_t totalLen) 
{
    if (data == nullptr || totalLen == 0 || !TinyUSBDevice.mounted())
    {
        return false;
    }

    if (txMutex != nullptr && xSemaphoreTake(txMutex, pdMS_TO_TICKS(50)) != pdTRUE)
    {
        return false;
    }

    bool success = true;
    size_t offset = 0;
    const uint32_t timeout_ms = 20;

    while (offset < totalLen) 
    {
        uint8_t report[PACKET_SIZE]; 
        memset(report, 0, PACKET_SIZE); 
        size_t chunkLen = totalLen - offset;
        if (chunkLen > PAYLOAD_SIZE) chunkLen = PAYLOAD_SIZE; 

        uint8_t type = (offset == 0) ? PKT_TYPE_START : PKT_TYPE_CONT;
        report[0] = type;
        report[1] = (uint8_t)totalLen; 
        report[2] = (uint8_t)chunkLen; 
        memcpy(&report[3], &data[offset], chunkLen);

        uint32_t start_time = millis();
        while (!usb_hid_vendor.ready()) 
        {
            if (millis() - start_time >= timeout_ms) 
            {
                success = false;
                break;
            }
            if (txCompleteSem != nullptr)
            {
                xSemaphoreTake(txCompleteSem, pdMS_TO_TICKS(2));
            }
            else
            {
                taskYIELD();
            }
        }

        if (!success)
        {
            break;
        }

        if (txCompleteSem != nullptr)
        {
            // Clear any stale completion signal before queuing the next IN report.
            xSemaphoreTake(txCompleteSem, 0);
        }

        if (!usb_hid_vendor.sendReport(HID_PAYLOAD_INPUT, report, PACKET_SIZE))
        {
            success = false;
            break;
        }
        offset += chunkLen;
    }

    if (txMutex != nullptr)
    {
        xSemaphoreGive(txMutex);
    }
    return success;
}

void TinyusbJoystick::onHIDReceived(uint8_t report_id, hid_report_type_t report_type, uint8_t const* buffer, uint16_t bufsize) 
{
    //isGetData=true;
    buffSizeDis=bufsize;
    reportID=report_id;
    reportType=report_type;
    memcpy(&buffDis[0], &buffer[0], bufsize);
    if (report_type != HID_REPORT_TYPE_OUTPUT || buffer[0] != HID_PAYLOAD_OUTPUT) return;
    if (bufsize < HEADER_SIZE) return;

    uint8_t type = buffer[1];
    uint8_t totallen = buffer[2];
    uint8_t len = buffer[3];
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
            memcpy(&rxBuffer[rxIndex], &buffer[HEADER_SIZE_GET], len);
            rxIndex += len;
        }
        if (rxIndex >= rawLength) {
            isReceiving = false;
            ProcessFullData(rxBuffer, rawLength);
        }
    }
}
void TinyusbJoystick::context_callback(uint8_t report_id, hid_report_type_t report_type, uint8_t const* buffer, uint16_t bufsize) 
{
    if (instance != nullptr) {
        instance->onHIDReceived(report_id, report_type, buffer, bufsize);
    }
}

void TinyusbJoystick::ProcessFullData(uint8_t *rxBuffer, uint8_t totalLen)
{
    bool packetQueued = false;

    if(totalLen== sizeof(DapActions_t))
    {
        DapActions_t tmp;
        memcpy(&tmp, rxBuffer, totalLen);
        bool structChecker= true;
        if(tmp.payloadHeader_st.payloadType_u8 !=DAP_PAYLOAD_TYPE_ACTION_U8 ) structChecker = false;
        if(tmp.payloadHeader_st.version_u8 !=DAP_VERSION_CONFIG_U8 ) structChecker = false;
        uint16_t crc = checksumCal((uint8_t*)(&(tmp.payloadHeader_st)), sizeof(tmp.payloadHeader_st) + sizeof(tmp.payloadPedalAction_st));
        if(crc != tmp.payloadFooter_st.checkSum_u16) structChecker = false;
        if(structChecker && tmp.payloadHeader_st.pedalTag_u8 < 8 && actionQueue != nullptr)
        {
            xQueueSend(actionQueue, &tmp, 0);
            packetQueued = true;
        }
    }
    else if(totalLen== sizeof(DapConfig_t))
    {
        DapConfig_t tmp;
        memcpy(&tmp, rxBuffer, totalLen);
        bool structChecker= true;
        if(tmp.payloadHeader_st.payloadType_u8 !=DAP_PAYLOAD_TYPE_CONFIG_U8 ) structChecker = false;
        if(tmp.payloadHeader_st.version_u8 !=DAP_VERSION_CONFIG_U8 ) structChecker = false;
        uint16_t crc = checksumCal((uint8_t*)(&(tmp.payloadHeader_st)), sizeof(tmp.payloadHeader_st) + sizeof(tmp.payloadPedalConfig_st));
        if(crc != tmp.payloadFooter_st.checkSum_u16) structChecker = false;
        if(structChecker && tmp.payloadHeader_st.pedalTag_u8 < 3 && configQueue != nullptr)
        {
            xQueueSend(configQueue, &tmp, 0);
            packetQueued = true;
        }
    }
    // DapBridgeState_t and DapMacAddresses_t are both 48 bytes; disambiguate via payloadType_u8 (byte 2).
    else if(totalLen == sizeof(DapBridgeState_t) && rxBuffer[2] == DAP_PAYLOAD_TYPE_BRIDGE_STATE_U8)
    {
        DapBridgeState_t tmp;
        memcpy(&tmp, rxBuffer, totalLen);
        bool structChecker= true;
        if(tmp.payloadHeader_st.payloadType_u8 !=DAP_PAYLOAD_TYPE_BRIDGE_STATE_U8 ) structChecker = false;
        if(tmp.payloadHeader_st.version_u8 !=DAP_VERSION_CONFIG_U8 ) structChecker = false;
        uint16_t crc = checksumCal((uint8_t*)(&(tmp.payloadHeader_st)), sizeof(tmp.payloadHeader_st) + sizeof(tmp.payloadBridgeState_st));
        if(crc != tmp.payloadFooter_st.checkSum_u16) structChecker = false;
        if(structChecker)
        {
            memcpy(&tmpBridgeAction, &tmp, totalLen);
            isBridgeActionGet = true;
            packetQueued = true;
        }
    }
    else if(totalLen == sizeof(DapMacAddresses_t) && rxBuffer[2] == DAP_PAYLOAD_TYPE_MAC_ADDRESSES_U8)
    {
        DapMacAddresses_t tmp;
        memcpy(&tmp, rxBuffer, totalLen);
        bool structChecker = true;
        if(tmp.payloadHeader_st.payloadType_u8 != DAP_PAYLOAD_TYPE_MAC_ADDRESSES_U8) structChecker = false;
        if(tmp.payloadHeader_st.version_u8 != DAP_VERSION_MAC_ADDRESSES_U8) structChecker = false;
        uint16_t crc = checksumCal((uint8_t*)(&(tmp.payloadHeader_st)), sizeof(tmp.payloadHeader_st) + sizeof(tmp.payloadMacAddresses_st));
        if(crc != tmp.payloadFooter_st.checkSum_u16) structChecker = false;
        if(structChecker)
        {
            memcpy(&tmpMacAddresses, &tmp, totalLen);
            isMacAddressesGet = true;
            packetQueued = true;
        }
    }
    else if(totalLen == sizeof(DapActionOta_t))
    {
        DapActionOta_t tmp;
        memcpy(&tmp, rxBuffer, totalLen);
        bool structChecker= true;
        if(tmp.payloadHeader_st.payloadType_u8 !=DAP_PAYLOAD_TYPE_ACTION_OTA_U8 ) structChecker = false;
        if(structChecker)
        {
            memcpy(&tmpOtaAction, &tmp, totalLen);
            isOtaActionGet = true;
            packetQueued = true;
        }
    }
    // DapWifiChannel_t and DAP_servo_config_st_t are both 52 bytes; disambiguate via payloadType_u8 (byte 2).
    else if(totalLen == sizeof(DapWifiChannel_t) && rxBuffer[2] == DAP_PAYLOAD_TYPE_WIFI_CHANNEL_U8)
    {
        DapWifiChannel_t tmp;
        memcpy(&tmp, rxBuffer, totalLen);
        bool structChecker = true;
        if(tmp.payloadHeader_st.payloadType_u8 != DAP_PAYLOAD_TYPE_WIFI_CHANNEL_U8) structChecker = false;
        if(tmp.payloadHeader_st.version_u8 != DAP_VERSION_CONFIG_U8) structChecker = false;
        uint16_t crc = checksumCal((uint8_t*)(&(tmp.payloadHeader_st)), sizeof(tmp.payloadHeader_st) + sizeof(tmp.payloadWifiChannel_st));
        if(crc != tmp.payloadFooter_st.checkSum_u16) structChecker = false;
        if(structChecker)
        {
            memcpy(&tmpWifiChannel, &tmp, totalLen);
            isWifiChannelGet = true;
            packetQueued = true;
        }
    }
    else if(totalLen == sizeof(DapEffectPipeline_t))
    {
        DapEffectPipeline_t tmp;
        memcpy(&tmp, rxBuffer, totalLen);
        bool structChecker = true;
        if(tmp.payloadHeader_st.payloadType_u8 != DAP_PAYLOAD_TYPE_EFFECT_PIPELINE_U8) structChecker = false;
        if(tmp.payloadHeader_st.version_u8 != DAP_VERSION_CONFIG_U8) structChecker = false;
        uint16_t crc = checksumCal((uint8_t*)(&(tmp.payloadHeader_st)), sizeof(tmp.payloadHeader_st) + sizeof(tmp.payloadEffectPipeline_st));
        if(crc != tmp.payloadFooter_st.checkSum_u16) structChecker = false;
        if(structChecker)
        {
            storeEffectPipelineFromHost(tmp);
        }
    }
    else if(totalLen == sizeof(DAP_servo_config_st_t) && rxBuffer[2] == DAP_PAYLOAD_TYPE_SERVO_CONFIG_U8)
    {
        DAP_servo_config_st_t tmp;
        memcpy(&tmp, rxBuffer, totalLen);
        bool structChecker = true;
        if(tmp.payloadHeader_st.payloadType_u8 != DAP_PAYLOAD_TYPE_SERVO_CONFIG_U8) structChecker = false;
        if(tmp.payloadHeader_st.version_u8 != DAP_VERSION_CONFIG_U8) structChecker = false;
        uint16_t crc = checksumCal((uint8_t*)(&(tmp.payloadHeader_st)), sizeof(tmp.payloadHeader_st) + sizeof(tmp.payloadServoConfig_st));
        if(crc != tmp.payloadFooter_st.checkSum_u16) structChecker = false;
        if(structChecker)
        {
            uint8_t pedalTag = tmp.payloadHeader_st.pedalTag_u8;
            if(pedalTag < 3)
            {
                // Setze globale Variablen (wie update_servo_config), die in hidCommunicaitonRxTask abgefragt werden
                memcpy(&dap_servo_config_st[pedalTag], &tmp, totalLen);
                update_servo_config[pedalTag] = true;
                packetQueued = true;
                // TEMP DIAGNOSTIC (unconditional - "Load From Servo" is rare/
                // user-triggered from the host, not continuous). Remove once
                // wireless servo register exchange is confirmed fixed.
                Serial.printf("[L][DIAG] ServoConfig RX from host for Pedal #%d\n", pedalTag);
            }
        }
        else
        {
            Serial.println("[L][DIAG] ServoConfig RX from host: structChecker FAILED");
        }
    }

    if (packetQueued && rxTaskHandle != nullptr)
    {
        xTaskNotifyGive(rxTaskHandle);
    }
}

uint16_t TinyusbJoystick::checksumCal(uint8_t * data, uint16_t length)
{
   uint16_t curr_crc = 0x0000;
   uint8_t sum1 = (uint8_t) curr_crc;
   uint8_t sum2 = (uint8_t) (curr_crc >> 8);
   int index;
   for(index = 0; index < length; index = index+1)
   {
      sum1 = (sum1 + data[index]) % 255;
      sum2 = (sum2 + sum1) % 255;
   }
   return (sum2 << 8) | sum1;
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
    PayloadHidMessage_t message;
  message.payloadType_u8 = DAP_PAYLOAD_TYPE_ESPNOW_LOG_U8;
  message.magicKey1_u8 = ESPNOW_LOG_MAGIC_KEY;
  message.magicKey2_u8 = ESPNOW_LOG_MAGIC_KEY_2;
  message.length_u8 = (uint8_t)logLen;
  memcpy(&message.text_ac, buffer, logLen);
    sendData((uint8_t*)&message, sizeof(PayloadHidMessage_t));
  
  //delay(1);
}
