using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace DiyFfbPedal.UIFunction
{
    public partial class PedalFirmwareWindow : Window
    {
        private static readonly string[] PedalBrushKeys = { "ClutchBrush", "BrakeBrush", "ThrottleBrush" };

        public PedalFirmwareWindow(DIY_FFB_Pedal plugin, int pedalIndex, string pedalName, Action<string> onBootloaderRequested)
        {
            InitializeComponent();

            Title = $"{pedalName} Firmware";
            TxtTitle.Text = $"{pedalName} Firmware";
            if (pedalIndex >= 0 && pedalIndex < PedalBrushKeys.Length &&
                TryFindResource(PedalBrushKeys[pedalIndex]) is Brush accentBrush)
            {
                TxtTitle.Foreground = accentBrush;
            }
            TxtPluginVersion.Text = string.IsNullOrEmpty(Constants.pluginVersion) ? "-" : Constants.pluginVersion;

            var calc = plugin?._calculations;
            if (calc != null)
            {
                calc.IsOtaUploadFromPlatformIO = false;
            }
            if (calc?.PedalFirmwareVersion != null && pedalIndex >= 0 && pedalIndex <= 2)
            {
                int a = calc.PedalFirmwareVersion[pedalIndex, 0];
                int b = calc.PedalFirmwareVersion[pedalIndex, 1];
                int c = calc.PedalFirmwareVersion[pedalIndex, 2];
                if (c != 0)
                {
                    TxtCurrentVersion.Text = FirmwareVersionCheck.Format(a, b, c);
                    if (FirmwareVersionCheck.IsOlder(a, b, c))
                    {
                        TxtStatus.Text = "Update available";
                        TxtStatus.Foreground = new SolidColorBrush(Color.FromRgb(251, 191, 36));
                        BadgeStatus.Background = new SolidColorBrush(Color.FromRgb(69, 44, 15));
                        BadgeStatus.BorderBrush = new SolidColorBrush(Color.FromRgb(217, 119, 6));
                    }
                    else
                    {
                        TxtStatus.Text = "Up to date";
                        TxtStatus.Foreground = new SolidColorBrush(Color.FromRgb(74, 222, 128));
                        BadgeStatus.Background = new SolidColorBrush(Color.FromRgb(22, 58, 42));
                        BadgeStatus.BorderBrush = new SolidColorBrush(Color.FromRgb(34, 197, 94));
                    }
                }
            }

            if (plugin != null)
            {
                var usbFlasher = new FirmwareFlasherWindow(plugin)
                {
                    BootloaderRequested = () => onBootloaderRequested?.Invoke("bootloader")
                };
                HostUsbFlash.Content = DetachContentWithResources(usbFlasher);

                var otaFlasher = new OtaFlasherWindow(plugin, (byte)pedalIndex);
                HostOtaFlash.Content = DetachContentWithResources(otaFlasher);
            }
        }

        private static object DetachContentWithResources(Window source)
        {
            object content = source.Content;
            source.Content = null;

            if (content is FrameworkElement fe && source.Resources != null)
            {
                var merged = new ResourceDictionary();
                foreach (ResourceDictionary dict in source.Resources.MergedDictionaries)
                {
                    merged.MergedDictionaries.Add(dict);
                }
                foreach (object key in source.Resources.Keys)
                {
                    merged[key] = source.Resources[key];
                }
                fe.Resources.MergedDictionaries.Insert(0, merged);
            }

            return content;
        }

        private void Window_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                Close();
            }
        }
    }
}
