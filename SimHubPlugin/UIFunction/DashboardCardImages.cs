using System;
using System.Collections.Generic;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DiyFfbPedal.UIFunction
{
    // Pictures on the left of the HOME cards (Images/DashboardCards/card_<name>_<on|off>.png):
    // bridge = ESP32-S3 board with radio waves, pedals = pedal set with the card's pedal
    // highlighted. "on" glows in the device colour (connected); not connected: card_bridge_off
    // or, for all pedals, card_pedal_off (no pedal highlighted).
    internal static class DashboardCardImages
    {
        private static readonly Dictionary<string, ImageSource> Cache = new Dictionary<string, ImageSource>();

        public static ImageSource Get(string name, bool lit)
        {
            // pedals share one picture when not connected (no pedal highlighted)
            string key = lit ? "card_" + name + "_on"
                       : (name == "bridge" ? "card_bridge_off" : "card_pedal_off");
            ImageSource image;
            if (Cache.TryGetValue(key, out image)) return image;
            try
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.UriSource = new Uri("pack://application:,,,/DiyFfbPedal;component/Images/DashboardCards/" + key + ".png", UriKind.Absolute);
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.EndInit();
                bitmap.Freeze();
                image = bitmap;
            }
            catch (Exception ex)
            {
                SimHub.Logging.Current.Warn("Dashboard card image " + key + ": " + ex.Message);
                image = null;
            }
            Cache[key] = image;
            return image;
        }
    }
}
