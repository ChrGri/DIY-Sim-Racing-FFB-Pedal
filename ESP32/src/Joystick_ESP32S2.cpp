/*
  Joystick_ESP32S2.cpp
  Copyright (c) 2015-2017, Matthew Heironimus
  ...
  Edited by Schnoog to make it running on ESP32-S2/s3 devices
*/

#include "Joystick_ESP32S2.h"
#include <stdarg.h>

// TinyUSB device API (part of the arduino-esp32 TinyUSB build). Declared here
// so we don't depend on the include path of tusb.h.
extern Stream *ActiveSerial;

extern "C" {
bool tud_mounted(void);
bool tud_suspended(void);
bool tud_disconnect(void);
bool tud_connect(void);
}

// Forced re-enumeration when the host lost the device.
// The pedals are self-powered (servo PSU) and have no VBUS sensing, so the
// USB stack never notices when the host resets the port or drops the device
// (e.g. after a bus glitch or EMI). Windows then shows "Unknown USB device
// (device descriptor request failed)" and the joystick is gone until the cable
// is replugged, while the pedal itself keeps running.
static const uint32_t USB_REPORT_FAIL_RECOVER_MS = 3000;   // reports fail continuously
static const uint32_t USB_UNMOUNTED_RECOVER_MS = 5000;     // was mounted, now unmounted
static const uint32_t USB_RECOVERY_COOLDOWN_MS = 10000;    // min. time between attempts
static const uint32_t USB_RECOVERY_DETACH_MS = 250;        // pull-up off before reattach

static void (*s_usbLogHook)(const char *msg) = nullptr;

void Joystick_::setUsbLogHook(void (*hook)(const char *msg)) { s_usbLogHook = hook; }

// One line to the serial monitor and, if set, to the hook (bridge log).
static void usbLog(const char *fmt, ...) {
    char buf[160];
    va_list args;
    va_start(args, fmt);
    vsnprintf(buf, sizeof(buf), fmt, args);
    va_end(args);
    if (ActiveSerial != nullptr) ActiveSerial->printf("%s\n", buf);
    if (s_usbLogHook != nullptr) s_usbLogHook(buf);
}

#define JOYSTICK_REPORT_ID_INDEX 7

#define JOYSTICK_AXIS_MINIMUM 0
#define JOYSTICK_AXIS_MAXIMUM 65535

#define JOYSTICK_SIMULATOR_MINIMUM 0
#define JOYSTICK_SIMULATOR_MAXIMUM 65535

#define JOYSTICK_INCLUDE_X_AXIS  0b00000001
#define JOYSTICK_INCLUDE_Y_AXIS  0b00000010
#define JOYSTICK_INCLUDE_Z_AXIS  0b00000100
#define JOYSTICK_INCLUDE_RX_AXIS 0b00001000
#define JOYSTICK_INCLUDE_RY_AXIS 0b00010000
#define JOYSTICK_INCLUDE_RZ_AXIS 0b00100000

#define JOYSTICK_INCLUDE_RUDDER      0b00000001
#define JOYSTICK_INCLUDE_THROTTLE    0b00000010
#define JOYSTICK_INCLUDE_ACCELERATOR 0b00000100
#define JOYSTICK_INCLUDE_BRAKE       0b00001000
#define JOYSTICK_INCLUDE_STEERING    0b00010000

