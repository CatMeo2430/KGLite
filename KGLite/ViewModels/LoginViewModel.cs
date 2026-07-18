using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using KGLite.KuGou;
using KGLite.Services;

namespace KGLite.ViewModels
{
    internal sealed class LoginViewModel : ViewModelBase
    {
        private readonly PhoneLoginService _loginService;
        private readonly RelayCommand _sendCodeCommand;
        private readonly RelayCommand _loginCommand;
        private readonly RelayCommand _submitRiskSmsCommand;
        private readonly RelayCommand _cancelCommand;
        private TaskCompletionSource<string> _riskSmsTcs;

        private string _mobile = string.Empty;
        private string _verificationCode = string.Empty;
        private string _riskSmsCode = string.Empty;
        private string _statusMessage = "输入手机号并获取验证码";
        private bool _isBusy;
        private bool _showRiskSms;
        private bool _showAccountPicker;
        private AccountItemViewModel _selectedAccount;
        private string _pendingMobile;
        private string _pendingCode;

        public LoginViewModel(AuthSession session)
        {
            _loginService = new PhoneLoginService(session ?? AuthSession.Load() ?? new AuthSession());
            Accounts = new ObservableCollection<AccountItemViewModel>();

            _sendCodeCommand = new RelayCommand(() => { _ = SendCodeAsync(); }, () => !IsBusy && !ShowAccountPicker);
            _loginCommand = new RelayCommand(() => { _ = LoginAsync(); }, () => !IsBusy);
            _submitRiskSmsCommand = new RelayCommand(SubmitRiskSms, () => ShowRiskSms && !IsBusy);
            _cancelCommand = new RelayCommand(() => RequestClose(false), () => !IsBusy);
        }

        public event Action<bool> CloseRequested;

        public ObservableCollection<AccountItemViewModel> Accounts { get; }

        public string Mobile
        {
            get { return _mobile; }
            set { Set(ref _mobile, value); }
        }

        public string VerificationCode
        {
            get { return _verificationCode; }
            set { Set(ref _verificationCode, value); }
        }

        public string RiskSmsCode
        {
            get { return _riskSmsCode; }
            set { Set(ref _riskSmsCode, value); }
        }

        public string StatusMessage
        {
            get { return _statusMessage; }
            set { Set(ref _statusMessage, value); }
        }

        public bool IsBusy
        {
            get { return _isBusy; }
            private set
            {
                if (Set(ref _isBusy, value))
                {
                    _sendCodeCommand.RaiseCanExecuteChanged();
                    _loginCommand.RaiseCanExecuteChanged();
                    _submitRiskSmsCommand.RaiseCanExecuteChanged();
                    _cancelCommand.RaiseCanExecuteChanged();
                }
            }
        }

        public bool ShowRiskSms
        {
            get { return _showRiskSms; }
            private set
            {
                if (Set(ref _showRiskSms, value))
                    _submitRiskSmsCommand.RaiseCanExecuteChanged();
            }
        }

        public bool ShowAccountPicker
        {
            get { return _showAccountPicker; }
            private set
            {
                if (Set(ref _showAccountPicker, value))
                    _sendCodeCommand.RaiseCanExecuteChanged();
            }
        }

        public AccountItemViewModel SelectedAccount
        {
            get { return _selectedAccount; }
            set { Set(ref _selectedAccount, value); }
        }

        public RelayCommand SendCodeCommand { get { return _sendCodeCommand; } }
        public RelayCommand LoginCommand { get { return _loginCommand; } }
        public RelayCommand SubmitRiskSmsCommand { get { return _submitRiskSmsCommand; } }
        public RelayCommand CancelCommand { get { return _cancelCommand; } }

        public PhoneLoginService LoginService
        {
            get { return _loginService; }
        }

