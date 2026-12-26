/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using Cosmos.Kernel.System.Graphics;
using Cosmos.Kernel.System.Input;
using sanCore.core;
using sanCore.gui;
using sanCore.security;

namespace sanCore.apps
{
    /// <summary>The security tools, one page each. They are the same tools as the terminal commands.</summary>
    public sealed class SecurityApp : Window
    {
        private const int LargestWidth = 960;
        private const int LargestHeight = 620;
        private const int TabWidth = 150;
        private const int TabHeight = 44;
        private const int ContentLeft = TabWidth + 16;
        private const int HelpTop = 16;
        private const int InputTop = 44;
        private const int InputHeight = 34;
        private const int ButtonWidth = 100;
        private const int ResultsTop = 92;
        private const int MapHeight = 136;
        private const int PacketRowHeight = 20;
        private const int PacketHexRows = 9;

        private static readonly int monoHeight = Theme.Mono.GetLineHeight(Theme.MonoSize);

        private static readonly Color openColor = Color.FromArgb(84, 196, 120);
        private static readonly Color blockedColor = Color.FromArgb(150, 116, 50);
        private static readonly Color packetSentColor = Color.FromArgb(110, 200, 226);

        private sealed class Page
        {
            public string Name;
            public string Help;
            public string Hint;
            public string Start;
            public bool HasMap;
            public Action<ToolRun, string> Work;   // for a tool
            public Func<string, string> Target;    // who needs to give permission, or null
            public Action<string> Act;             // for a page that does something else
            public string Input = "";
            public string AskedFor;
            public OutputPane Output;
            public ToolRun Run;
        }

        private readonly List<Page> pages;
        private readonly TextField input;
        private readonly Button startButton;
        private readonly Button saveButton;
        private Page current;
        private CellState[] lastCells;

        private PacketInfo[] packets = Array.Empty<PacketInfo>();
        private PacketInfo selectedPacket;
        private int seenCount;
        private int packetScroll; // rows back from the newest
        private bool startedCapture;
        private string shownFilter = "";

        public SecurityApp() : base("Security", Math.Min(LargestWidth, Canvas.GetFullScreen().Width - 20), Math.Min(LargestHeight, Canvas.GetFullScreen().Height - 90))
        {
            pages = new List<Page>
            {
                new Page
                {
                    Name = "Network", Start = "Scan", HasMap = true,
                    Help = "Finds the devices on your wired network. Each square is one address.",
                    Work = (run, _) => ScanTools.ScanNetwork(run),
                    Target = _ => Permission.LocalNetwork,
                },
                new Page
                {
                    Name = "Ports", Start = "Scan", HasMap = true, Hint = "192.168.1.1, or 192.168.1.1 1-1000",
                    Help = "Finds open ports on one computer. Without port numbers it tries the well-known ones.",
                    Work = (run, text) => ScanTools.ScanPorts(run, FirstWord(text), ScanTools.ParsePorts(AfterFirstWord(text))),
                    Target = FirstWord,
                },
                new Page { Name = "Ping", Start = "Ping", Hint = "Name or address", Help = "Checks if a computer answers, and how fast.", Work = ScanTools.Ping },
                new Page { Name = "DNS", Start = "Look up", Hint = "example.com", Help = "Finds the addresses behind a name.", Work = ScanTools.Lookup },
                new Page { Name = "Website", Start = "Check", Hint = "example.com", Help = "Checks the certificate, encryption and security headers of a site.", Work = WebsiteCheck.Run },
                new Page { Name = "Packets", Start = "Start", Hint = "Show only, for example: dns, tcp or 192.168.1.1", Help = "Shows what this PC sends and receives. Click a packet to look inside.", Act = _ => ToggleCapture() },
                new Page { Name = "File", Start = "Inspect", Hint = "Path, such as /ram/setup.exe", Help = "Shows the hashes, the real kind and the bytes of a file.", Act = HexApp.OpenFile },
            };

            foreach (Page page in pages)
            {
                int top = page.HasMap ? ResultsTop + MapHeight : ResultsTop;
                page.Output = new OutputPane(new Rectangle(ContentLeft, top, Width - ContentLeft - 12, Surface.Height - top - 12));
            }

            input = new TextField { Area = new Rectangle(ContentLeft, InputTop, Width - ContentLeft - ButtonWidth - 20, InputHeight), OnEnter = Start };
            Fields.Add(input);
            startButton = new Button { Area = new Rectangle(Width - ButtonWidth - 12, InputTop, ButtonWidth, InputHeight), Color = Theme.Accent, HoverColor = Theme.AccentHover, OnClick = Start };
            Buttons.Add(startButton);
            saveButton = new Button { Label = "Save .pcap", Area = new Rectangle(Width - ButtonWidth - 12, 8, ButtonWidth, 28), OnClick = SavePackets };
            Buttons.Add(saveButton);
            Open(pages[0]);
        }

