using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using NAudio.Wave;

namespace KGLite.Services
{
    internal sealed class NaudioPlaybackService : IDisposable
    {
        private readonly object _gate = new object();
        private readonly HttpClient _http = new HttpClient();
        private WaveOutEvent _output;
        private Mp3FileReader _reader;
        private bool _isPaused;
        private float _volume = 0.8f;

        public event EventHandler PlaybackEnded;
        public event EventHandler StateChanged;

        public bool IsPlaying
        {
            get
            {
                lock (_gate)
                    return _output != null && _output.PlaybackState == PlaybackState.Playing;
            }
        }

        public bool HasTrack
        {
            get { lock (_gate) return _reader != null; }
        }

        public TimeSpan Position
        {
            get
            {
                lock (_gate)
                    return _reader != null ? _reader.CurrentTime : TimeSpan.Zero;
            }
        }

        public TimeSpan Duration
        {
            get
            {
                lock (_gate)
                    return _reader != null ? _reader.TotalTime : TimeSpan.Zero;
            }
        }

        public float Volume
        {
            get
            {
                lock (_gate)
                    return _volume;
            }
            set
            {
                lock (_gate)
                {
                    _volume = ClampVolume(value);
                    if (_output != null)
                        _output.Volume = _volume;
                }
                RaiseStateChanged();
            }
        }

        public async Task PlayUrlAsync(string url, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(url))
                throw new ArgumentException("播放 URL 为空。", nameof(url));

            var bytes = await _http.GetByteArrayAsync(url).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            lock (_gate)
            {
                StopLocked();
                _reader = new Mp3FileReader(new System.IO.MemoryStream(bytes));
                _output = new WaveOutEvent { Volume = _volume };
                _output.PlaybackStopped += OnPlaybackStopped;
                _output.Init(_reader);
                _output.Play();
                _isPaused = false;
            }

            RaiseStateChanged();
        }

        public void TogglePause()
        {
            lock (_gate)
            {
                if (_output == null)
                    return;

                if (_output.PlaybackState == PlaybackState.Playing)
                {
                    _output.Pause();
                    _isPaused = true;
                }
                else if (_isPaused || _output.PlaybackState == PlaybackState.Paused)
                {
                    _output.Play();
                    _isPaused = false;
                }
            }

            RaiseStateChanged();
        }

        public void Stop()
        {
            lock (_gate)
                StopLocked();
            RaiseStateChanged();
        }

        public void Seek(TimeSpan position)
        {
            lock (_gate)
            {
                if (_reader == null)
                    return;
                if (position < TimeSpan.Zero)
                    position = TimeSpan.Zero;
                if (position > _reader.TotalTime)
                    position = _reader.TotalTime;
                _reader.CurrentTime = position;
            }

            RaiseStateChanged();
        }

        public void Dispose()
        {
            lock (_gate)
                StopLocked();
            _http.Dispose();
        }

        private void StopLocked()
        {
            if (_output != null)
            {
                _output.PlaybackStopped -= OnPlaybackStopped;
                _output.Stop();
                _output.Dispose();
                _output = null;
            }

            if (_reader != null)
            {
                _reader.Dispose();
                _reader = null;
            }

            _isPaused = false;
        }

        private void OnPlaybackStopped(object sender, StoppedEventArgs e)
        {
            PlaybackEnded?.Invoke(this, EventArgs.Empty);
            RaiseStateChanged();
        }

        private void RaiseStateChanged()
        {
            StateChanged?.Invoke(this, EventArgs.Empty);
        }

        private static float ClampVolume(float value)
        {
            if (value < 0f) return 0f;
            if (value > 1f) return 1f;
            return value;
        }
    }
}
