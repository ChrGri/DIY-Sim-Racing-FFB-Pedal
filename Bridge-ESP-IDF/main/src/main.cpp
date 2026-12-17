#include <algorithm>
#include <cmath>
#include <cstdint>
#include <cstdio>
#include <cstring>

#include "freertos/FreeRTOS.h"
#include "freertos/queue.h"
#include "freertos/task.h"

#include "esp_err.h"
#include "esp_mac.h"
#include "esp_system.h"
#include "esp_timer.h"
#include "esp_wifi.h"
#include "soc/rtc_cntl_reg.h"
#include "soc/soc.h"

#include <DiyActivePedal_types.h>
#include <MovingAverageFilter.h>
#include <TaskScheduler.h>

#include "BoardConfig.h"
#include "JoystickController.h"
#include "LedStatus.h"
#include "NvsStorage.h"
#include "UartBridge.h"
#include "WirelessCommunication_bridge.h"

// ---------------------------------------------------------------------------
// Global state
// ---------------------------------------------------------------------------
static uint8_t s_versionMajor = 0;
static uint8_t s_versionMinor = 0;
static uint8_t s_versionPatch = 0;

DapConfig_t dap_config_st[3] = {};
DapStateBasic_t dap_state_basic_st[3] = {};
DapStateExtended_t dap_state_extended_st[3] = {};
DapActions_t dap_actions_st[3] = {};
DapBridgeState_t dap_bridge_state_st = {};
DapBridgeState_t dap_bridge_state_lcl = {};
DapConfig_t dap_config_st_Clu = {};
DapConfig_t dap_config_st_Brk = {};
DapConfig_t dap_config_st_Gas = {};
DapConfig_t dap_config_st_Temp = {};
DapActionOta_t dap_action_ota_st = {};

DAP_servo_config_st_t dap_servo_config_st[3] = {};
DAP_servo_config_st_t dap_servo_config_response_st[3] = {};
bool update_servo_config[3] = {false, false, false};
bool send_servo_config_to_host[3] = {false, false, false};

DapEffectPipeline_t dap_effect_pipeline_st[3][EFFECT_PIPELINE_CHANNELS_U8] = {};
volatile bool update_effect_pipeline[3][EFFECT_PIPELINE_CHANNELS_U8] = {};

static EspPairingReg_t g_espPairingReg_st = {};
static bool configUpdateAvailable[3] = {false, false, false};
static bool dap_action_update[3] = {false, false, false};
static MovingAverageFilter rssi_filter(30);
static TaskScheduler taskScheduler;

static bool firstDebugMessage_b = false;
static bool isBridgeInDebugMode_b = false;
static bool basic_rssi_update = false;
static bool PedalUpdateIntervalPrint_b = false;
static uint32_t bridge_state_last_update = 0;
static uint32_t PedalUpdateLast = 0;

// ---------------------------------------------------------------------------
// Helpers
// ---------------------------------------------------------------------------
static inline uint32_t getMillis()
{
    return (uint32_t)(esp_timer_get_time() / 1000ULL);
}

static inline int clampInt(int val, int lo, int hi)
{
    if (val < lo) return lo;
    if (val > hi) return hi;
    return val;
}

uint16_t checksumCalculator(uint8_t *data, uint16_t length)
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

void storeEffectPipelineFromHost(const DapEffectPipeline_t &pkt)
{
    uint8_t pedalIdx = pkt.payloadHeader_st.pedalTag_u8;
    uint8_t channel = pkt.payloadEffectPipeline_st.channel_u8;
    if (pedalIdx < 3 && channel < EFFECT_PIPELINE_CHANNELS_U8) {
        memcpy(&dap_effect_pipeline_st[pedalIdx][channel], &pkt, sizeof(DapEffectPipeline_t));
        update_effect_pipeline[pedalIdx][channel] = true;
    }
}

static void syncPairingTableToPedals()
{
    DapAssignmentReg_t pairSync = {};
    pairSync.payloadType_u8 = DAP_PAYLOAD_TYPE_ASSIGNMENT_U8;
    pairSync.magicKey_u8 = ESPNOW_ASSIGNMENT_MAGIC_KEY_U8;
    pairSync.isAdvancedPaired_u8 = 1;

    for (int p = 0; p < 3; p++) {
        if (!isAllZeroMac(wirelessComm.getPedalMac(p))) {
            pairSync.pairStatus_au8[p] = 1;
            memcpy(pairSync.pairedMac_aau8[p], wirelessComm.getPedalMac(p), 6);
        } else {
            pairSync.pairStatus_au8[p] = 0;
            memset(pairSync.pairedMac_aau8[p], 0, 6);
        }
    }
    pairSync.pairStatus_au8[3] = 1;
    memcpy(pairSync.pairedMac_aau8[3], wirelessComm.getOwnMac(), 6);

    for (int p = 0; p < 3; p++) {
        if (pairSync.pairStatus_au8[p] == 1) {
            pairSync.deviceId_u8 = (uint8_t)p;
            wirelessComm.sendAssignmentSync(pairSync);
        }
    }
}

static void clearPedalAssignmentAction(uint8_t targetIdx, const DapActions_t &action)
{
    if (targetIdx > 2) return;

    uint8_t targetMac[6] = {0};
    bool hasMac = !isAllZeroMac(wirelessComm.getPedalMac(targetIdx));
    if (hasMac) {
        memcpy(targetMac, wirelessComm.getPedalMac(targetIdx), 6);
    } else if (!isAllZeroMac(g_espPairingReg_st.pairMac_aau8[targetIdx])) {
        hasMac = true;
        memcpy(targetMac, g_espPairingReg_st.pairMac_aau8[targetIdx], 6);
    }

    if (hasMac) {
        wirelessComm.sendUnicastRetry(targetMac, (const uint8_t *)&action, sizeof(DapActions_t), 5, 20);
    }

    g_espPairingReg_st.pairStatus_au8[targetIdx] = 0;
    memset(g_espPairingReg_st.pairMac_aau8[targetIdx], 0, 6);
    NvsStorage::storePairingReg(g_espPairingReg_st);

    uint8_t zeroMac[6] = {0};
    wirelessComm.setPedalMac(targetIdx, zeroMac);
    dap_bridge_state_st.payloadBridgeState_st.pedalAvailability_au8[targetIdx] = 0;

    UartBridge::printf("[L]Cleared assignment for pedal %d and sent CLEAR_ASSIGNMENT action\n", targetIdx);
    syncPairingTableToPedals();
}

