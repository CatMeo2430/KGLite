using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace KGLite.KuGou
{
    /// <summary>
    /// Mirrors MoeKoe OnlineMusicQueue.js play URL resolution (privilege/lite + song/url).
    /// </summary>
    internal static class PlayUrlResolver
    {
        private static readonly string[] QualityLevels = { "128", "320", "flac", "high", "viper_atmos", "viper_clear", "viper_tape" };

        public sealed class PlayUrlResult
        {
            public bool Ok { get; set; }
            public bool IsPreview { get; set; }
            public string Url { get; set; }
            public string Hash { get; set; }
            public string Quality { get; set; }
            public string ExtName { get; set; }
            public JObject Raw { get; set; }
            public string Error { get; set; }
        }

        public static async Task<PlayUrlResult> ResolveAsync(KuGouClient client, string hash, bool isAuthenticated, string preferredQuality = "128")
        {
            if (string.IsNullOrWhiteSpace(hash))
                return Fail("hash is empty");

            hash = hash.Trim();
            var quality = NormalizeQuality(preferredQuality);

            if (!isAuthenticated)
            {
                var resp = await client.GetSongUrlAsync(hash, quality: quality, freePart: true).ConfigureAwait(false);
                return FromSongUrlResponse(resp.Body, hash, quality, preview: true);
            }

            var candidates = BuildFallbackCandidates(hash, quality);
            try
            {
                var priv = await client.GetPrivilegeLiteAsync(hash).ConfigureAwait(false);
                if (priv.IsOk)
                {
                    var fromPriv = BuildCandidatesFromPrivilege(priv.Body, hash, quality);
                    if (fromPriv.Count > 0)
                        candidates = fromPriv;
                }
            }
            catch (Exception)
            {
                /* privilege/lite optional; fall back to original hash */
            }

            JObject lastBody = null;
            foreach (var c in candidates)
            {
                var resp = await client.GetSongUrlAsync(
                    c.Hash,
                    quality: c.Quality,
                    freePart: false,
                    ppageId: KuGouConfig.SongUrlPpageIdPlay).ConfigureAwait(false);

                lastBody = resp.Body;
                var hit = TryParseSongUrl(resp.Body, c.Hash, c.Quality, preview: false);
                if (hit != null)
                    return hit;
            }

            var preview = await client.GetSongUrlAsync(hash, quality: quality, freePart: true).ConfigureAwait(false);
            var previewHit = TryParseSongUrl(preview.Body, hash, quality, preview: true);
            if (previewHit != null)
                return previewHit;

            return lastBody != null
                ? FromSongUrlResponse(lastBody, hash, quality)
                : Fail("未能获取播放链接");
        }

        private static PlayUrlResult TryParseSongUrl(JObject body, string hash, string quality, bool preview)
        {
            if (body == null || body.Value<int?>("status") != 1)
                return null;

            var ext = body.Value<string>("extName");
            if (string.Equals(ext, "mp4", StringComparison.OrdinalIgnoreCase))
                return null;

            var urls = body["url"] as JArray;
            var url = urls != null && urls.Count > 0 ? urls[0].Value<string>() : null;
            if (string.IsNullOrEmpty(url))
                return null;

            return new PlayUrlResult
            {
                Ok = true,
                IsPreview = preview,
                Url = url,
                Hash = hash,
                Quality = quality,
                ExtName = ext,
                Raw = body
            };
        }

        private static PlayUrlResult FromSongUrlResponse(JObject body, string hash, string quality, bool preview = false)
        {
            if (body == null)
                return Fail("empty response");

            if (body.Value<int?>("status") != 1)
            {
                var msg = body.Value<string>("msg") ?? body["data"]?.ToString() ?? body.ToString();
                return Fail(msg);
            }

            var urls = body["url"] as JArray;
            var url = urls != null && urls.Count > 0 ? urls[0].Value<string>() : null;
            if (string.IsNullOrEmpty(url))
                return Fail("url array empty");

            return new PlayUrlResult
            {
                Ok = true,
                IsPreview = preview,
                Url = url,
                Hash = hash,
                Quality = quality,
                ExtName = body.Value<string>("extName"),
                Raw = body
            };
        }

        private static PlayUrlResult Fail(string error)
        {
            return new PlayUrlResult { Ok = false, Error = error };
        }

        private static string NormalizeQuality(string quality)
        {
            quality = (quality ?? "128").Trim();
            return QualityLevels.Contains(quality) ? quality : "128";
        }

        private static List<Candidate> BuildFallbackCandidates(string hash, string quality)
        {
            var chain = GetFallbackChain(quality);
            return chain.Select(q => new Candidate { Hash = hash, Quality = q }).ToList();
        }

        private static List<Candidate> BuildCandidatesFromPrivilege(JObject body, string originalHash, string quality)
        {
            var variants = new List<JObject>();
            var data = body["data"] as JArray;
            if (data != null)
            {
                foreach (var item in data.OfType<JObject>())
                {
                    variants.Add(item);
                    var relate = item["relate_goods"] as JArray;
                    if (relate == null) continue;
                    foreach (var r in relate.OfType<JObject>())
                        variants.Add(r);
                }
            }

            var byQuality = new Dictionary<string, Candidate>(StringComparer.Ordinal);
            foreach (var v in variants)
            {
                var h = v.Value<string>("hash");
                var q = v.Value<string>("quality");
                var level = v.Value<int?>("level") ?? 0;
                if (string.IsNullOrEmpty(h) || level == 0 || string.IsNullOrEmpty(q))
                    continue;
                if (!QualityLevels.Contains(q))
                    continue;
                if (!byQuality.ContainsKey(q))
                    byQuality[q] = new Candidate { Hash = h, Quality = q };
            }

            var chain = GetFallbackChain(quality);
            var list = chain.Select(q => byQuality.ContainsKey(q) ? byQuality[q] : null).Where(c => c != null).ToList();
            if (list.Count > 0)
                return list;

            return BuildFallbackCandidates(originalHash, quality);
        }

        private static List<string> GetFallbackChain(string quality)
        {
            var q = NormalizeQuality(quality);
            var idx = Array.IndexOf(QualityLevels, q);
            if (idx < 0) idx = 0;
            var chain = new List<string>();
            for (var i = idx; i >= 0; i--)
                chain.Add(QualityLevels[i]);
            return chain;
        }

        private sealed class Candidate
        {
            public string Hash { get; set; }
            public string Quality { get; set; }
        }
    }
}
