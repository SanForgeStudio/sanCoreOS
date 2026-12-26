/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System.Drawing;
using Cosmos.Kernel.System.Graphics;
using Cosmos.Kernel.System.Input;
using sanCore.gui;

namespace sanCore.apps
{
    public sealed class CalculatorApp : Window
    {
        private const int Columns = 4;
        private const int Rows = 5;
        private const int Gap = 6;
        private const int KeyWidth = 68;
        private const int KeyHeight = 50;
        private const int DisplayHeight = 96;

        private readonly Calculator calculator = new Calculator();

        public CalculatorApp()
            : base("Calculator", Columns * (KeyWidth + Gap) + Gap, DisplayHeight + Rows * (KeyHeight + Gap) + Gap)
        {
            string[] labels =
            {
                "C", "←", "%", "÷",
                "7", "8", "9", "×",
                "4", "5", "6", "−",
                "1", "2", "3", "+",
                "±", "0", ".", "=",
            };
            const string Keys = "CB%/789*456-123+N0.=";

            for (int i = 0; i < labels.Length; i++)
            {
                char key = Keys[i];
                Button button = new Button
                {
                    Label = labels[i],
                    TextSize = 20,
                    Area = new Rectangle(Gap + i % Columns * (KeyWidth + Gap), DisplayHeight + i / Columns * (KeyHeight + Gap), KeyWidth, KeyHeight),
                    OnClick = () => calculator.Press(key),
                };

                if (key == '=')
                {
                    button.Color = Theme.Accent;
                    button.HoverColor = Theme.AccentHover;
                }

                Buttons.Add(button);
            }
        }

        public override void KeyPressed(KeyEvent key)
        {
            char press = key.Key switch
            {
                Key.Enter or Key.NumEnter => '=',
                Key.Backspace => 'B',
                Key.Escape or Key.Delete => 'C',
                _ => key.KeyChar == ',' ? '.' : key.KeyChar,
            };
            if ("0123456789.+-*/=%BC".Contains(press))
            {
                calculator.Press(press);
                NeedsRedraw = true;
            }
        }

        protected override void Draw(Canvas canvas)
        {
            canvas.Clear(Theme.Panel);
            Theme.Fill(canvas, Theme.Background, new Rectangle(Gap, Gap, Width - 2 * Gap, DisplayHeight - 2 * Gap));
            DrawRight(canvas, calculator.History, Theme.Small, Theme.Muted, 14);

            int size = 32;
            while (size > Theme.Small && Theme.Sans.MeasureString(calculator.Display, size) > Width - 4 * Gap - 8)
            {
                size -= 2;
            }

            DrawRight(canvas, calculator.Display, size, Theme.Text, 78 - Theme.Sans.GetLineHeight(size));
        }

        private void DrawRight(Canvas canvas, string text, int size, Color color, int y)
        {
            int x = Width - 2 * Gap - 6 - Theme.Sans.MeasureString(text, size);
            canvas.DrawString(text, Theme.Sans, size, color, x, y);
        }
    }
}