static void queuePedalAction(int pedalIdx, const DapActions_t &incoming)
{
    DapActions_t merged = incoming;
    if (dap_action_update[pedalIdx]) {
        const PayloadPedalAction_t &pending = dap_actions_st[pedalIdx].payloadPedalAction_st;
        bool changed = false;
        if (pending.returnPedalConfig_u8 != 0 && merged.payloadPedalAction_st.returnPedalConfig_u8 == 0) {
            merged.payloadPedalAction_st.returnPedalConfig_u8 = pending.returnPedalConfig_u8;
            changed = true;
        }
        if (pending.systemAction_u8 != 0 && merged.payloadPedalAction_st.systemAction_u8 == 0) {
            merged.payloadPedalAction_st.systemAction_u8 = pending.systemAction_u8;
            changed = true;
        }
        if (changed) {
            merged.payloadFooter_st.checkSum_u16 = checksumCalculator(
                (uint8_t *)&merged.payloadHeader_st,
                sizeof(merged.payloadHeader_st) + sizeof(merged.payloadPedalAction_st));
        }
    }
    memcpy(&dap_actions_st[pedalIdx], &merged, sizeof(DapActions_t));
    dap_action_update[pedalIdx] = true;
}

static void pushPedalAssignmentAction(uint8_t sourceTag, uint8_t newRole, const DapActions_t &action)
{
    if (newRole > 2) {
        UartBridge::printf("[L]pushPedalAssignmentAction: invalid target role %d\n", newRole);
        return;
    }
    if (sourceTag > 7) {
        UartBridge::printf("[L]pushPedalAssignmentAction: invalid source tag %d\n", sourceTag);
        return;
    }

    uint8_t targetMac[6] = {0};
    bool foundMac = (sourceTag < 3) && !isAllZeroMac(wirelessComm.getPedalMac(sourceTag));
    if (foundMac) {
        memcpy(targetMac, wirelessComm.getPedalMac(sourceTag), 6);
    } else {
        UartBridge::printf("[L]pushPedalAssignmentAction: No MAC known for tag %d\n", sourceTag);
        return;
    }

    wirelessComm.sendUnicastRetry(targetMac, (const uint8_t *)&action, sizeof(DapActions_t), 3, 20);
    UartBridge::printf("[L]Assignment action sent to pedal: %02X:%02X:%02X:%02X:%02X:%02X, new role: %d\n",
                       targetMac[0], targetMac[1], targetMac[2], targetMac[3], targetMac[4], targetMac[5], newRole);

    if (sourceTag != newRole) {
        wirelessComm.setPedalMac(newRole, targetMac);
        if (sourceTag >= 3) {
            uint8_t zeroMac[6] = {0};
            wirelessComm.setPedalMac(sourceTag, zeroMac);
        }
        memcpy(g_espPairingReg_st.pairMac_aau8[newRole], targetMac, 6);
        g_espPairingReg_st.pairStatus_au8[newRole] = 1;
        NvsStorage::storePairingReg(g_espPairingReg_st);
        syncPairingTableToPedals();
    }
}

// ---------------------------------------------------------------------------
// Pedal Heap Stats & Log Filtering
// ---------------------------------------------------------------------------
struct PedalHeapStats {
    uint32_t count;
    double meanFree;
    double m2Free;
    uint32_t firstFree;
    uint32_t lastFree;
    uint32_t minFree;
    uint32_t maxFree;
    uint32_t pedalMinEver;
    uint32_t lastBlk;
    uint32_t lastSent;
};

static PedalHeapStats g_pedalHeapStats[3] = {};

static int updatePedalHeapStatsFromLog(const char *text)
{
    int pedalId = -1;
    unsigned int freeVal = 0, minVal = 0, blkVal = 0, sentVal = 0;
    if (sscanf(text, "Pedal:%d [HEAP] free=%u min=%u blk=%u Sent=%u",
               &pedalId, &freeVal, &minVal, &blkVal, &sentVal) == 5 &&
        pedalId >= 0 && pedalId < 3) {
        PedalHeapStats &s = g_pedalHeapStats[pedalId];
        if (s.count == 0) {
            s.firstFree = freeVal;
            s.minFree = freeVal;
            s.maxFree = freeVal;
        } else {
            if (freeVal < s.minFree) s.minFree = freeVal;
            if (freeVal > s.maxFree) s.maxFree = freeVal;
        }
        s.count++;
        double delta = (double)freeVal - s.meanFree;
        s.meanFree += delta / (double)s.count;
        double delta2 = (double)freeVal - s.meanFree;
        s.m2Free += delta * delta2;
        s.lastFree = freeVal;
        s.pedalMinEver = minVal;
        s.lastBlk = blkVal;
        s.lastSent = sentVal;
        return pedalId;
    }
    return -1;
}

static void printPedalHeapStatsForPedal(int i)
{
    if (i < 0 || i >= 3) return;
    const PedalHeapStats &s = g_pedalHeapStats[i];
    if (s.count == 0) return;
    double varFree = (s.count > 1) ? (s.m2Free / (double)(s.count - 1)) : 0.0;
    double stdFree = (varFree > 0.0) ? std::sqrt(varFree) : 0.0;
    int32_t netDelta = (int32_t)s.lastFree - (int32_t)s.firstFree;
    tinyusbJoystick_.printf(
        "Pedal:%d [HEAP STATS] n=%lu avg=%.1f std=%.1f min=%lu max=%lu hwMin=%lu blk=%lu delta=%ld Sent=%lu",
        i, (unsigned long)s.count, s.meanFree, stdFree,
        (unsigned long)s.minFree, (unsigned long)s.maxFree,
        (unsigned long)s.pedalMinEver, (unsigned long)s.lastBlk,
        (long)netDelta, (unsigned long)s.lastSent);
}

static void printPedalHeapStats()
{
    for (int i = 0; i < 3; i++) {
        printPedalHeapStatsForPedal(i);
    }
}

static bool shouldForwardBridgeLog(const PayloadHidMessage_t &msg, int *outHeapPedalId = nullptr)
{
    if (outHeapPedalId) *outHeapPedalId = -1;
    char buf[sizeof(msg.text_ac)];
    memcpy(buf, msg.text_ac, sizeof(msg.text_ac) - 1);
    buf[sizeof(msg.text_ac) - 1] = '\0';
    if (strstr(buf, "[HEAP]") != nullptr) {
        int pedalId = updatePedalHeapStatsFromLog(buf);
        if (outHeapPedalId) *outHeapPedalId = pedalId;
        return isBridgeInDebugMode_b;
    }
    return true;
}

// ---------------------------------------------------------------------------
// Wi-Fi Scan & Channel Switch (pure ESP-IDF)
// ---------------------------------------------------------------------------
static inline size_t getExpectedPacketSize(uint8_t payloadType)
{
    switch (payloadType) {
        case DAP_PAYLOAD_TYPE_WIFI_CHANNEL_U8:  return sizeof(DapWifiChannel_t);
        case DAP_PAYLOAD_TYPE_MAC_ADDRESSES_U8: return sizeof(DapMacAddresses_t);
        default:                                return 0;
    }
}

static void handleWifiScanRequest(bool isHid)
{
    UartBridge::println("[L]Scanning Wi-Fi channels...");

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

    if (isHid) {
        tinyusbJoystick_.sendData((const uint8_t *)&resp, sizeof(DapWifiChannel_t));
    } else {
        UartBridge::write((const uint8_t *)&resp, sizeof(DapWifiChannel_t));
    }
    UartBridge::printf("[L]Scan done. Best channel: %d (score %d)\n", recommended, minScore);
}

