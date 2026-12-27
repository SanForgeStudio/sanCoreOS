/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net;
using Cosmos.Kernel.System.Graphics;
using Cosmos.Kernel.System.Graphics.Fonts;
using Cosmos.Kernel.System.Input;
using sanCore.hardware;
using sanCore.core;
using sanCore.gui;
using sanCore.web;

namespace sanCore.apps
{
    /// <summary>The Internet app: a browser for pages without JavaScript.</summary>
    public sealed class BrowserApp : Window
    {
        private const int ToolbarHeight = 48;
        private const int StatusHeight = 24;
        private const int ScrollBarWidth = 10;
        private const int ScrollStep = 60;
        private const int WidestWindow = 1000;
        private const int HighestWindow = 700;
        private const int MostForwards = 5;
        private const int KeptPages = 4;
        private const ulong MemoryToKeepMB = 200;
        private const int LayoutPauseMs = 700;
        private const int LargestPage = 8 * 1024 * 1024;

        /// <summary>A place in the history. The page itself is dropped after a while, and then loaded again.</summary>
        private sealed class Visit
        {
            public string Address;
            public WebPage Page;
            public int Scroll;
        }

        private readonly List<Visit> visits = new List<Visit>();
        private readonly TextField address;
        private readonly Button backButton;
        private readonly Button forwardButton;
        private readonly Button favoriteButton;
        private int currentVisit = -1;
        private WebPage page;
        private int scroll;
        private int loadNumber; // goes up with every new page, so that late answers for an old one are ignored
        private int forwards;
        private string loading; // what is being loaded, or null
        private string status = "";
        private bool isSecure;
        private bool needsLayout;
        private long lastLayout;
        private PageItem pointedAt;
        private FormControl typingIn;
        private bool draggingBar;

        public BrowserApp() : this(StartPage.Address)
        {
        }

        public BrowserApp(string openAddress)
            : base(AppList.Internet, Math.Min(WidestWindow, Desktop.Current.WorkArea.Width - 24), Math.Min(HighestWindow, Desktop.Current.WorkArea.Height - 48))
        {
            backButton = AddTool("←", 8, () => GoTo(currentVisit - 1));
            forwardButton = AddTool("→", 48, () => GoTo(currentVisit + 1));
            AddTool("↻", 88, Reload);
            AddTool("⌂", 128, () => Navigate(StartPage.Address));
            favoriteButton = AddTool("☆", Width - 44, ToggleFavorite);
            address = new TextField { Hint = "Search or type a web address", Area = new Rectangle(172, 7, Width - 226, 34), OnEnter = OpenTyped };
            Fields.Add(address);
            Navigate(openAddress);
        }

        private int ViewHeight => Surface.Height - ToolbarHeight - StatusHeight;
        private int PageWidth => Width - ScrollBarWidth;
        private int LastScroll => Math.Max(0, (page?.Layout?.Height ?? 0) - ViewHeight);

        public static bool CanShow(string path)
        {
            string extension = Path.GetExtension(path).ToLowerInvariant();
            return extension is ".html" or ".htm" or ".png" or ".jpg" or ".jpeg";
        }

        public static void OpenFile(string path) => Desktop.Current.Open(new BrowserApp(new Uri("file://" + path).AbsoluteUri));

        // Loading

        private void OpenTyped()
        {
            string text = address.Text.Trim();
            if (text == "")
            {
                return;
            }

            Typing = null;
            bool isAddress = text.Contains("://") || text == StartPage.Address || (!text.Contains(' ') && (text.Contains('.') || text.StartsWith("localhost", StringComparison.Ordinal)));
            if (!isAddress)
            {
                text = StartPage.SearchAddress(text);
            }
            else if (!text.Contains(':') || !text.Contains("://"))
            {
                text = text == StartPage.Address ? text : "https://" + text;
            }

            Navigate(text);
        }

        private void Navigate(string target, string form = null, bool isForward = false)
        {
            if (!isForward)
            {
                forwards = 0;
            }

            if (page != null && form == null && SamePage(target, page.Address) && target.Contains('#'))
            {
                ScrollToPlace(target);
                return;
            }

            NoteScroll();
            Load(target, form, loaded => AddVisit(loaded));
        }

