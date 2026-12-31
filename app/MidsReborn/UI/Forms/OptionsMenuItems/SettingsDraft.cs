using System.Text.Json;
using Mids_Reborn.Core;

namespace Mids_Reborn.UI.Forms.OptionsMenuItems;

public sealed class SettingsDraft
{
    public bool LoadLastBuildOnStartup { get; set; }
    public string BuildsPath { get; set; } = string.Empty;
    public BuildStorageSettings BuildStorage { get; set; } = new();
    public bool AutomaticUpdatesEnabled { get; set; }

    public Enums.eEnhGrade RegularEnhancementOrigin { get; set; }
    public Enums.eEnhRelative RegularEnhancementRelativeLevel { get; set; }
    public int DefaultIoLevel { get; set; }
    public bool ShowIoLevels { get; set; }
    public bool ApplyInventionEffects { get; set; }
    public bool ApplySetBonusEffects { get; set; }
    public bool ShowEnhancementRelativeLevels { get; set; }
    public bool ShowRelativeLevelsAsSigns { get; set; }
    public bool ShowSoHoLevels { get; set; }
    public bool HighVisibilityEnhancements { get; set; }
    public Enums.RewardCurrency PreferredCurrency { get; set; }
    public ConfigData.EDamageMath ChanceDamage { get; set; }
    public int DefaultEnemyRelativeLevel { get; set; }
    public bool DefaultInCombat { get; set; }

    public short[] DragDropScenarioActions { get; set; } = new short[15];
    public bool RepeatOnMiddleClick { get; set; }
    public bool TooltipsEnabled { get; set; }
    public bool AlphaPopupEnabled { get; set; }
    public bool UsageTipsEnabled { get; set; }
    public bool ResetUsageTips { get; set; }
    public Enums.WordwrapMode WordwrapMode { get; set; }
    internal Dictionary<Tips.TipType, bool> TipStatusSnapshot { get; set; } = [];

    public static SettingsDraft FromConfig(ConfigData config)
    {
        ArgumentNullException.ThrowIfNull(config);
        return new SettingsDraft
        {
            LoadLastBuildOnStartup = !config.DisableLoadLastFileOnStart,
            BuildsPath = config.BuildsPath,
            BuildStorage = (config.BuildStorage ?? new BuildStorageSettings()).Clone(),
            AutomaticUpdatesEnabled = config.AutomaticUpdates.AutomaticUpdatesEnabled,
            RegularEnhancementOrigin = config.CalcEnhOrigin,
            RegularEnhancementRelativeLevel = config.CalcEnhLevel,
            DefaultIoLevel = config.I9.DefaultIOLevel,
            ShowIoLevels = !config.I9.HideIOLevels,
            ApplyInventionEffects = !config.I9.IgnoreEnhFX,
            ApplySetBonusEffects = !config.I9.IgnoreSetBonusFX,
            ShowEnhancementRelativeLevels = config.ShowEnhRel,
            ShowRelativeLevelsAsSigns = config.ShowRelSymbols,
            ShowSoHoLevels = config.ShowSoLevels,
            HighVisibilityEnhancements = config.EnhanceVisibility,
            PreferredCurrency = config.PreferredCurrency,
            ChanceDamage = config.DamageMath.Calculate,
            DefaultEnemyRelativeLevel = config.DefaultEnemyRelativeLevel,
            DefaultInCombat = config.DefaultInCombat,
            DragDropScenarioActions = config.DragDropScenarioAction.Take(15).ToArray(),
            RepeatOnMiddleClick = !config.DisableRepeatOnMiddleClick,
            TooltipsEnabled = !config.DisableShowPopup,
            AlphaPopupEnabled = !config.DisableAlphaPopup,
            UsageTipsEnabled = !config.DisableTips,
            TipStatusSnapshot = config.Tips.TipShown == null
                ? []
                : new Dictionary<Tips.TipType, bool>(config.Tips.TipShown),
            WordwrapMode = config.PowerListsWordwrapMode
        };
    }

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(BuildsPath)) errors.Add("Choose a Builds folder.");
        else
        {
            try { _ = Path.GetFullPath(BuildsPath); }
            catch (Exception ex) { errors.Add($"The Builds folder is invalid: {ex.Message}"); }
        }

        if (BuildStorage.BackupRetentionCount is < 1 or > 100)
            errors.Add("Backup retention must be between 1 and 100 versions per build.");
        if (DefaultIoLevel is < 0 or > 49)
            errors.Add("The default invention level must be between 1 and 50.");
        var (minimumEnemyLevel, maximumEnemyLevel) = ConfigData.GetEnemyRelativeLevelBounds();
        if (DefaultEnemyRelativeLevel < minimumEnemyLevel || DefaultEnemyRelativeLevel > maximumEnemyLevel)
            errors.Add($"The default enemy relative level must be between {minimumEnemyLevel:+0;-0;0} and {maximumEnemyLevel:+0;-0;0}.");
        if (DragDropScenarioActions.Length != 15)
            errors.Add("All 15 implemented drag/drop scenarios must have an action.");
        return errors;
    }

    public void Commit(ConfigData config)
    {
        ArgumentNullException.ThrowIfNull(config);
        BuildStorage.Normalize();
        config.DisableLoadLastFileOnStart = !LoadLastBuildOnStartup;
        config.BuildsPath = BuildsPath;
        config.BuildStorage = BuildStorage.Clone();
        config.AutomaticUpdates.AutomaticUpdatesEnabled = AutomaticUpdatesEnabled;
        config.CalcEnhOrigin = RegularEnhancementOrigin;
        config.CalcEnhLevel = RegularEnhancementRelativeLevel;
        config.I9.DefaultIOLevel = DefaultIoLevel;
        config.I9.HideIOLevels = !ShowIoLevels;
        config.I9.IgnoreEnhFX = !ApplyInventionEffects;
        config.I9.IgnoreSetBonusFX = !ApplySetBonusEffects;
        config.ShowEnhRel = ShowEnhancementRelativeLevels;
        config.ShowRelSymbols = ShowRelativeLevelsAsSigns;
        config.ShowSoLevels = ShowSoHoLevels;
        config.EnhanceVisibility = HighVisibilityEnhancements;
        config.PreferredCurrency = PreferredCurrency;
        config.DamageMath.Calculate = ChanceDamage;
        config.DefaultEnemyRelativeLevel = ConfigData.ClampEnemyRelativeLevel(DefaultEnemyRelativeLevel);
        config.DefaultInCombat = DefaultInCombat;
        Array.Copy(DragDropScenarioActions, config.DragDropScenarioAction, 15);
        config.DisableRepeatOnMiddleClick = !RepeatOnMiddleClick;
        config.DisableShowPopup = !TooltipsEnabled;
        config.DisableAlphaPopup = !AlphaPopupEnabled;
        config.DisableTips = !UsageTipsEnabled;
        config.Tips.TipShown = new Dictionary<Tips.TipType, bool>(TipStatusSnapshot);
        if (ResetUsageTips)
        {
            config.Tips.Reset();
            ResetUsageTips = false;
        }
        config.PowerListsWordwrapMode = WordwrapMode;
    }

    public string Fingerprint() => JsonSerializer.Serialize(this);
}
