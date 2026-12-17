#pragma once

#include <cstdint>
#include <cstddef>
#include "driver/uart.h"

class UartBridge {
public:
    static void init(int baudRate);
    static size_t available();
    static int read();
    static size_t readBytes(uint8_t *buf, size_t maxLen);
    static size_t write(const uint8_t *buf, size_t len);
    static size_t writeByte(uint8_t byte);
    static void println(const char *str);
    static void print(const char *str);
    static void printf(const char *fmt, ...);
    static void flush();

private:
    static constexpr uart_port_t PORT = UART_NUM_0;
};
