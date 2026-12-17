#pragma once

#include <cstdint>
#include "led_strip.h"

class LedStatus {
public:
    explicit LedStatus(int gpioNum);

    void begin();
    void setBrightness(uint8_t brightness);
    void setPixelColor(uint16_t index, uint8_t r, uint8_t g, uint8_t b);
    void show();

private:
    int _gpioNum;
    uint8_t _brightness = 255;
    uint8_t _r = 0;
    uint8_t _g = 0;
    uint8_t _b = 0;
    led_strip_handle_t _strip = nullptr;
};
