#include "WirelessCommunication_bridge.h"
#include "UartSerial.h"

#include <cstdio>
#include "sdkconfig.h"
#include "esp_event.h"
#include "esp_mac.h"
#include "esp_netif.h"
#include "esp_timer.h"
#include "esp_wifi.h"

int32_t g_rssiDisplay_i32 = 0;
bool g_espNowNoDevice_b = false;
bool g_updateBasicState_ab[3] = {false, false, false};
bool g_updateExtendState_ab[3] = {false, false, false};
bool g_pedalOtaAction_b = false;
uint16_t g_joystickValue_au16[3] = {0, 0, 0};
uint16_t g_joystickThrottleValueFromPedal_u16 = 0;
uint16_t g_joystickValueOriginal_au16[3] = {0, 0, 0};
uint32_t g_pedalLastUpdate_au32[3] = {1, 1, 1};
bool g_espNowRequestConfig_ab[3] = {false, false, false};
bool g_espNowError_ab[3] = {false, false, false};
uint16_t g_pedalThrottleValue_u16 = 0;
uint16_t g_pedalBrakeValue_u16 = 0;
uint16_t g_pedalClutchValue_u16 = 0;
uint8_t g_pedalStatus_u8 = 0;
uint8_t g_rudderLeftPedal_u8 = PEDAL_ID_UNKNOWN;
uint8_t g_rudderRightPedal_u8 = PEDAL_ID_THROTTLE;
QueueHandle_t g_messageQueueHandle_pv = nullptr;

WirelessCommunicationBridge wirelessComm;

static uint32_t getMillis()
{
    return (uint32_t)(esp_timer_get_time() / 1000ULL);
}

static void sWirelessCommRecvTrampoline(const esp_now_recv_info_t *info, const uint8_t *data, int len)
{
    wirelessComm.handleRecv(info, data, len);
}

#if ESP_IDF_VERSION >= ESP_IDF_VERSION_VAL(5, 5, 0)
static void sWirelessCommSentTrampoline(const esp_now_send_info_t *info, esp_now_send_status_t status)
{
    (void)info;
    wirelessComm.handleSent(status);
}
#else
static void sWirelessCommSentTrampoline(const uint8_t *mac_addr, esp_now_send_status_t status)
{
    (void)mac_addr;
    wirelessComm.handleSent(status);
}
#endif

void WirelessCommunicationBridge::begin(const DapMacAddresses_t &macCfg)
{
    ESP_ERROR_CHECK(esp_netif_init());
    ESP_ERROR_CHECK(esp_event_loop_create_default());

    wifi_init_config_t cfg = WIFI_INIT_CONFIG_DEFAULT();
    ESP_ERROR_CHECK(esp_wifi_init(&cfg));
    ESP_ERROR_CHECK(esp_wifi_set_storage(WIFI_STORAGE_RAM));
    ESP_ERROR_CHECK(esp_wifi_set_mode(WIFI_MODE_STA));
    ESP_ERROR_CHECK(esp_wifi_start());
    ESP_ERROR_CHECK(esp_wifi_set_ps(WIFI_PS_NONE));

    Serial.println("[L]Initializing Wifi.");
    vTaskDelay(pdMS_TO_TICKS(100));

    ESP_ERROR_CHECK(esp_read_mac(_ownMac, ESP_MAC_WIFI_STA));
    Serial.printf("[L]Bridge Factory Hardware Mac: %02X:%02X:%02X:%02X:%02X:%02X\n",
                  _ownMac[0], _ownMac[1], _ownMac[2], _ownMac[3], _ownMac[4], _ownMac[5]);

    Serial.println("[L]Initializing ESP-NOW");
    ESP_ERROR_CHECK(esp_now_init());
#if ESP_IDF_VERSION < ESP_IDF_VERSION_VAL(6, 0, 0)
    ESP_ERROR_CHECK(esp_wifi_config_espnow_rate(WIFI_IF_STA, WIFI_PHY_RATE_11M_L));
#endif
#ifdef CONFIG_BRIDGE_LOWER_WIFI_TX_POWER
    // 34 * 0.25 dBm = 8.5 dBm (matches Arduino WIFI_POWER_8_5dBm)
    ESP_ERROR_CHECK(esp_wifi_set_max_tx_power(34));
    Serial.println("[L]Setting Wifi strength to 8.5dBm");
    tinyusbJoystick_.printf("Setting Wifi strength to 8.5dBm");
#endif

    applyMacConfig(macCfg);
    for (int i = 0; i < 3; i++) {
        Serial.printf("[L]Configured Pedal #%d Mac: %02X:%02X:%02X:%02X:%02X:%02X\n",
                      i, _pedalMac[i][0], _pedalMac[i][1], _pedalMac[i][2],
                      _pedalMac[i][3], _pedalMac[i][4], _pedalMac[i][5]);
        tinyusbJoystick_.printf("Configured Pedal #%d Mac: %02X:%02X:%02X:%02X:%02X:%02X",
                                i, _pedalMac[i][0], _pedalMac[i][1], _pedalMac[i][2],
                                _pedalMac[i][3], _pedalMac[i][4], _pedalMac[i][5]);
    }

    bool peerOk = true;
    if (!esp_now_is_peer_exist(_broadcastMac)) {
        esp_now_peer_info_t broadcastPeer = {};
        memcpy(broadcastPeer.peer_addr, _broadcastMac, 6);
        broadcastPeer.channel = 0;
        broadcastPeer.ifidx = WIFI_IF_STA;
        broadcastPeer.encrypt = false;
        if (esp_now_add_peer(&broadcastPeer) != ESP_OK) {
            peerOk = false;
        }
    }
    if (peerOk) {
        Serial.println("[L]Peers added successfully.");
        tinyusbJoystick_.printf("Peers added successfully.");
    }

    uint8_t hwChan = 0;
    wifi_second_chan_t secChan = WIFI_SECOND_CHAN_NONE;
    esp_wifi_get_channel(&hwChan, &secChan);
    tinyusbJoystick_.printf("Bridge HW MAC: %02X:%02X:%02X:%02X:%02X:%02X",
                            _ownMac[0], _ownMac[1], _ownMac[2], _ownMac[3], _ownMac[4], _ownMac[5]);
    tinyusbJoystick_.printf("Bridge Radio HW-Channel: %d (cfg: %d)", hwChan, _currentChannel);

    ESP_ERROR_CHECK(esp_now_register_recv_cb(sWirelessCommRecvTrampoline));
    ESP_ERROR_CHECK(esp_now_register_send_cb(sWirelessCommSentTrampoline));

    Serial.printf("[L]ESPNow Channel: %d\n", _currentChannel);
    tinyusbJoystick_.printf("ESPNow Channel: %d", _currentChannel);

    _started = true;
    Serial.println("[L]ESPNow Initialized");
}

