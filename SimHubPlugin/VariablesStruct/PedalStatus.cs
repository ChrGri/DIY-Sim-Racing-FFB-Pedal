using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;

namespace DiyFfbPedal
{
    public class PedalStatus : INotifyPropertyChanged
    {
        public double[] PedalForceInPercent { get; set; }
        public double[] PedalMaxForce { get; set; }
        public double[] PedalMinForce { get; set; }
        public double[] PedalForceInKg { get; set; }
        // pedal travel (pedal angle between the configured min and max position), 0..100 %
        public double[] PedalTravelInPercent { get; set; }
        public double[] PedalAngleDeg { get; set; }
        public double[] PedalMaxAngleDeg { get; set; }
        public double[] PedalMinAngleDeg { get; set; }
        public string[] PedalConnectionStatus { get; set; }

        public PedalStatus()
        {
            PedalForceInPercent = new double[3] { 0.0d, 0.0d, 0.0d };
            PedalMaxForce = new double[3] { 0, 0, 0 };
            PedalMinForce = new double[3] { 0, 0, 0 };
            PedalForceInKg = new double[3] { 0, 0, 0 };
            PedalTravelInPercent = new double[3] { 0, 0, 0 };
            PedalAngleDeg = new double[3] { 0, 0, 0 };
            PedalMaxAngleDeg = new double[3] { 0, 0, 0 };
            PedalMinAngleDeg = new double[3] { 0, 0, 0 };
            PedalConnectionStatus = new string[3] { "Disconnected", "Disconnected", "Disconnected" };
        }

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged(string propertyName)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
        public void UpdatePedalStatus()
        {
            for (int i = 0; i < 3; i++)
            {
                PedalForceInKg[i] = PedalForceInPercent[i] * (PedalMaxForce[i] - PedalMinForce[i]) / 100.0d + PedalMinForce[i];
            }
        }

        public void UpdatePedalAngles(int pedalIdx, DAP_config_st cfg, ushort pedalPosition_u16)
        {
            if (pedalIdx < 0 || pedalIdx >= 3) return;
            double oa = cfg.payloadPedalConfig_.lengthPedal_b;
            double ob = cfg.payloadPedalConfig_.lengthPedal_c_horizontal;
            double bc = cfg.payloadPedalConfig_.lengthPedal_c_vertical;
            double ca = cfg.payloadPedalConfig_.lengthPedal_a;
            double travel = cfg.payloadPedalConfig_.lengthPedal_travel;
            if (oa <= 0 || ob <= 0 || bc <= 0 || ca <= 0)
            {
                oa = 220; ob = 215; bc = 60; ca = 220; travel = 60;
            }

            double startRatio = Math.Max(0.0, Math.Min(1.0, cfg.payloadPedalConfig_.pedalStartPosition / 100.0));
            double endRatio = Math.Max(0.0, Math.Min(1.0, cfg.payloadPedalConfig_.pedalEndPosition / 100.0));
            if (endRatio <= startRatio) endRatio = 1.0;

            double liveRatio = Math.Max(0.0, Math.Min(1.0, pedalPosition_u16 / 65535.0));
            double currentTravel = travel * (startRatio + liveRatio * (endRatio - startRatio));

            PedalMaxAngleDeg[pedalIdx] = Math.Round(ComputePedalAngleDeg(oa, ob + travel * startRatio, bc, ca), 2);
            PedalMinAngleDeg[pedalIdx] = Math.Round(ComputePedalAngleDeg(oa, ob + travel * endRatio, bc, ca), 2);
            PedalAngleDeg[pedalIdx] = Math.Round(ComputePedalAngleDeg(oa, ob + currentTravel, bc, ca), 2);
        }

        private static double ComputePedalAngleDeg(double oa, double obX, double bc, double ca)
        {
            double oc = Math.Sqrt(obX * obX + bc * bc);
            if (oc <= 0) return 0.0;
            double cosAngle1 = (oa * oa + oc * oc - ca * ca) / (2.0 * oa * oc);
            cosAngle1 = Math.Max(-1.0, Math.Min(1.0, cosAngle1));
            return (Math.Acos(cosAngle1) + Math.Atan2(bc, obX)) * (180.0 / Math.PI);
        }
        public void UpdatePluginProperties(dynamic pluginManager, PedalStatus instance, DIY_FFB_Pedal Name)
        {
            PropertyInfo[] properties = instance.GetType().GetProperties();

            foreach (PropertyInfo prop in properties)
            {
                if (prop.PropertyType.IsArray)
                {
                    Array arrayValue = (Array)prop.GetValue(this);

                    if (arrayValue != null && arrayValue.Length==3)
                    {
                        for (int i = 0; i < 3; i++)
                        {
                            string tmp = $"PedalStatus.{PedalConstStrings.PedalID[i]}.{prop.Name}"; // e.g. PedalStatus.Brake.PedalForceInKg

                            object itemValue = arrayValue.GetValue(i);
                            pluginManager.SetPropertyValue(tmp, Name.GetType(), itemValue);
                        }
                    }
                }
            }
        }
        public void AddPluginProperties(dynamic pluginManager, PedalStatus instance, DIY_FFB_Pedal Name)
        {
            PropertyInfo[] properties = instance.GetType().GetProperties();

            foreach (PropertyInfo prop in properties)
            {
                if (prop.PropertyType.IsArray)
                {
                    Array arrayValue = (Array)prop.GetValue(this);

                    if (arrayValue != null && arrayValue.Length == 3)
                    {
                        for (int i = 0; i < 3; i++)
                        {
                            string tmp = $"PedalStatus.{PedalConstStrings.PedalID[i]}.{prop.Name}"; // e.g. PedalStatus.Brake.PedalForceInKg

                            object itemValue = arrayValue.GetValue(i);
                            pluginManager.AddProperty(tmp, Name.GetType(), itemValue);
                        }
                    }
                }
            }
        }
    }
    
    
}

   
