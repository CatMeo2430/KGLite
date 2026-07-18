using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace KGLite.KuGou
{
    /// <summary>
    /// Ports KuGouMusicApi util/generate_simulate.js (sid/edt behavior fingerprint).
    /// </summary>
    internal static class BehaviorFingerprint
    {
        private const string AesIv = "kugousecurity123";

        // RSA-2048 public key used by WASM / generate_simulate (SPKI modulus includes leading 0x00).
        private static readonly byte[] SimulateRsaModulus = Convert.FromBase64String(
            "AKFtvmJaPAC3j0kEz9MQRZRZhDh7wQ/bUvrOwwZXyhLt0c872U2l9SbWG1+PgFVKo+gEc/CDPgigcqhhb2xzf1uuF8TSPqu89+mowi91UydluRvTAiYrXOqBm4q3uDUH4WhKtJwvocQVkLwmyBX5QNiLay1G0lO89WxwP2vo5UJuDlr2PiCp068jiUz7k9cjTlY2yfMASystg4EK/aT6lj5hELRqUeSDPVfCmqOj2knSmDlhm194tvkcyCob2VMcbScHVW6j5Qz5VvYeP8SAXOei4L6+GiJfJxbcG4+FCVVExbhq7NLWPR/7V72dtnVAirhsVv4Fu2RfoF8+rx7WGq0=");
        private static readonly byte[] SimulateRsaExponent = { 0x01, 0x00, 0x01 };

        private static readonly Random Random = new Random();

        public static SidEdtPair Generate(string mid, string userid, string dfid, string webglHash)
        {
            var sentinel = 0xffffffffu - (uint)Ri(0, 19);
            var aesKey = CryptoUtil.Md5Hex(CryptoUtil.RandomString(16)).Substring(0, 16);

            var points = Ri(30, 60);
            var startX = Ri(200, 600);
            var startY = Ri(200, 500);
            var endX = Ri(500, 700);
            var endY = Ri(80, 150);

            mid = string.IsNullOrEmpty(mid) ? "0" : mid;
            userid = string.IsNullOrEmpty(userid) ? "0" : userid;
            dfid = string.IsNullOrEmpty(dfid) ? "0" : dfid;
            if (string.IsNullOrEmpty(webglHash))
                webglHash = RandomWebGlHash();

            var ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var data = GenerateEdtData(startX, startY, endX, endY, points, sentinel);
            var plaintext = string.Format(
                CultureInfo.InvariantCulture,
                "mid={0};userid={1};dfid={2};webgl={3};webdriver=0;ts={4};data={5}",
                mid, userid, dfid, webglHash, ts, data);

            var edt = AesEncryptToBase64(plaintext, aesKey);
            var sid = RsaOaepSha256EncryptToBase64(aesKey);
            return new SidEdtPair { Sid = sid, Edt = edt };
        }

        private static string AesEncryptToBase64(string plaintext, string key)
        {
            using (var aes = Aes.Create())
            {
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.PKCS7;
                aes.Key = Encoding.UTF8.GetBytes(key);
                aes.IV = Encoding.UTF8.GetBytes(AesIv);
                using (var encryptor = aes.CreateEncryptor())
                {
                    var bytes = Encoding.UTF8.GetBytes(plaintext);
                    var cipher = encryptor.TransformFinalBlock(bytes, 0, bytes.Length);
                    return Convert.ToBase64String(cipher);
                }
            }
        }

        private static string RsaOaepSha256EncryptToBase64(string aesKeyUtf8)
        {
            var modulus = StripLeadingZero(SimulateRsaModulus);
            using (var rsa = new RSACng())
            {
                rsa.ImportParameters(new RSAParameters
                {
                    Modulus = modulus,
                    Exponent = SimulateRsaExponent
                });
                var encrypted = rsa.Encrypt(Encoding.UTF8.GetBytes(aesKeyUtf8), RSAEncryptionPadding.OaepSHA256);
                return Convert.ToBase64String(encrypted);
            }
        }

        private static byte[] StripLeadingZero(byte[] data)
        {
            if (data.Length > 0 && data[0] == 0)
            {
                var trimmed = new byte[data.Length - 1];
                Buffer.BlockCopy(data, 1, trimmed, 0, trimmed.Length);
                return trimmed;
            }
            return data;
        }

        private static string GenerateEdtData(int startX, int startY, int endX, int endY, int mousePoints, uint sentinel)
        {
            var entries = new List<string>();
            var ts = 0;
            var ei = 0;

            entries.Add(F5(0, 0));
            entries.Add(Fs5(0, sentinel));
            entries.Add(F5(0, 0));
            entries.Add(Fs5(0, sentinel));

            ts += Ri(5, 20);
            entries.Add(F6(ts, ei, 750, 500));
            entries.Add(Fs6(ei, 750, 500, sentinel));
            ei++;

            for (var i = 0; i < 3; i++)
            {
                ts += Ri(80, 600);
                entries.Add(F5(ts, ei));
                entries.Add(Fs5(ei, sentinel));
                ei++;
            }

            var path = BezierPath(startX, startY, endX, endY, mousePoints);
            var si = 0;
            for (var i = 0; i < path.Count; i++)
            {
                var p = path[i];
                ts += Ri(8, 50);
                entries.Add(F3(ts, si, (int)Math.Round(p.X), (int)Math.Round(p.Y)));
                entries.Add(Fs3(si, (int)Math.Round(p.X), (int)Math.Round(p.Y), sentinel));

                if (i > 0 && i % 12 == 0)
                {
                    ts += Ri(20, 60);
                    entries.Add(F5(ts, ei));
                    entries.Add(Fs5(ei, sentinel));
                    ei++;
                }
                si = (si + 1) % 2;
            }

            ts += Ri(5, 30);
            entries.Add(F3(ts, 1, (int)Math.Round((double)(endX + Ri(-5, 5))), (int)Math.Round((double)(endY + Ri(-5, 5)))));
            entries.Add(Fs3(1, endX, endY, sentinel));

            return string.Join(":", entries);
        }

        private static List<PointD> BezierPath(int sx, int sy, int ex, int ey, int n)
        {
            var c1x = sx + (ex - sx) * 0.3 + Ri(-80, 80);
            var c1y = sy + (ey - sy) * 0.2 + Ri(-60, 60);
            var c2x = sx + (ex - sx) * 0.7 + Ri(-60, 60);
            var c2y = sy + (ey - sy) * 0.8 + Ri(-40, 40);

            var pts = new List<PointD>(n + 1);
            for (var i = 0; i <= n; i++)
            {
                var t = (double)i / n;
                var u = 1 - t;
                var x = u * u * u * sx + 3 * u * u * t * c1x + 3 * u * t * t * c2x + t * t * t * ex;
                var y = u * u * u * sy + 3 * u * u * t * c1y + 3 * u * t * t * c2y + t * t * t * ey;
                var jitter = Math.Max(0.5, 3 - t * 2.5);
                pts.Add(new PointD
                {
                    X = x + (NextDouble() - 0.5) * jitter,
                    Y = y + (NextDouble() - 0.5) * jitter
                });
            }
            return pts;
        }

        private static string F3(int t, int i, int x, int y) { return string.Format(CultureInfo.InvariantCulture, "3,{0},{1},{2},{3}", t, i, x, y); }
        private static string F5(int t, int i) { return string.Format(CultureInfo.InvariantCulture, "5,{0},{1}", t, i); }
        private static string F6(int t, int i, int x, int y) { return string.Format(CultureInfo.InvariantCulture, "6,{0},{1},{2},{3}", t, i, x, y); }
        private static string Fs3(int i, int x, int y, uint sentinel) { return string.Format(CultureInfo.InvariantCulture, "3,{0},{1},{2},{3}", sentinel, i, x, y); }
        private static string Fs5(int i, uint sentinel) { return string.Format(CultureInfo.InvariantCulture, "5,{0},{1}", sentinel, i); }
        private static string Fs6(int i, int x, int y, uint sentinel) { return string.Format(CultureInfo.InvariantCulture, "6,{0},{1},{2},{3}", sentinel, i, x, y); }

        private static int Ri(int min, int max)
        {
            lock (Random)
                return Random.Next(min, max + 1);
        }

        private static double NextDouble()
        {
            lock (Random)
                return Random.NextDouble();
        }

        private static string RandomWebGlHash()
        {
            var hi = (ulong)Ri(0, int.MaxValue);
            var lo = (ulong)Ri(0, int.MaxValue);
            return (hi * 0x100000000UL + lo).ToString(CultureInfo.InvariantCulture);
        }

        private struct PointD
        {
            public double X;
            public double Y;
        }
    }

    internal sealed class SidEdtPair
    {
        public string Sid { get; set; }
        public string Edt { get; set; }
    }
}