static void handleWifiSetChannelRequest(uint8_t newChannel, bool isHid)
{
    if (newChannel < 1 || newChannel > 14) return;
    UartBridge::printf("[L]Switching Wi-Fi channel from %d to %d...\n", wirelessComm.getChannel(), newChannel);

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

    wirelessComm.sendToAllKnownPedalsRetry((const uint8_t *)&fwd, sizeof(DapWifiChannel_t), 4, 50);

    NvsStorage::saveWifiChannel(newChannel);
    wirelessComm.setChannel(newChannel);

    vTaskDelay(pdMS_TO_TICKS(20));
    esp_wifi_set_channel(newChannel, WIFI_SECOND_CHAN_NONE);

    fwd.payloadWifiChannel_st.command_u8 = WIFI_CH_CMD_SET_ACK;
    fwd.payloadWifiChannel_st.currentChannel_u8 = newChannel;
    fwd.payloadFooter_st.checkSum_u16 = checksumCalculator(
        (uint8_t *)&fwd.payloadHeader_st,
        sizeof(fwd.payloadHeader_st) + sizeof(fwd.payloadWifiChannel_st));

    if (isHid) {
        tinyusbJoystick_.sendData((const uint8_t *)&fwd, sizeof(DapWifiChannel_t));
    } else {
        UartBridge::write((const uint8_t *)&fwd, sizeof(DapWifiChannel_t));
    }
    UartBridge::printf("[L]Wi-Fi channel successfully switched to %d.\n", newChannel);
}

static void sendWifiChannelStatus(bool isHid)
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

    if (isHid) {
        tinyusbJoystick_.sendData((const uint8_t *)&fwd, sizeof(DapWifiChannel_t));
    } else {
        UartBridge::write((const uint8_t *)&fwd, sizeof(DapWifiChannel_t));
    }
}

// ---------------------------------------------------------------------------
// FreeRTOS Tasks
// ---------------------------------------------------------------------------
static void espNowCommunicationTxTask(void *pvParameters)
{
    (void)pvParameters;
    for (;;) {
        if (ulTaskNotifyTake(pdTRUE, portMAX_DELAY) > 0) {
            bool sentThisCycle = false;

            for (int i = 0; i < 3 && !sentThisCycle; i++) {
                if (configUpdateAvailable[i]) {
                    configUpdateAvailable[i] = false;
                    if (dap_bridge_state_st.payloadBridgeState_st.pedalAvailability_au8[i] == 1) {
                        esp_err_t err = wirelessComm.sendConfigToPedal((uint8_t)i, dap_config_st[i]);
                        UartBridge::printf("[L]Sending Pedal #%d config, Result:%s\n", i, esp_err_to_name(err));
                        tinyusbJoystick_.printf("Forward config to Pedal: %d, result:%s", i, esp_err_to_name(err));
                        sentThisCycle = true;
                    }
                }
            }

            for (int i = 0; i < 3 && !sentThisCycle; i++) {
                if (dap_action_update[i]) {
                    dap_action_update[i] = false;
                    bool isConfigRequest = dap_actions_st[i].payloadPedalAction_st.returnPedalConfig_u8 != 0;
                    if (dap_bridge_state_st.payloadBridgeState_st.pedalAvailability_au8[i] == 1) {
                        wirelessComm.sendActionToPedal((uint8_t)i, dap_actions_st[i]);
                        sentThisCycle = true;
                        uint8_t rudderAct = dap_actions_st[i].payloadPedalAction_st.rudderAction_u8;
                        uint8_t rudderLeft = PEDAL_ID_UNKNOWN, rudderRight = PEDAL_ID_UNKNOWN;
                        bool rudderEnable = rudderActionPedalPair(rudderAct, &rudderLeft, &rudderRight);
                        if (rudderEnable && (rudderLeft != g_rudderLeftPedal_u8 || rudderRight != g_rudderRightPedal_u8)) {
                            g_rudderLeftPedal_u8 = rudderLeft;
                            g_rudderRightPedal_u8 = rudderRight;
                            g_pedalStatus_u8 = 0;
                            UartBridge::printf("[L]Rudder pedal pair: left=%u right=%u\n", rudderLeft, rudderRight);
                        }
                        if (rudderAct != 0 &&
                            dap_actions_st[i].payloadPedalAction_st.systemAction_u8 == 0 &&
                            (rudderEnable ? (i == rudderLeft) : (i == PEDAL_ID_BRAKE))) {
                            syncPairingTableToPedals();
                        }
                        if (isConfigRequest) {
                            UartBridge::printf("[L][DIAG] ConfigReq action forwarded to Pedal #%d\n", i);
                            tinyusbJoystick_.printf("[DIAG] ConfigReq action forwarded to Pedal #%d", i);
                        }
                    } else if (isConfigRequest) {
                        UartBridge::printf("[L][DIAG] ConfigReq action for Pedal #%d DROPPED - pedalAvailability=0\n", i);
                        tinyusbJoystick_.printf("[DIAG] ConfigReq action for Pedal #%d DROPPED - pedalAvailability=0", i);
                    }
                }

                for (int s = 0; s < 3 && !sentThisCycle; s++) {
                    for (int c = 0; c < EFFECT_PIPELINE_CHANNELS_U8 && !sentThisCycle; c++) {
                        if (update_effect_pipeline[s][c]) {
                            update_effect_pipeline[s][c] = false;
                            if (dap_bridge_state_st.payloadBridgeState_st.pedalAvailability_au8[s] == 1) {
                                DapEffectPipeline_t pkt = dap_effect_pipeline_st[s][c];
                                wirelessComm.sendEffectPipelineToPedal((uint8_t)s, pkt);
                                sentThisCycle = true;
                            }
                        }
                    }
                }

                for (int s = 0; s < 3 && !sentThisCycle; s++) {
                    if (update_servo_config[s]) {
                        update_servo_config[s] = false;
                        if (dap_bridge_state_st.payloadBridgeState_st.pedalAvailability_au8[s] == 1) {
                            wirelessComm.sendServoConfigToPedal((uint8_t)s, dap_servo_config_st[s]);
                            sentThisCycle = true;
                            UartBridge::printf("[L][DIAG] ServoConfig forwarded to Pedal #%d\n", s);
                            tinyusbJoystick_.printf("[DIAG] ServoConfig forwarded to Pedal #%d", s);
                        } else {
                            UartBridge::printf("[L][DIAG] ServoConfig for Pedal #%d DROPPED - pedalAvailability=0\n", s);
                            tinyusbJoystick_.printf("[DIAG] ServoConfig for Pedal #%d DROPPED - pedalAvailability=0", s);
                        }
                    }
                }
            }

            if (g_pedalOtaAction_b && !sentThisCycle) {
                if (dap_action_ota_st.payloadOtaInfo_st.deviceId_u8 < 3) {
                    wirelessComm.sendOtaToPedal(dap_action_ota_st.payloadOtaInfo_st.deviceId_u8, dap_action_ota_st);
                    UartBridge::printf("[L]Forward OTA command to Pedal #%d\n", dap_action_ota_st.payloadOtaInfo_st.deviceId_u8);
                }
                g_pedalOtaAction_b = false;
            }
        }
    }
}

