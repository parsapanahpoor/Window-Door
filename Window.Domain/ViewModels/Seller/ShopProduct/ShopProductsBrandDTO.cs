using Window.Domain.Entities.Brand;

namespace Window.Domain.ViewModels.Seller.ShopProduct;

public record ShopProductsBrandDTO
{
    #region properties

    public BrandGroup Group { get; set; }

    public List<MainBrand> MainBrands { get; set; }

    #endregion
}
