using System;
using System.Collections.Generic;
using System.Linq;
using Mids_Reborn.Core.Base;
using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.Base.IO_Classes;
using Mids_Reborn.Core.Utils;

namespace Mids_Reborn.Core.DatabaseSessions;

/// <summary>
/// Resolves the mutable name-to-index relationships of one database. The database is
/// supplied explicitly so a candidate can be linked before it becomes the active session.
/// This class is a load-time linker, not a mutable runtime catalog interface.
/// </summary>
internal sealed class CatalogGraphLinker
{
    private readonly IDatabase _database;
    private readonly Func<string, string> _normalizePowerName;

    internal CatalogGraphLinker(IDatabase database, Func<string, string> normalizePowerName)
    {
        _database = database ?? throw new ArgumentNullException(nameof(database));
        _normalizePowerName = normalizePowerName ?? throw new ArgumentNullException(nameof(normalizePowerName));
    }

    internal void Link(IMessenger? messenger = null)
    {
        messenger?.SetMessage("Matching Group IDs...");
        FillGroupArray();
        messenger?.SetMessage("Matching Class IDs...");
        MatchArchetypeIDs();
        messenger?.SetMessage("Matching Powerset IDs...");
        MatchPowersetIDs();
        messenger?.SetMessage("Matching Power IDs...");
        MatchPowerIDs();
        messenger?.SetMessage("Matching Set Bonus IDs...");
        AssignSetBonusIndexes();
        messenger?.SetMessage("Propagating Group IDs...");
        SetPowersetsFromGroups();
        messenger?.SetMessage("Matching Enhancement IDs...");
        MatchEnhancementIDs();
        messenger?.SetMessage("Matching Entity IDs...");
        MatchSummonIDs();
    }

    internal void FillGroupArray()
    {
        _database.PowersetGroups = new Dictionary<string, PowersetGroup>(StringComparer.OrdinalIgnoreCase);
        foreach (var powerset in _database.Powersets)
        {
            if (powerset is null || string.IsNullOrEmpty(powerset.GroupName))
            {
                continue;
            }

            if (!_database.PowersetGroups.TryGetValue(powerset.GroupName, out var powersetGroup))
            {
                powersetGroup = new PowersetGroup(powerset.GroupName);
                _database.PowersetGroups.Add(powerset.GroupName, powersetGroup);
            }

            powersetGroup.Powersets.Add(powerset.FullName, powerset);
            powerset.SetGroup(powersetGroup);
        }
    }

    internal void MatchArchetypeIDs()
    {
        for (var index = 0; index < _database.Classes.Length; ++index)
        {
            _database.Classes[index].Idx = index;
            Array.Sort(_database.Classes[index].Origin);
            _database.Classes[index].Primary = Array.Empty<int>();
            _database.Classes[index].Secondary = Array.Empty<int>();
            _database.Classes[index].Ancillary = Array.Empty<int>();
        }
    }

    internal void MatchPowersetIDs()
    {
        // Assign every stable index before resolving any relationship target.
        for (var index = 0; index < _database.Powersets.Length; index++)
        {
            _database.Powersets[index].nID = index;
        }

        for (var index1 = 0; index1 < _database.Powersets.Length; index1++)
        {
            var powerset = _database.Powersets[index1];
            powerset.nArchetype = NidFromUidClass(powerset.ATClass);
            if (string.IsNullOrWhiteSpace(powerset.UIDTrunkSet))
            {
                powerset.UIDTrunkSet = CompositePowersetRules.GetTrunkPowersetFullName(powerset.FullName);
            }

            powerset.nIDTrunkSet = string.IsNullOrEmpty(powerset.UIDTrunkSet)
                ? -1
                : NidFromUidPowerset(powerset.UIDTrunkSet);
            powerset.nIDLinkSecondary = string.IsNullOrEmpty(powerset.UIDLinkSecondary)
                ? -1
                : NidFromUidPowerset(powerset.UIDLinkSecondary);
            if (powerset.UIDMutexSets.Length > 0)
            {
                powerset.nIDMutexSets = new int[powerset.UIDMutexSets.Length];
                for (var index2 = 0; index2 < powerset.UIDMutexSets.Length; index2++)
                {
                    powerset.nIDMutexSets[index2] = NidFromUidPowerset(powerset.UIDMutexSets[index2]);
                }
            }

            powerset.Power = [];
            powerset.Powers = [];
        }
    }

