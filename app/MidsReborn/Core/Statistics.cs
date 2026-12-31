using System;
using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.Base.Master_Classes;

namespace Mids_Reborn.Core
{
    internal sealed record ProviderMovementProfile(
        float BaseRunSpeed,
        float BaseJumpSpeed,
        float BaseJumpHeight,
        float BaseFlySpeed,
        float BasePerception,
        float MaxRunSpeed,
        float MaxJumpSpeed,
        float MaxJumpHeight,
        float MaxFlySpeed,
        float MaxMaxRunSpeed,
        float MaxMaxJumpSpeed,
        float MaxMaxFlySpeed);

    public class Statistics
    {
        private const float SpeedScale = 21f;
        private const float JumpHeightScale = 4f;

        // Movement and perception are class/level data in the client export.  Resolve them
        // dynamically so switching provider, archetype, or exemplar level cannot retain the
        // values first observed when this type was initialized.
        public static float MaxRunSpeed => ResolveMovementProfile().MaxRunSpeed;
        public static float MaxJumpSpeed => ResolveMovementProfile().MaxJumpSpeed;
        public static float MaxFlySpeed => ResolveMovementProfile().MaxFlySpeed;
        public static float MaxMaxRunSpeed => ResolveMovementProfile().MaxMaxRunSpeed;
        public static float MaxMaxJumpSpeed => ResolveMovementProfile().MaxMaxJumpSpeed;
        public static float MaxMaxFlySpeed => ResolveMovementProfile().MaxMaxFlySpeed;
        public const float CapRunSpeed = 135.67f;
        public const float CapJumpSpeed = 114.4f;
        public const float CapFlySpeed = 128.99f;
        public static float BaseRunSpeed => ResolveMovementProfile().BaseRunSpeed;
        public static float BaseJumpSpeed => ResolveMovementProfile().BaseJumpSpeed;
        public static float BaseJumpHeight => ResolveMovementProfile().BaseJumpHeight;
        public static float BaseFlySpeed => ResolveMovementProfile().BaseFlySpeed;
        internal const float BaseMagic = 1.666667f;
        public static float BasePerception => ResolveMovementProfile().BasePerception;
        public const float MaxDefenseDebuffRes = 95f;
        public const float MaxGenericDebuffRes = 100f; // All but defense that has a specific value
        private readonly Character _character;

        internal Statistics(Character character)
        {
            _character = character;
        }

        internal static ProviderMovementProfile ResolveMovementProfile(
            Archetype? archetype = null,
            string? className = null,
            int? zeroBasedLevel = null,
            IDatabase? database = null,
            ServerData? fallbackServerData = null)
        {
            var resolvedClass = !string.IsNullOrWhiteSpace(className)
                ? className
                : DatabaseAPI.ResolveClassName(archetype);
            var level = zeroBasedLevel ?? MidsContext.MathLevelBase;
            var sourceDatabase = database ?? DatabaseAPI.Database;
            var classAttributes = DatabaseAPI.TryGetClassAttributeProfile(sourceDatabase, resolvedClass, out var profile)
                ? profile
                : null;
            var fallback = fallbackServerData ?? DatabaseAPI.CalculationServerData;

            return new ProviderMovementProfile(
                Base("speed_running", fallback.BaseRunSpeed, SpeedScale),
                Base("speed_jumping", fallback.BaseJumpSpeed, SpeedScale),
                Base("jump_height", fallback.BaseJumpHeight, JumpHeightScale),
                Base("speed_flying", fallback.BaseFlySpeed, SpeedScale),
                Base("perception_radius", fallback.BasePerception, 1f),
                Max("speed_running", fallback.MaxRunSpeed, SpeedScale),
                Max("speed_jumping", fallback.MaxJumpSpeed, SpeedScale),
                Max("jump_height", fallback.MaxJumpHeight, JumpHeightScale),
                Max("speed_flying", fallback.MaxFlySpeed, SpeedScale),
                MaxMax("speed_running", fallback.MaxMaxRunSpeed, SpeedScale),
                MaxMax("speed_jumping", fallback.MaxMaxJumpSpeed, SpeedScale),
                MaxMax("speed_flying", fallback.MaxMaxFlySpeed, SpeedScale));

            float Base(string attribute, float fallbackValue, float scale) =>
                classAttributes?.Base.TryGetValue(attribute, out var value) == true
                    ? value * scale
                    : fallbackValue;

            float Max(string attribute, float fallbackValue, float scale) =>
                classAttributes?.TryGetMax(attribute, level, out var value) == true
                    ? value * scale
                    : fallbackValue;

            float MaxMax(string attribute, float fallbackValue, float scale) =>
                classAttributes?.TryGetMaxMax(attribute, level, out var value) == true
                    ? value * scale
                    : fallbackValue;
        }


