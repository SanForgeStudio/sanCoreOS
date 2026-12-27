/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Threading;
using Cosmos.Kernel.System.Diagnostics;
using Cosmos.Kernel.System.Graphics;
using Cosmos.Kernel.System.Input;
using sanCore.ai;
using sanCore.apps;
using sanCore.core;
using sanCore.hardware;
using sanCore.security;

namespace sanCore.gui
{
    /// <summary>
    /// The desktop: wallpaper, windows, taskbar, start menu and mouse pointer.
    /// Everything is drawn into a scene that only changes when something on it
    /// does; moving the mouse just redraws the pointer over the finished scene.
    /// </summary>
    public sealed class Desktop
    {
        private const int TaskbarHeight = 44;
        private const int StartWidth = 116;
        private const int TaskButtonWidth = 150;
        private const int ClockWidth = 90;
        private const int StatusWidth = 70;
        private const int FrameMs = 10;
        private const int ToastMs = 5000;

        private readonly Canvas screen = Canvas.GetFullScreen();
        private Canvas wallpaper;
        private Canvas scene;
        private readonly List<Window> windows = new List<Window>(); // bottom to top
        private readonly List<Window> taskOrder = new List<Window>();

        private bool running = true;
        private bool sceneChanged = true;
        private DesktopIcons icons;
        private StartMenu startMenu; // null while it is closed
        private PopupMenu popup; // null while it is closed
        private int seenSettings = -1;
        private int openedCount;

        private int mouseX;
        private int mouseY;
        private bool mouseDown;
        private bool rightDown;
        private Window dragged;
        private int dragOffsetX;
        private int dragOffsetY;
        private Window captured;

        private int lastSecond = -1;
        private string toast;
        private long toastUntil;
        private Dictionary<string, string> usbDevices;

        /// <summary>The desktop on screen, for apps that open windows or show messages.</summary>
        public static Desktop Current { get; private set; }

        /// <summary>False in text mode, where <see cref="Current"/> is only what is left of the last desktop.</summary>
        public static bool IsOpen { get; private set; }

        public static IEnumerable<string> AppNames => AppList.All.Select(app => app.Name);

        public Desktop()
        {
            Current = this;
            Settings.Load();
            FitScreen();
        }

        private int TaskbarTop => screen.Height - TaskbarHeight;

        /// <summary>The part of the screen that windows can use.</summary>
        public Size WorkArea => new Size(screen.Width, TaskbarTop);

        public void Run()
        {
            MouseManager.SetPosition(screen.Width / 2, screen.Height / 2);
            mouseX = MouseManager.X;
            mouseY = MouseManager.Y;
            Log.WriteString("[sanCore] desktop ready\n");

            IsOpen = true;
            try
            {
                while (running)
                {
                    RunFrame();
                    Thread.Sleep(FrameMs);
                }
            }
            finally
            {
                Programs.Stop(program => true);
                ToolRuns.CancelAll();
                WindowsRun.StopAll();
                PacketCapture.Stop();
                Graphics.MoveCursor(0, 0, false);
                IsOpen = false;
            }

            Console.Clear();
        }

        private void RunFrame()
        {
            bool pointerMoved = HandleMouse();
            HandleKeyboard();
            HandleClock();
            PollBackground();
            Programs.Step();
            ToolRuns.Poll();
            Assistant.Poll();
            WindowsRun.Poll();
            foreach (Window window in windows.ToArray())
            {
                Guard(window, w => w.Frame());
            }

            bool sceneIsNew = Compose();
            if (Graphics.HasCursor)
            {
                Graphics.MoveCursor(mouseX, mouseY, true);
                pointerMoved = false;
            }

            if (sceneIsNew || pointerMoved)
            {
                screen.DrawArray(scene.GetBuffer(), 0, 0, scene.Width, scene.Height);
                if (!Graphics.HasCursor)
                {
                    Pointer.Draw(screen, mouseX, mouseY);
                }

                screen.Display();
            }
        }

