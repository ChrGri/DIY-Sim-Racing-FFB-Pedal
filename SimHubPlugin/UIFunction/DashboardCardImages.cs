using System;
using System.Collections.Generic;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DiyFfbPedal.UIFunction
{
    // Pictures on the left of the HOME cards (Images/DashboardCards/card_<name>_<on|off>.png):
    // bridge = ESP32-S3 board with radio waves, pedals = pedal set with the card's pedal
    // highlighted. "on" glows in the device colour (connected), "off" without glow.
    internal static class DashboardCardImages
    {
        private static readonly Dictionary<string, ImageSource> Cache = new Dictionary<string, ImageSource>();

        public static ImageSource Get(string name, bool lit)
        {
            string key = "card_" + name + (lit ? "_on" : "_off");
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
