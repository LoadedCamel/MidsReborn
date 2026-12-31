using System.Drawing;
using System.Windows.Forms;
using Mids_Reborn.Core;
using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.UI.Forms.Controls;

namespace Mids_Reborn
{
    public static class BuildSalvageSummary
    {
        private static readonly Color ColorNormalText = Color.WhiteSmoke;
        private static readonly Color ColorFullBuild = Color.FromArgb(0, 255, 128);

        public static int EnhObtained { get; private set; }
        public static int EnhCatalysts { get; private set; }
        public static int EnhBoosters { get; private set; }
        public static int TotalEnhancements { get; private set; }

        internal static int GetBaseCraftedEnhancement(I9Slot slot)
        {
            if (slot.Enh < 0 || slot.Enh >= DatabaseAPI.Database.Enhancements.Length) return -1;
            var enhancement = DatabaseAPI.Database.Enhancements[slot.Enh];
            if (DatabaseAPI.CanSetEnhancementLevel(slot.Enh)) return slot.Enh;
            if (DatabaseAPI.GetSetVariantKind(slot.Enh) != SetVariantKind.Attuned ||
                !DatabaseAPI.TryGetSetPieceIndexForEnhancement(slot.Enh, out var setId, out var piece)) return -1;
            var crafted = DatabaseAPI.ResolveEnhancementVariantForSetPiece(setId, piece, SetVariantKind.Crafted);
            return crafted >= 0 && DatabaseAPI.CanSetEnhancementLevel(crafted) &&
                   DatabaseAPI.EnhCanReceiveCatalyst(crafted) ? crafted : -1;
        }

        internal static string[] GetAcquisitionRoutes(I9Slot slot)
        {
            if (slot.Enh < 0 || slot.Enh >= DatabaseAPI.Database.Enhancements.Length) return [];
            if (DatabaseAPI.CanSetEnhancementLevel(slot.Enh)) return ["craft", "buy"];
            return GetBaseCraftedEnhancement(slot) >= 0 ? ["buy", "craft-attune"] : ["buy"];
        }

        internal static string GetAcquisitionRoute(I9Slot slot) =>
            string.IsNullOrEmpty(slot.AcquisitionRoute)
                ? GetAcquisitionRoutes(slot).FirstOrDefault() ?? ""
                : slot.AcquisitionRoute;

        internal static string RouteLabel(string route, I9Slot slot) => route switch
        {
            "craft" => "Craft",
            "craft-attune" => "Craft + attune",
            "buy" => DatabaseAPI.IsAttunedSetVariant(slot.Enh) ? "Buy Attuned" : "Obtain finished item",
            _ => "Unavailable saved route"
        };

        internal static Recipe? GetAcquisitionRecipe(I9Slot slot)
        {
            var id = GetBaseCraftedEnhancement(slot);
            if (id < 0) return null;
            var index = DatabaseAPI.Database.Enhancements[id].RecipeIDX;
            return index >= 0 && index < DatabaseAPI.Database.Recipes.Length
                ? DatabaseAPI.Database.Recipes[index] : null;
        }

        internal static int[] GetAcquisitionRecipeLevels(I9Slot slot) =>
            GetAcquisitionRecipe(slot)?.Item?.Where(entry => entry != null)
                .Select(entry => entry.Level).Distinct().Order().ToArray() ?? [];

        internal static int GetAcquisitionRecipeLevel(I9Slot slot) =>
            GetAcquisitionRoute(slot) == "craft-attune"
                ? slot.AcquisitionRecipeLevel ?? GetAcquisitionRecipeLevels(slot).FirstOrDefault(-1)
                : slot.IOLevel;

        internal static int GetBoosters(I9Slot slot) => DatabaseAPI.CanBoostEnhancement(slot.Enh)
            ? Math.Clamp((int)slot.RelativeLevel - (int)Enums.eEnhRelative.Even, 0, 5) : 0;