        /// <summary>Makes everything that depends on the size of the screen.</summary>
        private void FitScreen()
        {
            wallpaper = new Canvas(screen.Width, screen.Height);
            scene = new Canvas(screen.Width, screen.Height);
            icons = new DesktopIcons(TaskbarTop);
            startMenu = null;
            popup = null;
            seenSettings = -1;
            MouseManager.SetScreenSize(screen.Width, screen.Height);
            Graphics.SetCursor(Pointer.Width, Pointer.Height, Pointer.Pixels());
            foreach (Window window in windows)
            {
                window.X = Math.Clamp(window.X, 0, Math.Max(0, screen.Width - window.Width));
                window.Y = Math.Clamp(window.Y, 0, Math.Max(0, TaskbarTop - window.Height));
            }
        }

        /// <summary>Switches to another screen size, when the graphics driver can.</summary>
        public void SetMode(Mode mode)
        {
            Canvas.GetFullScreen(mode);
            FitScreen();
            sceneChanged = true;
        }

        /// <summary>Opens an app by its name in the menu. Returns false when there is no such app.</summary>
        public bool OpenApp(string name)
        {
            AppEntry app = AppList.Find(name);
            app?.Open();
            return app != null;
        }

        public void Open(Window window)
        {
            // Cascade new windows, wrapping before they leave the screen
            int step = openedCount++ % 6;
            window.X = Math.Max(0, Math.Min(260 + step * 36, screen.Width - window.Width));
            window.Y = Math.Max(0, Math.Min(60 + step * 36, TaskbarTop - window.Height));
            windows.Add(window);
            taskOrder.Add(window);
            sceneChanged = true;
        }

        public void Close(Window window)
        {
            windows.Remove(window);
            taskOrder.Remove(window);
            if (captured == window)
            {
                captured = null;
            }

            sceneChanged = true;
        }

        private void AskClose(Window window) => Guard(window, w =>
        {
            if (w.AllowClose())
            {
                Close(w);
            }
        });

        private void PollBackground()
        {
            try
            {
                Background.Poll();
            }
            catch (Exception e)
            {
                Log.WriteString("[sanCore] background work failed: " + e + "\n");
                ShowToast(e.Message);
            }
        }

        /// <summary>Brings an open window to the front.</summary>
        public void Focus(Window window)
        {
            if (!taskOrder.Contains(window))
            {
                return;
            }

            window.Minimized = false;
            windows.Remove(window);
            windows.Add(window);
            sceneChanged = true;
        }

        private void Minimize(Window window)
        {
            // To the bottom, so the next window down gets the keyboard
            window.Minimized = true;
            windows.Remove(window);
            windows.Insert(0, window);
            sceneChanged = true;
        }

        private Window Focused => windows.Count > 0 && !windows[windows.Count - 1].Minimized ? windows[windows.Count - 1] : null;

        private void ExitToTextMode()
        {
            Kernel.DesktopRequested = false;
            running = false;
        }

        /// <summary>Runs app code. An app that throws is closed instead of taking the desktop down.</summary>
        private void Guard(Window window, Action<Window> action)
        {
            try
            {
                action(window);
            }
            catch (Exception e)
            {
                Log.WriteString("[sanCore] " + window.Title + " failed: " + e + "\n");
                Close(window);
                ShowToast(window.Title + " stopped working: " + e.Message);
            }
        }

        public void ShowToast(string message)
        {
            toast = message;
            toastUntil = Environment.TickCount64 + ToastMs;
            sceneChanged = true;
        }

        // ---- Input ----

        private bool HandleMouse()
        {
            int x = MouseManager.X;
            int y = MouseManager.Y;
            bool down = MouseManager.LeftButton;
            bool moved = x != mouseX || y != mouseY;
            mouseX = x;
            mouseY = y;

            if (moved)
            {
                PointerMoved();
            }

            if (down && !mouseDown)
            {
                PointerPressed();
            }
            else if (!down && mouseDown)
            {
                PointerReleased();
            }

            mouseDown = down;

            bool right = MouseManager.RightButton;
            if (right && !rightDown)
            {
                RightPressed();
            }

            rightDown = right;

            int scroll = MouseManager.ScrollDelta;
            if (scroll != 0)
            {
                MouseManager.ResetScrollDelta();
                Window under = WindowAt(x, y);
                if (startMenu != null && startMenu.Area.Contains(x, y))
                {
                    startMenu.Scrolled(scroll);
                    sceneChanged = true;
                }
                else if (under != null)
                {
                    Guard(under, w => w.Scrolled(scroll));
                }
            }

            return moved;
        }

