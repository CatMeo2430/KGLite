using System.Windows;
using KGLite.KuGou;
using KGLite.Helpers;
using KGLite.ViewModels;

namespace KGLite
{
    internal partial class LoginWindow : Window
    {
        private readonly LoginViewModel _viewModel;

        public LoginWindow(AuthSession session)
        {
            InitializeComponent();
            _viewModel = new LoginViewModel(session);
            _viewModel.CloseRequested += OnCloseRequested;
            DataContext = _viewModel;
            SourceInitialized += (s, e) => WindowTheme.ApplyDarkTitleBar(this);
        }

        public bool LoginSucceeded { get; private set; }

        private void OnCloseRequested(bool success)
        {
            LoginSucceeded = success;
            DialogResult = success;
            Close();
        }

        protected override void OnClosed(System.EventArgs e)
        {
            _viewModel.CloseRequested -= OnCloseRequested;
            _viewModel.LoginService.Dispose();
            base.OnClosed(e);
        }
    }
}