static void serialCommunicationRxTask(void *pvParameters)
{
    (void)pvParameters;
    const size_t RX_BUFFER_SIZE = 1028;
    static uint8_t rx_buffer[RX_BUFFER_SIZE];
    static size_t buffer_len = 0;

    for (;;) {
        if (ulTaskNotifyTake(pdTRUE, portMAX_DELAY) > 0) {
            size_t avail = UartBridge::available();
            if (avail > 0) {
                size_t bytesToRead = std::min(avail, RX_BUFFER_SIZE - buffer_len);
                if (bytesToRead > 0) {
                    size_t readLen = UartBridge::readBytes(&rx_buffer[buffer_len], bytesToRead);
                    buffer_len += readLen;
                }
            }

            size_t buffer_idx = 0;
            while (buffer_idx < buffer_len) {
                if (rx_buffer[buffer_idx] != SOF_BYTE_0_U8 ||
                    (buffer_idx + 1 < buffer_len && rx_buffer[buffer_idx + 1] != SOF_BYTE_1_U8)) {
                    buffer_idx++;
                    continue;
                }

                if (buffer_len < buffer_idx + 3) {
                    break;
                }

                uint8_t payloadType = rx_buffer[buffer_idx + 2];
                size_t expectedSize = getExpectedPacketSize(payloadType);
                if (expectedSize == 0) {
                    buffer_idx++;
                    continue;
                }

                if (buffer_len < buffer_idx + expectedSize) {
                    break;
                }

                if (rx_buffer[buffer_idx + expectedSize - 2] != EOF_BYTE_0_U8 ||
                    rx_buffer[buffer_idx + expectedSize - 1] != EOF_BYTE_1_U8) {
                    buffer_idx++;
                    continue;
                }

                uint8_t *packet_start = &rx_buffer[buffer_idx];
                bool structIsValid = true;

                switch (payloadType) {
                    case DAP_PAYLOAD_TYPE_WIFI_CHANNEL_U8: {
                        DapWifiChannel_t wifiChannel_local;
                        memcpy(&wifiChannel_local, packet_start, sizeof(DapWifiChannel_t));
                        uint16_t crc = checksumCalculator(
                            (uint8_t *)&wifiChannel_local.payloadHeader_st,
                            sizeof(wifiChannel_local.payloadHeader_st) + sizeof(wifiChannel_local.payloadWifiChannel_st));
                        if (wifiChannel_local.payloadHeader_st.payloadType_u8 != DAP_PAYLOAD_TYPE_WIFI_CHANNEL_U8 ||
                            wifiChannel_local.payloadHeader_st.version_u8 != DAP_VERSION_CONFIG_U8 ||
                            crc != wifiChannel_local.payloadFooter_st.checkSum_u16) {
                            structIsValid = false;
                        } else {
                            uint8_t cmd = wifiChannel_local.payloadWifiChannel_st.command_u8;
                            if (cmd == WIFI_CH_CMD_SCAN_REQ) {
                                handleWifiScanRequest(false);
                            } else if (cmd == WIFI_CH_CMD_SET_REQ) {
                                uint8_t targetCh = wifiChannel_local.payloadWifiChannel_st.currentChannel_u8;
                                if (targetCh < 1 || targetCh > 14) {
                                    targetCh = wifiChannel_local.payloadWifiChannel_st.recommendedChannel_u8;
                                }
                                handleWifiSetChannelRequest(targetCh, false);
                            } else {
                                sendWifiChannelStatus(false);
                            }
                        }
                        break;
                    }
                    case DAP_PAYLOAD_TYPE_MAC_ADDRESSES_U8: {
                        DapMacAddresses_t macCfg_local;
                        memcpy(&macCfg_local, packet_start, sizeof(DapMacAddresses_t));
                        uint16_t crc = checksumCalculator(
                            (uint8_t *)&macCfg_local.payloadHeader_st,
                            sizeof(macCfg_local.payloadHeader_st) + sizeof(macCfg_local.payloadMacAddresses_st));
                        if (macCfg_local.payloadHeader_st.payloadType_u8 != DAP_PAYLOAD_TYPE_MAC_ADDRESSES_U8 ||
                            macCfg_local.payloadHeader_st.version_u8 != DAP_VERSION_MAC_ADDRESSES_U8 ||
                            crc != macCfg_local.payloadFooter_st.checkSum_u16) {
                            structIsValid = false;
                        } else {
                            if (macCfg_local.payloadHeader_st.storeToEeprom_u8 == 1) {
                                NvsStorage::storeMacAddresses(macCfg_local);
                                UartBridge::println("[L]Stored MAC addresses & channel to NVS (Serial)");
                                wirelessComm.applyMacConfig(macCfg_local);
                                syncPairingTableToPedals();
                            }
                            DapMacAddresses_t reply = NvsStorage::loadMacAddresses();
                            reply.payloadHeader_st.payloadType_u8 = DAP_PAYLOAD_TYPE_MAC_ADDRESSES_U8;
                            reply.payloadHeader_st.version_u8 = DAP_VERSION_MAC_ADDRESSES_U8;
                            reply.payloadHeader_st.storeToEeprom_u8 = 0;
                            reply.payloadFooter_st.checkSum_u16 = checksumCalculator(
                                (uint8_t *)&reply.payloadHeader_st,
                                sizeof(reply.payloadHeader_st) + sizeof(reply.payloadMacAddresses_st));
                            UartBridge::write((const uint8_t *)&reply, sizeof(DapMacAddresses_t));
                        }
                        break;
                    }
                    default:
                        break;
                }

                if (!structIsValid) {
                    UartBridge::printf("[L]Invalid packet detected (Type: %d). Skipping SOF.\n", payloadType);
                    buffer_idx++;
                } else {
                    buffer_idx += expectedSize;
                }
            }

            if (buffer_idx > 0) {
                size_t remaining_len = buffer_len - buffer_idx;
                if (remaining_len > 0) {
                    memmove(rx_buffer, &rx_buffer[buffer_idx], remaining_len);
                }
                buffer_len = remaining_len;
            }
        }
    }
}