void WirelessCommunicationBridge::applyMacConfig(const DapMacAddresses_t &macCfg)
{
    uint8_t ch = macCfg.payloadMacAddresses_st.wifiChannel_u8;
    if (ch >= 1 && ch <= 13) {
        _currentChannel = ch;
    }
    esp_wifi_set_channel(_currentChannel, WIFI_SECOND_CHAN_NONE);
    for (int i = 0; i < 3; i++) {
        memcpy(_pedalMac[i], macCfg.payloadMacAddresses_st.macAddress_aau8[i], 6);
    }
    syncPeerTable();
}

esp_err_t WirelessCommunicationBridge::deinit()
{
    esp_err_t result = esp_now_deinit();
    _started = false;
    return result;
}

bool WirelessCommunicationBridge::isTxBusy() const
{
    return _txInFlight_b || getMillis() < _noMemBackoffUntil_ms;
}

void WirelessCommunicationBridge::emitDiagLine(const char *line)
{
    Serial.printf("[L]%s\n", line);
    tinyusbJoystick_.printf("%s", line);
}

void WirelessCommunicationBridge::printDiag()
{
    char line[230];
    snprintf(line, sizeof(line),
             "[DIAG] Bridge ch=%u ownMAC=%02X:%02X:%02X:%02X:%02X:%02X "
             "RxUnknownMac=%lu last=%02X:%02X:%02X:%02X:%02X:%02X",
             _currentChannel, _ownMac[0], _ownMac[1], _ownMac[2], _ownMac[3],
             _ownMac[4], _ownMac[5], (unsigned long)_diagRxUnknownMac_u32,
             _diagLastUnknownMac[0], _diagLastUnknownMac[1], _diagLastUnknownMac[2],
             _diagLastUnknownMac[3], _diagLastUnknownMac[4], _diagLastUnknownMac[5]);
    emitDiagLine(line);
    uint32_t now = getMillis();
    for (int p = 0; p < 3; p++) {
        if (isAllZeroMac(_pedalMac[p])) continue;
        char lastRx[16];
        if (_diagLastRxMs_u32[p] == 0) {
            snprintf(lastRx, sizeof(lastRx), "never");
        } else {
            snprintf(lastRx, sizeof(lastRx), "%lums", (unsigned long)(now - _diagLastRxMs_u32[p]));
        }
        snprintf(line, sizeof(line),
                 "[DIAG] Slot%d MAC=%02X:%02X:%02X:%02X:%02X:%02X syncOn=%u "
                 "Rx=%lu Accepted=%lu DropSyncOff=%lu DropBad=%lu LastRx=%s RSSI=%d "
                 "TxOk=%lu TxFail=%lu",
                 p, _pedalMac[p][0], _pedalMac[p][1], _pedalMac[p][2],
                 _pedalMac[p][3], _pedalMac[p][4], _pedalMac[p][5],
                 (unsigned)_pedalWirelessSyncEnabled[p], (unsigned long)_diagRx_u32[p],
                 (unsigned long)_diagAccepted_u32[p], (unsigned long)_diagDropSyncOff_u32[p],
                 (unsigned long)_diagDropBad_u32[p], lastRx, (int)_rssi[p],
                 (unsigned long)_diagTxOk_u32[p], (unsigned long)_diagTxFail_u32[p]);
        emitDiagLine(line);
    }
}

