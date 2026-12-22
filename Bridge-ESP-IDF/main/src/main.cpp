#include <algorithm>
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
#include "soc/rtc_cntl_reg.h"
#include "soc/soc.h"

#include <DiyActivePedal_types.h>
#include <MovingAverageFilter.h>
#include <TaskScheduler.h>

#include "BoardConfig.h"
#include "BridgeShared.h"
#include "JoystickController.h"
#include "LedStatus.h"
#include "NvsStorage.h"
#include "PedalDiagnostics.h"
#include "UartSerial.h"
#include "WifiChannelManager.h"
#include "WirelessCommunication_bridge.h"

// ---------------------------------------------------------------------------
// Bridge Application Class (OOP)
// ---------------------------------------------------------------------------
class BridgeApp {
public:
    static BridgeApp *instance;

    BridgeApp() : pixels(LED_GPIO), rssiFilter(30) {}

    void setup();

private:
    // Hardware & service objects
    LedStatus pixels;
    TaskScheduler taskScheduler;
    MovingAverageFilter rssiFilter;
    WifiChannelManager wifiChannelMgr;
    PedalDiagnostics pedalDiag;

    // Application state
    uint8_t versionMajor = 0;
    uint8_t versionMinor = 0;
    uint8_t versionPatch = 0;

    DapActions_t dapActions[3] = {};
    DapBridgeState_t dapBridgeState = {};
    DapBridgeState_t dapBridgeActionLcl = {};
    DapActionOta_t dapActionOta = {};
    EspPairingReg_t pairingReg = {};

    bool configUpdateAvailable[3] = {false, false, false};
    bool dapActionUpdate[3] = {false, false, false};

    bool firstDebugMessage = false;
    bool isDebugMode = false;
    bool basicRssiUpdate = false;
    bool pedalUpdateIntervalPrint = false;
    uint32_t bridgeStateLastUpdate = 0;
    uint32_t pedalUpdateLast = 0;

    // FreeRTOS task trampolines
    static void espNowTxTaskTrampoline(void *pv)       { instance->runEspNowTxTask(); }
    static void joystickUpdateTaskTrampoline(void *pv) { instance->runJoystickUpdateTask(); }
    static void ledUpdateTaskTrampoline(void *pv)      { instance->runLedUpdateTask(); }
    static void miscTaskTrampoline(void *pv)           { instance->runMiscTask(); }
    static void hidRxTaskTrampoline(void *pv)          { instance->runHidRxTask(); }
    static void hidTxTaskTrampoline(void *pv)          { instance->runHidTxTask(); }

    // Task loops
    void runEspNowTxTask();
    void runJoystickUpdateTask();
    void runLedUpdateTask();
    void runMiscTask();
    void runHidRxTask();
    void runHidTxTask();

    // Helpers
    static uint32_t millisNow() { return (uint32_t)(esp_timer_get_time() / 1000ULL); }
    static int clampInt(int val, int lo, int hi) { return (val < lo) ? lo : ((val > hi) ? hi : val); }

    void syncPairingTableToPedals();
    void clearPedalAssignmentAction(uint8_t targetIdx, const DapActions_t &action);
    void queuePedalAction(int pedalIdx, const DapActions_t &incoming);
    void pushPedalAssignmentAction(uint8_t sourceTag, uint8_t newRole, const DapActions_t &action);
};

BridgeApp *BridgeApp::instance = nullptr;
BridgeApp bridgeApp;

// ---------------------------------------------------------------------------
// ESP-IDF Entry Point
// ---------------------------------------------------------------------------
extern "C" void app_main(void)
{
    bridgeApp.setup();
}

