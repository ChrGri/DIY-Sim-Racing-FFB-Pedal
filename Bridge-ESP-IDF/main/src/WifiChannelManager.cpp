#include "WifiChannelManager.h"
#include "BridgeShared.h"
#include "JoystickController.h"
#include "NvsStorage.h"
#include "UartSerial.h"
#include "WirelessCommunication_bridge.h"

#include <cstdio>
#include <DiyActivePedal_types.h>
#include "esp_wifi.h"
#include "freertos/FreeRTOS.h"
#include "freertos/task.h"

void WifiChannelManager::handleScanRequest()
{
    Serial.println("[L]Scanning Wi-Fi channels...");

    wifi_scan_config_t scanCfg = {};
    scanCfg.show_hidden = true;
    scanCfg.scan_type = WIFI_SCAN_TYPE_ACTIVE;

    int apCount[15] = {0};
    int bestRssi[15];
    for (int i = 0; i < 15; i++) bestRssi[i] = -120;
    int score[15] = {0};

    if (esp_wifi_scan_start(&scanCfg, true) == ESP_OK) {
        uint16_t apNum = 0;
        esp_wifi_scan_get_ap_num(&apNum);
        if (apNum > 0) {
            uint16_t maxRecords = (apNum > 64) ? 64 : apNum;
            wifi_ap_record_t *records = new wifi_ap_record_t[maxRecords];
            if (records != nullptr) {
                if (esp_wifi_scan_get_ap_records(&maxRecords, records) == ESP_OK) {
                    for (uint16_t i = 0; i < maxRecords; i++) {
                        int ch = records[i].primary;
                        int rssi = records[i].rssi;
                        if (ch >= 1 && ch <= 13) {
                            apCount[ch]++;
                            if (rssi > bestRssi[ch]) bestRssi[ch] = rssi;
                            int weight = clampInt((rssi + 110) / 2, 5, 50);
                            score[ch] += weight;
                            if (ch > 1)  score[ch - 1] += weight / 2;
                            if (ch < 13) score[ch + 1] += weight / 2;
                            if (ch > 2)  score[ch - 2] += weight / 4;
                            if (ch < 12) score[ch + 2] += weight / 4;
                        }
                    }
                }
                delete[] records;
            }
        }
    }

    esp_wifi_set_channel(wirelessComm.getChannel(), WIFI_SECOND_CHAN_NONE);

    uint8_t recommended = 1;
    int minScore = score[1];
    for (uint8_t ch = 2; ch <= 13; ch++) {
        if (score[ch] < minScore) {
            minScore = score[ch];
            recommended = ch;
        }
    }

    DapWifiChannel_t resp = {};
    resp.payloadHeader_st.startOfFrame0_u8 = SOF_BYTE_0_U8;
    resp.payloadHeader_st.startOfFrame1_u8 = SOF_BYTE_1_U8;
    resp.payloadHeader_st.payloadType_u8 = DAP_PAYLOAD_TYPE_WIFI_CHANNEL_U8;
    resp.payloadHeader_st.version_u8 = DAP_VERSION_CONFIG_U8;
    resp.payloadHeader_st.pedalTag_u8 = 3;
    resp.payloadWifiChannel_st.command_u8 = WIFI_CH_CMD_SCAN_RES;
    resp.payloadWifiChannel_st.currentChannel_u8 = wirelessComm.getChannel();
    resp.payloadWifiChannel_st.recommendedChannel_u8 = recommended;
    for (uint8_t ch = 1; ch <= 13; ch++) {
        uint8_t idx = ch - 1;
        resp.payloadWifiChannel_st.channelRssi_ai8[idx] = (bestRssi[ch] > -120) ? (int8_t)bestRssi[ch] : (int8_t)0;
        resp.payloadWifiChannel_st.channelApCount_au8[idx] = (uint8_t)clampInt(apCount[ch], 0, 255);
        resp.payloadWifiChannel_st.channelApScore_au8[idx] = (uint8_t)clampInt(score[ch], 0, 100);
    }
    resp.payloadFooter_st.enfOfFrame0_u8 = EOF_BYTE_0_U8;
    resp.payloadFooter_st.enfOfFrame1_u8 = EOF_BYTE_1_U8;
    resp.payloadFooter_st.checkSum_u16 = checksumCalculator(
        (uint8_t *)&resp.payloadHeader_st,
        sizeof(resp.payloadHeader_st) + sizeof(resp.payloadWifiChannel_st));

    tinyusbJoystick_.sendData((const uint8_t *)&resp, sizeof(DapWifiChannel_t));
    Serial.printf("[L]Scan done. Best channel: %d (score %d)\n", recommended, minScore);
}

