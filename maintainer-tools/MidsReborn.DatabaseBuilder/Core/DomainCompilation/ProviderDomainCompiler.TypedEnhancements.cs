using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.DatabaseSessions;
using Mids_Reborn.Core.Utils;
using MidsReborn.Data;

using Mids_Reborn.Core;
using Mids_Reborn.Core.Omni;

namespace MidsReborn.DatabaseBuilder.Core.DomainCompilation;

internal sealed partial class ProviderDomainCompiler
{
    private static int CompileTypedEnhancementCatalog(
        Database database,
        EnhancementCatalogSection catalog,
        IReadOnlyCollection<PackageRecord> records,
        HistoricalDatabaseEpoch? homecomingSeed,
        Database? previousCatalog,
        int previousHighWater,
        CancellationToken cancellationToken)
    {
        if (catalog.ContractVersion != EnhancementCatalogSection.CurrentContractVersion)
            throw new InvalidDataException($"Enhancement catalog contract {catalog.ContractVersion} is not supported.");

        CompileTypedCraftingData(database, records);

        database.EnhancementClasses = catalog.Classes.OrderBy(item => item.Order).Select((item, index) => new Enums.sEnhClass
        {
            ID = index + 1,
            Name = item.InternalName,
            ShortName = item.ShortName,
            ClassID = item.Key,
            Desc = item.Description
        }).ToArray();
        var classIndexes = catalog.Classes.OrderBy(item => item.Order)
            .Select((item, index) => (item.Key, index)).ToDictionary(item => item.Key, item => item.index, DataKeyComparer.Instance);

        database.SetTypes = catalog.SetTypes.OrderBy(item => item.Order).Select((item, index) => new TypeGrade
        {
            Index = index,
            Name = item.Name,
            ShortName = item.ShortName,
            Description = item.Description
        }).ToList();
        database.SetTypeStringLong = database.SetTypes.Select(item => item.Name).ToArray();
        database.SetTypeStringShort = database.SetTypes.Select(item => item.ShortName).ToArray();
        var setTypeIndexes = catalog.SetTypes.OrderBy(item => item.Order)
            .Select((item, index) => (item.Key, index)).ToDictionary(item => item.Key, item => item.index, DataKeyComparer.Instance);

        // Powers are compiled before the typed enhancement catalog. Their
        // SetTypes values therefore refer to the provisional taxonomy that
        // existed while powers were being materialized. Rebuild those
        // session-local indexes now that the authoritative typed taxonomy is
        // installed. Keeping the old numeric values can make an otherwise
        // valid set enhancement appear illegal and causes build validation to
        // remove it while loading a character build.
        RebuildPowerSetTypeLegality(database);

        var powerLookup = BuildPowerLookup(database);
        var enhancements = new List<IEnhancement>(catalog.Enhancements.Count);
        var enhancementIndexes = new Dictionary<string, int>(DataKeyComparer.Instance);
        foreach (var source in catalog.Enhancements.OrderBy(item => item.Key, DataKeyComparer.Instance))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var effects = source.Effects.Select(effect =>
            {
                var enhance = (Enums.eEnhance)effect.Attribute;
                var schedule = effect.Schedule == EnhancementSchedule.None
                    ? Enhancement.GetSchedule(
                        enhance,
                        enhance == Enums.eEnhance.Mez ? effect.SubAttribute : -1)
                    : (Enums.eSchedule)effect.Schedule;
                return new Enums.sEffect
                {
                    Mode = Enums.eEffMode.Enhancement,
                    BuffMode = (Enums.eBuffDebuff)effect.BuffMode,
                    Enhance = new Enums.sTwinID { ID = (int)effect.Attribute, SubID = effect.SubAttribute },
                    Schedule = schedule,
                    Multiplier = (float)effect.Multiplier
                };
            }).ToList();

            var powerIdentity = StableIdentity(source.BoostPowerKey);
            if (!powerLookup.TryGetValue(powerIdentity, out var boostPower))
                throw new InvalidDataException($"Enhancement '{source.Key}' references missing Boost power '{source.BoostPowerKey}'.");

            foreach (var fx in boostPower.Power.Effects.Where(effect => effect != null &&
                         !effect.isEnhancementEffect &&
                         !IsBoostScheduleEffect(effect)))
            {
                effects.Add(new Enums.sEffect
                {
                    Mode = source.IsProc ? Enums.eEffMode.PowerProc : Enums.eEffMode.FX,
                    BuffMode = (Enums.eBuffDebuff)source.BuffMode,
                    Enhance = new Enums.sTwinID { ID = (int)EnhancementAttribute.None, SubID = -1 },
                    Schedule = Enums.eSchedule.None,
                    Multiplier = 1f,
                    FX = (IEffect)fx.Clone()
                });
            }

            var enhancement = new Enhancement
            {
                StaticIndex = enhancements.Count,
                UID = source.Uid,
                Name = source.Name,
                ShortName = source.ShortName,
                Desc = source.Description,
                Image = source.Icon,
                TypeID = (Enums.eType)source.Kind,
                SubTypeID = source.Kind == EnhancementRuntimeKind.SpecialOrigin
                    ? ProviderEnhancementTaxonomyCompiler.ResolveSpecialTypeIndex(database, source.SpecialSubtypeCode)
                    : 0,
                ClassID = source.ClassKeys.Select(key => classIndexes.TryGetValue(key, out var value)
                    ? value
                    : throw new InvalidDataException($"Enhancement '{source.Key}' references unknown class '{key}'.")).ToArray(),
                nIDSet = -1,
                UIDSet = string.Empty,
                EffectChance = 1f,
                LevelMin = source.LevelMin,
                LevelMax = source.LevelMax,
                Unique = source.Unique,
                MutExID = (Enums.eEnhMutex)source.Mutex,
                BuffMode = (Enums.eBuffDebuff)source.BuffMode,
                Effect = effects.ToArray(),
                RecipeName = source.RecipeName,
                RecipeIDX = FindRecipeIndex(database, source.RecipeName),
                Superior = source.Superior,
                IsProc = source.IsProc,
                IsScalable = source.Attuned || source.Superior
            };
            ((IEnhancement)enhancement).SetPower(boostPower.Power);
            enhancementIndexes[source.Key] = enhancements.Count;
            enhancements.Add(enhancement);
        }
        var highWater = 0;
        if (previousCatalog is not null)
        {
            var previous = previousCatalog.Enhancements
                .Where(enhancement => enhancement is not null && !string.IsNullOrWhiteSpace(enhancement.UID))
                .ToDictionary(enhancement => enhancement.UID, enhancement => enhancement,
                    StringComparer.OrdinalIgnoreCase);
            highWater = Math.Max(previousHighWater,
                previous.Values.Select(enhancement => enhancement.StaticIndex).DefaultIfEmpty(0).Max());
            var assigned = new HashSet<int>();
            foreach (var enhancement in enhancements)
            {
                enhancement.StaticIndex = previous.TryGetValue(enhancement.UID, out var old)
                    ? old.StaticIndex
                    : ++highWater;
                if (enhancement.StaticIndex < 0 || !assigned.Add(enhancement.StaticIndex))
                    throw new InvalidDataException($"Current enhancement '{enhancement.UID}' has a duplicate or invalid static index.");
            }
        }
        else if (homecomingSeed is not null)
        {
            var historical = UnambiguousHistoricalIndexes(homecomingSeed.Enhancements);
            var newContent = LoadHomecomingNewContentIndexes(homecomingSeed, "enhancements");
            highWater = Math.Max(homecomingSeed.Enhancements.Max(enhancement => enhancement.StaticIndex),
                newContent.Values.DefaultIfEmpty(0).Max());
            var assigned = new HashSet<int>();
            foreach (var enhancement in enhancements)
            {
                var index = historical.TryGetValue(enhancement.UID, out var oldIndex)
                    ? oldIndex
                    : newContent.TryGetValue(enhancement.UID, out var registeredIndex)
                        ? registeredIndex
                        : throw new InvalidDataException(
                            $"Homecoming enhancement '{enhancement.UID}' has no reviewed new-content static index. Add it to the pinned index registry before building an official database.");
                if (!assigned.Add(index))
                    throw new InvalidDataException($"Homecoming enhancement static index {index} is assigned more than once.");
                enhancement.StaticIndex = index;
            }
        }
        else
        {
            highWater = Math.Max(0, enhancements.Count - 1);
        }
        database.Enhancements = enhancements.ToArray();