esp_err_t WirelessCommunicationBridge::sendBroadcast(const uint8_t *data, size_t len)
{
    return sendTo(_broadcastMac, data, len);
}

void WirelessCommunicationBridge::sendUnicastRetry(const uint8_t *targetMac, const uint8_t *data, size_t len, int times, uint32_t delayMs)
{
    if (isAllZeroMac(targetMac)) return;
    for (int i = 0; i < times; i++) {
        sendTo(targetMac, data, len);
        vTaskDelay(pdMS_TO_TICKS(delayMs));
    }
}

void WirelessCommunicationBridge::sendToAllKnownPedalsRetry(const uint8_t *data, size_t len, int times, uint32_t delayMs)
{
    for (int i = 0; i < times; i++) {
        for (int p = 0; p < 3; p++) {
            if (!isAllZeroMac(_pedalMac[p])) {
                sendToWithRetry(_pedalMac[p], data, len, 60);
                vTaskDelay(pdMS_TO_TICKS(10));
            }
        }
        vTaskDelay(pdMS_TO_TICKS(delayMs));
    }
}

esp_err_t WirelessCommunicationBridge::sendToWithRetry(const uint8_t *mac, const uint8_t *data, size_t len, uint32_t timeoutMs)
{
    uint32_t start = getMillis();
    esp_err_t res;
    do {
        res = sendTo(mac, data, len);
        if (res == ESP_OK) return res;
        vTaskDelay(pdMS_TO_TICKS(2));
    } while (getMillis() - start < timeoutMs);
    return res;
}

esp_err_t WirelessCommunicationBridge::sendConfigToPedal(uint8_t pedalIdx, const DapConfig_t &pkt)
{
    if (pedalIdx >= 3 || isAllZeroMac(_pedalMac[pedalIdx])) return ESP_ERR_INVALID_ARG;
    return sendToWithRetry(_pedalMac[pedalIdx], (const uint8_t *)&pkt, sizeof(pkt));
}

esp_err_t WirelessCommunicationBridge::sendActionToPedal(uint8_t pedalIdx, const DapActions_t &pkt)
{
    if (pedalIdx >= 3 || isAllZeroMac(_pedalMac[pedalIdx])) return ESP_ERR_INVALID_ARG;
    bool oneShot = pkt.payloadPedalAction_st.returnPedalConfig_u8 != 0 ||
                   pkt.payloadPedalAction_st.systemAction_u8 != 0;
    if (oneShot) {
        return sendToWithRetry(_pedalMac[pedalIdx], (const uint8_t *)&pkt, sizeof(pkt));
    }
    return sendTo(_pedalMac[pedalIdx], (const uint8_t *)&pkt, sizeof(pkt));
}

esp_err_t WirelessCommunicationBridge::sendEffectPipelineToPedal(uint8_t pedalIdx, const DapEffectPipeline_t &pkt)
{
    if (pedalIdx >= 3 || isAllZeroMac(_pedalMac[pedalIdx])) return ESP_ERR_INVALID_ARG;
    return sendTo(_pedalMac[pedalIdx], (const uint8_t *)&pkt, sizeof(pkt));
}

esp_err_t WirelessCommunicationBridge::sendServoConfigToPedal(uint8_t pedalIdx, const DAP_servo_config_st_t &pkt)
{
    if (pedalIdx >= 3 || isAllZeroMac(_pedalMac[pedalIdx])) return ESP_ERR_INVALID_ARG;
    return sendToWithRetry(_pedalMac[pedalIdx], (const uint8_t *)&pkt, sizeof(pkt));
}

esp_err_t WirelessCommunicationBridge::sendOtaToPedal(uint8_t pedalIdx, const DapActionOta_t &pkt)
{
    if (pedalIdx >= 3 || isAllZeroMac(_pedalMac[pedalIdx])) return ESP_ERR_INVALID_ARG;
    return sendToWithRetry(_pedalMac[pedalIdx], (const uint8_t *)&pkt, sizeof(pkt));
}

