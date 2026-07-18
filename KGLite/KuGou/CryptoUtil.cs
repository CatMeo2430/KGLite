using System;
using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace KGLite.KuGou
{
    internal static class CryptoUtil
    {
        private static readonly char[] RandomAlphabet = "1234567890ABCDEFGHIJKLMNOPQRSTUVWXYZ".ToCharArray();
        private static readonly Random Random = new Random();

        public static string RandomString(int length = 16)
        {
            var chars = new char[length];
            lock (Random)
            {
                for (var i = 0; i < length; i++)
                    chars[i] = RandomAlphabet[Random.Next(RandomAlphabet.Length)];
            }
            return new string(chars);
        }

        public static string Md5Hex(string input)
        {
            using (var md5 = MD5.Create())
            {
                var hash = md5.ComputeHash(Encoding.UTF8.GetBytes(input));
                return BytesToHex(hash);
            }
        }

        public static string Md5Hex(byte[] input)
        {
            using (var md5 = MD5.Create())
            {
                var hash = md5.ComputeHash(input);
                return BytesToHex(hash);
            }
        }

        public static string BytesToHex(byte[] bytes)
        {
            var sb = new StringBuilder(bytes.Length * 2);
            foreach (var b in bytes)
                sb.Append(b.ToString("x2", CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        public static byte[] HexToBytes(string hex)
        {
            if (hex.Length % 2 != 0)
                throw new ArgumentException("Invalid hex length.", nameof(hex));
            var bytes = new byte[hex.Length / 2];
            for (var i = 0; i < bytes.Length; i++)
                bytes[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
            return bytes;
        }

        public static string CompactJson(object value)
        {
            return JsonConvert.SerializeObject(value, Formatting.None);
        }

        /// <summary>
        /// AES-CBC PKCS7. When key/iv omitted, returns hex ciphertext + random temp key (like KuGouMusicApi).
        /// When key+iv provided, returns hex ciphertext string only (caller casts).
        /// </summary>
        public static AesEncryptResult AesEncrypt(object data, string key = null, string iv = null)
        {
            string plaintext;
            if (data is string s)
                plaintext = s;
            else
                plaintext = CompactJson(data);

            string tempKey = null;
            string aesKey;
            string aesIv;

            if (!string.IsNullOrEmpty(key) && !string.IsNullOrEmpty(iv))
            {
                aesKey = key;
                aesIv = iv;
            }
            else
            {
                tempKey = (key ?? RandomString(16)).ToLowerInvariant();
                var md5 = Md5Hex(tempKey);
                aesKey = md5.Substring(0, 32);
                aesIv = aesKey.Substring(aesKey.Length - 16);
            }

            var cipherHex = AesEncryptRaw(Encoding.UTF8.GetBytes(plaintext), aesKey, aesIv);
            return new AesEncryptResult
            {
                Str = cipherHex,
                Key = tempKey,
                IsFixedKey = tempKey == null
            };
        }

        public static string AesEncryptFixed(string plaintext, string key, string iv)
        {
            return AesEncryptRaw(Encoding.UTF8.GetBytes(plaintext), key, iv);
        }

        public static PlaylistAesResult PlaylistAesEncrypt(object data)
        {
            var useData = data is string s ? s : CompactJson(data);
            var key = RandomString(6).ToLowerInvariant();
            var md5 = Md5Hex(key);
            var encryptKey = md5.Substring(0, 16);
            var iv = md5.Substring(16, 16);
            var cipher = AesEncryptRawBytes(Encoding.UTF8.GetBytes(useData), encryptKey, iv);
            return new PlaylistAesResult
            {
                Key = key,
                Str = Convert.ToBase64String(cipher)
            };
        }

        public static JToken PlaylistAesDecrypt(string base64Cipher, string key)
        {
            var md5 = Md5Hex(key);
            var encryptKey = md5.Substring(0, 16);
            var iv = md5.Substring(16, 16);
            var cipher = Convert.FromBase64String(base64Cipher);
            using (var aes = Aes.Create())
            {
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.PKCS7;
                aes.Key = Encoding.UTF8.GetBytes(encryptKey);
                aes.IV = Encoding.UTF8.GetBytes(iv);
                using (var decryptor = aes.CreateDecryptor())
                {
                    var plain = decryptor.TransformFinalBlock(cipher, 0, cipher.Length);
                    var text = Encoding.UTF8.GetString(plain);
                    try { return JToken.Parse(text); }
                    catch { return text; }
                }
            }
        }

        /// <summary>
        /// RSAES-PKCS1-v1_5 encrypt �?lowercase hex (rsaEncrypt2 in KuGouMusicApi).
        /// </summary>
        public static string RsaEncryptPkcs1Hex(object data)
        {
            var payload = data is string str ? str : CompactJson(data);
            var buffer = Encoding.UTF8.GetBytes(payload);
            var modulus = StripLeadingZero(KuGouConfig.LiteRsaModulus);
            using (var rsa = new RSACng())
            {
                rsa.ImportParameters(new RSAParameters
                {
                    Modulus = modulus,
                    Exponent = KuGouConfig.LiteRsaExponent
                });
                var encrypted = rsa.Encrypt(buffer, RSAEncryptionPadding.Pkcs1);
                return BytesToHex(encrypted);
            }
        }

        private static string AesEncryptRaw(byte[] plaintext, string key, string iv)
        {
            return BytesToHex(AesEncryptRawBytes(plaintext, key, iv));
        }

        private static byte[] AesEncryptRawBytes(byte[] plaintext, string key, string iv)
        {
            using (var aes = Aes.Create())
            {
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.PKCS7;
                aes.Key = Encoding.UTF8.GetBytes(key);
                aes.IV = Encoding.UTF8.GetBytes(iv);
                using (var encryptor = aes.CreateEncryptor())
                    return encryptor.TransformFinalBlock(plaintext, 0, plaintext.Length);
            }
        }

        public static JToken AesDecrypt(string hexCipher, string tempKey)
        {
            var md5 = Md5Hex(tempKey);
            var aesKey = md5.Substring(0, 32);
            var aesIv = aesKey.Substring(aesKey.Length - 16);
            var cipher = HexToBytes(hexCipher);

            using (var aes = Aes.Create())
            {
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.PKCS7;
                aes.Key = Encoding.UTF8.GetBytes(aesKey);
                aes.IV = Encoding.UTF8.GetBytes(aesIv);
                using (var decryptor = aes.CreateDecryptor())
                {
                    var plain = decryptor.TransformFinalBlock(cipher, 0, cipher.Length);
                    var text = Encoding.UTF8.GetString(plain);
                    try
                    {
                        return JToken.Parse(text);
                    }
                    catch
                    {
                        return text;
                    }
                }
            }
        }

        /// <summary>
        /// Raw RSA (zero-pad to modulus size, then m^e mod n).
        /// Login APIs often want uppercase; verify_user_info matches Node (lowercase).
        /// </summary>
        public static string RsaEncryptRawHex(object data, bool upperCase = false)
        {
            var payload = data is string str ? str : CompactJson(data);
            var buffer = Encoding.UTF8.GetBytes(payload);
            // SPKI modulus often has a leading 0x00 sign byte; forge uses n.bitLength()/8 (128 for lite).
            var modulus = StripLeadingZeros(KuGouConfig.LiteRsaModulus);
            var keyLength = modulus.Length;

            if (buffer.Length > keyLength)
                throw new InvalidOperationException("RSA payload exceeds key size.");

            var padded = new byte[keyLength];
            Buffer.BlockCopy(buffer, 0, padded, 0, buffer.Length);

            var m = ToUnsignedBigInteger(padded);
            var e = ToUnsignedBigInteger(KuGouConfig.LiteRsaExponent);
            var n = ToUnsignedBigInteger(modulus);
            var encrypted = BigInteger.ModPow(m, e, n);

            // Match node-forge: encrypted.toString(16).padStart(keyLength * 2, '0')
            // Never emit longer than keyLength*2 (odd-length fix must not expand past modulus size).
            var hex = encrypted.ToString("x", CultureInfo.InvariantCulture);
            var targetLen = keyLength * 2;
            if (hex.Length > targetLen)
                hex = hex.Substring(hex.Length - targetLen);
            else if (hex.Length < targetLen)
                hex = hex.PadLeft(targetLen, '0');
            return upperCase ? hex.ToUpperInvariant() : hex;
        }

        public static string RsaEncryptRawUpper(object data)
        {
            return RsaEncryptRawHex(data, upperCase: true);
        }

        private static byte[] StripLeadingZeros(byte[] data)
        {
            if (data == null || data.Length == 0)
                return data;
            var start = 0;
            while (start < data.Length - 1 && data[start] == 0)
                start++;
            if (start == 0)
                return data;
            var trimmed = new byte[data.Length - start];
            Buffer.BlockCopy(data, start, trimmed, 0, trimmed.Length);
            return trimmed;
        }

        private static byte[] StripLeadingZero(byte[] data)
        {
            return StripLeadingZeros(data);
        }

        private static BigInteger ToUnsignedBigInteger(byte[] bigEndian)
        {
            var little = new byte[bigEndian.Length + 1];
            for (var i = 0; i < bigEndian.Length; i++)
                little[i] = bigEndian[bigEndian.Length - 1 - i];
            return new BigInteger(little);
        }

        /// <summary>
        /// MID = MD5(guid) interpreted as hex integer �?decimal string.
        /// </summary>
        public static string CalculateMid(string guid)
        {
            var digest = Md5Hex(guid);
            BigInteger value = BigInteger.Zero;
            BigInteger radix = 16;
            for (var i = 0; i < digest.Length; i++)
            {
                var digit = Convert.ToInt32(digest.Substring(i, 1), 16);
                value += digit * BigInteger.Pow(radix, digest.Length - 1 - i);
            }
            return value.ToString(CultureInfo.InvariantCulture);
        }

        public static string NewGuidMd5()
        {
            return Md5Hex(Guid.NewGuid().ToString("D"));
        }
    }

    internal sealed class AesEncryptResult
    {
        public string Str { get; set; }
        public string Key { get; set; }
        public bool IsFixedKey { get; set; }
    }

    internal sealed class PlaylistAesResult
    {
        public string Key { get; set; }
        public string Str { get; set; }
    }
}
