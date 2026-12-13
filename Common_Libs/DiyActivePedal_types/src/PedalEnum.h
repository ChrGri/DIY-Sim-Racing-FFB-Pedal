#pragma once
#include <stdint.h>
typedef enum PedalStatus
{
  PEDAL_STATUS_NORMAL,
  PEDAL_STATUS_RUDDER,
  PEDAL_STATUS_RUDDERBRAKE
} PedalStatus_t;

typedef enum PedalId
{
  PEDAL_ID_CLUTCH,
  PEDAL_ID_BRAKE,
  PEDAL_ID_THROTTLE,
  PEDAL_ID_ASSIGNMENT_ERROR,
  PEDAL_ID_UNKNOWN,
  PEDAL_ID_TEMP_1,
  PEDAL_ID_TEMP_2,
  PEDAL_ID_TEMP_3
} PedalId_t;

enum class PedalSystemAction
{
  NONE,
  RESET_PEDAL_POSITION, // not in use
  PEDAL_RESTART,
  ENABLE_OTA,     // not in use
  ENABLE_PAIRING, // not in use
  ESP_BOOT_INTO_DOWNLOAD_MODE,
  PRINT_PEDAL_INFO,
  SET_ASSIGNMENT_0,
  SET_ASSIGNMENT_1,
  SET_ASSIGNMENT_2,
  CLEAR_ASSIGNMENT,
  ASSIGNMENT_CHECK_BEEP,
  WAKEUP_PEDAL
};

using PedalSystemAction_t = PedalSystemAction;

enum class RudderAction
{
  NONE,
  RUDDER_THROTTLE_AND_BRAKE,
  RUDDER_CLEAR_RUDDER_STATUS,
  RUDDER_THROTTLE_AND_CLUTCH,
  HELIRUDDER_THROTTLE_AND_BRAKE,
  HELIRUDDER_THROTTLE_AND_CLUTCH,
  RUDDER_BRAKE_AND_CLUTCH,
  HELIRUDDER_BRAKE_AND_CLUTCH
};

using RudderAction_t = RudderAction;

// Pedal pair of a rudder action. The left rudder pedal is always the one with
// the lower pedal id (clutch < brake < throttle), the right one the higher id.
// Returns false for actions that do not enable rudder (NONE, CLEAR).
static inline bool rudderActionPedalPair(uint8_t rudderAct, uint8_t *leftPedal,
                                         uint8_t *rightPedal) {
  uint8_t l, r;
  switch ((RudderAction)rudderAct) {
  case RudderAction::RUDDER_THROTTLE_AND_BRAKE:
  case RudderAction::HELIRUDDER_THROTTLE_AND_BRAKE:
    l = PEDAL_ID_BRAKE; r = PEDAL_ID_THROTTLE; break;
  case RudderAction::RUDDER_THROTTLE_AND_CLUTCH:
  case RudderAction::HELIRUDDER_THROTTLE_AND_CLUTCH:
    l = PEDAL_ID_CLUTCH; r = PEDAL_ID_THROTTLE; break;
  case RudderAction::RUDDER_BRAKE_AND_CLUTCH:
  case RudderAction::HELIRUDDER_BRAKE_AND_CLUTCH:
    l = PEDAL_ID_CLUTCH; r = PEDAL_ID_BRAKE; break;
  default:
    return false;
  }
  if (leftPedal) *leftPedal = l;
  if (rightPedal) *rightPedal = r;
  return true;
}

static inline bool isAirplaneRudderAction(uint8_t rudderAct) {
  return rudderAct == (uint8_t)RudderAction::RUDDER_THROTTLE_AND_BRAKE ||
         rudderAct == (uint8_t)RudderAction::RUDDER_THROTTLE_AND_CLUTCH ||
         rudderAct == (uint8_t)RudderAction::RUDDER_BRAKE_AND_CLUTCH;
}

static inline bool isHelicopterRudderAction(uint8_t rudderAct) {
  return rudderAct == (uint8_t)RudderAction::HELIRUDDER_THROTTLE_AND_BRAKE ||
         rudderAct == (uint8_t)RudderAction::HELIRUDDER_THROTTLE_AND_CLUTCH ||
         rudderAct == (uint8_t)RudderAction::HELIRUDDER_BRAKE_AND_CLUTCH;
}

typedef enum BridgeAction
{
  BRIDGE_ACTION_NONE,
  BRIDGE_ACTION_ENABLE_PAIRING,
  BRIDGE_ACTION_RESTART,
  BRIDGE_ACTION_DOWNLOAD_MODE,
  BRIDGE_ACTION_DEBUG,
  BRIDGE_ACTION_JOYSTICK_FLASHING_MODE,
  BRIDGE_ACTION_JOYSTICK_DEBUG,
  BRIDGE_ACTION_SET_PEDAL_WIRELESS_SYNC,
  BRIDGE_ACTION_FANATEC_VIBRATION_ON,
  BRIDGE_ACTION_FANATEC_VIBRATION_OFF
} BridgeAction_t;

typedef enum OtaAction
{
  OTA_ACTION_NORMAL,
  OTA_ACTION_FORCE_UPDATE,
  OTA_ACTION_PLATFORMIO_DIRECT_UPLOAD,
  OTA_ACTION_ESP_BOOT_INTO_DOWNLOAD_MODE,
  OTA_ACTION_FLASH_FROM_PIO,
  OTA_ACTION_FLASH_FROM_PLUGIN_OTA
} OtaAction_t;