esp_err_t WirelessCommunicationBridge::sendAssignmentSync(const DapAssignmentReg_t &pkt)
{
    if (pkt.deviceId_u8 >= 3 || isAllZeroMac(_pedalMac[pkt.deviceId_u8])) return ESP_ERR_INVALID_ARG;
    ensurePeer(_pedalMac[pkt.deviceId_u8]);
    return sendTo(_pedalMac[pkt.deviceId_u8], (const uint8_t *)&pkt, sizeof(pkt));
}

void WirelessCommunicationBridge::startPairingWindow(uint32_t durationMs)
{
    _candidateCount = 0;
    memset(_candidateMac, 0, sizeof(_candidateMac));
    memset(_candidateRssi, 0, sizeof(_candidateRssi));
    _pairingWindowUntil_ms = getMillis() + durationMs;
    _pairingWindowOpen_b = true;
    Serial.printf("[L][PAIR_WINDOW] STATE=OPEN TIMEOUT=%lu\n", (unsigned long)(durationMs / 1000));
    tinyusbJoystick_.printf("[PAIR_WINDOW] STATE=OPEN TIMEOUT=%lu", (unsigned long)(durationMs / 1000));
}

void WirelessCommunicationBridge::stopPairingWindow()
{
    if (!_pairingWindowOpen_b) return;
    _pairingWindowOpen_b = false;
    _pairingWindowUntil_ms = 0;
    Serial.println("[L][PAIR_WINDOW] STATE=CLOSED");
    tinyusbJoystick_.printf("[PAIR_WINDOW] STATE=CLOSED");
}

bool WirelessCommunicationBridge::isPairingWindowActive() const
{
    if (!_pairingWindowOpen_b) return false;
    if ((int32_t)(_pairingWindowUntil_ms - getMillis()) <= 0) {
        return false;
    }
    return true;
}

esp_err_t WirelessCommunicationBridge::sendDiscoveryBeacon()
{
    if (!isPairingWindowActive()) return ESP_ERR_INVALID_STATE;
    DapAssignmentReg_t beacon = {};
    beacon.payloadType_u8 = DAP_PAYLOAD_TYPE_ASSIGNMENT_U8;
    beacon.magicKey_u8 = ESPNOW_ASSIGNMENT_MAGIC_KEY_U8;
    beacon.isAdvancedPaired_u8 = 0; // 0 = discovery beacon
    beacon.deviceId_u8 = 3;         // 3 = Bridge
    beacon.pairStatus_au8[0] = _currentChannel; // Exact Bridge channel (prevents adjacent-channel lock like ch=9 for ch=10)
    beacon.pairStatus_au8[3] = 1;
    memcpy(beacon.pairedMac_aau8[3], _ownMac, 6);
    beacon.crc_u16 = checksumCalculator((uint8_t *)&beacon,
                                        sizeof(DapAssignmentReg_t) - sizeof(uint16_t));
    esp_err_t res = sendBroadcast((const uint8_t *)&beacon, sizeof(beacon));
    static uint32_t lastBeaconLogMs = 0;
    uint32_t now = getMillis();
    if (now - lastBeaconLogMs >= 5000) {
        lastBeaconLogMs = now;
        tinyusbJoystick_.printf("[PAIR] Beacon TX ch=%u res=%s", _currentChannel, esp_err_to_name(res));
    }
    return res;
}

esp_err_t WirelessCommunicationBridge::sendCandidateBeep(uint8_t candidateIdx, const DapActions_t &pkt)
{
    if (candidateIdx >= _candidateCount || isAllZeroMac(_candidateMac[candidateIdx])) {
        return ESP_ERR_INVALID_ARG;
    }
    if (!ensurePeer(_candidateMac[candidateIdx])) {
        return ESP_FAIL;
    }
    return sendToWithRetry(_candidateMac[candidateIdx], (const uint8_t *)&pkt, sizeof(pkt), 100);
}

void WirelessCommunicationBridge::markPedalsNeedPairSync()
{
    for (int p = 0; p < 3; p++) {
        _pedalNeedsPairSync[p] = !isAllZeroMac(_pedalMac[p]);
    }
}

