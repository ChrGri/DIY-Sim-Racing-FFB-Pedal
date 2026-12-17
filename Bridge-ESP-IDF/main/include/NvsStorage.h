#pragma once

#include <cstdint>
#include <DiyActivePedal_types.h>

typedef struct EspPairingReg_t {
    uint8_t pairStatus_au8[4];
    uint8_t pairMac_aau8[4][6];
} EspPairingReg_t;

class NvsStorage {
public:
    void begin();

    DapMacAddresses_t loadMacAddresses();
    void storeMacAddresses(DapMacAddresses_t &macCfg);
    void saveWifiChannel(uint8_t ch);

    bool loadPairingReg(EspPairingReg_t &reg);
    void storePairingReg(const EspPairingReg_t &reg);

private:
    static uint16_t calcChecksum(const uint8_t *data, uint16_t length);
};

extern NvsStorage nvsStorage;
