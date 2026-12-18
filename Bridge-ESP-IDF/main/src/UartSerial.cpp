#include "UartSerial.h"

#include <cstdarg>
#include <cstdio>
#include <cstring>

UartSerial Serial(UART_NUM_0);

UartSerial::UartSerial(uart_port_t port) : _port(port) {}

void UartSerial::begin(int baudRate)
{
    if (_initialized) return;

    uart_config_t uart_cfg = {
        .baud_rate = baudRate,
        .data_bits = UART_DATA_8_BITS,
        .parity = UART_PARITY_DISABLE,
        .stop_bits = UART_STOP_BITS_1,
        .flow_ctrl = UART_HW_FLOWCTRL_DISABLE,
        .rx_flow_ctrl_thresh = 0,
        .source_clk = UART_SCLK_DEFAULT,
    };

    // TX-only debug logging at 3M baud (minimal RX buffer required by driver)
    ESP_ERROR_CHECK(uart_driver_install(_port, 256, 2048, 0, nullptr, 0));
    ESP_ERROR_CHECK(uart_param_config(_port, &uart_cfg));
    ESP_ERROR_CHECK(uart_set_pin(_port, UART_PIN_NO_CHANGE, UART_PIN_NO_CHANGE,
                                 UART_PIN_NO_CHANGE, UART_PIN_NO_CHANGE));
    _initialized = true;
}

void UartSerial::print(const char *str)
{
    if (!_initialized || str == nullptr) return;
    uart_write_bytes(_port, str, strlen(str));
}

void UartSerial::println(const char *str)
{
    if (!_initialized) return;
    if (str != nullptr && str[0] != '\0') {
        uart_write_bytes(_port, str, strlen(str));
    }
    uart_write_bytes(_port, "\n", 1);
}

void UartSerial::printf(const char *fmt, ...)
{
    if (!_initialized || fmt == nullptr) return;
    char buf[256];
    va_list args;
    va_start(args, fmt);
    int len = vsnprintf(buf, sizeof(buf), fmt, args);
    va_end(args);
    if (len > 0) {
        size_t toWrite = ((size_t)len < sizeof(buf)) ? (size_t)len : (sizeof(buf) - 1);
        uart_write_bytes(_port, buf, toWrite);
    }
}