void WirelessCommunicationBridge::handlePairingDiscoverPacket(const esp_now_recv_info_t *info, const uint8_t *data, int len)
{
    if (len != sizeof(DapEspPairing_t)) return;
    DapEspPairing_t pkt;
    memcpy(&pkt, data, sizeof(DapEspPairing_t));
    if (pkt.payloadHeader_st.payloadType_u8 != DAP_PAYLOAD_TYPE_ESPNOW_PAIRING_U8 ||
        pkt.payloadHeader_st.version_u8 != DAP_VERSION_CONFIG_U8) {
        tinyusbJoystick_.printf("[PAIR] Drop discover: type=%u ver=%u",
                                pkt.payloadHeader_st.payloadType_u8,
                                pkt.payloadHeader_st.version_u8);
        return;
    }
    uint16_t crc = checksumCalculator((uint8_t *)&pkt.payloadHeader_st,
                                      sizeof(pkt.payloadHeader_st) + sizeof(pkt.payloadEspnowInfo_st));
    if (crc != pkt.payloadFooter_st.checkSum_u16) {
        tinyusbJoystick_.printf("[PAIR] Drop discover: bad CRC");
        return;
    }
    int32_t rssi = (info->rx_ctrl != nullptr) ? info->rx_ctrl->rssi : -100;
    if (rssi < PAIRING_MIN_RSSI_DBM) {
        tinyusbJoystick_.printf("[PAIR] Drop discover: weak RSSI=%d (min %d)",
                                (int)rssi, (int)PAIRING_MIN_RSSI_DBM);
        return;
    }

    int idx = -1;
    for (int i = 0; i < _candidateCount; i++) {
        if (macCheck(_candidateMac[i], info->src_addr)) {
            idx = i;
            break;
        }
    }
    bool isNew = false;
    if (idx < 0) {
        if (_candidateCount >= MAX_PAIR_CANDIDATES) return;
        idx = _candidateCount++;
        memcpy(_candidateMac[idx], info->src_addr, 6);
        isNew = true;
    }
    _candidateRssi[idx] = rssi;
    if (isNew) {
        const uint8_t *m = _candidateMac[idx];
        Serial.printf("[L][PAIR_CANDIDATE] IDX=%d MAC=%02X:%02X:%02X:%02X:%02X:%02X RSSI=%d\n",
                      idx, m[0], m[1], m[2], m[3], m[4], m[5], (int)rssi);
        tinyusbJoystick_.printf("[PAIR_CANDIDATE] IDX=%d MAC=%02X:%02X:%02X:%02X:%02X:%02X RSSI=%d",
                                idx, m[0], m[1], m[2], m[3], m[4], m[5], (int)rssi);
    }
}

esp_err_t WirelessCommunicationBridge::sendTo(const uint8_t *mac, const uint8_t *data, size_t len)
{
    uint32_t now = getMillis();
    if (now < _noMemBackoffUntil_ms) {
        _txBusySkipCount_u32++;
        return ESP_ERR_ESPNOW_NO_MEM;
    }
    if (_txInFlight_b) {
        if (now - _lastSendTime_u32 > 25) {
            _txInFlight_b = false;
        } else {
            _txBusySkipCount_u32++;
            return ESP_ERR_ESPNOW_INTERNAL;
        }
    }
    _txInFlight_b = true;
    _lastSendTime_u32 = now;
    _txInFlightSlot_i8 = -1;
    for (int p = 0; p < 3; p++) {
        if (macCheck(mac, _pedalMac[p])) {
            _txInFlightSlot_i8 = p;
            break;
        }
    }
    esp_err_t res = esp_now_send(mac, data, len);
    if (res != ESP_OK) {
        _txInFlight_b = false;
        _txInFlightSlot_i8 = -1;
        _txErrCount++;
        if (res == ESP_ERR_ESPNOW_NO_MEM) {
            _noMemBackoffUntil_ms = now + 15;
            _txNoMemCount_u32++;
        }
    }
    return res;
}

bool WirelessCommunicationBridge::ensurePeer(const uint8_t *mac)
{
    if (isAllZeroMac(mac)) return false;
    if (esp_now_is_peer_exist(mac)) return true;
    esp_now_peer_info_t peer = {};
    memcpy(peer.peer_addr, mac, 6);
    peer.channel = 0;
    peer.ifidx = WIFI_IF_STA;
    peer.encrypt = false;
    if (esp_now_add_peer(&peer) != ESP_OK) {
        return false;
    }
#if ESP_IDF_VERSION >= ESP_IDF_VERSION_VAL(6, 0, 0)
    esp_now_rate_config_t rate_cfg = {};
    rate_cfg.phymode = WIFI_PHY_MODE_11B;
    rate_cfg.rate = WIFI_PHY_RATE_11M_L;
    esp_now_set_peer_rate_config(mac, &rate_cfg);
#endif
    return true;
}

void WirelessCommunicationBridge::syncPeerTable()
{
    for (int i = 0; i < 3; i++) {
        bool changed = memcmp(_pedalMac[i], _registeredPedalMac[i], 6) != 0;
        if (!changed) continue;
        if (!isAllZeroMac(_registeredPedalMac[i])) {
            esp_now_del_peer(_registeredPedalMac[i]);
            memset(_registeredPedalMac[i], 0, 6);
        }
        if (!isAllZeroMac(_pedalMac[i]) && ensurePeer(_pedalMac[i])) {
            memcpy(_registeredPedalMac[i], _pedalMac[i], 6);
        }
    }
}

