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
