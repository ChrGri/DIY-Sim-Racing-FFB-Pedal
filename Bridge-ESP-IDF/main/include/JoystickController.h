#pragma once

#include <cstdint>
#include "TinyusbJoystick.h"

extern TinyusbJoystick tinyusbJoystick_;

static constexpr uint16_t JOYSTICK_MIN_VALUE = 0;
static constexpr uint16_t JOYSTICK_MAX_VALUE = UINT16_MAX;
static constexpr int32_t JOYSTICK_RANGE = JOYSTICK_MAX_VALUE - JOYSTICK_MIN_VALUE;
static constexpr int32_t JOYSTICK_CENTER = JOYSTICK_MIN_VALUE + (int32_t)(0.5f * JOYSTICK_RANGE);

bool IsControllerReady();
void SetupController();
void SetControllerOutputValueBrake(uint16_t value);
void SetControllerOutputValueAccelerator(uint16_t value);
void SetControllerOutputValueThrottle(uint16_t value);
void SetControllerOutputValueRudder(uint16_t value);
void SetControllerOutputValueRudder_brake(uint16_t value, uint16_t value2);
void joystickSendState();
uint16_t NormalizeControllerOutputValue(float value, float minVal, float maxVal, float maxGameOutput_u8);
