/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using Cosmos.Kernel.System.Graphics;
using sanCore.core;
using sanCore.gui;

namespace sanCore.apps
{
    /// <summary>The App Store: every app in the catalog, with a button to install, update or open it.</summary>
    public sealed class StoreApp : Window
    {
        private const int HeaderHeight = 60;
        private const int FooterHeight = 34;
        private const int CardHeight = 92;
        private const int Columns = 2;
        private const int VisibleRows = 4;
        private const int Gap = 10;
        private const int IconSize = 56;
        private const int ActionWidth = 92;

        private readonly TextField search;
        private readonly Button refreshButton;
        private List<CatalogApp> shown = new List<CatalogApp>();
        private string shownSearch;
        private int seenCatalog = -1;
        private int seenPrograms = -1;
        private int scroll;
        private string loadingId;

        public StoreApp() : base("App Store", 800, HeaderHeight + VisibleRows * (CardHeight + Gap) + FooterHeight)
        {
            search = new TextField { Hint = "Search apps", Area = new Rectangle(Gap, 14, 420, 34), OnEnter = () => Typing = null };
            Fields.Add(search);
            refreshButton = new Button { Label = "Look for new apps", Area = new Rectangle(Width - 180, 14, 170, 34), OnClick = AppCatalog.Refresh };
            Buttons.Add(refreshButton);
            if (Network.IsConnected)
            {
                AppCatalog.Refresh();
            }
        }

        private int CardWidth => (Width - (Columns + 1) * Gap) / Columns;
        private int RowCount => (shown.Count + Columns - 1) / Columns;

        public override void Frame()
        {
            if (seenCatalog != AppCatalog.Version || seenPrograms != ProgramLibrary.Version || shownSearch != search.Text)
            {
                Refresh();
            }
        }

        public override void Scrolled(int lines)
        {
            scroll = Math.Clamp(scroll + lines, 0, Math.Max(0, RowCount - VisibleRows));
            PlaceButtons();
        }

        protected override void Draw(Canvas canvas)
        {
            canvas.Clear(Theme.Background);
            for (int i = scroll * Columns; i < Math.Min(shown.Count, (scroll + VisibleRows) * Columns); i++)
            {
                DrawCard(canvas, shown[i].Info, CardAt(i));
            }

            if (shown.Count == 0)
            {
                Theme.TextCentered(canvas, "No app matches this", Theme.Sans, Theme.Normal, Theme.Muted, new Rectangle(0, HeaderHeight, Width, CardHeight));
            }

            Rectangle footer = new Rectangle(0, Surface.Height - FooterHeight, Width, FooterHeight);
            Theme.Fill(canvas, Theme.Panel, footer);
            Theme.TextLeft(canvas, Theme.Fit(AppCatalog.Status, Theme.Sans, Theme.Small, Width - 24), Theme.Sans, Theme.Small, Theme.Muted, 12, footer);
        }

        private static void DrawCard(Canvas canvas, AppInfo info, Rectangle card)
        {
            Theme.FillRounded(canvas, Theme.Panel, card, 8);
            Icon.For(info).Draw(canvas, card.X + 16, card.Y + (card.Height - IconSize) / 2, IconSize);
            int left = card.X + 88;
            int width = card.Width - 88 - ActionWidth - 28;
            canvas.DrawString(Theme.Fit(info.Name, Theme.Bold, Theme.Normal, width), Theme.Bold, Theme.Normal, Theme.Text, left, card.Y + 12);
            canvas.DrawString(Theme.Fit(info.Publisher, Theme.Sans, 12, width), Theme.Sans, 12, Theme.Muted, left, card.Y + 32);
            int y = card.Y + 50;
            foreach (string line in Theme.Wrap(info.Description, Theme.Sans, 12, width).Take(2))
            {
                canvas.DrawString(line, Theme.Sans, 12, Theme.Text, left, y);
                y += 17;
            }
        }

        private Rectangle CardAt(int index) => new Rectangle(
            Gap + index % Columns * (CardWidth + Gap),
            HeaderHeight + (index / Columns - scroll) * (CardHeight + Gap),
            CardWidth,
            CardHeight);

        private void Refresh()
        {
            seenCatalog = AppCatalog.Version;
            seenPrograms = ProgramLibrary.Version;
            shownSearch = search.Text;
            string wanted = search.Text.Trim();
            shown = AppCatalog.All
                .Where(app => app.Info.Name.Contains(wanted, StringComparison.OrdinalIgnoreCase) || app.Info.Description.Contains(wanted, StringComparison.OrdinalIgnoreCase))
                .OrderBy(app => app.Info.Name)
                .ToList();
            Scrolled(0);
        }

        private void PlaceButtons()
        {
            Buttons.RemoveAll(button => button != refreshButton);
            for (int i = scroll * Columns; i < Math.Min(shown.Count, (scroll + VisibleRows) * Columns); i++)
            {
                CatalogApp app = shown[i];
                InstalledApp installed = InstalledApps.Find(app.Info.Id);
                bool isUpdate = installed != null && app.Info.CompareVersion(installed.Info.Version) > 0;
                Rectangle card = CardAt(i);
                bool isMain = installed == null || isUpdate;
                Buttons.Add(new Button
                {
                    Label = app.Info.Id == loadingId ? "Getting..." : installed == null ? "Install" : isUpdate ? "Update" : "Open",
                    Area = new Rectangle(card.Right - ActionWidth - 14, card.Y + (card.Height - 32) / 2, ActionWidth, 32),
                    Color = isMain ? Theme.Accent : Theme.Raised,
                    HoverColor = isMain ? Theme.AccentHover : Theme.Hover,
                    OnClick = () => Choose(app, isMain ? null : installed),
                });
            }

            NeedsRedraw = true;
        }

        private void Choose(CatalogApp app, InstalledApp installed)
        {
            if (installed != null)
            {
                AppList.Start(installed);
                return;
            }

            if (loadingId != null)
            {
                return;
            }

            loadingId = app.Info.Id;
            PlaceButtons();
            AppCatalog.Get(app, package => Loaded(() => InstallerApp.OpenFromStore(package)), reason => Loaded(() => Desktop.Current.ShowToast(reason)));
        }

        private void Loaded(Action next)
        {
            loadingId = null;
            PlaceButtons();
            next();
        }
    }
}