        private void GoTo(int visit)
        {
            if (visit < 0 || visit >= visits.Count)
            {
                return;
            }

            NoteScroll();
            currentVisit = visit;
            Visit chosen = visits[visit];
            if (chosen.Page != null)
            {
                loadNumber++;
                loading = null;
                Show(chosen.Page, chosen.Scroll);
                return;
            }

            Load(chosen.Address, null, loaded =>
            {
                chosen.Page = loaded;
                Show(loaded, chosen.Scroll);
            });
        }

        private void Reload()
        {
            if (loading != null)
            {
                // The same button stops a page that takes too long
                loadNumber++;
                loading = null;
                status = "Stopped";
            }
            else if (currentVisit >= 0)
            {
                visits[currentVisit].Page = null;
                GoTo(currentVisit);
            }
        }

        private void Load(string target, string form, Action<WebPage> loaded)
        {
            int number = ++loadNumber;
            address.Text = target == StartPage.Address ? "" : target;
            NeedsRedraw = true;
            if (target == StartPage.Address)
            {
                loaded(new WebPage(target, StartPage.Html(), PageWidth));
                return;
            }

            if (target.StartsWith("file:", StringComparison.Ordinal))
            {
                LoadFile(target, number, loaded);
                return;
            }

            loading = "Opening " + HostOf(target) + "...";
            PageRequest request = new PageRequest { Address = target, Form = form, AcceptErrorPages = true };
            Network.Fetch(request, download =>
            {
                if (number == loadNumber)
                {
                    Receive(download, number, loaded);
                }
            }, reason => Fail(target, reason, number, loaded));
        }

        private void LoadFile(string target, int number, Action<WebPage> loaded)
        {
            string path = Uri.UnescapeDataString(new Uri(target).AbsolutePath);
            try
            {
                if (new FileInfo(path).Length > Network.MaxDownloadBytes)
                {
                    throw new IOException("This file is too large for the browser");
                }

                Receive(new Download { Url = target, FileName = FileTools.NameOf(path), Data = File.ReadAllBytes(path) }, number, loaded);
            }
            catch (Exception e)
            {
                Fail(target, e.Message, number, loaded);
            }
        }

        private void Fail(string target, string reason, int number, Action<WebPage> loaded)
        {
            if (number == loadNumber && Desktop.IsOpen)
            {
                loading = null;
                loaded(new WebPage(target, StartPage.ErrorHtml(target, reason), PageWidth) { IsError = true });
            }
        }

        /// <summary>Decides from the kind of file what to do with it.</summary>
        private void Receive(Download download, int number, Action<WebPage> loaded)
        {
            string type = KindOf(download);
            if (type is "html" or "text" && download.Data.Length > LargestPage)
            {
                type = "file";
            }

            string html;
            switch (type)
            {
                case "html":
                    html = null;
                    break;
                case "image":
                    html = "<title>" + WebUtility.HtmlEncode(download.FileName) + "</title><img src=\"" + WebUtility.HtmlEncode(download.Url) + "\">";
                    break;
                case "text":
                    html = "";
                    break;
                default:
                    loading = null;
                    Save(download);
                    return;
            }

            loading = "Reading the page...";
            int width = PageWidth;
            Background.Run(() =>
            {
                string text = html ?? WebPage.Decode(download.Data, download.ContentType);
                if (type == "text")
                {
                    text = "<title>" + WebUtility.HtmlEncode(download.FileName) + "</title><pre>" + WebUtility.HtmlEncode(WebPage.Decode(download.Data, download.ContentType)) + "</pre>";
                }

                WebPage read = new WebPage(download.Url, text, width);
                if (type == "image")
                {
                    read.AddImage(new Uri(download.Url).AbsoluteUri, PageImage.Read(download.Data, width));
                }

                return read;
            }, (read, error) =>
            {
                if (number != loadNumber)
                {
                    return;
                }

                loading = null;
                if (error != null)
                {
                    Fail(download.Url, error.Message, number, loaded);
                    return;
                }

                loaded(read);
                if (type == "html")
                {
                    LoadParts(read, number);
                }

                if (read.Forward != null && forwards++ < MostForwards)
                {
                    Navigate(read.Forward, null, true);
                }
            });
        }