// ---------------------------------------------------------------------------
// Setup (mirrors PlatformIO setup())
// ---------------------------------------------------------------------------
void BridgeApp::setup()
{
    instance = this;

    Serial.begin(UART_BAUD_RATE);
    nvsStorage.begin();
    nvsStorage.loadPairingReg(pairingReg);

    Serial.println("");
    Serial.println("[L]This work is licensed under a Creative Commons Attribution-NonCommercial-ShareAlike 4.0 International License.");
    Serial.println("[L]Please check github repo for more detail: https://github.com/ChrGri/DIY-Sim-Racing-FFB-Pedal");
    Serial.printf("[L]Board:%s\n", BRIDGE_BOARD);
    Serial.printf("[L]Version:%s\n", BRIDGE_FIRMWARE_VERSION);
    parseBridgeVersion(BRIDGE_FIRMWARE_VERSION, &versionMajor, &versionMinor, &versionPatch);
    vTaskDelay(pdMS_TO_TICKS(5));

    Serial.println("[L]Setup controller");
    SetupController();
    vTaskDelay(pdMS_TO_TICKS(500));
    tinyusbJoystick_.printf(
        "This work is licensed under a CC-BY-NC-SA License.\n"
        "Please check github repo for more detail: https://github.com/ChrGri/DIY-Sim-Racing-FFB-Pedal\n"
        "Bridge: Board:%s, Version:%s.",
        BRIDGE_BOARD, BRIDGE_FIRMWARE_VERSION);
    vTaskDelay(pdMS_TO_TICKS(500));

    taskScheduler.addScheduledTask(hidRxTaskTrampoline, "Hid Rx",
                                   REPETITION_INTERVAL_HID_RX_TASK, TASK_PRIORITY_HID_RX_TASK,
                                   CORE_ID_HID_RX_TASK, STACK_SIZE_HID_RX_TASK);
    taskScheduler.addScheduledTask(hidTxTaskTrampoline, "Hid Tx",
                                   REPETITION_INTERVAL_HID_TX_TASK, TASK_PRIORITY_HID_TX_TASK,
                                   CORE_ID_HID_TX_TASK, STACK_SIZE_HID_TX_TASK);

    g_messageQueueHandle_pv = xQueueCreate(32, sizeof(PayloadHidMessage_t));
    if (g_messageQueueHandle_pv == nullptr) {
        Serial.println("[L]Error during xqueue creation.");
        esp_restart();
    }

    wirelessComm.begin(nvsStorage.loadMacAddresses());

    uint32_t nowMs = millisNow();
    for (int i = 0; i < 3; i++) {
        g_pedalLastUpdate_au32[i] = nowMs;
    }

    pixels.begin();
    pixels.setBrightness(20);
    pixels.setPixelColor(0, 0xff, 0xff, 0xff);
    pixels.show();
    taskScheduler.addScheduledTask(ledUpdateTaskTrampoline, "LED Update",
                                   REPETITION_INTERVAL_LED_UPDATE_TASK, TASK_PRIORITY_LED_UPDATE_TASK,
                                   CORE_ID_LED_UPDATE_TASK, STACK_SIZE_LED_UPDATE_TASK);
    vTaskDelay(pdMS_TO_TICKS(500));

    Serial.println("[L]Initializing task scheduler...");
    taskScheduler.addScheduledTask(espNowTxTaskTrampoline, "Espnow tx",
                                   REPETITION_INTERVAL_ESPNOW_TX_TASK, TASK_PRIORITY_ESPNOW_TX_TASK,
                                   CORE_ID_ESPNOW_TX_TASK, STACK_SIZE_ESPNOW_TX_TASK);
    taskScheduler.addScheduledTask(joystickUpdateTaskTrampoline, "Joystick Update",
                                   REPETITION_INTERVAL_JOYSTICK_UPDATE_TASK, TASK_PRIORITY_JOYSTICK_UPDATE_TASK,
                                   CORE_ID_JOYSTICK_UPDATE_TASK, STACK_SIZE_JOYSTICK_UPDATE_TASK);
    taskScheduler.addScheduledTask(miscTaskTrampoline, "MISC",
                                   REPETITION_INTERVAL_MISC_TASK, TASK_PRIORITY_MISC_TASK,
                                   CORE_ID_MISC_TASK, STACK_SIZE_MISC_TASK);

    vTaskDelay(pdMS_TO_TICKS(100));
    taskScheduler.begin();

    Serial.println("[L]Setup end");
    vTaskDelay(pdMS_TO_TICKS(2000));
    tinyusbJoystick_.printf("Bridge setup end.");
}

// ---------------------------------------------------------------------------
// Pairing & Action Helpers
// ---------------------------------------------------------------------------
void BridgeApp::syncPairingTableToPedals()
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

    wirelessComm.markPedalsNeedPairSync();
    for (int attempt = 0; attempt < 4; attempt++) {
        for (int p = 0; p < 3; p++) {
            if (pairSync.pairStatus_au8[p] == 1) {
                pairSync.deviceId_u8 = (uint8_t)p;
                pairSync.crc_u16 = checksumCalculator(
                    (uint8_t *)&pairSync,
                    sizeof(DapAssignmentReg_t) - sizeof(uint16_t));
                wirelessComm.setActiveAssignmentTxSlot((int8_t)p);
                wirelessComm.sendAssignmentSync(pairSync);
                vTaskDelay(pdMS_TO_TICKS(25));
            }
        }
    }
    wirelessComm.setActiveAssignmentTxSlot(-1);
}

