#pragma once

#include <cstdint>
#include "driver/uart.h"

class UartSerial {
public:
    explicit UartSerial(uart_port_t port = UART_NUM_0);

    void begin(int baudRate);
    void print(const char *str);
    void println(const char *str = "");
    void printf(const char *fmt, ...);

private:
    uart_port_t _port;
    bool _initialized = false;
};

extern UartSerial Serial;
