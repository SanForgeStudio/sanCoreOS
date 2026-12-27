/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;

namespace sanCore.web
{
    public static class WebAddress
    {
        /// <summary>
        /// The full address of a link on a page. .NET takes a link like "/news" for a file
        /// on the disk, so those need to be marked as a part of an address first.
        /// </summary>
        public static bool TryCombine(Uri page, string link, out Uri target)
        {
            target = null;
            UriKind kind = link.StartsWith('/') ? UriKind.Relative : UriKind.RelativeOrAbsolute;
            return Uri.TryCreate(link, kind, out Uri part) && Uri.TryCreate(page, part, out target);
        }
    }
}