void WirelessCommunicationBridge::handleRecv(const esp_now_recv_info_t *info, const uint8_t *data, int len)
{
    if (info == nullptr || info->src_addr == nullptr || data == nullptr || len <= 0) {
        return;
    }

    // Ignore pedal-to-pedal RSSI probe broadcasts (4 bytes, magic 0xD5 0x51).
    if (len == 4 && data[0] == 0xD5 && data[1] == 0x51) {
        return;
    }

    bool isLogPacket = (len >= 4 &&
                        data[0] == DAP_PAYLOAD_TYPE_ESPNOW_LOG_U8 &&
                        data[1] == ESPNOW_LOG_MAGIC_KEY_U8 &&
                        data[2] == ESPNOW_LOG_MAGIC_KEY_2_U8);

    int matchedSlot = -1;
    for (int p = 0; p < 3; p++) {
        if (macCheck(info->src_addr, _pedalMac[p])) {
            matchedSlot = p;
            if (info->rx_ctrl != nullptr) {
                _rssi[p] = info->rx_ctrl->rssi;
                g_rssiDisplay_i32 = _rssi[p];
            }
            break;
        }
    }

    if (matchedSlot >= 0) {
        _diagRx_u32[matchedSlot]++;
        _diagLastRxMs_u32[matchedSlot] = getMillis() | 1;
    }

    if (matchedSlot < 0 && !isLogPacket) {
        if (isPairingWindowActive()) {
            if (len == sizeof(DapEspPairing_t)) {
                handlePairingDiscoverPacket(info, data, len);
                return;
            }
            static uint32_t lastPairLenLogMs = 0;
            if (getMillis() - lastPairLenLogMs > 2000) {
                lastPairLenLogMs = getMillis();
                const uint8_t *m = info->src_addr;
                uint8_t pktType = (len > 2) ? data[2] : 0;
                tinyusbJoystick_.printf("[PAIR] RX unknown len=%d (expect %d) type=%u from %02X:%02X:%02X:%02X:%02X:%02X",
                                        len, (int)sizeof(DapEspPairing_t), pktType,
                                        m[0], m[1], m[2], m[3], m[4], m[5]);
            }
            return;
        }
        _diagRxUnknownMac_u32++;
        memcpy(_diagLastUnknownMac, info->src_addr, 6);
        static uint32_t lastRejectPrint_u32 = 0;
        if (getMillis() - lastRejectPrint_u32 > 3000) {
            lastRejectPrint_u32 = getMillis();
            const uint8_t *m = info->src_addr;
            uint8_t pktType = (len > 2) ? data[2] : 0;
            Serial.printf("[ESPNOW RX] Rejected unknown sender %02X:%02X:%02X:%02X:%02X:%02X (len=%d, type=%u)\n",
                          m[0], m[1], m[2], m[3], m[4], m[5], len, pktType);
            tinyusbJoystick_.printf("[ESPNOW RX] Rejected unknown sender %02X:%02X:%02X:%02X:%02X:%02X (len=%d, type=%u)\n",
                                    m[0], m[1], m[2], m[3], m[4], m[5], len, pktType);
        }
        return;
    }

    if (isLogPacket) {
        handleLogPacket(data, len);
        return;
    }
    if (len == sizeof(DapStateBasic_t)) {
        handleStateBasicPacket(data, (uint8_t)matchedSlot);
        return;
    }
    if (len == sizeof(DapStateExtended_t)) {
        handleStateExtendedPacket(data, (uint8_t)matchedSlot);
        return;
    }
    if (len == sizeof(DapConfig_t)) {
        handleConfigEchoPacket(data, (uint8_t)matchedSlot);
        return;
    }
    if (len == sizeof(DAP_servo_config_st_t)) {
        handleServoConfigPacket(data, (uint8_t)matchedSlot);
        return;
    }
}

void WirelessCommunicationBridge::handleSent(esp_now_send_status_t status)
{
    _txInFlight_b = false;
    if (status == ESP_NOW_SEND_SUCCESS) {
        _txSuccessCount++;
    } else {
        _txFailCount++;
    }
    if (_txInFlightSlot_i8 >= 0) {
        if (status == ESP_NOW_SEND_SUCCESS) {
            _diagTxOk_u32[_txInFlightSlot_i8]++;
            if (_activeAssignmentTxSlot_i8 == _txInFlightSlot_i8) {
                _pedalNeedsPairSync[_txInFlightSlot_i8] = false;
                _activeAssignmentTxSlot_i8 = -1;
            }
        } else {
            _diagTxFail_u32[_txInFlightSlot_i8]++;
            if (_activeAssignmentTxSlot_i8 == _txInFlightSlot_i8) {
                _activeAssignmentTxSlot_i8 = -1;
            }
        }
        _txInFlightSlot_i8 = -1;
    }
}

