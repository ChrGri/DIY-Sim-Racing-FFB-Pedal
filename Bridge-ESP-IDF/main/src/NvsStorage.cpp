#include "NvsStorage.h"

#include <cstring>
#include "nvs_flash.h"
#include "nvs.h"
#include "esp_mac.h"

static const char *NVS_NAMESPACE = "bridge_cfg";
static const char *KEY_MAC_CFG = "mac_cfg";
static const char *KEY_PAIR_REG = "pair_reg";

NvsStorage nvsStorage;

void NvsStorage::begin()
{
    esp_err_t err = nvs_flash_init();
    if (err == ESP_ERR_NVS_NO_FREE_PAGES || err == ESP_ERR_NVS_NEW_VERSION_FOUND) {
        ESP_ERROR_CHECK(nvs_flash_erase());
        err = nvs_flash_init();
    }
    ESP_ERROR_CHECK(err);
}

uint16_t NvsStorage::calcChecksum(const uint8_t *data, uint16_t length)
{
    uint16_t curr_crc = 0x0000;
    uint8_t sum1 = (uint8_t)curr_crc;
    uint8_t sum2 = (uint8_t)(curr_crc >> 8);
    for (uint16_t i = 0; i < length; i++) {
        sum1 = (sum1 + data[i]) % 255;
        sum2 = (sum2 + sum1) % 255;
    }
    return (uint16_t)((sum2 << 8) | sum1);
}

DapMacAddresses_t NvsStorage::loadMacAddresses()
{
    DapMacAddresses_t macCfg = {};
    nvs_handle_t handle;
    bool loaded = false;

    if (nvs_open(NVS_NAMESPACE, NVS_READONLY, &handle) == ESP_OK) {
        size_t required = sizeof(DapMacAddresses_t);
        if (nvs_get_blob(handle, KEY_MAC_CFG, &macCfg, &required) == ESP_OK &&
            required == sizeof(DapMacAddresses_t)) {
            if (macCfg.payloadHeader_st.payloadType_u8 == DAP_PAYLOAD_TYPE_MAC_ADDRESSES_U8 &&
                macCfg.payloadHeader_st.version_u8 == DAP_VERSION_MAC_ADDRESSES_U8) {
                uint16_t crc = calcChecksum((const uint8_t *)&macCfg.payloadHeader_st,
                                            sizeof(macCfg.payloadHeader_st) + sizeof(macCfg.payloadMacAddresses_st));
                if (crc == macCfg.payloadFooter_st.checkSum_u16) {
                    loaded = true;
                }
            }
        }
        nvs_close(handle);
    }

    if (!loaded) {
        memset(&macCfg, 0, sizeof(macCfg));
        macCfg.payloadHeader_st.startOfFrame0_u8 = SOF_BYTE_0_U8;
        macCfg.payloadHeader_st.startOfFrame1_u8 = SOF_BYTE_1_U8;
        macCfg.payloadHeader_st.payloadType_u8 = DAP_PAYLOAD_TYPE_MAC_ADDRESSES_U8;
        macCfg.payloadHeader_st.version_u8 = DAP_VERSION_MAC_ADDRESSES_U8;
        macCfg.payloadFooter_st.enfOfFrame0_u8 = EOF_BYTE_0_U8;
        macCfg.payloadFooter_st.enfOfFrame1_u8 = EOF_BYTE_1_U8;
        macCfg.payloadMacAddresses_st.wifiChannel_u8 = 11;
    }

    esp_read_mac(macCfg.payloadMacAddresses_st.ownMacAddress_au8, ESP_MAC_WIFI_STA);
    macCfg.payloadMacAddresses_st.ownNodeType_u8 = 3; // Bridge
    return macCfg;
}

void NvsStorage::storeMacAddresses(DapMacAddresses_t &macCfg)
{
    macCfg.payloadHeader_st.startOfFrame0_u8 = SOF_BYTE_0_U8;
    macCfg.payloadHeader_st.startOfFrame1_u8 = SOF_BYTE_1_U8;
    macCfg.payloadHeader_st.payloadType_u8 = DAP_PAYLOAD_TYPE_MAC_ADDRESSES_U8;
    macCfg.payloadHeader_st.version_u8 = DAP_VERSION_MAC_ADDRESSES_U8;
    macCfg.payloadFooter_st.enfOfFrame0_u8 = EOF_BYTE_0_U8;
    macCfg.payloadFooter_st.enfOfFrame1_u8 = EOF_BYTE_1_U8;
    macCfg.payloadFooter_st.checkSum_u16 = calcChecksum((const uint8_t *)&macCfg.payloadHeader_st,
                                                        sizeof(macCfg.payloadHeader_st) + sizeof(macCfg.payloadMacAddresses_st));

    nvs_handle_t handle;
    if (nvs_open(NVS_NAMESPACE, NVS_READWRITE, &handle) == ESP_OK) {
        nvs_set_blob(handle, KEY_MAC_CFG, &macCfg, sizeof(DapMacAddresses_t));
        nvs_commit(handle);
        nvs_close(handle);
    }
}

void NvsStorage::saveWifiChannel(uint8_t ch)
{
    if (ch < 1 || ch > 13) return;
    DapMacAddresses_t macCfg = loadMacAddresses();
    if (macCfg.payloadMacAddresses_st.wifiChannel_u8 == ch) return;
    macCfg.payloadMacAddresses_st.wifiChannel_u8 = ch;
    storeMacAddresses(macCfg);
}

bool NvsStorage::loadPairingReg(EspPairingReg_t &reg)
{
    memset(&reg, 0, sizeof(reg));
    nvs_handle_t handle;
    bool ok = false;
    if (nvs_open(NVS_NAMESPACE, NVS_READONLY, &handle) == ESP_OK) {
        size_t required = sizeof(EspPairingReg_t);
        if (nvs_get_blob(handle, KEY_PAIR_REG, &reg, &required) == ESP_OK &&
            required == sizeof(EspPairingReg_t)) {
            ok = true;
        }
        nvs_close(handle);
    }
    return ok;
}

void NvsStorage::storePairingReg(const EspPairingReg_t &reg)
{
    nvs_handle_t handle;
    if (nvs_open(NVS_NAMESPACE, NVS_READWRITE, &handle) == ESP_OK) {
        nvs_set_blob(handle, KEY_PAIR_REG, &reg, sizeof(EspPairingReg_t));
        nvs_commit(handle);
        nvs_close(handle);
    }
}
