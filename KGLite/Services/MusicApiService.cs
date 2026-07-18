using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using KGLite.KuGou;
using KGLite.ViewModels;
using Newtonsoft.Json.Linq;

namespace KGLite.Services
{
    internal sealed class MusicApiService : IDisposable
    {
        private AuthSession _session;
        private KuGouClient _client;

        public bool IsAuthenticated
        {
            get { return _session != null && _session.IsAuthenticated; }
        }

        public string StatusSummary
        {
            get
            {
                if (_session == null || _session.Device == null)
                    return "未登录 — 请点击「重新登录」";
                if (!IsAuthenticated)
                    return "未登录（可搜索；完整播放需登录）";
                return "已登录: " + (_session.Nickname ?? _session.UserId);
            }
        }

        public async Task InitializeAsync()
        {
            _session = AuthSession.Load();
            if (_session == null || _session.Device == null)
            {
                _session = new AuthSession { Device = DeviceIdentity.CreateNew() };
                return;
            }

            _client = new KuGouClient(_session.Device);
            if (!IsAuthenticated)
                return;

            _client.ApplySession(_session);
            await _client.EnsureSessionFreshAsync(probeUserDetail: false).ConfigureAwait(false);
            _session.UserInfo = (JObject)_client.UserInfo.DeepClone();
            _session.Save();
            await DailyVipClaim.TryClaimAsync(_client, _session).ConfigureAwait(false);
        }

        public async Task<IReadOnlyList<SongItemViewModel>> SearchAsync(string keywords)
        {
            EnsureClient();
            var response = await _client.SearchAsync(keywords, page: 1, pageSize: 30).ConfigureAwait(false);
            if (!response.IsOk)
                throw new InvalidOperationException("搜索失败: status=" + response.Body?.Value<int?>("status"));

            var data = response.Body?["data"] as JObject;
            var lists = data?["lists"] as JArray;
            if (lists == null || lists.Count == 0)
                return Array.Empty<SongItemViewModel>();

            var items = new List<SongItemViewModel>();
            foreach (var token in lists.OfType<JObject>())
            {
                var hash = PickSongHash(token);
                if (string.IsNullOrEmpty(hash))
                    continue;
                items.Add(new SongItemViewModel
                {
                    Title = token.Value<string>("SongName") ?? token.Value<string>("OriSongName") ?? "?",
                    Artist = token.Value<string>("SingerName") ?? "?",
                    Hash = hash,
                    DurationText = token.Value<string>("Duration") ?? string.Empty
                });
            }

            return items;
        }

        public async Task<PlayUrlResolver.PlayUrlResult> ResolvePlayUrlAsync(string hash)
        {
            EnsureClient();
            if (IsAuthenticated)
                await DailyVipClaim.TryClaimAsync(_client, _session).ConfigureAwait(false);

            return await PlayUrlResolver.ResolveAsync(_client, hash, IsAuthenticated).ConfigureAwait(false);
        }

        public async Task ReloadSessionAsync()
        {
            if (_client != null)
            {
                _client.Dispose();
                _client = null;
            }

            await InitializeAsync().ConfigureAwait(false);
        }

        public AuthSession CurrentSession
        {
            get { return _session; }
        }

        public void Dispose()
        {
            if (_client != null)
            {
                _client.Dispose();
                _client = null;
            }
        }

        private void EnsureClient()
        {
            if (_client != null)
                return;
            if (_session?.Device == null)
                throw new InvalidOperationException("无设备信息，请先登录。");
            _client = new KuGouClient(_session.Device);
            if (IsAuthenticated)
                _client.ApplySession(_session);
        }

        private static string PickSongHash(JObject song)
        {
            if (song == null)
                return null;
            var hq = song.Value<string>("HQFileHash");
            if (string.IsNullOrEmpty(hq))
            {
                var hqObj = song["HQ"] as JObject;
                hq = hqObj?.Value<string>("Hash");
            }
            var sq = song.Value<string>("SQFileHash");
            if (string.IsNullOrEmpty(sq))
            {
                var sqObj = song["SQ"] as JObject;
                sq = sqObj?.Value<string>("Hash");
            }
            return hq ?? sq ?? song.Value<string>("FileHash");
        }
    }
}
