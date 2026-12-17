#pragma once

#include <cstdint>

class LedStatus {
public:
    static void init(int gpioNum);
    static void setRgb(uint8_t r, uint8_t g, uint8_t b);
};