        private static string KindOf(Download download)
        {
            string type = download.ContentType.ToLowerInvariant();
            string extension = Path.GetExtension(download.FileName).ToLowerInvariant();
            if (PageImage.CanRead(download.Data))
            {
                return "image";
            }

            if (type.Contains("html") || type.Contains("xhtml") || (type == "" && extension is ".html" or ".htm"))
            {
                return "html";
            }

            bool isText = type.StartsWith("text/", StringComparison.Ordinal) || type.Contains("json") || type.Contains("xml") || type.Contains("javascript");
            return isText && !AppPackage.IsPackage(download.FileName) ? "text" : "file";
        }

        private void Save(Download download)
        {
            try
            {
                string folder = FileTools.Join(Volumes.ForSaving.Path, "Downloads");
                Directory.CreateDirectory(folder);
                string path = FileTools.FreePath(folder, download.FileName);
                File.WriteAllBytes(path, download.Data);
                status = "Saved " + path;
                Desktop.Current.ShowToast(status);
                if (AppPackage.IsPackage(path))
                {
                    InstallerApp.OpenFile(path);
                }
            }
            catch (Exception e)
            {
                status = "Could not save " + download.FileName + ": " + e.Message;
            }

            address.Text = page == null || page.Address == StartPage.Address ? "" : page.Address;
            NeedsRedraw = true;
        }

        /// <summary>Gets the styles and then the pictures, one after the other, while the page can be read already.</summary>
        private void LoadParts(WebPage target, int number)
        {
            Queue<string> styles = new Queue<string>(target.StyleAddresses);
            Queue<string> images = new Queue<string>(target.ImageAddresses);
            bool hasNewStyles = false;
            Next();

            void Next()
            {
                if (number != loadNumber || !Desktop.IsOpen)
                {
                    return;
                }

                NeedsRedraw = true;
                if (styles.Count > 0)
                {
                    string style = styles.Dequeue();
                    status = "Loading styles...";
                    Get(style, download =>
                    {
                        target.AddStyle(style, WebPage.Decode(download.Data, download.ContentType));
                        hasNewStyles = true;
                        Next();
                    });
                }
                else if (hasNewStyles)
                {
                    hasNewStyles = false;
                    Background.Run(target.MakeSheet, (sheet, error) =>
                    {
                        if (error == null)
                        {
                            target.Use(sheet);
                            needsLayout |= target == page;
                        }

                        Next();
                    });
                }
                else if (images.Count > 0 && SystemInfo.FreeMemoryMB > MemoryToKeepMB)
                {
                    string image = images.Dequeue();
                    status = "Loading pictures, " + (images.Count + 1) + " to go...";
                    Get(image, download => Background.Run(() => PageImage.Read(download.Data, PageWidth), (read, error) =>
                    {
                        if (error == null)
                        {
                            target.AddImage(image, read);
                            needsLayout |= target == page;
                        }

                        Next();
                    }));
                }
                else
                {
                    status = "";
                    lastLayout = 0; // show the last ones now
                }
            }

            void Get(string part, Action<Download> done)
            {
                if (!part.StartsWith("file:", StringComparison.Ordinal))
                {
                    Network.Fetch(part, done, reason => Next());
                    return;
                }

                string path = Uri.UnescapeDataString(new Uri(part).AbsolutePath);
                if (File.Exists(path))
                {
                    done(new Download { Url = part, FileName = path, Data = File.ReadAllBytes(path) });
                }
                else
                {
                    Next();
                }
            }
        }

        private void AddVisit(WebPage loaded)
        {
            visits.RemoveRange(currentVisit + 1, visits.Count - currentVisit - 1);
            visits.Add(new Visit { Address = loaded.Address, Page = loaded });
            currentVisit = visits.Count - 1;
            for (int i = 0; i < visits.Count - KeptPages; i++)
            {
                visits[i].Page = null;
            }

            Show(loaded, 0);
            if (loaded.Address.Contains('#'))
            {
                ScrollToPlace(loaded.Address);
            }
        }

        private void Show(WebPage shown, int scrollTo)
        {
            page = shown;
            typingIn = null;
            pointedAt = null;
            status = "";
            isSecure = shown.Address.StartsWith("https:", StringComparison.Ordinal);
            address.Text = shown.Address == StartPage.Address ? "" : shown.Address;
            MakeLayout();
            scroll = Math.Clamp(scrollTo, 0, LastScroll);
            NeedsRedraw = true;
        }

        private void MakeLayout()
        {
            page.MakeLayout();
            needsLayout = false;
            lastLayout = Environment.TickCount64;
            scroll = Math.Min(scroll, LastScroll);
            pointedAt = null;
            NeedsRedraw = true;
        }

