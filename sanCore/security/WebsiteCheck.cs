/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using Cosmos.Network.Http;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.Tls;
using Org.BouncyCastle.Tls.Crypto.Impl.BC;
using Network = sanCore.core.Network;
using BcCertificate = Org.BouncyCastle.X509.X509Certificate;

namespace sanCore.security
{
    /// <summary>Looks at how well a website is protected: its certificate, its encryption and its security headers.</summary>
    public static class WebsiteCheck
    {
        private const int HttpsPort = 443;
        private const int TimeoutMs = 10000;
        private const int ExpiresSoonDays = 21;
        private const int WeakRsaBits = 2048;

        private static readonly (string Name, string Meaning)[] headers =
        {
            ("Strict-Transport-Security", "browsers always use the encrypted site"),
            ("Content-Security-Policy", "limits which scripts may run"),
            ("X-Content-Type-Options", "stops browsers guessing file types"),
            ("X-Frame-Options", "stops other sites showing it in a frame"),
            ("Referrer-Policy", "limits what other sites learn about visitors"),
        };

        public static void Run(ToolRun run, string site)
        {
            if (!Network.IsConnected)
            {
                throw new IOException(Network.Status);
            }

            (string host, int port) = Split(site);
            run.Print($"Checking {host}, port {port}...", ConsoleColor.DarkGray);

            ProtocolVersion[] modern = { ProtocolVersion.TLSv13, ProtocolVersion.TLSv12 };
            Probe probe = Connect(host, port, modern);
            if (probe.Chain == null)
            {
                run.Print("No modern encryption (TLS 1.2 or 1.3): " + probe.Problem, ConsoleColor.Red);
            }
            else
            {
                run.Print($"Encryption: {probe.Version}", ConsoleColor.Green);
                PrintCertificate(run, probe.Chain, host);
            }

            if (run.IsCancelled)
            {
                return;
            }

            Probe old = Connect(host, port, new[] { ProtocolVersion.TLSv11, ProtocolVersion.TLSv10 });
            run.Print(
                old.Chain != null ? $"It still accepts {old.Version}, which is outdated. Turn that off." : "Outdated encryption (TLS 1.0 and 1.1) is off",
                old.Chain != null ? ConsoleColor.Yellow : ConsoleColor.Green);

            if (!run.IsCancelled)
            {
                PrintHeaders(run, host, port);
            }
        }

        private static (string Host, int Port) Split(string site)
        {
            string text = site.Contains("://") ? site : "https://" + site;
            if (!Uri.TryCreate(text, UriKind.Absolute, out Uri uri) || uri.Host == "")
            {
                throw new IOException("Type a site, such as example.com");
            }

            // For http://site the interesting question is still how its encrypted side does
            return (uri.Host, uri.Scheme == "http" && uri.IsDefaultPort ? HttpsPort : uri.Port);
        }

        private static void PrintCertificate(ToolRun run, BcCertificate[] chain, string host)
        {
            BcCertificate certificate = chain[0];
            string problem = CertificateVerifier.Verify(chain, host, CertificateManager.GetTrustedCertificates(), DateTime.UtcNow);
            run.Print(problem == null ? "Certificate: trusted" : "Certificate: NOT trusted. " + problem, problem == null ? ConsoleColor.Green : ConsoleColor.Red);
            run.Print("    For      " + certificate.SubjectDN);
            run.Print("    From     " + certificate.IssuerDN);

            int days = (int)(certificate.NotAfter - DateTime.UtcNow).TotalDays;
            run.Print($"    Valid    {certificate.NotBefore:yyyy-MM-dd} to {certificate.NotAfter:yyyy-MM-dd}, {days} days left", days < ExpiresSoonDays ? ConsoleColor.Yellow : ConsoleColor.Gray);
            run.Print($"    Signed   {certificate.SigAlgName}");

            AsymmetricKeyParameter key = certificate.GetPublicKey();
            if (key is RsaKeyParameters rsa)
            {
                int bits = rsa.Modulus.BitLength;
                run.Print($"    Key      RSA, {bits} bits" + (bits < WeakRsaBits ? ", too short" : ""), bits < WeakRsaBits ? ConsoleColor.Red : ConsoleColor.Gray);
            }
            else if (key is ECPublicKeyParameters curve)
            {
                run.Print($"    Key      elliptic curve, {curve.Parameters.Curve.FieldSize} bits");
            }
        }

