namespace KGLite.ViewModels
{
    internal sealed class AccountItemViewModel : ViewModelBase
    {
        public int Index { get; set; }
        public string UserId { get; set; }
        public string Nickname { get; set; }
        public string Grade { get; set; }

        public string Display
        {
            get { return string.Format("{0}  (UID {1})", Nickname, UserId); }
        }
    }
}
