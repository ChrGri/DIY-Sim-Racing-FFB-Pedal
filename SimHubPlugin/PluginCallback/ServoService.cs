using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using DiyFfbPedal.UIFunction;

// -------------------------------------------------------------------------
// Conversion helpers (kept in global namespace for existing UI callers)
// -------------------------------------------------------------------------
public static class DapAttrHelper
{
    /// <summary>Bit-exact conversion of a float to the lower 4 bytes of a long.</summary>
    public static long FloatBitsToLong(float f)
    {
        byte[] bytes = BitConverter.GetBytes(f);
        int i = BitConverter.ToInt32(bytes, 0);
        return i;
    }

    /// <summary>
    /// Converts an iSV57 register address string ("Pr0.00" ... "Pr7.49") to
    /// the Modbus holding-register address used by the firmware.
    /// </summary>
    public static bool TryParseServoAddress(string address, out ushort modbusAddr)
    {
        modbusAddr = 0;
        if (string.IsNullOrEmpty(address)) return false;

        string s = address.Trim();
        if (s.Length < 2) return false;
        if (!s.StartsWith("Pr", StringComparison.OrdinalIgnoreCase)) return false;

        int dotIdx = s.IndexOf('.');
        if (dotIdx < 0) return false;

        if (!int.TryParse(s.Substring(2, dotIdx - 2), out int block)) return false;
        if (!int.TryParse(s.Substring(dotIdx + 1), out int offset)) return false;

        int[] blockBase = { 0x0000, 0x0019, 0x0041, 0x005F, 0x007D, 0x00AF, 0x00D7, 0x00FF };
        if (block < 0 || block >= blockBase.Length) return false;

        modbusAddr = (ushort)(blockBase[block] + offset);
        return true;
    }
}

namespace DiyFfbPedal
{
    /// <summary>
    /// Builds and transmits iSV57 servo Modbus register packets and servo maintenance commands.
    /// </summary>
    public class ServoService
    {
        private static readonly byte[] StartOfFrameServoConfig = { 0xAA, 0x55, 170 };
        private readonly DIY_FFB_Pedal _plugin;

        public ServoService(DIY_FFB_Pedal plugin)
        {
            _plugin = plugin;
        }

        private byte[] BuildServoConfigPacket(byte readWriteFlag,
                                              ushort[] addresses,
                                              ushort[] values,
                                              byte pedalIndex)
        {
            var psc = new payloadServoConfig
            {
                readWriteFlag = readWriteFlag,
                numValidFields = (byte)Math.Min(addresses.Length, 10),
                registerAddresses = new ushort[10],
                registerValues = new ushort[10],
            };
            for (int i = 0; i < psc.numValidFields; i++)
            {
                psc.registerAddresses[i] = addresses[i];
                psc.registerValues[i] = (values != null && i < values.Length) ? values[i] : (ushort)0;
            }

            var pkt = new DAP_servo_config_st
            {
                payloadHeader_st = new payloadHeader
                {
                    startOfFrame0_u8 = StartOfFrameServoConfig[0],
                    startOfFrame1_u8 = StartOfFrameServoConfig[1],
                    payloadType = (byte)Constants.servoConfigPayload_type,
                    version = (byte)Constants.pedalConfigPayload_version,
                    storeToEeprom = 0,
                    PedalTag = pedalIndex,
                },
                payloadServoConfig_st = psc,
            };

            byte[] raw = pkt.toBytes();
            int crcLen = Marshal.SizeOf(typeof(payloadHeader)) + Marshal.SizeOf(typeof(payloadServoConfig));
            ushort crc = _plugin.checksumCalcArray(raw, crcLen);

            pkt.payloadFooter_st = new payloadFooter
            {
                checkSum = crc,
                enfOfFrame0_u8 = _plugin.ENDOFFRAMCHAR[0],
                enfOfFrame1_u8 = _plugin.ENDOFFRAMCHAR[1],
            };

            return pkt.toBytes();
        }