static void joystickUpdateTask(void *pvParameters)
{
    (void)pvParameters;
    for (;;) {
        if (ulTaskNotifyTake(pdTRUE, portMAX_DELAY) > 0) {
            if (IsControllerReady()) {
                if (isBridgeInDebugMode_b) {
                    UartBridge::printf("[L]Throttle:%u Brake:%u Clutch:%u\n",
                                       g_pedalThrottleValue_u16, g_pedalBrakeValue_u16, g_pedalClutchValue_u16);
                }

                if (g_pedalStatus_u8 == 0) {
                    uint16_t clutchVal = wirelessComm.isPedalWirelessSyncEnabled(0) ? g_pedalClutchValue_u16 : JOYSTICK_MIN_VALUE;
                    uint16_t brakeVal = wirelessComm.isPedalWirelessSyncEnabled(1) ? g_pedalBrakeValue_u16 : JOYSTICK_MIN_VALUE;
                    uint16_t throttleVal = wirelessComm.isPedalWirelessSyncEnabled(2) ? g_pedalThrottleValue_u16 : JOYSTICK_MIN_VALUE;
                    SetControllerOutputValueAccelerator(clutchVal);
                    SetControllerOutputValueBrake(brakeVal);
                    SetControllerOutputValueThrottle(throttleVal);
                } else if (g_pedalStatus_u8 == 1) {
                    uint16_t rudderValue = JOYSTICK_CENTER;
                    if (g_rudderRightPedal_u8 < 3 && wirelessComm.isPedalWirelessSyncEnabled(g_rudderRightPedal_u8)) {
                        rudderValue = getPedalJoystickValue(g_rudderRightPedal_u8);
                    }
                    SetControllerOutputValueRudder(rudderValue);
                    SetControllerOutputValueRudder_brake(JOYSTICK_MIN_VALUE, JOYSTICK_MIN_VALUE);
                } else if (g_pedalStatus_u8 == 2) {
                    uint16_t leftBrakeVal = JOYSTICK_MIN_VALUE;
                    if (g_rudderLeftPedal_u8 < 3) {
                        if (wirelessComm.isPedalWirelessSyncEnabled(g_rudderLeftPedal_u8)) {
                            leftBrakeVal = getPedalJoystickValue(g_rudderLeftPedal_u8);
                        }
                    } else {
                        leftBrakeVal = (dap_bridge_state_st.payloadBridgeState_st.pedalAvailability_au8[0] == 1 &&
                                        wirelessComm.isPedalWirelessSyncEnabled(0))
                                           ? g_pedalClutchValue_u16
                                           : (wirelessComm.isPedalWirelessSyncEnabled(1) ? g_pedalBrakeValue_u16 : JOYSTICK_MIN_VALUE);
                    }
                    uint16_t rightBrakeVal = (g_rudderRightPedal_u8 < 3 && wirelessComm.isPedalWirelessSyncEnabled(g_rudderRightPedal_u8))
                                                 ? getPedalJoystickValue(g_rudderRightPedal_u8)
                                                 : JOYSTICK_MIN_VALUE;
                    SetControllerOutputValueRudder(JOYSTICK_CENTER);
                    SetControllerOutputValueRudder_brake(leftBrakeVal, rightBrakeVal);
                }

                joystickSendState();
            }
        }
    }
}

static void ledUpdateTask(void *pvParameters)
{
    (void)pvParameters;
    uint8_t brightIndex = 2;
    int8_t brightDir = 1;

    for (;;) {
        if (ulTaskNotifyTake(pdTRUE, portMAX_DELAY) > 0) {
            if (brightIndex > 30) brightDir = -1;
            if (brightIndex < 2) brightDir = 1;
            brightIndex = (uint8_t)(brightIndex + brightDir);

            uint8_t statusMask =
                dap_bridge_state_st.payloadBridgeState_st.pedalAvailability_au8[0] +
                dap_bridge_state_st.payloadBridgeState_st.pedalAvailability_au8[1] * 2 +
                dap_bridge_state_st.payloadBridgeState_st.pedalAvailability_au8[2] * 4;

            auto scale = [brightIndex](uint8_t c) -> uint8_t {
                return (uint8_t)((uint16_t)c * brightIndex / 255);
            };

            switch (statusMask) {
                case 0: LedStatus::setRgb(scale(0xff), scale(0xff), scale(0xff)); break; // White
                case 1: LedStatus::setRgb(scale(0xff), 0, 0); break;                     // Red
                case 2: LedStatus::setRgb(scale(0xff), scale(0x0f), 0); break;           // Orange
                case 3: LedStatus::setRgb(scale(0x52), 0, scale(0xff)); break;           // Cyan/Indigo
                case 4: LedStatus::setRgb(scale(0x5f), scale(0x5f), 0); break;           // Yellow
                case 5: LedStatus::setRgb(0, 0, scale(0xff)); break;                     // Blue
                case 6: LedStatus::setRgb(0, scale(0xff), 0); break;                     // Green
                case 7: LedStatus::setRgb(scale(0x80), 0, scale(0x80)); break;           // Purple
                default: break;
            }
            vTaskDelay(pdMS_TO_TICKS(150));
        }
    }
}

static void miscTask(void *pvParameters)
{
    (void)pvParameters;
    for (;;) {
        if (ulTaskNotifyTake(pdTRUE, portMAX_DELAY) > 0) {
#ifdef WIRELESS_DEBUG_INFO
            static uint32_t s_lastWirelessDiag_u32 = 0;
            if (getMillis() - s_lastWirelessDiag_u32 > 5000) {
                s_lastWirelessDiag_u32 = getMillis();
                wirelessComm.printDiag();
            }
#endif
        }
    }
}

