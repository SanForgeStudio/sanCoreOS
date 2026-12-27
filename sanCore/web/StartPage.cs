/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.Net;
using System.Text;
using sanCore.core;

namespace sanCore.web
{
    /// <summary>The pages of the browser itself: the start page with favorites, and the page that explains an error.</summary>
    public static class StartPage
    {
        public const string Address = "sancore:start";

        private const string FavoritesSetting = "browser favorites";
        private const string DefaultFavorites = "https://github.com/SanForgeStudio/sanCoreOS|https://en.wikipedia.org|https://text.npr.org|https://news.ycombinator.com";
        private const string Style = "body { background: #f4f5f8; color: #22242c } h1 { font-size: 30px } .card { background: #fff; padding: 14px; margin: 10px }"
            + " p.quiet { color: #666a78; font-size: 13px }";

        public static List<string> Favorites => Settings.GetList(FavoritesSetting, DefaultFavorites);

        public static bool IsFavorite(string address) => Favorites.Contains(address);

        /// <summary>Adds the page to the favorites, or takes it away when it is one already.</summary>
        public static void ToggleFavorite(string address)
        {
            List<string> favorites = Favorites;
            if (!favorites.Remove(address))
            {
                favorites.Add(address.Replace("|", "%7C"));
            }

            Settings.SetList(FavoritesSetting, favorites);
        }

        public static string SearchAddress(string text) => "https://html.duckduckgo.com/html/?q=" + WebUtility.UrlEncode(text);

        public static string Html()
        {
            StringBuilder list = new StringBuilder();
            foreach (string favorite in Favorites)
            {
                string label = favorite.Replace("https://", "").Replace("http://", "").TrimEnd('/');
                list.Append("<p><a href=\"").Append(WebUtility.HtmlEncode(favorite)).Append("\">").Append(WebUtility.HtmlEncode(label)).Append("</a></p>");
            }

            return Page("Start page", "<br><center><h1>sanCore Internet</h1>"
                + "<form action='https://html.duckduckgo.com/html/'><input name=q size=44 placeholder='Search with DuckDuckGo'> <button>Search</button></form></center>"
                + "<br><div class=card><h3>Favorites</h3>" + list + "</div>"
                + "<p class=quiet>This browser shows text, pictures, tables and forms. It does not run JavaScript and does not keep cookies, "
                + "so sites that need those, such as YouTube, or sites you sign in to, do not work.</p>");
        }

        public static string ErrorHtml(string address, string reason)
        {
            const string Secure = "https://";
            string other = !address.StartsWith(Secure, StringComparison.Ordinal) ? "" : "<p class=quiet>Is this something on your own network, such as a printer or a router? "
                + "<a href=\"http://" + WebUtility.HtmlEncode(address.Substring(Secure.Length)) + "\">Open it without a secure connection</a>. Do not type passwords there.</p>";
            return Page("Cannot open this page", "<br><h1>Cannot open this page</h1><div class=card><p><b>" + WebUtility.HtmlEncode(address) + "</b></p><p>"
                + WebUtility.HtmlEncode(reason) + "</p></div><p class=quiet>Check the address and the network cable, and then press Reload.</p>" + other);
        }

        private static string Page(string title, string body)
            => "<html><head><title>" + title + "</title><style>" + Style + "</style></head><body>" + body + "</body></html>";
    }
}