        private void PointerMoved()
        {
            if (dragged != null)
            {
                // Keep part of the title bar reachable
                dragged.X = Math.Clamp(mouseX - dragOffsetX, 80 - dragged.Width, screen.Width - 80);
                dragged.Y = Math.Clamp(mouseY - dragOffsetY, 0, TaskbarTop - Window.TitleHeight);
                sceneChanged = true;
                return;
            }

            sceneChanged |= startMenu != null && startMenu.Point(mouseX, mouseY);
            sceneChanged |= popup != null && popup.Point(mouseX, mouseY);

            foreach (Window window in windows)
            {
                bool under = window == WindowAt(mouseX, mouseY);
                window.MouseMove(under ? mouseX - window.X : -1, under ? mouseY - window.Y - Window.TitleHeight : -1);
            }
        }

        private void PointerPressed()
        {
            if (popup != null)
            {
                MenuItem chosen = popup.ItemAt(mouseX, mouseY);
                popup = null;
                sceneChanged = true;
                if (chosen != null)
                {
                    Try(chosen.Run);
                    return;
                }
            }

            if (startMenu != null)
            {
                if (startMenu.Area.Contains(mouseX, mouseY))
                {
                    startMenu.Click(mouseX, mouseY);
                    FinishStartMenu();
                    return;
                }

                CloseStartMenu();
                if (OnStartButton())
                {
                    return;
                }
            }

            if (mouseY >= TaskbarTop)
            {
                TaskbarPressed();
                return;
            }

            Window window = WindowAt(mouseX, mouseY);
            if (window == null)
            {
                sceneChanged = true;
                Try(() => icons.Click(mouseX, mouseY));
                return;
            }

            if (window != Focused)
            {
                Focus(window);
            }

            if (window.CloseArea.Contains(mouseX, mouseY))
            {
                AskClose(window);
            }
            else if (window.MinimizeArea.Contains(mouseX, mouseY))
            {
                Minimize(window);
            }
            else if (window.TitleBar.Contains(mouseX, mouseY))
            {
                dragged = window;
                dragOffsetX = mouseX - window.X;
                dragOffsetY = mouseY - window.Y;
            }
            else
            {
                captured = window;
                Guard(window, w => w.MouseDown(mouseX - w.X, mouseY - w.Y - Window.TitleHeight));
            }
        }

        private void PointerReleased()
        {
            dragged = null;
            Window target = captured;
            captured = null;
            if (target != null)
            {
                Guard(target, w => w.MouseUp(mouseX - w.X, mouseY - w.Y - Window.TitleHeight));
            }
        }

        private void RightPressed()
        {
            Window window = WindowAt(mouseX, mouseY);
            IReadOnlyList<MenuItem> items = null;
            if (startMenu != null && startMenu.Area.Contains(mouseX, mouseY))
            {
                items = MenuFor(startMenu.AppAt(mouseX, mouseY));
            }
            else if (window != null)
            {
                Focus(window);
                Guard(window, w => items = w.RightClicked(mouseX - w.X, mouseY - w.Y - Window.TitleHeight));
            }
            else if (mouseY < TaskbarTop)
            {
                AppEntry app = icons.At(mouseX, mouseY);
                icons.Select(app);
                items = app != null ? MenuFor(app) : DesktopMenu();
            }

            ShowMenu(items);
        }

        /// <summary>Opens a menu at the mouse pointer.</summary>
        public void ShowMenu(IReadOnlyList<MenuItem> items)
        {
            popup = items == null || items.Count == 0 ? null : new PopupMenu(items, mouseX, mouseY, screen.Width, TaskbarTop);
            sceneChanged = true;
        }

