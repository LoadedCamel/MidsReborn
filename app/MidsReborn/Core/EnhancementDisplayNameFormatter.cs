namespace Mids_Reborn.Core;

internal static class EnhancementDisplayNameFormatter
{
    internal static string Format(Enums.eEnhance enhancement)
    {
        return enhancement switch
        {
            Enums.eEnhance.EnduranceDiscount => "Endurance Discount",
            Enums.eEnhance.RechargeTime => "Recharge",
            _ => SplitPascalCase(enhancement.ToString())
        };
    }

    private static string SplitPascalCase(string value)
    {
        return string.Concat(value.Select((character, index) =>
            index > 0 &&
            char.IsUpper(character) &&
            !char.IsUpper(value[index - 1])
                ? $" {character}"
                : character.ToString()));
    }
}
