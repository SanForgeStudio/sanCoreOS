/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System.Drawing;
using Cosmos.Kernel.System.Graphics;

namespace sanCore.gui
{
    /// <summary>The arrow mouse pointer.</summary>
    public static class Pointer
    {
        private static readonly string[] shape =
        {
            "X           ",
            "XX          ",
            "X.X         ",
            "X..X        ",
            "X...X       ",
            "X....X      ",
            "X.....X     ",
            "X......X    ",
            "X.......X   ",
            "X........X  ",
            "X.........X ",
            "X......XXXXX",
            "X...X..X    ",
            "X..XX..X    ",
            "X.X  X..X   ",
            "XX   X..X   ",
            "X     X..X  ",
            "      X..X  ",
            "       XX   ",
        };

        public static int Width => shape[0].Length;
        public static int Height => shape.Length;

        /// <summary>The arrow as ARGB pixels, for a graphics card that draws the pointer itself.</summary>
        public static uint[] Pixels()
        {
            uint[] pixels = new uint[Width * Height];
            for (int i = 0; i < pixels.Length; i++)
            {
                pixels[i] = shape[i / Width][i % Width] switch
                {
                    'X' => 0xFF000000,
                    '.' => 0xFFFFFFFF,
                    _ => 0,
                };
            }

            return pixels;
        }

        public static void Draw(Canvas canvas, int x, int y)
        {
            for (int row = 0; row < shape.Length; row++)
            {
                for (int column = 0; column < shape[row].Length; column++)
                {
                    char pixel = shape[row][column];
                    if (pixel != ' ')
                    {
                        canvas.DrawPoint(pixel == 'X' ? Color.Black : Color.White, x + column, y + row);
                    }
                }
            }
        }
    }
}
