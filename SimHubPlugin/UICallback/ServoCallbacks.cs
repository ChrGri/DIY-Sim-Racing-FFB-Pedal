using System;
using System.Collections.Generic;
using DiyFfbPedal.UIFunction;

namespace DiyFfbPedal
{
    public partial class DIYFFBPedalControlUI : System.Windows.Controls.UserControl
    {
        // ---------------------------------------------------------------
        // Thin UI wrappers delegating to Plugin.ServoService
        // (kept for ServoRegisterWindow and Servo_Tab compatibility)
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

        // ---------------------------------------------------------------
        // Event Handlers for Servo_Tab
        // ---------------------------------------------------------------
        internal void Servo_Tab_ServoRegisterValueChanged(object sender, ServoRegisterEntry entry)
        {
            SendServoRegisterValue((byte)indexOfSelectedPedal_u, entry);
        }

        internal void Servo_Tab_ServoModbusReadRequested(object sender, ushort modbusAddr)
        {
            SendServoModbusRead((byte)indexOfSelectedPedal_u, modbusAddr);
        }

        internal void Servo_Tab_ServoModbusBatchReadRequested(object sender, List<ushort> addresses)
        {
            SendServoModbusBatchRead((byte)indexOfSelectedPedal_u, addresses);
        }

        private void Servo_Tab_ServoBatchWriteRequested(object sender, ServoRegisterEntry[] entries)
        {
            SendServoBatchWrite((byte)indexOfSelectedPedal_u, entries);
        }

        internal void Servo_Tab_FlashToServoRequested(object sender, EventArgs e)
        {
            SendServoFlash((byte)indexOfSelectedPedal_u);
        }

        internal void Servo_Tab_ResetToFactoryRequested(object sender, EventArgs e)
        {
            SendServoResetToFactory((byte)indexOfSelectedPedal_u);
        }
    }
}
