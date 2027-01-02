#region Usings

using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Window.Application.Extensions;
using Window.Application.Services.Interfaces;
using Window.Application.Services.Services;
using Window.Domain.Entities.Pricing;
using Window.Domain.Enums.SellerType;
using Window.Domain.ViewModels.Seller.Pricing;
using Window.Domain.ViewModels.Seller.Product;
using Window.Web.HttpManager;

namespace Window.Web.Areas.Seller.Controllers;

#endregion

public class ProductController : SellerBaseController
{
    #region Ctor

    private readonly IProductService _productService;
    private readonly PercentagePricingService _pricing;

    public ProductController(IProductService productService, PercentagePricingService pricing)
    {
        _productService = productService;
        _pricing = pricing;
    }

    #endregion

    #region List Of Seller Product

    public async Task<IActionResult> FilterProducts(FilterProductSellerSideViewModel filter)
    {
        filter.UserId = User.GetUserId();
        ViewBag.PricingSettings = await _pricing.GetSettings(User.GetUserId());
        return View(await _productService.FilterProductSellerSideViewModel(filter));
    }

    #endregion

    #region Create Product

    [HttpGet]
    public async Task<IActionResult> CreateProduct()
    {
        ViewBag.Brands = await _productService.LoadBrandsForCreateProductFromSellerSide(User.GetUserId());

        return View();
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateProduct(CreateProductSellerSideViewModel model)
    {
        #region Model State Validation 

        if (!ModelState.IsValid)
        {
            TempData[ErrorMessage] = "اطلاعات وارد شده صحیح نمی باشد .";
            return RedirectToAction("Index" , "Home" , new { area = "Seller"});
        }

        #endregion

        #region Validation For Add New Product

        if (!await _productService.GetSellerTypeForValidAddProductStep2(User.GetUserId() , model.BrandId))
        {
            TempData[ErrorMessage] = "اطلاعات فروشگاه یا برند انتخاب‌شده معتبر نیست.";
            return RedirectToAction(nameof(FilterProducts));
        }

        #endregion

        #region Add Method

        var productId = await _productService.CreateProduct(model, User.GetUserId());

        if (productId == null || productId == 0)
        {
            TempData[ErrorMessage] = "اطلاعات وارد شده صحیح نمی باشد .";
            return RedirectToAction("Index", "Home", new { area = "Seller" });
        }
        else
        {
            TempData[SuccessMessage] = "افزودن محصول با موفقیت انجام شده است . ";
            return RedirectToAction(nameof(FilterProducts));
        }

        #endregion

        ViewBag.Brands = await _productService.LoadBrandsForCreateProductFromSellerSide(User.GetUserId());

        return View(model);
    }

    #endregion

    #region Add Segment Pricing

    [HttpGet]
    public async Task<IActionResult> SegmentPricing(ulong productId)
    {
        #region Fill View Model

        var model = await _productService.FillSegmentPricingViewModel(productId , User.GetUserId());
        if (model == null) return NotFound();

        #endregion

        #region Segment Pricing

        ViewBag.SegmentPRicing = await _productService.FillSegmentPricing(productId , User.GetUserId());
        ViewBag.PercentagePage = await _pricing.GetPage(User.GetUserId(), productId);

        #endregion

        return View(model);
    }

    [HttpPost , ValidateAntiForgeryToken]
    public async Task<IActionResult> AddSegmentPricing(ulong ProductId , ulong SegmentId , int Price)
    {
        if (!ModelState.IsValid || Price <= 0)
        {
            TempData[ErrorMessage] = "قیمت باید عدد صحیح و بیشتر از صفر، به ریال باشد.";
            return RedirectToAction(nameof(SegmentPricing), new { productId = ProductId });
        }

        #region Add Pricing

        var res = await _productService.AddPricingForSegment(ProductId , SegmentId , Price , User.GetUserId());

        if (res)
        {
            TempData[SuccessMessage] = "عملیات با موفقیت انجام شده است .";
            return RedirectToAction(nameof(SegmentPricing) , new { productId = ProductId });
        }

        #endregion

        TempData[ErrorMessage] = "عملیات با شکست روبرو شده است .";
        return RedirectToAction(nameof(SegmentPricing), new { productId = ProductId });
    }

    #endregion

    #region Create Glass Pricing  

    [HttpGet]
    public async Task<IActionResult> CreateGlassPricing()
    {
        #region Fill View Model

        var model = await _productService.FillGlassPricingEntityViewModel(User.GetUserId());
        if (model == null) return NotFound();

        #endregion

        #region Glass Pricing

        ViewBag.GlassPricing = await _productService.FillGlassPricing(User.GetUserId());
        ViewBag.PercentagePage = await _pricing.GetPage(User.GetUserId(), null);

        #endregion

        return View(model);
    }

    [HttpPost , ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateGlassPricing(ulong GlassId , int Price)
    {
        if (!ModelState.IsValid || Price <= 0)
        {
            TempData[ErrorMessage] = "قیمت باید عدد صحیح و بیشتر از صفر، به ریال باشد.";
            return RedirectToAction(nameof(CreateGlassPricing));
        }

        #region Fill View Model

        var model = await _productService.FillGlassPricingEntityViewModel(User.GetUserId());
        if (model == null) return NotFound();

        #endregion

        #region Glass Pricing

        ViewBag.GlassPricing = await _productService.FillGlassPricing(User.GetUserId());

        #endregion

        #region Add Pricing

        var res = await _productService.AddPricingForGlass(GlassId, Price, User.GetUserId());

        if (res)
        {
            TempData[SuccessMessage] = "عملیات با موفقیت انجام شده است .";
            return RedirectToAction(nameof(CreateGlassPricing));
        }

        #endregion

        TempData[ErrorMessage] = "عملیات با شکست روبرو شده است .";
        return RedirectToAction(nameof(CreateGlassPricing));
    }

    #endregion

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SavePricingMode(SellerPricingMode? mode, string? percentage, ulong? productId, bool glassPage = false)
    {
        var parsed = PricingRules.TryParsePercentage(percentage, out var value);
        if (ModelState.IsValid && mode.HasValue && (mode == SellerPricingMode.Manual || parsed) &&
            await _pricing.SaveSettings(User.GetUserId(), mode.Value, parsed ? value : null))
            TempData[SuccessMessage] = "روش قیمت‌گذاری ذخیره شد.";
        else
            TempData[ErrorMessage] = "روش یا درصد نامعتبر است؛ فقط مالک فروشگاه می‌تواند روش را تغییر دهد.";
        return productId.HasValue ? RedirectToAction(nameof(SegmentPricing), new { productId }) :
            glassPage ? RedirectToAction(nameof(CreateGlassPricing)) : RedirectToAction(nameof(FilterProducts));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SavePricingOverride(ulong? productId, ulong itemId, string operation, string? special, int? manual)
    {
        var parsed = PricingRules.TryParsePercentage(special, out var value);
        if (ModelState.IsValid && (operation != "special" || parsed) &&
            await _pricing.SaveOverride(User.GetUserId(), productId, itemId, operation, parsed ? value : null, manual))
            TempData[SuccessMessage] = "قیمت‌گذاری قطعه به‌روزرسانی شد.";
        else
            TempData[ErrorMessage] = "اطلاعات قیمت‌گذاری نامعتبر است.";
        var fragment = $"pct-item-{itemId}";
        return productId.HasValue ? RedirectToAction(nameof(SegmentPricing), null, new { productId }, fragment) :
            RedirectToAction(nameof(CreateGlassPricing), null, null, fragment);
    }

    #region Delete Product 

    public async Task<IActionResult> DeleteProduct(ulong Id)
    {
        var res = await _productService.DeleteProductById(Id , User.GetUserId());

        if (res)
        {
            return JsonResponseStatus.Success();
        }

        return JsonResponseStatus.Error();
    }

    #endregion
}
