#include "BridgeShared.h"
#include <cstring>

DapConfig_t dap_config_st[3] = {};
DapStateBasic_t dap_state_basic_st[3] = {};
DapStateExtended_t dap_state_extended_st[3] = {};
DapConfig_t dap_config_st_Clu = {};
DapConfig_t dap_config_st_Brk = {};
DapConfig_t dap_config_st_Gas = {};
DapConfig_t dap_config_st_Temp = {};

DAP_servo_config_st_t dap_servo_config_st[3] = {};
DAP_servo_config_st_t dap_servo_config_response_st[3] = {};
bool update_servo_config[3] = {false, false, false};
bool send_servo_config_to_host[3] = {false, false, false};

DapEffectPipeline_t dap_effect_pipeline_st[3][EFFECT_PIPELINE_CHANNELS_U8] = {};
volatile bool update_effect_pipeline[3][EFFECT_PIPELINE_CHANNELS_U8] = {};

uint16_t checksumCalculator(uint8_t *data, uint16_t length)
{
    uint16_t curr_crc = 0x0000;
    uint8_t sum1 = (uint8_t)curr_crc;
    uint8_t sum2 = (uint8_t)(curr_crc >> 8);
    for (uint16_t index = 0; index < length; index++) {
        sum1 = (sum1 + data[index]) % 255;
        sum2 = (sum2 + sum1) % 255;
    }
    return (uint16_t)((sum2 << 8) | sum1);
}

void storeEffectPipelineFromHost(const DapEffectPipeline_t &pkt)
{
    uint8_t pedalIdx = pkt.payloadHeader_st.pedalTag_u8;
    uint8_t channel = pkt.payloadEffectPipeline_st.channel_u8;
    if (pedalIdx < 3 && channel < EFFECT_PIPELINE_CHANNELS_U8) {
        memcpy(&dap_effect_pipeline_st[pedalIdx][channel], &pkt, sizeof(DapEffectPipeline_t));
        update_effect_pipeline[pedalIdx][channel] = true;
    }
}