        private List<MenuItem> MenuFor(AppEntry app)
        {
            if (app == null)
            {
                return null;
            }

            bool isShown = AppList.IsOnDesktop(app.Key);
            List<MenuItem> items = new List<MenuItem>
            {
                new MenuItem("Open", () => CloseAnd(app.Open)),
                new MenuItem(isShown ? "Remove from desktop" : "Show on desktop", () => AppList.SetOnDesktop(app.Key, !isShown)),
            };
            if (app.Name == AppList.RecycleBin)
            {
                items.Add(new MenuItem("Empty Recycle Bin", () => CloseAnd(() => Open(RecycleBinApp.AskToEmpty()))));
            }

            if (app.Installed != null)
            {
                items.Add(new MenuItem("Uninstall", () => CloseAnd(() => Open(SettingsApp.OnPage(SettingsPage.Apps)))));
            }

            return items;
        }

        private List<MenuItem> DesktopMenu() => new List<MenuItem>
        {
            new MenuItem("New text file", () => OpenApp("Notepad")),
            new MenuItem("New program", () => OpenApp("Code")),
            new MenuItem("Screen settings", () => Open(SettingsApp.OnPage(SettingsPage.System))),
            new MenuItem("Personalise", () => Open(SettingsApp.OnPage(SettingsPage.Personalisation))),
        };

        private void CloseAnd(Action action)
        {
            CloseStartMenu();
            action();
        }

        /// <summary>Runs something the user picked. When it fails, the desktop says why and carries on.</summary>
        private void Try(Action action)
        {
            try
            {
                action();
            }
            catch (Exception e)
            {
                Log.WriteString("[sanCore] " + e + "\n");
                ShowToast(e.Message);
            }
        }

        private bool OnStartButton() => mouseY >= TaskbarTop && mouseX < StartWidth;

        private void TaskbarPressed()
        {
            if (OnStartButton())
            {
                OpenMenu();
                return;
            }

            int index = (mouseX - StartWidth) / TaskButtonWidth;
            if (index < taskOrder.Count && mouseX < screen.Width - ClockWidth - StatusWidth)
            {
                Window window = taskOrder[index];
                if (window == Focused)
                {
                    Minimize(window);
                }
                else
                {
                    Focus(window);
                }
            }
        }

        private void OpenMenu()
        {
            startMenu = new StartMenu(TaskbarTop, ExitToTextMode);
            popup = null;
            sceneChanged = true;
        }

        private void CloseStartMenu()
        {
            startMenu = null;
            sceneChanged = true;
        }

        private void FinishStartMenu()
        {
            sceneChanged = true;
            if (startMenu.IsDone)
            {
                Action chosen = startMenu.Chosen;
                CloseStartMenu();
                if (chosen != null)
                {
                    Try(chosen);
                }
            }
        }

        private Window WindowAt(int x, int y)
        {
            if (y >= TaskbarTop || (startMenu != null && startMenu.Area.Contains(x, y)) || (popup != null && popup.Area.Contains(x, y)))
            {
                return null;
            }

            for (int i = windows.Count - 1; i >= 0; i--)
            {
                if (!windows[i].Minimized && windows[i].Bounds.Contains(x, y))
                {
                    return windows[i];
                }
            }

            return null;
        }

        private void HandleKeyboard()
        {
            while (KeyboardManager.TryReadKey(out KeyEvent key))
            {
                if (popup != null)
                {
                    PopupKey(key.Key);
                }
                else if (startMenu != null)
                {
                    startMenu.KeyPressed(key);
                    FinishStartMenu();
                }
                else if (key.Key == Key.F1 || key.Key == Key.LWin)
                {
                    OpenMenu();
                }
                else if (key.Key == Key.F4 && key.Modifiers.HasFlag(ConsoleModifiers.Alt))
                {
                    if (Focused != null)
                    {
                        AskClose(Focused);
                    }
                }
                else if (key.Key == Key.Tab && key.Modifiers.HasFlag(ConsoleModifiers.Alt))
                {
                    if (windows.Count > 0)
                    {
                        Focus(windows[0]);
                    }
                }
                else if (Focused != null)
                {
                    Guard(Focused, w => w.HandleKey(key));
                }
                else
                {
                    sceneChanged = true;
                    Try(() => icons.KeyPressed(key.Key));
                }
            }
        }

