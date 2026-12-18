#include "JoystickController.h"
#include "BoardConfig.h"
#include <cmath>

TinyusbJoystick tinyusbJoystick_;

uint16_t NormalizeControllerOutputValue(float value, float minVal, float maxVal, float maxGameOutput_u8)
{
    float valRange = maxVal - minVal;
    if (std::fabs(valRange) < 0.01f) {
        return JOYSTICK_MIN_VALUE;
    }

    float fractional = (value - minVal) / valRange;
    return (uint16_t)(JOYSTICK_MIN_VALUE + (maxGameOutput_u8 / 100.0f) * (fractional * JOYSTICK_RANGE));
}

void SetupController()
{
    tinyusbJoystick_.begin(BRIDGE_USB_VID, BRIDGE_USB_PID);
}

bool IsControllerReady()
{
    return tinyusbJoystick_.IsReady();
}

void SetControllerOutputValueBrake(uint16_t value)
{
    tinyusbJoystick_.setRxAxis(value);
}

void SetControllerOutputValueAccelerator(uint16_t value)
{
    tinyusbJoystick_.setRyAxis(value);
}

void SetControllerOutputValueThrottle(uint16_t value)
{
    tinyusbJoystick_.setRzAxis(value);
}

void SetControllerOutputValueRudder(uint16_t value)
{
    tinyusbJoystick_.setRzAxis(value);
}

void SetControllerOutputValueRudder_brake(uint16_t value, uint16_t value2)
{
    tinyusbJoystick_.setRxAxis(value);
    tinyusbJoystick_.setRyAxis(value2);
}

void joystickSendState()
{
    tinyusbJoystick_.sendState();
}