Joystick_::Joystick_(
    uint8_t hidReportId,
    uint8_t joystickType,
    uint8_t buttonCount,
    uint8_t hatSwitchCount,
    bool includeXAxis,
    bool includeYAxis,
    bool includeZAxis,
    bool includeRxAxis,
    bool includeRyAxis,
    bool includeRzAxis,
    bool includeRudder,
    bool includeThrottle,
    bool includeAccelerator,
    bool includeBrake,
    bool includeSteering)
{
    // Set the USB HID Report ID
    _hidReportId = hidReportId;

    // Save Joystick Settings
    _buttonCount = buttonCount;
    _hatSwitchCount = hatSwitchCount;

    _includeAxisFlags = 0;
    _includeAxisFlags |= (includeXAxis ? JOYSTICK_INCLUDE_X_AXIS : 0);
    _includeAxisFlags |= (includeYAxis ? JOYSTICK_INCLUDE_Y_AXIS : 0);
    _includeAxisFlags |= (includeZAxis ? JOYSTICK_INCLUDE_Z_AXIS : 0);
    _includeAxisFlags |= (includeRxAxis ? JOYSTICK_INCLUDE_RX_AXIS : 0);
    _includeAxisFlags |= (includeRyAxis ? JOYSTICK_INCLUDE_RY_AXIS : 0);
    _includeAxisFlags |= (includeRzAxis ? JOYSTICK_INCLUDE_RZ_AXIS : 0);

    _includeSimulatorFlags = 0;
    _includeSimulatorFlags |= (includeRudder ? JOYSTICK_INCLUDE_RUDDER : 0);
    _includeSimulatorFlags |= (includeThrottle ? JOYSTICK_INCLUDE_THROTTLE : 0);
    _includeSimulatorFlags |= (includeAccelerator ? JOYSTICK_INCLUDE_ACCELERATOR : 0);
    _includeSimulatorFlags |= (includeBrake ? JOYSTICK_INCLUDE_BRAKE : 0);
    _includeSimulatorFlags |= (includeSteering ? JOYSTICK_INCLUDE_STEERING : 0);

    // Build Joystick HID Report Description
    // Button Calculations
    uint8_t buttonsInLastByte = _buttonCount % 8;
    uint8_t buttonPaddingBits = 0;
    if (buttonsInLastByte > 0) buttonPaddingBits = 8 - buttonsInLastByte;

    // Axis Calculations
    uint8_t axisCount = (includeXAxis == true) +
                        (includeYAxis == true) +
                        (includeZAxis == true) +
                        (includeRxAxis == true) +
                        (includeRyAxis == true) +
                        (includeRzAxis == true);

    uint8_t simulationCount = (includeRudder == true) +
                              (includeThrottle == true) +
                              (includeAccelerator == true) +
                              (includeBrake == true) +
                              (includeSteering == true);
                              
    uint8_t tempHidReportDescriptor[150];
    hidReportDescriptorSize = 0;

    // USAGE_PAGE (Generic Desktop)
    tempHidReportDescriptor[hidReportDescriptorSize++] = 0x05;
    tempHidReportDescriptor[hidReportDescriptorSize++] = 0x01;
    
    // USAGE (Joystick - 0x04; Gamepad - 0x05; Multi-axis Controller - 0x08)
    tempHidReportDescriptor[hidReportDescriptorSize++] = 0x09;
    tempHidReportDescriptor[hidReportDescriptorSize++] = joystickType;
    
    // COLLECTION (Application)
    tempHidReportDescriptor[hidReportDescriptorSize++] = 0xa1;
    tempHidReportDescriptor[hidReportDescriptorSize++] = 0x01;
    
    // REPORT_ID (Default: 3)
    tempHidReportDescriptor[hidReportDescriptorSize++] = 0x85;
    tempHidReportDescriptor[hidReportDescriptorSize++] = _hidReportId;

    if (_buttonCount > 0) {
        // USAGE_PAGE (Button)
        tempHidReportDescriptor[hidReportDescriptorSize++] = 0x05;
        tempHidReportDescriptor[hidReportDescriptorSize++] = 0x09;
        
        // USAGE_MINIMUM (Button 1)
        tempHidReportDescriptor[hidReportDescriptorSize++] = 0x19;
        tempHidReportDescriptor[hidReportDescriptorSize++] = 0x01;
        
        // USAGE_MAXIMUM (Button 32)
        tempHidReportDescriptor[hidReportDescriptorSize++] = 0x29;
        tempHidReportDescriptor[hidReportDescriptorSize++] = _buttonCount;
        
        // LOGICAL_MINIMUM (0)
        tempHidReportDescriptor[hidReportDescriptorSize++] = 0x15;
        tempHidReportDescriptor[hidReportDescriptorSize++] = 0x00;
        
        // LOGICAL_MAXIMUM (1)
        tempHidReportDescriptor[hidReportDescriptorSize++] = 0x25;
        tempHidReportDescriptor[hidReportDescriptorSize++] = 0x01;
        
        // REPORT_SIZE (1)
        tempHidReportDescriptor[hidReportDescriptorSize++] = 0x75;
        tempHidReportDescriptor[hidReportDescriptorSize++] = 0x01;
        
        // REPORT_COUNT (# of buttons)
        tempHidReportDescriptor[hidReportDescriptorSize++] = 0x95;
        tempHidReportDescriptor[hidReportDescriptorSize++] = _buttonCount;
        
        // UNIT_EXPONENT (0)
        tempHidReportDescriptor[hidReportDescriptorSize++] = 0x55;
        tempHidReportDescriptor[hidReportDescriptorSize++] = 0x00;
        
        // UNIT (None)
        tempHidReportDescriptor[hidReportDescriptorSize++] = 0x65;
        tempHidReportDescriptor[hidReportDescriptorSize++] = 0x00;
        
        // INPUT (Data,Var,Abs)
        tempHidReportDescriptor[hidReportDescriptorSize++] = 0x81;
        tempHidReportDescriptor[hidReportDescriptorSize++] = 0x02;

        if (buttonPaddingBits > 0) {
            // REPORT_SIZE (1)
            tempHidReportDescriptor[hidReportDescriptorSize++] = 0x75;
            tempHidReportDescriptor[hidReportDescriptorSize++] = 0x01;
            
            // REPORT_COUNT (# of padding bits)
            tempHidReportDescriptor[hidReportDescriptorSize++] = 0x95;
            tempHidReportDescriptor[hidReportDescriptorSize++] = buttonPaddingBits;
            
            // INPUT (Const,Var,Abs)
            tempHidReportDescriptor[hidReportDescriptorSize++] = 0x81;
            tempHidReportDescriptor[hidReportDescriptorSize++] = 0x03;
        } 
    } 

    if ((axisCount > 0) || (_hatSwitchCount > 0)) {
        // USAGE_PAGE (Generic Desktop)
        tempHidReportDescriptor[hidReportDescriptorSize++] = 0x05;
        tempHidReportDescriptor[hidReportDescriptorSize++] = 0x01;
        
        if (_hatSwitchCount > 0) {
            // USAGE (Hat Switch)
            tempHidReportDescriptor[hidReportDescriptorSize++] = 0x09;
            tempHidReportDescriptor[hidReportDescriptorSize++] = 0x39;
            
            // LOGICAL_MINIMUM (0)
            tempHidReportDescriptor[hidReportDescriptorSize++] = 0x15;
            tempHidReportDescriptor[hidReportDescriptorSize++] = 0x00;
            
            // LOGICAL_MAXIMUM (7)
            tempHidReportDescriptor[hidReportDescriptorSize++] = 0x25;
            tempHidReportDescriptor[hidReportDescriptorSize++] = 0x07;
            
            // PHYSICAL_MINIMUM (0)
            tempHidReportDescriptor[hidReportDescriptorSize++] = 0x35;
            tempHidReportDescriptor[hidReportDescriptorSize++] = 0x00;
            
            // PHYSICAL_MAXIMUM (315)
            tempHidReportDescriptor[hidReportDescriptorSize++] = 0x46;
            tempHidReportDescriptor[hidReportDescriptorSize++] = 0x3B;
            tempHidReportDescriptor[hidReportDescriptorSize++] = 0x01;
            
            // UNIT (Eng Rot:Angular Pos)
            tempHidReportDescriptor[hidReportDescriptorSize++] = 0x65;
            tempHidReportDescriptor[hidReportDescriptorSize++] = 0x14;
            
            // REPORT_SIZE (4)
            tempHidReportDescriptor[hidReportDescriptorSize++] = 0x75;
            tempHidReportDescriptor[hidReportDescriptorSize++] = 0x04;
            
            // REPORT_COUNT (1)
            tempHidReportDescriptor[hidReportDescriptorSize++] = 0x95;
            tempHidReportDescriptor[hidReportDescriptorSize++] = 0x01;
            
            // INPUT (Data,Var,Abs)
            tempHidReportDescriptor[hidReportDescriptorSize++] = 0x81;
            tempHidReportDescriptor[hidReportDescriptorSize++] = 0x02;

            if (_hatSwitchCount > 1) {
                // USAGE (Hat Switch)
                tempHidReportDescriptor[hidReportDescriptorSize++] = 0x09;
                tempHidReportDescriptor[hidReportDescriptorSize++] = 0x39;
                
                // LOGICAL_MINIMUM (0)
                tempHidReportDescriptor[hidReportDescriptorSize++] = 0x15;
                tempHidReportDescriptor[hidReportDescriptorSize++] = 0x00;
                
                // LOGICAL_MAXIMUM (7)
                tempHidReportDescriptor[hidReportDescriptorSize++] = 0x25;
                tempHidReportDescriptor[hidReportDescriptorSize++] = 0x07;
                
                // PHYSICAL_MINIMUM (0)
                tempHidReportDescriptor[hidReportDescriptorSize++] = 0x35;
                tempHidReportDescriptor[hidReportDescriptorSize++] = 0x00;
                
                // PHYSICAL_MAXIMUM (315)
                tempHidReportDescriptor[hidReportDescriptorSize++] = 0x46;
                tempHidReportDescriptor[hidReportDescriptorSize++] = 0x3B;
                tempHidReportDescriptor[hidReportDescriptorSize++] = 0x01;
                
                // UNIT (Eng Rot:Angular Pos)
                tempHidReportDescriptor[hidReportDescriptorSize++] = 0x65;
                tempHidReportDescriptor[hidReportDescriptorSize++] = 0x14;
                
                // REPORT_SIZE (4)
                tempHidReportDescriptor[hidReportDescriptorSize++] = 0x75;
                tempHidReportDescriptor[hidReportDescriptorSize++] = 0x04;
                
                // REPORT_COUNT (1)
                tempHidReportDescriptor[hidReportDescriptorSize++] = 0x95;
                tempHidReportDescriptor[hidReportDescriptorSize++] = 0x01;
                
                // INPUT (Data,Var,Abs)
                tempHidReportDescriptor[hidReportDescriptorSize++] = 0x81;
                tempHidReportDescriptor[hidReportDescriptorSize++] = 0x02;
            } else {
                // Use Padding Bits
                // REPORT_SIZE (1)
                tempHidReportDescriptor[hidReportDescriptorSize++] = 0x75;
                tempHidReportDescriptor[hidReportDescriptorSize++] = 0x01;
                
                // REPORT_COUNT (4)
                tempHidReportDescriptor[hidReportDescriptorSize++] = 0x95;
                tempHidReportDescriptor[hidReportDescriptorSize++] = 0x04;
                
                // INPUT (Const,Var,Abs)
                tempHidReportDescriptor[hidReportDescriptorSize++] = 0x81;
                tempHidReportDescriptor[hidReportDescriptorSize++] = 0x03;
            } 
        } 

        if (axisCount > 0) {
            // USAGE (Pointer)
            tempHidReportDescriptor[hidReportDescriptorSize++] = 0x09;
            tempHidReportDescriptor[hidReportDescriptorSize++] = 0x01;
            
            // LOGICAL_MINIMUM (0)
            tempHidReportDescriptor[hidReportDescriptorSize++] = 0x15;
            tempHidReportDescriptor[hidReportDescriptorSize++] = 0x00;
            
            // LOGICAL_MAXIMUM (65535)
            tempHidReportDescriptor[hidReportDescriptorSize++] = 0x27;
            tempHidReportDescriptor[hidReportDescriptorSize++] = 0XFF;
            tempHidReportDescriptor[hidReportDescriptorSize++] = 0XFF;
            tempHidReportDescriptor[hidReportDescriptorSize++] = 0x00;
            tempHidReportDescriptor[hidReportDescriptorSize++] = 0x00;
            
            // REPORT_SIZE (16)
            tempHidReportDescriptor[hidReportDescriptorSize++] = 0x75;
            tempHidReportDescriptor[hidReportDescriptorSize++] = 0x10;
            
            // REPORT_COUNT (axisCount)
            tempHidReportDescriptor[hidReportDescriptorSize++] = 0x95;
            tempHidReportDescriptor[hidReportDescriptorSize++] = axisCount;
            
            // COLLECTION (Physical)
            tempHidReportDescriptor[hidReportDescriptorSize++] = 0xA1;
            tempHidReportDescriptor[hidReportDescriptorSize++] = 0x00;

            if (includeXAxis == true) {
                // USAGE (X)
                tempHidReportDescriptor[hidReportDescriptorSize++] = 0x09;
                tempHidReportDescriptor[hidReportDescriptorSize++] = 0x30;
            }
            if (includeYAxis == true) {
                // USAGE (Y)
                tempHidReportDescriptor[hidReportDescriptorSize++] = 0x09;
                tempHidReportDescriptor[hidReportDescriptorSize++] = 0x31;
            }
            if (includeZAxis == true) {
                // USAGE (Z)
                tempHidReportDescriptor[hidReportDescriptorSize++] = 0x09;
                tempHidReportDescriptor[hidReportDescriptorSize++] = 0x32;
            }
            if (includeRxAxis == true) {
                // USAGE (Rx)
                tempHidReportDescriptor[hidReportDescriptorSize++] = 0x09;
                tempHidReportDescriptor[hidReportDescriptorSize++] = 0x33;
            }
            if (includeRyAxis == true) {
                // USAGE (Ry)
                tempHidReportDescriptor[hidReportDescriptorSize++] = 0x09;
                tempHidReportDescriptor[hidReportDescriptorSize++] = 0x34;
            }
            if (includeRzAxis == true) {
                // USAGE (Rz)
                tempHidReportDescriptor[hidReportDescriptorSize++] = 0x09;
                tempHidReportDescriptor[hidReportDescriptorSize++] = 0x35;
            }

            // INPUT (Data,Var,Abs)
            tempHidReportDescriptor[hidReportDescriptorSize++] = 0x81;
            tempHidReportDescriptor[hidReportDescriptorSize++] = 0x02;
            
            // END_COLLECTION (Physical)
            tempHidReportDescriptor[hidReportDescriptorSize++] = 0xc0;
        } 
    } 

    if (simulationCount > 0) {
        // USAGE_PAGE (Simulation Controls)
        tempHidReportDescriptor[hidReportDescriptorSize++] = 0x05;
        tempHidReportDescriptor[hidReportDescriptorSize++] = 0x02;
        
        // LOGICAL_MINIMUM (0)
        tempHidReportDescriptor[hidReportDescriptorSize++] = 0x15;
        tempHidReportDescriptor[hidReportDescriptorSize++] = 0x00;
        
        // LOGICAL_MAXIMUM (65535)
        tempHidReportDescriptor[hidReportDescriptorSize++] = 0x27;
        tempHidReportDescriptor[hidReportDescriptorSize++] = 0XFF;
        tempHidReportDescriptor[hidReportDescriptorSize++] = 0XFF;
        tempHidReportDescriptor[hidReportDescriptorSize++] = 0x00;
        tempHidReportDescriptor[hidReportDescriptorSize++] = 0x00;
        
        // REPORT_SIZE (16)
        tempHidReportDescriptor[hidReportDescriptorSize++] = 0x75;
        tempHidReportDescriptor[hidReportDescriptorSize++] = 0x10;
        
        // REPORT_COUNT (simulationCount)
        tempHidReportDescriptor[hidReportDescriptorSize++] = 0x95;
        tempHidReportDescriptor[hidReportDescriptorSize++] = simulationCount;
        
        // COLLECTION (Physical)
        tempHidReportDescriptor[hidReportDescriptorSize++] = 0xA1;
        tempHidReportDescriptor[hidReportDescriptorSize++] = 0x00;

        if (includeRudder == true) {
            // USAGE (Rudder_t)
            tempHidReportDescriptor[hidReportDescriptorSize++] = 0x09;
            tempHidReportDescriptor[hidReportDescriptorSize++] = 0xBA;
        }
        if (includeThrottle == true) {
            // USAGE (Throttle)
            tempHidReportDescriptor[hidReportDescriptorSize++] = 0x09;
            tempHidReportDescriptor[hidReportDescriptorSize++] = 0xBB;
        }
        if (includeAccelerator == true) {
            // USAGE (Accelerator)
            tempHidReportDescriptor[hidReportDescriptorSize++] = 0x09;
            tempHidReportDescriptor[hidReportDescriptorSize++] = 0xC4;
        }
        if (includeBrake == true) {
            // USAGE (Brake)
            tempHidReportDescriptor[hidReportDescriptorSize++] = 0x09;
            tempHidReportDescriptor[hidReportDescriptorSize++] = 0xC5;
        }
        if (includeSteering == true) {
            // USAGE (Steering)
            tempHidReportDescriptor[hidReportDescriptorSize++] = 0x09;
            tempHidReportDescriptor[hidReportDescriptorSize++] = 0xC8;
        }

        // INPUT (Data,Var,Abs)
        tempHidReportDescriptor[hidReportDescriptorSize++] = 0x81;
        tempHidReportDescriptor[hidReportDescriptorSize++] = 0x02;
        
        // END_COLLECTION (Physical)
        tempHidReportDescriptor[hidReportDescriptorSize++] = 0xc0;
    } 

    // END_COLLECTION
    tempHidReportDescriptor[hidReportDescriptorSize++] = 0xc0;

    // Create a copy of the HID Report Descriptor template that is just the right size
    customHidReportDescriptor = new uint8_t[hidReportDescriptorSize];
    memcpy(customHidReportDescriptor, tempHidReportDescriptor, hidReportDescriptorSize);

    // Setup Joystick State
    if (buttonCount > 0) {
        _buttonValuesArraySize = _buttonCount / 8;
        if ((_buttonCount % 8) > 0) {
            _buttonValuesArraySize++;
        }
        _buttonValues = new uint8_t[_buttonValuesArraySize];
    }

    // Calculate HID Report Size
    _hidReportSize = _buttonValuesArraySize;
    _hidReportSize += (_hatSwitchCount > 0);
    _hidReportSize += (axisCount * 2);
    _hidReportSize += (simulationCount * 2);

    // Initialize Joystick State
    _xAxis = 0;
    _yAxis = 0;
    _zAxis = 0;
    _xAxisRotation = 0;
    _yAxisRotation = 0;
    _zAxisRotation = 0;
    _throttle = 0;
    g_rudder_st = 0;
    _accelerator = 0;
    _brake = 0;
    _steering = 0;

    for (int index = 0; index < JOYSTICK_HATSWITCH_COUNT_MAXIMUM; index++) {
        _hatSwitchValues[index] = JOYSTICK_HATSWITCH_RELEASE;
    }
    
    for (int index = 0; index < _buttonValuesArraySize; index++) {
        _buttonValues[index] = 0;
    }
}