        private async Task SendCodeAsync()
        {
            var mobile = (Mobile ?? string.Empty).Trim();
            if (mobile.Length != 11 || !mobile.All(char.IsDigit))
            {
                StatusMessage = "请输入 11 位手机号";
                return;
            }

            IsBusy = true;
            ShowRiskSms = false;
            try
            {
                StatusMessage = "正在发送验证码…";
                await _loginService.SendVerificationCodeAsync(mobile, PromptRiskSmsAsync).ConfigureAwait(true);
                StatusMessage = "验证码已发送，请查收短信";
            }
            catch (Exception ex)
            {
                StatusMessage = ex.Message;
            }
            finally
            {
                IsBusy = false;
            }
        }

        private async Task LoginAsync()
        {
            if (ShowAccountPicker)
            {
                await LoginSelectedAccountAsync().ConfigureAwait(true);
                return;
            }

            var mobile = (Mobile ?? string.Empty).Trim();
            var code = (VerificationCode ?? string.Empty).Trim();
            if (mobile.Length != 11 || !mobile.All(char.IsDigit))
            {
                StatusMessage = "请输入 11 位手机号";
                return;
            }
            if (string.IsNullOrEmpty(code))
            {
                StatusMessage = "请输入短信验证码";
                return;
            }

            IsBusy = true;
            try
            {
                StatusMessage = "正在登录…";
                var result = await _loginService.LoginAsync(mobile, code, null, PromptRiskSmsAsync).ConfigureAwait(true);
                if (result.NeedsAccountSelection)
                {
                    _pendingMobile = mobile;
                    _pendingCode = code;
                    Accounts.Clear();
                    foreach (var item in result.Accounts)
                        Accounts.Add(item);
                    SelectedAccount = Accounts.FirstOrDefault();
                    ShowAccountPicker = true;
                    StatusMessage = "该手机号绑定了多个账号，请选择一个后再次点击登录";
                    return;
                }

                if (!result.Success)
                {
                    StatusMessage = result.ErrorMessage ?? "登录失败";
                    return;
                }

                await _loginService.ClaimVipAfterLoginAsync().ConfigureAwait(true);
                StatusMessage = "登录成功: " + result.Nickname;
                RequestClose(true);
            }
            catch (Exception ex)
            {
                StatusMessage = ex.Message;
            }
            finally
            {
                IsBusy = false;
            }
        }

        private async Task LoginSelectedAccountAsync()
        {
            if (SelectedAccount == null)
            {
                StatusMessage = "请选择一个账号";
                return;
            }

            IsBusy = true;
            try
            {
                StatusMessage = "正在登录所选账号…";
                var result = await _loginService.CompleteLoginWithUserIdAsync(
                    _pendingMobile,
                    _pendingCode,
                    SelectedAccount.UserId,
                    PromptRiskSmsAsync).ConfigureAwait(true);

                if (!result.Success)
                {
                    StatusMessage = result.ErrorMessage ?? "登录失败";
                    return;
                }

                await _loginService.ClaimVipAfterLoginAsync().ConfigureAwait(true);
                RequestClose(true);
            }
            catch (Exception ex)
            {
                StatusMessage = ex.Message;
            }
            finally
            {
                IsBusy = false;
            }
        }

        private void SubmitRiskSms()
        {
            var code = (RiskSmsCode ?? string.Empty).Trim();
            if (_riskSmsTcs != null && !string.IsNullOrEmpty(code))
            {
                _riskSmsTcs.TrySetResult(code);
                _riskSmsTcs = null;
                ShowRiskSms = false;
            }
        }

        private Task<string> PromptRiskSmsAsync(string message)
        {
            _riskSmsTcs = new TaskCompletionSource<string>();
            Application.Current.Dispatcher.Invoke(() =>
            {
                ShowRiskSms = true;
                StatusMessage = string.IsNullOrEmpty(message) ? "请输入风控短信验证码" : message;
            });
            return _riskSmsTcs.Task;
        }

        private void RequestClose(bool success)
        {
            var handler = CloseRequested;
            if (handler != null)
                handler(success);
        }
    }
}
