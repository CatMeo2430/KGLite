namespace KGLite.ViewModels
{
    internal sealed class SongItemViewModel : ViewModelBase
    {
        private string _title;
        private string _artist;
        private string _hash;
        private string _durationText;

        public string Title
        {
            get { return _title; }
            set { Set(ref _title, value); }
        }

        public string Artist
        {
            get { return _artist; }
            set { Set(ref _artist, value); }
        }

        public string Hash
        {
            get { return _hash; }
            set { Set(ref _hash, value); }
        }

        public string DurationText
        {
            get { return _durationText; }
            set { Set(ref _durationText, value); }
        }

        public string DisplayLine
        {
            get { return Title + " — " + Artist; }
        }
    }
}
