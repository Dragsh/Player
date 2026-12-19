using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Task_4.Services
{
    /// <summary>
    /// Извлекает доминирующий насыщенный цвет из обложки альбома для Dynamic Accent.
    /// Для монохромных/ахроматических обложек возвращает null (откат к базовому акценту темы).
    /// </summary>
    public static class CoverColorExtractor
    {
        private const int SampleDecodeWidth = 48;
        private const int HueBinCount = 24;
        private const byte MinAlpha = 128;
        private const double MinSaturation = 0.16;
        private const int MinChromaDelta = 26;
        private const double MinLightness = 0.08;
        private const double MaxLightness = 0.93;
        private const double MinChromaticPixelRatio = 0.03;

        /// <summary>
        /// Декодирует изображение с уменьшением до миниатюры и извлекает доминирующий цвет (потокобезопасно, вне UI).
        /// </summary>
        public static Color? ExtractDominantColor(byte[] imageBytes)
        {
            if (imageBytes == null || imageBytes.Length < 4)
                return null;

            try
            {
                using (var stream = new MemoryStream(imageBytes))
                {
                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.DecodePixelWidth = SampleDecodeWidth;
                    bitmap.StreamSource = stream;
                    bitmap.EndInit();
                    bitmap.Freeze();
                    return ExtractDominantColor(bitmap);
                }
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Извлекает доминирующий цвет из уже декодированного BitmapSource.
        /// </summary>
        public static Color? ExtractDominantColor(BitmapSource source)
        {
            if (source == null || source.PixelWidth <= 0 || source.PixelHeight <= 0)
                return null;

            try
            {
                BitmapSource target = source;
                if (source.PixelWidth > SampleDecodeWidth * 2 || source.PixelHeight > SampleDecodeWidth * 2)
                {
                    double scale = Math.Min(
                        (double)SampleDecodeWidth / source.PixelWidth,
                        (double)SampleDecodeWidth / source.PixelHeight);
                    var transformed = new TransformedBitmap(source, new ScaleTransform(scale, scale));
                    transformed.Freeze();
                    target = transformed;
                }

                BitmapSource bgraSource = target.Format == PixelFormats.Bgra32
                    ? target
                    : new FormatConvertedBitmap(target, PixelFormats.Bgra32, null, 0);

                int width = bgraSource.PixelWidth;
                int height = bgraSource.PixelHeight;
                if (width <= 0 || height <= 0)
                    return null;

                int stride = width * 4;
                byte[] pixels = new byte[stride * height];
                bgraSource.CopyPixels(pixels, stride, 0);
                return ExtractDominantColorFromBgra32(pixels, width, height);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Чистая обработка буфера пикселей BGRA32 без зависимостей от файлов и WPF UI.
        /// </summary>
        public static Color? ExtractDominantColorFromBgra32(byte[] bgraPixels, int width, int height)
        {
            if (bgraPixels == null || width <= 0 || height <= 0)
                return null;

            int pixelCount = Math.Min(width * height, bgraPixels.Length / 4);
            if (pixelCount <= 0)
                return null;

            double[] binWeight = new double[HueBinCount];
            double[] binSumR = new double[HueBinCount];
            double[] binSumG = new double[HueBinCount];
            double[] binSumB = new double[HueBinCount];

            int opaquePixels = 0;
            int chromaticPixels = 0;

            for (int i = 0; i < pixelCount; i++)
            {
                int offset = i * 4;
                byte b = bgraPixels[offset];
                byte g = bgraPixels[offset + 1];
                byte r = bgraPixels[offset + 2];
                byte a = bgraPixels[offset + 3];

                if (a < MinAlpha)
                    continue;

                opaquePixels++;

                int max = Math.Max(r, Math.Max(g, b));
                int min = Math.Min(r, Math.Min(g, b));
                if (max - min < MinChromaDelta)
                    continue;

                RgbToHsl(r, g, b, out double h, out double s, out double l);
                if (s < MinSaturation || l < MinLightness || l > MaxLightness)
                    continue;

                chromaticPixels++;

                // Предпочитаем насыщенные средне-яркие цвета и учитываем их долю на обложке.
                double lightnessPreference = Math.Max(0.25, 1.0 - Math.Abs(l - 0.50) * 1.1);
                double weight = (0.30 + 0.70 * s * s) * lightnessPreference;

                int bin = (int)(h / (360.0 / HueBinCount)) % HueBinCount;
                if (bin < 0) bin += HueBinCount;

                binWeight[bin] += weight;
                binSumR[bin] += r * weight;
                binSumG[bin] += g * weight;
                binSumB[bin] += b * weight;
            }

            if (opaquePixels == 0 || chromaticPixels == 0)
                return null;

            if ((double)chromaticPixels / opaquePixels < MinChromaticPixelRatio)
                return null;

            // Ищем пик оттенка с окном в 3 смежных сектора (45°), чтобы цвета на границе сектора не дробились.
            int bestCenterBin = -1;
            double bestWindowWeight = 0.0;

            for (int i = 0; i < HueBinCount; i++)
            {
                int prev = (i + HueBinCount - 1) % HueBinCount;
                int next = (i + 1) % HueBinCount;
                double windowWeight = binWeight[prev] * 0.5 + binWeight[i] + binWeight[next] * 0.5;
                if (windowWeight > bestWindowWeight)
                {
                    bestWindowWeight = windowWeight;
                    bestCenterBin = i;
                }
            }

            if (bestCenterBin < 0 || bestWindowWeight <= 0.0)
                return null;

            int prevBin = (bestCenterBin + HueBinCount - 1) % HueBinCount;
            int nextBin = (bestCenterBin + 1) % HueBinCount;

            double totalWeight = binWeight[bestCenterBin] + binWeight[prevBin] * 0.35 + binWeight[nextBin] * 0.35;
            if (totalWeight <= 0.0)
                return null;

            double avgR = (binSumR[bestCenterBin] + binSumR[prevBin] * 0.35 + binSumR[nextBin] * 0.35) / totalWeight;
            double avgG = (binSumG[bestCenterBin] + binSumG[prevBin] * 0.35 + binSumG[nextBin] * 0.35) / totalWeight;
            double avgB = (binSumB[bestCenterBin] + binSumB[prevBin] * 0.35 + binSumB[nextBin] * 0.35) / totalWeight;

            return Color.FromRgb(ClampByte(avgR), ClampByte(avgG), ClampByte(avgB));
        }

        internal static void RgbToHsl(byte rByte, byte gByte, byte bByte, out double h, out double s, out double l)
        {
            double r = rByte / 255.0;
            double g = gByte / 255.0;
            double b = bByte / 255.0;

            double max = Math.Max(r, Math.Max(g, b));
            double min = Math.Min(r, Math.Min(g, b));
            double delta = max - min;

            l = (max + min) * 0.5;

            if (delta <= 1e-6)
            {
                h = 0.0;
                s = 0.0;
                return;
            }

            s = l > 0.5
                ? delta / (2.0 - max - min)
                : delta / (max + min);

            if (max == r)
                h = 60.0 * (((g - b) / delta) % 6.0);
            else if (max == g)
                h = 60.0 * (((b - r) / delta) + 2.0);
            else
                h = 60.0 * (((r - g) / delta) + 4.0);

            if (h < 0.0)
                h += 360.0;
        }

        internal static Color HslToRgb(double h, double s, double l)
        {
            double hue = ((h % 360.0) + 360.0) % 360.0;
            double sat = Clamp01(s);
            double lit = Clamp01(l);

            double c = (1.0 - Math.Abs(2.0 * lit - 1.0)) * sat;
            double x = c * (1.0 - Math.Abs(((hue / 60.0) % 2.0) - 1.0));
            double m = lit - c * 0.5;

            double rPrime, gPrime, bPrime;
            if (hue < 60.0) { rPrime = c; gPrime = x; bPrime = 0; }
            else if (hue < 120.0) { rPrime = x; gPrime = c; bPrime = 0; }
            else if (hue < 180.0) { rPrime = 0; gPrime = c; bPrime = x; }
            else if (hue < 240.0) { rPrime = 0; gPrime = x; bPrime = c; }
            else if (hue < 300.0) { rPrime = x; gPrime = 0; bPrime = c; }
            else { rPrime = c; gPrime = 0; bPrime = x; }

            return Color.FromRgb(
                ClampByte((rPrime + m) * 255.0),
                ClampByte((gPrime + m) * 255.0),
                ClampByte((bPrime + m) * 255.0));
        }

        private static double Clamp01(double value) =>
            value < 0.0 ? 0.0 : (value > 1.0 ? 1.0 : value);

        private static byte ClampByte(double value)
        {
            if (value <= 0.0) return 0;
            if (value >= 255.0) return 255;
            return (byte)Math.Round(value);
        }
    }
}
