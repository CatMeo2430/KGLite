using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace KGLite.KuGou
{
    internal static class Signature
    {
        public static string AndroidParams(IDictionary<string, string> parameters, string body = "")
        {
            var paramsString = string.Concat(
                parameters.Keys
                    .OrderBy(k => k, System.StringComparer.Ordinal)
                    .Select(k => k + "=" + parameters[k]));

            return CryptoUtil.Md5Hex(KuGouConfig.AndroidSalt + paramsString + (body ?? string.Empty) + KuGouConfig.AndroidSalt);
        }

        public static string WebParams(IDictionary<string, string> parameters)
        {
            var paramsString = string.Concat(
                parameters
                    .Select(kv => kv.Key + "=" + kv.Value)
                    .OrderBy(s => s, System.StringComparer.Ordinal));

            return CryptoUtil.Md5Hex(KuGouConfig.WebSalt + paramsString + KuGouConfig.WebSalt);
        }

        public static string SignParamsKey(long data)
        {
            return CryptoUtil.Md5Hex(
                KuGouConfig.AppId.ToString()
                + KuGouConfig.AndroidSalt
                + KuGouConfig.ClientVer.ToString()
                + data.ToString());
        }

        /// <summary>
        /// helper.js signKey: MD5(hash + liteSalt + appid + mid + userid)
        /// </summary>
        public static string SignKey(string hash, string mid, string userid, string appid = null)
        {
            return CryptoUtil.Md5Hex(
                (hash ?? string.Empty)
                + KuGouConfig.SignKeySalt
                + (appid ?? KuGouConfig.AppId.ToString())
                + (mid ?? string.Empty)
                + (string.IsNullOrEmpty(userid) ? "0" : userid));
        }
    }
}
