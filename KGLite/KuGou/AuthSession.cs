using System;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace KGLite.KuGou
{
    internal sealed class AuthSession
    {
        public JObject UserInfo { get; set; }
        public DeviceIdentity Device { get; set; }
        public string LastVipClaimDate { get; set; }

        public bool IsAuthenticated
        {
            get
            {
                if (UserInfo == null)
                    return false;
                var token = UserInfo.Value<string>("token");
                var userid = UserInfo["userid"];
                return !string.IsNullOrEmpty(token) && userid != null && userid.Type != JTokenType.Null;
            }
        }

        public string UserId
        {
            get { return UserInfo == null ? null : Convert.ToString(UserInfo["userid"]); }
        }

        public string Token
        {
            get { return UserInfo == null ? null : UserInfo.Value<string>("token"); }
        }

        public string T1
        {
            get { return UserInfo == null ? null : UserInfo.Value<string>("t1"); }
        }

        public string Nickname
        {
            get { return UserInfo == null ? null : UserInfo.Value<string>("nickname"); }
        }

        public static string DefaultPath
        {
            get
            {
                var dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "MeowCSharp",
                    "KGLite");
                return Path.Combine(dir, "session.json");
            }
        }

        public static AuthSession Load(string path = null)
        {
            path = path ?? DefaultPath;
            if (!File.Exists(path))
                return null;

            try
            {
                var root = JObject.Parse(File.ReadAllText(path));
                return new AuthSession
                {
                    UserInfo = root["UserInfo"] as JObject,
                    Device = DeviceIdentity.FromJson(root["Device"] as JObject),
                    LastVipClaimDate = root.Value<string>("LastVipClaimDate")
                };
            }
            catch
            {
                return null;
            }
        }

        public void Save(string path = null)
        {
            path = path ?? DefaultPath;
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            var root = new JObject
            {
                ["UserInfo"] = UserInfo,
                ["Device"] = Device != null ? Device.ToJson() : null,
                ["LastVipClaimDate"] = LastVipClaimDate,
                ["SavedAt"] = DateTimeOffset.Now.ToString("o")
            };

            File.WriteAllText(path, root.ToString(Formatting.Indented));
        }

        public static AuthSession FromLogin(JObject loginData, DeviceIdentity device)
        {
            if (loginData == null)
                throw new ArgumentNullException("loginData");
            if (device == null)
                throw new ArgumentNullException("device");

            return new AuthSession
            {
                UserInfo = (JObject)loginData.DeepClone(),
                Device = device
            };
        }
    }
}