        // One requirements projection for detail, aggregate, clipboard and in-game output.
        // Keys are record identities, never displayed labels. A null fee is unknown, not zero.
        internal static List<(string Key, string Item, string Kind, int Quantity, long? Fee)>
            GetAcquisitionRequirements(I9Slot slot, out List<string> warnings)
        {
            warnings = [];
            var rows = new List<(string Key, string Item, string Kind, int Quantity, long? Fee)>();
            if (slot.Enh < 0 || slot.Enh >= DatabaseAPI.Database.Enhancements.Length) return rows;
            var enhancement = DatabaseAPI.Database.Enhancements[slot.Enh];
            var name = DatabaseAPI.GetEnhancementDisplayName(slot);
            var route = GetAcquisitionRoute(slot);
            if (!GetAcquisitionRoutes(slot).Contains(route))
            {
                warnings.Add($"{name}: saved acquisition route is unavailable in this database. Choose a supported route.");
                return rows;
            }
            if (route == "buy")
            {
                var variant = DatabaseAPI.GetSetVariantKind(slot.Enh);
                var attuned = DatabaseAPI.IsAttunedSetVariant(slot.Enh);
                var detail = attuned ? variant == SetVariantKind.SuperiorAttuned ? "Superior Attuned" : "Attuned" :
                    DatabaseAPI.CanSetEnhancementLevel(slot.Enh) ? $"Level {slot.IOLevel + 1}{(GetBoosters(slot) > 0 ? $" +{GetBoosters(slot)}" : "")}" :
                    $"{slot.Grade} • Relative level {(int)slot.RelativeLevel - (int)Enums.eEnhRelative.Even:+0;-0;0}";
                rows.Add((attuned ? $"enh:{enhancement.UID}" : $"enh:{enhancement.UID}:{slot.IOLevel}:{slot.RelativeLevel}:{slot.Grade}",
                    $"{name} — {detail}", "Finished item", 1, null));
                return rows;
            }
            if (route == "craft-attune") rows.Add(("catalyst:attune", "Enhancement Catalyst — attunement", "After crafting", 1, null));
            else if (GetBoosters(slot) > 0) rows.Add(("booster", "Enhancement Booster", "After crafting", GetBoosters(slot), null));
            var recipe = GetAcquisitionRecipe(slot);
            var level = GetAcquisitionRecipeLevel(slot);
            var entry = recipe?.Item?.FirstOrDefault(item => item != null && item.Level == level);
            if (entry == null)
            {
                warnings.Add($"{name}: recipe data for the selected level is unavailable. Requirements are incomplete.");
                return rows;
            }
            rows.Insert(0, ($"recipe:{recipe!.InternalName}:{level}", $"{name} (base recipe level {level + 1})", "Recipe", 1, null));
            rows.Add(($"fee:{recipe.InternalName}:{level}", "Crafting fee", "Crafting fee", 1,
                entry.CraftCost >= 0 ? entry.CraftCost : null));
            if (entry.CraftCost < 0) warnings.Add($"{name}: crafting fee unavailable.");
            for (var i = 0; i < entry.Count.Length; i++)
            {
                if (entry.Count[i] <= 0) continue;
                var index = i < entry.SalvageIdx.Length ? entry.SalvageIdx[i] : -1;
                var materialName = i < entry.Salvage.Length ? entry.Salvage[i] : string.Empty;
                if (!string.IsNullOrWhiteSpace(materialName) &&
                    (index < 0 || index >= DatabaseAPI.Database.Salvage.Length ||
                     !string.Equals(DatabaseAPI.Database.Salvage[index].InternalName, materialName, StringComparison.OrdinalIgnoreCase)))
                    index = Array.FindIndex(DatabaseAPI.Database.Salvage,
                        material => string.Equals(material.InternalName, materialName, StringComparison.OrdinalIgnoreCase));
                if (index < 0 || index >= DatabaseAPI.Database.Salvage.Length)
                {
                    warnings.Add($"{name}: a required salvage record is unavailable (quantity {entry.Count[i]}).");
                    continue;
                }
                var material = DatabaseAPI.Database.Salvage[index];
                rows.Add(($"salvage:{index}", material.ExternalName, "Salvage", entry.Count[i], null));
            }
            return rows;
        }

