#include "LedStatus.h"

LedStatus::LedStatus(int gpioNum) : _gpioNum(gpioNum) {}

void LedStatus::begin()
{
    led_strip_config_t strip_config = {};
    strip_config.strip_gpio_num = _gpioNum;
    strip_config.max_leds = 1;
    strip_config.led_model = LED_MODEL_WS2812;
    strip_config.color_component_format = LED_STRIP_COLOR_COMPONENT_FMT_GRB;
    strip_config.flags.invert_out = false;

    led_strip_rmt_config_t rmt_config = {};
    rmt_config.clk_src = RMT_CLK_SRC_DEFAULT;
    rmt_config.resolution_hz = 10 * 1000 * 1000; // 10 MHz
    rmt_config.mem_block_symbols = 64;
    rmt_config.flags.with_dma = false;

    ESP_ERROR_CHECK(led_strip_new_rmt_device(&strip_config, &rmt_config, &_strip));
    led_strip_clear(_strip);
}

void LedStatus::setBrightness(uint8_t brightness)
{
    _brightness = brightness;
}

void LedStatus::setPixelColor(uint16_t index, uint8_t r, uint8_t g, uint8_t b)
{
    if (index != 0) return;
    _r = r;
    _g = g;
    _b = b;
}

void LedStatus::show()
{
    if (_strip == nullptr) return;
    uint8_t sr = (uint8_t)((uint16_t)_r * _brightness / 255);
    uint8_t sg = (uint8_t)((uint16_t)_g * _brightness / 255);
    uint8_t sb = (uint8_t)((uint16_t)_b * _brightness / 255);
    led_strip_set_pixel(_strip, 0, sr, sg, sb);
    led_strip_refresh(_strip);
}