        private void PopupKey(Key key)
        {
            sceneChanged = true;
            MenuItem chosen = popup.KeyPressed(key);
            if (chosen != null || key == Key.Escape)
            {
                popup = null;
            }

            if (chosen != null)
            {
                Try(chosen.Run);
            }
        }

        private void HandleClock()
        {
            if (toast != null && Environment.TickCount64 > toastUntil)
            {
                toast = null;
                sceneChanged = true;
            }

            int second = DateTime.Now.Second;
            if (second == lastSecond)
            {
                return;
            }

            lastSecond = second;
            sceneChanged = true;
            WatchUsb();
            Volumes.Refresh();
            Settings.Load();
            Network.KeepConnected();
            PacketCapture.KeepListening();
            foreach (Window window in windows.ToArray())
            {
                Guard(window, w => w.Tick());
            }
        }

        private void WatchUsb()
        {
            Dictionary<string, string> current = new Dictionary<string, string>();
            foreach (DeviceEntry device in DeviceCatalog.Scan())
            {
                if (device.IsUsb)
                {
                    current[device.Path] = device.Name;
                }
            }

            if (usbDevices != null)
            {
                foreach (KeyValuePair<string, string> device in current)
                {
                    if (!usbDevices.ContainsKey(device.Key))
                    {
                        ShowToast("Connected: " + device.Value);
                    }
                }

                foreach (KeyValuePair<string, string> device in usbDevices)
                {
                    if (!current.ContainsKey(device.Key))
                    {
                        ShowToast("Disconnected: " + device.Value);
                    }
                }
            }

            usbDevices = current;
        }

        // ---- Drawing ----

        /// <summary>Redraws the scene if anything on it changed.</summary>
        private bool Compose()
        {
            if (seenSettings != Settings.Version)
            {
                seenSettings = Settings.Version;
                Look.Apply();
                DrawWallpaper();
                foreach (Window window in windows)
                {
                    window.NeedsRedraw = true;
                }

                sceneChanged = true;
            }

            sceneChanged |= icons.Refresh();
            foreach (Window window in windows.ToArray())
            {
                if (window.NeedsRedraw && !window.Minimized)
                {
                    Guard(window, w => w.Render());
                    sceneChanged = true;
                }
            }

            if (!sceneChanged)
            {
                return false;
            }

            sceneChanged = false;
            scene.DrawArray(wallpaper.GetBuffer(), 0, 0, wallpaper.Width, wallpaper.Height);
            icons.Draw(scene);
            foreach (Window window in windows)
            {
                if (!window.Minimized)
                {
                    DrawWindow(window);
                }
            }

            DrawTaskbar();
            startMenu?.Draw(scene);
            popup?.Draw(scene);
            if (toast != null)
            {
                DrawToast();
            }

            return true;
        }

        private void DrawWindow(Window window)
        {
            bool focused = window == Focused;
            Color text = focused ? Theme.Text : Theme.Muted;
            Rectangle bar = new Rectangle(window.X, window.Y, window.Width, Window.TitleHeight);

            Theme.Fill(scene, focused ? Theme.Accent : Theme.Raised, bar);
            Theme.TextLeft(scene, window.Title, Theme.Bold, Theme.Normal, text, window.X + 12, bar);

            Rectangle minimize = window.MinimizeArea;
            int middleY = window.Y + Window.TitleHeight / 2;
            Theme.Fill(scene, text, new Rectangle(minimize.X + 14, middleY + 4, 12, 2));

            int closeX = window.CloseArea.X + 14;
            for (int i = 0; i < 2; i++)
            {
                scene.DrawLine(text, closeX + i, middleY - 6, closeX + 11 + i, middleY + 5);
                scene.DrawLine(text, closeX + 11 + i, middleY - 6, closeX + i, middleY + 5);
            }

            scene.DrawArray(window.Surface.GetBuffer(), window.X, window.Y + Window.TitleHeight, window.Surface.Width, window.Surface.Height);
            scene.DrawRectangle(Theme.Border, window.X - 1, window.Y - 1, window.Width + 1, window.Height + 1);
        }

