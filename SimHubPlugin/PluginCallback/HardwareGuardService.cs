using System;
using System.Collections.Generic;

namespace DiyFfbPedal
{
    /// <summary>
    /// The values that describe a physical pedal build (load cell, spindle, directions, regen,
    /// kinematics, homing/safety). They live in payloadPedalConfig next to the feel settings,
    /// so every config file carries them, but they belong to the pedal, not to a profile.
    /// </summary>
    public class PedalHardwareSnapshot
    {
        public bool Valid = false;
        public byte loadcell_rating;
        public byte invertLoadcellReading_u8;
        public byte invertMotorDirection_u8;
        public byte spindlePitch_mmPerRev_u8;
        public byte enableBrakeResistor_u8;
        public byte brakeResistorResistance_Ohm_u8;
        public byte stepLossFunctionFlags_u8;
        public byte wakeOnPluginOnly_u8;
        public byte endstopDetectionThreshold;
        public byte servoIdleTimeout;
        public short lengthPedal_a;
        public short lengthPedal_b;
        public short lengthPedal_c_horizontal;
        public short lengthPedal_c_vertical;
        public short lengthPedal_d;
        public short lengthPedal_travel;

        public static PedalHardwareSnapshot From(payloadPedalConfig c)
        {
            return new PedalHardwareSnapshot
            {
                Valid = true,
                loadcell_rating = c.loadcell_rating,
                invertLoadcellReading_u8 = c.invertLoadcellReading_u8,
                invertMotorDirection_u8 = c.invertMotorDirection_u8,
                spindlePitch_mmPerRev_u8 = c.spindlePitch_mmPerRev_u8,
                enableBrakeResistor_u8 = c.enableBrakeResistor_u8,
                brakeResistorResistance_Ohm_u8 = c.brakeResistorResistance_Ohm_u8,
                stepLossFunctionFlags_u8 = c.stepLossFunctionFlags_u8,
                wakeOnPluginOnly_u8 = c.wakeOnPluginOnly_u8,
                endstopDetectionThreshold = c.endstopDetectionThreshold,
                servoIdleTimeout = c.servoIdleTimeout,
                lengthPedal_a = c.lengthPedal_a,
                lengthPedal_b = c.lengthPedal_b,
                lengthPedal_c_horizontal = c.lengthPedal_c_horizontal,
                lengthPedal_c_vertical = c.lengthPedal_c_vertical,
                lengthPedal_d = c.lengthPedal_d,
                lengthPedal_travel = c.lengthPedal_travel,
            };
        }

        /// <summary>Writes the hardware values into the config and returns the names of the fields that changed.</summary>
        public List<string> ApplyTo(ref payloadPedalConfig c)
        {
            var changed = new List<string>();
            if (c.loadcell_rating != loadcell_rating) { changed.Add("load cell capacity"); c.loadcell_rating = loadcell_rating; }
            if (c.spindlePitch_mmPerRev_u8 != spindlePitch_mmPerRev_u8) { changed.Add("spindle pitch"); c.spindlePitch_mmPerRev_u8 = spindlePitch_mmPerRev_u8; }
            if (c.invertLoadcellReading_u8 != invertLoadcellReading_u8) { changed.Add("load cell direction"); c.invertLoadcellReading_u8 = invertLoadcellReading_u8; }
            if (c.invertMotorDirection_u8 != invertMotorDirection_u8) { changed.Add("servo direction"); c.invertMotorDirection_u8 = invertMotorDirection_u8; }
            if (c.enableBrakeResistor_u8 != enableBrakeResistor_u8 || c.brakeResistorResistance_Ohm_u8 != brakeResistorResistance_Ohm_u8)
            {
                changed.Add("regen handling");
                c.enableBrakeResistor_u8 = enableBrakeResistor_u8;
                c.brakeResistorResistance_Ohm_u8 = brakeResistorResistance_Ohm_u8;
            }
            if (c.stepLossFunctionFlags_u8 != stepLossFunctionFlags_u8 || c.wakeOnPluginOnly_u8 != wakeOnPluginOnly_u8)
            {
                changed.Add("safety & startup");
                c.stepLossFunctionFlags_u8 = stepLossFunctionFlags_u8;
                c.wakeOnPluginOnly_u8 = wakeOnPluginOnly_u8;
            }
            if (c.endstopDetectionThreshold != endstopDetectionThreshold || c.servoIdleTimeout != servoIdleTimeout)
            {
                changed.Add("homing / idle timeout");
                c.endstopDetectionThreshold = endstopDetectionThreshold;
                c.servoIdleTimeout = servoIdleTimeout;
            }
            if (c.lengthPedal_a != lengthPedal_a || c.lengthPedal_b != lengthPedal_b ||
                c.lengthPedal_c_horizontal != lengthPedal_c_horizontal || c.lengthPedal_c_vertical != lengthPedal_c_vertical ||
                c.lengthPedal_d != lengthPedal_d || c.lengthPedal_travel != lengthPedal_travel)
            {
                changed.Add("kinematics");
                c.lengthPedal_a = lengthPedal_a;
                c.lengthPedal_b = lengthPedal_b;
                c.lengthPedal_c_horizontal = lengthPedal_c_horizontal;
                c.lengthPedal_c_vertical = lengthPedal_c_vertical;
                c.lengthPedal_d = lengthPedal_d;
                c.lengthPedal_travel = lengthPedal_travel;
            }
            return changed;
        }
    }