static void hidCommunicaitonRxTask(void *pvParameters)
{
    (void)pvParameters;
    tinyusbJoystick_.setRxTaskHandle(xTaskGetCurrentTaskHandle());

    for (;;) {
        if (ulTaskNotifyTake(pdTRUE, portMAX_DELAY) > 0) {
            DapConfig_t rxConfig;
            while (tinyusbJoystick_.configQueue != nullptr &&
                   xQueueReceive(tinyusbJoystick_.configQueue, &rxConfig, 0) == pdTRUE) {
                int pedalIdx = rxConfig.payloadHeader_st.pedalTag_u8;
                if (pedalIdx >= 0 && pedalIdx < 3) {
                    memcpy(&dap_config_st[pedalIdx], &rxConfig, sizeof(DapConfig_t));
                    configUpdateAvailable[pedalIdx] = true;
                }
            }

            DapActions_t rxAction;
            while (tinyusbJoystick_.actionQueue != nullptr &&
                   xQueueReceive(tinyusbJoystick_.actionQueue, &rxAction, 0) == pdTRUE) {
                int pedalIdx = rxAction.payloadHeader_st.pedalTag_u8;
                uint8_t sysAction = rxAction.payloadPedalAction_st.systemAction_u8;
                if (sysAction == (uint8_t)PedalSystemAction::SET_ASSIGNMENT_0) {
                    pushPedalAssignmentAction((uint8_t)pedalIdx, 0, rxAction);
                } else if (sysAction == (uint8_t)PedalSystemAction::SET_ASSIGNMENT_1) {
                    pushPedalAssignmentAction((uint8_t)pedalIdx, 1, rxAction);
                } else if (sysAction == (uint8_t)PedalSystemAction::SET_ASSIGNMENT_2) {
                    pushPedalAssignmentAction((uint8_t)pedalIdx, 2, rxAction);
                } else if (sysAction == (uint8_t)PedalSystemAction::CLEAR_ASSIGNMENT) {
                    clearPedalAssignmentAction((uint8_t)pedalIdx, rxAction);
                } else if (sysAction == (uint8_t)PedalSystemAction::ASSIGNMENT_CHECK_BEEP) {
                    if (pedalIdx >= 0 && pedalIdx < 3 && !isAllZeroMac(wirelessComm.getPedalMac((uint8_t)pedalIdx))) {
                        wirelessComm.sendActionToPedal((uint8_t)pedalIdx, rxAction);
                    }
                } else if (pedalIdx == PEDAL_ID_CLUTCH || pedalIdx == PEDAL_ID_BRAKE || pedalIdx == PEDAL_ID_THROTTLE) {
                    queuePedalAction(pedalIdx, rxAction);
                }
            }

            if (tinyusbJoystick_.isMacAddressesGet) {
                DapMacAddresses_t macCfg = tinyusbJoystick_.tmpMacAddresses;
                if (macCfg.payloadHeader_st.storeToEeprom_u8 == 1) {
                    NvsStorage::storeMacAddresses(macCfg);
                    UartBridge::println("[L]Stored MAC addresses & channel to NVS");
                    wirelessComm.applyMacConfig(macCfg);
                    syncPairingTableToPedals();
                }

                DapMacAddresses_t reply = NvsStorage::loadMacAddresses();
                reply.payloadHeader_st.payloadType_u8 = DAP_PAYLOAD_TYPE_MAC_ADDRESSES_U8;
                reply.payloadHeader_st.version_u8 = DAP_VERSION_MAC_ADDRESSES_U8;
                reply.payloadHeader_st.storeToEeprom_u8 = 0;
                reply.payloadFooter_st.checkSum_u16 = checksumCalculator(
                    (uint8_t *)&reply.payloadHeader_st,
                    sizeof(reply.payloadHeader_st) + sizeof(reply.payloadMacAddresses_st));
                tinyusbJoystick_.sendData((const uint8_t *)&reply, sizeof(DapMacAddresses_t));
                tinyusbJoystick_.isMacAddressesGet = false;
            }

            if (tinyusbJoystick_.isWifiChannelGet) {
                uint8_t cmd = tinyusbJoystick_.tmpWifiChannel.payloadWifiChannel_st.command_u8;
                if (cmd == WIFI_CH_CMD_SCAN_REQ) {
                    handleWifiScanRequest(true);
                } else if (cmd == WIFI_CH_CMD_SET_REQ) {
                    uint8_t targetCh = tinyusbJoystick_.tmpWifiChannel.payloadWifiChannel_st.currentChannel_u8;
                    if (targetCh < 1 || targetCh > 14) {
                        targetCh = tinyusbJoystick_.tmpWifiChannel.payloadWifiChannel_st.recommendedChannel_u8;
                    }
                    handleWifiSetChannelRequest(targetCh, true);
                } else {
                    sendWifiChannelStatus(true);
                }
                tinyusbJoystick_.isWifiChannelGet = false;
            }

            if (tinyusbJoystick_.isBridgeActionGet) {
                memcpy(&dap_bridge_state_lcl, &tinyusbJoystick_.tmpBridgeAction, sizeof(DapBridgeState_t));
                uint8_t act = dap_bridge_state_lcl.payloadBridgeState_st.bridgeAction_u8;

                if (act == BRIDGE_ACTION_ENABLE_PAIRING) {
                    tinyusbJoystick_.printf("Pairing command didn't supported");
                } else if (act == BRIDGE_ACTION_RESTART) {
                    tinyusbJoystick_.printf("Bridge Restart");
                    vTaskDelay(pdMS_TO_TICKS(1000));
                    esp_restart();
                } else if (act == BRIDGE_ACTION_DOWNLOAD_MODE) {
                    tinyusbJoystick_.printf("Bridge Restart into Download mode");
                    vTaskDelay(pdMS_TO_TICKS(1000));
                    REG_WRITE(RTC_CNTL_OPTION1_REG, RTC_CNTL_FORCE_DOWNLOAD_BOOT);
                    esp_restart();
                } else if (act == BRIDGE_ACTION_DEBUG) {
                    if (isBridgeInDebugMode_b) {
                        tinyusbJoystick_.printf("Bridge debug mode off.");
                        isBridgeInDebugMode_b = false;
                    } else {
                        tinyusbJoystick_.printf("Bridge debug mode on.");
                        firstDebugMessage_b = true;
                        isBridgeInDebugMode_b = true;
                    }
                } else if (act == BRIDGE_ACTION_JOYSTICK_FLASHING_MODE || act == BRIDGE_ACTION_JOYSTICK_DEBUG) {
                    tinyusbJoystick_.printf("The command is not supported");
                } else if (act == BRIDGE_ACTION_SET_PEDAL_WIRELESS_SYNC) {
                    wirelessComm.setPedalWirelessSyncEnabled(0, dap_bridge_state_lcl.payloadBridgeState_st.pedalAvailability_au8[0] != 0);
                    wirelessComm.setPedalWirelessSyncEnabled(1, dap_bridge_state_lcl.payloadBridgeState_st.pedalAvailability_au8[1] != 0);
                    wirelessComm.setPedalWirelessSyncEnabled(2, dap_bridge_state_lcl.payloadBridgeState_st.pedalAvailability_au8[2] != 0);
                    for (int pIdx = 0; pIdx < 3; pIdx++) {
                        if (!wirelessComm.isPedalWirelessSyncEnabled((uint8_t)pIdx)) {
                            g_joystickValueOriginal_au16[pIdx] = JOYSTICK_MIN_VALUE;
                            g_joystickValue_au16[pIdx] = JOYSTICK_MIN_VALUE;
                            dap_bridge_state_st.payloadBridgeState_st.pedalAvailability_au8[pIdx] = 0;
                            dap_bridge_state_st.payloadBridgeState_st.pedalRssiRealtime_ai32[pIdx] = 0;
                            wirelessComm.setRssi((uint8_t)pIdx, 0);
                            if (pIdx == 0) g_pedalClutchValue_u16 = JOYSTICK_MIN_VALUE;
                            if (pIdx == 1) g_pedalBrakeValue_u16 = JOYSTICK_MIN_VALUE;
                            if (pIdx == 2) g_pedalThrottleValue_u16 = JOYSTICK_MIN_VALUE;
                        }
                    }
                }
                tinyusbJoystick_.isBridgeActionGet = false;
            }

            if (tinyusbJoystick_.isOtaActionGet) {
                tinyusbJoystick_.printf("Get OTA Packet");
                memcpy(&dap_action_ota_st, &tinyusbJoystick_.tmpOtaAction, sizeof(DapActionOta_t));
                if (dap_action_ota_st.payloadHeader_st.payloadType_u8 == DAP_PAYLOAD_TYPE_ACTION_OTA_U8 &&
                    dap_action_ota_st.payloadOtaInfo_st.deviceId_u8 != DEVICE_ID) {
                    g_pedalOtaAction_b = true;
                }
                tinyusbJoystick_.isOtaActionGet = false;
            }
        }
    }
}

