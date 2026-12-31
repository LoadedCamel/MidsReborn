namespace MidsReborn.Data;

/// <summary>
/// Generates the database CalVer used by Mids: year.month.(day * 100 + daily sequence).
/// The caller persists the resulting version and date; ordinary database builds never call this.
/// </summary>
public static class ProviderDatabaseVersioner
{
    private const int DailySequenceMultiplier = 100;
    private const int MaxDailySequence = 99;

    public static Version GetNextVersion(Version? currentVersion, DateOnly date)
    {
        var dayBuildBase = date.Day * DailySequenceMultiplier;
        var firstVersionForDate = new Version(date.Year, date.Month, dayBuildBase + 1);

        if (currentVersion is null || currentVersion < firstVersionForDate)
            return firstVersionForDate;

        if (currentVersion.Major == date.Year &&
            currentVersion.Minor == date.Month &&
            currentVersion.Build >= dayBuildBase &&
            currentVersion.Build < dayBuildBase + MaxDailySequence)
        {
            return new Version(date.Year, date.Month, currentVersion.Build + 1);
        }

        throw new InvalidOperationException(
            $"Database version {currentVersion} cannot be advanced using preparation date {date:yyyy-MM-dd}. " +
            "The preparation date cannot precede the current database version date and each day supports sequences 01 through 99.");
    }
}