uint16_t Joystick_::_onGetDescriptor(uint8_t* buffer) {
    memcpy(buffer, customHidReportDescriptor, hidReportDescriptorSize);
    return hidReportDescriptorSize;
}

// Leere Implementierung für Output-Reports (wird von USBHIDDevice vorausgesetzt)
void Joystick_::_onOutput(uint8_t report_id, const uint8_t* buffer, uint16_t len) {
}

// Host GET_REPORT Callback (Endpoint 0 Control Transfer)
// Windows queries the initial state of the device during USB enumeration via GET_REPORT.
// Responding here guarantees Windows DirectInput receives 0% immediately on boot without STALL.
uint16_t Joystick_::_onGetFeature(uint8_t report_id, uint8_t* buffer, uint16_t len) {
    if (report_id == _hidReportId || report_id == 0) {
        return fillReport(buffer, len);
    }
    return 0;
}

void Joystick_::begin(bool initAutoSendState, uint32_t intervalMs_u32) {
    // Melde dieses Gerät an der hid-Instanz an
    hid.addDevice(this, hidReportDescriptorSize);
    
    // Start des HID und USB Stacks
    hid.begin();
    USB.begin();
    
    _autoSendState = initAutoSendState;
    _usbDeviceStatus = true;
    _intervalMs_u32 = intervalMs_u32;
}