        internal static (int Obtained, int Total) GetFinishedProgress()
        {
            var slots = MidsContext.Character?.CurrentBuild?.Powers.Where(power => power != null)
                .SelectMany(power => power.Slots).Select(slot => slot.Enhancement)
                .Where(slot => slot.Enh >= 0 && slot.Enh < DatabaseAPI.Database.Enhancements.Length).ToArray() ?? [];
            TotalEnhancements = slots.Length;
            EnhObtained = slots.Count(slot => slot.Obtained);
            return (EnhObtained, TotalEnhancements);
        }

        private static void CalcAll()
        {
            TotalEnhancements = 0;
            EnhObtained = 0;
            EnhCatalysts = 0;
            EnhBoosters = 0;

            if (MidsContext.Character.CurrentBuild?.Powers == null)
            {
                return;
            }

            foreach (var pe in MidsContext.Character.CurrentBuild.Powers)
            {
                if (pe == null)
                {
                    continue;
                }

                for (var j = 0; j < pe.Slots.Length; j++)
                {
                    var enhIdx = pe.Slots[j].Enhancement.Enh;

                    if (enhIdx > -1)
                    {
                        TotalEnhancements++;
                    }
                    if (pe.Slots[j].Enhancement.Obtained & enhIdx > -1)
                    {
                        EnhObtained++;
                    }

                    if (enhIdx == -1)
                    {
                        continue;
                    }

                    var enhName = Database.Instance.Enhancements[enhIdx].UID;
                    if (DatabaseAPI.EnhHasCatalyst(enhName) && DatabaseAPI.EnhIsSuperior(enhIdx)) EnhCatalysts++;

                    var relativeLevel = pe.Slots[j].Enhancement.RelativeLevel;
                    if (DatabaseAPI.EnhIsIO(enhIdx))
                    {
                        EnhBoosters += relativeLevel switch
                        {
                            Enums.eEnhRelative.PlusOne => 1,
                            Enums.eEnhRelative.PlusTwo => 2,
                            Enums.eEnhRelative.PlusThree => 3,
                            Enums.eEnhRelative.PlusFour => 4,
                            Enums.eEnhRelative.PlusFive => 5,
                            _ => 0
                        };
                    }
                }
            }
        }

        public static void CalcTotalEnhancements()
        {
            TotalEnhancements = 0;
            foreach (var p in MidsContext.Character.CurrentBuild.Powers)
            {
                for (var j = 0; j < p.Slots.Length; j++)
                {
                    if (p.Slots[j].Enhancement.Enh > -1)
                    {
                        TotalEnhancements++;
                    }
                }
            }
        }

        private static void CalcEnhObtained()
        {
            EnhObtained = 0;
            if (MidsContext.Character.CurrentBuild == null) return;
            foreach (var p in MidsContext.Character.CurrentBuild.Powers)
            {
                for (var j = 0; j < p?.Slots.Length; j++)
                {
                    if (p.Slots[j].Enhancement.Obtained & p.Slots[j].Enhancement.Enh > -1)
                    {
                        EnhObtained++;
                    }
                }
            }
        }

        public static void CalcEnhCatalysts()
        {
            EnhCatalysts = 0;
            foreach (var p in MidsContext.Character.CurrentBuild.Powers)
            {
                for (var j = 0; j < p?.Slots.Length; j++)
                {
                    var enhIdx = p.Slots[j].Enhancement.Enh;
                    if (enhIdx == -1) continue;
                    var enhName = Database.Instance.Enhancements[enhIdx].UID;

                    if (DatabaseAPI.EnhHasCatalyst(enhName) && DatabaseAPI.EnhIsSuperior(enhIdx)) EnhCatalysts++;
                }
            }
        }

