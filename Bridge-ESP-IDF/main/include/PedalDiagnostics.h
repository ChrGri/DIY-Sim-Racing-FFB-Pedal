#pragma once

#include <cstdint>
#include <DiyActivePedal_types.h>

class PedalDiagnostics {
public:
    int updateHeapStatsFromLog(const char *text);
    void printHeapStatsForPedal(int pedalId);
    void printAllHeapStats();
    bool shouldForwardBridgeLog(const PayloadHidMessage_t &msg, bool isDebugMode, int *outHeapPedalId = nullptr);

private:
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

    PedalHeapStats _stats[3] = {};
};
