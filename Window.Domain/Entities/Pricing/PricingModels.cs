namespace Window.Domain.Entities.Pricing;

public enum SellerPricingMode { Manual = 0, Percentage = 1 }

// Reference and override keys align with the existing product and glass pricing granularity.
public sealed class ReferenceSegmentRate
{
    public ulong MainBrandId { get; set; }
    public ulong SegmentId { get; set; }
    public int Price { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}
public sealed class ReferenceGlassRate
{
    public ulong GlassId { get; set; }
    public int Price { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}
public sealed class SegmentPricingOverride
{
    public ulong UserId { get; set; }
    public ulong MainBrandId { get; set; }
    public ulong SegmentId { get; set; }
    public decimal? SpecialPercentage { get; set; }
    public int? ManualPrice { get; set; }
    public bool UseManual { get; set; }
}
public sealed class GlassPricingOverride
{
    public ulong UserId { get; set; }
    public ulong GlassId { get; set; }
    public decimal? SpecialPercentage { get; set; }
    public int? ManualPrice { get; set; }
    public bool UseManual { get; set; }
}

// All pricing writes increment this single small version row in the same transaction.
// Readers use the revision before/after a batch instead of locking inquiry/tariff rows.
public sealed class PricingRevision
{
    public int Id { get; set; }
    public long Revision { get; set; }
}

public sealed class ReferencePriceChange
{
    public long Id { get; set; }
    public ulong? MainBrandId { get; set; }
    public ulong ItemId { get; set; }
    public int? PreviousPrice { get; set; }
    public int Price { get; set; }
    public ulong? UpdatedByUserId { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}

public enum EffectivePriceSource { Missing, LegacyManual, GlobalPercentage, SpecialPercentage, ManualOverride }
public readonly record struct EffectivePrice(int? Price, EffectivePriceSource Source);
public static class PricingRules
{
    public const decimal MaximumPercentage = 1000m;
    public static bool TryParsePercentage(string? input, out decimal value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(input)) return false;
        var normalized = input.Trim().Select(c => c switch
        {
            >= '\u06F0' and <= '\u06F9' => (char)('0' + c - '\u06F0'),
            >= '\u0660' and <= '\u0669' => (char)('0' + c - '\u0660'),
            '\u066B' => '.',
            _ => c
        }).ToArray();
        return decimal.TryParse(new string(normalized), System.Globalization.NumberStyles.AllowDecimalPoint,
            System.Globalization.CultureInfo.InvariantCulture, out value) && ValidPercentage(value);
    }

    public static bool ValidPercentage(decimal percentage) =>
        percentage >= 0 && percentage <= MaximumPercentage && decimal.Round(percentage, 2) == percentage;

    public static EffectivePrice Calculate(bool percentageMode, int? legacy, int? reference,
        decimal global, decimal? special, bool useManual, int? manual)
    {
        if (!percentageMode)
            return legacy is > 0 ? new(legacy, EffectivePriceSource.LegacyManual) : new(null, EffectivePriceSource.Missing);
        if (useManual)
            return manual is > 0 ? new(manual, EffectivePriceSource.ManualOverride) : new(null, EffectivePriceSource.Missing);
        var markup = special ?? global;
        if (reference is not > 0 || !ValidPercentage(markup)) return new(null, EffectivePriceSource.Missing);
        var value = decimal.Round(reference.Value * (1m + markup / 100m), 0, MidpointRounding.AwayFromZero);
        return value is > 0 and <= int.MaxValue
            ? new((int)value, special.HasValue ? EffectivePriceSource.SpecialPercentage : EffectivePriceSource.GlobalPercentage)
            : new(null, EffectivePriceSource.Missing);
    }
}
