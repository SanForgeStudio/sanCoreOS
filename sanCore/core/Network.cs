/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Authentication;
using System.Text;
using Cosmos.Kernel.System.Network;
using Cosmos.Network.Http;

namespace sanCore.core
{
    public sealed class Download
    {
        public string Url;
        public string FileName;
        public byte[] Data;
    }

    /// <summary>The wired internet connection, set up by itself, and downloads over it.</summary>
    public static class Network
    {
        private const int MaxRedirects = 5;
        private const int MaxDownloadBytes = 32 * 1024 * 1024;
        private const int RetryMs = 30000;
        private const int TimeoutSeconds = 30;

        private static bool connecting;
        private static long nextAttempt;
        private static string lastError;

        public static bool HasAdapter => NetworkManager.IsInitialized && NetworkManager.DeviceCount > 0;

        public static bool IsConnected => Config != null && NetworkManager.LinkUp;

        public static IPConfig Config => HasAdapter ? NetworkManager.Primary.IPConfig : null;

        public static string Status
        {
            get
            {
                if (!HasAdapter)
                {
                    return "No supported network card";
                }

                if (!NetworkManager.LinkUp)
                {
                    return "No network cable";
                }

                if (connecting)
                {
                    return "Connecting...";
                }

                return IsConnected ? "Connected" : lastError ?? "Not connected";
            }
        }

        /// <summary>Connects when there is a cable and no address yet. Safe to call every second.</summary>
        public static void KeepConnected()
        {
            if (!HasAdapter || connecting || IsConnected || !NetworkManager.LinkUp || Environment.TickCount64 < nextAttempt)
            {
                return;
            }

            connecting = true;
            Background.Run(() => new DhcpClient().SendDiscoverPacket() >= 0, (gotAddress, error) =>
            {
                connecting = false;
                nextAttempt = Environment.TickCount64 + RetryMs;
                lastError = gotAddress && error == null ? null : "The router gave no address. Trying again soon.";
            });
        }

        /// <summary>Fetches an address in the background; exactly one of the two callbacks runs, on the main thread.</summary>
        public static void Fetch(string address, Action<Download> done, Action<string> failed)
        {
            if (!IsConnected)
            {
                failed(Status);
                return;
            }

            Background.Run(() => FetchNow(address), (download, error) =>
            {
                if (error == null)
                {
                    done(download);
                }
                else
                {
                    failed(Explain(error));
                }
            });
        }

        private static Download FetchNow(string address)
        {
            if (!address.Contains("://"))
            {
                address = "https://" + address;
            }

            if (!Uri.TryCreate(address, UriKind.Absolute, out Uri uri) || (uri.Scheme != "https" && uri.Scheme != "http"))
            {
                throw new IOException("That is not a web address");
            }

            for (int hop = 0; hop <= MaxRedirects; hop++)
            {
                using HttpClient client = new HttpClient
                {
                    Timeout = TimeSpan.FromSeconds(TimeoutSeconds),
                    SslProtocols = SslProtocols.None, // the best both sides support, TLS 1.3 included
                };
                using HttpResponseMessage response = client.Get(uri.AbsoluteUri, HttpCompletionOption.ResponseHeadersRead);

                int status = (int)response.StatusCode;
                if (status is 301 or 302 or 303 or 307 or 308)
                {
                    uri = Redirect(uri, response);
                    continue;
                }

                if (!response.IsSuccessStatusCode)
                {
                    throw new IOException("The site answered " + status + " " + response.ReasonPhrase);
                }

                return new Download { Url = uri.AbsoluteUri, FileName = NameFor(uri), Data = ReadBody(response) };
            }

            throw new IOException("The site keeps redirecting");
        }

        private static Uri Redirect(Uri from, HttpResponseMessage response)
        {
            string location = null;
            if (response.Headers.TryGetValues("Location", out IEnumerable<string> values))
            {
                foreach (string value in values)
                {
                    location ??= value;
                }
            }

            if (location == null || !Uri.TryCreate(from, location, out Uri target))
            {
                throw new IOException("The site redirects to nowhere");
            }

            if (target.Scheme != "https" && target.Scheme != from.Scheme)
            {
                throw new IOException("The site redirects to an address that is not secure");
            }

            return target;
        }

        private static byte[] ReadBody(HttpResponseMessage response)
        {
            using MemoryStream body = new MemoryStream();
            Stream stream = response.Content.ReadAsStream();
            byte[] block = new byte[16 * 1024];
            int read;
            while ((read = stream.Read(block, 0, block.Length)) > 0)
            {
                body.Write(block, 0, read);
                if (body.Length > MaxDownloadBytes)
                {
                    throw new IOException("Larger than 32 MB, which sanCore cannot download yet");
                }
            }

            return body.ToArray();
        }

        private static string NameFor(Uri uri)
        {
            const int MaxLength = 60;
            string last = FileTools.NameOf(uri.AbsolutePath);
            StringBuilder name = new StringBuilder();
            foreach (char c in last)
            {
                if (name.Length < MaxLength)
                {
                    name.Append(char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_' ? c : '_');
                }
            }

            string result = name.ToString().Trim('.');
            return result == "" ? uri.Host + ".html" : result;
        }

        /// <summary>The actual reason behind an error, in one line.</summary>
        public static string Explain(Exception error)
        {
            // The innermost exception holds the actual reason
            while (error.InnerException != null)
            {
                error = error.InnerException;
            }

            return error.Message;
        }
    }
}
