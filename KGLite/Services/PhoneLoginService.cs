using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using KGLite.KuGou;
using KGLite.ViewModels;
using Newtonsoft.Json.Linq;

namespace KGLite.Services
{
    internal sealed class LoginResult
    {
        public bool Success { get; set; }
        public string ErrorMessage { get; set; }
        public string Nickname { get; set; }
        public IList<AccountItemViewModel> Accounts { get; set; }
        public bool NeedsAccountSelection { get; set; }
    }

    internal sealed class PhoneLoginService : IDisposable
    {
        private readonly AuthSession _session;
        private KuGouClient _client;

        public PhoneLoginService(AuthSession session)
        {
            _session = session ?? new AuthSession();
        }

        public async Task EnsureDeviceReadyAsync()
        {
            if (_session.Device == null)
                _session.Device = DeviceIdentity.CreateNew();

            _client?.Dispose();
            _client = new KuGouClient(_session.Device);

            if (string.IsNullOrEmpty(_session.Device.Dfid) || _session.Device.Dfid.Length < 8)
            {
                var reg = await _client.RegisterDeviceAsync().ConfigureAwait(false);
                if (!reg.IsOk)
                    throw new InvalidOperationException("设备注册失败，请稍后重试。");
            }
        }

        public async Task SendVerificationCodeAsync(string mobile, Func<string, Task<string>> promptRiskSmsAsync)
        {
            await EnsureDeviceReadyAsync().ConfigureAwait(false);
            var response = await _client.SendMobileCodeAsync(mobile).ConfigureAwait(false);
            if (response.NeedsRiskVerify)
            {
                response = await _client.ResolveRiskAndRetryAsync(
                    response,
                    () => _client.SendMobileCodeAsync(mobile),
                    promptRiskSmsAsync).ConfigureAwait(false);
            }

            if (!response.IsOk)
            {
                var code = response.Body?.Value<int?>("error_code");
                throw new InvalidOperationException(
                    string.Format("验证码发送失败 (error_code={0})", code));
            }
        }

        public async Task<LoginResult> LoginAsync(
            string mobile,
            string code,
            string userid,
            Func<string, Task<string>> promptRiskSmsAsync)
        {
            await EnsureDeviceReadyAsync().ConfigureAwait(false);
            var login = await _client.LoginByVerifyCodeAsync(mobile, code, userid).ConfigureAwait(false);

            if (login.NeedsRiskVerify)
            {
                login = await _client.ResolveRiskAndRetryAsync(
                    login,
                    () => _client.LoginByVerifyCodeAsync(mobile, code, userid),
                    promptRiskSmsAsync).ConfigureAwait(false);
            }

            if (!login.IsOk)
            {
                return new LoginResult
                {
                    Success = false,
                    ErrorMessage = string.Format(
                        "登录失败 status={0} error_code={1}",
                        login.Body?.Value<int?>("status"),
                        login.Body?.Value<int?>("error_code"))
                };
            }

            JArray accounts;
            if (TryGetMultiAccounts(login.Body, out accounts))
            {
                return new LoginResult
                {
                    Success = false,
                    NeedsAccountSelection = true,
                    Accounts = accounts
                        .OfType<JObject>()
                        .Select((a, i) => new AccountItemViewModel
                        {
                            Index = i,
                            UserId = a.Value<string>("userid"),
                            Nickname = a.Value<string>("nickname") ?? "(未命名)",
                            Grade = a.Value<string>("p_grade") ?? string.Empty
                        })
                        .ToList()
                };
            }

            return CompleteLogin(login.Body?["data"] as JObject);
        }

        public LoginResult CompleteLoginWithUserId(string mobile, string code, string userid, Func<string, Task<string>> promptRiskSmsAsync)
        {
            return CompleteLoginWithUserIdAsync(mobile, code, userid, promptRiskSmsAsync).GetAwaiter().GetResult();
        }

        public async Task<LoginResult> CompleteLoginWithUserIdAsync(
            string mobile,
            string code,
            string userid,
            Func<string, Task<string>> promptRiskSmsAsync)
        {
            await EnsureDeviceReadyAsync().ConfigureAwait(false);
            var login = await _client.LoginByVerifyCodeAsync(mobile, code, userid).ConfigureAwait(false);
            if (!login.IsOk)
            {
                return new LoginResult
                {
                    Success = false,
                    ErrorMessage = "账号选择后登录失败。"
                };
            }

            return CompleteLogin(login.Body?["data"] as JObject);
        }

        private LoginResult CompleteLogin(JObject data)
        {
            if (data == null)
            {
                return new LoginResult
                {
                    Success = false,
                    ErrorMessage = "登录响应无用户数据。"
                };
            }

            _client.SetUserInfo(data);
            _session.UserInfo = (JObject)data.DeepClone();
            _session.Save();

            return new LoginResult
            {
                Success = true,
                Nickname = data.Value<string>("nickname") ?? _session.UserId
            };
        }

        public async Task ClaimVipAfterLoginAsync()
        {
            if (_client != null && _session.IsAuthenticated)
                await DailyVipClaim.TryClaimAsync(_client, _session).ConfigureAwait(false);
        }

        public AuthSession Session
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

        private static bool TryGetMultiAccounts(JObject login, out JArray accounts)
        {
            accounts = null;
            if (login == null)
                return false;

            var data = login["data"] as JObject;
            accounts = data?["info_list"] as JArray ?? login["info_list"] as JArray;
            return accounts != null && accounts.Count > 0;
        }
    }
}
