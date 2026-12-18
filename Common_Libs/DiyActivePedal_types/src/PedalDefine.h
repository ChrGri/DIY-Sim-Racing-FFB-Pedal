#pragma once
#define DAP_VERSION_CONFIG_U8 177U

// define the payload types
#define DAP_PAYLOAD_TYPE_CONFIG_U8 100U
#define DAP_PAYLOAD_TYPE_ACTION_U8 110U
#define DAP_PAYLOAD_TYPE_STATE_BASIC_U8 120U
#define DAP_PAYLOAD_TYPE_STATE_EXTENDED_U8 130U
#define DAP_PAYLOAD_TYPE_ESPNOW_PAIRING_U8 140U
#define DAP_PAYLOAD_TYPE_ESPNOW_RUDDER_U8 150U
#define DAP_PAYLOAD_TYPE_ESPNOW_JOYSTICK_U8 160U
#define DAP_PAYLOAD_TYPE_SERVO_CONFIG_U8 170U
#define DAP_PAYLOAD_TYPE_WIFI_CHANNEL_U8 180U
#define DAP_PAYLOAD_TYPE_MAC_ADDRESSES_U8 190U
#define DAP_VERSION_MAC_ADDRESSES_U8 1U
// EEPROM layout (2048 byte emulated EEPROM, stored in the NVS partition):
//   0..127    MAC table (incl. Wi-Fi channel), reserved region
//   128..     pedal config - placed last so a growing config can never
//             overwrite the MAC table / channel
#define DAP_EEPROM_SIZE_U32 2048U
#define DAP_MAC_ADDRESSES_EEPROM_OFFSET_U32 0U
#define DAP_MAC_ADDRESSES_EEPROM_RESERVED_U32 128U
#define DAP_CONFIG_EEPROM_OFFSET_U32 128U
// Config location in older firmware - migrated once at boot.
#define DAP_CONFIG_EEPROM_LEGACY_OFFSET_U32 64U

#define WIFI_CH_CMD_SCAN_REQ 1U
#define WIFI_CH_CMD_SCAN_RES 2U
#define WIFI_CH_CMD_SET_REQ  3U
#define WIFI_CH_CMD_SET_ACK  4U
#define WIFI_CH_CMD_BEACON   5U
#define DAP_PAYLOAD_TYPE_BRIDGE_STATE_U8 210U
#define DAP_PAYLOAD_TYPE_ACTION_OTA_U8 220U
#define DAP_PAYLOAD_TYPE_ESPNOW_LOG_U8 225U
#define DAP_PAYLOAD_TYPE_ASSIGNMENT_U8 230U
#define DAP_PAYLOAD_TYPE_EFFECT_PIPELINE_U8 240U



#define SOF_BYTE_0_U8 0xAAU
#define SOF_BYTE_1_U8 0x55U
#define EOF_BYTE_0_U8 0xAAU
#define EOF_BYTE_1_U8 0x56U

#define ASSIGNMENT_EEPROM_OFFSET_U32 9U

// Rudder sync between the two rudder pedals: partner data older than this is
// treated as missing; rudderSyncDelay_ms reports RUDDER_SYNC_LOST_DELAY_MS then.
#define RUDDER_SYNC_TIMEOUT_MS 100U
#define RUDDER_SYNC_LOST_DELAY_MS 255U