static void hidCommunicaitonTxTask(void *pvParameters)
{
    (void)pvParameters;
    for (;;) {
        if (ulTaskNotifyTake(pdTRUE, portMAX_DELAY) > 0) {
            uint32_t current_time = getMillis();

            if (current_time - bridge_state_last_update > 200) {
                basic_rssi_update = true;
                bridge_state_last_update = current_time;
            }
            if (current_time - PedalUpdateLast > 500) {
                PedalUpdateIntervalPrint_b = true;
                PedalUpdateLast = current_time;
            }

            for (int i = 0; i < 3; i++) {
                if (g_updateBasicState_ab[i]) {
                    g_updateBasicState_ab[i] = false;
                    tinyusbJoystick_.sendData((const uint8_t *)&dap_state_basic_st[i], sizeof(DapStateBasic_t));
                    uint8_t tag = dap_state_basic_st[i].payloadHeader_st.pedalTag_u8;
                    if (tag < 3) {
                        if (dap_bridge_state_st.payloadBridgeState_st.pedalAvailability_au8[tag] == 0) {
                            UartBridge::printf("[L]Found Pedal:%d\n", tag);
                            tinyusbJoystick_.printf("Found Pedal: %d", tag);
                        }
                        dap_bridge_state_st.payloadBridgeState_st.pedalAvailability_au8[tag] = 1;
                    }
                    if (g_espNowError_ab[i]) {
                        UartBridge::printf("[L]Pedal:%d E:%d\n", tag, dap_state_basic_st[i].payloadPedalStateBasic_st.errorCode_u8);
                        tinyusbJoystick_.printf("Pedal: %d E: %d", tag, dap_state_basic_st[i].payloadPedalStateBasic_st.errorCode_u8);
                        g_espNowError_ab[i] = false;
                    }
                }
                if (g_updateExtendState_ab[i]) {
                    g_updateExtendState_ab[i] = false;
                    tinyusbJoystick_.sendData((const uint8_t *)&dap_state_extended_st[i], sizeof(DapStateExtended_t));
                }
                if (send_servo_config_to_host[i]) {
                    send_servo_config_to_host[i] = false;
                    tinyusbJoystick_.sendData((const uint8_t *)&dap_servo_config_response_st[i], sizeof(DAP_servo_config_st_t));
                    UartBridge::printf("[L][DIAG] ServoConfig response forwarded to host for Pedal #%d\n", i);
                }
            }

            for (int pedal_config_IDX = 0; pedal_config_IDX < 3; pedal_config_IDX++) {
                if (g_espNowRequestConfig_ab[pedal_config_IDX]) {
                    DapConfig_t dap_config_st_local;
                    if (pedal_config_IDX == 0) memcpy(&dap_config_st_local, &dap_config_st_Clu, sizeof(DapConfig_t));
                    if (pedal_config_IDX == 1) memcpy(&dap_config_st_local, &dap_config_st_Brk, sizeof(DapConfig_t));
                    if (pedal_config_IDX == 2) memcpy(&dap_config_st_local, &dap_config_st_Gas, sizeof(DapConfig_t));

                    dap_config_st_local.payloadHeader_st.pedalTag_u8 = dap_config_st_local.payloadPedalConfig_st.pedalType_u8;
                    dap_config_st_local.payloadFooter_st.checkSum_u16 = checksumCalculator(
                        (uint8_t *)&dap_config_st_local.payloadHeader_st,
                        sizeof(dap_config_st_local.payloadHeader_st) + sizeof(dap_config_st_local.payloadPedalConfig_st));
                    tinyusbJoystick_.sendData((const uint8_t *)&dap_config_st_local.payloadHeader_st, sizeof(DapConfig_t));
                    g_espNowRequestConfig_ab[pedal_config_IDX] = false;
                    UartBridge::printf("[L]Pedal:%d config returned\n", pedal_config_IDX);
                }
            }

            if (basic_rssi_update) {
                dap_bridge_state_st.payloadHeader_st.startOfFrame0_u8 = SOF_BYTE_0_U8;
                dap_bridge_state_st.payloadHeader_st.startOfFrame1_u8 = SOF_BYTE_1_U8;
                dap_bridge_state_st.payloadFooter_st.enfOfFrame0_u8 = EOF_BYTE_0_U8;
                dap_bridge_state_st.payloadFooter_st.enfOfFrame1_u8 = EOF_BYTE_1_U8;
                (void)clampInt(rssi_filter.process(g_rssiDisplay_i32), -100, 0);
                dap_bridge_state_st.payloadHeader_st.pedalTag_u8 = 5;
                dap_bridge_state_st.payloadHeader_st.payloadType_u8 = DAP_PAYLOAD_TYPE_BRIDGE_STATE_U8;
                dap_bridge_state_st.payloadHeader_st.version_u8 = DAP_VERSION_CONFIG_U8;
                dap_bridge_state_st.payloadBridgeState_st.bridgeAction_u8 = 0;

                memcpy(dap_bridge_state_st.payloadBridgeState_st.pedalRssiRealtime_ai32,
                       wirelessComm.getRssiArray(), sizeof(int32_t) * 3);
                dap_bridge_state_st.payloadBridgeState_st.bridgeFirmwareVersion_au8[0] = s_versionMajor;
                dap_bridge_state_st.payloadBridgeState_st.bridgeFirmwareVersion_au8[1] = s_versionMinor;
                dap_bridge_state_st.payloadBridgeState_st.bridgeFirmwareVersion_au8[2] = s_versionPatch;

                memset(dap_bridge_state_st.payloadBridgeState_st.macAddressDetected_au8, 0,
                       sizeof(dap_bridge_state_st.payloadBridgeState_st.macAddressDetected_au8));
                for (int p = 0; p < 3; p++) {
                    memcpy(&dap_bridge_state_st.payloadBridgeState_st.macAddressDetected_au8[p * 6],
                           wirelessComm.getPedalMac((uint8_t)p), 6);
                }
                dap_bridge_state_st.payloadBridgeState_st.unassignedPedalCount_u8 = 0;
                dap_bridge_state_st.payloadFooter_st.checkSum_u16 = checksumCalculator(
                    (uint8_t *)&dap_bridge_state_st.payloadHeader_st,
                    sizeof(dap_bridge_state_st.payloadHeader_st) + sizeof(dap_bridge_state_st.payloadBridgeState_st));

                tinyusbJoystick_.sendData((const uint8_t *)&dap_bridge_state_st, sizeof(DapBridgeState_t));
                basic_rssi_update = false;
            }

            PayloadHidMessage_t receivedMsg;
            while (g_messageQueueHandle_pv != nullptr &&
                   xQueueReceive(g_messageQueueHandle_pv, &receivedMsg, (TickType_t)0) == pdTRUE) {
                int heapPedalId = -1;
                if (shouldForwardBridgeLog(receivedMsg, &heapPedalId)) {
                    tinyusbJoystick_.sendData((const uint8_t *)&receivedMsg, sizeof(PayloadHidMessage_t));
                    if (heapPedalId >= 0) {
                        printPedalHeapStatsForPedal(heapPedalId);
                    }
                }
            }

            if (PedalUpdateIntervalPrint_b) {
                if (isBridgeInDebugMode_b) {
                    if (firstDebugMessage_b) {
                        firstDebugMessage_b = false;
                        tinyusbJoystick_.printf("Bridge Board:%s, Version:%s.", BRIDGE_BOARD, BRIDGE_FIRMWARE_VERSION);
                        const uint8_t *ownMac = wirelessComm.getOwnMac();
                        tinyusbJoystick_.printf("Bridge Original Mac: %02X:%02X:%02X:%02X:%02X:%02X",
                                                ownMac[0], ownMac[1], ownMac[2], ownMac[3], ownMac[4], ownMac[5]);
                        uint8_t espMac[6] = {0};
                        esp_read_mac(espMac, ESP_MAC_WIFI_STA);
                        tinyusbJoystick_.printf("Bridge Mac OverWritted: %02X:%02X:%02X:%02X:%02X:%02X",
                                                espMac[0], espMac[1], espMac[2], espMac[3], espMac[4], espMac[5]);
                        printPedalHeapStats();
                    }
                    for (int pedalIDX = 0; pedalIDX < 3; pedalIDX++) {
                        if (dap_bridge_state_st.payloadBridgeState_st.pedalAvailability_au8[pedalIDX] == 1) {
                            tinyusbJoystick_.printf("Pedal %d, Update Interval: %d, RSSI: %d",
                                                    pedalIDX, (int)(getMillis() - g_pedalLastUpdate_au32[pedalIDX]),
                                                    (int)wirelessComm.getRssi((uint8_t)pedalIDX));
                        }
                    }
                }
                PedalUpdateIntervalPrint_b = false;
            }
        }
    }
}