        private void NoteScroll()
        {
            if (currentVisit >= 0)
            {
                visits[currentVisit].Scroll = scroll;
            }
        }

        private void ScrollToPlace(string target)
        {
            string name = Uri.UnescapeDataString(target.Substring(target.IndexOf('#') + 1));
            if (name == "" || page.Layout.Places.ContainsKey(name))
            {
                ScrollTo(name == "" ? 0 : page.Layout.Places[name]);
            }
        }

        private static bool SamePage(string first, string second) => first.Split('#')[0] == second.Split('#')[0];

        private static string HostOf(string target) => Uri.TryCreate(target, UriKind.Absolute, out Uri uri) ? uri.Host : target;

        // Input

        public override void Frame()
        {
            if (needsLayout && Environment.TickCount64 - lastLayout >= LayoutPauseMs)
            {
                MakeLayout();
            }

            if (draggingBar)
            {
                if (!PointerIsDown || PointerY < 0)
                {
                    draggingBar = false;
                    return;
                }

                ScrollTo((PointerY - ToolbarHeight) * (LastScroll + ViewHeight) / ViewHeight - ViewHeight / 2);
                return;
            }

            PageItem under = ItemAt(PointerX, PointerY);
            if (under?.Link != pointedAt?.Link)
            {
                NeedsRedraw = true;
            }

            pointedAt = under;
        }

        public override void Scrolled(int lines) => ScrollTo(scroll + lines * ScrollStep);

        private void ScrollTo(int place)
        {
            int target = Math.Clamp(place, 0, LastScroll);
            NeedsRedraw |= target != scroll;
            scroll = target;
        }

        protected override void Clicked(int x, int y)
        {
            typingIn = null;
            if (x >= PageWidth && y >= ToolbarHeight)
            {
                draggingBar = true;
                return;
            }

            PageItem item = ItemAt(x, y);
            if (item?.Control != null)
            {
                Use(item.Control);
            }
            else if (item?.Link != null)
            {
                Follow(item.Link);
            }
        }

        private void Follow(string link)
        {
            if (page.Resolve(link) is string target)
            {
                Navigate(target);
            }
            else
            {
                status = link.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase) ? "This link needs JavaScript, which this browser does not run" : "This link cannot be opened here";
            }
        }

        public override IReadOnlyList<gui.MenuItem> RightClicked(int x, int y)
        {
            PageItem item = ItemAt(x, y);
            if (item?.Link != null && page.Resolve(item.Link) is string target)
            {
                return new[]
                {
                    new gui.MenuItem("Open", () => Navigate(target)),
                    new gui.MenuItem("Open in new window", () => Desktop.Current.Open(new BrowserApp(target))),
                    new gui.MenuItem("Add to favorites", () => AddFavorite(target)),
                };
            }

            return y < ToolbarHeight ? null : new[]
            {
                new gui.MenuItem("Back", () => GoTo(currentVisit - 1)),
                new gui.MenuItem("Reload", Reload),
                new gui.MenuItem("Save page", SavePage),
            };
        }

        private void Use(FormControl control)
        {
            NeedsRedraw = true;
            switch (control.Kind)
            {
                case ControlKind.CheckBox:
                    control.IsChecked = !control.IsChecked;
                    break;
                case ControlKind.Radio:
                    foreach (FormControl other in page.Controls)
                    {
                        if (other.Kind == ControlKind.Radio && other.Form == control.Form && other.Name == control.Name)
                        {
                            other.IsChecked = other == control;
                        }
                    }

                    break;
                case ControlKind.Select:
                    List<gui.MenuItem> choices = new List<gui.MenuItem>();
                    foreach ((string label, string value) in control.Choices)
                    {
                        choices.Add(new gui.MenuItem(label, () =>
                        {
                            control.Value = value;
                            NeedsRedraw = true;
                        }));
                    }

                    Desktop.Current.ShowMenu(choices);
                    break;
                case ControlKind.Button:
                    Submit(control);
                    break;
                default:
                    typingIn = control;
                    break;
            }
        }