        public float EnduranceMaxEnd => _character.Totals.EndMax + 100f;

        private float BaseRecovery => DatabaseAPI.GetClassBaseRecovery(_character.Archetype);

        private float BaseRegen => DatabaseAPI.GetClassBaseRegen(_character.Archetype);

        private float BaseThreat => DatabaseAPI.GetClassBaseThreat(_character.Archetype);

        private int BaseHitPoints => DatabaseAPI.GetClassHitPoints(_character.Archetype);

        public float EnduranceRecoveryNumeric => EnduranceRecovery(false) * (BaseRecovery * BaseMagic) * (_character.TotalsCapped.EndMax / 100 + 1);

        public float EnduranceRecoveryNumericUncapped => EnduranceRecovery(true) * (BaseRecovery * BaseMagic) * (_character.Totals.EndMax / 100 + 1);

        public float EnduranceTimeToFull => EnduranceMaxEnd / EnduranceRecoveryNumeric;

        public float EnduranceRecoveryNet => EnduranceRecoveryNumeric - EnduranceUsage;

        public float EnduranceRecoveryLossNet => (float) -(EnduranceRecoveryNumeric - (double) EnduranceUsage);

        public float EnduranceTimeToZero => EnduranceMaxEnd / (float) -(EnduranceRecoveryNumeric - (double) EnduranceUsage);

        public float EnduranceTimeToFullNet => EnduranceMaxEnd / (EnduranceRecoveryNumeric - EnduranceUsage);

        public float EnduranceUsage => _character.Totals.EndUse;

        public float HealthRegenHealthPerSec => (float) (HealthRegen(false) * (double) BaseRegen * 1.66666662693024);

        public float HealthRegenHPPerSec => (float) (HealthRegen(false) * (double) BaseRegen * 1.66666662693024 * HealthHitpointsNumeric(false) / 100.0);

        public float HealthRegenTimeToFull => HealthHitpointsNumeric(false) / HealthRegenHPPerSec;

        public float HealthHitpointsPercentage => (float) (_character.TotalsCapped.HPMax / (double) BaseHitPoints * 100.0);

        public float BuffToHit => _character.Totals.BuffToHit * 100f;

        public float BuffAccuracy => _character.Totals.BuffAcc * 100f;

        public float BuffEndRdx => _character.Totals.BuffEndRdx * 100f;

        public float ThreatLevel => (float) ((_character.Totals.ThreatLevel + (double) BaseThreat) * 100.0);

        private float EnduranceRecovery(bool uncapped)
        {
            return uncapped ? _character.Totals.EndRec + 1f : _character.TotalsCapped.EndRec + 1f;
        }

        public float EnduranceRecoveryPercentage(bool uncapped)
        {
            return EnduranceRecovery(uncapped) * 100f;
        }

        private float HealthRegen(bool uncapped)
        {
            return uncapped ? _character.Totals.HPRegen + 1f : _character.TotalsCapped.HPRegen + 1f;
        }

        public float HealthRegenPercent(bool uncapped)
        {
            return HealthRegen(uncapped) * 100f;
        }

        public float HealthHitpointsNumeric(bool uncapped)
        {
            return uncapped ? _character.Totals.HPMax : _character.TotalsCapped.HPMax;
        }

        // Zed: No need for this anymore, absorb is always a flat value.
        // Ref: MidsReborn\clsToonX.cs, GBD_Stage method.
        //public float Absorb => (_character.Totals.Absorb < 1 ? _character.Totals.Absorb * _character.Archetype.Hitpoints : _character.Totals.Absorb);
        public float Absorb => _character.Totals.Absorb;

        public float Range => _character.Totals.BuffRange;

        public float RangePercent => _character.Totals.BuffRange * 100;

        public float DamageResistance(int dType, bool uncapped)
        {
            return uncapped ? _character.Totals.Res[dType] * 100f : _character.TotalsCapped.Res[dType] * 100f;
        }

        public float Perception(bool uncapped)
        {
            return uncapped ? _character.Totals.Perception : _character.TotalsCapped.Perception;
        }

        public float Defense(int dType)
        {
            return _character.Totals.Def[dType] * 100f;
        }

        public float Speed(float iSpeed, Enums.eSpeedMeasure unit)
        {
            return unit switch
            {
                Enums.eSpeedMeasure.FeetPerSecond => iSpeed,
                Enums.eSpeedMeasure.MetersPerSecond => iSpeed * 0.3048f,
                Enums.eSpeedMeasure.MilesPerHour => iSpeed * 0.6818182f,
                Enums.eSpeedMeasure.KilometersPerHour => iSpeed * 1.09728f,
                _ => iSpeed
            };
        }

