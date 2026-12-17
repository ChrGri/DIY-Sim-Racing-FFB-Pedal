#pragma once

#include <cstdint>
#include <DiyActivePedal_types.h>

extern DapConfig_t dap_config_st[3];
extern DapStateBasic_t dap_state_basic_st[3];
extern DapStateExtended_t dap_state_extended_st[3];
extern DapConfig_t dap_config_st_Clu;
extern DapConfig_t dap_config_st_Brk;
extern DapConfig_t dap_config_st_Gas;
extern DapConfig_t dap_config_st_Temp;

extern DAP_servo_config_st_t dap_servo_config_st[3];
extern DAP_servo_config_st_t dap_servo_config_response_st[3];
extern bool update_servo_config[3];
extern bool send_servo_config_to_host[3];

extern DapEffectPipeline_t dap_effect_pipeline_st[3][EFFECT_PIPELINE_CHANNELS_U8];
extern volatile bool update_effect_pipeline[3][EFFECT_PIPELINE_CHANNELS_U8];

uint16_t checksumCalculator(uint8_t *data, uint16_t length);
void storeEffectPipelineFromHost(const DapEffectPipeline_t &pkt);
