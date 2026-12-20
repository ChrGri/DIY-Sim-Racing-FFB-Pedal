#pragma once

#include <cstdint>
#include <cstddef>
#include <cstring>
#include "freertos/FreeRTOS.h"
#include "freertos/queue.h"
#include "esp_err.h"
#include "esp_now.h"
#include "esp_idf_version.h"
#include <DiyActivePedal_types.h>
#include "JoystickController.h"

#define ESPNOW_LOG_MAGIC_KEY_U8   0x99
#define ESPNOW_LOG_MAGIC_KEY_2_U8 0x97
#define ESPNOW_ASSIGNMENT_MAGIC_KEY_U8 0x99

extern int32_t g_rssiDisplay_i32;
extern bool g_espNowNoDevice_b;
extern bool g_updateBasicState_ab[3];
extern bool g_updateExtendState_ab[3];
extern bool g_pedalOtaAction_b;
extern uint16_t g_joystickValue_au16[3];
extern uint16_t g_joystickThrottleValueFromPedal_u16;
extern uint16_t g_joystickValueOriginal_au16[3];
extern uint32_t g_pedalLastUpdate_au32[3];
extern bool g_espNowRequestConfig_ab[3];
extern bool g_espNowError_ab[3];
extern uint16_t g_pedalThrottleValue_u16;
extern uint16_t g_pedalBrakeValue_u16;
extern uint16_t g_pedalClutchValue_u16;
extern uint8_t g_pedalStatus_u8;
extern uint8_t g_rudderLeftPedal_u8;
extern uint8_t g_rudderRightPedal_u8;
extern QueueHandle_t g_messageQueueHandle_pv;

extern DapStateBasic_t dap_state_basic_st[3];
extern DapStateExtended_t dap_state_extended_st[3];
extern DapConfig_t dap_config_st_Temp;
extern DapConfig_t dap_config_st_Clu;
extern DapConfig_t dap_config_st_Brk;
extern DapConfig_t dap_config_st_Gas;
extern DapConfig_t dap_config_st[3];
extern DAP_servo_config_st_t dap_servo_config_response_st[3];
extern bool send_servo_config_to_host[3];
extern uint16_t checksumCalculator(uint8_t *data, uint16_t length);

static inline uint16_t getPedalJoystickValue(uint8_t pedalId)
{
    switch (pedalId) {
        case PEDAL_ID_CLUTCH:   return g_pedalClutchValue_u16;
        case PEDAL_ID_BRAKE:    return g_pedalBrakeValue_u16;
        case PEDAL_ID_THROTTLE: return g_pedalThrottleValue_u16;
        default:                return JOYSTICK_CENTER;
    }
}

static inline bool macCheck(const uint8_t *macA, const uint8_t *macB)
{
    return memcmp(macA, macB, 6) == 0;
}

static inline bool isAllZeroMac(const uint8_t *mac)
{
    for (int i = 0; i < 6; i++) {
        if (mac[i] != 0) return false;
    }
    return true;
}

class WirelessCommunicationBridge {
public:
    void begin(const DapMacAddresses_t &macCfg);
    void applyMacConfig(const DapMacAddresses_t &macCfg);
    esp_err_t deinit();

    bool isStarted() const { return _started; }
    const uint8_t *getOwnMac() const { return _ownMac; }
    const uint8_t *getPedalMac(uint8_t idx) const { return _pedalMac[idx < 3 ? idx : 0]; }
    void setPedalMac(uint8_t idx, const uint8_t *mac) {
        if (idx < 3) memcpy(_pedalMac[idx], mac, 6);
    }
    uint8_t getChannel() const { return _currentChannel; }
    void setChannel(uint8_t ch) { _currentChannel = ch; }
    bool isPedalWirelessSyncEnabled(uint8_t idx) const { return idx < 3 ? _pedalWirelessSyncEnabled[idx] : false; }
    void setPedalWirelessSyncEnabled(uint8_t idx, bool enabled) {
        if (idx < 3) _pedalWirelessSyncEnabled[idx] = enabled;
    }
    const int32_t *getRssiArray() const { return _rssi; }
    int32_t getRssi(uint8_t idx) const { return idx < 3 ? _rssi[idx] : 0; }
    void setRssi(uint8_t idx, int32_t value) { if (idx < 3) _rssi[idx] = value; }
    uint32_t getTxSuccessCount() const { return _txSuccessCount; }
    uint32_t getTxFailCount() const { return _txFailCount; }
    uint32_t getTxErrCount() const { return _txErrCount; }
    uint32_t getTxNoMemCount() const { return _txNoMemCount_u32; }
    uint32_t getTxBusySkipCount() const { return _txBusySkipCount_u32; }
    bool isTxBusy() const;