        private void Submit(FormControl control)
        {
            if (page.Submit(control) is (string target, var form))
            {
                bool leaksPassword = false;
                foreach (FormControl other in page.Controls)
                {
                    leaksPassword |= other.Form == control.Form && other.Kind == ControlKind.Password && other.Value != "" && !target.StartsWith("https:", StringComparison.Ordinal);
                }

                if (leaksPassword)
                {
                    status = "Not sent: this page would send your password without a lock on it";
                    return;
                }

                Navigate(target, form);
            }
            else
            {
                status = "This button needs JavaScript, which this browser does not run";
            }
        }

        public override void KeyPressed(KeyEvent key)
        {
            if (typingIn != null)
            {
                TypeIn(key);
                return;
            }

            switch (key.Key)
            {
                case Key.DownArrow:
                    Scrolled(1);
                    break;
                case Key.UpArrow:
                    Scrolled(-1);
                    break;
                case Key.PageDown or Key.Spacebar:
                    ScrollTo(scroll + ViewHeight - ScrollStep);
                    break;
                case Key.PageUp:
                    ScrollTo(scroll - ViewHeight + ScrollStep);
                    break;
                case Key.Home:
                    ScrollTo(0);
                    break;
                case Key.End:
                    ScrollTo(LastScroll);
                    break;
                case Key.Backspace:
                    GoTo(currentVisit - 1);
                    break;
            }
        }

        private void TypeIn(KeyEvent key)
        {
            NeedsRedraw = true;
            string value = typingIn.Value;
            switch (key.Key)
            {
                case Key.Escape:
                    typingIn = null;
                    break;
                case Key.Enter or Key.NumEnter:
                    Submit(typingIn);
                    break;
                case Key.Backspace:
                    typingIn.Value = value == "" ? "" : value.Substring(0, value.Length - 1);
                    break;
                default:
                    if (key.KeyChar >= ' ')
                    {
                        typingIn.Value += key.KeyChar;
                    }

                    break;
            }
        }

        private void SavePage()
        {
            if (page.Address.StartsWith("http", StringComparison.Ordinal))
            {
                status = "Saving...";
                Network.Fetch(page.Address, Save, reason => status = "Could not save: " + reason);
            }
        }

        private void ToggleFavorite()
        {
            if (page != null && page.Address != StartPage.Address)
            {
                StartPage.ToggleFavorite(page.Address);
            }
        }

        private void AddFavorite(string target)
        {
            if (!StartPage.IsFavorite(target))
            {
                StartPage.ToggleFavorite(target);
            }
        }

        private PageItem ItemAt(int x, int y)
        {
            if (page?.Layout == null || x < 0 || x >= PageWidth || y < ToolbarHeight || y >= Surface.Height - StatusHeight)
            {
                return null;
            }

            int pageY = y - ToolbarHeight + scroll;
            List<PageItem> items = page.Layout.Items;
            for (int i = items.Count - 1; i >= 0; i--)
            {
                if ((items[i].Link != null || items[i].Control != null) && items[i].Area.Contains(x, pageY))
                {
                    return items[i];
                }
            }

            return null;
        }

        // Drawing

        protected override void Draw(Canvas canvas)
        {
            canvas.Clear(page?.Layout.Background ?? Color.White);
            if (page != null)
            {
                foreach (PageItem item in page.Layout.Items)
                {
                    int y = item.Area.Y - scroll + ToolbarHeight;
                    if (y < Surface.Height && y + item.Area.Height > 0)
                    {
                        DrawItem(canvas, item, new Rectangle(item.Area.X, y, Math.Min(item.Area.Width, PageWidth - item.Area.X), item.Area.Height));
                    }
                }
            }

            DrawBar(canvas);
            Theme.Fill(canvas, Theme.Panel, new Rectangle(0, 0, Width, ToolbarHeight));
            backButton.Color = currentVisit > 0 ? Theme.Raised : Theme.Panel;
            forwardButton.Color = currentVisit < visits.Count - 1 ? Theme.Raised : Theme.Panel;
            favoriteButton.Label = page != null && StartPage.IsFavorite(page.Address) ? "★" : "☆";

            Rectangle bottom = new Rectangle(0, Surface.Height - StatusHeight, Width, StatusHeight);
            Theme.Fill(canvas, Theme.Panel, bottom);
            string text = loading ?? (pointedAt?.Link != null ? page.Resolve(pointedAt.Link) ?? pointedAt.Link : status);
            Theme.TextLeft(canvas, Theme.Fit(text, Theme.Sans, Theme.Small, Width - 130), Theme.Sans, Theme.Small, Theme.Muted, 10, bottom);
            if (page is { IsError: false } && page.Address.StartsWith("http", StringComparison.Ordinal))
            {
                Theme.TextLeft(canvas, isSecure ? "Secure" : "Not secure", Theme.Bold, Theme.Small, isSecure ? Theme.Good : CodeApp.ErrorColor, Width - 90, bottom);
            }
        }

