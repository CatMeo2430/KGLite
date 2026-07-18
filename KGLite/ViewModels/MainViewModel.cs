using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using KGLite;
using KGLite.Services;

namespace KGLite.ViewModels
{
    internal sealed class MainViewModel : ViewModelBase, IDisposable
    {
        private readonly MusicApiService _api = new MusicApiService();
        private readonly NaudioPlaybackService _player = new NaudioPlaybackService();
        private readonly DispatcherTimer _progressTimer;
        private readonly RelayCommand _searchCommand;
        private readonly RelayCommand _playPauseCommand;
        private readonly RelayCommand _playSelectedCommand;
        private readonly RelayCommand _nextCommand;
        private readonly RelayCommand _previousCommand;
        private readonly RelayCommand _loginCommand;

        private string _searchText = string.Empty;
        private string _statusText = "正在初始化…";
        private string _userSummary = string.Empty;
        private string _nowPlayingText = "未播放";
        private SongItemViewModel _selectedSong;
        private double _sliderPosition;
        private double _trackLengthSeconds = 1;
        private double _volume = 80;
        private bool _isPlaying;
        private bool _isBusy;
        private bool _isDraggingSlider;
        private int _playlistIndex = -1;
        private bool _singleLoopEnabled = true;
        private CancellationTokenSource _playCts;

        public MainViewModel()
        {
            Songs = new ObservableCollection<SongItemViewModel>();

            _searchCommand = new RelayCommand(() => _ = SearchAsync(), () => !IsBusy);
            _playPauseCommand = new RelayCommand(() => TogglePlayPause(), () => !IsBusy);
            _playSelectedCommand = new RelayCommand(() => _ = PlaySelectedAsync(), () => !IsBusy && SelectedSong != null);
            _nextCommand = new RelayCommand(() => _ = PlayStepAsync(1), () => !IsBusy && Songs.Count > 0);
            _previousCommand = new RelayCommand(() => _ = PlayStepAsync(-1), () => !IsBusy && Songs.Count > 0);
            _loginCommand = new RelayCommand(() => { _ = ShowLoginAsync(); }, () => !IsBusy);

            _progressTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            _progressTimer.Tick += (s, e) => UpdateProgressFromPlayer();
            _progressTimer.Start();

            _player.StateChanged += (s, e) => Application.Current.Dispatcher.BeginInvoke(new Action(SyncPlaybackState));
            _player.PlaybackEnded += (s, e) => Application.Current.Dispatcher.BeginInvoke(new Action(() => _ = OnTrackEndedAsync()));
            _player.Volume = (float)(_volume / 100.0);
        }

        public ObservableCollection<SongItemViewModel> Songs { get; }

        public string SearchText
        {
            get { return _searchText; }
            set { Set(ref _searchText, value); }
        }

        public string UserSummary
        {
            get { return _userSummary; }
            private set { Set(ref _userSummary, value); }
        }

        public string StatusText
        {
            get { return _statusText; }
            set { Set(ref _statusText, value); }
        }

        public string NowPlayingText
        {
            get { return _nowPlayingText; }
            set { Set(ref _nowPlayingText, value); }
        }

        public SongItemViewModel SelectedSong
        {
            get { return _selectedSong; }
            set
            {
                if (Set(ref _selectedSong, value))
                    _playSelectedCommand.RaiseCanExecuteChanged();
            }
        }

        public bool IsPlaying
        {
            get { return _isPlaying; }
            private set
            {
                if (Set(ref _isPlaying, value))
                    Raise(nameof(PlayPauseLabel));
            }
        }

        public string PlayPauseLabel
        {
            get { return IsPlaying ? "暂停" : "播放"; }
        }

        public bool IsBusy
        {
            get { return _isBusy; }
            private set
            {
                if (Set(ref _isBusy, value))
                {
                    _searchCommand.RaiseCanExecuteChanged();
                    _playPauseCommand.RaiseCanExecuteChanged();
                    _playSelectedCommand.RaiseCanExecuteChanged();
                    _nextCommand.RaiseCanExecuteChanged();
                    _previousCommand.RaiseCanExecuteChanged();
                    _loginCommand.RaiseCanExecuteChanged();
                }
            }
        }

        public double SliderPosition
        {
            get { return _sliderPosition; }
            set
            {
                if (Set(ref _sliderPosition, value))
                    Raise(nameof(PositionText));
            }
        }

        public double TrackLengthSeconds
        {
            get { return _trackLengthSeconds; }
            private set
            {
                if (Set(ref _trackLengthSeconds, value < 1 ? 1 : value))
                    Raise(nameof(DurationText));
            }
        }

        public string PositionText
        {
            get { return FormatTime(SliderPosition); }
        }

        public string DurationText
        {
            get { return FormatTime(TrackLengthSeconds); }
        }

        public double Volume
        {
            get { return _volume; }
            set
            {
                if (Set(ref _volume, value))
                    _player.Volume = (float)(value / 100.0);
            }
        }

        public bool IsDraggingSlider
        {
            get { return _isDraggingSlider; }
            set { _isDraggingSlider = value; }
        }

        public bool SingleLoopEnabled
        {
            get { return _singleLoopEnabled; }
            set { Set(ref _singleLoopEnabled, value); }
        }

        public RelayCommand SearchCommand { get { return _searchCommand; } }
        public RelayCommand PlayPauseCommand { get { return _playPauseCommand; } }
        public RelayCommand PlaySelectedCommand { get { return _playSelectedCommand; } }
        public RelayCommand NextCommand { get { return _nextCommand; } }
        public RelayCommand PreviousCommand { get { return _previousCommand; } }
        public RelayCommand LoginCommand { get { return _loginCommand; } }

