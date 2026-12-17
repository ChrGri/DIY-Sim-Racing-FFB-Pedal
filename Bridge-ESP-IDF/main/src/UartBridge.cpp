#include "UartBridge.h"

#include <cstdarg>
#include <cstdio>
#include <cstring>
#include "freertos/FreeRTOS.h"
#include "freertos/task.h"

void UartBridge::init(int baudRate)
{
    uart_config_t uart_cfg = {
        .baud_rate = baudRate,
        .data_bits = UART_DATA_8_BITS,
        .parity = UART_PARITY_DISABLE,
        .stop_bits = UART_STOP_BITS_1,
        .flow_ctrl = UART_HW_FLOWCTRL_DISABLE,
        .rx_flow_ctrl_thresh = 0,
        .source_clk = UART_SCLK_DEFAULT,
    };

    ESP_ERROR_CHECK(uart_driver_install(PORT, 4096, 4096, 0, nullptr, 0));
    ESP_ERROR_CHECK(uart_param_config(PORT, &uart_cfg));
    ESP_ERROR_CHECK(uart_set_pin(PORT, UART_PIN_NO_CHANGE, UART_PIN_NO_CHANGE,
                                 UART_PIN_NO_CHANGE, UART_PIN_NO_CHANGE));
}

size_t UartBridge::available()
{
    size_t buffered = 0;
    if (uart_get_buffered_data_len(PORT, &buffered) == ESP_OK) {
        return buffered;
    }
    return 0;
}

int UartBridge::read()
{
    uint8_t b = 0;
    if (uart_read_bytes(PORT, &b, 1, 0) == 1) {
        return b;
    }
    return -1;
}

size_t UartBridge::readBytes(uint8_t *buf, size_t maxLen)
{
    if (buf == nullptr || maxLen == 0) return 0;
    int len = uart_read_bytes(PORT, buf, maxLen, 0);
    return (len > 0) ? (size_t)len : 0;
}

size_t UartBridge::write(const uint8_t *buf, size_t len)
{
    if (buf == nullptr || len == 0) return 0;
    int written = uart_write_bytes(PORT, buf, len);
    return (written > 0) ? (size_t)written : 0;
}

size_t UartBridge::writeByte(uint8_t byte)
{
    return write(&byte, 1);
}

void UartBridge::print(const char *str)
{
    if (str == nullptr) return;
    write((const uint8_t *)str, strlen(str));
}

void UartBridge::println(const char *str)
{
    if (str != nullptr) {
        print(str);
    }
    write((const uint8_t *)"\n", 1);
}

void UartBridge::printf(const char *fmt, ...)
{
    char buf[256];
    va_list args;
    va_start(args, fmt);
    int len = vsnprintf(buf, sizeof(buf), fmt, args);
    va_end(args);
    if (len > 0) {
        size_t toWrite = ((size_t)len < sizeof(buf)) ? (size_t)len : (sizeof(buf) - 1);
        write((const uint8_t *)buf, toWrite);
    }
}

void UartBridge::flush()
{
    uart_wait_tx_done(PORT, pdMS_TO_TICKS(50));
}