void Joystick_::end() {
}

void Joystick_::setButtons32(uint32_t states) {
    memcpy(_buttonValues, &states, sizeof(states));
    if (_autoSendState) sendState();
}
     
void Joystick_::setButton(uint8_t button, uint8_t value) {
    if (value == 0) releaseButton(button);
    else pressButton(button);
}

void Joystick_::pressButton(uint8_t button) {
    if (button >= _buttonCount) return;
    int index = button / 8;
    int bit = button % 8;
    bitSet(_buttonValues[index], bit);
    if (_autoSendState) sendState();
}

void Joystick_::releaseButton(uint8_t button) {
    if (button >= _buttonCount) return;
    int index = button / 8;
    int bit = button % 8;
    bitClear(_buttonValues[index], bit);
    if (_autoSendState) sendState();
}

void Joystick_::setXAxis(int32_t value) {
    _xAxis = value;
    if (_autoSendState) sendState();
}

void Joystick_::setYAxis(int32_t value) {
    _yAxis = value;
    if (_autoSendState) sendState();
}

void Joystick_::setZAxis(int32_t value) {
    _zAxis = value;
    if (_autoSendState) sendState();
}

void Joystick_::setRxAxis(int32_t value) {
    _xAxisRotation = value;
    if (_autoSendState) sendState();
}