        private void DrawTaskbar()
        {
            Theme.Fill(scene, Theme.Panel, new Rectangle(0, TaskbarTop, screen.Width, TaskbarHeight));

            Rectangle start = new Rectangle(0, TaskbarTop, StartWidth, TaskbarHeight);
            Theme.Fill(scene, startMenu != null ? Theme.AccentHover : Theme.Accent, start);
            Theme.TextCentered(scene, "sanCore", Theme.Bold, 17, Theme.Text, start);

            for (int i = 0; i < taskOrder.Count; i++)
            {
                Window window = taskOrder[i];
                Rectangle area = new Rectangle(StartWidth + i * TaskButtonWidth + 4, TaskbarTop + 5, TaskButtonWidth - 8, TaskbarHeight - 10);
                if (area.Right > screen.Width - ClockWidth - StatusWidth)
                {
                    break;
                }

                Theme.Fill(scene, window == Focused ? Theme.Hover : Theme.Raised, area);
                Theme.TextLeft(scene, window.Title, Theme.Sans, Theme.Normal, window.Minimized ? Theme.Muted : Theme.Text, area.X + 10, area);
            }

            Rectangle clock = new Rectangle(screen.Width - ClockWidth, TaskbarTop, ClockWidth, TaskbarHeight);
            Rectangle online = new Rectangle(clock.X - StatusWidth, TaskbarTop, StatusWidth, TaskbarHeight);
            Theme.TextCentered(scene, Network.IsConnected ? "Online" : "Offline", Theme.Sans, Theme.Small, Network.IsConnected ? Theme.Good : Theme.Muted, online);
            Theme.TextCentered(scene, SystemClock.Now.ToString(Look.TimeFormat, CultureInfo.InvariantCulture), Theme.Bold, 17, Theme.Text, clock);
        }

        private void DrawToast()
        {
            string text = Theme.Fit(toast, Theme.Sans, Theme.Normal, screen.Width - 80);
            int width = Theme.Sans.MeasureString(text, Theme.Normal) + 40;
            Rectangle area = new Rectangle(screen.Width - width - 16, TaskbarTop - 60, width, 44);
            Theme.Fill(scene, Theme.Panel, area);
            Theme.Fill(scene, Theme.Accent, new Rectangle(area.X, area.Y, 4, area.Height));
            Theme.TextLeft(scene, text, Theme.Sans, Theme.Normal, Theme.Text, area.X + 20, area);
        }

        private void DrawWallpaper()
        {
            Color top = Color.FromArgb(14, 13, 18);
            Color glow = Look.Glow;
            for (int y = 0; y < wallpaper.Height; y++)
            {
                Theme.Fill(wallpaper, Color.FromArgb(Between(top.R, glow.R, y), Between(top.G, glow.G, y), Between(top.B, glow.B, y)), new Rectangle(0, y, wallpaper.Width, 1));
            }

            if (!Look.HasLogo)
            {
                return;
            }

            // The boot logo, drawn as pixel art: denser characters become brighter cells
            const string Density = " .:-=+*#%@";
            int cellHeight = Math.Max(4, wallpaper.Height / 48);
            int cellWidth = cellHeight / 2;
            int left = (wallpaper.Width - Kernel.Logo[0].Length * cellWidth) / 2;
            int logoTop = (TaskbarTop - Kernel.Logo.Length * cellHeight) / 2;
            for (int row = 0; row < Kernel.Logo.Length; row++)
            {
                for (int column = 0; column < Kernel.Logo[row].Length; column++)
                {
                    int level = Density.IndexOf(Kernel.Logo[row][column]);
                    if (level > 0)
                    {
                        Color accent = Theme.Accent;
                        Color color = Color.FromArgb(20 + accent.R * level / 13, 20 + accent.G * level / 13, 22 + accent.B * level / 13);
                        Theme.Fill(wallpaper, color, new Rectangle(left + column * cellWidth, logoTop + row * cellHeight, cellWidth - 1, cellHeight - 1));
                    }
                }
            }
        }

        private int Between(int top, int bottom, int y) => top + (bottom - top) * y / wallpaper.Height;
    }
}