    internal void MatchPowerIDs()
    {
        _database.MutexList = _database.Power.SelectMany(power => power.GroupMembership)
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(name => name).ToArray();
        for (var index = 0; index < _database.Power.Length; index++)
        {
            var power = _database.Power[index];
            if (power == null)
            {
                continue;
            }

            if (string.IsNullOrEmpty(power.FullName))
            {
                power.FullName = $"Orphan.{power.DisplayName.Replace(" ", "_")}";
            }

            power.PowerIndex = index;
            if (CompositePowersetRules.ShouldForceVisibleOnImport(power.FullName))
            {
                power.HiddenPower = false;
                power.IncludeFlag = false;
                power.InherentType = Enums.eGridType.None;
            }

            power.PowerSetID = NidFromUidPowerset(power.FullSetName);
            if (power.PowerSetID <= -1)
            {
                continue;
            }

            var powerset = power.PowerSetID < _database.Powersets.Length
                ? _database.Powersets[power.PowerSetID]
                : null;
            if (powerset == null)
            {
                continue;
            }

            var length = powerset.Powers.Length;
            power.PowerSetIndex = length;
            var powerIndexes = powerset.Power;
            Array.Resize(ref powerIndexes, length + 1);
            powerset.Power = powerIndexes;
            var powers = powerset.Powers;
            Array.Resize(ref powers, length + 1);
            powerset.Powers = powers;
            powerset.Power[length] = index;
            powerset.Powers[length] = power;
        }

        SortPowersetMembershipByAcquisitionLevel();

        foreach (var power in _database.Power)
        {
            if (power == null)
            {
                continue;
            }

            var slowSetBonus = false;
            if (power.PowerSetID >= 0 && power.PowerSetID < _database.Powersets.Length &&
                _database.Powersets[power.PowerSetID]?.SetType == Enums.ePowerSetType.SetBonus)
            {
                slowSetBonus = power.PowerName.Contains("Slow");
                if (slowSetBonus)
                {
                    power.BuffMode = Enums.eBuffMode.Debuff;
                    foreach (var effect in power.Effects)
                    {
                        effect.buffMode = Enums.eBuffMode.Debuff;
                    }
                }
            }

            foreach (var effect in power.Effects)
            {
                if (slowSetBonus)
                {
                    effect.buffMode = Enums.eBuffMode.Debuff;
                }

                switch (effect.EffectType)
                {
                    case Enums.eEffectType.GrantPower:
                        effect.nSummon = NidFromUidPower(effect.Summon);
                        power.HasGrantPowerEffect = true;
                        break;
                    case Enums.eEffectType.EntCreate:
                        effect.nSummon = NidFromUidEntity(effect.Summon);
                        break;
                    case Enums.eEffectType.PowerRedirect:
                        effect.nSummon = NidFromUidPower(effect.Override);
                        power.HasPowerOverrideEffect = true;
                        break;
                }
            }

            power.NGroupMembership = new int[power.GroupMembership.Length];
            for (var index1 = 0; index1 < power.GroupMembership.Length; index1++)
            {
                for (var index2 = 0; index2 < _database.MutexList.Length; index2++)
                {
                    if (!string.Equals(_database.MutexList[index2], power.GroupMembership[index1],
                            StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    power.NGroupMembership[index1] = index2;
                    break;
                }
            }

            power.NIDSubPower = new int[power.UIDSubPower.Length];
            for (var index = 0; index < power.UIDSubPower.Length; index++)
            {
                power.NIDSubPower[index] = NidFromUidPower(power.UIDSubPower[index]);
            }
        }
    }

    private void SortPowersetMembershipByAcquisitionLevel()
    {
        foreach (var powerset in _database.Powersets)
        {
            if (powerset?.Powers is not { Length: > 1 } powers ||
                powerset.Power.Length != powers.Length)
            {
                continue;
            }

            var ordered = powers
                .Select((power, sourceIndex) => new
                {
                    Power = power,
                    DatabaseIndex = powerset.Power[sourceIndex],
                    SourceIndex = sourceIndex
                })
                .OrderBy(item => item.Power.Level)
                .ThenBy(item => item.Power.StaticIndex < 0 ? int.MaxValue : item.Power.StaticIndex)
                .ThenBy(item => item.SourceIndex)
                .ThenBy(item => item.Power.FullName, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            powerset.Powers = ordered.Select(item => item.Power).ToArray();
            powerset.Power = ordered.Select(item => item.DatabaseIndex).ToArray();
            for (var index = 0; index < powerset.Powers.Length; index++)
            {
                powerset.Powers[index].PowerSetIndex = index;
            }
        }
    }

    internal void AssignSetBonusIndexes()
    {
        foreach (var enhancementSet in _database.EnhancementSets)
        {
            foreach (var bonus in enhancementSet.Bonus)
            {
                for (var index = 0; index < bonus.Index.Length; ++index)
                {
                    bonus.Index[index] = NidFromUidPower(bonus.Name[index]);
                }
            }

            foreach (var bonus in enhancementSet.SpecialBonus)
            {
                for (var index = 0; index < bonus.Index.Length; ++index)
                {
                    bonus.Index[index] = NidFromUidPower(bonus.Name[index]);
                }
            }
        }
    }

    internal void SetPowersetsFromGroups()
    {
        for (var index1 = 0; index1 < _database.Classes.Length; index1++)
        {
            var archetype = _database.Classes[index1];
            var primary = new List<int>();
            var secondary = new List<int>();
            var ancillary = new List<int>();
            for (var index2 = 0; index2 < _database.Powersets.Length; index2++)
            {
                var powerset = _database.Powersets[index2];
                if (powerset.Powers.Length > 0)
                {
                    powerset.Powers[0].SortOverride = true;
                }

                if (string.Equals(powerset.GroupName, archetype.PrimaryGroup, StringComparison.OrdinalIgnoreCase))
                {
                    primary.Add(index2);
                    if (powerset.nArchetype < 0)
                    {
                        powerset.nArchetype = index1;
                    }
                }

                if (string.Equals(powerset.GroupName, archetype.SecondaryGroup, StringComparison.OrdinalIgnoreCase))
                {
                    secondary.Add(index2);
                    if (powerset.nArchetype < 0)
                    {
                        powerset.nArchetype = index1;
                    }
                }

                if (string.Equals(powerset.GroupName, archetype.EpicGroup, StringComparison.OrdinalIgnoreCase) &&
                    (powerset.nArchetype == index1 || powerset.Powers.Length > 0 &&
                        powerset.Powers[0].AdvancedRequirements.AllowsClass(archetype.ClassName)))
                {
                    ancillary.Add(index2);
                }
            }

            archetype.Primary = primary.ToArray();
            archetype.Secondary = secondary.ToArray();
            archetype.Ancillary = ancillary.ToArray();
        }
    }

    internal void MatchEnhancementIDs()
    {
        for (var index1 = 0; index1 < _database.Power.Length; ++index1)
        {
            var enhancementClasses = new List<int>();
            for (var index2 = 0; index2 < _database.Power[index1].BoostsAllowed.Length; ++index2)
            {
                var index3 = EnhancementClassIdFromName(_database.Power[index1].BoostsAllowed[index2]);
                if (index3 > -1)
                {
                    enhancementClasses.Add(_database.EnhancementClasses[index3].ID);
                }
            }

            if (_database.Power[index1].Enhancements == null)
            {
                _database.Power[index1].Enhancements = enhancementClasses.ToArray();
            }
        }

        foreach (var enhancementSet in _database.EnhancementSets)
        {
            enhancementSet.Enhancements = Array.Empty<int>();
        }

        var mismatchNames = new List<string>();
        for (var index1 = 0; index1 < _database.Enhancements.Length; ++index1)
        {
            var enhancement = _database.Enhancements[index1];
            if (enhancement.TypeID != Enums.eType.SetO || string.IsNullOrEmpty(enhancement.UIDSet))
            {
                continue;
            }

            var index2 = NidFromUidIoSet(enhancement.UIDSet);
            if (index2 > -1)
            {
                enhancement.nIDSet = index2;
                var set = _database.EnhancementSets[index2];
                var members = set.Enhancements;
                Array.Resize(ref members, members.Length + 1);
                members[^1] = index1;
                set.Enhancements = members;
            }
            else
            {
                mismatchNames.Add($"{enhancement.UIDSet} ({enhancement.Name})");
            }
        }

        if (mismatchNames.Count > 0)
            throw new InvalidDataException(
                "Enhancements reference missing invention sets: " +
                string.Join(", ", mismatchNames.Take(10)) +
                (mismatchNames.Count > 10 ? $"; and {mismatchNames.Count - 10} more." : "."));
    }

    internal void MatchSummonIDs()
    {
        SummonedEntity.MatchSummonIDs(_database, NidFromUidClass, NidFromUidPowerset, NidFromUidPower);
    }

    private int NidFromUidClass(string uidClass)
    {
        return string.IsNullOrEmpty(uidClass)
            ? -1
            : _database.Classes.TryFindIndex(cls =>
                string.Equals(uidClass, cls.ClassName, StringComparison.OrdinalIgnoreCase));
    }

    private int NidFromUidPowerset(string uidPowerset)
    {
        var nameParts = uidPowerset.Split('.');
        if (nameParts.Length < 2)
        {
            return -1;
        }

        if (nameParts.Length > 2)
        {
            uidPowerset = $"{nameParts[0]}.{nameParts[1]}";
        }

        if (!_database.PowersetGroups.TryGetValue(nameParts[0], out var group))
        {
            return -1;
        }

        return group.Powersets.TryGetValue(uidPowerset, out var powerset) ? powerset.nID : -1;
    }

    private int NidFromUidPower(string name)
    {
        var normalizedName = _normalizePowerName(name);
        return string.IsNullOrWhiteSpace(normalizedName)
            ? -1
            : _database.Power.TryFindIndex(power =>
                string.Equals(power?.FullName, normalizedName, StringComparison.OrdinalIgnoreCase));
    }

    private int NidFromUidEntity(string uidEntity)
    {
        return _database.Entities.TryFindIndex(entity =>
            string.Equals(entity.UID, uidEntity, StringComparison.OrdinalIgnoreCase));
    }

    private int NidFromUidIoSet(string uidSet)
    {
        for (var index = 0; index < _database.EnhancementSets.Count; ++index)
        {
            if (string.Equals(_database.EnhancementSets[index].Uid, uidSet, StringComparison.OrdinalIgnoreCase))
            {
                return index;
            }
        }

        return -1;
    }

    private int EnhancementClassIdFromName(string name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return -1;
        }

        for (var index = 0; index < _database.EnhancementClasses.Length; ++index)
        {
            if (string.Equals(_database.EnhancementClasses[index].ClassID, name,
                    StringComparison.OrdinalIgnoreCase))
            {
                return index;
            }
        }

        return -1;
    }
}