void BridgeApp::clearPedalAssignmentAction(uint8_t targetIdx, const DapActions_t &action)
{
    if (targetIdx > 2) return;

    uint8_t targetMac[6] = {0};
    bool hasMac = !isAllZeroMac(wirelessComm.getPedalMac(targetIdx));
    if (hasMac) {
        memcpy(targetMac, wirelessComm.getPedalMac(targetIdx), 6);
    } else if (!isAllZeroMac(pairingReg.pairMac_aau8[targetIdx])) {
        hasMac = true;
        memcpy(targetMac, pairingReg.pairMac_aau8[targetIdx], 6);
    }

    if (hasMac) {
        wirelessComm.sendUnicastRetry(targetMac, (const uint8_t *)&action, sizeof(DapActions_t), 5, 20);
    }

    pairingReg.pairStatus_au8[targetIdx] = 0;
    memset(pairingReg.pairMac_aau8[targetIdx], 0, 6);
    nvsStorage.storePairingReg(pairingReg);

    uint8_t zeroMac[6] = {0};
    wirelessComm.setPedalMac(targetIdx, zeroMac);
    dapBridgeState.payloadBridgeState_st.pedalAvailability_au8[targetIdx] = 0;

    DapMacAddresses_t macCfg = nvsStorage.loadMacAddresses();
    memset(macCfg.payloadMacAddresses_st.macAddress_aau8[targetIdx], 0, 6);
    nvsStorage.storeMacAddresses(macCfg);
    wirelessComm.applyMacConfig(macCfg);

    Serial.printf("[L]Cleared assignment for pedal %d and sent CLEAR_ASSIGNMENT action\n", targetIdx);
    syncPairingTableToPedals();
}

