#include "LedStatus.h"
#include "led_strip.h"

static led_strip_handle_t s_strip = nullptr;

void LedStatus::init(int gpioNum)
{
    led_strip_config_t strip_config = {};
    strip_config.strip_gpio_num = gpioNum;
    strip_config.max_leds = 1;
    strip_config.led_model = LED_MODEL_WS2812;
    strip_config.color_component_format = LED_STRIP_COLOR_COMPONENT_FMT_GRB;
    strip_config.flags.invert_out = false;

    led_strip_rmt_config_t rmt_config = {};
    rmt_config.clk_src = RMT_CLK_SRC_DEFAULT;
    rmt_config.resolution_hz = 10 * 1000 * 1000; // 10 MHz
    rmt_config.mem_block_symbols = 64;
    rmt_config.flags.with_dma = false;

    ESP_ERROR_CHECK(led_strip_new_rmt_device(&strip_config, &rmt_config, &s_strip));
    led_strip_clear(s_strip);
}

void LedStatus::setRgb(uint8_t r, uint8_t g, uint8_t b)
{
    if (s_strip == nullptr) return;
    led_strip_set_pixel(s_strip, 0, r, g, b);
    led_strip_refresh(s_strip);
}
