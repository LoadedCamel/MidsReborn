using System.Collections.Generic;
using System.Linq;
using Mids_Reborn.Core.Base.Master_Classes;

namespace Mids_Reborn.Core
{
    public class EnhancementSetCollection : List<EnhancementSet>
    {
        public int GetSetBonusEnhCount(int sidx, int bonus)
        {
            return sidx >= 0 && sidx <= Count
                ? string.IsNullOrEmpty(this[sidx].GetEffectString(bonus, false, true))
                    ? string.IsNullOrEmpty(this[sidx].GetEffectString(bonus, true, true)) ? 0 : 1
                    : this[sidx].Bonus[bonus].Slotted
                : 0;
        }

        public static string GetSetInfoLongRTF(int iSet, int enhCount = -1)
        {
            var enhancementSets = DatabaseAPI.Database.EnhancementSets;
            if ((iSet < 0) | (iSet > enhancementSets.Count - 1)) return "";
            var set = enhancementSets[iSet];
            var bonuses = set.Bonus;

            var str3 = ((set.LevelMin == set.LevelMax)
                ? RTF.Bold(RTF.Underline(
                    $"{set.DisplayName} ({set.LevelMin + 1}): "))
                : RTF.Bold(RTF.Underline(
                    $"{set.DisplayName} ({set.LevelMin + 1}-{set.LevelMax + 1}): ")));
            str3 = $"{RTF.Color(RTF.ElementID.Invention)}{str3}{RTF.Color(RTF.ElementID.Text)}";
            for (var index = 0; index < bonuses.Length; ++index)
            {
                var pvMode = set.GetEffectiveBonusPvMode(index, false);
                var effectString = set.GetEffectString(index, false);
                if (string.IsNullOrEmpty(effectString))
                    continue;
                if (pvMode == Enums.ePvX.PvP)
                    effectString += " (PvP)";

                var fxColor = ((enhCount >= bonuses[index].Slotted) &
                    set.BonusAppliesInContext(index, false, MidsContext.Config.Inc.DisablePvE))
                     ? RTF.ElementID.Invention
                     : RTF.ElementID.Faded;

                str3 += $"{RTF.Crlf()}{RTF.Bold(RTF.Color(RTF.ElementID.Text))}  {bonuses[index].Slotted} Slotted: {RTF.Color(fxColor)}{effectString}{RTF.Color(RTF.ElementID.Text)}";
            }

            var projection = DatabaseAPI.GetEnhancementSetProjection(iSet);
            var renderedSpecialRawMembers = new HashSet<int>();
            for (var pieceIndex = 0; pieceIndex < projection.VisiblePieces.Count; pieceIndex++)
            {
                var specialRawMemberPosition = DatabaseAPI.GetSpecialRawMemberPositionForSetPiece(iSet, pieceIndex);
                if (specialRawMemberPosition < 0 || !renderedSpecialRawMembers.Add(specialRawMemberPosition))
                {
                    continue;
                }

                var effectString = set.GetEffectString(specialRawMemberPosition, true);
                if (string.IsNullOrEmpty(effectString))
                {
                    continue;
                }

                var enhancementId = set.Enhancements.ElementAtOrDefault(specialRawMemberPosition);
                var enhancementName = enhancementId >= 0 && enhancementId < DatabaseAPI.Database.Enhancements.Length
                    ? DatabaseAPI.Database.Enhancements[enhancementId].Name
                    : projection.VisiblePieces[pieceIndex].DisplayLabel;

                str3 += $"{RTF.Crlf()}{RTF.Color(RTF.ElementID.Enhancement)}{RTF.Bold($"  {enhancementName}: ")}{RTF.Color(RTF.ElementID.Faded)}{effectString}{RTF.Color(RTF.ElementID.Text)}";
            }

            return str3;
        }
    }
}