        public override bool AllowClose()
        {
            foreach (Page page in pages)
            {
                page.Run?.Cancel();
            }

            if (startedCapture)
            {
                PacketCapture.Stop();
            }

            return true;
        }

        public override void Tick()
        {
            // A running scan fills its map without printing
            NeedsRedraw |= current.Run != null;
        }

        /// <summary>Packets arrive all the time, so this looks for new ones every frame.</summary>
        public override void Frame()
        {
            if (current.Name == "Packets" && PacketCapture.Count != seenCount)
            {
                RefreshPackets();
            }
            else if (current.Run?.Cells != null)
            {
                NeedsRedraw = true;
            }
        }

        public override void KeyPressed(KeyEvent key)
        {
            if (key.Key is Key.Enter or Key.NumEnter)
            {
                Start();
            }
        }

        public override void Scrolled(int lines)
        {
            NeedsRedraw = true;
            if (current.Name == "Packets")
            {
                packetScroll = Math.Clamp(packetScroll - lines * 3, 0, Math.Max(0, packets.Length - PacketRows));
            }
            else
            {
                current.Output.Scrolled(lines);
            }
        }

        protected override void Clicked(int x, int y)
        {
            if (x < TabWidth && y / TabHeight < pages.Count)
            {
                Open(pages[y / TabHeight]);
                return;
            }

            int row = (y - ResultsTop) / PacketRowHeight;
            if (current.Name == "Packets" && y >= ResultsTop && row < PacketRows && FirstPacket + row < packets.Length)
            {
                selectedPacket = packets[FirstPacket + row];
            }
        }

        protected override void Draw(Canvas canvas)
        {
            canvas.Clear(Theme.Panel);
            Theme.Fill(canvas, Theme.Background, new Rectangle(0, 0, TabWidth, Surface.Height));
            for (int i = 0; i < pages.Count; i++)
            {
                Rectangle tab = new Rectangle(0, i * TabHeight, TabWidth, TabHeight);
                if (pages[i] == current)
                {
                    Theme.Fill(canvas, Theme.Accent, tab);
                }

                Theme.TextLeft(canvas, pages[i].Name + (pages[i].Run != null ? " ..." : ""), Theme.Sans, Theme.Normal, Theme.Text, 16, tab);
            }

            canvas.DrawString(current.Help, Theme.Sans, Theme.Normal, Theme.Muted, ContentLeft, HelpTop);
            if (current.Name == "Packets")
            {
                DrawPackets(canvas);
                return;
            }

            if (current.HasMap)
            {
                DrawMap(canvas, current.Run?.Cells ?? lastCells);
            }

            current.Output.Draw(canvas);
        }

        private void Open(Page page)
        {
            if (current != null)
            {
                current.Input = input.Text;
            }

            current = page;
            lastCells = null;
            input.Text = page.Input;
            input.Hint = page.Hint ?? "";
            input.Hidden = page.Hint == null;
            Typing = input.Hidden ? null : input;
            UpdateButtons();
            NeedsRedraw = true;
        }

        private void UpdateButtons()
        {
            bool isBusy = current.Run != null || (current.Name == "Packets" && PacketCapture.IsRunning);
            startButton.Label = isBusy ? "Stop" : current.Start;
            saveButton.Hidden = current.Name != "Packets";
            NeedsRedraw = true;
        }

        private void Start()
        {
            Page page = current;
            string text = input.Text.Trim();
            if (page.Run != null)
            {
                page.Run.Cancel();
                return;
            }

            if (page.Act != null)
            {
                page.Act(text);
                UpdateButtons();
                return;
            }

            if (!HasPermission(page, text))
            {
                return;
            }

            page.Output.Clear();
            page.Run = ToolRuns.Start(
                run => page.Work(run, text),
                (line, color) =>
                {
                    page.Output.Add(line, TerminalApp.ToColor(color));
                    NeedsRedraw = true;
                },
                () =>
                {
                    lastCells = page == current ? page.Run.Cells : lastCells;
                    page.Run = null;
                    UpdateButtons();
                });
            UpdateButtons();
        }

        private bool HasPermission(Page page, string text)
        {
            string target = page.Target?.Invoke(text);
            if (string.IsNullOrEmpty(target) || Permission.IsConfirmed(target))
            {
                return true;
            }

            if (page.AskedFor == target)
            {
                Permission.Confirm(target);
                return true;
            }

            page.AskedFor = target;
            page.Output.Clear();
            page.Output.Add(Permission.Question(target), TerminalApp.ToColor(ConsoleColor.Yellow));
            page.Output.Add($"If so, press {page.Start} again.", Theme.Text);
            NeedsRedraw = true;
            return false;
        }

