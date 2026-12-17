#pragma once

#include <cstdint>

class WifiChannelManager {
public:
    void handleScanRequest();
    void handleSetChannelRequest(uint8_t newChannel);
    void sendChannelStatus();

private:
    static int clampInt(int val, int lo, int hi)
    {
        return (val < lo) ? lo : ((val > hi) ? hi : val);
    }
};