        public static void CalcEnhBoosters()
        {
            EnhBoosters = 0;
            foreach (var p in MidsContext.Character.CurrentBuild.Powers)
            {
                for (var j = 0; j < p.Slots.Length; j++)
                {
                    var enhIdx = p.Slots[j].Enhancement.Enh;
                    if (enhIdx == -1) continue;
                    if (!DatabaseAPI.EnhIsIO(enhIdx)) continue;

                    var relativeLevel = p.Slots[j].Enhancement.RelativeLevel;
                    EnhBoosters += relativeLevel switch
                    {
                        Enums.eEnhRelative.PlusOne => 1,
                        Enums.eEnhRelative.PlusTwo => 2,
                        Enums.eEnhRelative.PlusThree => 3,
                        Enums.eEnhRelative.PlusFour => 4,
                        Enums.eEnhRelative.PlusFive => 5,
                        _ => 0
                    };
                }
            }
        }

        public static void UpdateAllSalvage(Label lblEnhObtained, Label lblCatalysts, Label lblBoosters)
        {
            CalcAll();
            lblEnhObtained.ForeColor = EnhObtained == TotalEnhancements & TotalEnhancements > 0
                ? ColorFullBuild
                : ColorNormalText;
            lblEnhObtained.Text = $@"Obtained: {EnhObtained}/{TotalEnhancements}";
            lblCatalysts.Text = EnhCatalysts == 0
                ? "--"
                : $"x{EnhCatalysts}";
            lblBoosters.Text = EnhBoosters == 0
                ? "--"
                : $"x{EnhBoosters}";
        }

        public static void UpdateAllSalvage(Control? control, bool useNegativeCount = false)
        {
            CalcAll();
            switch (control)
            {
                case EnhCheckMode mode:
                    mode.EnhObtainedColor = EnhObtained == TotalEnhancements & TotalEnhancements > 0
                        ? ColorFullBuild
                        : ColorNormalText;
                    mode.EnhObtained = useNegativeCount
                        ? EnhObtained == TotalEnhancements & TotalEnhancements > 0
                            ? "Complete"
                            : $"{TotalEnhancements - EnhObtained} to go"
                        : $@"Obtained: {EnhObtained}/{TotalEnhancements}";
                    mode.Catalyst = EnhCatalysts == 0
                        ? "--"
                        : $"x{EnhCatalysts}";
                    mode.Boosters = EnhBoosters == 0
                        ? "--"
                        : $"x{EnhBoosters}";
                    break;
            }
        }

        public static void UpdateEnhObtained(Label lblEnhObtained, bool useNegativeCount = false)
        {
            CalcEnhObtained();
            lblEnhObtained.ForeColor = EnhObtained == TotalEnhancements & TotalEnhancements > 0
                ? ColorFullBuild
                : ColorNormalText;
            lblEnhObtained.Text = useNegativeCount
                ? EnhObtained == TotalEnhancements & TotalEnhancements > 0
                    ? "Complete"
                    : $"{TotalEnhancements - EnhObtained} to go"
                : $@"Obtained: {EnhObtained}/{TotalEnhancements}";
        }

        public static void UpdateEnhObtained(Control? control, bool useNegativeCount = false)
        {
            CalcEnhObtained();
            switch (control)
            {
                case EnhCheckMode mode:
                    mode.EnhObtainedColor = EnhObtained == TotalEnhancements & TotalEnhancements > 0
                        ? ColorFullBuild
                        : ColorNormalText;
                    mode.EnhObtained = useNegativeCount
                        ? EnhObtained == TotalEnhancements & TotalEnhancements > 0
                            ? "Complete"
                            : $"{TotalEnhancements - EnhObtained} to go"
                        : $@"Obtained: {EnhObtained}/{TotalEnhancements}";
                    break;
            }
        }
    }
}
