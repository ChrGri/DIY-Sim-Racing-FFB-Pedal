#pragma once

#include <cstdint>
#include <DiyActivePedal_types.h>

typedef struct EspPairingReg_t {
    uint8_t pairStatus_au8[4];
    uint8_t pairMac_aau8[4][6];
} EspPairingReg_t;

class NvsStorage {
public:
    static void init();

    static DapMacAddresses_t loadMacAddresses();
    static void storeMacAddresses(DapMacAddresses_t &macCfg);
    static void saveWifiChannel(uint8_t ch);

    static bool loadPairingReg(EspPairingReg_t &reg);
    static void storePairingReg(const EspPairingReg_t &reg);

private:
    static uint16_t calcChecksum(const uint8_t *data, uint16_t length);
};