void BridgeApp::queuePedalAction(int pedalIdx, const DapActions_t &incoming)
{
    DapActions_t merged = incoming;
    if (dapActionUpdate[pedalIdx]) {
        const PayloadPedalAction_t &pending = dapActions[pedalIdx].payloadPedalAction_st;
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
    memcpy(&dapActions[pedalIdx], &merged, sizeof(DapActions_t));
    dapActionUpdate[pedalIdx] = true;
}

void BridgeApp::pushPedalAssignmentAction(uint8_t sourceTag, uint8_t newRole, const DapActions_t &action)
{
    if (newRole > 2) {
        Serial.printf("[L]pushPedalAssignmentAction: invalid target role %d\n", newRole);
        return;
    }
    if (sourceTag > 7) {
        Serial.printf("[L]pushPedalAssignmentAction: invalid source tag %d\n", sourceTag);
        return;
    }

    uint8_t targetMac[6] = {0};
    bool foundMac = (sourceTag < 3) && !isAllZeroMac(wirelessComm.getPedalMac(sourceTag));
    if (foundMac) {
        memcpy(targetMac, wirelessComm.getPedalMac(sourceTag), 6);
    } else {
        Serial.printf("[L]pushPedalAssignmentAction: No MAC known for tag %d\n", sourceTag);
        return;
    }

    wirelessComm.sendUnicastRetry(targetMac, (const uint8_t *)&action, sizeof(DapActions_t), 3, 20);
    Serial.printf("[L]Assignment action sent to pedal: %02X:%02X:%02X:%02X:%02X:%02X, new role: %d\n",
                  targetMac[0], targetMac[1], targetMac[2], targetMac[3], targetMac[4], targetMac[5], newRole);

    if (sourceTag != newRole) {
        wirelessComm.setPedalMac(newRole, targetMac);
        if (sourceTag < 3) {
            uint8_t zeroMac[6] = {0};
            wirelessComm.setPedalMac(sourceTag, zeroMac);
        }
        memcpy(pairingReg.pairMac_aau8[newRole], targetMac, 6);
        pairingReg.pairStatus_au8[newRole] = 1;
        nvsStorage.storePairingReg(pairingReg);

        DapMacAddresses_t macCfg = nvsStorage.loadMacAddresses();
        memcpy(macCfg.payloadMacAddresses_st.macAddress_aau8[newRole], targetMac, 6);
        if (sourceTag < 3) {
            memset(macCfg.payloadMacAddresses_st.macAddress_aau8[sourceTag], 0, 6);
        }
        nvsStorage.storeMacAddresses(macCfg);
        wirelessComm.applyMacConfig(macCfg);
        syncPairingTableToPedals();
    }
}

// ---------------------------------------------------------------------------
// FreeRTOS Task Loops
// ---------------------------------------------------------------------------
void BridgeApp::runEspNowTxTask()
{
    for (;;) {
        if (ulTaskNotifyTake(pdTRUE, portMAX_DELAY) > 0) {
            bool sentThisCycle = false;

            for (int i = 0; i < 3 && !sentThisCycle; i++) {
                if (configUpdateAvailable[i]) {
                    configUpdateAvailable[i] = false;
                    if (dapBridgeState.payloadBridgeState_st.pedalAvailability_au8[i] == 1) {
                        esp_err_t err = wirelessComm.sendConfigToPedal((uint8_t)i, dap_config_st[i]);
                        Serial.printf("[L]Sending Pedal #%d config, Result:%s\n", i, esp_err_to_name(err));
                        tinyusbJoystick_.printf("Forward config to Pedal: %d, result:%s", i, esp_err_to_name(err));
                        sentThisCycle = true;
                    }
                }
            }

            for (int i = 0; i < 3 && !sentThisCycle; i++) {
                if (dapActionUpdate[i]) {
                    dapActionUpdate[i] = false;
                    bool isConfigRequest = dapActions[i].payloadPedalAction_st.returnPedalConfig_u8 != 0;
                    if (dapBridgeState.payloadBridgeState_st.pedalAvailability_au8[i] == 1) {
                        wirelessComm.sendActionToPedal((uint8_t)i, dapActions[i]);
                        sentThisCycle = true;
                        uint8_t rudderAct = dapActions[i].payloadPedalAction_st.rudderAction_u8;
                        uint8_t rudderLeft = PEDAL_ID_UNKNOWN, rudderRight = PEDAL_ID_UNKNOWN;
                        bool rudderEnable = rudderActionPedalPair(rudderAct, &rudderLeft, &rudderRight);
                        if (rudderEnable && (rudderLeft != g_rudderLeftPedal_u8 || rudderRight != g_rudderRightPedal_u8)) {
                            g_rudderLeftPedal_u8 = rudderLeft;
                            g_rudderRightPedal_u8 = rudderRight;
                            g_pedalStatus_u8 = 0;
                            Serial.printf("[L]Rudder pedal pair: left=%u right=%u\n", rudderLeft, rudderRight);
                        }
                        if (rudderAct != 0 &&
                            dapActions[i].payloadPedalAction_st.systemAction_u8 == 0 &&
                            (rudderEnable ? (i == rudderLeft) : (i == PEDAL_ID_BRAKE))) {
                            syncPairingTableToPedals();
                        }
                        if (isConfigRequest) {
                            Serial.printf("[L][DIAG] ConfigReq action forwarded to Pedal #%d\n", i);
                            tinyusbJoystick_.printf("[DIAG] ConfigReq action forwarded to Pedal #%d", i);
                        }
                    } else if (isConfigRequest) {
                        Serial.printf("[L][DIAG] ConfigReq action for Pedal #%d DROPPED - pedalAvailability=0\n", i);
                        tinyusbJoystick_.printf("[DIAG] ConfigReq action for Pedal #%d DROPPED - pedalAvailability=0", i);
                    }
                }

                for (int s = 0; s < 3 && !sentThisCycle; s++) {
                    for (int c = 0; c < EFFECT_PIPELINE_CHANNELS_U8 && !sentThisCycle; c++) {
                        if (update_effect_pipeline[s][c]) {
                            update_effect_pipeline[s][c] = false;
                            if (dapBridgeState.payloadBridgeState_st.pedalAvailability_au8[s] == 1) {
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
                        if (dapBridgeState.payloadBridgeState_st.pedalAvailability_au8[s] == 1) {
                            wirelessComm.sendServoConfigToPedal((uint8_t)s, dap_servo_config_st[s]);
                            sentThisCycle = true;
                            Serial.printf("[L][DIAG] ServoConfig forwarded to Pedal #%d\n", s);
                            tinyusbJoystick_.printf("[DIAG] ServoConfig forwarded to Pedal #%d", s);
                        } else {
                            Serial.printf("[L][DIAG] ServoConfig for Pedal #%d DROPPED - pedalAvailability=0\n", s);
                            tinyusbJoystick_.printf("[DIAG] ServoConfig for Pedal #%d DROPPED - pedalAvailability=0", s);
                        }
                    }
                }
            }

            if (g_pedalOtaAction_b && !sentThisCycle) {
                if (dapActionOta.payloadOtaInfo_st.deviceId_u8 < 3) {
                    wirelessComm.sendOtaToPedal(dapActionOta.payloadOtaInfo_st.deviceId_u8, dapActionOta);
                    Serial.printf("[L]Forward OTA command to Pedal #%d\n", dapActionOta.payloadOtaInfo_st.deviceId_u8);
                }
                g_pedalOtaAction_b = false;
            }
        }
    }
}

void BridgeApp::runJoystickUpdateTask()
{
    for (;;) {
        if (ulTaskNotifyTake(pdTRUE, portMAX_DELAY) > 0) {
            if (IsControllerReady()) {
                if (isDebugMode) {
                    Serial.printf("[L]Throttle:%u Brake:%u Clutch:%u\n",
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
                        leftBrakeVal = (dapBridgeState.payloadBridgeState_st.pedalAvailability_au8[0] == 1 &&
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

void BridgeApp::runLedUpdateTask()
{
    uint8_t brightIndex = 2;
    int8_t brightDir = 1;

    for (;;) {
        if (ulTaskNotifyTake(pdTRUE, portMAX_DELAY) > 0) {
            if (brightIndex > 30) brightDir = -1;
            if (brightIndex < 2) brightDir = 1;
            brightIndex = (uint8_t)(brightIndex + brightDir);
            pixels.setBrightness(brightIndex);

            uint8_t statusMask =
                dapBridgeState.payloadBridgeState_st.pedalAvailability_au8[0] +
                dapBridgeState.payloadBridgeState_st.pedalAvailability_au8[1] * 2 +
                dapBridgeState.payloadBridgeState_st.pedalAvailability_au8[2] * 4;

            switch (statusMask) {
                case 0: pixels.setPixelColor(0, 0xff, 0xff, 0xff); break; // White
                case 1: pixels.setPixelColor(0, 0xff, 0x00, 0x00); break; // Red
                case 2: pixels.setPixelColor(0, 0xff, 0x0f, 0x00); break; // Orange
                case 3: pixels.setPixelColor(0, 0x52, 0x00, 0xff); break; // Cyan/Indigo
                case 4: pixels.setPixelColor(0, 0x5f, 0x5f, 0x00); break; // Yellow
                case 5: pixels.setPixelColor(0, 0x00, 0x00, 0xff); break; // Blue
                case 6: pixels.setPixelColor(0, 0x00, 0xff, 0x00); break; // Green
                case 7: pixels.setPixelColor(0, 0x80, 0x00, 0x80); break; // Purple
                default: break;
            }
            pixels.show();
            vTaskDelay(pdMS_TO_TICKS(150));
        }
    }
}

void BridgeApp::runMiscTask()
{
    static uint32_t lastBeaconMs = 0;
    static uint32_t lastPairRetryMs = 0;
    static bool wasWindowOpen = false;
    for (;;) {
        if (ulTaskNotifyTake(pdTRUE, portMAX_DELAY) > 0) {
            uint32_t now = millisNow();
            bool isOpen = wirelessComm.isPairingWindowActive();
            if (isOpen) {
                wasWindowOpen = true;
                if (now - lastBeaconMs >= 250) {
                    lastBeaconMs = now;
                    wirelessComm.sendDiscoveryBeacon();
                }
            } else if (wasWindowOpen) {
                wasWindowOpen = false;
                wirelessComm.stopPairingWindow();
            }

            if (now - lastPairRetryMs >= 500) {
                lastPairRetryMs = now;
                for (int p = 0; p < 3; p++) {
                    if (wirelessComm.needsPairSync((uint8_t)p) &&
                        dapBridgeState.payloadBridgeState_st.pedalAvailability_au8[p] == 1 &&
                        !isAllZeroMac(wirelessComm.getPedalMac((uint8_t)p))) {
                        DapAssignmentReg_t pairSync = {};
                        pairSync.payloadType_u8 = DAP_PAYLOAD_TYPE_ASSIGNMENT_U8;
                        pairSync.magicKey_u8 = ESPNOW_ASSIGNMENT_MAGIC_KEY_U8;
                        pairSync.isAdvancedPaired_u8 = 1;
                        pairSync.deviceId_u8 = (uint8_t)p;
                        for (int j = 0; j < 3; j++) {
                            if (!isAllZeroMac(wirelessComm.getPedalMac((uint8_t)j))) {
                                pairSync.pairStatus_au8[j] = 1;
                                memcpy(pairSync.pairedMac_aau8[j], wirelessComm.getPedalMac((uint8_t)j), 6);
                            }
                        }
                        pairSync.pairStatus_au8[3] = 1;
                        memcpy(pairSync.pairedMac_aau8[3], wirelessComm.getOwnMac(), 6);
                        pairSync.crc_u16 = checksumCalculator(
                            (uint8_t *)&pairSync,
                            sizeof(DapAssignmentReg_t) - sizeof(uint16_t));
                        wirelessComm.setActiveAssignmentTxSlot((int8_t)p);
                        wirelessComm.sendAssignmentSync(pairSync);
                        break;
                    }
                }
            }

#ifdef WIRELESS_DEBUG_INFO
            static uint32_t lastWirelessDiag = 0;
            if (now - lastWirelessDiag > 5000) {
                lastWirelessDiag = now;
                wirelessComm.printDiag();
            }
#endif
        }
    }
}

void BridgeApp::runHidRxTask()
{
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
                    } else if (pedalIdx >= 3 && pedalIdx < 8) {
                        wirelessComm.sendCandidateBeep((uint8_t)(pedalIdx - 3), rxAction);
                    }
                } else if (pedalIdx == PEDAL_ID_CLUTCH || pedalIdx == PEDAL_ID_BRAKE || pedalIdx == PEDAL_ID_THROTTLE) {
                    queuePedalAction(pedalIdx, rxAction);
                }
            }

            if (tinyusbJoystick_.isMacAddressesGet) {
                DapMacAddresses_t macCfg = tinyusbJoystick_.tmpMacAddresses;
                if (macCfg.payloadHeader_st.storeToEeprom_u8 == 1) {
                    // Legacy USB pairing flow: only persist NVS + apply config (no wireless push)
                    nvsStorage.storeMacAddresses(macCfg);
                    Serial.println("[L]Stored MAC addresses & channel to NVS (legacy USB sync)");
                    wirelessComm.applyMacConfig(macCfg);
                } else if (macCfg.payloadHeader_st.storeToEeprom_u8 == 2) {
                    // New silent wireless pairing flow: persist NVS + close window + push to all pedals
                    nvsStorage.storeMacAddresses(macCfg);
                    Serial.println("[L]Stored MAC addresses & channel to NVS (wireless discovery commit)");
                    wirelessComm.applyMacConfig(macCfg);
                    wirelessComm.stopPairingWindow();
                    syncPairingTableToPedals();
                }

                DapMacAddresses_t reply = nvsStorage.loadMacAddresses();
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
                    wifiChannelMgr.handleScanRequest();
                } else if (cmd == WIFI_CH_CMD_SET_REQ) {
                    uint8_t targetCh = tinyusbJoystick_.tmpWifiChannel.payloadWifiChannel_st.currentChannel_u8;
                    if (targetCh < 1 || targetCh > 14) {
                        targetCh = tinyusbJoystick_.tmpWifiChannel.payloadWifiChannel_st.recommendedChannel_u8;
                    }
                    wifiChannelMgr.handleSetChannelRequest(targetCh);
                } else {
                    wifiChannelMgr.sendChannelStatus();
                }
                tinyusbJoystick_.isWifiChannelGet = false;
            }

            if (tinyusbJoystick_.isBridgeActionGet) {
                memcpy(&dapBridgeActionLcl, &tinyusbJoystick_.tmpBridgeAction, sizeof(DapBridgeState_t));
                uint8_t act = dapBridgeActionLcl.payloadBridgeState_st.bridgeAction_u8;

                if (act == BRIDGE_ACTION_ENABLE_PAIRING) {
                    if (dapBridgeActionLcl.payloadBridgeState_st.pedalAvailability_au8[0] == 2) {
                        wirelessComm.stopPairingWindow();
                    } else {
                        wirelessComm.startPairingWindow(60000);
                    }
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
                    if (isDebugMode) {
                        tinyusbJoystick_.printf("Bridge debug mode off.");
                        isDebugMode = false;
                    } else {
                        tinyusbJoystick_.printf("Bridge debug mode on.");
                        firstDebugMessage = true;
                        isDebugMode = true;
                    }
                } else if (act == BRIDGE_ACTION_JOYSTICK_FLASHING_MODE || act == BRIDGE_ACTION_JOYSTICK_DEBUG) {
                    tinyusbJoystick_.printf("The command is not supported");
                } else if (act == BRIDGE_ACTION_SET_PEDAL_WIRELESS_SYNC) {
                    wirelessComm.setPedalWirelessSyncEnabled(0, dapBridgeActionLcl.payloadBridgeState_st.pedalAvailability_au8[0] != 0);
                    wirelessComm.setPedalWirelessSyncEnabled(1, dapBridgeActionLcl.payloadBridgeState_st.pedalAvailability_au8[1] != 0);
                    wirelessComm.setPedalWirelessSyncEnabled(2, dapBridgeActionLcl.payloadBridgeState_st.pedalAvailability_au8[2] != 0);
                    for (int pIdx = 0; pIdx < 3; pIdx++) {
                        if (!wirelessComm.isPedalWirelessSyncEnabled((uint8_t)pIdx)) {
                            g_joystickValueOriginal_au16[pIdx] = JOYSTICK_MIN_VALUE;
                            g_joystickValue_au16[pIdx] = JOYSTICK_MIN_VALUE;
                            dapBridgeState.payloadBridgeState_st.pedalAvailability_au8[pIdx] = 0;
                            dapBridgeState.payloadBridgeState_st.pedalRssiRealtime_ai32[pIdx] = 0;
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
                memcpy(&dapActionOta, &tinyusbJoystick_.tmpOtaAction, sizeof(DapActionOta_t));
                if (dapActionOta.payloadHeader_st.payloadType_u8 == DAP_PAYLOAD_TYPE_ACTION_OTA_U8 &&
                    dapActionOta.payloadOtaInfo_st.deviceId_u8 != DEVICE_ID) {
                    g_pedalOtaAction_b = true;
                }
                tinyusbJoystick_.isOtaActionGet = false;
            }
        }
    }
}

void BridgeApp::runHidTxTask()
{
    for (;;) {
        if (ulTaskNotifyTake(pdTRUE, portMAX_DELAY) > 0) {
            uint32_t currentTime = millisNow();

            if (currentTime - bridgeStateLastUpdate > 200) {
                basicRssiUpdate = true;
                bridgeStateLastUpdate = currentTime;
            }
            if (currentTime - pedalUpdateLast > 500) {
                pedalUpdateIntervalPrint = true;
                pedalUpdateLast = currentTime;
            }

            for (int i = 0; i < 3; i++) {
                if (g_updateBasicState_ab[i]) {
                    g_updateBasicState_ab[i] = false;
                    tinyusbJoystick_.sendData((const uint8_t *)&dap_state_basic_st[i], sizeof(DapStateBasic_t));
                    uint8_t tag = dap_state_basic_st[i].payloadHeader_st.pedalTag_u8;
                    if (tag < 3) {
                        if (dapBridgeState.payloadBridgeState_st.pedalAvailability_au8[tag] == 0) {
                            Serial.printf("[L]Found Pedal:%d\n", tag);
                            tinyusbJoystick_.printf("Found Pedal: %d", tag);
                        }
                        dapBridgeState.payloadBridgeState_st.pedalAvailability_au8[tag] = 1;
                    }
                    if (g_espNowError_ab[i]) {
                        Serial.printf("[L]Pedal:%d E:%d\n", tag, dap_state_basic_st[i].payloadPedalStateBasic_st.errorCode_u8);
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
                    Serial.printf("[L][DIAG] ServoConfig response forwarded to host for Pedal #%d\n", i);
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
                    Serial.printf("[L]Pedal:%d config returned\n", pedal_config_IDX);
                }
            }

            if (basicRssiUpdate) {
                dapBridgeState.payloadHeader_st.startOfFrame0_u8 = SOF_BYTE_0_U8;
                dapBridgeState.payloadHeader_st.startOfFrame1_u8 = SOF_BYTE_1_U8;
                dapBridgeState.payloadFooter_st.enfOfFrame0_u8 = EOF_BYTE_0_U8;
                dapBridgeState.payloadFooter_st.enfOfFrame1_u8 = EOF_BYTE_1_U8;
                (void)clampInt(rssiFilter.process(g_rssiDisplay_i32), -100, 0);
                dapBridgeState.payloadHeader_st.pedalTag_u8 = 5;
                dapBridgeState.payloadHeader_st.payloadType_u8 = DAP_PAYLOAD_TYPE_BRIDGE_STATE_U8;
                dapBridgeState.payloadHeader_st.version_u8 = DAP_VERSION_CONFIG_U8;
                dapBridgeState.payloadBridgeState_st.bridgeAction_u8 = 0;

                memcpy(dapBridgeState.payloadBridgeState_st.pedalRssiRealtime_ai32,
                       wirelessComm.getRssiArray(), sizeof(int32_t) * 3);
                dapBridgeState.payloadBridgeState_st.bridgeFirmwareVersion_au8[0] = versionMajor;
                dapBridgeState.payloadBridgeState_st.bridgeFirmwareVersion_au8[1] = versionMinor;
                dapBridgeState.payloadBridgeState_st.bridgeFirmwareVersion_au8[2] = versionPatch;

                memset(dapBridgeState.payloadBridgeState_st.macAddressDetected_au8, 0,
                       sizeof(dapBridgeState.payloadBridgeState_st.macAddressDetected_au8));
                for (int p = 0; p < 3; p++) {
                    memcpy(&dapBridgeState.payloadBridgeState_st.macAddressDetected_au8[p * 6],
                           wirelessComm.getPedalMac((uint8_t)p), 6);
                }
                dapBridgeState.payloadBridgeState_st.unassignedPedalCount_u8 = 0;
                dapBridgeState.payloadFooter_st.checkSum_u16 = checksumCalculator(
                    (uint8_t *)&dapBridgeState.payloadHeader_st,
                    sizeof(dapBridgeState.payloadHeader_st) + sizeof(dapBridgeState.payloadBridgeState_st));

                tinyusbJoystick_.sendData((const uint8_t *)&dapBridgeState, sizeof(DapBridgeState_t));
                basicRssiUpdate = false;
            }

            PayloadHidMessage_t receivedMsg;
            while (g_messageQueueHandle_pv != nullptr &&
                   xQueueReceive(g_messageQueueHandle_pv, &receivedMsg, (TickType_t)0) == pdTRUE) {
                int heapPedalId = -1;
                if (pedalDiag.shouldForwardBridgeLog(receivedMsg, isDebugMode, &heapPedalId)) {
                    tinyusbJoystick_.sendData((const uint8_t *)&receivedMsg, sizeof(PayloadHidMessage_t));
                    if (heapPedalId >= 0) {
                        pedalDiag.printHeapStatsForPedal(heapPedalId);
                    }
                }
            }

            if (pedalUpdateIntervalPrint) {
                if (isDebugMode) {
                    if (firstDebugMessage) {
                        firstDebugMessage = false;
                        tinyusbJoystick_.printf("Bridge Board:%s, Version:%s.", BRIDGE_BOARD, BRIDGE_FIRMWARE_VERSION);
                        const uint8_t *ownMac = wirelessComm.getOwnMac();
                        tinyusbJoystick_.printf("Bridge Original Mac: %02X:%02X:%02X:%02X:%02X:%02X",
                                                ownMac[0], ownMac[1], ownMac[2], ownMac[3], ownMac[4], ownMac[5]);
                        uint8_t espMac[6] = {0};
                        esp_read_mac(espMac, ESP_MAC_WIFI_STA);
                        tinyusbJoystick_.printf("Bridge Mac OverWritted: %02X:%02X:%02X:%02X:%02X:%02X",
                                                espMac[0], espMac[1], espMac[2], espMac[3], espMac[4], espMac[5]);
                        pedalDiag.printAllHeapStats();
                    }
                    for (int pedalIDX = 0; pedalIDX < 3; pedalIDX++) {
                        if (dapBridgeState.payloadBridgeState_st.pedalAvailability_au8[pedalIDX] == 1) {
                            tinyusbJoystick_.printf("Pedal %d, Update Interval: %d, RSSI: %d",
                                                    pedalIDX, (int)(millisNow() - g_pedalLastUpdate_au32[pedalIDX]),
                                                    (int)wirelessComm.getRssi((uint8_t)pedalIDX));
                        }
                    }
                }
                pedalUpdateIntervalPrint = false;
            }
        }
    }
}
