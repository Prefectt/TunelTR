// GitHub Releases uzerinden imza dogrulamali guncelleme.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace TunelTR
{
    public class Release
    {
        public Version Version;
        public string ExeUrl, SigUrl;
    }

    public static class Updater
    {
        public const string ExeName = "TunelTR.exe";
        const int MaxSize = 20 * 1024 * 1024;

        public static bool Configured { get { return Yayin.Depo.Length > 0 && Yayin.AcikAnahtar.Length > 0; } }

        static byte[] Download(string url)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            if (req.RequestUri.Scheme != "https") throw new InvalidDataException("Güvensiz adres reddedildi.");
            req.Proxy = null;
            req.UserAgent = "TunelTR/" + Yayin.Surum;
            req.Timeout = 15000;
            using (var res = (HttpWebResponse)req.GetResponse())
            {
                if (res.ResponseUri.Scheme != "https") throw new InvalidDataException("Güvensiz yönlendirme reddedildi.");
                using (var s = res.GetResponseStream())
                {
                    var ms = new MemoryStream();
                    var buf = new byte[65536];
                    int n;
                    while ((n = s.Read(buf, 0, buf.Length)) > 0)
                    {
                        ms.Write(buf, 0, n);
                        if (ms.Length > MaxSize) throw new InvalidDataException("Dosya beklenenden büyük.");
                    }
                    return ms.ToArray();
                }
            }
        }

        // GitHub API yanitindan surum ve dosya adreslerini cikarir
        public static Release Parse(string json, string repo)
        {
            var tag = Regex.Match(json, "\"tag_name\"\\s*:\\s*\"v?(\\d+\\.\\d+\\.\\d+)\"");
            if (!tag.Success) return null;
            var r = new Release { Version = new Version(tag.Groups[1].Value) };
            string prefix = "https://github.com/" + repo + "/releases/download/";
            foreach (Match m in Regex.Matches(json, "\"browser_download_url\"\\s*:\\s*\"([^\"]+)\""))
            {
                string url = m.Groups[1].Value;
                if (!url.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                if (url.EndsWith("/" + ExeName, StringComparison.OrdinalIgnoreCase)) r.ExeUrl = url;
                if (url.EndsWith("/" + ExeName + ".sig", StringComparison.OrdinalIgnoreCase)) r.SigUrl = url;
            }
            return r.ExeUrl != null && r.SigUrl != null ? r : null;
        }

        // Yeni surum yoksa null
        public static Release Check()
        {
            string json = Encoding.UTF8.GetString(Download("https://api.github.com/repos/" + Yayin.Depo + "/releases/latest"));
            var r = Parse(json, Yayin.Depo);
            if (r == null) throw new InvalidDataException("Yayında TunelTR.exe ve .sig dosyası bulunamadı.");
            return r.Version > new Version(Yayin.Surum) ? r : null;
        }

        public static bool Verify(byte[] data, byte[] signature, string publicKeyXml)
        {
            using (var rsa = new RSACryptoServiceProvider(new CspParameters(24)))
            {
                rsa.PersistKeyInCsp = false;
                rsa.FromXmlString(publicKeyXml);
                return rsa.VerifyData(data, CryptoConfig.MapNameToOID("SHA256"), signature);
            }
        }

        // Indirir, dogrular ve calisan exe'nin yerine koyar
        public static void Install(Release r, string exePath)
        {
            byte[] exe = Download(r.ExeUrl);
            byte[] sig = Download(r.SigUrl);
            if (!Verify(exe, sig, Yayin.AcikAnahtar))
                throw new InvalidDataException("İmza doğrulanamadı! Dosya kurulmadı.");

            string fresh = exePath + ".yeni", old = exePath + ".eski";
            File.WriteAllBytes(fresh, exe);
            // Eski (imzali) bir surumun yeni diye sunulmasini engelle
            var v = new Version(FileVersionInfo.GetVersionInfo(fresh).FileVersion);
            if (new Version(v.Major, v.Minor, v.Build) <= new Version(Yayin.Surum))
            {
                File.Delete(fresh);
                throw new InvalidDataException("İndirilen dosya yeni bir sürüm değil.");
            }
            if (File.Exists(old)) File.Delete(old);
            File.Move(exePath, old);
            try { File.Move(fresh, exePath); }
            catch (IOException) { File.Move(old, exePath); throw; }
        }

        public static void Cleanup(string exePath)
        {
            foreach (var f in new[] { exePath + ".eski", exePath + ".yeni" })
            {
                try { if (File.Exists(f)) File.Delete(f); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