        var sets = new EnhancementSetCollection();
        foreach (var source in catalog.Sets.OrderBy(item => item.Key, DataKeyComparer.Instance))
        {
            if (!setTypeIndexes.TryGetValue(source.SetTypeKey, out var setType))
                throw new InvalidDataException($"Enhancement set '{source.Key}' references unknown set type '{source.SetTypeKey}'.");
            var memberIndexes = source.MemberKeys.Select(key => enhancementIndexes.TryGetValue(key, out var index)
                ? index
                : throw new InvalidDataException($"Enhancement set '{source.Key}' references missing member '{key}'.")).ToArray();
            var set = new EnhancementSet
            {
                Uid = source.Uid,
                DisplayName = source.DisplayName,
                ShortName = source.ShortName,
                Desc = source.Description,
                Image = source.Icon,
                SetType = setType,
                LevelMin = source.LevelMin,
                LevelMax = source.LevelMax,
                Enhancements = memberIndexes,
                Bonus = source.Bonuses.Select(bonus => CompileBonus(bonus, powerLookup, memberIndexes, enhancementIndexes)).ToArray(),
                SpecialBonus = CompileMemberSpecialBonuses(source, powerLookup, memberIndexes, enhancementIndexes)
            };
            var setIndex = sets.Count;
            foreach (var memberIndex in memberIndexes)
            {
                database.Enhancements[memberIndex].nIDSet = setIndex;
                database.Enhancements[memberIndex].UIDSet = set.Uid;
            }
            sets.Add(set);
        }
        database.EnhancementSets = sets;