void Joystick_::setRyAxis(int32_t value) {
    _yAxisRotation = value;
    if (_autoSendState) sendState();
}

void Joystick_::setRzAxis(int32_t value) {
    _zAxisRotation = value;
    if (_autoSendState) sendState();
}

void Joystick_::setRudder(int32_t value) {
    g_rudder_st = value;
    if (_autoSendState) sendState();
}

void Joystick_::setThrottle(int32_t value) {
    _throttle = value;
    if (_autoSendState) sendState();
}

void Joystick_::setAccelerator(int32_t value) {
    _accelerator = value;
    if (_autoSendState) sendState();
}

void Joystick_::setBrake(int32_t value) {
    _brake = value;
    if (_autoSendState) sendState();
}

void Joystick_::setSteering(int32_t value) {
    _steering = value;
    if (_autoSendState) sendState();
}

void Joystick_::setHatSwitch(int8_t hatSwitchIndex, int16_t value) {
    if (hatSwitchIndex >= _hatSwitchCount) return;
    _hatSwitchValues[hatSwitchIndex] = value;
    if (_autoSendState) sendState();
}

int Joystick_::buildAndSet16BitValue(bool includeValue, int32_t value, int32_t valueMinimum, int32_t valueMaximum, int32_t actualMinimum, int32_t actualMaximum, uint8_t dataLocation[]) {
    int32_t convertedValue;
    uint8_t highByte;
    uint8_t lowByte;
    int32_t realMinimum = min(valueMinimum, valueMaximum);
    int32_t realMaximum = max(valueMinimum, valueMaximum);

    if (includeValue == false) return 0;

    if (value < realMinimum) {
        value = realMinimum;
    }
    if (value > realMaximum) {
        value = realMaximum;
    }
    if (valueMinimum > valueMaximum) {
        value = realMaximum - value + realMinimum;
    }

    // Not Arduino map(): its 32-bit (delta * rise) overflows for a 0..65535
    // range (65535 * 65535 > INT32_MAX), sending e.g. 65534 for 65535.
    if (realMaximum == realMinimum) {
        convertedValue = actualMinimum;
    } else {
        convertedValue = (int32_t)(((int64_t)(value - realMinimum) * (actualMaximum - actualMinimum)) /
                                   (realMaximum - realMinimum) + actualMinimum);
    }
    highByte = (uint8_t)(convertedValue >> 8);
    lowByte = (uint8_t)(convertedValue & 0x00FF);
    dataLocation[0] = lowByte;
    dataLocation[1] = highByte;
    return 2;
}

