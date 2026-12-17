using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Windows;
using Microsoft.Win32;

namespace DiyFfbPedal.UIFunction
{
    public partial class BridgeFlasherWindow : Window
    {
        private const string BridgeBoardFolder = "BridgeESP32S3";
        private const string BridgePcbaV2Folder = "BridgeESP32S3_PCBA_V2";
        private const string BridgeNvsSizeHex = "0x6000";

        private readonly DIY_FFB_Pedal _plugin;
        private readonly EspFlasher _flasher;

        public BridgeFlasherWindow(DIY_FFB_Pedal plugin)
        {
            InitializeComponent();
            _plugin = plugin;
            _flasher = new EspFlasher();

            _flasher.OnOutputReceived += (s, msg) =>
            {
                Dispatcher.Invoke(() =>
                {
                    TxtLog.AppendText(msg + Environment.NewLine);
                    TxtLog.ScrollToEnd();
                });
            };

            RefreshPorts();
            PopulateFirmwareDropdown();
        }

        private void PopulateFirmwareDropdown()
        {
            var firmwareOptions = new Dictionary<string, string>
            {
                { "Bridge ESP32-S3 DevKit (ESP-IDF)", BridgeBoardFolder },
                { "Bridge pcbaV2.x-as-Bridge (ESP32-S3FH4R2)", BridgePcbaV2Folder },
                { "Custom Local Firmware...", "CUSTOM_LOCAL" }
            };

            CboFirmware.ItemsSource = firmwareOptions;
            CboFirmware.SelectedIndex = 0;
        }

        private void CboComPorts_DropDownOpened(object sender, EventArgs e) => RefreshPorts();

        private void RefreshPorts()
        {
            string previousPort = SelectedPort;
            CboComPorts.Items.Clear();

            foreach (var port in ComPortHelper.GetPresentPorts(forceRefresh: true))
            {
                var item = new System.Windows.Controls.ComboBoxItem
                {
                    Content = ComPortHelper.DisplayName(port),
                    Tag = port.ComPortName
                };
                CboComPorts.Items.Add(item);
                if (string.Equals(port.ComPortName, previousPort, StringComparison.OrdinalIgnoreCase))
                {
                    CboComPorts.SelectedItem = item;
                }
            }
            if (CboComPorts.SelectedItem == null && CboComPorts.Items.Count > 0)
            {
                CboComPorts.SelectedIndex = 0;
            }
        }

        private string SelectedPort => (CboComPorts.SelectedItem as System.Windows.Controls.ComboBoxItem)?.Tag as string;

        private string ExtractFirmwareResource(string boardFolder, string fileName)
        {
            string resourceName = $"DiyFfbPedal.Resources.Firmware.{boardFolder}.{fileName}";
            string tempDir = Path.Combine(Path.GetTempPath(), "SimHub_DIY_Bridge_Flasher", boardFolder);
            Directory.CreateDirectory(tempDir);

            string outPath = Path.Combine(tempDir, fileName);
            var assembly = Assembly.GetExecutingAssembly();
            using (Stream stream = assembly.GetManifestResourceStream(resourceName))
            {
                if (stream == null)
                {
                    throw new FileNotFoundException($"Could not find embedded resource: {resourceName}. Please rebuild with BridgeESP32S3 firmware.");
                }

                using (FileStream fs = new FileStream(outPath, FileMode.Create, FileAccess.Write))
                {
                    stream.CopyTo(fs);
                }
            }

            return outPath;
        }

        private void CboFirmware_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            if (PnlCustomFile == null) return;

            PnlCustomFile.Visibility = (CboFirmware.SelectedValue != null && CboFirmware.SelectedValue.ToString() == "CUSTOM_LOCAL")
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        private void BtnBrowse_Click(object sender, RoutedEventArgs e)
        {
            OpenFileDialog ofd = new OpenFileDialog
            {
                Filter = "Firmware File (*.bin)|*.bin|All Files (*.*)|*.*",
                Title = "Select Bridge firmware .bin"
            };

            if (ofd.ShowDialog() == true)
            {
                TxtBinPath.Text = ofd.FileName;
            }
        }