// ---------------------------------------------------------------------------
// Application Entry Point
// ---------------------------------------------------------------------------
extern "C" void app_main(void)
{
    UartBridge::init(UART_BAUD_RATE);
    NvsStorage::init();
    NvsStorage::loadPairingReg(g_espPairingReg_st);

    UartBridge::println("");
    UartBridge::println("[L]This work is licensed under a Creative Commons Attribution-NonCommercial-ShareAlike 4.0 International License.");
    UartBridge::println("[L]Please check github repo for more detail: https://github.com/ChrGri/DIY-Sim-Racing-FFB-Pedal");
    UartBridge::printf("[L]Board:%s\n", BRIDGE_BOARD);
    UartBridge::printf("[L]Version:%s\n", BRIDGE_FIRMWARE_VERSION);
    parseBridgeVersion(BRIDGE_FIRMWARE_VERSION, &s_versionMajor, &s_versionMinor, &s_versionPatch);
    vTaskDelay(pdMS_TO_TICKS(5));

    UartBridge::println("[L]Setup controller");
    SetupController();
    vTaskDelay(pdMS_TO_TICKS(500));
    tinyusbJoystick_.printf(
        "This work is licensed under a CC-BY-NC-SA License.\n"
        "Please check github repo for more detail: https://github.com/ChrGri/DIY-Sim-Racing-FFB-Pedal\n"
        "Bridge: Board:%s, Version:%s.",
        BRIDGE_BOARD, BRIDGE_FIRMWARE_VERSION);
    vTaskDelay(pdMS_TO_TICKS(500));

    taskScheduler.addScheduledTask(hidCommunicaitonRxTask, "Hid Rx",
                                   REPETITION_INTERVAL_HID_RX_TASK, TASK_PRIORITY_HID_RX_TASK,
                                   CORE_ID_HID_RX_TASK, STACK_SIZE_HID_RX_TASK);
    taskScheduler.addScheduledTask(hidCommunicaitonTxTask, "Hid Tx",
                                   REPETITION_INTERVAL_HID_TX_TASK, TASK_PRIORITY_HID_TX_TASK,
                                   CORE_ID_HID_TX_TASK, STACK_SIZE_HID_TX_TASK);

    g_messageQueueHandle_pv = xQueueCreate(10, sizeof(PayloadHidMessage_t));
    if (g_messageQueueHandle_pv == nullptr) {
        UartBridge::println("[L]Error during xqueue creation.");
        esp_restart();
    }

    wirelessComm.begin(NvsStorage::loadMacAddresses());

    uint32_t nowMs = getMillis();
    for (int i = 0; i < 3; i++) {
        g_pedalLastUpdate_au32[i] = nowMs;
    }

    LedStatus::init(LED_GPIO);
    LedStatus::setRgb(20, 20, 20);
    taskScheduler.addScheduledTask(ledUpdateTask, "LED Update",
                                   REPETITION_INTERVAL_LED_UPDATE_TASK, TASK_PRIORITY_LED_UPDATE_TASK,
                                   CORE_ID_LED_UPDATE_TASK, STACK_SIZE_LED_UPDATE_TASK);
    vTaskDelay(pdMS_TO_TICKS(500));

    UartBridge::println("[L]Initializing task scheduler...");
    taskScheduler.addScheduledTask(serialCommunicationRxTask, "Serial RX",
                                   REPETITION_INTERVAL_SERIAL_RX_TASK, TASK_PRIORITY_SERIAL_RX_TASK,
                                   CORE_ID_SERIAL_RX_TASK, STACK_SIZE_SERIAL_RX_TASK);
    taskScheduler.addScheduledTask(espNowCommunicationTxTask, "Espnow tx",
                                   REPETITION_INTERVAL_ESPNOW_TX_TASK, TASK_PRIORITY_ESPNOW_TX_TASK,
                                   CORE_ID_ESPNOW_TX_TASK, STACK_SIZE_ESPNOW_TX_TASK);
    taskScheduler.addScheduledTask(joystickUpdateTask, "Joystick Update",
                                   REPETITION_INTERVAL_JOYSTICK_UPDATE_TASK, TASK_PRIORITY_JOYSTICK_UPDATE_TASK,
                                   CORE_ID_JOYSTICK_UPDATE_TASK, STACK_SIZE_JOYSTICK_UPDATE_TASK);
    taskScheduler.addScheduledTask(miscTask, "MISC",
                                   REPETITION_INTERVAL_MISC_TASK, TASK_PRIORITY_MISC_TASK,
                                   CORE_ID_MISC_TASK, STACK_SIZE_MISC_TASK);

    vTaskDelay(pdMS_TO_TICKS(100));
    taskScheduler.begin();

    UartBridge::println("[L]Setup end");
    vTaskDelay(pdMS_TO_TICKS(2000));
    tinyusbJoystick_.printf("Bridge setup end.");
}