int Joystick_::buildAndSetAxisValue(bool includeAxis, int32_t axisValue, int32_t axisMinimum, int32_t axisMaximum, uint8_t dataLocation[]) {
    return buildAndSet16BitValue(includeAxis, axisValue, axisMinimum, axisMaximum, JOYSTICK_AXIS_MINIMUM, JOYSTICK_AXIS_MAXIMUM, dataLocation);
}

int Joystick_::buildAndSetSimulationValue(bool includeValue, int32_t value, int32_t valueMinimum, int32_t valueMaximum, uint8_t dataLocation[]) {
    return buildAndSet16BitValue(includeValue, value, valueMinimum, valueMaximum, JOYSTICK_SIMULATOR_MINIMUM, JOYSTICK_SIMULATOR_MAXIMUM, dataLocation);
}

uint16_t Joystick_::fillReport(uint8_t *data, uint16_t maxLen) {
    if (data == NULL || maxLen < _hidReportSize) {
        return 0;
    }
    int index = 0;

    // Load Button State
    for (; index < _buttonValuesArraySize; index++) {
        data[index] = _buttonValues[index];
    }

    // Set Hat Switch Values
    if (_hatSwitchCount > 0) {
        uint8_t convertedHatSwitch[JOYSTICK_HATSWITCH_COUNT_MAXIMUM];
        for (int hatSwitchIndex = 0; hatSwitchIndex < JOYSTICK_HATSWITCH_COUNT_MAXIMUM; hatSwitchIndex++) {
            if (_hatSwitchValues[hatSwitchIndex] < 0) {
                convertedHatSwitch[hatSwitchIndex] = 8;
            } else {
                convertedHatSwitch[hatSwitchIndex] = (_hatSwitchValues[hatSwitchIndex] % 360) / 45;
            }
        }
        data[index++] = (convertedHatSwitch[1] << 4) | (0b00001111 & convertedHatSwitch[0]);
    }

    // Set Axis Values
    index += buildAndSetAxisValue(_includeAxisFlags & JOYSTICK_INCLUDE_X_AXIS, _xAxis, _xAxisMinimum, _xAxisMaximum, &(data[index]));
    index += buildAndSetAxisValue(_includeAxisFlags & JOYSTICK_INCLUDE_Y_AXIS, _yAxis, _yAxisMinimum, _yAxisMaximum, &(data[index]));
    index += buildAndSetAxisValue(_includeAxisFlags & JOYSTICK_INCLUDE_Z_AXIS, _zAxis, _zAxisMinimum, _zAxisMaximum, &(data[index]));
    index += buildAndSetAxisValue(_includeAxisFlags & JOYSTICK_INCLUDE_RX_AXIS, _xAxisRotation, _rxAxisMinimum, _rxAxisMaximum, &(data[index]));
    index += buildAndSetAxisValue(_includeAxisFlags & JOYSTICK_INCLUDE_RY_AXIS, _yAxisRotation, _ryAxisMinimum, _ryAxisMaximum, &(data[index]));
    index += buildAndSetAxisValue(_includeAxisFlags & JOYSTICK_INCLUDE_RZ_AXIS, _zAxisRotation, _rzAxisMinimum, _rzAxisMaximum, &(data[index]));

    // Set Simulation Values
    index += buildAndSetSimulationValue(_includeSimulatorFlags & JOYSTICK_INCLUDE_RUDDER, g_rudder_st, g_rudder_stMinimum, g_rudder_stMaximum, &(data[index]));
    index += buildAndSetSimulationValue(_includeSimulatorFlags & JOYSTICK_INCLUDE_THROTTLE, _throttle, _throttleMinimum, _throttleMaximum, &(data[index]));
    index += buildAndSetSimulationValue(_includeSimulatorFlags & JOYSTICK_INCLUDE_ACCELERATOR, _accelerator, _acceleratorMinimum, _acceleratorMaximum, &(data[index]));
    index += buildAndSetSimulationValue(_includeSimulatorFlags & JOYSTICK_INCLUDE_BRAKE, _brake, _brakeMinimum, _brakeMaximum, &(data[index]));
    index += buildAndSetSimulationValue(_includeSimulatorFlags & JOYSTICK_INCLUDE_STEERING, _steering, _steeringMinimum, _steeringMaximum, &(data[index]));

    return _hidReportSize;
}

