/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;

namespace sanCore.lang
{
    /// <summary>What a running program can reach outside itself. Everything else is out of its reach.</summary>
    public interface IScriptHost
    {
        /// <summary>The program's window, or null until it opens one.</summary>
        IScriptScreen Screen { get; }

        /// <summary>Called all the time while a program runs. Throws a <see cref="ScriptError"/> when memory is nearly full.</summary>
        void CheckMemory();

        /// <summary>The time on the clock of the PC.</summary>
        DateTime Now { get; }

        void Print(string text);

        /// <summary>Asks the user for a line; the host hands it over later with <see cref="Vm.Answer"/>.</summary>
        void AskInput(string prompt);

        void OpenWindow(string title, int width, int height);

        /// <summary>The text of a file next to the program, or null when there is none.</summary>
        string ReadFile(string name);

        void WriteFile(string name, string text);
    }

    /// <summary>The inside of a program's window. Colors are 0xRRGGBB.</summary>
    public interface IScriptScreen
    {
        int Width { get; }
        int Height { get; }
        int MouseX { get; }
        int MouseY { get; }
        bool MouseDown { get; }

        void Clear(int color);
        void Rectangle(int x, int y, int width, int height, int color);
        void Circle(int x, int y, int radius, int color);
        void Line(int x1, int y1, int x2, int y2, int color);
        void Text(string text, int x, int y, int color, int size);
        void Button(string label, int x, int y, int width, int height);
    }
}