void WirelessCommunicationBridge::handleLogPacket(const uint8_t *data, int len)
{
    PayloadHidMessage_t receivedMsg = {};
    int copyLen = data[3];
    if (copyLen >= (int)sizeof(receivedMsg.text_ac)) copyLen = sizeof(receivedMsg.text_ac) - 1;
    if (copyLen <= 0 || 4 + copyLen > len) return;
    receivedMsg.payloadType_u8 = DAP_PAYLOAD_TYPE_ESPNOW_LOG_U8;
    receivedMsg.magicKey1_u8 = ESPNOW_LOG_MAGIC_KEY_U8;
    receivedMsg.magicKey2_u8 = ESPNOW_LOG_MAGIC_KEY_2_U8;
    receivedMsg.length_u8 = (uint8_t)copyLen;
    memcpy(receivedMsg.text_ac, &data[4], copyLen);
    receivedMsg.text_ac[copyLen] = '\0';
    if (g_messageQueueHandle_pv != nullptr) {
        xQueueSend(g_messageQueueHandle_pv, &receivedMsg, 0);
    }
}

void WirelessCommunicationBridge::handleStateBasicPacket(const uint8_t *data, uint8_t pedalTag)
{
    DapStateBasic_t local;
    memcpy(&local, data, sizeof(DapStateBasic_t));
    if (local.payloadHeader_st.version_u8 != DAP_VERSION_CONFIG_U8 ||
        local.payloadHeader_st.payloadType_u8 != DAP_PAYLOAD_TYPE_STATE_BASIC_U8) {
        _diagDropBad_u32[pedalTag]++;
        return;
    }
    uint16_t crc = checksumCalculator((uint8_t *)(&local.payloadHeader_st),
                                      sizeof(local.payloadHeader_st) + sizeof(local.payloadPedalStateBasic_st));
    if (crc != local.payloadFooter_st.checkSum_u16) {
        _diagDropBad_u32[pedalTag]++;
        return;
    }
    if (!_pedalWirelessSyncEnabled[pedalTag]) {
        _diagDropSyncOff_u32[pedalTag]++;
        return;
    }
    memcpy(&dap_state_basic_st[pedalTag], data, sizeof(DapStateBasic_t));
    dap_state_basic_st[pedalTag].payloadHeader_st.pedalTag_u8 = pedalTag;
    g_updateBasicState_ab[pedalTag] = true;
    g_pedalLastUpdate_au32[pedalTag] = getMillis();
    if (local.payloadPedalStateBasic_st.errorCode_u8 != 0) g_espNowError_ab[pedalTag] = true;

    float joystickData_u32 = dap_state_basic_st[pedalTag].payloadPedalStateBasic_st.joystickOutput_u16 / 32767.0f * 10000.0f;
    uint16_t joystickNormalizedToInt16 = dap_state_basic_st[pedalTag].payloadPedalStateBasic_st.joystickOutput_u16;
    switch (pedalTag) {
        case PEDAL_ID_CLUTCH:
            g_pedalClutchValue_u16 = joystickNormalizedToInt16;
            g_joystickValue_au16[0] = (uint16_t)joystickData_u32;
            g_joystickValueOriginal_au16[0] = joystickNormalizedToInt16;
            break;
        case PEDAL_ID_BRAKE:
            g_pedalBrakeValue_u16 = joystickNormalizedToInt16;
            g_joystickValue_au16[1] = (uint16_t)joystickData_u32;
            g_joystickValueOriginal_au16[1] = joystickNormalizedToInt16;
            break;
        case PEDAL_ID_THROTTLE:
            g_pedalThrottleValue_u16 = joystickNormalizedToInt16;
            g_joystickValue_au16[2] = (uint16_t)joystickData_u32;
            g_joystickValueOriginal_au16[2] = joystickNormalizedToInt16;
            g_joystickThrottleValueFromPedal_u16 = joystickNormalizedToInt16;
            break;
        default:
            break;
    }
    if (pedalTag == g_rudderRightPedal_u8) {
        g_pedalStatus_u8 = dap_state_basic_st[pedalTag].payloadPedalStateBasic_st.pedalStatus_u8;
    }
    _diagAccepted_u32[pedalTag]++;
}

