/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Drawing;
using System.IO;
using Cosmos.Kernel.System.Graphics;
using Cosmos.Kernel.System.Network;
using sanCore.core;
using sanCore.gui;

namespace sanCore.apps
{
    /// <summary>Shows the connection and downloads files. The browser comes in a later stage.</summary>
    public sealed class NetworkApp : Window
    {
        private readonly TextField address;
        private string message = "Files are saved in " + Storage.Home + ", where the Files app can copy them to a disk.";
        private bool downloading;

        public NetworkApp() : base("Internet", 560, 330)
        {
            address = new TextField
            {
                Hint = "Web address to download, such as example.com",
                Area = new Rectangle(20, 200, 400, 34),
                OnEnter = Start,
            };
            Fields.Add(address);

            Buttons.Add(new Button
            {
                Label = "Download",
                Color = Theme.Accent,
                HoverColor = Theme.AccentHover,
                Area = new Rectangle(430, 200, 110, 34),
                OnClick = Start,
            });
        }

        public override void Tick() => NeedsRedraw = true;

        protected override void Draw(Canvas canvas)
        {
            canvas.Clear(Theme.Panel);
            canvas.DrawFilledCircle(Network.IsConnected ? Theme.Good : Theme.Border, 30, 35, 7);
            canvas.DrawString(Network.Status, Theme.Bold, Theme.Large, Theme.Text, 48, 20);

            IPConfig config = Network.Config;
            DrawFact(canvas, 0, "Network card", Network.HasAdapter ? NetworkManager.Primary.Name : "Wi-Fi is not supported, use a cable");
            DrawFact(canvas, 1, "Address", config?.Address.ToString() ?? "None");
            DrawFact(canvas, 2, "Router", config?.DefaultGateway.ToString() ?? "None");
            DrawFact(canvas, 3, "DNS server", DnsConfig.Nameservers.Count > 0 ? DnsConfig.Nameservers[0].ToString() : "None");

            canvas.DrawString(Theme.Fit(message, Theme.Sans, Theme.Small, Width - 40), Theme.Sans, Theme.Small, Theme.Muted, 20, 252);
        }

        private static void DrawFact(Canvas canvas, int row, string label, string value)
        {
            int y = 66 + row * 28;
            canvas.DrawString(label, Theme.Sans, Theme.Normal, Theme.Muted, 20, y);
            canvas.DrawString(value, Theme.Sans, Theme.Normal, Theme.Text, 150, y);
        }

        private void Start()
        {
            string url = address.Text.Trim();
            if (url == "" || downloading)
            {
                return;
            }

            downloading = true;
            message = "Downloading...";
            Network.Fetch(url, Save, reason => Finish("Download failed: " + reason));
        }

        private void Save(Download result)
        {
            try
            {
                string savedPath = FileTools.FreePath(Storage.Home, result.FileName);
                File.WriteAllBytes(savedPath, result.Data);
                Finish($"Saved {savedPath}, {result.Data.Length} bytes");
            }
            catch (Exception e)
            {
                Finish("Could not save: " + e.Message);
            }
        }

        private void Finish(string text)
        {
            downloading = false;
            message = text;
            NeedsRedraw = true;
        }
    }
}
