using System;
using Newtonsoft.Json.Linq;

namespace KGLite.KuGou
{
    internal sealed class DeviceIdentity
    {
        public string Guid { get; private set; }
        public string Mid { get; private set; }
        public string Dev { get; private set; }
        public string Mac { get; private set; }
        public string Dfid { get; private set; }
        public string WebGlHash { get; private set; }

        public static DeviceIdentity CreateNew()
        {
            var guid = CryptoUtil.NewGuidMd5();
            var hi = (ulong)new Random().Next(0, int.MaxValue);
            var lo = (ulong)new Random().Next(0, int.MaxValue);
            return new DeviceIdentity
            {
                Guid = guid,
                Mid = CryptoUtil.CalculateMid(guid),
                Dev = CryptoUtil.RandomString(10).ToUpperInvariant(),
                Mac = "02:00:00:00:00:00",
                Dfid = CryptoUtil.RandomString(24),
                WebGlHash = (hi * 0x100000000UL + lo).ToString()
            };
        }

        /// <summary>
        /// Restore from persisted MoeData.Device / our session Device JSON.
        /// Field names align with MoeKoe request.js: guid, mid, dfid, serverDev, mac (+ webgl).
        /// </summary>
        public static DeviceIdentity FromJson(JObject json)
        {
            if (json == null)
                return null;

            var guid = json.Value<string>("guid")
                ?? json.Value<string>("Guid")
                ?? json.Value<string>("KUGOU_API_GUID");
            if (string.IsNullOrEmpty(guid))
                return null;

            var mid = json.Value<string>("mid")
                ?? json.Value<string>("Mid")
                ?? json.Value<string>("KUGOU_API_MID")
                ?? CryptoUtil.CalculateMid(guid);

            return new DeviceIdentity
            {
                Guid = guid,
                Mid = mid,
                Dev = json.Value<string>("serverDev")
                    ?? json.Value<string>("Dev")
                    ?? json.Value<string>("KUGOU_API_DEV")
                    ?? CryptoUtil.RandomString(10).ToUpperInvariant(),
                Mac = json.Value<string>("mac")
                    ?? json.Value<string>("Mac")
                    ?? json.Value<string>("KUGOU_API_MAC")
                    ?? "02:00:00:00:00:00",
                Dfid = json.Value<string>("dfid")
                    ?? json.Value<string>("Dfid")
                    ?? CryptoUtil.RandomString(24),
                WebGlHash = json.Value<string>("webgl")
                    ?? json.Value<string>("WebGlHash")
                    ?? json.Value<string>("KUGOU_API_WEBGL")
                    ?? "0"
            };
        }

        public JObject ToJson()
        {
            // Keys match MoeKoe Authorization / cookie naming where possible.
            return new JObject
            {
                ["guid"] = Guid,
                ["mid"] = Mid,
                ["dfid"] = Dfid,
                ["serverDev"] = Dev,
                ["mac"] = Mac,
                ["webgl"] = WebGlHash
            };
        }

        public void UpdateDfid(string dfid)
        {
            if (!string.IsNullOrEmpty(dfid))
                Dfid = dfid;
        }

        public override string ToString()
        {
            return string.Format(
                "GUID={0}{1}MID={2}{1}DEV={3}{1}MAC={4}{1}DFID={5}{1}WEBGL={6}",
                Guid, Environment.NewLine, Mid, Dev, Mac, Dfid, WebGlHash);
        }
    }
}