        private void DrawBar(Canvas canvas)
        {
            const int ShortestHandle = 24;
            int total = LastScroll + ViewHeight;
            int handle = Math.Max(ShortestHandle, ViewHeight * ViewHeight / total);
            int place = LastScroll == 0 ? 0 : (int)((long)(ViewHeight - handle) * scroll / LastScroll);
            Theme.Fill(canvas, Theme.Panel, new Rectangle(PageWidth, ToolbarHeight, ScrollBarWidth, ViewHeight));
            if (LastScroll > 0)
            {
                Theme.Fill(canvas, Theme.Hover, new Rectangle(PageWidth + 1, ToolbarHeight + place, ScrollBarWidth - 2, handle));
            }
        }

        private void DrawItem(Canvas canvas, PageItem item, Rectangle area)
        {
            if (item.Control != null)
            {
                DrawControl(canvas, item.Control, area);
            }
            else if (item.Image != null)
            {
                item.Image.Draw(canvas, area.X, area.Y, item.Area.Width, area.Height, item.Behind);
            }
            else if (item.Text != null)
            {
                if (item.Background is Color background)
                {
                    Theme.Fill(canvas, background, new Rectangle(area.X - 2, area.Y, area.Width + 4, area.Height));
                }

                canvas.DrawString(item.Text, item.Font, item.Size, item.Color, area.X, area.Y);
                if (item.IsUnderlined)
                {
                    int thickness = item.Link != null && item.Link == pointedAt?.Link ? 2 : 1;
                    Theme.Fill(canvas, item.Color, new Rectangle(area.X, area.Bottom - 3, area.Width, thickness));
                }
            }
            else
            {
                Theme.Fill(canvas, item.Color, area);
            }
        }

        private void DrawControl(Canvas canvas, FormControl control, Rectangle area)
        {
            const int Padding = 8;
            bool isActive = control == typingIn;
            Color border = isActive ? Theme.Accent : Color.FromArgb(140, 142, 152);
            Theme.Fill(canvas, border, area);
            Rectangle inside = Rectangle.Inflate(area, -1, -1);
            Theme.Fill(canvas, control.Kind == ControlKind.Button ? Color.FromArgb(226, 228, 234) : Color.White, inside);
            switch (control.Kind)
            {
                case ControlKind.CheckBox or ControlKind.Radio:
                    if (control.IsChecked)
                    {
                        Theme.Fill(canvas, Theme.Accent, Rectangle.Inflate(area, -5, -5));
                    }

                    break;
                case ControlKind.Button:
                    Theme.TextCentered(canvas, control.Label, Theme.Sans, Theme.Normal, Color.Black, inside);
                    break;
                default:
                    int room = area.Width - 2 * Padding - (control.Kind == ControlKind.Select ? 16 : 0);
                    bool showsHint = control.Label == "" && !isActive;
                    string text = showsHint ? control.Hint : control.Label + (isActive ? "|" : "");
                    text = isActive ? EndOf(text, room) : Theme.Fit(text, Theme.Sans, Theme.Normal, room);
                    Theme.TextLeft(canvas, text, Theme.Sans, Theme.Normal, showsHint ? Color.Gray : Color.Black, area.X + Padding, inside);
                    if (control.Kind == ControlKind.Select)
                    {
                        Theme.TextLeft(canvas, "▼", Theme.Symbols, Theme.Small, Color.DimGray, area.Right - 20, inside);
                    }

                    break;
            }
        }

        /// <summary>The end of long text, where the typing happens.</summary>
        private static string EndOf(string text, int room)
        {
            TrueTypeFont font = Theme.Sans;
            while (text.Length > 1 && font.MeasureString(text, Theme.Normal) > room)
            {
                text = text.Substring(1);
            }

            return text;
        }

        private Button AddTool(string symbol, int x, Action run)
        {
            Button button = new Button { Label = symbol, Font = Theme.Symbols, TextSize = 20, Area = new Rectangle(x, 7, 36, 34), OnClick = run };
            Buttons.Add(button);
            return button;
        }
    }
}