        public float Speed(float iSpeed, Enums.eSpeedMeasure unit, Enums.eSpeedMeasure baseUnit)
        {
            return baseUnit switch
            {
                Enums.eSpeedMeasure.FeetPerSecond => unit switch
                {
                    Enums.eSpeedMeasure.FeetPerSecond => iSpeed,
                    Enums.eSpeedMeasure.MetersPerSecond => iSpeed * 0.3048f,
                    Enums.eSpeedMeasure.MilesPerHour => iSpeed * 0.6818182f,
                    Enums.eSpeedMeasure.KilometersPerHour => iSpeed * 1.09728f,
                    _ => iSpeed
                },

                Enums.eSpeedMeasure.MetersPerSecond => unit switch
                {
                    Enums.eSpeedMeasure.FeetPerSecond => iSpeed * 3.2808399f,
                    Enums.eSpeedMeasure.MetersPerSecond => iSpeed,
                    Enums.eSpeedMeasure.MilesPerHour => iSpeed * 2.23693629f,
                    Enums.eSpeedMeasure.KilometersPerHour => iSpeed * 3.6f,
                    _ => iSpeed
                },

                Enums.eSpeedMeasure.MilesPerHour => unit switch
                {
                    Enums.eSpeedMeasure.FeetPerSecond => iSpeed * 1.46666667f,
                    Enums.eSpeedMeasure.MetersPerSecond => iSpeed * 0.44704f,
                    Enums.eSpeedMeasure.MilesPerHour => iSpeed,
                    Enums.eSpeedMeasure.KilometersPerHour => iSpeed * 1.60934387f,
                    _ => iSpeed
                },

                Enums.eSpeedMeasure.KilometersPerHour => unit switch
                {
                    Enums.eSpeedMeasure.FeetPerSecond => iSpeed * 0.911344488f,
                    Enums.eSpeedMeasure.MetersPerSecond => iSpeed * 0.2777778f,
                    Enums.eSpeedMeasure.MilesPerHour => iSpeed * 0.621371242f,
                    Enums.eSpeedMeasure.KilometersPerHour => iSpeed,
                    _ => iSpeed
                },
                _ => iSpeed
            };
        }

        public float Distance(float iDist, Enums.eSpeedMeasure unit)
        {
            return unit switch
            {
                Enums.eSpeedMeasure.FeetPerSecond => iDist,
                Enums.eSpeedMeasure.MetersPerSecond => iDist * 0.3048f,
                Enums.eSpeedMeasure.MilesPerHour => iDist,
                Enums.eSpeedMeasure.KilometersPerHour => iDist * 0.3048f,
                _ => iDist
            };
        }

        public float MovementRunSpeed(Enums.eSpeedMeasure sType, bool uncapped)
        {
            var iSpeed = uncapped
                ? _character.Totals.RunSpd
                : _character.TotalsCapped.RunSpd;

            return Speed(iSpeed, sType);
        }

        public float MovementRunSpeed(Enums.eSpeedMeasure sType, Enums.eSpeedMeasure baseUnit, bool uncapped)
        {
            var iSpeed = uncapped
                ? _character.Totals.RunSpd
                : _character.TotalsCapped.RunSpd;

            return Speed(iSpeed, sType, baseUnit);
        }

        public float MovementFlySpeed(Enums.eSpeedMeasure sType, bool uncapped)
        {
            var iSpeed = _character.Totals.FlySpd;
            if (!uncapped && _character.Totals.FlySpd > _character.Totals.MaxFlySpd)
            {
                iSpeed = _character.Totals.MaxFlySpd;
            }

            return Speed(iSpeed, sType);
        }

        public float MovementJumpSpeed(Enums.eSpeedMeasure sType, bool uncapped)
        {
            var iSpeed = _character.Totals.JumpSpd;
            if (!uncapped && _character.Totals.JumpSpd > _character.Totals.MaxJumpSpd)
            {
                iSpeed = _character.Totals.MaxJumpSpd;
            }

            return Speed(iSpeed, sType);
        }

        public float MovementJumpHeight(Enums.eSpeedMeasure sType)
        {
            return sType is Enums.eSpeedMeasure.KilometersPerHour or Enums.eSpeedMeasure.MetersPerSecond
                ? _character.TotalsCapped.JumpHeight * 0.3048f
                : _character.TotalsCapped.JumpHeight;
        }

        public float BuffHaste(bool uncapped)
        {
            return DatabaseAPI.GetPlannerRuleset()
                .GetDisplayedBuffHastePercent(_character.Archetype, _character.Totals, _character.TotalsCapped, uncapped);
        }

        public float BuffDamage(bool uncapped)
        {
            return DatabaseAPI.GetPlannerRuleset()
                .GetDisplayedBuffDamagePercent(_character.Archetype, _character.Totals, _character.TotalsCapped, uncapped);
        }
    }
}