    void printDiag();
    esp_err_t sendBroadcast(const uint8_t *data, size_t len);
    void sendUnicastRetry(const uint8_t *targetMac, const uint8_t *data, size_t len, int times, uint32_t delayMs);
    void sendToAllKnownPedalsRetry(const uint8_t *data, size_t len, int times, uint32_t delayMs);
    esp_err_t sendToWithRetry(const uint8_t *mac, const uint8_t *data, size_t len, uint32_t timeoutMs = 60);

    esp_err_t sendConfigToPedal(uint8_t pedalIdx, const DapConfig_t &pkt);
    esp_err_t sendActionToPedal(uint8_t pedalIdx, const DapActions_t &pkt);
    esp_err_t sendEffectPipelineToPedal(uint8_t pedalIdx, const DapEffectPipeline_t &pkt);
    esp_err_t sendServoConfigToPedal(uint8_t pedalIdx, const DAP_servo_config_st_t &pkt);
    esp_err_t sendOtaToPedal(uint8_t pedalIdx, const DapActionOta_t &pkt);
    esp_err_t sendAssignmentSync(const DapAssignmentReg_t &pkt);

    // Silent wireless discovery pairing window (separate from legacy USB flow)
    static constexpr int MAX_PAIR_CANDIDATES = 5;
    static constexpr int32_t PAIRING_MIN_RSSI_DBM = -85;
    void startPairingWindow(uint32_t durationMs = 60000);
    void stopPairingWindow();
    bool isPairingWindowActive() const;
    esp_err_t sendDiscoveryBeacon();
    esp_err_t sendCandidateBeep(uint8_t candidateIdx, const DapActions_t &pkt);
    void markPedalsNeedPairSync();
    bool needsPairSync(uint8_t idx) const { return idx < 3 ? _pedalNeedsPairSync[idx] : false; }
    void clearPedalNeedPairSync(uint8_t idx) { if (idx < 3) _pedalNeedsPairSync[idx] = false; }
    void setActiveAssignmentTxSlot(int8_t slot) { _activeAssignmentTxSlot_i8 = slot; }

    void handleRecv(const esp_now_recv_info_t *info, const uint8_t *data, int len);
    void handleSent(esp_now_send_status_t status);

private:
    uint8_t _broadcastMac[6] = {0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF};
    uint8_t _ownMac[6] = {0};
    uint8_t _pedalMac[3][6] = {{0}};
    uint8_t _registeredPedalMac[3][6] = {{0}};
    uint8_t _currentChannel = 11;
    bool _started = false;
    bool _pedalWirelessSyncEnabled[3] = {true, true, true};
    int32_t _rssi[3] = {0, 0, 0};
    uint32_t _txSuccessCount = 0;
    uint32_t _txFailCount = 0;
    uint32_t _txErrCount = 0;

    bool _txInFlight_b = false;
    uint32_t _lastSendTime_u32 = 0;
    uint32_t _noMemBackoffUntil_ms = 0;
    uint32_t _txNoMemCount_u32 = 0;
    uint32_t _txBusySkipCount_u32 = 0;

    uint32_t _diagRx_u32[3] = {0, 0, 0};
    uint32_t _diagAccepted_u32[3] = {0, 0, 0};
    uint32_t _diagDropSyncOff_u32[3] = {0, 0, 0};
    uint32_t _diagDropBad_u32[3] = {0, 0, 0};
    uint32_t _diagLastRxMs_u32[3] = {0, 0, 0};
    uint32_t _diagTxOk_u32[3] = {0, 0, 0};
    uint32_t _diagTxFail_u32[3] = {0, 0, 0};
    uint32_t _diagRxUnknownMac_u32 = 0;
    uint8_t _diagLastUnknownMac[6] = {0};
    volatile int8_t _txInFlightSlot_i8 = -1;

    // Pairing window state
    uint32_t _pairingWindowUntil_ms = 0;
    bool _pairingWindowOpen_b = false;
    uint8_t _candidateMac[MAX_PAIR_CANDIDATES][6] = {{0}};
    int32_t _candidateRssi[MAX_PAIR_CANDIDATES] = {0};
    uint8_t _candidateCount = 0;
    bool _pedalNeedsPairSync[3] = {false, false, false};
    volatile int8_t _activeAssignmentTxSlot_i8 = -1;

    void emitDiagLine(const char *line);
    esp_err_t sendTo(const uint8_t *mac, const uint8_t *data, size_t len);
    bool ensurePeer(const uint8_t *mac);
    void syncPeerTable();
    void handlePairingDiscoverPacket(const esp_now_recv_info_t *info, const uint8_t *data, int len);
    void handleLogPacket(const uint8_t *data, int len);
    void handleStateBasicPacket(const uint8_t *data, uint8_t pedalTag);
    void handleStateExtendedPacket(const uint8_t *data, uint8_t pedalTag);
    void handleConfigEchoPacket(const uint8_t *data, uint8_t pedalTag);
    void handleServoConfigPacket(const uint8_t *data, uint8_t pedalTag);
};

extern WirelessCommunicationBridge wirelessComm;
