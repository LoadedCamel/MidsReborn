using System;
using Mids_Reborn.Core.DatabaseSessions;

namespace Mids_Reborn.Core.Compatibility
{
    internal static class LegacyCompatibilityRegistry
    {
        public static bool TryGetCurrent(out LegacyHomecomingMap? map, out string error)
        {
            return TryGetForDatabase(DatabaseAPI.DatabaseName, out map, out error);
        }

        public static bool TryGetForDatabase(string? databaseName, out LegacyHomecomingMap? map, out string error)
        {
            map = null;
            error = string.Empty;

            var session = DatabaseSessionManager.Instance.Current;
            if (!string.Equals(databaseName, session.Provider.ToString(), StringComparison.OrdinalIgnoreCase) ||
                session.RuntimeLegacyCompatibility.Entries.Count == 0)
            {
                return true;
            }

            try
            {
                map = LegacyHomecomingMap.Instance;
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }
    }
}