        private static void PrintHeaders(ToolRun run, string host, int port)
        {
            string address = port == HttpsPort ? $"https://{host}/" : $"https://{host}:{port}/";
            using HttpClient client = new HttpClient
            {
                Timeout = TimeSpan.FromMilliseconds(TimeoutMs),
                SslProtocols = SslProtocols.None,
            };

            try
            {
                using HttpResponseMessage response = client.Get(address, HttpCompletionOption.ResponseHeadersRead);
                run.Print($"The site answered {(int)response.StatusCode}. Its security headers:");
                foreach ((string name, string meaning) in headers)
                {
                    bool present = response.Headers.TryGetValues(name, out _);
                    run.Print($"    {(present ? "has " : "no  ")} {name}: {meaning}", present ? ConsoleColor.Green : ConsoleColor.Yellow);
                }
            }
            catch (Exception e)
            {
                run.Print("The page itself could not be read: " + Network.Explain(e), ConsoleColor.Yellow);
            }
        }

        private static Probe Connect(string host, int port, ProtocolVersion[] versions)
        {
            Probe probe = new Probe(host, versions);
            TcpClient client = new TcpClient();
            client.Connect(host, port);
            try
            {
                NetworkStream stream = client.GetStream();
                stream.ReadTimeout = TimeoutMs;
                new TlsClientProtocol(stream).Connect(probe);
            }
            catch (Exception e)
            {
                // Also the normal way out: the probe hangs up once it has seen the certificate
                probe.Problem = Network.Explain(e);
            }
            finally
            {
                client.Close();
            }

            return probe;
        }

        /// <summary>
        /// Starts an encrypted connection only to see what the server offers, and
        /// hangs up when its certificate is in. Nothing is ever sent over it, so
        /// it may accept certificates that a real connection must refuse.
        /// </summary>
        private sealed class Probe : DefaultTlsClient, TlsAuthentication
        {
            private readonly string host;
            private readonly ProtocolVersion[] versions;

            public Probe(string host, ProtocolVersion[] versions) : base(new BcTlsCrypto(new SecureRandom()))
            {
                this.host = host;
                this.versions = versions;
            }

            public BcCertificate[] Chain { get; private set; }
            public string Version { get; private set; }
            public string Problem { get; set; }

            public override TlsAuthentication GetAuthentication() => this;

            public TlsCredentials GetClientCredentials(CertificateRequest certificateRequest) => null;

            public void NotifyServerCertificate(TlsServerCertificate serverCertificate)
            {
                Certificate sent = serverCertificate.Certificate;
                BcCertificate[] chain = new BcCertificate[sent.Length];
                for (int i = 0; i < chain.Length; i++)
                {
                    chain[i] = new BcCertificate(sent.GetCertificateAt(i).GetEncoded());
                }

                // BouncyCastle follows a null pointer on keys it cannot read, which would halt the PC
                if (chain.Length > 0 && CertificateVerifier.HasReadableKey(chain[0]))
                {
                    Version = m_context.SecurityParameters.NegotiatedVersion.ToString();
                    Chain = chain;
                }

                throw new TlsFatalAlert(AlertDescription.user_canceled);
            }

            protected override ProtocolVersion[] GetSupportedVersions() => versions;

            protected override IList<ServerName> GetSniServerNames()
            {
                bool isAddress = CertificateVerifier.ParseIPv4(host) != null;
                return isAddress ? null : new List<ServerName> { new ServerName(NameType.host_name, Encoding.ASCII.GetBytes(host)) };
            }
        }
    }
}
