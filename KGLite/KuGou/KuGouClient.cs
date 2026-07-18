using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace KGLite.KuGou
{
    internal sealed class ApiResponse
    {
        public JObject Body { get; set; }
        public string SsaCode { get; set; }
        public HttpStatusCode HttpStatus { get; set; }

        public bool IsOk
        {
            get { return Body != null && Body.Value<int?>("status") == 1; }
        }

        public bool NeedsRiskVerify
        {
            get
            {
                if (Body == null)
                    return false;
                var code = Body.Value<int?>("error_code") ?? 0;
                return code == 20028 || (!IsOk && !string.IsNullOrEmpty(SsaCode));
            }
        }

        public string EventId
        {
            get
            {
                if (!string.IsNullOrEmpty(SsaCode))
                    return SsaCode;
                if (Body == null)
                    return null;
                return Body.Value<string>("ssaCode")
                    ?? Body.Value<string>("ssa_code")
                    ?? (Body["data"] as JObject)?.Value<string>("ssaCode");
            }
        }
    }

    internal sealed class KuGouClient : IDisposable
    {
        private readonly HttpClient _http;
        private readonly DeviceIdentity _device;
        private JObject _userInfo;

        public KuGouClient(DeviceIdentity device)
        {
            if (device == null)
                throw new ArgumentNullException("device");
            _device = device;
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            ServicePointManager.Expect100Continue = false;

            var handler = new HttpClientHandler
            {
                UseCookies = true,
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
            };
            _http = new HttpClient(handler)
            {
                Timeout = TimeSpan.FromSeconds(30)
            };
            // Do NOT set User-Agent on DefaultRequestHeaders �?login needs a different UA.
            // Setting both default + per-request UA produces duplicate headers and breaks login.
        }

        public DeviceIdentity Device
        {
            get { return _device; }
        }

        public JObject UserInfo
        {
            get { return _userInfo; }
        }

        /// <summary>
        /// Apply persisted login (MoeAuth.setData / Authorization cookie merge).
        /// </summary>
        public void ApplySession(AuthSession session)
        {
            if (session == null || session.UserInfo == null)
            {
                _userInfo = null;
                return;
            }
            _userInfo = (JObject)session.UserInfo.DeepClone();
        }

        public void SetUserInfo(JObject loginData)
        {
            _userInfo = loginData == null ? null : (JObject)loginData.DeepClone();
        }

        public async Task<ApiResponse> RegisterDeviceAsync()
        {
            var playlist = CryptoUtil.PlaylistAesEncrypt(new JObject
            {
                ["availableRamSize"] = 4983533568L,
                ["availableRomSize"] = 48114719,
                ["availableSDSize"] = 48114717,
                ["basebandVer"] = "",
                ["batteryLevel"] = 100,
                ["batteryStatus"] = 3,
                ["brand"] = "Redmi",
                ["buildSerial"] = "unknown",
                ["device"] = "marble",
                ["imei"] = _device.Guid,
                ["imsi"] = "",
                ["manufacturer"] = "Xiaomi",
                ["uuid"] = _device.Guid,
                ["accelerometer"] = false,
                ["accelerometerValue"] = "",
                ["gravity"] = false,
                ["gravityValue"] = "",
                ["gyroscope"] = false,
                ["gyroscopeValue"] = "",
                ["light"] = false,
                ["lightValue"] = "",
                ["magnetic"] = false,
                ["magneticValue"] = "",
                ["orientation"] = false,
                ["orientationValue"] = "",
                ["pressure"] = false,
                ["pressureValue"] = "",
                ["step_counter"] = false,
                ["step_counterValue"] = "",
                ["temperature"] = false,
                ["temperatureValue"] = ""
            });

            var p = CryptoUtil.RsaEncryptPkcs1Hex(new JObject
            {
                ["aes"] = playlist.Key,
                ["uid"] = 0,
                ["token"] = ""
            });

            var response = await PostAndroidCoreAsync(
                "https://userservice.kugou.com/risk/v2/r_register_dev",
                playlist.Str,
                isJsonBody: false,
                extraQuery: new Dictionary<string, string>
                {
                    { "part", "1" },
                    { "platid", "1" },
                    { "p", p }
                },
                userAgent: KuGouConfig.DefaultUserAgent,
                extraHeaders: null,
                binaryResponse: true,
                playlistKey: playlist.Key).ConfigureAwait(false);

            if (response.IsOk)
            {
                var data = response.Body["data"] as JObject;
                var dfid = data != null ? data.Value<string>("dfid") : null;
                if (!string.IsNullOrEmpty(dfid))
                    _device.UpdateDfid(dfid);
            }

            return response;
        }

        /// <summary>
        /// Port of module/user_detail.js �?validates saved token/userid still work.
        /// </summary>
        public async Task<ApiResponse> GetMyInfoAsync()
        {
            var token = (_userInfo != null ? _userInfo.Value<string>("token") : null) ?? string.Empty;
            token = token.Trim();
            var useridToken = _userInfo != null ? _userInfo["userid"] : null;
            long userid;
            if (useridToken == null || useridToken.Type == JTokenType.Null)
                userid = 0L;
            else if (useridToken.Type == JTokenType.Integer || useridToken.Type == JTokenType.Float)
                userid = useridToken.Value<long>();
            else
                long.TryParse(useridToken.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out userid);

            // user_detail.js: visit_time & RSA clienttime share the same second value
            var clienttime = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var rsaPlain = string.Format(
                CultureInfo.InvariantCulture,
                "{{\"token\":\"{0}\",\"clienttime\":{1}}}",
                token,
                clienttime);
            var pk = CryptoUtil.RsaEncryptRawUpper(rsaPlain);

            if (pk.Length != 256)
                throw new InvalidOperationException("get_my_info pk length=" + pk.Length + " (expected 256).");

            // Exact field order as user_detail.js dataMap
            var bodyText = string.Format(
                CultureInfo.InvariantCulture,
                "{{\"visit_time\":{0},\"usertype\":1,\"p\":\"{1}\",\"userid\":{2}}}",
                clienttime,
                pk,
                userid);

            return await PostAndroidCoreAsync(
                "https://gateway.kugou.com/v3/get_my_info",
                bodyText,
                isJsonBody: true,
                extraQuery: new Dictionary<string, string>
                {
                    { "plat", "1" },
                    { "clienttime", clienttime.ToString(CultureInfo.InvariantCulture) }
                },
                userAgent: KuGouConfig.DefaultUserAgent,
                extraHeaders: new Dictionary<string, string> { { "x-router", "usercenter.kugou.com" } },
                binaryResponse: false,
                playlistKey: null).ConfigureAwait(false);
        }

        /// <summary>
        /// module/login_token.js �?refresh token/t1 via /v5/login_by_token (extends session).
        /// </summary>
        public async Task<ApiResponse> RefreshLoginByTokenAsync()
        {
            var token = _userInfo != null ? _userInfo.Value<string>("token") ?? string.Empty : string.Empty;
            var useridToken = _userInfo != null ? _userInfo["userid"] : null;
            long useridNum = 0;
            if (useridToken != null && useridToken.Type != JTokenType.Null)
            {
                if (useridToken.Type == JTokenType.Integer || useridToken.Type == JTokenType.Float)
                    useridNum = useridToken.Value<long>();
                else
                    long.TryParse(useridToken.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out useridNum);
            }

            if (string.IsNullOrEmpty(token))
                throw new InvalidOperationException("No token; cannot refresh login.");

            var dateNow = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var clienttimeSec = dateNow / 1000;

            // p3 = AES({ clienttime, token }, lite fixed key/iv) �?hex
            var p3Plain = string.Format(
                CultureInfo.InvariantCulture,
                "{{\"clienttime\":{0},\"token\":\"{1}\"}}",
                clienttimeSec,
                token);
            var p3 = CryptoUtil.AesEncryptFixed(p3Plain, KuGouConfig.LiteTokenRefreshKey, KuGouConfig.LiteTokenRefreshIv);

            var encryptParams = CryptoUtil.AesEncrypt("{}");
            var pk = CryptoUtil.RsaEncryptRawHex(new JObject
            {
                ["clienttime_ms"] = dateNow,
                ["key"] = encryptParams.Key
            }, upperCase: false);

            var t2 = CryptoUtil.AesEncryptFixed(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}|0f607264fc6318a92b9e13c65db7cd3c|{1}|{2}|{3}",
                    _device.Guid,
                    _device.Mac,
                    _device.Dev,
                    dateNow),
                KuGouConfig.LiteT2Key,
                KuGouConfig.LiteT2Iv);

            var savedT1 = _userInfo != null ? _userInfo.Value<string>("t1") : null;
            var t1Plain = !string.IsNullOrEmpty(savedT1)
                ? savedT1 + "|" + dateNow.ToString(CultureInfo.InvariantCulture)
                : "|" + dateNow.ToString(CultureInfo.InvariantCulture);
            var t1 = CryptoUtil.AesEncryptFixed(t1Plain, KuGouConfig.LiteT1Key, KuGouConfig.LiteT1Iv);

            var body = new JObject
            {
                ["dfid"] = _device.Dfid,
                ["p3"] = p3,
                ["plat"] = 1,
                ["t1"] = t1,
                ["t2"] = t2,
                ["t3"] = "MCwwLDAsMCwwLDAsMCwwLDA=",
                ["pk"] = pk,
                ["params"] = encryptParams.Str,
                ["userid"] = useridNum,
                ["clienttime_ms"] = dateNow,
                ["dev"] = _device.Dev
            };

            var response = await PostAndroidCoreAsync(
                "http://login.user.kugou.com/v5/login_by_token",
                body.ToString(Formatting.None),
                isJsonBody: true,
                extraQuery: new Dictionary<string, string>
                {
                    { "clienttime", clienttimeSec.ToString(CultureInfo.InvariantCulture) }
                },
                userAgent: KuGouConfig.DefaultUserAgent,
                extraHeaders: null,
                binaryResponse: false,
                playlistKey: null).ConfigureAwait(false);

            MergeSecuParams(response.Body, encryptParams.Key);
            if (response.IsOk && response.Body != null)
            {
                var data = response.Body["data"] as JObject;
                if (data != null)
                {
                    var merged = _userInfo != null
                        ? (JObject)_userInfo.DeepClone()
                        : new JObject();
                    foreach (var prop in data.Properties())
                    {
                        if (string.Equals(prop.Name, "secu_params", StringComparison.Ordinal))
                            continue;
                        merged[prop.Name] = prop.Value;
                    }
                    SetUserInfo(merged);
                }
            }

            return response;
        }

        /// <summary>
        /// Apply login/refresh payload into persisted UserInfo (drops secu_params).
        /// </summary>
        public void ApplyLoginData(JObject data)
        {
            if (data == null)
                return;
            var merged = _userInfo != null ? (JObject)_userInfo.DeepClone() : new JObject();
            foreach (var prop in data.Properties())
            {
                if (string.Equals(prop.Name, "secu_params", StringComparison.Ordinal))
                    continue;
                merged[prop.Name] = prop.Value;
            }
            SetUserInfo(merged);
        }

        /// <summary>
        /// Ref flow: login/token refresh then optional get_my_info probe.
        /// </summary>
        public async Task<bool> EnsureSessionFreshAsync(bool probeUserDetail = true)
        {
            if (_userInfo == null || string.IsNullOrEmpty(_userInfo.Value<string>("token")))
                return false;

            var refresh = await RefreshLoginByTokenAsync().ConfigureAwait(false);
            if (!probeUserDetail)
                return refresh.IsOk;

            var me = await GetMyInfoAsync().ConfigureAwait(false);
            if (me.IsOk)
                return true;

            return refresh.IsOk;
        }


        /// <summary>module/search.js �?typed search (default type=song).</summary>
        public async Task<ApiResponse> SearchAsync(string keywords, int page = 1, int pageSize = 30, string type = "song")
        {
            var allowed = new HashSet<string>(StringComparer.Ordinal)
            {
                "special", "lyric", "song", "album", "author", "mv"
            };
            if (!allowed.Contains(type ?? string.Empty))
                type = "song";

            var version = type == "song" ? "v3" : "v1";
            var extraQuery = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["albumhide"] = "0",
                ["iscorrection"] = "1",
                ["keyword"] = keywords ?? string.Empty,
                ["nocollect"] = "0",
                ["page"] = page.ToString(CultureInfo.InvariantCulture),
                ["pagesize"] = pageSize.ToString(CultureInfo.InvariantCulture),
                ["platform"] = "AndroidFilter"
            };

            return await GetAndroidCoreAsync(
                string.Format(CultureInfo.InvariantCulture, "https://gateway.kugou.com/{0}/search/{1}", version, type),
                extraQuery,
                userAgent: KuGouConfig.DefaultUserAgent,
                extraHeaders: new Dictionary<string, string> { { "x-router", "complexsearch.kugou.com" } }).ConfigureAwait(false);
        }

        /// <summary>module/privilege_lite.js</summary>
        public async Task<ApiResponse> GetPrivilegeLiteAsync(string hash, string albumIds = null)
        {
            var hashParts = (hash ?? string.Empty).Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            var albumParts = (albumIds ?? string.Empty).Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            var resource = new JArray();
            for (var i = 0; i < hashParts.Length; i++)
            {
                var h = hashParts[i].Trim();
                if (string.IsNullOrEmpty(h)) continue;
                var albumId = i < albumParts.Length ? albumParts[i].Trim() : "0";
                long albumNum;
                if (!long.TryParse(albumId, NumberStyles.Integer, CultureInfo.InvariantCulture, out albumNum))
                    albumNum = 0;
                resource.Add(new JObject
                {
                    ["type"] = "audio",
                    ["page_id"] = 0,
                    ["hash"] = h,
                    ["album_id"] = albumNum
                });
            }

            var body = new JObject
            {
                ["appid"] = KuGouConfig.AppId,
                ["area_code"] = 1,
                ["behavior"] = "play",
                ["clientver"] = KuGouConfig.ClientVer,
                ["need_hash_offset"] = 1,
                ["relate"] = 1,
                ["support_verify"] = 1,
                ["resource"] = resource,
                ["qualities"] = new JArray("128", "320", "flac", "high", "viper_atmos", "viper_tape", "viper_clear", "super", "multitrack")
            };

            return await PostAndroidCoreAsync(
                "https://gateway.kugou.com/v2/get_res_privilege/lite",
                body.ToString(Formatting.None),
                isJsonBody: true,
                extraQuery: null,
                userAgent: KuGouConfig.DefaultUserAgent,
                extraHeaders: new Dictionary<string, string>
                {
                    { "x-router", "media.store.kugou.com" }
                },
                binaryResponse: false,
                playlistKey: null).ConfigureAwait(false);
        }

        /// <summary>module/song_url.js (lite platform).</summary>
        public async Task<ApiResponse> GetSongUrlAsync(
            string hash,
            string quality = "128",
            bool freePart = false,
            long albumId = 0,
            long albumAudioId = 0,
            string ppageId = null)
        {
            var magic = new HashSet<string>(StringComparer.Ordinal)
            {
                "piano", "acappella", "subwoofer", "ancient", "dj", "surnay"
            };
            var q = quality ?? "128";
            if (magic.Contains(q))
                q = "magic_" + q;

            var extraQuery = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["album_id"] = albumId.ToString(CultureInfo.InvariantCulture),
                ["area_code"] = "1",
                ["hash"] = (hash ?? string.Empty).ToLowerInvariant(),
                ["ssa_flag"] = "is_fromtrack",
                ["version"] = "11430",
                ["page_id"] = KuGouConfig.SongUrlPageId.ToString(CultureInfo.InvariantCulture),
                ["quality"] = q,
                ["album_audio_id"] = albumAudioId.ToString(CultureInfo.InvariantCulture),
                ["behavior"] = "play",
                ["pid"] = KuGouConfig.SongUrlPid.ToString(CultureInfo.InvariantCulture),
                ["cmd"] = "26",
                ["pidversion"] = "3001",
                ["IsFreePart"] = freePart ? "1" : "0",
                ["ppage_id"] = ppageId ?? KuGouConfig.SongUrlPpageIdDefault,
                ["cdnBackup"] = "1",
                ["module"] = "",
                ["clientver"] = "11430"
            };

            return await GetAndroidCoreAsync(
                "https://gateway.kugou.com/v5/url",
                extraQuery,
                userAgent: KuGouConfig.DefaultUserAgent,
                extraHeaders: new Dictionary<string, string> { { "x-router", "trackercdn.kugou.com" } },
                encryptKeyFromHash: true).ConfigureAwait(false);
        }

        /// <summary>module/youth_day_vip.js �?领取一天畅�?VIP�?/summary>
        public Task<ApiResponse> ClaimYouthDayVipAsync(string receiveDay)
        {
            return PostAndroidCoreAsync(
                "https://gateway.kugou.com/youth/v1/recharge/receive_vip_listen_song",
                string.Empty,
                isJsonBody: false,
                extraQuery: new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    { "source_id", "90139" },
                    { "receive_day", receiveDay ?? string.Empty }
                },
                userAgent: KuGouConfig.DefaultUserAgent,
                extraHeaders: new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    { "Content-Type", "application/x-www-form-urlencoded" }
                },
                binaryResponse: false,
                playlistKey: null);
        }

        /// <summary>module/youth_day_vip_upgrade.js �?升级概念�?VIP 奖励�?/summary>
        public Task<ApiResponse> UpgradeYouthDayVipAsync()
        {
            var useridToken = _userInfo != null ? _userInfo["userid"] : null;
            long useridNum = 0;
            if (useridToken != null && useridToken.Type != JTokenType.Null)
            {
                if (useridToken.Type == JTokenType.Integer || useridToken.Type == JTokenType.Float)
                    useridNum = useridToken.Value<long>();
                else
                    long.TryParse(useridToken.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out useridNum);
            }

            return PostAndroidCoreAsync(
                "https://gateway.kugou.com/youth/v1/listen_song/upgrade_vip_reward",
                string.Empty,
                isJsonBody: false,
                extraQuery: new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    { "kugouid", useridNum.ToString(CultureInfo.InvariantCulture) },
                    { "ad_type", "1" }
                },
                userAgent: KuGouConfig.DefaultUserAgent,
                extraHeaders: null,
                binaryResponse: false,
                playlistKey: null);
        }

        private Task<ApiResponse> GetAndroidCoreAsync(
            string url,
            IDictionary<string, string> extraQuery,
            string userAgent,
            IDictionary<string, string> extraHeaders,
            bool encryptKeyFromHash = false)
        {
            return SendAndroidCoreAsync(
                HttpMethod.Get,
                url,
                bodyText: string.Empty,
                isJsonBody: false,
                extraQuery: extraQuery,
                userAgent: userAgent,
                extraHeaders: extraHeaders,
                binaryResponse: false,
                playlistKey: null,
                encryptKeyFromHash: encryptKeyFromHash);
        }

        private Task<ApiResponse> PostAndroidCoreAsync(
            string url,
            string bodyText,
            bool isJsonBody,
            IDictionary<string, string> extraQuery,
            string userAgent,
            IDictionary<string, string> extraHeaders,
            bool binaryResponse,
            string playlistKey)
        {
            return SendAndroidCoreAsync(
                HttpMethod.Post,
                url,
                bodyText,
                isJsonBody,
                extraQuery,
                userAgent,
                extraHeaders,
                binaryResponse,
                playlistKey,
                encryptKeyFromHash: false);
        }

        private async Task<ApiResponse> SendAndroidCoreAsync(
            HttpMethod method,
            string url,
            string bodyText,
            bool isJsonBody,
            IDictionary<string, string> extraQuery,
            string userAgent,
            IDictionary<string, string> extraHeaders,
            bool binaryResponse,
            string playlistKey,
            bool encryptKeyFromHash)
        {
            var clienttime = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var query = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["dfid"] = _device.Dfid,
                ["mid"] = _device.Mid,
                ["uuid"] = "-",
                ["appid"] = KuGouConfig.AppId.ToString(CultureInfo.InvariantCulture),
                ["clientver"] = KuGouConfig.ClientVer.ToString(CultureInfo.InvariantCulture),
                ["clienttime"] = clienttime.ToString(CultureInfo.InvariantCulture)
            };

            if (extraQuery != null)
            {
                foreach (var kv in extraQuery)
                    query[kv.Key] = kv.Value;
            }

            if (_userInfo != null)
            {
                var token = _userInfo.Value<string>("token");
                if (!string.IsNullOrEmpty(token))
                    query["token"] = token;

                var userid = _userInfo["userid"];
                if (userid != null && userid.Type != JTokenType.Null)
                {
                    var uid = Convert.ToString(userid, CultureInfo.InvariantCulture);
                    if (!string.IsNullOrEmpty(uid) && uid != "0")
                        query["userid"] = uid;
                }
            }

            // request.js encryptKey: signKey(params.hash, mid, userid, appid)
            if (encryptKeyFromHash && query.ContainsKey("hash"))
            {
                query["key"] = Signature.SignKey(
                    query["hash"],
                    query["mid"],
                    query.ContainsKey("userid") ? query["userid"] : "0",
                    query["appid"]);
            }

            var bodyForSign = bodyText ?? string.Empty;
            query["signature"] = Signature.AndroidParams(query, bodyForSign);

            var uri = AppendQuery(url, query);
            using (var request = new HttpRequestMessage(method, uri))
            {
                if (method != HttpMethod.Get)
                {
                    if (isJsonBody)
                    {
                        var bytes = Encoding.UTF8.GetBytes(bodyForSign);
                        var content = new ByteArrayContent(bytes);
                        content.Headers.TryAddWithoutValidation("Content-Type", "application/json");
                        request.Content = content;
                    }
                    else
                    {
                        var bytes = Encoding.UTF8.GetBytes(bodyForSign);
                        var content = new ByteArrayContent(bytes);
                        content.Headers.TryAddWithoutValidation("Content-Type", "text/plain");
                        request.Content = content;
                    }
                }

                request.Headers.TryAddWithoutValidation(
                    "User-Agent",
                    string.IsNullOrEmpty(userAgent) ? KuGouConfig.DefaultUserAgent : userAgent);
                request.Headers.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
                request.Headers.TryAddWithoutValidation("dfid", _device.Dfid);
                request.Headers.TryAddWithoutValidation("clienttime", query["clienttime"]);
                request.Headers.TryAddWithoutValidation("mid", _device.Mid);
                request.Headers.TryAddWithoutValidation("kg-rc", "1");
                request.Headers.TryAddWithoutValidation("kg-thash", "5d816a0");
                request.Headers.TryAddWithoutValidation("kg-rec", "1");
                request.Headers.TryAddWithoutValidation("kg-rf", "B9EDA08A64250DEFFBCADDEE00F8F25F");

                if (extraHeaders != null)
                {
                    foreach (var kv in extraHeaders)
                        request.Headers.TryAddWithoutValidation(kv.Key, kv.Value);
                }

                using (var response = await _http.SendAsync(request).ConfigureAwait(false))
                {
                    var ssa = GetHeader(response, "ssa-code")
                        ?? GetHeader(response, "SSA-CODE")
                        ?? GetHeader(response, "ssa");


                    JObject json;
                    if (binaryResponse)
                    {
                        var raw = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                        var b64 = Convert.ToBase64String(raw);
                        var decrypted = CryptoUtil.PlaylistAesDecrypt(b64, playlistKey);
                        json = decrypted as JObject ?? new JObject { ["raw"] = decrypted };
                    }
                    else
                    {
                        var text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                        try
                        {
                            json = JObject.Parse(text);
                        }
                        catch (Exception ex)
                        {
                            throw new InvalidOperationException("Non-JSON response: " + text, ex);
                        }
                    }

                    if (!string.IsNullOrEmpty(ssa) && json["ssaCode"] == null)
                        json["ssaCode"] = ssa;

                    return new ApiResponse
                    {
                        Body = json,
                        SsaCode = ssa,
                        HttpStatus = response.StatusCode
                    };
                }
            }
        }

        public async Task<ApiResponse> SendMobileCodeAsync(string mobile)
        {
            var body = new JObject
            {
                ["businessid"] = 5,
                ["mobile"] = mobile,
                ["plat"] = 3
            };

            return await PostAndroidCoreAsync(
                "http://login.user.kugou.com/v7/send_mobile_code",
                body.ToString(Formatting.None),
                isJsonBody: true,
                extraQuery: null,
                userAgent: KuGouConfig.DefaultUserAgent,
                extraHeaders: null,
                binaryResponse: false,
                playlistKey: null).ConfigureAwait(false);
        }

        public async Task<ApiResponse> LoginByVerifyCodeAsync(string mobile, string code, string userid = null)
        {
            var dateTime = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            // Exact JSON shape/order as KuGouMusicApi: JSON.stringify({ mobile, code })
            var plain = string.Format(
                CultureInfo.InvariantCulture,
                "{{\"mobile\":\"{0}\",\"code\":\"{1}\"}}",
                mobile ?? string.Empty,
                code ?? string.Empty);
            var encrypt = CryptoUtil.AesEncrypt(plain);

            // Same mask as login_cellphone.js: substring(0,2) + ***** + substring(10,11)
            var maskedMobile = mobile.Length >= 11
                ? mobile.Substring(0, 2) + "*****" + mobile.Substring(10, 1)
                : mobile;

            var t2 = CryptoUtil.AesEncryptFixed(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}|0f607264fc6318a92b9e13c65db7cd3c|{1}|{2}|{3}",
                    _device.Guid,
                    _device.Mac,
                    _device.Dev,
                    dateTime),
                KuGouConfig.LiteT2Key,
                KuGouConfig.LiteT2Iv);

            var t1 = CryptoUtil.AesEncryptFixed(
                "|" + dateTime.ToString(CultureInfo.InvariantCulture),
                KuGouConfig.LiteT1Key,
                KuGouConfig.LiteT1Iv);

            var body = new JObject
            {
                ["plat"] = 1,
                ["support_multi"] = 1,
                ["t1"] = t1,
                ["t2"] = t2,
                ["clienttime_ms"] = dateTime,
                ["mobile"] = maskedMobile,
                ["key"] = Signature.SignParamsKey(dateTime),
                ["pk"] = CryptoUtil.RsaEncryptRawUpper(new JObject
                {
                    ["clienttime_ms"] = dateTime,
                    ["key"] = encrypt.Key
                }),
                ["params"] = encrypt.Str,
                ["dfid"] = _device.Dfid,
                ["dev"] = _device.Dev,
                ["gitversion"] = "5f0b7c4"
            };

            if (!string.IsNullOrEmpty(userid))
                body["userid"] = userid;


            var response = await PostAndroidCoreAsync(
                "https://loginserviceretry.kugou.com/v7/login_by_verifycode",
                body.ToString(Formatting.None),
                isJsonBody: true,
                extraQuery: null,
                userAgent: KuGouConfig.LoginUserAgent,
                extraHeaders: new Dictionary<string, string> { { "support-calm", "1" } },
                binaryResponse: false,
                playlistKey: null).ConfigureAwait(false);

            MergeSecuParams(response.Body, encrypt.Key);
            return response;
        }

        public async Task<ApiResponse> GetVerifyInfoAsync(string eventId)
        {
            var body = new JObject
            {
                ["eventid"] = eventId,
                ["userid"] = 0,
                ["platid"] = 2,
                ["rtype"] = 1,
                ["wasm"] = 1,
                ["i"] = "",
                ["sid"] = "",
                ["edt"] = ""
            };

            return await PostAndroidCoreAsync(
                "https://gateway.kugou.com/verifyservice/v3/get_verify_info",
                body.ToString(Formatting.None),
                isJsonBody: true,
                extraQuery: null,
                userAgent: KuGouConfig.DefaultUserAgent,
                extraHeaders: null,
                binaryResponse: false,
                playlistKey: null).ConfigureAwait(false);
        }

                private async Task<ApiResponse> VerifyUserInfoAsync(string eventId, int vType, string verifyCode)
        {
            var fingerprint = BehaviorFingerprint.Generate(
                _device.Mid,
                "0",
                _device.Dfid,
                _device.WebGlHash);
            return await VerifyUserInfoWithFingerprintAsync(eventId, vType, verifyCode, fingerprint)
                .ConfigureAwait(false);
        }

        private async Task<ApiResponse> VerifyUserInfoWithFingerprintAsync(
            string eventId,
            int vType,
            string verifyCode,
            SidEdtPair fingerprint)
        {
            vType = vType == 0 ? 23 : vType;

            var dataMap = new JObject
            {
                ["eventid"] = eventId,
                ["userid"] = 0,
                ["platid"] = 2,
                ["v_type"] = vType,
                ["wasm"] = 1,
                ["i"] = "",
                ["sid"] = fingerprint.Sid ?? string.Empty,
                ["edt"] = fingerprint.Edt ?? string.Empty
            };

            if (vType == 23)
            {
                var encrypt = CryptoUtil.AesEncrypt("{}");
                dataMap["verifycode"] = verifyCode ?? string.Empty;
                dataMap["pk"] = CryptoUtil.RsaEncryptRawHex(new JObject { ["key"] = encrypt.Key }, upperCase: false);
                dataMap["params"] = encrypt.Str;
            }
            else if (vType == 32)
            {
                var encrypt = CryptoUtil.AesEncrypt(new JObject { ["code"] = verifyCode ?? string.Empty });
                dataMap["code"] = verifyCode ?? string.Empty;
                dataMap["pk"] = CryptoUtil.RsaEncryptRawHex(new JObject { ["key"] = encrypt.Key }, upperCase: false);
                dataMap["params"] = encrypt.Str;
            }

            return await PostAndroidCoreAsync(
                "https://verifyservice.kugou.com/v4/verify_user_info",
                dataMap.ToString(Formatting.None),
                isJsonBody: true,
                extraQuery: new Dictionary<string, string> { { "clientver", "11510" } },
                userAgent: KuGouConfig.DefaultUserAgent,
                extraHeaders: null,
                binaryResponse: false,
                playlistKey: null).ConfigureAwait(false);
        }

        public async Task<ApiResponse> ResolveRiskAndRetryAsync(
            ApiResponse failed,
            Func<Task<ApiResponse>> retry,
            Func<string, Task<string>> promptSmsCode)
        {
            var eventId = failed.EventId;
            if (string.IsNullOrEmpty(eventId))
                throw new InvalidOperationException("Risk verify required but no ssa-code/eventid in response.");

            var infoResp = await GetVerifyInfoAsync(eventId).ConfigureAwait(false);
            if (!infoResp.IsOk)
                throw new InvalidOperationException("获取验证信息失败: " + infoResp.Body);

            var data = infoResp.Body["data"] as JObject ?? infoResp.Body;
            var vType = data.Value<int?>("v_type") ?? 23;
            string verifyCode;

            if (vType == 32)
            {
                verifyCode = await promptSmsCode("请输入风控短信验证码: ").ConfigureAwait(false);
            }
            else
            {
                var txAppId = (data.Value<string>("txappid") ?? string.Empty).Trim();
                var captcha = await TencentCaptchaBridge.SolveAsync(txAppId, TimeSpan.FromMinutes(3)).ConfigureAwait(false);
                var payload = new JObject
                {
                    ["ticket"] = captcha.Ticket,
                    ["randstr"] = captcha.Randstr,
                    ["txappid"] = txAppId
                };
                verifyCode = "KGCodeTX|" + payload.ToString(Formatting.None);

                if (captcha.Ticket == null || captcha.Ticket.Length < 80)
                {
                    throw new InvalidOperationException(
                        "Tencent ticket too short (len=" + (captcha.Ticket != null ? captcha.Ticket.Length : 0)
                        + "). Use latest POST callback build.");
                }
            }

            var verifyResp = await VerifyUserInfoAsync(eventId, vType, verifyCode).ConfigureAwait(false);
            if (!verifyResp.IsOk)
                throw new InvalidOperationException("二次验证失败: " + verifyResp.Body);

            return await retry().ConfigureAwait(false);
        }


        private static void MergeSecuParams(JObject response, string aesTempKey)
        {
            if (response == null)
                return;

            if (response.Value<int?>("status") != 1)
                return;

            var data = response["data"] as JObject;
            if (data == null)
                return;

            var secu = data.Value<string>("secu_params");
            if (string.IsNullOrEmpty(secu))
                return;

            var tokenPayload = CryptoUtil.AesDecrypt(secu, aesTempKey);
            var tokenObj = tokenPayload as JObject;
            if (tokenObj != null)
            {
                foreach (var prop in tokenObj.Properties())
                    data[prop.Name] = prop.Value;
            }
            else if (tokenPayload != null && tokenPayload.Type == JTokenType.String)
            {
                data["token"] = tokenPayload.Value<string>();
            }
        }

        private static string GetHeader(HttpResponseMessage response, string name)
        {
            IEnumerable<string> values;
            if (response.Headers.TryGetValues(name, out values))
                return values.FirstOrDefault();
            if (response.Content != null && response.Content.Headers.TryGetValues(name, out values))
                return values.FirstOrDefault();
            return null;
        }

        private static Uri AppendQuery(string url, IDictionary<string, string> query)
        {
            var sb = new StringBuilder(url);
            sb.Append(url.IndexOf('?') >= 0 ? "&" : "?");
            var first = true;
            foreach (var kv in query)
            {
                if (!first)
                    sb.Append('&');
                first = false;
                sb.Append(Uri.EscapeDataString(kv.Key));
                sb.Append('=');
                sb.Append(Uri.EscapeDataString(kv.Value ?? string.Empty));
            }
            return new Uri(sb.ToString());
        }

        public void Dispose()
        {
            _http.Dispose();
        }
    }

    internal static class DateTimeOffsetUnix
    {
        private static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        public static long ToUnixTimeSeconds(this DateTimeOffset dto)
        {
            return (long)(dto.UtcDateTime - Epoch).TotalSeconds;
        }

        public static long ToUnixTimeMilliseconds(this DateTimeOffset dto)
        {
            return (long)(dto.UtcDateTime - Epoch).TotalMilliseconds;
        }
    }
}