        RestoreClassicEnhancementMetadata(database, catalog, records);

        // Power boost legality is stored by stable provider class labels. It
        // can only be translated to Mids' numerical IDs after this catalog's
        // stable class taxonomy exists.
        var powerDefinitions = records
            .Where(record => record.Kind == RecordKind.Power)
            .Select(DeserializeRecord<OmniPowerDefinition>)
            .Where(source => source != null)
            .Cast<OmniPowerDefinition>()
            .ToArray();
        var applyResult = new ProviderCompilationDiagnostics();
        RebuildScopedPowerEnhancementLegality(database, powerDefinitions, applyResult);
        RepairImportedBoostAndSetBonusPowerEnhancementLegality(database, powerDefinitions, applyResult);
        if (applyResult.ScopedPowerEnhancementLegalityUnresolvedAfterRebuild > 0)
        {
            throw new InvalidDataException(
                $"Power enhancement legality has {applyResult.ScopedPowerEnhancementLegalityUnresolvedAfterRebuild:N0} unresolved mapping(s): " +
                string.Join("; ", applyResult.ScopedPowerEnhancementLegalityDetails.Take(20)));
        }
        return highWater;
    }

    private static void RestoreClassicEnhancementMetadata(
        Database database,
        EnhancementCatalogSection catalog,
        IReadOnlyCollection<PackageRecord> records)
    {
        var metadata = database.EnhancementImportMetadata;
        metadata.ClassicEnhancementCanonicalBySourceKey.Clear();
        metadata.ClassicEnhancementCanonicalByName.Clear();
        metadata.ClassicEnhancementFoldKeys.Clear();
        metadata.ClassicEnhancementSourcesByName.Clear();
        metadata.ClassicEnhancementSourceNamesByCanonicalName.Clear();
        var enhancementRecords = records
            .Where(record => record.Kind == RecordKind.Enhancement)
            .ToDictionary(record => record.Key, DataKeyComparer.Instance);
        foreach (var group in catalog.ClassicVariantGroups)
        {
            var canonical = catalog.Enhancements.First(item => DataKeyComparer.Instance.Equals(item.Key, group.CanonicalEnhancementKey));
            var hydratedNames = new List<string>(group.SourceEnhancementKeys.Count);
            foreach (var sourceKey in group.SourceEnhancementKeys)
            {
                if (!enhancementRecords.TryGetValue(sourceKey, out var sourceRecord))
                {
                    throw new InvalidDataException(
                        $"Classic enhancement group '{group.CanonicalEnhancementKey}' references missing source '{sourceKey}'.");
                }

                var definition = DeserializeRecord<OmniEnhancementDefinition>(sourceRecord);
                if (definition == null || string.IsNullOrWhiteSpace(definition.Name) ||
                    string.IsNullOrWhiteSpace(CanonicalizeOmniFullName(definition.PowerFullName)) ||
                    !group.SourceNames.Contains(definition.Name, StringComparer.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException(
                        $"Classic enhancement source '{sourceKey}' does not match the package group's source-name contract.");
                }

                var sourceIdentity = ChooseSourceKey(definition.CanonicalId?.Value, definition.StorageKey, definition.Name);
                metadata.ClassicEnhancementCanonicalBySourceKey[sourceKey] = canonical.Uid;
                metadata.ClassicEnhancementCanonicalByName[definition.Name] = canonical.Uid;
                metadata.ClassicEnhancementFoldKeys[sourceKey] =
                    IsClassicEnhancementVariant(definition.EnhancementType, definition.EnhancementFamily)
                        ? BuildClassicEnhancementFoldKey(definition.Name, definition.PowerFullName)
                        : string.Empty;
                metadata.ClassicEnhancementSourcesByName[definition.Name] =
                    BuildClassicEnhancementSourceVariantMetadata(definition, sourceIdentity);
                hydratedNames.Add(definition.Name);
            }

            metadata.ClassicEnhancementSourceNamesByCanonicalName[canonical.Uid] = hydratedNames
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }

    private static bool IsClassicEnhancementVariant(string enhancementType, string enhancementFamily)
    {
        return (string.Equals(enhancementFamily, "Classic", StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(enhancementFamily)) &&
               (string.Equals(enhancementType, "TR", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(enhancementType, "TO", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(enhancementType, "DO", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(enhancementType, "SO", StringComparison.OrdinalIgnoreCase));
    }

    private static string BuildClassicEnhancementFoldKey(string name, string powerFullName)
    {
        var strippedIdentity = TryStripClassicOriginPrefix(name);
        if (string.IsNullOrWhiteSpace(strippedIdentity))
            strippedIdentity = TryStripClassicOriginPrefix(GetEnhancementUidFromReward(CanonicalizeOmniFullName(powerFullName)));

        strippedIdentity ??= name;
        var identityKey = NormalizeLookupKey(strippedIdentity);
        return string.IsNullOrWhiteSpace(identityKey) ? NormalizeLookupKey(name) : identityKey;
    }

    private static string? TryStripClassicOriginPrefix(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var segments = value.Split('_', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (segments.Length >= 3 &&
            ClassicEnhancementVariantResolver.TryNormalizeOriginToken(segments[0], out _) &&
            ClassicEnhancementVariantResolver.TryNormalizeOriginToken(segments[1], out _) &&
            !string.Equals(segments[0], segments[1], StringComparison.OrdinalIgnoreCase))
            return string.Join("_", segments.Skip(2));

        if (segments.Length >= 2 &&
            (string.Equals(segments[0], "generic", StringComparison.OrdinalIgnoreCase) ||
             ClassicEnhancementVariantResolver.TryNormalizeOriginToken(segments[0], out _)))
            return string.Join("_", segments.Skip(1));

        return null;
    }

    private static string ChooseSourceKey(params string?[] values)
    {
        return values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? string.Empty;
    }

    private static void RebuildPowerSetTypeLegality(Database database)
    {
        var unresolved = new List<string>();

        foreach (var power in database.Power.OfType<Power>())
        {
            var categories = power.AllowedBoostSetCategories;
            if (categories.Count == 0)
            {
                continue;
            }

            var resolved = new List<int>(categories.Count);
            foreach (var category in categories)
            {
                var setTypeIndex = DatabaseAPI.ResolveBoostSetCategoryToSetTypeIndex(database, category);
                if (setTypeIndex < 0)
                {
                    unresolved.Add($"{power.FullName}: {category}");
                    continue;
                }

                if (!resolved.Contains(setTypeIndex))
                {
                    resolved.Add(setTypeIndex);
                }
            }

            power.SetTypes = resolved;
        }

        if (unresolved.Count > 0)
        {
            throw new InvalidDataException(
                $"Power enhancement-set legality has {unresolved.Count:N0} unresolved provider category mapping(s): " +
                string.Join("; ", unresolved.Take(20)));
        }
    }

    private static EnhancementSet.BonusItem CompileBonus(
        EnhancementSetBonusContract source,
        IReadOnlyDictionary<string, (int Index, IPower Power)> powerLookup,
        IReadOnlyList<int> memberIndexes,
        IReadOnlyDictionary<string, int> enhancementIndexes)
    {
        var resolved = source.PowerKeys.Select(key =>
        {
            var identity = StableIdentity(key);
            return powerLookup.TryGetValue(identity, out var power)
                ? (Name: power.Power.FullName, Index: power.Index)
                : throw new InvalidDataException($"Enhancement set bonus references missing power '{key}'.");
        }).ToArray();
        var special = source.Special;
        if (!string.IsNullOrWhiteSpace(source.TargetMemberKey) && enhancementIndexes.TryGetValue(source.TargetMemberKey, out var memberIndex))
            special = Array.IndexOf(memberIndexes.ToArray(), memberIndex);
        return new EnhancementSet.BonusItem
        {
            Slotted = source.Slotted,
            Special = special,
            PvMode = (Enums.ePvX)source.PvMode,
            AltString = source.DisplayText,
            Name = resolved.Select(item => item.Name).ToArray(),
            Index = resolved.Select(item => item.Index).ToArray()
        };
    }

    private static EnhancementSet.BonusItem[] CompileMemberSpecialBonuses(
        EnhancementSetContract source,
        IReadOnlyDictionary<string, (int Index, IPower Power)> powerLookup,
        IReadOnlyList<int> memberIndexes,
        IReadOnlyDictionary<string, int> enhancementIndexes)
    {
        // Mids addresses a member-specific bonus by the raw position of the
        // enhancement in EnhancementSet.Enhancements. The runtime array must
        // therefore have one entry per member, including empty entries. A
        // compact array containing only the bonuses shifts those positions and
        // crashes build calculation for ordinary pieces later in the set.
        var result = new EnhancementSet.BonusItem[memberIndexes.Count];
        for (var index = 0; index < result.Length; index++)
        {
            result[index] = EmptyMemberSpecialBonus();
        }
        var assigned = new bool[result.Length];
        var requirements = new string[result.Length];

        foreach (var bonus in source.SpecialBonuses)
        {
            if (string.IsNullOrWhiteSpace(bonus.TargetMemberKey) ||
                !enhancementIndexes.TryGetValue(bonus.TargetMemberKey, out var targetEnhancementIndex))
            {
                throw new InvalidDataException(
                    $"Enhancement set '{source.Key}' has a member-specific bonus with an unresolved target '{bonus.TargetMemberKey}'.");
            }

            var memberPosition = -1;
            for (var index = 0; index < memberIndexes.Count; index++)
            {
                if (memberIndexes[index] == targetEnhancementIndex)
                {
                    memberPosition = index;
                    break;
                }
            }

            if (memberPosition < 0)
            {
                throw new InvalidDataException(
                    $"Enhancement set '{source.Key}' targets '{bonus.TargetMemberKey}' with a special bonus, but that enhancement is not a member of the set.");
            }

            var compiled = CompileBonus(bonus, powerLookup, memberIndexes, enhancementIndexes);
            compiled.Slotted = 0;
            compiled.Special = -1;
            if (assigned[memberPosition])
            {
                var existing = result[memberPosition];
                if (existing.PvMode != compiled.PvMode ||
                    !string.Equals(requirements[memberPosition], bonus.RawRequirement, StringComparison.Ordinal))
                    throw new InvalidDataException(
                        $"Enhancement set '{source.Key}' gives member '{bonus.TargetMemberKey}' special bonuses with incompatible conditions or PvP modes.");

                var powers = existing.Name.Zip(existing.Index)
                    .Concat(compiled.Name.Zip(compiled.Index))
                    .DistinctBy(item => item.First, StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                compiled.Name = powers.Select(item => item.First).ToArray();
                compiled.Index = powers.Select(item => item.Second).ToArray();
                compiled.AltString = string.Join("; ",
                    new[] { existing.AltString, compiled.AltString }
                        .Where(text => !string.IsNullOrWhiteSpace(text))
                        .Distinct(StringComparer.OrdinalIgnoreCase));
            }
            result[memberPosition] = compiled;
            assigned[memberPosition] = true;
            requirements[memberPosition] = bonus.RawRequirement;
        }

        return result;
    }

    private static EnhancementSet.BonusItem EmptyMemberSpecialBonus()
    {
        return new EnhancementSet.BonusItem
        {
            Slotted = 0,
            Special = -1,
            PvMode = Enums.ePvX.Any,
            AltString = string.Empty,
            Name = Array.Empty<string>(),
            Index = Array.Empty<int>()
        };
    }

    private static void CompileTypedCraftingData(Database database, IReadOnlyCollection<PackageRecord> records)
    {
        // Canonical package compilation starts with an empty database. Recipes and
        // salvage therefore have no prior runtime records to reconcile against;
        // their validated package records own the resulting catalog entries.
        var recipes = new List<Recipe>();
        var salvage = new List<Salvage>();
        foreach (var record in records)
        {
            if (record.Kind == RecordKind.Recipe)
            {
                var source = DeserializeRecord<OmniRecipeDefinition>(record);
                var recipe = source == null ? null : CompileRecipe(source);
                if (recipe == null) throw new InvalidDataException($"Retained recipe '{record.Key}' could not be normalized.");
                recipes.Add(recipe);
            }
            else if (record.Kind == RecordKind.Salvage)
            {
                var source = DeserializeRecord<OmniSalvageDefinition>(record);
                if (source == null || string.IsNullOrWhiteSpace(source.Name)) throw new InvalidDataException($"Retained salvage '{record.Key}' could not be normalized.");
                salvage.Add(new Salvage
                {
                    InternalName = source.Name,
                    ExternalName = source.DisplayName,
                    Rarity = MapRecipeRarity(source.RarityName),
                    Origin = MapSalvageOrigin(source.Workshops)
                });
            }
        }
        database.Recipes = recipes.OrderBy(item => item.InternalName, StringComparer.OrdinalIgnoreCase).ToArray();
        database.Salvage = salvage.OrderBy(item => item.InternalName, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static Recipe? CompileRecipe(OmniRecipeDefinition source)
    {
        if (string.IsNullOrWhiteSpace(source.Name) || string.IsNullOrWhiteSpace(source.EnhancementReward))
            return null;

        var rewardPowerFullName = CanonicalizeOmniFullName(source.EnhancementReward);
        if (string.IsNullOrWhiteSpace(rewardPowerFullName))
            return null;

        var variants = source.LevelVariants.Where(variant => variant != null).ToList();
        if (variants.Count == 0 &&
            (source.Level.HasValue || source.CreationCost.Count > 0 || source.SalvageRequired.Count > 0 ||
             source.BuyFromVendor.HasValue || source.SellToVendor.HasValue))
        {
            variants.Add(new OmniRecipeLevelVariant
            {
                Level = source.Level,
                BuyFromVendor = source.BuyFromVendor,
                SellToVendor = source.SellToVendor,
                CreationCost = source.CreationCost,
                SalvageRequired = source.SalvageRequired
            });
        }

        if (variants.Count == 0)
            return null;

        var entries = variants.Select(variant =>
        {
            var requiredSalvage = variant.SalvageRequired
                .Where(item => !string.IsNullOrWhiteSpace(item.Salvage)).ToArray();
            return new Recipe.RecipeEntry
            {
                Level = Math.Max(1, variant.Level ?? source.Level ?? 1) - 1,
                BuyCost = variant.BuyFromVendor ?? source.BuyFromVendor ?? 0,
                CraftCost = ParseInt(variant.CreationCost.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))),
                BuyCostM = 0,
                CraftCostM = 0,
                Salvage = requiredSalvage.Select(item => item.Salvage).ToArray(),
                Count = requiredSalvage.Select(item => item.Amount).ToArray(),
                SalvageIdx = requiredSalvage.Select(_ => -1).ToArray()
            };
        }).OrderBy(entry => entry.Level).ToArray();

        return new Recipe
        {
            InternalName = source.Name,
            ExternalName = source.DisplayName,
            Enhancement = GetEnhancementUidFromReward(rewardPowerFullName),
            Rarity = MapRecipeRarity(source.RarityName),
            IsVirtual = false,
            IsHidden = false,
            IsGeneric = false,
            Item = entries
        };
    }

    private static int FindRecipeIndex(Database database, string name) => string.IsNullOrWhiteSpace(name)
        ? -1
        : Array.FindIndex(database.Recipes, recipe => recipe.InternalName.Equals(name, StringComparison.OrdinalIgnoreCase) || recipe.Enhancement.Equals(name, StringComparison.OrdinalIgnoreCase));

    private static string StableIdentity(string key) => DataKey.TryParse(key, out var parsed) ? parsed.Identity : key;
}
