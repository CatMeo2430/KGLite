using System.Windows;
using System.Windows.Input;
using KGLite.KuGou;
using KGLite.Helpers;
using KGLite.ViewModels;

namespace KGLite
{
    public partial class MainWindow : Window
    {
        private readonly MainViewModel _viewModel = new MainViewModel();

        public MainWindow()
        {
            InitializeComponent();
            DataContext = _viewModel;
            SourceInitialized += (s, e) => WindowTheme.ApplyDarkTitleBar(this);
            Loaded += OnLoaded;
            Closed += OnClosed;
        }

        private async void OnLoaded(object sender, RoutedEventArgs e)
        {
            await _viewModel.InitializeAsync().ConfigureAwait(true);
        }

        private void OnClosed(object sender, System.EventArgs e)
        {
            _viewModel.Dispose();
        }

        private void SongList_OnMouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (_viewModel.PlaySelectedCommand.CanExecute(null))
                _viewModel.PlaySelectedCommand.Execute(null);
        }

        private void ProgressSlider_OnPreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            _viewModel.IsDraggingSlider = true;
        }

        private void ProgressSlider_OnPreviewMouseUp(object sender, MouseButtonEventArgs e)
        {
            _viewModel.IsDraggingSlider = false;
            _viewModel.CommitSeek();
        }
    }
}
