/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace sanCore.web
{
    /// <summary>A page with everything that belongs to it: styles, pictures and what the user filled in.</summary>
    public sealed class WebPage
    {
        private const int MostStyleSheets = 8;
        private const int MostImages = 60;

        private readonly Dictionary<HtmlNode, FormControl> controls = new Dictionary<HtmlNode, FormControl>();
        private readonly Dictionary<string, PageImage> images = new Dictionary<string, PageImage>();
        private readonly Dictionary<string, string> styleTexts = new Dictionary<string, string>();
        private readonly Uri baseAddress;
        private readonly int width;
        private StyleSheet sheet;

        /// <summary>Reads a page. Slow for a large one, so not for the main thread.</summary>
        public WebPage(string address, string html, int width)
        {
            Address = address;
            this.width = width;
            Root = HtmlParser.Parse(html);
            Title = Root.Find("title")?.InnerText() ?? "";
            baseAddress = new Uri(address);
            if (Root.Find("base") is HtmlNode given && WebAddress.TryCombine(baseAddress, given.Get("href"), out Uri other))
            {
                baseAddress = other;
            }

            CollectParts();
            sheet = MakeSheet();
        }

        public string Address { get; }
        public string Title { get; }

        /// <summary>Whether this is the page that says why the real one did not open.</summary>
        public bool IsError { get; init; }
        public HtmlNode Root { get; }
        public PageLayout Layout { get; private set; }
        public IEnumerable<FormControl> Controls => controls.Values;
        public List<string> StyleAddresses { get; } = new List<string>();
        public List<string> ImageAddresses { get; } = new List<string>();

        /// <summary>Where the page sends the browser by itself, or null.</summary>
        public string Forward { get; private set; }

        /// <summary>The full address of a link on this page, or null when it is not one.</summary>
        public string Resolve(string link)
        {
            link = link.Trim();
            if (!WebAddress.TryCombine(baseAddress, link, out Uri target))
            {
                return null;
            }

            // A page from the internet has no business with the files on this PC
            bool isAllowed = target.Scheme is "http" or "https" || (target.Scheme == "file" && baseAddress.Scheme == "file");
            return isAllowed ? target.AbsoluteUri : null;
        }

        public void AddStyle(string address, string css) => styleTexts[address] = css;

        public void AddImage(string address, PageImage image) => images[address] = image;

        /// <summary>Puts all styles in the order of the page. Slow with a lot of CSS, so not for the main thread.</summary>
        public StyleSheet MakeSheet()
        {
            StyleSheet made = new StyleSheet(width);
            foreach (HtmlNode node in Root.Descendants())
            {
                if (node.Tag == "style")
                {
                    made.Add(node.Children.Count > 0 ? node.Children[0].Text : "");
                }
                else if (IsStyleLink(node) && Resolve(node.Get("href")) is string address && styleTexts.TryGetValue(address, out string css))
                {
                    made.Add(css);
                }
            }

            return made;
        }

        public void Use(StyleSheet newSheet) => sheet = newSheet;

        public void MakeLayout() => Layout = PageLayout.Make(Root, width, sheet, ImageFor, ControlFor);

        /// <summary>The address and, for a POST form, the answers that belong to pressing a button or Enter.</summary>
        public (string Address, string Form)? Submit(FormControl pressed)
        {
            HtmlNode form = pressed.Form;
            if (form == null || Resolve(form.Has("action") ? form.Get("action") : Address) is not string target)
            {
                return null;
            }

            string answers = FormControl.Answers(controls.Values, form, pressed);
            if (form.Get("method").Equals("post", StringComparison.OrdinalIgnoreCase))
            {
                return (target, answers);
            }

            int question = target.IndexOfAny(new[] { '?', '#' });
            return ((question < 0 ? target : target.Substring(0, question)) + "?" + answers, null);
        }

        /// <summary>Text from a site, in the alphabet that the site says it uses.</summary>
        public static string Decode(byte[] data, string contentType)
        {
            const int HeadLength = 1024;
            string head = Encoding.Latin1.GetString(data, 0, Math.Min(HeadLength, data.Length));
            string hint = (contentType + " " + (contentType.Contains("charset", StringComparison.OrdinalIgnoreCase) ? "" : head)).ToLowerInvariant();
            bool isWestern = hint.Contains("charset=iso-8859-1") || hint.Contains("charset=windows-1252") || hint.Contains("charset=\"iso-8859-1")
                || hint.Contains("charset=\"windows-1252") || hint.Contains("charset=iso-8859-15");
            return isWestern ? Encoding.Latin1.GetString(data) : Encoding.UTF8.GetString(data).TrimStart('\uFEFF');
        }

        private void CollectParts()
        {
            foreach (HtmlNode node in Root.Descendants())
            {
                if (FormControl.For(node) is FormControl control)
                {
                    controls[node] = control;
                }
                else if (node.Tag == "img" && ImageAddresses.Count < MostImages && AddressOf(node) is string image && !ImageAddresses.Contains(image))
                {
                    ImageAddresses.Add(image);
                }
                else if (IsStyleLink(node) && StyleAddresses.Count < MostStyleSheets && Resolve(node.Get("href")) is string style)
                {
                    StyleAddresses.Add(style);
                }
                else if (node.Tag == "meta" && node.Get("http-equiv").Equals("refresh", StringComparison.OrdinalIgnoreCase))
                {
                    ReadForward(node.Get("content"));
                }
            }
        }

        private static bool IsStyleLink(HtmlNode node)
            => node.Tag == "link" && node.Get("rel").Equals("stylesheet", StringComparison.OrdinalIgnoreCase) && !node.Get("media").Contains("print");

        /// <summary>Reads "0; url=/next" and leaves out pages that only refresh themselves now and then.</summary>
        private void ReadForward(string content)
        {
            const double LongestWait = 10;
            int start = content.IndexOf("url=", StringComparison.OrdinalIgnoreCase);
            string wait = content.Split(';', ',')[0];
            if (start >= 0 && double.TryParse(wait, CultureInfo.InvariantCulture, out double seconds) && seconds <= LongestWait)
            {
                Forward ??= Resolve(content.Substring(start + 4).Trim('"', '\'', ' '));
            }
        }

        private string AddressOf(HtmlNode image)
        {
            string source = image.Get("src");
            if (source == "" || source.StartsWith("data:", StringComparison.Ordinal))
            {
                source = image.Get("data-src"); // filled in by a script on most sites
            }

            return source == "" ? null : Resolve(source);
        }

        private PageImage ImageFor(HtmlNode node) => AddressOf(node) is string address ? images.GetValueOrDefault(address) : null;

        private FormControl ControlFor(HtmlNode node) => controls.GetValueOrDefault(node);
    }
}