        private void SendServoConfigPacket(byte pedalIdx, byte[] packet)
        {
            if (_plugin == null || pedalIdx >= 3) return;

            if (_plugin.Settings.Pedal_ESPNow_Sync_flag[pedalIdx])
            {
                if (_plugin.BridgeHidService.IsConnected)
                {
                    Task.Run(() => _plugin.BridgeHidService.SendLargeDataAsync(packet));
                }
                else if (_plugin.ESPsync_serialPort.IsOpen)
                {
                    try { _plugin.ESPsync_serialPort.Write(packet, 0, packet.Length); }
                    catch (Exception ex) { SimHub.Logging.Current.Error("ServoConfig serial error: " + ex.Message); }
                }
            }
            else if (_plugin._serialPort[pedalIdx].IsOpen)
            {
                try { _plugin._serialPort[pedalIdx].Write(packet, 0, packet.Length); }
                catch (Exception ex) { SimHub.Logging.Current.Error("ServoConfig serial error: " + ex.Message); }
            }
        }

        public void SendServoRegisterValue(byte pedalIdx, ServoRegisterEntry entry)
        {
            if (_plugin == null || entry == null || !entry.LiveValue.HasValue) return;

            if (!DapAttrHelper.TryParseServoAddress(entry.Address, out ushort modbusAddr))
            {
                SimHub.Logging.Current.Warn(
                    "DIYFFBPedal: Could not parse servo register address '" + entry.Address + "'");
                return;
            }

            byte[] packet = BuildServoConfigPacket(
                readWriteFlag: 1,
                addresses: new ushort[] { modbusAddr },
                values: new ushort[] { (ushort)(entry.LiveValue.Value & 0xFFFF) },
                pedalIndex: pedalIdx);
            SendServoConfigPacket(pedalIdx, packet);
        }

        public void SendServoModbusRead(byte pedalIdx, ushort modbusAddr)
        {
            if (_plugin == null) return;

            byte[] packet = BuildServoConfigPacket(
                readWriteFlag: 0,
                addresses: new ushort[] { modbusAddr },
                values: new ushort[] { 0 },
                pedalIndex: pedalIdx);
            SendServoConfigPacket(pedalIdx, packet);
        }

        public void SendServoModbusBatchRead(byte pedalIdx, List<ushort> addresses)
        {
            if (_plugin == null || addresses == null || addresses.Count == 0) return;

            ushort[] emptyValues = new ushort[addresses.Count];
            byte[] packet = BuildServoConfigPacket(
                readWriteFlag: 0,
                addresses: addresses.ToArray(),
                values: emptyValues,
                pedalIndex: pedalIdx);
            SendServoConfigPacket(pedalIdx, packet);
        }

        public void SendServoBatchWrite(byte pedalIdx, ServoRegisterEntry[] entries)
        {
            if (_plugin == null || entries == null || entries.Length == 0) return;

            ushort[] addresses = new ushort[entries.Length];
            ushort[] values = new ushort[entries.Length];

            for (int i = 0; i < entries.Length; i++)
            {
                if (DapAttrHelper.TryParseServoAddress(entries[i].Address, out ushort modbusAddr))
                {
                    addresses[i] = modbusAddr;
                    values[i] = entries[i].LiveValue.HasValue ? (ushort)(entries[i].LiveValue.Value & 0xFFFF) : (ushort)0;
                }
            }

            byte[] packet = BuildServoConfigPacket(
                readWriteFlag: 1,
                addresses: addresses,
                values: values,
                pedalIndex: pedalIdx);
            SendServoConfigPacket(pedalIdx, packet);
        }

        public void SendServoFlash(byte pedalIdx)
        {
            if (_plugin == null) return;

            byte[] packet = BuildServoConfigPacket(
                readWriteFlag: 1,
                addresses: new ushort[] { 0x019A },
                values: new ushort[] { 0x5555 },
                pedalIndex: pedalIdx);
            SendServoConfigPacket(pedalIdx, packet);
        }

        public void SendServoClearAlarms(byte pedalIdx, DAP_config_st currentConfig)
        {
            if (_plugin == null || pedalIdx >= 3) return;

            DAP_config_st cfg = currentConfig;
            cfg.payloadPedalConfig_.debug_flags_0 = (byte)(cfg.payloadPedalConfig_.debug_flags_0 | 16);
            _plugin.SendConfigWithoutSaveToEEPROM(cfg, pedalIdx);
        }

        public void SendServoResetToFactory(byte pedalIdx, ref DAP_config_st currentConfig)
        {
            if (_plugin == null || pedalIdx >= 3) return;

            DAP_config_st cfg = currentConfig;
            cfg.payloadHeader_.storeToEeprom = 1;
            cfg.payloadPedalConfig_.debug_flags_0 = (byte)(cfg.payloadPedalConfig_.debug_flags_0 | 32);
            currentConfig = cfg;

            _plugin.SendConfig(cfg, pedalIdx);
        }
    }
}
