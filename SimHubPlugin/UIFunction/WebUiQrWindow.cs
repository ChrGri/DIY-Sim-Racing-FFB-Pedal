using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DiyFfbPedal.UIFunction
{
    /// <summary>
    /// Popup dialog showing a scannable QR code for the mDNS WebUI URL
    /// and an "Open in Browser" button for the local machine.
    /// </summary>
    public class WebUiQrWindow : Window
    {
        public WebUiQrWindow(string mdnsUrl, string localUrl)
        {
            Title = "Open WebUI";
            Width = 340;
            Height = 430;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = new SolidColorBrush(Color.FromRgb(0x17, 0x1C, 0x26));
            Foreground = Brushes.White;

            var root = new StackPanel
            {
                Margin = new Thickness(20),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            root.Children.Add(new TextBlock
            {
                Text = "Scan QR Code on Mobile",
                FontSize = 16,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 12)
            });

            var qrBorder = new Border
            {
                Background = Brushes.White,
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12),
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 12)
            };

            BitmapSource qrBitmap = SimpleQrCode.RenderBitmap(mdnsUrl, 210);
            var qrImage = new Image
            {
                Source = qrBitmap,
                Width = 210,
                Height = 210,
                Stretch = Stretch.Uniform
            };
            RenderOptions.SetBitmapScalingMode(qrImage, BitmapScalingMode.NearestNeighbor);
            qrBorder.Child = qrImage;
            root.Children.Add(qrBorder);

            root.Children.Add(new TextBlock
            {
                Text = mdnsUrl,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 13,
                Foreground = new SolidColorBrush(Color.FromRgb(0x60, 0xA5, 0xFA)),
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 4)
            });

            root.Children.Add(new TextBlock
            {
                Text = "Local: " + localUrl,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromRgb(0x8B, 0x9B, 0xB4)),
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 16)
            });

            var openBtn = new Button
            {
                Content = "Open in Browser",
                Height = 36,
                MinWidth = 170,
                Padding = new Thickness(18, 6, 18, 6),
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Background = new SolidColorBrush(Color.FromRgb(0x3B, 0x82, 0xF6)),
                Foreground = Brushes.White,
                BorderThickness = new Thickness(0),
                Cursor = System.Windows.Input.Cursors.Hand,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            openBtn.Click += (s, e) =>
            {
                try
                {
                    Process.Start(new ProcessStartInfo(localUrl) { UseShellExecute = true });
                    Close();
                }
                catch (Exception ex)
                {
                    MessageBox.Show("Could not open WebUI: " + ex.Message, "Open WebUI", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            };
            root.Children.Add(openBtn);

            Content = root;
        }
    }

    /// <summary>
    /// Minimal ISO/IEC 18004 Byte-mode QR code encoder (Versions 1-4, single RS block).
    /// </summary>
    internal static class SimpleQrCode
    {
        private struct VersionSpec
        {
            public int Version;
            public int Size;
            public int DataBytes;
            public int EccBytes;
            public int EcBits; // 01=L, 00=M
            public int AlignCenter;
        }

        private static readonly VersionSpec[] Specs = new[]
        {
            new VersionSpec { Version = 1, Size = 21, DataBytes = 16, EccBytes = 10, EcBits = 0, AlignCenter = 0 },   // V1-M
            new VersionSpec { Version = 2, Size = 25, DataBytes = 28, EccBytes = 16, EcBits = 0, AlignCenter = 18 },  // V2-M
            new VersionSpec { Version = 3, Size = 29, DataBytes = 44, EccBytes = 26, EcBits = 0, AlignCenter = 22 },  // V3-M
            new VersionSpec { Version = 4, Size = 33, DataBytes = 80, EccBytes = 20, EcBits = 1, AlignCenter = 26 },  // V4-L
        };

        public static BitmapSource RenderBitmap(string text, int targetPixels)
        {
            bool[,] modules = Encode(text ?? "");
            int n = modules.GetLength(0);
            int quiet = 2;
            int total = n + quiet * 2;
            int scale = Math.Max(1, targetPixels / total);
            int pxSize = total * scale;

            byte[] pixels = new byte[pxSize * pxSize];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = 255;

            for (int r = 0; r < n; r++)
            {
                for (int c = 0; c < n; c++)
                {
                    if (!modules[r, c]) continue;
                    int y0 = (r + quiet) * scale;
                    int x0 = (c + quiet) * scale;
                    for (int dy = 0; dy < scale; dy++)
                    {
                        int rowOffset = (y0 + dy) * pxSize + x0;
                        for (int dx = 0; dx < scale; dx++)
                        {
                            pixels[rowOffset + dx] = 0;
                        }
                    }
                }
            }

            var wb = new WriteableBitmap(pxSize, pxSize, 96, 96, PixelFormats.Gray8, null);
            wb.WritePixels(new Int32Rect(0, 0, pxSize, pxSize), pixels, pxSize, 0);
            wb.Freeze();
            return wb;
        }

        private static bool[,] Encode(string text)
        {
            byte[] utf8 = Encoding.UTF8.GetBytes(text);
            VersionSpec spec = Specs[Specs.Length - 1];
            foreach (var s in Specs)
            {
                if (utf8.Length + 2 <= s.DataBytes)
                {
                    spec = s;
                    break;
                }
            }

            int maxPayload = spec.DataBytes - 2;
            int len = Math.Min(utf8.Length, maxPayload);

            // Build bit stream
            var bits = new List<int>(spec.DataBytes * 8);
            AddBits(bits, 0x4, 4);        // Byte mode
            AddBits(bits, len, 8);        // Char count (8 bits for V1-V9)
            for (int i = 0; i < len; i++) AddBits(bits, utf8[i], 8);
            AddBits(bits, 0, Math.Min(4, spec.DataBytes * 8 - bits.Count));
            while (bits.Count % 8 != 0) bits.Add(0);

            byte[] data = new byte[spec.DataBytes];
            int byteIdx = 0;
            for (int i = 0; i < bits.Count; i += 8)
            {
                byte b = 0;
                for (int j = 0; j < 8; j++) b = (byte)((b << 1) | bits[i + j]);
                data[byteIdx++] = b;
            }
            for (int pad = 0; byteIdx < spec.DataBytes; pad++)
            {
                data[byteIdx++] = (pad % 2 == 0) ? (byte)0xEC : (byte)0x11;
            }

            byte[] ecc = ComputeReedSolomon(data, spec.EccBytes);
            byte[] allCodewords = new byte[data.Length + ecc.Length];
            Array.Copy(data, 0, allCodewords, 0, data.Length);
            Array.Copy(ecc, 0, allCodewords, data.Length, ecc.Length);

            int size = spec.Size;
            bool[,] isFunc = new bool[size, size];
            bool[,] mod = new bool[size, size];

            PlaceFinder(mod, isFunc, 0, 0);
            PlaceFinder(mod, isFunc, 0, size - 7);
            PlaceFinder(mod, isFunc, size - 7, 0);
            PlaceTiming(mod, isFunc, size);
            if (spec.AlignCenter > 0) PlaceAlignment(mod, isFunc, spec.AlignCenter, spec.AlignCenter);
            ReserveFormatAndDarkModule(mod, isFunc, size);
            PlaceDataBits(mod, isFunc, size, allCodewords);

            int bestMask = 0;
            int bestPenalty = int.MaxValue;
            bool[,] best = null;
            for (int m = 0; m < 8; m++)
            {
                bool[,] cand = (bool[,])mod.Clone();
                ApplyMask(cand, isFunc, size, m);
                PlaceFormatInfo(cand, size, spec.EcBits, m);
                int pen = ComputePenalty(cand, size);
                if (pen < bestPenalty)
                {
                    bestPenalty = pen;
                    bestMask = m;
                    best = cand;
                }
            }
            return best;
        }

        private static void AddBits(List<int> bits, int val, int count)
        {
            for (int i = count - 1; i >= 0; i--) bits.Add((val >> i) & 1);
        }

        private static byte[] ComputeReedSolomon(byte[] data, int eccLen)
        {
            byte[] gen = new byte[eccLen];
            gen[eccLen - 1] = 1;
            int root = 1;
            for (int i = 0; i < eccLen; i++)
            {
                for (int j = 0; j < eccLen; j++)
                {
                    gen[j] = GfMul(gen[j], root);
                    if (j + 1 < eccLen) gen[j] ^= gen[j + 1];
                }
                root = GfMul(root, 2);
            }

            byte[] rem = new byte[eccLen];
            for (int i = 0; i < data.Length; i++)
            {
                byte factor = (byte)(data[i] ^ rem[0]);
                Array.Copy(rem, 1, rem, 0, eccLen - 1);
                rem[eccLen - 1] = 0;
                for (int j = 0; j < eccLen; j++)
                {
                    rem[j] ^= GfMul(gen[j], factor);
                }
            }
            return rem;
        }

        private static byte GfMul(int x, int y)
        {
            int z = 0;
            for (int i = 7; i >= 0; i--)
            {
                z = (z << 1) ^ ((z >> 7) * 0x11D);
                if (((y >> i) & 1) != 0) z ^= x;
            }
            return (byte)z;
        }

        private static void PlaceFinder(bool[,] mod, bool[,] isFunc, int r0, int c0)
        {
            int size = mod.GetLength(0);
            for (int dr = -1; dr <= 7; dr++)
            {
                for (int dc = -1; dc <= 7; dc++)
                {
                    int r = r0 + dr, c = c0 + dc;
                    if (r < 0 || r >= size || c < 0 || c >= size) continue;
                    isFunc[r, c] = true;
                    int d = Math.Max(Math.Abs(dr - 3), Math.Abs(dc - 3));
                    mod[r, c] = (dr >= 0 && dr <= 6 && dc >= 0 && dc <= 6) && (d == 0 || d == 1 || d == 3);
                }
            }
        }

        private static void PlaceTiming(bool[,] mod, bool[,] isFunc, int size)
        {
            for (int i = 8; i < size - 8; i++)
            {
                bool dark = (i % 2 == 0);
                isFunc[6, i] = true; mod[6, i] = dark;
                isFunc[i, 6] = true; mod[i, 6] = dark;
            }
        }

        private static void PlaceAlignment(bool[,] mod, bool[,] isFunc, int cr, int cc)
        {
            for (int dr = -2; dr <= 2; dr++)
            {
                for (int dc = -2; dc <= 2; dc++)
                {
                    int r = cr + dr, c = cc + dc;
                    isFunc[r, c] = true;
                    int d = Math.Max(Math.Abs(dr), Math.Abs(dc));
                    mod[r, c] = (d == 0 || d == 2);
                }
            }
        }

        private static void ReserveFormatAndDarkModule(bool[,] mod, bool[,] isFunc, int size)
        {
            for (int i = 0; i <= 8; i++)
            {
                isFunc[8, i] = true;
                isFunc[i, 8] = true;
            }
            for (int i = size - 8; i < size; i++) isFunc[8, i] = true;
            for (int i = size - 7; i < size; i++) isFunc[i, 8] = true;
            isFunc[size - 8, 8] = true;
            mod[size - 8, 8] = true;
        }

        private static void PlaceDataBits(bool[,] mod, bool[,] isFunc, int size, byte[] codewords)
        {
            int bitIdx = 0;
            int totalBits = codewords.Length * 8;
            bool up = true;
            for (int col = size - 1; col >= 1; col -= 2)
            {
                if (col == 6) col = 5;
                for (int i = 0; i < size; i++)
                {
                    int r = up ? (size - 1 - i) : i;
                    for (int dc = 0; dc < 2; dc++)
                    {
                        int c = col - dc;
                        if (isFunc[r, c]) continue;
                        if (bitIdx < totalBits)
                        {
                            int b = (codewords[bitIdx >> 3] >> (7 - (bitIdx & 7))) & 1;
                            mod[r, c] = (b == 1);
                            bitIdx++;
                        }
                    }
                }
                up = !up;
            }
        }

        private static void ApplyMask(bool[,] mod, bool[,] isFunc, int size, int mask)
        {
            for (int r = 0; r < size; r++)
            {
                for (int c = 0; c < size; c++)
                {
                    if (isFunc[r, c]) continue;
                    bool inv = false;
                    switch (mask)
                    {
                        case 0: inv = ((r + c) % 2) == 0; break;
                        case 1: inv = (r % 2) == 0; break;
                        case 2: inv = (c % 3) == 0; break;
                        case 3: inv = ((r + c) % 3) == 0; break;
                        case 4: inv = ((r / 2 + c / 3) % 2) == 0; break;
                        case 5: inv = ((r * c) % 2 + (r * c) % 3) == 0; break;
                        case 6: inv = (((r * c) % 2 + (r * c) % 3) % 2) == 0; break;
                        case 7: inv = (((r + c) % 2 + (r * c) % 3) % 2) == 0; break;
                    }
                    if (inv) mod[r, c] = !mod[r, c];
                }
            }
        }

        private static void PlaceFormatInfo(bool[,] mod, int size, int ecBits, int mask)
        {
            int data = (ecBits << 3) | mask;
            int rem = data;
            for (int i = 0; i < 10; i++) rem = (rem << 1) ^ (((rem >> 9) & 1) * 0x537);
            int bits = ((data << 10) | rem) ^ 0x5412;

            for (int i = 0; i <= 5; i++) mod[8, i] = ((bits >> i) & 1) != 0;
            mod[8, 7] = ((bits >> 6) & 1) != 0;
            mod[8, 8] = ((bits >> 7) & 1) != 0;
            mod[7, 8] = ((bits >> 8) & 1) != 0;
            for (int i = 9; i < 15; i++) mod[14 - i, 8] = ((bits >> i) & 1) != 0;

            for (int i = 0; i < 8; i++) mod[8, size - 1 - i] = ((bits >> i) & 1) != 0;
            for (int i = 8; i < 15; i++) mod[size - 15 + i, 8] = ((bits >> i) & 1) != 0;
        }

        private static int ComputePenalty(bool[,] mod, int size)
        {
            int penalty = 0;
            for (int r = 0; r < size; r++)
            {
                int run = 1;
                for (int c = 1; c < size; c++)
                {
                    if (mod[r, c] == mod[r, c - 1]) { run++; if (run == 5) penalty += 3; else if (run > 5) penalty++; }
                    else run = 1;
                }
            }
            for (int c = 0; c < size; c++)
            {
                int run = 1;
                for (int r = 1; r < size; r++)
                {
                    if (mod[r, c] == mod[r - 1, c]) { run++; if (run == 5) penalty += 3; else if (run > 5) penalty++; }
                    else run = 1;
                }
            }
            return penalty;
        }
    }
}