        public async Task InitializeAsync()
        {
            try
            {
                await _api.InitializeAsync().ConfigureAwait(true);
                RefreshUserSummary();
                StatusText = "就绪，输入关键词搜索歌曲";
            }
            catch (Exception ex)
            {
                StatusText = "初始化失败: " + ex.Message;
            }
        }

        private async Task ShowLoginAsync()
        {
            var dialog = new LoginWindow(_api.CurrentSession)
            {
                Owner = Application.Current.MainWindow
            };
            var ok = dialog.ShowDialog() == true && dialog.LoginSucceeded;
            if (!ok)
                return;

            IsBusy = true;
            try
            {
                await _api.ReloadSessionAsync().ConfigureAwait(true);
                RefreshUserSummary();
                StatusText = "登录成功，可以搜索并播放";
            }
            catch (Exception ex)
            {
                StatusText = "刷新会话失败: " + ex.Message;
            }
            finally
            {
                IsBusy = false;
            }
        }

        private void RefreshUserSummary()
        {
            UserSummary = _api.StatusSummary;
        }

        public void CommitSeek()
        {
            _player.Seek(TimeSpan.FromSeconds(SliderPosition));
            UpdateProgressFromPlayer();
        }

        public void Dispose()
        {
            _progressTimer.Stop();
            _playCts?.Cancel();
            _playCts?.Dispose();
            _player.Dispose();
            _api.Dispose();
        }

        private async Task SearchAsync()
        {
            if (string.IsNullOrWhiteSpace(SearchText))
            {
                StatusText = "请输入搜索关键词。";
                return;
            }

            IsBusy = true;
            try
            {
                StatusText = "搜索中…";
                var results = await _api.SearchAsync(SearchText.Trim()).ConfigureAwait(true);
                Songs.Clear();
                foreach (var item in results)
                    Songs.Add(item);
                StatusText = results.Count == 0 ? "无搜索结果。" : string.Format("找到 {0} 首", results.Count);
                _playlistIndex = -1;
                _nextCommand.RaiseCanExecuteChanged();
                _previousCommand.RaiseCanExecuteChanged();
            }
            catch (Exception ex)
            {
                StatusText = "搜索失败: " + ex.Message;
            }
            finally
            {
                IsBusy = false;
            }
        }

        private async Task PlaySelectedAsync()
        {
            if (SelectedSong == null)
                return;
            _playlistIndex = Songs.IndexOf(SelectedSong);
            await PlaySongAsync(SelectedSong).ConfigureAwait(true);
        }

        private async Task PlayStepAsync(int delta)
        {
            if (Songs.Count == 0)
                return;
            if (_playlistIndex < 0)
                _playlistIndex = 0;
            else
                _playlistIndex = (_playlistIndex + delta + Songs.Count) % Songs.Count;

            SelectedSong = Songs[_playlistIndex];
            await PlaySongAsync(SelectedSong).ConfigureAwait(true);
        }

        private async Task PlaySongAsync(SongItemViewModel song)
        {
            IsBusy = true;
            _playCts?.Cancel();
            _playCts?.Dispose();
            _playCts = new CancellationTokenSource();
            var token = _playCts.Token;

            try
            {
                StatusText = "获取播放链接…";
                NowPlayingText = song.DisplayLine;
                var resolved = await _api.ResolvePlayUrlAsync(song.Hash).ConfigureAwait(true);
                if (!resolved.Ok)
                    throw new InvalidOperationException(resolved.Error ?? "无法获取播放链接");

                StatusText = resolved.IsPreview ? "试听模式播放中" : "完整音质播放中";
                await _player.PlayUrlAsync(resolved.Url, token).ConfigureAwait(true);
                SyncPlaybackState();
            }
            catch (OperationCanceledException)
            {
                /* ignore */
            }
            catch (Exception ex)
            {
                StatusText = "播放失败: " + ex.Message;
                NowPlayingText = "未播放";
            }
            finally
            {
                IsBusy = false;
            }
        }

        private void TogglePlayPause()
        {
            if (!_player.HasTrack && SelectedSong != null)
            {
                _ = PlaySelectedAsync();
                return;
            }

            _player.TogglePause();
            SyncPlaybackState();
        }

        private async Task OnTrackEndedAsync()
        {
            if (Songs.Count == 0 || _playlistIndex < 0)
                return;

            if (SingleLoopEnabled)
            {
                await PlaySongAsync(Songs[_playlistIndex]).ConfigureAwait(true);
                return;
            }

            await PlayStepAsync(1).ConfigureAwait(true);
        }

        private void SyncPlaybackState()
        {
            IsPlaying = _player.IsPlaying;
            UpdateProgressFromPlayer();
        }

        private void UpdateProgressFromPlayer()
        {
            if (_isDraggingSlider)
                return;

            var duration = _player.Duration.TotalSeconds;
            TrackLengthSeconds = duration > 0 ? duration : 1;
            SliderPosition = _player.Position.TotalSeconds;
            IsPlaying = _player.IsPlaying;
        }

        private static string FormatTime(double seconds)
        {
            if (seconds < 0 || double.IsNaN(seconds))
                seconds = 0;
            var ts = TimeSpan.FromSeconds(seconds);
            return ts.TotalHours >= 1
                ? string.Format("{0}:{1:D2}:{2:D2}", (int)ts.TotalHours, ts.Minutes, ts.Seconds)
                : string.Format("{0}:{1:D2}", ts.Minutes, ts.Seconds);
        }
    }
}