        private void DrawMap(Canvas canvas, CellState[] cells)
        {
            const int Gap = 2;
            if (cells == null)
            {
                return;
            }

            int width = Width - ContentLeft - 12;
            int height = MapHeight - 12;

            // The largest squares that still fit
            int size = 18;
            while (size > 3 && (cells.Length + width / size - 1) / (width / size) * size > height)
            {
                size--;
            }

            int perRow = width / size;
            for (int i = 0; i < cells.Length; i++)
            {
                Color color = cells[i] switch
                {
                    CellState.Found => openColor,
                    CellState.Blocked => blockedColor,
                    CellState.Nothing => Theme.Raised,
                    _ => Theme.Background,
                };
                Theme.Fill(canvas, color, new Rectangle(ContentLeft + i % perRow * size, ResultsTop + i / perRow * size, size - Gap, size - Gap));
            }
        }

        // ---- Packets ----

        private int PacketRows => (Surface.Height - ResultsTop - PacketHexRows * monoHeight - 28) / PacketRowHeight;
        private int FirstPacket => Math.Max(0, packets.Length - PacketRows - packetScroll);

        private void ToggleCapture()
        {
            if (PacketCapture.IsRunning)
            {
                PacketCapture.Stop();
                startedCapture = false;
                return;
            }

            try
            {
                selectedPacket = null;
                packetScroll = 0;
                Typing = null;
                PacketCapture.Start();
                startedCapture = true;
                RefreshPackets();
            }
            catch (IOException e)
            {
                Desktop.Current.ShowToast(e.Message);
            }
        }

        private void RefreshPackets()
        {
            seenCount = PacketCapture.Count;
            string filter = input.Text.Trim();
            packets = Array.FindAll(PacketCapture.Snapshot(), packet => packet.Matches(filter));
            NeedsRedraw = true;
        }

        private void DrawPackets(Canvas canvas)
        {
            RefreshFilter();
            Theme.Fill(canvas, Theme.Background, new Rectangle(ContentLeft, ResultsTop, Width - ContentLeft - 12, PacketRows * PacketRowHeight));
            for (int row = 0; row < PacketRows && FirstPacket + row < packets.Length; row++)
            {
                PacketInfo packet = packets[FirstPacket + row];
                Rectangle area = new Rectangle(ContentLeft, ResultsTop + row * PacketRowHeight, Width - ContentLeft - 12, PacketRowHeight);
                if (packet == selectedPacket)
                {
                    Theme.Fill(canvas, Theme.Hover, area);
                }

                Color color = packet.IsOutgoing ? packetSentColor : Theme.Text;
                DrawColumn(canvas, packet.Time.ToString("HH:mm:ss"), 6, 64, Theme.Muted, area);
                DrawColumn(canvas, packet.Kind, 76, 54, color, area);
                DrawColumn(canvas, packet.From, 134, 126, color, area);
                DrawColumn(canvas, packet.To, 264, 126, color, area);
                DrawColumn(canvas, packet.Info, 394, area.Width - 400, color, area);
            }

            int hexTop = ResultsTop + PacketRows * PacketRowHeight + 10;
            if (selectedPacket == null)
            {
                string status = PacketCapture.IsRunning ? $"{seenCount} packets. Blue was sent by this PC." : "Press Start to begin.";
                canvas.DrawString(status, Theme.Sans, Theme.Small, Theme.Muted, ContentLeft, hexTop);
                return;
            }

            for (int row = 0; row < PacketHexRows && row * FileInspector.BytesPerRow < selectedPacket.Data.Length; row++)
            {
                int start = row * FileInspector.BytesPerRow;
                int count = Math.Min(FileInspector.BytesPerRow, selectedPacket.Data.Length - start);
                string text = FileInspector.HexRow(start, selectedPacket.Data.AsSpan(start, count));
                canvas.DrawString(text, Theme.Mono, Theme.MonoSize, Theme.Text, ContentLeft, hexTop + row * monoHeight);
            }
        }

        private void RefreshFilter()
        {
            if (shownFilter != input.Text)
            {
                shownFilter = input.Text;
                packetScroll = 0;
                RefreshPackets();
            }
        }

        private static void DrawColumn(Canvas canvas, string text, int left, int width, Color color, Rectangle row)
            => Theme.TextLeft(canvas, Theme.Fit(text, Theme.Sans, Theme.Small, width), Theme.Sans, Theme.Small, color, row.X + left, row);

        private void SavePackets()
        {
            try
            {
                string path = FileTools.FreePath(Storage.Home, "packets.pcap");
                File.WriteAllBytes(path, PacketCapture.ToPcap(packets));
                Desktop.Current.ShowToast($"Saved {packets.Length} packets in {path}. Wireshark can open it.");
            }
            catch (Exception e)
            {
                Desktop.Current.ShowToast("Not saved: " + e.Message);
            }
        }

        private static string FirstWord(string text) => text.Split(' ')[0];

        private static string AfterFirstWord(string text) => text.Substring(FirstWord(text).Length).Trim();
    }
}
