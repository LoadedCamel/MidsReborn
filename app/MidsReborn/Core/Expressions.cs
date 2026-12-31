using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Jace;
using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.Core.DatabaseSessions;
using Mids_Reborn.Core.Omni;
using Mids_Reborn.Core.PlannerRulesets;
using static Mids_Reborn.Core.Base.Data_Classes.Character;

namespace Mids_Reborn.Core
{
    public class Expressions
    {
        private static Build? EvaluationBuild =>
            BuildEvaluationScope.Current?.Build ?? MidsContext.Character?.CurrentBuild;

        private static Character? EvaluationCharacter =>
            BuildEvaluationScope.Current is { } scope ? scope.Character : MidsContext.Character;

        private static Archetype? EvaluationArchetype =>
            BuildEvaluationScope.Current is { } scope
                ? scope.Archetype
                : EvaluationCharacter?.Archetype ?? MidsContext.Archetype;

        private static ConfigData.CombatContext EvaluationCombatContext =>
            BuildEvaluationScope.Current?.CombatContext ??
            MidsContext.Config?.CombatContextSettings ?? new ConfigData.CombatContext();

        private static bool EvaluationIsPvp =>
            BuildEvaluationScope.Current?.IsPvp ?? MidsContext.Config?.Inc.DisablePvE == true;

        private static int EvaluationMathLevel =>
            BuildEvaluationScope.Current?.MathLevel ?? MidsContext.MathLevelBase;

        private static bool IsEvaluationPlannerModeActive(PlannerMode mode) =>
            BuildEvaluationScope.Current?.Conditions.IsPlannerModeActive(mode) ??
            MidsContext.Character?.ActivePlannerModes.Contains(mode) == true;