void Joystick_::sendState() {
    uint8_t data[_hidReportSize];
    fillReport(data, sizeof(data));

    if ((bool)USB) { 
        // Jetzt klappt der Aufruf über unser hid-Objekt!
        bool success = hid.SendReport(_hidReportId, data, sizeof(data));
        
        if (!success) {
            if (_reportFailCount == 0) _firstReportFailMs = millis();
            _reportFailCount++;
        } else {
            _reportFailCount = 0;
        }
    }
}

bool Joystick_::recoverUsbIfStuck() {
    uint32_t now = millis();
    bool mounted = tud_mounted();
    bool suspended = tud_suspended();
    bool reportsFailing = _reportFailCount > 0;

    // Diagnostics: log every change of the USB state the firmware sees, so a
    // field log shows in which state the joystick got lost (not enumerated,
    // suspended, or reports failing) and whether the recovery could act.
    // At most one state line per 250 ms: a flapping state is coalesced
    // (the next call logs the then-current state) instead of flooding the log.
    static uint32_t s_lastStateLogMs = 0;
    if ((mounted != _diagMounted || suspended != _diagSuspended ||
         reportsFailing != _diagReportsFailing) &&
        (s_lastStateLogMs == 0 || now - s_lastStateLogMs >= 250)) {
        s_lastStateLogMs = now;
        usbLog("[USB] state: mounted=%d suspended=%d reportsFailing=%d failCnt=%ld everMounted=%d t=%lu",
               (int)mounted, (int)suspended, (int)reportsFailing, (long)_reportFailCount,
               (int)(_wasEverMounted || mounted), (unsigned long)now);
        _diagMounted = mounted;
        _diagSuspended = suspended;
        _diagReportsFailing = reportsFailing;
    }

    if (mounted) {
        _wasEverMounted = true;
        _unmountedSinceMs = 0;
    } else if (_wasEverMounted && _unmountedSinceMs == 0) {
        _unmountedSinceMs = now;
    }

    // Never before the first enumeration (pedal used wireless only / no cable)
    // and never while the host suspended the bus (PC asleep): a reattach there
    // could wake the PC.
    if (!_wasEverMounted || suspended) {
        _reportFailCount = 0;
        return false;
    }
    if (_lastUsbRecoveryMs != 0 && now - _lastUsbRecoveryMs < USB_RECOVERY_COOLDOWN_MS) {
        return false;
    }

    bool reportsStuck = mounted && _reportFailCount > 0 &&
                        now - _firstReportFailMs >= USB_REPORT_FAIL_RECOVER_MS;
    bool lostByHost = !mounted && _unmountedSinceMs != 0 &&
                      now - _unmountedSinceMs >= USB_UNMOUNTED_RECOVER_MS;
    if (!reportsStuck && !lostByHost) {
        return false;
    }

    usbLog("[USB] Joystick %s, forcing USB re-enumeration",
           reportsStuck ? "reports failing" : "not enumerated by host");
    tud_disconnect();
    vTaskDelay(pdMS_TO_TICKS(USB_RECOVERY_DETACH_MS));
    tud_connect();

    _lastUsbRecoveryMs = now;
    _reportFailCount = 0;
    _unmountedSinceMs = 0;
    return true;
}

void Joystick_::setVidPidProductVendorDescriptor(int vid, int pid, const char *ProductString, const char *VendorString) {
    // Methoden großschreiben:
    USB.VID(vid);
    USB.PID(pid);
    USB.productName(ProductString);
    USB.manufacturerName(VendorString);
}

bool Joystick_::IsReady() {
    return (bool)USB;
}