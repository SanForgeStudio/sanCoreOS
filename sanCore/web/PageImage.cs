/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Drawing;
using System.IO;
using Cosmos.Kernel.System.Graphics;

namespace sanCore.web
{
    /// <summary>A picture on a page: PNG or JPEG.</summary>
    public sealed class PageImage
    {
        private const int MostPixels = 12_000_000;

        private readonly int[] pixels; // alpha, red, green, blue

        private int[] scaled;
        private Size scaledSize;
        private Color scaledBehind;

        private PageImage(int[] pixels, int width, int height)
        {
            this.pixels = pixels;
            Width = width;
            Height = height;
        }

        public int Width { get; }
        public int Height { get; }

        /// <summary>Reads a picture and shrinks it when it is wider than the page. Slow, so not for the main thread.</summary>
        public static PageImage Read(byte[] data, int widest)
        {
            if (IsJpeg(data))
            {
                JpegDecoder jpeg = new JpegDecoder(data, MostPixels);
                return new PageImage(jpeg.Decode(), jpeg.Width, jpeg.Height).ShrinkTo(widest);
            }

            if (IsPng(data))
            {
                PngDecoder png = new PngDecoder(data, MostPixels);
                return new PageImage(png.Decode(), png.Width, png.Height).ShrinkTo(widest);
            }

            throw new InvalidDataException("Only PNG and JPEG pictures can be shown");
        }

        public static bool CanRead(byte[] data) => IsJpeg(data) || IsPng(data);

        public void Draw(Canvas canvas, int x, int y, int width, int height, Color behind)
        {
            Size size = new Size(width, height);
            if (scaled == null || size != scaledSize || behind != scaledBehind)
            {
                scaled = Scale(width, height, behind);
                scaledSize = size;
                scaledBehind = behind;
            }

            canvas.DrawArray(scaled, x, y, width, height);
        }

        private PageImage ShrinkTo(int widest)
        {
            if (Width <= widest)
            {
                return this;
            }

            int height = Math.Max(1, (int)((long)Height * widest / Width));
            return new PageImage(Scale(widest, height, null), widest, height);
        }

        /// <summary>Averages all pixels that end up in one, which keeps small pictures smooth.</summary>
        private int[] Scale(int width, int height, Color? behind)
        {
            int[] result = new int[width * height];
            for (int y = 0; y < height; y++)
            {
                int top = (int)((long)y * Height / height);
                int bottom = Math.Max(top + 1, (int)((long)(y + 1) * Height / height));
                for (int x = 0; x < width; x++)
                {
                    int left = (int)((long)x * Width / width);
                    int right = Math.Max(left + 1, (int)((long)(x + 1) * Width / width));
                    result[y * width + x] = Average(left, top, right, bottom, behind);
                }
            }

            return result;
        }

        private int Average(int left, int top, int right, int bottom, Color? behind)
        {
            long alpha = 0;
            long red = 0;
            long green = 0;
            long blue = 0;
            for (int y = top; y < bottom; y++)
            {
                for (int x = left; x < right; x++)
                {
                    int pixel = pixels[y * Width + x];
                    int visible = pixel >> 24 & 0xFF;
                    alpha += visible;
                    red += (pixel >> 16 & 0xFF) * visible;
                    green += (pixel >> 8 & 0xFF) * visible;
                    blue += (pixel & 0xFF) * visible;
                }
            }

            int count = (right - left) * (bottom - top);
            if (behind is Color color)
            {
                long rest = 255L * count - alpha;
                red += color.R * rest;
                green += color.G * rest;
                blue += color.B * rest;
                alpha = 255L * count;
            }

            if (alpha == 0)
            {
                return 0;
            }

            return (int)(alpha / count) << 24 | (int)(red / alpha) << 16 | (int)(green / alpha) << 8 | (int)(blue / alpha);
        }

        private static bool IsJpeg(byte[] data) => data.Length > 3 && data[0] == 0xFF && data[1] == 0xD8;

        private static bool IsPng(byte[] data) => data.Length > 32 && data[0] == 0x89 && data[1] == 'P' && data[2] == 'N' && data[3] == 'G';
    }
}