        [ThreadStatic]
        private static int? _targetHitPointsPercentOverride;
        private static readonly AsyncLocal<float?> SourceMaxHitPointsOverrideStorage = new();
        private static readonly Regex PlannerNumericTokenRegex = new(
            @"(?<![A-Za-z0-9_])(?:\d+(?:\.\d*)?|\.\d+)(?:[eE][+-]?\d+)?",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex PlannerFunctionTokenRegex = new(
            @"\b(?:eq|ne|gt|gte|lt|lte|pow|minmax|and|or)\b",
            RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        public string Duration { get; set; } = "";
        public string Magnitude { get; set; } = "";
        public string Probability { get; set; } = "";

        internal static float? SourceMaxHitPointsOverride
        {
            get => SourceMaxHitPointsOverrideStorage.Value;
            set => SourceMaxHitPointsOverrideStorage.Value = value;
        }

        public struct ErrorData
        {
            public ExpressionType Type { get; set; }
            public bool Found { get; set; }
            public string Message { get; set; }
        }

        public struct ExprCommand
        {
            public string Keyword { get; set; }
            public ExprKeywordType KeywordType { get; set; }
            public ExprKeywordInfix InfixMode { get; set; }
            public ExprCommandToken CommandTokenType { get; set; }
            public bool SingleToken { get; set; }
        }

        public enum ExprKeywordType
        {
            Keyword,
            Function
        }

        public enum ExprCommandToken
        {
            None,
            Numeric,
            ExpressionNumeric,
            Modifier,
            AttackVector,
            PowerName,
            PowerGroup, // Groups
            PowerGroupPrefix, // Groups + Powersets
            ArchetypeName
        }

        public enum ExprKeywordInfix
        {
            Atomic,
            Prefix,
            Suffix
        }

        public enum ExpressionType
        {
            Duration,
            Magnitude,
            Probability
        }

        public static readonly List<ExprCommand> CommandsList = new()
        {
            new ExprCommand
            {
                Keyword = "power.base>activateperiod",
                KeywordType = ExprKeywordType.Keyword,
                InfixMode = ExprKeywordInfix.Atomic,
                CommandTokenType = ExprCommandToken.None,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "power.base>activatetime",
                KeywordType = ExprKeywordType.Keyword,
                InfixMode = ExprKeywordInfix.Atomic,
                CommandTokenType = ExprCommandToken.None,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "power.base>areafactor",
                KeywordType = ExprKeywordType.Keyword,
                InfixMode = ExprKeywordInfix.Atomic,
                CommandTokenType = ExprCommandToken.None,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "power.base>rechargetime",
                KeywordType = ExprKeywordType.Keyword,
                InfixMode = ExprKeywordInfix.Atomic,
                CommandTokenType = ExprCommandToken.None,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "power.base>endcost",
                KeywordType = ExprKeywordType.Keyword,
                InfixMode = ExprKeywordInfix.Atomic,
                CommandTokenType = ExprCommandToken.None,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "power.base>range",
                KeywordType = ExprKeywordType.Keyword,
                InfixMode = ExprKeywordInfix.Atomic,
                CommandTokenType = ExprCommandToken.None,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "effect>scale",
                KeywordType = ExprKeywordType.Keyword,
                InfixMode = ExprKeywordInfix.Atomic,
                CommandTokenType = ExprCommandToken.None,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "@StdResult",
                KeywordType = ExprKeywordType.Keyword,
                InfixMode = ExprKeywordInfix.Atomic,
                CommandTokenType = ExprCommandToken.None,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "@Scale",
                KeywordType = ExprKeywordType.Keyword,
                InfixMode = ExprKeywordInfix.Atomic,
                CommandTokenType = ExprCommandToken.None,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "@Value",
                KeywordType = ExprKeywordType.Keyword,
                InfixMode = ExprKeywordInfix.Atomic,
                CommandTokenType = ExprCommandToken.None,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "@Effectiveness",
                KeywordType = ExprKeywordType.Keyword,
                InfixMode = ExprKeywordInfix.Atomic,
                CommandTokenType = ExprCommandToken.None,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "@Strength",
                KeywordType = ExprKeywordType.Function,
                InfixMode = ExprKeywordInfix.Atomic,
                CommandTokenType = ExprCommandToken.None,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "ifPvE",
                KeywordType = ExprKeywordType.Keyword,
                InfixMode = ExprKeywordInfix.Atomic,
                CommandTokenType = ExprCommandToken.None,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "ifPvP",
                KeywordType = ExprKeywordType.Keyword,
                InfixMode = ExprKeywordInfix.Atomic,
                CommandTokenType = ExprCommandToken.None,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "modifier>current",
                KeywordType = ExprKeywordType.Keyword,
                InfixMode = ExprKeywordInfix.Atomic,
                CommandTokenType = ExprCommandToken.None,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "caster>modifier(",
                KeywordType = ExprKeywordType.Function,
                InfixMode = ExprKeywordInfix.Atomic,
                CommandTokenType = ExprCommandToken.Modifier,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "caster>modifier>current",
                KeywordType = ExprKeywordType.Keyword,
                InfixMode = ExprKeywordInfix.Atomic,
                CommandTokenType = ExprCommandToken.None,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "maxEndurance",
                KeywordType = ExprKeywordType.Keyword,
                InfixMode = ExprKeywordInfix.Atomic,
                CommandTokenType = ExprCommandToken.None,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "rand()",
                KeywordType = ExprKeywordType.Function,
                InfixMode = ExprKeywordInfix.Atomic,
                CommandTokenType = ExprCommandToken.None,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "source.ownPower?(",
                KeywordType = ExprKeywordType.Function,
                InfixMode = ExprKeywordInfix.Prefix,
                CommandTokenType = ExprCommandToken.PowerName,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "source.ownPowerNum?(",
                KeywordType = ExprKeywordType.Function,
                InfixMode = ExprKeywordInfix.Prefix,
                CommandTokenType = ExprCommandToken.ExpressionNumeric,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "source>Base.kHitPoints",
                KeywordType = ExprKeywordType.Keyword,
                InfixMode = ExprKeywordInfix.Atomic,
                CommandTokenType = ExprCommandToken.None,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "source>Max.kHitPoints",
                KeywordType = ExprKeywordType.Keyword,
                InfixMode = ExprKeywordInfix.Atomic,
                CommandTokenType = ExprCommandToken.None,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "source>kHitPoints%",
                KeywordType = ExprKeywordType.Keyword,
                InfixMode = ExprKeywordInfix.Atomic,
                CommandTokenType = ExprCommandToken.None,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "target>kHitPoints%",
                KeywordType = ExprKeywordType.Keyword,
                InfixMode = ExprKeywordInfix.Atomic,
                CommandTokenType = ExprCommandToken.None,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "source>kEndurance%",
                KeywordType = ExprKeywordType.Keyword,
                InfixMode = ExprKeywordInfix.Atomic,
                CommandTokenType = ExprCommandToken.None,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "target>kEndurance%",
                KeywordType = ExprKeywordType.Keyword,
                InfixMode = ExprKeywordInfix.Atomic,
                CommandTokenType = ExprCommandToken.None,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = ">variableVal",
                KeywordType = ExprKeywordType.Keyword,
                InfixMode = ExprKeywordInfix.Suffix,
                CommandTokenType = ExprCommandToken.PowerName,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = ">mag(",
                KeywordType = ExprKeywordType.Function,
                InfixMode = ExprKeywordInfix.Suffix,
                CommandTokenType = ExprCommandToken.PowerName,
                SingleToken = false
            },
            new ExprCommand
            {
                Keyword = "modifier>",
                KeywordType = ExprKeywordType.Keyword,
                InfixMode = ExprKeywordInfix.Prefix,
                CommandTokenType = ExprCommandToken.Modifier,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "powerGroupIn(",
                KeywordType = ExprKeywordType.Function,
                InfixMode = ExprKeywordInfix.Prefix,
                CommandTokenType = ExprCommandToken.PowerGroupPrefix,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "powerGroupNotIn(",
                KeywordType = ExprKeywordType.Function,
                InfixMode = ExprKeywordInfix.Prefix,
                CommandTokenType = ExprCommandToken.PowerGroupPrefix,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "powerIs(",
                KeywordType = ExprKeywordType.Function,
                InfixMode = ExprKeywordInfix.Prefix,
                CommandTokenType = ExprCommandToken.PowerName,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "powerIsNot(",
                KeywordType = ExprKeywordType.Function,
                InfixMode = ExprKeywordInfix.Prefix,
                CommandTokenType = ExprCommandToken.PowerName,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "powerVectorsContains(",
                KeywordType = ExprKeywordType.Function,
                InfixMode = ExprKeywordInfix.Prefix,
                CommandTokenType = ExprCommandToken.AttackVector,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "source.owner>arch(",
                KeywordType = ExprKeywordType.Function,
                InfixMode = ExprKeywordInfix.Prefix,
                CommandTokenType = ExprCommandToken.ArchetypeName,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "source.owner>archIn(",
                KeywordType = ExprKeywordType.Function,
                InfixMode = ExprKeywordInfix.Prefix,
                CommandTokenType = ExprCommandToken.ArchetypeName,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "eq(",
                KeywordType = ExprKeywordType.Function,
                InfixMode = ExprKeywordInfix.Prefix,
                CommandTokenType = ExprCommandToken.ExpressionNumeric,
                SingleToken = false
            },
            new ExprCommand
            {
                Keyword = "ne(",
                KeywordType = ExprKeywordType.Function,
                InfixMode = ExprKeywordInfix.Prefix,
                CommandTokenType = ExprCommandToken.ExpressionNumeric,
                SingleToken = false
            },
            new ExprCommand
            {
                Keyword = "gt(",
                KeywordType = ExprKeywordType.Function,
                InfixMode = ExprKeywordInfix.Prefix,
                CommandTokenType = ExprCommandToken.ExpressionNumeric,
                SingleToken = false
            },
            new ExprCommand
            {
                Keyword = "gte(",
                KeywordType = ExprKeywordType.Function,
                InfixMode = ExprKeywordInfix.Prefix,
                CommandTokenType = ExprCommandToken.ExpressionNumeric,
                SingleToken = false
            },
            new ExprCommand
            {
                Keyword = "lt(",
                KeywordType = ExprKeywordType.Function,
                InfixMode = ExprKeywordInfix.Atomic,
                CommandTokenType = ExprCommandToken.None,
                SingleToken = false
            },
            new ExprCommand
            {
                Keyword = "lte(",
                KeywordType = ExprKeywordType.Function,
                InfixMode = ExprKeywordInfix.Atomic,
                CommandTokenType = ExprCommandToken.None,
                SingleToken = false
            },
            new ExprCommand
            {
                Keyword = "minmax(",
                KeywordType = ExprKeywordType.Function,
                InfixMode = ExprKeywordInfix.Atomic,
                CommandTokenType = ExprCommandToken.ExpressionNumeric,
                SingleToken = false
            },
            new ExprCommand
            {
                Keyword = "and(",
                KeywordType = ExprKeywordType.Function,
                InfixMode = ExprKeywordInfix.Atomic,
                CommandTokenType = ExprCommandToken.None,
                SingleToken = false
            },
            new ExprCommand
            {
                Keyword = "or(",
                KeywordType = ExprKeywordType.Function,
                InfixMode = ExprKeywordInfix.Atomic,
                CommandTokenType = ExprCommandToken.None,
                SingleToken = false
            },
            new ExprCommand
            {
                Keyword = "GCMActive(",
                KeywordType = ExprKeywordType.Function,
                InfixMode = ExprKeywordInfix.Atomic,
                CommandTokenType = ExprCommandToken.None,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "GCMScale(",
                KeywordType = ExprKeywordType.Function,
                InfixMode = ExprKeywordInfix.Atomic,
                CommandTokenType = ExprCommandToken.None,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "source>kMeter",
                KeywordType = ExprKeywordType.Keyword,
                InfixMode = ExprKeywordInfix.Atomic,
                CommandTokenType = ExprCommandToken.None,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "source>kMeterAbs",
                KeywordType = ExprKeywordType.Keyword,
                InfixMode = ExprKeywordInfix.Atomic,
                CommandTokenType = ExprCommandToken.None,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "source>cur.kMeter",
                KeywordType = ExprKeywordType.Keyword,
                InfixMode = ExprKeywordInfix.Atomic,
                CommandTokenType = ExprCommandToken.None,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "source>cur.kMeterAbs",
                KeywordType = ExprKeywordType.Keyword,
                InfixMode = ExprKeywordInfix.Atomic,
                CommandTokenType = ExprCommandToken.None,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "source>cur.kToHit",
                KeywordType = ExprKeywordType.Keyword,
                InfixMode = ExprKeywordInfix.Atomic,
                CommandTokenType = ExprCommandToken.None,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "source>base.kToHit",
                KeywordType = ExprKeywordType.Keyword,
                InfixMode = ExprKeywordInfix.Atomic,
                CommandTokenType = ExprCommandToken.None,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "powerActive(",
                KeywordType = ExprKeywordType.Function,
                InfixMode = ExprKeywordInfix.Prefix,
                CommandTokenType = ExprCommandToken.PowerName,
                SingleToken = false
            },
            new ExprCommand
            {
                Keyword = "cfg>player>hp",
                KeywordType = ExprKeywordType.Keyword,
                InfixMode = ExprKeywordInfix.Atomic,
                CommandTokenType = ExprCommandToken.None,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "cfg>player>end",
                KeywordType = ExprKeywordType.Keyword,
                InfixMode = ExprKeywordInfix.Atomic,
                CommandTokenType = ExprCommandToken.None,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "cfg>player>isAlive",
                KeywordType = ExprKeywordType.Keyword,
                InfixMode = ExprKeywordInfix.Atomic,
                CommandTokenType = ExprCommandToken.None,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "cfg>target>hp",
                KeywordType = ExprKeywordType.Keyword,
                InfixMode = ExprKeywordInfix.Atomic,
                CommandTokenType = ExprCommandToken.None,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "cfg>target>end",
                KeywordType = ExprKeywordType.Keyword,
                InfixMode = ExprKeywordInfix.Atomic,
                CommandTokenType = ExprCommandToken.None,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "cfg>target>profileid",
                KeywordType = ExprKeywordType.Keyword,
                InfixMode = ExprKeywordInfix.Atomic,
                CommandTokenType = ExprCommandToken.None,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "cfg>target>held",
                KeywordType = ExprKeywordType.Keyword,
                InfixMode = ExprKeywordInfix.Atomic,
                CommandTokenType = ExprCommandToken.None,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "cfg>target>immobilized",
                KeywordType = ExprKeywordType.Keyword,
                InfixMode = ExprKeywordInfix.Atomic,
                CommandTokenType = ExprCommandToken.None,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "cfg>target>stunned",
                KeywordType = ExprKeywordType.Keyword,
                InfixMode = ExprKeywordInfix.Atomic,
                CommandTokenType = ExprCommandToken.None,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "cfg>target>terrorized",
                KeywordType = ExprKeywordType.Keyword,
                InfixMode = ExprKeywordInfix.Atomic,
                CommandTokenType = ExprCommandToken.None,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "cfg>target>sleptrecently",
                KeywordType = ExprKeywordType.Keyword,
                InfixMode = ExprKeywordInfix.Atomic,
                CommandTokenType = ExprCommandToken.None,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "cfg>target>vulnerabilityactive",
                KeywordType = ExprKeywordType.Keyword,
                InfixMode = ExprKeywordInfix.Atomic,
                CommandTokenType = ExprCommandToken.None,
                SingleToken = true
            },
            new ExprCommand
            {
                Keyword = "cfg>target>opportunitystate",
                KeywordType = ExprKeywordType.Keyword,
                InfixMode = ExprKeywordInfix.Atomic,
                CommandTokenType = ExprCommandToken.None,
                SingleToken = true
            },
        };

        private static Dictionary<string, string> CommandsDict(IEffect sourceFx)
        {
            var fxPower = sourceFx.GetPower();
            var currentCharacter = EvaluationCharacter;
            var currentArchetype = EvaluationArchetype;
            var currentDisplayStats = currentCharacter?.DisplayStats;
            var currentTotals = currentCharacter?.Totals;
            var baseToHitScale = BuildEvaluationScope.Current?.BaseToHitScale ??
                                 MidsContext.Config?.ScalingToHit ?? DatabaseAPI.GetClassBaseToHit(currentArchetype);
            var currentToHitScale = baseToHitScale + (currentTotals?.BuffToHit ?? 0f);
            var combatContext = EvaluationCombatContext;

            return new Dictionary<string, string>
            {
                { "power.base>activateperiod", FormatNumeric(PlannerProcSupport.ResolvePowerBaseActivatePeriod(sourceFx)) },
                { "power.base>activatetime", FormatNumeric(PlannerProcSupport.ResolvePowerBaseActivationTime(sourceFx)) },
                { "power.base>areafactor", FormatNumeric(PlannerProcSupport.ResolvePowerBaseAreaFactor(sourceFx)) },
                { "power.base>rechargetime", FormatNumeric(PlannerProcSupport.ResolvePowerBaseRechargeTime(sourceFx)) },
                { "power.base>endcost", FormatNumeric(PlannerProcSupport.ResolvePowerBaseEndCost(sourceFx)) },
                { "power.base>range", FormatNumeric(PlannerProcSupport.ResolvePowerBaseRange(sourceFx)) },
                { "effect>scale", $"{sourceFx.Scale}" },
                { "@StdResult", FormatNumeric(GetStandardResult(sourceFx)) },
                { "@Scale", FormatNumeric(GetScale(sourceFx)) },
                { "@Value", FormatNumeric(GetValue(sourceFx)) },
                { "@Effectiveness", FormatNumeric(GetEffectiveness(sourceFx)) },
                { "@Strength", FormatNumeric(GetStrength(sourceFx)) },
                { "ifPvE", sourceFx.PvMode == Enums.ePvX.PvE ? "1" : "0" },
                { "ifPvP", sourceFx.PvMode == Enums.ePvX.PvP ? "1" : "0" },
                { "caster>modifier>current", ModifierCaster(sourceFx) },
                { "modifier>current", $"{DatabaseAPI.GetModifier(sourceFx)}" },
                { "maxEndurance", $"{currentDisplayStats?.EnduranceMaxEnd ?? 0}" },
                { "rand()", $"{sourceFx.Rand}" },
                { "cur.kToHit", FormatNumeric(currentToHitScale) },
                { "base.kToHit", FormatNumeric(baseToHitScale) },
                { "source>cur.kToHit", FormatNumeric(currentToHitScale) },
                { "source>base.kToHit", FormatNumeric(baseToHitScale) },
                {
                    "source>Max.kHitPoints",
                    FormatNumeric(SourceMaxHitPointsOverride ?? currentTotals?.HPMax ?? 0f)
                },
                { "source>Base.kHitPoints", $"{(currentArchetype == null ? 0 : DatabaseAPI.GetClassHitPoints(currentArchetype))}" },
                { "source>kHitPoints%", $"{combatContext.PlayerSettings.HpPercent}" },
                { "target>kHitPoints%", $"{_targetHitPointsPercentOverride ?? combatContext.TargetSettings.HpPercent}" },
                { "source>kEndurance%", $"{combatContext.PlayerSettings.EndPercent}" },
                { "target>kEndurance%", $"{combatContext.TargetSettings.EndPercent}" },
                { "source>kMeter", $"{(fxPower == null ? "0" : GetVariableValue(fxPower.FullName, false))}" },
                { "source>kMeterAbs", $"{(fxPower == null ? "0" : GetVariableValue(fxPower.FullName))}" },
                { "source>cur.kMeter", $"{(fxPower == null ? "0" : GetVariableValue(fxPower.FullName, false))}" },
                { "source>cur.kMeterAbs", $"{(fxPower == null ? "0" : GetVariableValue(fxPower.FullName))}" },
                { "source>kRage", $"{(fxPower == null ? "0" : GetVariableValue(fxPower.FullName, false))}" },
                { "source>kRageAbs", $"{(fxPower == null ? "0" : GetVariableValue(fxPower.FullName))}" },
                { "source>cur.kRage", $"{(fxPower == null ? "0" : GetVariableValue(fxPower.FullName, false))}" },
                { "source>cur.kRageAbs", $"{(fxPower == null ? "0" : GetVariableValue(fxPower.FullName))}" },
                { "cfg>player>hp", $"{combatContext.PlayerSettings.HpPercent}" },
                { "cfg>player>end", $"{combatContext.PlayerSettings.EndPercent}" },
                { "cfg>player>isAlive", $"{(combatContext.PlayerSettings.IsAlive ? "1" : "0")}" },
                { "cfg>target>hp", $"{_targetHitPointsPercentOverride ?? combatContext.TargetSettings.HpPercent}" },
                { "cfg>target>end", $"{combatContext.TargetSettings.EndPercent}" },
                { "cfg>target>profileid", $"{GetTargetProfileId()}" },
                { "cfg>target>held", $"{(combatContext.TargetSettings.Held ? "1" : "0")}" },
                { "cfg>target>immobilized", $"{(combatContext.TargetSettings.Immobilized ? "1" : "0")}" },
                { "cfg>target>stunned", $"{(combatContext.TargetSettings.Stunned ? "1" : "0")}" },
                { "cfg>target>terrorized", $"{(combatContext.TargetSettings.Terrorized ? "1" : "0")}" },
                { "cfg>target>sleptrecently", $"{(combatContext.TargetSettings.SleptRecently ? "1" : "0")}" },
                { "cfg>target>vulnerabilityactive", $"{(combatContext.TargetSettings.VulnerabilityActive ? "1" : "0")}" },
                { "cfg>target>opportunitystate", $"{combatContext.TargetSettings.OpportunityState}" },
            };
        }

        private static Dictionary<Regex, MatchEvaluator> FunctionsDict(IEffect sourceFx, List<string?> pickedPowerNames)
        {
            var fxPower = sourceFx.GetPower();
            var archetype = EvaluationArchetype;

            return new Dictionary<Regex, MatchEvaluator>
            {
                { new Regex(@"source\.ownPower\?\(([a-zA-Z0-9_\-\.]+)\)"), e => OwnPowerCheck(e.Groups[1].Value, pickedPowerNames) },
                { new Regex(@"source\.ownPowerNum\?\(([a-zA-Z0-9_\-\.]+)\)"), e => OwnPowerNumCheck(e.Groups[1].Value) },
                { new Regex(@"([a-zA-Z\-_\.]+)>variableVal"), e => GetVariableValue(e.Groups[1].Value) },
                { new Regex(@"([a-zA-Z\-_\.]+)>mag\(([0-9]+)\)"), e => GetPowerMag(e.Groups[1].Value, e.Groups[2].Value) },
                { new Regex(@"modifier\>([a-zA-Z0-9_\-]+)"), e => GetModifier(e.Groups[1].Value) },
                { new Regex(@"powerGroupIn\(([a-zA-Z0-9_\-\.]+)\)"), e => fxPower == null ? "0" : fxPower.FullName.StartsWith(e.Groups[1].Value) ? "1" : "0" },
                { new Regex(@"powerGroupNotIn\(([a-zA-Z0-9_\-\.]+)\)"), e => fxPower == null ? "0" : fxPower.FullName.StartsWith(e.Groups[1].Value) ? "0" : "1" },
                { new Regex(@"powerIs\(([a-zA-Z0-9_\-\.]+)\)"), e => fxPower == null ? "0" : fxPower.FullName.Equals(e.Groups[1].Value, StringComparison.InvariantCultureIgnoreCase) ? "1" : "0" },
                { new Regex(@"powerIsNot\(([a-zA-Z0-9_\-\.]+)\)"), e => fxPower == null ? "0" : fxPower.FullName.Equals(e.Groups[1].Value, StringComparison.InvariantCultureIgnoreCase) ? "0" : "1" },
                { new Regex(@"powerVectorsContains\(([a-zA-Z0-9_\-\.]+)\)"), e => PowerVectorsContains(sourceFx.GetPower(), e.Groups[1].Value) },
                { new Regex(@"source\.owner\>arch\(([a-zA-Z\s]+)\)"), e => archetype == null ? "0" : archetype.DisplayName.Equals(e.Groups[1].Value, StringComparison.InvariantCultureIgnoreCase) ? "1" : "0" },
                { new Regex(@"source\.owner\>archIn\(([a-zA-Z\s\,]+)\)"), e => archetype == null ? "0" : Regex.Split(e.Groups[1].Value, @"(\s*)\,").Select(f => f.ToLowerInvariant().Trim()).Contains(archetype.DisplayName.ToLowerInvariant()) ? "1" : "0" },
                { new Regex(@"caster\>modifier\(([a-zA-Z0-9_\-]+)\)"), e => ModifierCaster(e.Groups[1].Value) },
                { new Regex(@"GCMActive\(([a-zA-Z0-9_\-]+)\)"), e => CheckGCM(sourceFx, fxPower, e.Groups[1].Value) },
                { new Regex(@"GCMScale\(([a-zA-Z0-9_\-]+)\)"), e => GCMScale(sourceFx, fxPower, e.Groups[1].Value) },
                { new Regex(@"powerActive\(([a-zA-Z0-9_\-\.]+)\)"), e => IsPowerActive(e.Groups[1].Value) ? "1" : "0" },
                { new Regex(@"source\.TeamSize>\s*(-?[0-9]+(?:\.[0-9]+)?)", RegexOptions.IgnoreCase), e => FormatNumeric((float)GetSourceTeamSize(ParseExpressionFloat(e.Groups[1].Value))) },
                { new Regex(@"target\.TeamSize>\s*(-?[0-9]+(?:\.[0-9]+)?)", RegexOptions.IgnoreCase), e => FormatNumeric((float)GetTargetTeamSize(ParseExpressionFloat(e.Groups[1].Value))) },
                { new Regex(@"target\.HasTag\?\(([A-Za-z0-9_\-]+)\)", RegexOptions.IgnoreCase), e => TargetHasTag(e.Groups[1].Value) },
                { new Regex(@"target\.isFriend\?", RegexOptions.IgnoreCase), _ => "0" },
                { new Regex(@"target\>enttype\s*(?:eq|==)\s*['""]?([A-Za-z0-9_]+)['""]?", RegexOptions.IgnoreCase), e => TargetEntityTypeEquals(e.Groups[1].Value) },
                { new Regex(@"target\>enttype\s*(?:ne|!=)\s*['""]?([A-Za-z0-9_]+)['""]?", RegexOptions.IgnoreCase), e => Negate(TargetEntityTypeEquals(e.Groups[1].Value)) },
                { new Regex(@"enttype\s+target\>\s+([A-Za-z0-9_]+)\s+eq", RegexOptions.IgnoreCase), e => TargetEntityTypeEquals(e.Groups[1].Value) },
                { new Regex(@"target\>arch\s*(?:eq|==)\s*['""]?([A-Za-z0-9_]+)['""]?", RegexOptions.IgnoreCase), e => TargetArchEquals(e.Groups[1].Value) },
                { new Regex(@"target\>arch\s*(?:ne|!=)\s*['""]?([A-Za-z0-9_]+)['""]?", RegexOptions.IgnoreCase), e => Negate(TargetArchEquals(e.Groups[1].Value)) },
                { new Regex(@"target\>(Base|Cur|Max|Str|Res)\.(k[A-Za-z0-9_]+)", RegexOptions.IgnoreCase), TargetAttributeEvaluator }
            };
        }

        private static Dictionary<string, string> ValidationCommandsDict()
        {
            return new Dictionary<string, string>
            {
                { "power.base>activateperiod", "5" },
                { "power.base>activatetime", "2" },
                { "power.base>areafactor", "1.5" },
                { "power.base>rechargetime", "10" },
                { "power.base>endcost", "10" },
                { "power.base>range", "60" },
                { "effect>scale", "1.25" },
                { "@StdResult", "1.25" },
                { "@Scale", "1.25" },
                { "@Value", "1" },
                { "@Effectiveness", "1" },
                { "@Strength", "1" },
                { "ifPvE", "1" },
                { "ifPvP", "0" },
                { "caster>modifier>current", "1" },
                { "modifier>current", "1" },
                { "maxEndurance", "100" },
                { "rand()", "0.5" },
                { "cur.kToHit", "0.9" },
                { "base.kToHit", "0.75" },
                { "source>cur.kToHit", "0.9" },
                { "source>base.kToHit", "0.75" },
                { "source>Max.kHitPoints", "1000" },
                { "source>Base.kHitPoints", "1000" },
                { "source>kHitPoints%", "75" },
                { "target>kHitPoints%", "75" },
                { "source>kEndurance%", "80" },
                { "target>kEndurance%", "80" },
                { "source>kMeter", "50" },
                { "source>kMeterAbs", "50" },
                { "source>cur.kMeter", "50" },
                { "source>cur.kMeterAbs", "50" },
                { "source>kRage", "50" },
                { "source>kRageAbs", "50" },
                { "source>cur.kRage", "50" },
                { "source>cur.kRageAbs", "50" },
                { "cfg>player>hp", "75" },
                { "cfg>player>end", "80" },
                { "cfg>player>isAlive", "1" },
                { "cfg>target>hp", "75" },
                { "cfg>target>end", "80" },
                { "cfg>target>profileid", "0" },
                { "cfg>target>held", "0" },
                { "cfg>target>immobilized", "0" },
                { "cfg>target>stunned", "0" },
                { "cfg>target>terrorized", "0" },
                { "cfg>target>sleptrecently", "0" },
                { "cfg>target>opportunitystate", "0" },
            };
        }

        private static Dictionary<Regex, MatchEvaluator> ValidationFunctionsDict()
        {
            return new Dictionary<Regex, MatchEvaluator>
            {
                { new Regex(@"source\.ownPower\?\(([a-zA-Z0-9_\-\.]+)\)"), _ => "1" },
                { new Regex(@"source\.ownPowerNum\?\(([a-zA-Z0-9_\-\.]+)\)"), _ => "1" },
                { new Regex(@"([a-zA-Z\-_\.]+)>variableVal"), _ => "50" },
                { new Regex(@"([a-zA-Z\-_\.]+)>mag\(([0-9]+)\)"), _ => "1" },
                { new Regex(@"modifier\>([a-zA-Z0-9_\-]+)"), _ => "1" },
                { new Regex(@"powerGroupIn\(([a-zA-Z0-9_\-\.]+)\)"), _ => "1" },
                { new Regex(@"powerGroupNotIn\(([a-zA-Z0-9_\-\.]+)\)"), _ => "1" },
                { new Regex(@"powerIs\(([a-zA-Z0-9_\-\.]+)\)"), _ => "1" },
                { new Regex(@"powerIsNot\(([a-zA-Z0-9_\-\.]+)\)"), _ => "1" },
                { new Regex(@"powerVectorsContains\(([a-zA-Z0-9_\-\.]+)\)"), _ => "1" },
                { new Regex(@"source\.owner\>arch\(([a-zA-Z\s]+)\)"), _ => "1" },
                { new Regex(@"source\.owner\>archIn\(([a-zA-Z\s\,]+)\)"), _ => "1" },
                { new Regex(@"caster\>modifier\(([a-zA-Z0-9_\-]+)\)"), _ => "1" },
                { new Regex(@"GCMActive\(([a-zA-Z0-9_\-]+)\)"), _ => "1" },
                { new Regex(@"GCMScale\(([a-zA-Z0-9_\-]+)\)"), _ => "1" },
                { new Regex(@"powerActive\(([a-zA-Z0-9_\-\.]+)\)"), _ => "1" },
                { new Regex(@"source\.TeamSize>\s*(-?[0-9]+(?:\.[0-9]+)?)", RegexOptions.IgnoreCase), _ => "3" },
                { new Regex(@"target\.TeamSize>\s*(-?[0-9]+(?:\.[0-9]+)?)", RegexOptions.IgnoreCase), _ => "1" },
                { new Regex(@"target\.HasTag\?\(([A-Za-z0-9_\-]+)\)", RegexOptions.IgnoreCase), _ => "1" },
                { new Regex(@"target\.isFriend\?", RegexOptions.IgnoreCase), _ => "0" },
                { new Regex(@"target\>enttype\s*(?:eq|==)\s*['""]?([A-Za-z0-9_]+)['""]?", RegexOptions.IgnoreCase), _ => "1" },
                { new Regex(@"target\>enttype\s*(?:ne|!=)\s*['""]?([A-Za-z0-9_]+)['""]?", RegexOptions.IgnoreCase), _ => "0" },
                { new Regex(@"enttype\s+target\>\s+([A-Za-z0-9_]+)\s+eq", RegexOptions.IgnoreCase), _ => "1" },
                { new Regex(@"target\>arch\s*(?:eq|==)\s*['""]?([A-Za-z0-9_]+)['""]?", RegexOptions.IgnoreCase), _ => "1" },
                { new Regex(@"target\>arch\s*(?:ne|!=)\s*['""]?([A-Za-z0-9_]+)['""]?", RegexOptions.IgnoreCase), _ => "0" },
                { new Regex(@"target\>(Base|Cur|Max|Str|Res)\.(k[A-Za-z0-9_]+)", RegexOptions.IgnoreCase), ValidationTargetAttributeEvaluator }
            };
        }

        private static double GetSourceTeamSize(double radius)
        {
            if (BuildEvaluationScope.Current is { } evaluation)
            {
                var state = evaluation.CombatState;
                return radius > 0d
                    ? 1d + state.TeamRoster.Count(slot => slot.InRange)
                    : Math.Max(1d, 1d + (state.TeamRoster.Count > 0
                        ? state.TeamRoster.Count
                        : state.TeamMembers.Values.Sum()));
            }

            if (MidsContext.Config == null)
            {
                return 1d;
            }

            // Live game counts the source as part of TeamSize and applies the radius
            // to nearby teammates. For planner use, we model that with explicit
            // teammate assumptions and each slot's In Range flag.
            if (radius > 0d)
            {
                var nearbyTeammates = MidsContext.Config.TeamRoster?
                    .Count(slot => slot.InRange) ?? 0;
                return 1d + nearbyTeammates;
            }

            return Math.Max(1d, MidsContext.Config.TeamSize);
        }

        private static double GetTargetTeamSize(double radius)
        {
            // We do not currently model target party size separately in Combat Context.
            // Mirror the live fallback for lone/non-team targets.
            return 1d;
        }

        private static double ParseExpressionFloat(string text)
        {
            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
                ? value
                : 0d;
        }

        private static string NormalizeExpressionSyntax(string expression)
        {
            if (string.IsNullOrWhiteSpace(expression))
            {
                return string.Empty;
            }

            expression = expression.Trim();
            expression = Regex.Replace(expression, @"(?<![A-Za-z0-9_\.])([A-Za-z_][A-Za-z0-9_\.%]*)\s+power\.base>", "power.base>$1", RegexOptions.IgnoreCase);
            expression = Regex.Replace(expression, @"(?<![A-Za-z0-9_\.])([A-Za-z_][A-Za-z0-9_\.%]*)\s+source>", "source>$1", RegexOptions.IgnoreCase);
            expression = Regex.Replace(expression, @"(?<![A-Za-z0-9_\.])([A-Za-z_][A-Za-z0-9_\.%]*)\s+target>", "target>$1", RegexOptions.IgnoreCase);
            expression = Regex.Replace(expression, @"(?<![A-Za-z0-9_\.])([A-Za-z_][A-Za-z0-9_\.%]*)\s+modifier>", "modifier>$1", RegexOptions.IgnoreCase);
            expression = Regex.Replace(expression, @"(?<![A-Za-z0-9_\.])([A-Za-z_][A-Za-z0-9_\.%]*)\s+caster>", "caster>$1", RegexOptions.IgnoreCase);
            expression = NormalizeLeadingStdResultMultiplier(expression);

            return expression;
        }

        private static string NormalizeLeadingStdResultMultiplier(string expression)
        {
            const string prefix = "@StdResult * ";
            if (!expression.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return expression;
            }

            var rhs = expression[prefix.Length..].Trim();
            if (string.IsNullOrWhiteSpace(rhs) ||
                rhs.StartsWith("(", StringComparison.Ordinal))
            {
                return expression;
            }

            return ContainsTopLevelAdditiveOperator(rhs)
                ? $"{prefix}({rhs})"
                : expression;
        }

        private static bool ContainsTopLevelAdditiveOperator(string expression)
        {
            var depth = 0;
            var inSingleQuotes = false;
            for (var index = 0; index < expression.Length; index++)
            {
                var ch = expression[index];
                switch (ch)
                {
                    case '\'':
                        inSingleQuotes = !inSingleQuotes;
                        break;
                    case '(' when !inSingleQuotes:
                        depth++;
                        break;
                    case ')' when !inSingleQuotes && depth > 0:
                        depth--;
                        break;
                    case '+' or '-' when !inSingleQuotes && depth == 0:
                        return true;
                }
            }

            return false;
        }

        private static string PrepareExpressionForValidation(string expression)
        {
            expression = NormalizeExpressionSyntax(expression);
            expression = ValidationCommandsDict()
                .OrderByDescending(cmd => cmd.Key.Length)
                .Aggregate(expression, (current, cmd) => current.Replace(cmd.Key, cmd.Value));
            return ValidationFunctionsDict().Aggregate(expression, (current, cmd) => cmd.Key.Replace(current, cmd.Value));
        }

        private static ICalculationEngine<double> CreateMathEngine()
        {
            var mathEngine = CalculationEngine.New<double>();

            // Numeric functions
            mathEngine.AddFunction("eq", (a, b) => Math.Abs(a - b) < double.Epsilon ? 1 : 0);
            mathEngine.AddFunction("ne", (a, b) => Math.Abs(a - b) > double.Epsilon ? 1 : 0);
            mathEngine.AddFunction("gt", (a, b) => a > b ? 1 : 0);
            mathEngine.AddFunction("gte", (a, b) => a >= b ? 1 : 0);
            mathEngine.AddFunction("lt", (a, b) => a < b ? 1 : 0);
            mathEngine.AddFunction("lte", (a, b) => a <= b ? 1 : 0);
            mathEngine.AddFunction("pow", Math.Pow);
            mathEngine.AddFunction("minmax", (a, b, c) => Math.Min(b > c ? b : c, Math.Max(b > c ? c : b, a)));

            // Logical functions
            mathEngine.AddFunction("and", (a, b) => (a != 0 && b != 0) ? 1 : 0);
            mathEngine.AddFunction("or", (a, b) => (a != 0 || b != 0) ? 1 : 0);

            return mathEngine;
        }

        private static bool TryEvaluatePreparedExpression(string expression, out float result, out Exception? exception, out string evaluatedExpression)
        {
            result = 0;
            exception = null;
            evaluatedExpression = expression;
            var mathEngine = CreateMathEngine();
            if (TryConvertPostfixToInfix(expression, out var postfixExpression))
            {
                if (TryCalculate(mathEngine, postfixExpression, out result, out exception))
                {
                    evaluatedExpression = postfixExpression;
                    return true;
                }

                return false;
            }

            if (TryBuildLegacyLeftAssociativeExpression(expression, out var legacyExpression) &&
                TryCalculate(mathEngine, legacyExpression, out result, out exception))
            {
                evaluatedExpression = legacyExpression;
                return true;
            }

            if (TryCalculate(mathEngine, expression, out result, out exception))
            {
                return true;
            }

            if (exception is not (ParseException or VariableNotDefinedException) ||
                !TryConvertPostfixToInfix(expression, out var infixExpression))
            {
                return false;
            }

            if (!TryCalculate(mathEngine, infixExpression, out result, out exception))
            {
                return false;
            }

            evaluatedExpression = infixExpression;
            return true;
        }

        private static bool TryCalculate(ICalculationEngine<double> mathEngine, string expression, out float result, out Exception? exception)
        {
            if (!IsPotentialJaceExpression(expression))
            {
                result = 0;
                exception = new FormatException("Expression contains unresolved provider tokens that the static planner does not evaluate.");
                return false;
            }

            try
            {
                result = (float)mathEngine.Calculate(expression);
                exception = null;
                return true;
            }
            catch (ParseException ex)
            {
                result = 0;
                exception = ex;
                return false;
            }
            catch (VariableNotDefinedException ex)
            {
                result = 0;
                exception = ex;
                return false;
            }
            catch (InvalidOperationException ex)
            {
                result = 0;
                exception = ex;
                return false;
            }
        }

        private static bool CanParsePlannerExpression(string expression)
        {
            var mathEngine = CreateMathEngine();
            if (TryConvertPostfixToInfix(expression, out var postfixExpression))
            {
                return CanParseExpressionShape(mathEngine, postfixExpression);
            }

            if (CanParseExpressionShape(mathEngine, expression))
            {
                return true;
            }

            return TryConvertPostfixToInfix(expression, out var infixExpression) &&
                   CanParseExpressionShape(mathEngine, infixExpression);
        }

        private static bool CanParseExpressionShape(ICalculationEngine<double> mathEngine, string expression)
        {
            if (!IsPotentialJaceExpression(expression))
            {
                return false;
            }

            try
            {
                _ = mathEngine.Calculate(expression);
                return true;
            }
            catch (InvalidOperationException)
            {
                return true;
            }
            catch (ParseException)
            {
                return false;
            }
            catch (VariableNotDefinedException)
            {
                return false;
            }
        }

        private static bool IsPotentialJaceExpression(string expression)
        {
            if (string.IsNullOrWhiteSpace(expression))
            {
                return false;
            }

            var remaining = PlannerNumericTokenRegex.Replace(expression, string.Empty);
            remaining = PlannerFunctionTokenRegex.Replace(remaining, string.Empty);
            return remaining.All(character =>
                char.IsWhiteSpace(character) ||
                character is '+' or '-' or '*' or '/' or '%' or '^' or '(' or ')' or ',' or
                    '<' or '>' or '=' or '!' or '&' or '|');
        }

        private static bool TryConvertPostfixToInfix(string expression, out string infixExpression)
        {
            infixExpression = string.Empty;
            if (string.IsNullOrWhiteSpace(expression))
            {
                return false;
            }

            var stack = new Stack<string>();
            var tokens = expression.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            foreach (var token in tokens)
            {
                switch (token.ToLowerInvariant())
                {
                    case "dup":
                        if (stack.Count < 1)
                        {
                            return false;
                        }

                        stack.Push(stack.Peek());
                        break;
                    case "negate":
                        if (stack.Count < 1)
                        {
                            return false;
                        }

                        stack.Push($"(-({stack.Pop()}))");
                        break;
                    case "minmax":
                        if (stack.Count < 3)
                        {
                            return false;
                        }

                        var max = stack.Pop();
                        var min = stack.Pop();
                        var value = stack.Pop();
                        stack.Push($"minmax({value}, {min}, {max})");
                        break;
                    case "pow":
                        if (stack.Count < 2)
                        {
                            return false;
                        }

                        var exponent = stack.Pop();
                        var baseValue = stack.Pop();
                        stack.Push($"pow({baseValue}, {exponent})");
                        break;
                    case "eq":
                    case "ne":
                    case "gt":
                    case "gte":
                    case "lt":
                    case "lte":
                    case "and":
                    case "or":
                        if (stack.Count < 2)
                        {
                            return false;
                        }

                        var functionRight = stack.Pop();
                        var functionLeft = stack.Pop();
                        stack.Push($"{token.ToLowerInvariant()}({functionLeft}, {functionRight})");
                        break;
                    case "+":
                    case "-":
                    case "*":
                    case "/":
                    case ">":
                    case ">=":
                    case "<":
                    case "<=":
                    case "==":
                    case "!=":
                        if (stack.Count < 2)
                        {
                            return false;
                        }

                        var right = stack.Pop();
                        var left = stack.Pop();
                        stack.Push($"({left} {token} {right})");
                        break;
                    case "&&":
                    case "||":
                        if (stack.Count < 2)
                        {
                            return false;
                        }

                        var logicalRight = stack.Pop();
                        var logicalLeft = stack.Pop();
                        var logicalFunction = token == "&&" ? "and" : "or";
                        stack.Push($"{logicalFunction}({logicalLeft}, {logicalRight})");
                        break;
                    default:
                        stack.Push(token);
                        break;
                }
            }

            if (stack.Count != 1)
            {
                return false;
            }

            infixExpression = stack.Pop();
            return true;
        }

        private static bool TryBuildLegacyLeftAssociativeExpression(string expression, out string rewrittenExpression)
        {
            rewrittenExpression = string.Empty;
            if (string.IsNullOrWhiteSpace(expression))
            {
                return false;
            }

            var operands = new List<string>();
            var operators = new List<char>();
            var current = new StringBuilder();
            var depth = 0;
            var inSingleQuotes = false;
            var inDoubleQuotes = false;
            var seenMultiplyOrDivide = false;
            var seenAddOrSubtract = false;

            for (var index = 0; index < expression.Length; index++)
            {
                var ch = expression[index];

                switch (ch)
                {
                    case '\'' when !inDoubleQuotes:
                        inSingleQuotes = !inSingleQuotes;
                        current.Append(ch);
                        continue;
                    case '"' when !inSingleQuotes:
                        inDoubleQuotes = !inDoubleQuotes;
                        current.Append(ch);
                        continue;
                }

                if (inSingleQuotes || inDoubleQuotes)
                {
                    current.Append(ch);
                    continue;
                }

                if (ch == '(')
                {
                    depth++;
                    current.Append(ch);
                    continue;
                }

                if (ch == ')')
                {
                    if (depth > 0)
                    {
                        depth--;
                    }

                    current.Append(ch);
                    continue;
                }

                if (depth == 0 && IsTopLevelBinaryArithmeticOperator(expression, index))
                {
                    var operand = current.ToString().Trim();
                    if (string.IsNullOrWhiteSpace(operand))
                    {
                        return false;
                    }

                    operands.Add(operand);
                    operators.Add(ch);
                    seenMultiplyOrDivide |= ch is '*' or '/';
                    seenAddOrSubtract |= ch is '+' or '-';
                    current.Clear();
                    continue;
                }

                if (depth == 0 && IsUnsupportedTopLevelOperatorStart(ch))
                {
                    return false;
                }

                current.Append(ch);
            }

            var finalOperand = current.ToString().Trim();
            if (string.IsNullOrWhiteSpace(finalOperand))
            {
                return false;
            }

            operands.Add(finalOperand);

            if (operators.Count == 0 ||
                operands.Count != operators.Count + 1 ||
                !(seenMultiplyOrDivide && seenAddOrSubtract))
            {
                return false;
            }

            rewrittenExpression = $"({operands[0]} {operators[0]} {operands[1]})";
            for (var index = 1; index < operators.Count; index++)
            {
                rewrittenExpression = $"({rewrittenExpression} {operators[index]} {operands[index + 1]})";
            }

            return true;
        }

        private static bool IsTopLevelBinaryArithmeticOperator(string expression, int index)
        {
            var ch = expression[index];
            if (ch is not ('+' or '-' or '*' or '/'))
            {
                return false;
            }

            if (ch is '*' or '/')
            {
                return true;
            }

            for (var prevIndex = index - 1; prevIndex >= 0; prevIndex--)
            {
                var prev = expression[prevIndex];
                if (char.IsWhiteSpace(prev))
                {
                    continue;
                }

                return prev is not ('+' or '-' or '*' or '/' or '(' or ',' or '>' or '<' or '=' or '!' or '&' or '|');
            }

            return false;
        }

        private static bool IsUnsupportedTopLevelOperatorStart(char ch)
        {
            return ch switch
            {
                '>' or '<' or '=' or '!' or '&' or '|' => true,
                _ => false
            };
        }

        public static bool CanEvaluatePlannerExpression(string expression)
        {
            if (string.IsNullOrWhiteSpace(expression) ||
                expression.Contains("rand()", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var preparedExpression = PrepareExpressionForValidation(expression);
            return TryEvaluatePreparedExpression(preparedExpression, out _, out _, out _) ||
                   CanParsePlannerExpression(preparedExpression);
        }

        private static string OwnPowerCheck(string powerName, List<string?> pickedPowerNames)
        {
            if (DatabaseSessionManager.Instance.Current.RuntimePlannerState.TryEvaluateOwnPowerState(
                    powerName,
                    EvaluationBuild,
                    IsEvaluationPlannerModeActive,
                    out var plannerActive))
            {
                return plannerActive ? "1" : "0";
            }

            return pickedPowerNames.Contains(powerName) ? "1" : "0";
        }

        private static string OwnPowerNumCheck(string powerName)
        {
            if (DatabaseSessionManager.Instance.Current.RuntimePlannerState.TryEvaluatePlannerPowerCount(
                    powerName,
                    EvaluationBuild,
                    IsEvaluationPlannerModeActive,
                    out var plannerCount))
            {
                return $"{plannerCount}";
            }

            var power = EvaluationBuild?.Powers.FirstOrDefault(p => p is { Power: not null } && p.Power.FullName.Equals(powerName, StringComparison.InvariantCultureIgnoreCase));
            return power != null ? "1" : "0";
        }

        private static string CheckGCM(IEffect sourceFx, IPower? fxPower, string gcm)
        {
            return DatabaseAPI.GetServerRulesProfile().TryGetChanceModifierScale(
                EvaluationCharacter,
                fxPower ?? sourceFx.GetPower(),
                gcm,
                out _)
                ? "1"
                : "0";
        }

        private static string GCMScale(IEffect sourceFx, IPower? fxPower, string gcm)
        {
            return DatabaseAPI.GetServerRulesProfile().TryGetChanceModifierScale(
                EvaluationCharacter,
                fxPower ?? sourceFx.GetPower(),
                gcm,
                out var gcmScale)
                ? $"{gcmScale}"
                : "0";
        }

        private static string ModifierCaster(IEffect effect)
        {
            return ModifierCaster(effect.ModifierTable);
        }

        private static string ModifierCaster(string modifier)
        {
            return Convert.ToString(DatabaseAPI.GetModifier(modifier), CultureInfo.InvariantCulture);
        }

        private static string PowerVectorsContains(IPower? sourcePower, string vector)
        {
            var ret = Enum.TryParse(typeof(Enums.eVector), vector, out var eValue);

            return !ret || sourcePower == null
                ? "0"
                : (sourcePower.AttackTypes & (Enums.eVector) eValue!) == Enums.eVector.None
                    ? "0"
                    : "1";
        }

        private static bool IsPowerActive(string powerName)
        {
            var entry = EvaluationBuild?.Powers.FirstOrDefault(p => p?.Power != null && p.Power.FullName.Equals(powerName, StringComparison.InvariantCultureIgnoreCase));

            // Activation belongs to the selected build entry, not the catalog power.
            return entry?.Active == true;
        }

        private static string FormatNumeric(float value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }

        private static int GetTargetProfileId()
        {
            return EvaluationCombatContext.TargetSettings.ProfileId;
        }

        private static string Negate(string booleanResult)
        {
            return booleanResult switch { "0" => "1", "1" => "0", _ => booleanResult };
        }

        private static string TargetHasTag(string tag)
        {
            return CombatTargetProfiles.HasScenarioTag(GetTargetProfileId(), tag, EvaluationIsPvp) ? "1" : "0";
        }

        private static string TargetEntityTypeEquals(string entityType)
        {
            if (string.IsNullOrWhiteSpace(entityType))
            {
                return "0";
            }

            var actual = EvaluationIsPvp ? "player" : "critter";
            return entityType.Equals(actual, StringComparison.OrdinalIgnoreCase) ? "1" : "0";
        }

        private static string TargetArchEquals(string className)
        {
            if (EvaluationIsPvp)
            {
                return CombatTargetProfiles.IsNpcClass(className) ? "0" : "UnsupportedEnemyPlayerArchetype";
            }
            return CombatTargetProfiles.MatchesClass(GetTargetProfileId(), className) ? "1" : "0";
        }

        private static string TargetAttributeEvaluator(Match match)
        {
            if (EvaluationIsPvp || match.Groups.Count < 3 ||
                !TryMapTargetExpressionAttribute(match.Groups[2].Value, out var attribute))
            {
                return match.Value;
            }

            var className = CombatTargetProfiles.GetClassName(GetTargetProfileId());
            var value = GetTargetAttributeValue(className, match.Groups[1].Value, attribute);
            return FormatNumeric(value);
        }

        private static float GetTargetAttributeValue(string className, string aspectToken, string attribute)
        {
            var normalizedAspect = aspectToken.ToLowerInvariant();
            return normalizedAspect switch
            {
                "base" => DatabaseAPI.TryGetClassAttributeBase(className, attribute, out var baseValue)
                    ? baseValue
                    : 0f,
                "max" => DatabaseAPI.TryGetClassAttributeMax(className, attribute, EvaluationMathLevel, out var maxValue)
                    ? maxValue
                    : 0f,
                "str" => DatabaseAPI.TryGetClassAttributeStrengthMax(className, attribute, EvaluationMathLevel, out var strengthValue)
                    ? strengthValue
                    : 0f,
                "res" => DatabaseAPI.TryGetClassAttributeResistanceMax(className, attribute, EvaluationMathLevel, out var resistanceValue)
                    ? resistanceValue
                    : 0f,
                "cur" => GetCurrentTargetAttributeValue(className, attribute),
                _ => 0f
            };
        }

        private static float GetCurrentTargetAttributeValue(string className, string attribute)
        {
            if (attribute.Equals("hit_points", StringComparison.OrdinalIgnoreCase) &&
                DatabaseAPI.TryGetClassAttributeMax(className, attribute, EvaluationMathLevel, out var maxHp))
            {
                return maxHp * EvaluationCombatContext.TargetSettings.HpPercent / 100f;
            }

            if (attribute.Equals("endurance", StringComparison.OrdinalIgnoreCase))
            {
                var basis = DatabaseAPI.TryGetClassAttributeMax(className, attribute, EvaluationMathLevel, out var maxEnd)
                    ? maxEnd
                    : DatabaseAPI.TryGetClassAttributeBase(className, attribute, out var baseEnd)
                        ? baseEnd
                        : 0f;
                return basis * EvaluationCombatContext.TargetSettings.EndPercent / 100f;
            }

            if (DatabaseAPI.TryGetClassAttributeBase(className, attribute, out var baseValue))
            {
                return baseValue;
            }

            return DatabaseAPI.TryGetClassAttributeMax(className, attribute, EvaluationMathLevel, out var maxValue)
                ? maxValue
                : 0f;
        }

        private static bool TryMapTargetExpressionAttribute(string expressionToken, out string attribute)
        {
            attribute = NormalizeTargetAttributeToken(expressionToken) switch
            {
                "khitpoints" => "hit_points",
                "kendurance" => "endurance",
                "ktohit" => "to_hit",
                "kdefense" => "defense",
                "krecovery" => "recovery",
                "kregeneration" => "regeneration",
                "kthreatlevel" => "threat_level",
                "krange" => "range",
                "karc" => "arc",
                "kradius" => "radius",
                "kinterrupttime" => "interrupt_time",
                "ktimetoactivate" => "time_to_activate",
                "krechargetime" => "recharge_time",
                "krunspeed" => "running_speed",
                "kflyspeed" => "flying_speed",
                "kspeedjumping" => "jumping_speed",
                "kjumpheight" => "jump_height",
                "kmovementcontrol" => "movement_control",
                "kmovementfriction" => "movement_friction",
                "kperceptionradius" => "perception_radius",
                "kstealthradius" => "stealth_radius",
                "kstealthradiusplayer" => "stealth_radius_player",
                _ => string.Empty
            };

            return !string.IsNullOrWhiteSpace(attribute);
        }

        private static string NormalizeTargetAttributeToken(string token)
        {
            return (token ?? string.Empty)
                .Replace("_", string.Empty, StringComparison.Ordinal)
                .Replace(".", string.Empty, StringComparison.Ordinal)
                .Trim()
                .ToLowerInvariant();
        }

        private static string ValidationTargetAttributeEvaluator(Match match)
        {
            return match.Groups.Count >= 3 && TryMapTargetExpressionAttribute(match.Groups[2].Value, out _)
                ? "100"
                : match.Value;
        }

        private static float GetScale(IEffect? sourceEffect)
        {
            return sourceEffect?.Scale ?? 0;
        }

        private static float GetValue(IEffect? sourceEffect)
        {
            return sourceEffect == null ? 0 : DatabaseAPI.GetModifier(sourceEffect);
        }

        private static float GetEffectiveness(IEffect? sourceEffect)
        {
            _ = sourceEffect;
            return 1;
        }

        private static float GetStrength(IEffect? sourceEffect)
        {
            _ = sourceEffect;
            return 1;
        }

        private static float GetStandardResult(IEffect? sourceEffect)
        {
            return GetValue(sourceEffect) * GetEffectiveness(sourceEffect) * GetScale(sourceEffect) * GetStrength(sourceEffect);
        }

        private static string GetPowerMag(string targetPower, string effectIndex)
        {
            var scope = BuildEvaluationScope.Current;
            var toon = scope == null
                ? MainModule.MidsController.Toon
                : ReferenceEquals(scope.Build, scope.Character?.CurrentBuild)
                    ? scope.Character as Toon
                    : null;
            var enhancedPower = toon?.GetEnhancedPower(new Power {FullName = targetPower});
            if (enhancedPower is null)
            {
                // No enhanced power available, fall back to base
                enhancedPower = DatabaseAPI.GetPowerByFullName(targetPower);
                if (enhancedPower is null)
                {
                    return "0";
                }
            }

            var ret = int.TryParse(effectIndex, out var targetEffectIndex);
            if (!ret)
            {
                return "0";
            }

            if (targetEffectIndex < 0 | targetEffectIndex >= enhancedPower.Effects.Length)
            {
                return "0";
            }

            var targetEffect = enhancedPower.Effects[targetEffectIndex];

            return $"{targetEffect.BuffedMag}";
        }

        private static string GetModifier(string modifierName)
        {
            return Convert.ToString(DatabaseAPI.GetModifier(modifierName), CultureInfo.InvariantCulture);
        }

        private static string GetVariableValue(string powerName, bool absoluteValue = true)
        {
            var runtime = DatabaseSessionManager.Instance.Current.RuntimePlannerState;
            if (runtime.TryGetVariableValue(
                    powerName,
                    EvaluationBuild,
                    IsEvaluationPlannerModeActive,
                    out var packageValue,
                    out var packagePower))
            {
                return absoluteValue
                    ? $"{packageValue}"
                    : $"{runtime.GetExpressionVariableValue(packagePower, packageValue, absoluteValue):G17}";
            }

            var resolvedPowerName = runtime.ResolveVariableSourcePower(powerName);
            var target = EvaluationBuild?.Powers.FirstOrDefault(x => x is { Power: not null } && x.Power.FullName.Equals(resolvedPowerName, StringComparison.OrdinalIgnoreCase));
            if (target is { StatInclude: false } &&
                runtime.IsVariablePlannerPower(resolvedPowerName))
            {
                return "0";
            }

            return target == null
                ? "0"
                : absoluteValue
                    ? $"{target.VariableValue}"
                    : $"{runtime.GetExpressionVariableValue(target.Power, target.VariableValue, absoluteValue):G17}";
        }

        public static float Parse(IEffect sourceFx, ExpressionType exprType, out ErrorData error)
        {
            error = new ErrorData();
            float retValue;
            switch (exprType)
            {
                case ExpressionType.Duration:
                    if (IsUnsupportedPlannerExpression(sourceFx.Expressions.Duration))
                    {
                        return sourceFx.nDuration;
                    }

                    retValue = InternalParsing(sourceFx, exprType, out error);
                    break;

                case ExpressionType.Probability:
                    if (IsUnsupportedPlannerExpression(sourceFx.Expressions.Probability))
                    {
                        return sourceFx.BaseProbability;
                    }

                    retValue = InternalParsing(sourceFx, exprType, out error);
                    break;

                case ExpressionType.Magnitude:
                    if (string.IsNullOrWhiteSpace(sourceFx.Expressions.Magnitude))
                    {
                        return 0;
                    }

                    if (IsUnsupportedPlannerExpression(sourceFx.Expressions.Magnitude))
                    {
                        return sourceFx.Scale * sourceFx.nMagnitude;
                    }

                    var baseFx = sourceFx.Clone() as IEffect;
                    retValue = InternalParsing(baseFx, exprType, out error);

                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(exprType), exprType, null);
            }

            return error.Found ? 0 : retValue;
        }

        internal static float ParseForTargetHitPointsPercent(
            IEffect sourceFx,
            ExpressionType exprType,
            int hitPointsPercent,
            out ErrorData error)
        {
            var previous = _targetHitPointsPercentOverride;
            try
            {
                _targetHitPointsPercentOverride = Math.Clamp(hitPointsPercent, 0, 100);
                return Parse(sourceFx, exprType, out error);
            }
            finally
            {
                _targetHitPointsPercentOverride = previous;
            }
        }

        private static bool IsUnsupportedPlannerExpression(string expression)
        {
            return !string.IsNullOrWhiteSpace(expression) && !CanEvaluatePlannerExpression(expression);
        }

        private static float InternalParsing(IEffect sourceFx, ExpressionType exprType, out ErrorData error)
        {
            var currentBuild = EvaluationBuild;
            var pickedPowerNames = currentBuild?.Powers.Select(pe => pe?.Power?.FullName).ToList() ?? new List<string?>();

            error = new ErrorData();
            var expr = exprType switch
            {
                ExpressionType.Duration => sourceFx.Expressions.Duration,
                ExpressionType.Magnitude => sourceFx.Expressions.Magnitude,
                ExpressionType.Probability => sourceFx.Expressions.Probability,
                _ => throw new ArgumentOutOfRangeException(nameof(exprType), exprType, null)
            };

            expr = NormalizeExpressionSyntax(expr);

            // Constants
            expr = CommandsDict(sourceFx)
                .OrderByDescending(cmd => cmd.Key.Length)
                .Aggregate(expr, (current, cmd) => current.Replace(cmd.Key, cmd.Value));

            // Non-numeric functions
            expr = FunctionsDict(sourceFx, pickedPowerNames).Aggregate(expr, (current, f1) => f1.Key.Replace(current, f1.Value));

            if (TryEvaluatePreparedExpression(expr, out var result, out var exception, out var evaluatedExpression))
            {
                return result;
            }

            Debug.WriteLine($"Expression failed in {evaluatedExpression}\n  Power: {sourceFx.GetPower()?.FullName}");

            error.Type = exprType;
            error.Found = true;
            error.Message = exception?.Message ?? "Expression evaluation failed.";

            switch (exception)
            {
                case VariableNotDefinedException:
                    Debug.WriteLine($"Expression failed (variable not defined) in {evaluatedExpression}\nPower: {sourceFx.GetPower()?.FullName}");
                    break;
                case InvalidOperationException:
                    Debug.WriteLine($"Expression failed (invalid operation) in {evaluatedExpression}\nPower: {sourceFx.GetPower()?.FullName}");
                    break;
            }

            return 0;
        }

        public struct Validation
        {
            public ExpressionType Type { get; set; }
            public bool Validated { get; set; }
            public string Message { get; set; }
        }

        public static void Validate(IEffect fx, out List<Validation> validationItems)
        {
            ErrorData error;
            ExpressionType type;
            validationItems = new List<Validation>();

            if (!string.IsNullOrWhiteSpace(fx.Expressions.Duration))
            {
                type = ExpressionType.Duration;
                Parse(fx, type, out error);
                if (error.Found)
                {
                    validationItems.Add(new Validation
                    {
                        Type = error.Type,
                        Validated = false,
                        Message = $"{type} Expression Error: {error.Message}"
                    });
                }
                else
                {
                    validationItems.Add(new Validation
                    {
                        Type = type,
                        Validated = true
                    });
                }
            }

            if (!string.IsNullOrWhiteSpace(fx.Expressions.Magnitude))
            {
                type = ExpressionType.Magnitude;
                Parse(fx, type, out error);
                if (error.Found)
                {
                    validationItems.Add(new Validation
                    {
                        Type = error.Type,
                        Validated = false,
                        Message = $"{type} Expression Error: {error.Message}"
                    });
                }
                else
                {
                    validationItems.Add(new Validation
                    {
                        Type = type,
                        Validated = true
                    });
                }
            }

            if (string.IsNullOrWhiteSpace(fx.Expressions.Probability))
            {
                return;
            }

            type = ExpressionType.Probability;
            Parse(fx, type, out error);
            if (error.Found)
            {
                validationItems.Add(new Validation
                {
                    Type = error.Type,
                    Validated = false,
                    Message = $"{type} Expression Error: {error.Message}"
                });
            }
            else
            {
                validationItems.Add(new Validation
                {
                    Type = type,
                    Validated = true
                });
            }
        }

        private static readonly Dictionary<Enums.eEffectType, string> EffectTotalMap = new()
        {
            { Enums.eEffectType.Accuracy, nameof(TotalStatistics.BuffAcc) },
            { Enums.eEffectType.DamageBuff, nameof(TotalStatistics.BuffDam) },
            { Enums.eEffectType.Defense, nameof(TotalStatistics.Def) },
            { Enums.eEffectType.EnduranceDiscount, nameof(TotalStatistics.BuffEndRdx) },
            { Enums.eEffectType.SpeedFlying, nameof(TotalStatistics.FlySpd) },
            { Enums.eEffectType.HitPoints, nameof(TotalStatistics.HPMax) },
            { Enums.eEffectType.JumpHeight, nameof(TotalStatistics.JumpHeight) },
            { Enums.eEffectType.SpeedJumping, nameof(TotalStatistics.JumpSpd) },
            { Enums.eEffectType.MezProtect, nameof(TotalStatistics.Mez) },
            { Enums.eEffectType.MezResist, nameof(TotalStatistics.MezRes) },
            { Enums.eEffectType.PerceptionRadius, nameof(TotalStatistics.Perception) },
            { Enums.eEffectType.RechargeTime, nameof(TotalStatistics.BuffHaste) },
            { Enums.eEffectType.Recovery, nameof(TotalStatistics.EndRec) },
            { Enums.eEffectType.Regeneration, nameof(TotalStatistics.HPRegen) },
            { Enums.eEffectType.ResEffect, nameof(TotalStatistics.DebuffRes) },
            { Enums.eEffectType.Resistance, nameof(TotalStatistics.Res) },
            { Enums.eEffectType.SpeedRunning, nameof(TotalStatistics.RunSpd) },
            { Enums.eEffectType.StealthRadius, nameof(TotalStatistics.StealthPvE) },
            { Enums.eEffectType.StealthRadiusPlayer, nameof(TotalStatistics.StealthPvP) },
            { Enums.eEffectType.ThreatLevel, nameof(TotalStatistics.ThreatLevel) },
            { Enums.eEffectType.ToHit, nameof(TotalStatistics.BuffToHit) },
            { Enums.eEffectType.Elusivity, nameof(TotalStatistics.Elusivity) },
            { Enums.eEffectType.MaxRunSpeed, nameof(TotalStatistics.MaxRunSpd) },
            { Enums.eEffectType.MaxJumpSpeed, nameof(TotalStatistics.MaxJumpSpd) },
            { Enums.eEffectType.MaxFlySpeed, nameof(TotalStatistics.MaxFlySpd) },
            { Enums.eEffectType.Absorb, nameof(TotalStatistics.Absorb) },
            { Enums.eEffectType.Stealth, nameof(TotalStatistics.StealthPvE) }
        };
    }
}