    /// <summary>
    /// Keeps each pedal's hardware values when configs, profiles or defaults are applied,
    /// so loading someone else's feel settings can never change spindle pitch, directions etc.
    /// The snapshot is taken from the pedal's own readback and from edits on the Setup pages.
    /// </summary>
    public class HardwareGuardService
    {
        private readonly DIY_FFB_Pedal _plugin;

        public HardwareGuardService(DIY_FFB_Pedal plugin)
        {
            _plugin = plugin;
        }

        private DIYFFBPedalSettings Settings => _plugin?.Settings;

        public bool Enabled => Settings != null && Settings.KeepHardwareOnConfigApply;

        public PedalHardwareSnapshot Get(int pedalIdx)
        {
            if (Settings == null || pedalIdx < 0 || pedalIdx > 2) return null;
            EnsureArrays();
            return Settings.PedalHardware[pedalIdx];
        }

        public bool HasSnapshot(int pedalIdx)
        {
            var s = Get(pedalIdx);
            return s != null && s.Valid;
        }

        /// <summary>Remembers the hardware values of a config as this pedal's hardware.</summary>
        public void Capture(int pedalIdx, DAP_config_st config)
        {
            if (Settings == null || pedalIdx < 0 || pedalIdx > 2) return;
            EnsureArrays();
            Settings.PedalHardware[pedalIdx] = PedalHardwareSnapshot.From(config.payloadPedalConfig_);
        }

        // configHash_u32 a pedal reports when it runs its built-in default config (no startup config stored)
        private const uint PedalDefaultConfigHash = 175245064;

        /// <summary>
        /// Remembers the hardware values a pedal reported back. Ignored when the pedal only runs its
        /// built-in default config, because those values describe no real build.
        /// </summary>
        public void CaptureFromPedal(int pedalIdx, DAP_config_st config)
        {
            if (config.payloadPedalConfig_.configHash_u32 == PedalDefaultConfigHash) return;
            Capture(pedalIdx, config);
        }

        /// <summary>
        /// Overlays the stored hardware values onto a config that is about to be applied.
        /// Shows a short notification when the incoming config carried different hardware values.
        /// </summary>
        public DAP_config_st Protect(int pedalIdx, DAP_config_st config, bool notify = true)
        {
            if (!Enabled || !HasSnapshot(pedalIdx)) return config;
            var pedalConfig = config.payloadPedalConfig_;
            List<string> changed = Settings.PedalHardware[pedalIdx].ApplyTo(ref pedalConfig);
            config.payloadPedalConfig_ = pedalConfig;
            if (changed.Count > 0)
            {
                string pedalName = pedalIdx == 0 ? "Clutch" : pedalIdx == 1 ? "Brake" : "Throttle";
                SimHub.Logging.Current.Info($"DIY FFB Pedal: kept {pedalName} hardware values ({string.Join(", ", changed)}) when applying a config.");
                if (notify)
                {
                    try
                    {
                        _plugin.wpfHandle?.ToastNotification(
                            $"{pedalName}: hardware values kept",
                            "The applied config had different " + string.Join(", ", changed) +
                            ". Your pedal's values were kept (Pedals → 2 Hardware).");
                    }
                    catch (Exception) { }
                }
            }
            return config;
        }

        private void EnsureArrays()
        {
            if (Settings.PedalHardware == null || Settings.PedalHardware.Length != 3)
            {
                var old = Settings.PedalHardware;
                Settings.PedalHardware = new PedalHardwareSnapshot[3];
                if (old != null)
                {
                    for (int i = 0; i < Math.Min(3, old.Length); i++) Settings.PedalHardware[i] = old[i];
                }
            }
            for (int i = 0; i < 3; i++)
            {
                if (Settings.PedalHardware[i] == null) Settings.PedalHardware[i] = new PedalHardwareSnapshot();
            }
            if (Settings.HardwareLocked == null || Settings.HardwareLocked.Length != 3)
            {
                Settings.HardwareLocked = new bool[3];
            }
        }
    }
}