void WifiChannelManager::handleSetChannelRequest(uint8_t newChannel)
{
    if (newChannel < 1 || newChannel > 14) return;
    Serial.printf("[L]Switching Wi-Fi channel from %d to %d...\n", wirelessComm.getChannel(), newChannel);
    tinyusbJoystick_.printf("Step 1: Notifying pedals %d -> %d...", wirelessComm.getChannel(), newChannel);

    DapWifiChannel_t fwd = {};
    fwd.payloadHeader_st.startOfFrame0_u8 = SOF_BYTE_0_U8;
    fwd.payloadHeader_st.startOfFrame1_u8 = SOF_BYTE_1_U8;
    fwd.payloadHeader_st.payloadType_u8 = DAP_PAYLOAD_TYPE_WIFI_CHANNEL_U8;
    fwd.payloadHeader_st.version_u8 = DAP_VERSION_CONFIG_U8;
    fwd.payloadHeader_st.pedalTag_u8 = 3;
    fwd.payloadWifiChannel_st.command_u8 = WIFI_CH_CMD_SET_REQ;
    fwd.payloadWifiChannel_st.currentChannel_u8 = newChannel;
    fwd.payloadWifiChannel_st.recommendedChannel_u8 = newChannel;
    fwd.payloadFooter_st.enfOfFrame0_u8 = EOF_BYTE_0_U8;
    fwd.payloadFooter_st.enfOfFrame1_u8 = EOF_BYTE_1_U8;
    fwd.payloadFooter_st.checkSum_u16 = checksumCalculator(
        (uint8_t *)&fwd.payloadHeader_st,
        sizeof(fwd.payloadHeader_st) + sizeof(fwd.payloadWifiChannel_st));

    // Step 1: Notify all paired pedals on the OLD channel first
    for (int i = 0; i < 4; i++) {
        for (int p = 0; p < 3; p++) {
            const uint8_t *mac = wirelessComm.getPedalMac((uint8_t)p);
            if (!isAllZeroMac(mac)) {
                esp_err_t res = wirelessComm.sendToWithRetry(mac, (const uint8_t *)&fwd, sizeof(DapWifiChannel_t), 60);
                if (i == 0) {
                    tinyusbJoystick_.printf("CH SET_REQ -> Slot%d res=%s", p, esp_err_to_name(res));
                }
                vTaskDelay(pdMS_TO_TICKS(20));
            }
        }
        vTaskDelay(pdMS_TO_TICKS(50));
    }

    // Wait for pedals to finish switching channel before Bridge moves off the old channel
    vTaskDelay(pdMS_TO_TICKS(150));

    // Step 2: Switch Bridge channel and persist to NVS
    tinyusbJoystick_.printf("Step 2: Switching Bridge -> CH %d", newChannel);
    nvsStorage.saveWifiChannel(newChannel);
    wirelessComm.setChannel(newChannel);
    esp_wifi_set_channel(newChannel, WIFI_SECOND_CHAN_NONE);

    fwd.payloadWifiChannel_st.command_u8 = WIFI_CH_CMD_SET_ACK;
    fwd.payloadWifiChannel_st.currentChannel_u8 = newChannel;
    fwd.payloadFooter_st.checkSum_u16 = checksumCalculator(
        (uint8_t *)&fwd.payloadHeader_st,
        sizeof(fwd.payloadHeader_st) + sizeof(fwd.payloadWifiChannel_st));

    tinyusbJoystick_.sendData((const uint8_t *)&fwd, sizeof(DapWifiChannel_t));
    Serial.printf("[L]Wi-Fi channel successfully switched to %d.\n", newChannel);
}

void WifiChannelManager::sendChannelStatus()
{
    DapWifiChannel_t fwd = {};
    fwd.payloadHeader_st.startOfFrame0_u8 = SOF_BYTE_0_U8;
    fwd.payloadHeader_st.startOfFrame1_u8 = SOF_BYTE_1_U8;
    fwd.payloadHeader_st.payloadType_u8 = DAP_PAYLOAD_TYPE_WIFI_CHANNEL_U8;
    fwd.payloadHeader_st.version_u8 = DAP_VERSION_CONFIG_U8;
    fwd.payloadHeader_st.pedalTag_u8 = 3;
    fwd.payloadWifiChannel_st.command_u8 = WIFI_CH_CMD_SET_ACK;
    fwd.payloadWifiChannel_st.currentChannel_u8 = wirelessComm.getChannel();
    fwd.payloadWifiChannel_st.recommendedChannel_u8 = wirelessComm.getChannel();
    fwd.payloadFooter_st.enfOfFrame0_u8 = EOF_BYTE_0_U8;
    fwd.payloadFooter_st.enfOfFrame1_u8 = EOF_BYTE_1_U8;
    fwd.payloadFooter_st.checkSum_u16 = checksumCalculator(
        (uint8_t *)&fwd.payloadHeader_st,
        sizeof(fwd.payloadHeader_st) + sizeof(fwd.payloadWifiChannel_st));

    tinyusbJoystick_.sendData((const uint8_t *)&fwd, sizeof(DapWifiChannel_t));
}
