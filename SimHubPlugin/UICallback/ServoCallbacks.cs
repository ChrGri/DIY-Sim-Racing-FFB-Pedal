using System;
using System.Collections.Generic;
using DiyFfbPedal.UIFunction;

namespace DiyFfbPedal
{
    public partial class DIYFFBPedalControlUI : System.Windows.Controls.UserControl
    {
        // ---------------------------------------------------------------
        // Thin UI wrappers delegating to Plugin.ServoService
        // (kept for ServoRegisterPanel and Servo_Tab compatibility)
        // ---------------------------------------------------------------
        public void SendServoRegisterValue(byte pedalIdx, ServoRegisterEntry entry)
        {
            Plugin?.ServoService?.SendServoRegisterValue(pedalIdx, entry);
        }

        public void SendServoModbusRead(byte pedalIdx, ushort modbusAddr)
        {
            Plugin?.ServoService?.SendServoModbusRead(pedalIdx, modbusAddr);
        }

        public void SendServoModbusBatchRead(byte pedalIdx, List<ushort> addresses)
        {
            Plugin?.ServoService?.SendServoModbusBatchRead(pedalIdx, addresses);
        }

        public void SendServoBatchWrite(byte pedalIdx, ServoRegisterEntry[] entries)
        {
            Plugin?.ServoService?.SendServoBatchWrite(pedalIdx, entries);
        }

        public void SendServoFlash(byte pedalIdx)
        {
            Plugin?.ServoService?.SendServoFlash(pedalIdx);
        }

        public void SendServoClearAlarms(byte pedalIdx)
        {
            if (Plugin?.ServoService == null || pedalIdx >= 3) return;
            Plugin.ServoService.SendServoClearAlarms(pedalIdx, dap_config_st[pedalIdx]);
        }

        public void SendServoResetToFactory(byte pedalIdx)
        {
            if (Plugin?.ServoService == null || pedalIdx >= 3) return;
            Plugin.ServoService.SendServoResetToFactory(pedalIdx, ref dap_config_st[pedalIdx]);
        }
    }
}
