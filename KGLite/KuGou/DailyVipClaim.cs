using System;
using System.Globalization;
using System.Threading.Tasks;

namespace KGLite.KuGou
{
    internal static class DailyVipClaim
    {
        public static string TodayUtcKey()
        {
            return DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        public static async Task<bool> TryClaimAsync(KuGouClient client, AuthSession session, bool force = false)
        {
            if (client == null || session == null || !session.IsAuthenticated)
                return false;

            var today = TodayUtcKey();
            if (!force && string.Equals(session.LastVipClaimDate, today, StringComparison.Ordinal))
                return true;

            try
            {
                await client.ClaimYouthDayVipAsync(today).ConfigureAwait(false);
                await Task.Delay(500).ConfigureAwait(false);
                await client.UpgradeYouthDayVipAsync().ConfigureAwait(false);
            }
            catch
            {
                /* VIP claim is best-effort for playback */
            }

            session.LastVipClaimDate = today;
            session.Save();
            return true;
        }
    }
}