void WirelessCommunicationBridge::handleStateExtendedPacket(const uint8_t *data, uint8_t pedalTag)
{
    DapStateExtended_t local;
    memcpy(&local, data, sizeof(DapStateExtended_t));
    if (local.payloadHeader_st.version_u8 != DAP_VERSION_CONFIG_U8 ||
        local.payloadHeader_st.payloadType_u8 != DAP_PAYLOAD_TYPE_STATE_EXTENDED_U8) {
        _diagDropBad_u32[pedalTag]++;
        return;
    }
    uint16_t crc = checksumCalculator((uint8_t *)(&local.payloadHeader_st),
                                      sizeof(local.payloadHeader_st) + sizeof(local.payloadPedalStateExtended_st));
    if (crc != local.payloadFooter_st.checkSum_u16) {
        _diagDropBad_u32[pedalTag]++;
        return;
    }
    if (!_pedalWirelessSyncEnabled[pedalTag]) {
        _diagDropSyncOff_u32[pedalTag]++;
        return;
    }
    memcpy(&dap_state_extended_st[pedalTag], data, sizeof(DapStateExtended_t));
    dap_state_extended_st[pedalTag].payloadHeader_st.pedalTag_u8 = pedalTag;
    g_updateExtendState_ab[pedalTag] = true;
    _diagAccepted_u32[pedalTag]++;
}

void WirelessCommunicationBridge::handleConfigEchoPacket(const uint8_t *data, uint8_t pedalTag)
{
    Serial.printf("[L][DIAG] ConfigEcho RX from pedal=%u, syncEnabled=%u\n",
                  pedalTag, (unsigned)_pedalWirelessSyncEnabled[pedalTag]);
    tinyusbJoystick_.printf("[DIAG] ConfigEcho RX from pedal=%u, syncEnabled=%u",
                            pedalTag, (unsigned)_pedalWirelessSyncEnabled[pedalTag]);

    if (!_pedalWirelessSyncEnabled[pedalTag]) {
        _diagDropSyncOff_u32[pedalTag]++;
        return;
    }
    memcpy(&dap_config_st_Temp, data, sizeof(DapConfig_t));
    dap_config_st_Temp.payloadHeader_st.pedalTag_u8 = pedalTag;
    dap_config_st_Temp.payloadPedalConfig_st.pedalType_u8 = pedalTag;
    g_espNowRequestConfig_ab[pedalTag] = true;
    if (pedalTag == 0) {
        memcpy(&dap_config_st_Clu, &dap_config_st_Temp, sizeof(DapConfig_t));
        memcpy(&dap_config_st[0], &dap_config_st_Temp, sizeof(DapConfig_t));
    } else if (pedalTag == 1) {
        memcpy(&dap_config_st_Brk, &dap_config_st_Temp, sizeof(DapConfig_t));
        memcpy(&dap_config_st[1], &dap_config_st_Temp, sizeof(DapConfig_t));
    } else if (pedalTag == 2) {
        memcpy(&dap_config_st_Gas, &dap_config_st_Temp, sizeof(DapConfig_t));
        memcpy(&dap_config_st[2], &dap_config_st_Temp, sizeof(DapConfig_t));
    }
    _diagAccepted_u32[pedalTag]++;
}

void WirelessCommunicationBridge::handleServoConfigPacket(const uint8_t *data, uint8_t pedalTag)
{
    DAP_servo_config_st_t received_servo_config;
    memcpy(&received_servo_config, data, sizeof(DAP_servo_config_st_t));

    Serial.printf("[L][DIAG] ServoConfig response RX from pedal=%u, syncEnabled=%u\n",
                  pedalTag, (unsigned)_pedalWirelessSyncEnabled[pedalTag]);
    tinyusbJoystick_.printf("[DIAG] ServoConfig response RX from pedal=%u, syncEnabled=%u",
                            pedalTag, (unsigned)_pedalWirelessSyncEnabled[pedalTag]);

    if (received_servo_config.payloadHeader_st.version_u8 != DAP_VERSION_CONFIG_U8 ||
        received_servo_config.payloadHeader_st.payloadType_u8 != DAP_PAYLOAD_TYPE_SERVO_CONFIG_U8) {
        _diagDropBad_u32[pedalTag]++;
        return;
    }
    uint16_t crc = checksumCalculator((uint8_t *)(&received_servo_config.payloadHeader_st),
                                      sizeof(received_servo_config.payloadHeader_st) + sizeof(received_servo_config.payloadServoConfig_st));
    if (crc != received_servo_config.payloadFooter_st.checkSum_u16) {
        _diagDropBad_u32[pedalTag]++;
        return;
    }
    if (!_pedalWirelessSyncEnabled[pedalTag]) {
        _diagDropSyncOff_u32[pedalTag]++;
        return;
    }
    received_servo_config.payloadHeader_st.pedalTag_u8 = pedalTag;
    memcpy(&dap_servo_config_response_st[pedalTag], &received_servo_config, sizeof(DAP_servo_config_st_t));
    send_servo_config_to_host[pedalTag] = true;
    _diagAccepted_u32[pedalTag]++;
}
