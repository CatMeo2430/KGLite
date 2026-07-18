namespace KGLite.KuGou
{
    /// <summary>
    /// Mirrors KuGouMusicApi util/config.json in lite mode (MoeKoeMusic uses --platform=lite).
    /// </summary>
    internal static class KuGouConfig
    {
        public const int AppId = 3116;
        public const int ClientVer = 11440;
        public const int SrcAppId = 2919;
        public const int ApiVer = 20;

        public const string AndroidSalt = "LnT6xpN3khm36zse0QzvmgTZ3waWdRSA";
        public const string WebSalt = "NVPh5oo715z5DIWAeQlhMDsWXXQV4hwt";
        /// <summary>Lite signKey salt (helper.js signKey when platform=lite).</summary>
        public const string SignKeySalt = "185672dd44712f60bb1736df5a377e82";

        // Lite song_url.js constants
        public const int SongUrlPageId = 967177915;
        public const int SongUrlPid = 411;
        public const string SongUrlPpageIdDefault = "356753938,823673182,967485191";
        public const string SongUrlPpageIdPlay = "356753938";

        // Lite RSA public key (SPKI). Modulus includes leading 0x00 for sign.
        public static readonly byte[] LiteRsaModulus = System.Convert.FromBase64String(
            "AMQKLQ2nZRHzuxzCu9OvvYvqg7TWsFtsE+uJIMU/GvdnmzK6DQ7bhDJA7xuDbv7T7iQHNMFME5n9ZZTRavIvUlJdFNcuAVXG3MhjjU97uU86Cx9MKfmRly8qFgol6wqeckM2vn9pu9MZ/6scbdhHCwIdxDTz+rqJ9KKgGzO9vdCL");
        public static readonly byte[] LiteRsaExponent = { 0x01, 0x00, 0x01 };

        public const string LiteT1Key = "5e4ef500e9597fe004bd09a46d8add98";
        public const string LiteT1Iv = "04bd09a46d8add98";
        public const string LiteT2Key = "fd14b35e3f81af3817a20ae7adae7020";
        public const string LiteT2Iv = "17a20ae7adae7020";
        // login_token.js fixed AES for p3 payload
        public const string LiteTokenRefreshKey = "c24f74ca2820225badc01946dba4fdf7";
        public const string LiteTokenRefreshIv = "adc01946dba4fdf7";

        public const string DefaultUserAgent = "Android15-1070-11083-46-0-DiscoveryDRADProtocol-wifi";
        public const string LoginUserAgent = "Android16-1070-11440-130-0-LOGIN-wifi";
    }
}