        private async void BtnFlash_Click(object sender, RoutedEventArgs e)
        {
            if (CboComPorts.SelectedItem == null || CboFirmware.SelectedItem == null)
            {
                MessageBox.Show("Please select a COM port and Firmware source.");
                return;
            }

            string port = SelectedPort;
            string selectedSource = CboFirmware.SelectedValue.ToString();

            if (selectedSource == "CUSTOM_LOCAL" && string.IsNullOrWhiteSpace(TxtBinPath.Text))
            {
                MessageBox.Show("Please browse and select your custom Bridge .bin file.");
                return;
            }

            ForceDisconnectBridgeSerial(port);

            BtnFlash.IsEnabled = false;
            BtnEraseEeprom.IsEnabled = false;
            TxtLog.Clear();
            TxtLog.AppendText(selectedSource == "CUSTOM_LOCAL"
                ? "Preparing to flash local ESP-IDF Bridge files...\n"
                : $"Preparing to flash {selectedSource} (ESP-IDF)...\n");

            try
            {
                string bootloaderPath, partitionsPath, firmwarePath;

                if (selectedSource == "CUSTOM_LOCAL")
                {
                    firmwarePath = TxtBinPath.Text;
                    string directory = Path.GetDirectoryName(firmwarePath);

                    bootloaderPath = Path.Combine(directory, "bootloader.bin");
                    partitionsPath = Path.Combine(directory, "partitions.bin");

                    // Also support raw ESP-IDF build/ layout (bootloader/bootloader.bin, partition_table/partition-table.bin)
                    if (!File.Exists(bootloaderPath))
                        bootloaderPath = Path.Combine(directory, "bootloader", "bootloader.bin");
                    if (!File.Exists(partitionsPath))
                        partitionsPath = Path.Combine(directory, "partition_table", "partition-table.bin");

                    if (!File.Exists(bootloaderPath) || !File.Exists(partitionsPath))
                    {
                        MessageBox.Show("Missing files! Ensure 'bootloader.bin' and 'partitions.bin' (or ESP-IDF 'bootloader/' and 'partition_table/' subfolders) are alongside your selected firmware .bin.", "Files Missing", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                }
                else
                {
                    bootloaderPath = ExtractFirmwareResource(selectedSource, "bootloader.bin");
                    partitionsPath = ExtractFirmwareResource(selectedSource, "partitions.bin");
                    firmwarePath = ExtractFirmwareResource(selectedSource, "firmware.bin");
                }

                bool success = await _flasher.FlashEspIdfFirmwareAsync(port, bootloaderPath, partitionsPath, firmwarePath);
                if (success)
                {
                    MessageBox.Show("Bridge firmware updated successfully! Press RST if needed to exit download mode.", "Success", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else
                {
                    MessageBox.Show("Bridge flashing failed. Check the log for details.", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error preparing Bridge firmware: {ex.Message}", "File Error", MessageBoxButton.OK, MessageBoxImage.Error);
                TxtLog.AppendText($"\nERROR: {ex.Message}\n");
            }
            finally
            {
                BtnFlash.IsEnabled = true;
                BtnEraseEeprom.IsEnabled = true;
            }
        }

        private void ForceDisconnectBridgeSerial(string targetPort)
        {
            if (_plugin != null && _plugin.ESPsync_serialPort.IsOpen &&
                _plugin.ESPsync_serialPort.PortName.Equals(targetPort, StringComparison.OrdinalIgnoreCase))
            {
                try { _plugin.ESPsync_serialPort.Close(); } catch { }
            }
        }

        private async void BtnEraseEeprom_Click(object sender, RoutedEventArgs e)
        {
            if (CboComPorts.SelectedItem == null)
            {
                MessageBox.Show("Please select a COM port.");
                return;
            }

            string port = SelectedPort;
            ForceDisconnectBridgeSerial(port);

            BtnFlash.IsEnabled = false;
            BtnEraseEeprom.IsEnabled = false;
            TxtLog.Clear();
            TxtLog.AppendText($"Starting Bridge NVS / EEPROM erase (0x9000, size {BridgeNvsSizeHex}) on {port}...\n");

            try
            {
                bool success = await _flasher.EraseEepromAsync(port, BridgeNvsSizeHex);
                if (success)
                {
                    MessageBox.Show("Bridge EEPROM / NVS erased successfully! All pairing and Wi-Fi channel data cleared.", "Success", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else
                {
                    MessageBox.Show("Bridge EEPROM erase failed. Check the log for details.", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error during Bridge EEPROM erase: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                TxtLog.AppendText($"\nERROR: {ex.Message}\n");
            }
            finally
            {
                BtnFlash.IsEnabled = true;
                BtnEraseEeprom.IsEnabled = true;
            }
        }
    }
}
