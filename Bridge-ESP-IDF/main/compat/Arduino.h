#pragma once

// Minimal compatibility header so ../Common_Libs headers (e.g. DiyActivePedal_types,
// TaskScheduler, CubicInterpolatorFloat) compile cleanly under pure ESP-IDF
// without modifying Common_Libs for Arduino targets.

#include <cstdint>
#include <cstddef>
#include <cstring>
#include <cmath>
#include <algorithm>

#include "freertos/FreeRTOS.h"
#include "freertos/task.h"
#include "esp_timer.h"
#include "esp_attr.h"

#ifndef millis
static inline uint32_t millis(void)
{
    return (uint32_t)(esp_timer_get_time() / 1000ULL);
}
#endif

#ifndef micros
static inline uint32_t micros(void)
{
    return (uint32_t)(esp_timer_get_time());
}
#endif
