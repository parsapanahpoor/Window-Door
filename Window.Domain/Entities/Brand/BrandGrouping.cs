using Window.Domain.Enums.BrandType;

namespace Window.Domain.Entities.Brand;

// Fixed presentation groups derived only from the existing brand flags.
public sealed record BrandGroup(BrandType Type, string Title)
{
    public int Id => (int)Type;
    public bool Contains(MainBrand brand) => Type switch
    {
        BrandType.Alminum => brand.Alominum,
        BrandType.UPVC => brand.UPVC,
        BrandType.Yaragh => brand.Yaragh,
        _ => false
    };
}

public static class BrandGrouping
{
    public static IReadOnlyList<BrandGroup> Groups { get; } = Array.AsReadOnly(new[]
    {
        new BrandGroup(BrandType.Alminum, "آلومینیوم"),
        new BrandGroup(BrandType.UPVC, "UPVC"),
        new BrandGroup(BrandType.Yaragh, "یراق UPVC و آلومینیوم")
    });
}
