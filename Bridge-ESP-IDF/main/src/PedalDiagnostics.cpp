#include "PedalDiagnostics.h"
#include "JoystickController.h"

#include <cmath>
#include <cstdio>
#include <cstring>

int PedalDiagnostics::updateHeapStatsFromLog(const char *text)
{
    int pedalId = -1;
    unsigned int freeVal = 0, minVal = 0, blkVal = 0, sentVal = 0;
    if (sscanf(text, "Pedal:%d [HEAP] free=%u min=%u blk=%u Sent=%u",
               &pedalId, &freeVal, &minVal, &blkVal, &sentVal) == 5 &&
        pedalId >= 0 && pedalId < 3) {
        PedalHeapStats &s = _stats[pedalId];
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

void PedalDiagnostics::printHeapStatsForPedal(int pedalId)
{
    if (pedalId < 0 || pedalId >= 3) return;
    const PedalHeapStats &s = _stats[pedalId];
    if (s.count == 0) return;
    double varFree = (s.count > 1) ? (s.m2Free / (double)(s.count - 1)) : 0.0;
    double stdFree = (varFree > 0.0) ? std::sqrt(varFree) : 0.0;
    int32_t netDelta = (int32_t)s.lastFree - (int32_t)s.firstFree;
    tinyusbJoystick_.printf(
        "Pedal:%d [HEAP STATS] n=%lu avg=%.1f std=%.1f min=%lu max=%lu hwMin=%lu blk=%lu delta=%ld Sent=%lu",
        pedalId, (unsigned long)s.count, s.meanFree, stdFree,
        (unsigned long)s.minFree, (unsigned long)s.maxFree,
        (unsigned long)s.pedalMinEver, (unsigned long)s.lastBlk,
        (long)netDelta, (unsigned long)s.lastSent);
}

void PedalDiagnostics::printAllHeapStats()
{
    for (int i = 0; i < 3; i++) {
        printHeapStatsForPedal(i);
    }
}

bool PedalDiagnostics::shouldForwardBridgeLog(const PayloadHidMessage_t &msg, bool isDebugMode, int *outHeapPedalId)
{
    if (outHeapPedalId) *outHeapPedalId = -1;
    char buf[sizeof(msg.text_ac)];
    memcpy(buf, msg.text_ac, sizeof(msg.text_ac) - 1);
    buf[sizeof(msg.text_ac) - 1] = '\0';
    if (strstr(buf, "[HEAP]") != nullptr) {
        int pedalId = updateHeapStatsFromLog(buf);
        if (outHeapPedalId) *outHeapPedalId = pedalId;
        return isDebugMode;
    }
    return true;
}
