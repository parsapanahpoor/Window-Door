using Microsoft.AspNetCore.Mvc;
using Window.Application.Services.Services;
using Window.Application.Extensions;
using Window.Application.Generators;
using Window.Application.Interfaces;
using Window.Application.Security;
using Window.Application.Services.Interfaces;
using Window.Application.StticTools;
using Window.Domain.ViewModels.Seller.PersonalInfo;
using Window.Web.HttpManager;
using ZNetCS.AspNetCore.ResumingFileResults.Extensions;

namespace Window.Web.Areas.Seller.Controllers;

public class SellerPersonalInfoController : SellerBaseController
{
    #region Ctor

    private readonly ISellerService _sellerService;

    private readonly IStateService _stateService;

    private readonly ISellerPersonalVideoService _sellerPersonalVideoService;

    public SellerPersonalInfoController(ISellerService sellerService , IStateService stateService
                                            , ISellerPersonalVideoService sellerPersonalVideoService)
    {
        _sellerService = sellerService;
        _stateService = stateService;
        _sellerPersonalVideoService = sellerPersonalVideoService;
    }

    #endregion

    #region Manage Link For Redirect To Currect Action

    public IActionResult ManagePersonalInfoLink()
        => RedirectToAction(nameof(ListOfPersonalInfo));

    #endregion

    #region Page Of Seller Information

    public async Task<IActionResult> PageOfManageSellerInformation()
    {
        var userId = User.GetUserId();
        var isOwner = await _sellerService.IsSellerMaster(userId);
        ViewData["IsStoreOwner"] = isOwner;

        if (isOwner)
        {
            #region Check User Charge

            var res = await _sellerService.CheckUserCharge(userId);
            if (res == false) return NotFound();

            #endregion

            ViewData["SellerStatusSummary"] = await _sellerService.GetSellerStatusSummaryAsync(userId);
            var market = await _sellerService.GetMarketByUserId(userId);
            if (market != null)
                ViewData["StoreProfileProgress"] = await _sellerService.GetStoreProfileProgressAsync(userId, market.Id);
        }

        return View();
    }

    #endregion

    // Explicit opt-in; regular navigation and non-JavaScript clients keep the existing HTML contract.
    private bool IsProfileAsyncRequest => Request.Headers["X-Seller-Profile-Request"] == "1";

    private IActionResult ProfileFailure(Func<IActionResult> fallback)
    {
        // Whitelist field names; never log raw submitted values, filenames, account
        // identifiers, ModelState messages or exception text.
        string[] knownFields =
        [
            "NationalCode", "CompanyName", "SellerType", "PeriodTimesOfWork",
            "Resume", "WorkAddress", "CountryId", "StateId", "CityId",
            "PhotoOfBusinessLicense", "PhotoOfNationalCode", "CompanyLogo",
            "ImageOfBusinessLicense", "ImageOfNationalCode", "ImageCompanyLogo"
        ];
        var invalidFields = ModelState.Where(x => x.Value?.Errors.Count > 0)
            .Select(x => knownFields.FirstOrDefault(field => string.Equals(field, x.Key, StringComparison.OrdinalIgnoreCase)) ?? "General")
            .Distinct().ToArray();
        var action = ControllerContext.ActionDescriptor.ActionName == nameof(AddPersonalInfo)
            ? nameof(AddPersonalInfo) : nameof(UpdateSellerPersonlInfo);
        HttpContext.RequestServices.GetRequiredService<ILogger<SellerPersonalInfoController>>()
            .LogWarning("SellerProfileRejected: Action={Action}; Fields={Fields}", action, string.Join(",", invalidFields));
        if (!IsProfileAsyncRequest) return fallback();
        return ProfileErrors();
    }

    private IActionResult ProfileErrors()
    {
        Response.Headers.CacheControl = "no-store";
        var errors = ModelState.Where(x => x.Value?.Errors.Count > 0)
            .ToDictionary(x => x.Key, x => x.Value!.Errors.Select(e =>
                string.IsNullOrWhiteSpace(e.ErrorMessage)
                    ? "مقدار واردشده معتبر نیست." : e.ErrorMessage).ToArray());
        return UnprocessableEntity(new { errors });
    }

    private IActionResult ProfileSuccess(string? redirectUrl)
    {
        if (IsProfileAsyncRequest)
        {
            Response.Headers.CacheControl = "no-store";
            return Json(new { redirectUrl });
        }
        return LocalRedirect(redirectUrl ?? Url.Action(nameof(ListOfPersonalInfo))!);
    }

    #region Add Pesonal Informations

    [HttpGet]
    public async Task<IActionResult> AddPersonalInfo()
    {
        if (!await _sellerService.IsSellerMaster(User.GetUserId())) return Forbid();
        #region Is Exist Personal Info

        if (await _sellerService.IsExistSellerPersonalInformations(User.GetUserId()))
        {
            return RedirectToAction(nameof(ListOfPersonalInfo));
        }

        #endregion

        ViewData["Countries"] = await _stateService.GetAllCountries();

        return View();
    }

    [HttpPost, ValidateAntiForgeryToken, RequestSizeLimit(28 * 1024 * 1024)]
    public async Task<IActionResult> AddPersonalInfo(AddSellerPersonalInfoViewModel info)
    {
        if (!await _sellerService.IsSellerMaster(User.GetUserId())) return Forbid();

        #region Is Exist Personal Info

        if (await _sellerService.IsExistAnySellerInfo(User.GetUserId()))
        {
            return ProfileSuccess(Url.Action(nameof(ListOfPersonalInfo)));
        }

        #endregion

        #region Model State Valid

        ViewData["Countries"] = await _stateService.GetAllCountries();
        ViewData["States"] = await _stateService.GetStateChildren(info.CountryId);
        ViewData["Cities"] = await _stateService.GetStateChildren(info.StateId);
        if (!((IEnumerable<Window.Domain.ViewModels.Common.SelectListViewModel>)ViewData["Countries"]!).Any(x => x.Id == info.CountryId))
            ModelState.AddModelError(nameof(info.CountryId), "کشور معتبری انتخاب کنید.");
        if (!((IEnumerable<Window.Domain.ViewModels.Common.SelectListViewModel>)ViewData["States"]!).Any(x => x.Id == info.StateId))
            ModelState.AddModelError(nameof(info.StateId), "استانی از کشور انتخاب‌شده وارد کنید.");
        if (!((IEnumerable<Window.Domain.ViewModels.Common.SelectListViewModel>)ViewData["Cities"]!).Any(x => x.Id == info.CityId))
            ModelState.AddModelError(nameof(info.CityId), "شهری از استان انتخاب‌شده وارد کنید.");
        if (!Window.Domain.Validation.NationalCodeText.IsValid(info.NationalCode))
            ModelState.AddModelError(nameof(info.NationalCode), "کد ملی باید دقیقاً ۱۰ رقم باشد.");

        IFormFile? ValidateRequiredImage(IFormFile? file, string key, string label)
        {
            if (file is null)
            {
                ModelState.Remove(key);
                ModelState.AddModelError(key, $"{label} الزامی است؛ لطفاً فایل را دوباره انتخاب کنید.");
            }
            else if (SellerDocumentImage.TryNormalize(file, out var normalized, out var error))
                return normalized;
            else
            {
                ModelState.Remove(key);
                ModelState.AddModelError(key, error);
            }
            return file;
        }

        info.PhotoOfBusinessLicense = ValidateRequiredImage(info.PhotoOfBusinessLicense, nameof(info.PhotoOfBusinessLicense), "عکس جواز کسب");
        info.PhotoOfNationalCode = ValidateRequiredImage(info.PhotoOfNationalCode, nameof(info.PhotoOfNationalCode), "عکس کارت ملی");
        info.CompanyLogo = ValidateRequiredImage(info.CompanyLogo, nameof(info.CompanyLogo), "لوگوی شرکت");

        if (!ModelState.IsValid)
        {
            ViewData["Countries"] = await _stateService.GetAllCountries();
            ViewData["States"] = await _stateService.GetStateChildren(info.CountryId);
            ViewData["Cities"] = await _stateService.GetStateChildren(info.StateId);

            return ProfileFailure(() => View(info));
        }

        #endregion

        #region Add Personal Info Methods

        var result = await _sellerService.AddSellerPersonalInfo(info, User.GetUserId());

        switch (result)
        {
            case AddSellerPersonalInfoResul.Success:
                TempData[SuccessMessage] = "اطلاعات و مدارک فروشگاه ذخیره شد.";
                return ProfileSuccess(Url.Action(nameof(ListOfPersonalInfo)));

            case AddSellerPersonalInfoResul.Faild:
                ModelState.AddModelError(string.Empty, "ذخیرهٔ اطلاعات ممکن نشد. دوباره تلاش کنید.");
                break;

            case AddSellerPersonalInfoResul.ImagesNotFound:
                ModelState.AddModelError(string.Empty, "تصاویر انتخاب‌شده معتبر نیستند. خطاهای مدارک را بررسی کنید.");
                break;
        };

        #endregion

        ViewData["Countries"] = await _stateService.GetAllCountries();
        ViewData["States"] = await _stateService.GetStateChildren(info.CountryId);
        ViewData["Cities"] = await _stateService.GetStateChildren(info.StateId);

        return ProfileFailure(() => View(info));
    }

    #endregion

    #region Add Seller Personal Links 

    [HttpGet]
    public async Task<IActionResult> AddSellerPersonalLinks()
    {
        #region Validate User Informations

        if (!await _sellerService.IsExistSellerPersonalInformations(User.GetUserId()))
        {
            TempData[ErrorMessage] = "کاربر عزیز ابتدا باید اطلاعات شخصی را پر کنید .";
            return RedirectToAction(nameof(AddPersonalInfo));
        }

        #endregion

        //Get Seller Links 
        ViewBag.SellerLinks = await _sellerService.GetSellerLinksForShowInAddSellerLinksPage(User.GetUserId());

        return View();
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> AddSellerPersonalLinks(AddSellerLinksViewModel links)
    {
        //Get Seller Links 
        ViewBag.SellerLinks = await _sellerService.GetSellerLinksForShowInAddSellerLinksPage(User.GetUserId());

        #region Validate User Informations

        if (!await _sellerService.IsExistSellerPersonalInformations(User.GetUserId()))
        {
            TempData[ErrorMessage] = "کاربر عزیز ابتدا باید اطلاعات شخصی را پر کنید .";
            return RedirectToAction(nameof(AddPersonalInfo));
        }

        #endregion

        #region Model State Validations

        if (!ModelState.IsValid)
        {
            TempData[ErrorMessage] = "اطلاعات وارد شده صحیح نمی باشد .";
            return View();
        }

        #endregion

        #region Add Link Method 

        links.UserId = User.GetUserId();

        var result = await _sellerService.AddSellerLinksFromSeller(links);

        switch (result)
        {
            case AddSellerLinksResult.Success:
                TempData[SuccessMessage] = "اطلاعات لینک ما با موفقیت اضافه شده است .";
                return RedirectToAction(nameof(AddSellerPersonalLinks));

            case AddSellerLinksResult.Faild:
                TempData[ErrorMessage] = "اطلاعات وارد شده صحیح نمی باشد.";
                break;
        }

        #endregion

        return View(links);
    }

    #endregion

    #region Delete Seller Personal Links 

    public async Task<IActionResult> DeleteSellersLinks(ulong id)
    {
        var result = await _sellerService.DeleteSellerLink(id, User.GetUserId());

        if (result)
        {
            return ApiResponse.SetResponse(ApiResponseStatus.Success, null, "عملیات با موفقیت انجام شده است .");
        }

        return ApiResponse.SetResponse(ApiResponseStatus.Danger, null, "عملیات با شکست مواجه شده است .");
    }

    #endregion

    #region Add Seller Work Sample Title 

    [HttpGet]
    public async Task<IActionResult> AddSellerWorkSampleTitle()
    {
        //Get Seller Work Samples 
        ViewBag.SellerWorkSamples = await _sellerService.GetSellerWorkSampleForShowInAddSellerLinksPage(User.GetUserId());

        return View();
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> AddSellerWorkSampleTitle(AddSellerWorkSampleViewModel workSample, IFormFile workSampleImage)
    {
        //Get Seller Work Samples 
        ViewBag.SellerWorkSamples = await _sellerService.GetSellerWorkSampleForShowInAddSellerLinksPage(User.GetUserId());

        #region Model State Validaton 

        if (!ModelState.IsValid)
        {
            TempData[ErrorMessage] = "اطلاعات وارد شده صحیح نمی باشد .";
            return View(workSample);
        }

        #endregion

        #region Add Personal Work Sample

        workSample.UserId = User.GetUserId();

        var result = await _sellerService.AddSellerWorkSample(workSample, workSampleImage);

        switch (result)
        {
            case AddSellerWorkSampleResult.Success:
                TempData[SuccessMessage] = "عملیات با موفقیت انجام شده است .";
                return RedirectToAction(nameof(AddSellerWorkSampleTitle));

            case AddSellerWorkSampleResult.ImageNotFound:
                TempData[ErrorMessage] = "تصویر باید وارد شود .";
                break;

            case AddSellerWorkSampleResult.Faild:
                TempData[ErrorMessage] = "عملیات با شکست مواجه شده است .";
                break;
        }

        #endregion

        return View(workSample);
    }

    #endregion

    #region Delete Work Sample 

    public async Task<IActionResult> DeleteWorkSample(ulong id)
    {
        var result = await _sellerService.DeleteSellerWorkSample(id, User.GetUserId());

        if (result)
        {
            return ApiResponse.SetResponse(ApiResponseStatus.Success, null, "عملیات با موفقیت انجام شده است .");
        }

        return ApiResponse.SetResponse(ApiResponseStatus.Danger, null, "عملیات با شکست مواجه شده است .");
    }

    #endregion

    #region List Of Personal Info 

    public async Task<IActionResult> ListOfPersonalInfo()
    {
        var userId = User.GetUserId();
        if (!await _sellerService.IsSellerMaster(userId)) return Forbid();

        var model = await _sellerService.FillOwnerPersonalInfoViewModel(userId);
        var isInitial = model == null;
        if (isInitial)
        {
            model = new ListOfPersonalInfoViewModel
            {
                MarketPersonalsInfoState = Window.Domain.Entities.Market.MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller,
                MarketLinks = new(),
                MarketWorkSamples = new(),
                MarketChargeInfos = new()
            };
        }

        var sellerState = await _sellerService.GetSellersInfosState(userId);
        ViewData["IsInitialProfile"] = isInitial;
        ViewData["CanSubmitForReview"] = sellerState is "WaitingForCompleteInfoFromSeller" or "Rejected";

        await LoadProfileLocations(model);
        return View(model);
    }

    private async Task LoadProfileLocations(ListOfPersonalInfoViewModel model)
    {
        ViewData["Countries"] = await _stateService.GetAllCountries();
        ViewData["States"] = await _stateService.GetStateChildren(model.CountryId);
        ViewData["Cities"] = await _stateService.GetStateChildren(model.StateId);
    }
    #endregion

    #region Show Personal Link Form In Modal

    [HttpGet("Show-AddPErsonalLink-Modal")]
    public async Task<IActionResult> ShowAddPersonalInfoInModal()
    {
        return PartialView("_ShowAddPersonalInfoInModal");
    }

    #endregion

    #region Add Personal Link In Modal 

    public async Task<IActionResult> AddPersonalInfoInModal(AddSellerLinksViewModel link)
    {
        link.UserId = User.GetUserId();

        var res = await _sellerService.AddSellerLinksFromSeller(link);
        if (res == AddSellerLinksResult.Success)
        {

            return JsonResponseStatus.Success();
        }

        return JsonResponseStatus.Error();
    }

    #endregion

    #region Personal Work Sample In Modal

    [HttpGet("Show-AddPersonalWorkSample-Modal")]
    public async Task<IActionResult> ShowAddPersonalWorlSampleInModal()
    {
        return PartialView("_ShowAddPersonalWorkSampleModal");
    }

    #endregion

    #region Upload Work Sample Image In Modal

    [HttpPost, ValidateAntiForgeryToken]
    public IActionResult UploadSellerWorkSampleImgeInModal(IFormFile? file)
    {
        if (file is null || file.Length == 0 || !file.IsImage())
            return BadRequest(new { status = "Error" });

        var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (extension is not (".png" or ".jpeg" or ".jpg"))
            return BadRequest(new { status = "Error" });

        try
        {
            var imageName = CodeGenerator.GenerateUniqCode() + extension;
            file.AddImageToServer(imageName, FilePaths.SellerInfoPathServer, 270, 270, FilePaths.SellerInfoPathThumbServer);
            return new JsonResult(new { status = "Success", imageName });
        }
        catch (Exception)
        {
            return StatusCode(500, new { status = "Error" });
        }
    }

    #endregion

    #region Add Personal Work Sample In Modal

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> AddPersonalWorkInSampleInModal(AddSellerWorkSampleViewModel link)
    {
        if (!ModelState.IsValid || string.IsNullOrWhiteSpace(link.WorkSampleImage))
            return JsonResponseStatus.Error();

        var imageName = Path.GetFileName(link.WorkSampleImage);
        var extension = Path.GetExtension(imageName).ToLowerInvariant();
        if (imageName != link.WorkSampleImage
            || extension is not (".png" or ".jpeg" or ".jpg")
            || !System.IO.File.Exists(Path.Combine(FilePaths.SellerInfoPathServer, imageName)))
            return JsonResponseStatus.Error();

        link.WorkSampleImage = imageName;
        link.UserId = User.GetUserId();
        var result = await _sellerService.AddSellerWorkSampleInModal(link);
        return result ? JsonResponseStatus.Success() : JsonResponseStatus.Error();
    }

    #endregion

    #region Update Seller Personal Info 

    [HttpPost, ValidateAntiForgeryToken, RequestSizeLimit(28 * 1024 * 1024)]
    public async Task<IActionResult> UpdateSellerPersonlInfo(ListOfPersonalInfoViewModel model, bool submitForReview = false)
    {
        var userId = User.GetUserId();
        if (!await _sellerService.IsSellerMaster(userId)) return Forbid();
        ViewData["WizardStep"] = "info";
        var isInitial = !await _sellerService.IsExistAnySellerInfo(userId);
        ViewData["IsInitialProfile"] = isInitial;

        // This view model is shared with the admin panel. Only validate fields the seller can edit.
        string[] editableFields =
        [
            nameof(model.NationalCode), nameof(model.SellerType), nameof(model.CompanyName),
            nameof(model.PeriodTimesOfWork), nameof(model.CountryId), nameof(model.StateId),
            nameof(model.CityId), nameof(model.Resume), nameof(model.WorkAddress),
            nameof(model.ImageCompanyLogo), nameof(model.ImageOfBusinessLicense), nameof(model.ImageOfNationalCode)
        ];
        foreach (var key in ModelState.Keys.Except(editableFields, StringComparer.OrdinalIgnoreCase).ToArray())
            ModelState.Remove(key);

        await LoadProfileLocations(model);
        void SetFieldError(string field, string message)
        {
            if (ModelState.TryGetValue(field, out var entry)) entry.Errors.Clear();
            ModelState.AddModelError(field, message);
        }

        if (!((IEnumerable<Window.Domain.ViewModels.Common.SelectListViewModel>)ViewData["Countries"]!).Any(x => x.Id == model.CountryId))
            SetFieldError(nameof(model.CountryId), "کشور معتبری انتخاب کنید.");
        if (!((IEnumerable<Window.Domain.ViewModels.Common.SelectListViewModel>)ViewData["States"]!).Any(x => x.Id == model.StateId))
            SetFieldError(nameof(model.StateId), "استانی از کشور انتخاب‌شده وارد کنید.");
        if (!((IEnumerable<Window.Domain.ViewModels.Common.SelectListViewModel>)ViewData["Cities"]!).Any(x => x.Id == model.CityId))
            SetFieldError(nameof(model.CityId), "شهری از استان انتخاب‌شده وارد کنید.");
        if (!Window.Domain.Validation.NationalCodeText.IsValid(model.NationalCode))
            SetFieldError(nameof(model.NationalCode), "کد ملی باید دقیقاً ۱۰ رقم باشد.");
        if (!Enum.IsDefined(model.SellerType))
            SetFieldError(nameof(model.SellerType), "نوع فروشنده را انتخاب کنید.");

        IFormFile? ValidateImage(IFormFile? file, string key, string label)
        {
            if (file is null)
            {
                if (isInitial)
                    SetFieldError(key, $"{label} الزامی است؛ لطفاً فایل را انتخاب کنید.");
                return null;
            }
            if (SellerDocumentImage.TryNormalize(file, out var normalized, out var error))
                return normalized;
            SetFieldError(key, error);
            return file;
        }

        model.ImageOfNationalCode = ValidateImage(model.ImageOfNationalCode, nameof(model.ImageOfNationalCode), "عکس کارت ملی");
        model.ImageOfBusinessLicense = ValidateImage(model.ImageOfBusinessLicense, nameof(model.ImageOfBusinessLicense), "عکس جواز کسب");
        model.ImageCompanyLogo = ValidateImage(model.ImageCompanyLogo, nameof(model.ImageCompanyLogo), "لوگوی شرکت");

        async Task SetWizardFlagsAsync(bool initial)
        {
            var state = await _sellerService.GetSellersInfosState(userId);
            ViewData["IsInitialProfile"] = initial;
            ViewData["CanSubmitForReview"] = state is "WaitingForCompleteInfoFromSeller" or "Rejected";
        }

        await SetWizardFlagsAsync(isInitial);

        if (!ModelState.IsValid)
            return ProfileFailure(() => View(nameof(ListOfPersonalInfo), model));

        var result = await _sellerService.UpdateSellerPersonalInfoFromSellerPanel(model, userId, submitForReview);
        if (result == UpdateSellerPersonalInfoResul.Success)
        {
            if (submitForReview)
            {
                TempData[SuccessMessage] = "پرونده برای بررسی پشتیبانی ارسال شد.";
                var market = await _sellerService.GetMarketByUserId(userId);
                if (market is not null && market.UserId == userId && SellerFirstMonth.CanPay(market))
                    return ProfileSuccess(Url.Action(nameof(MarketChargeInformation)));

                return ProfileSuccess(Url.Action("Index", "Home", new { area = "Seller" }));
            }

            TempData[SuccessMessage] = "تغییرات اطلاعات فروشگاه ذخیره شد.";
            return ProfileSuccess(Url.Action(nameof(ListOfPersonalInfo)));
        }

        if (result == UpdateSellerPersonalInfoResul.SubmissionNotAllowed)
            ModelState.AddModelError(string.Empty, "ارسال نهایی برای وضعیت فعلی پرونده مجاز نیست.");
        else if (result == UpdateSellerPersonalInfoResul.ImagesNotFound)
            ModelState.AddModelError(string.Empty, "تصاویر انتخاب‌شده معتبر نیستند. خطاهای مدارک را بررسی کنید.");
        else
            ModelState.AddModelError(string.Empty, "ذخیره یا ارسال تغییرات ممکن نشد. دوباره تلاش کنید.");

        if (IsProfileAsyncRequest) return ProfileFailure(() => View(nameof(ListOfPersonalInfo), model));

        if (isInitial)
        {
            await SetWizardFlagsAsync(true);
            return View(nameof(ListOfPersonalInfo), model);
        }

        var saved = await _sellerService.FillOwnerPersonalInfoViewModel(userId);
        if (saved == null) return RedirectToAction(nameof(ManagePersonalInfoLink));
        await SetWizardFlagsAsync(false);
        return View(nameof(ListOfPersonalInfo), saved);
    }
    #endregion

    #region Market Charge Information 

    public async Task<IActionResult> MarketChargeInformation()
    {
        #region Check User Charge

        var res = await _sellerService.CheckUserCharge(User.GetUserId());
        if (res == false) return NotFound();

        #endregion

        var userId = User.GetUserId();
        var model = await _sellerService.FillMarketChargeInfoViewModel(userId);
        if (model == null) return NotFound();

        var market = await _sellerService.GetMarketByUserId(userId);
        if (market is not null && market.UserId == userId && market.FirstMonthTariff.HasValue
            && !await _sellerService.HasCompletedFirstMonthAsync(market.Id, userId))
        {
            ViewData["CanPayFirstMonth"] = SellerFirstMonth.CanPay(market);
            ViewData["FirstMonthPaid"] = market.FirstMonthPaymentReference is not null;
            ViewData["CanChargeAccount"] = false;
            model.ChargePrice = market.FirstMonthTariff;
            return View(model);
        }

        ViewData["CanChargeAccount"] = model.ChargePrice is >= 0
            && await _sellerService.HasMarketStateForPayAccountCharge(userId);
        return View(model);
    }

    #endregion

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> PayFirstMonth([FromServices] SellerFirstMonthPayment payment, CancellationToken ct)
    {
        try
        {
            var url = await payment.BeginAsync(User.GetUserId(), ct);
            if (url is not null) return Redirect(url);
        }
        catch (HttpRequestException) { }
        catch (System.Text.Json.JsonException) { }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }

        TempData[ErrorMessage] = "شروع پرداخت ممکن نشد. وضعیت پرونده را بررسی کنید و دوباره تلاش کنید.";
        return RedirectToAction(nameof(MarketChargeInformation));
    }

    [HttpGet("Seller/SellerPersonalInfo/FirstMonthReturn/{marketId}")]
    public async Task<IActionResult> FirstMonthReturn(ulong marketId, string? authority,
        [FromServices] SellerFirstMonthPayment payment, CancellationToken ct)
    {
        try
        {
            if (await payment.VerifyAsync(marketId, User.GetUserId(), authority, ct))
            {
                TempData[SuccessMessage] = "پرداخت ماه اول ثبت شد. وضعیت فعال‌سازی را در صفحهٔ مدیریت فروشگاه ببینید.";
                return RedirectToAction(nameof(PageOfManageSellerInformation));
            }
        }
        catch (HttpRequestException) { }
        catch (System.Text.Json.JsonException) { }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }

        TempData[ErrorMessage] = "پرداخت تأیید نشد. وضعیت پرداخت را بررسی کنید و در صورت نیاز دوباره تلاش کنید.";
        return RedirectToAction(nameof(MarketChargeInformation));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> BankPay([FromServices] SellerRenewalPayment payment, CancellationToken ct)
    {
        try
        {
            var result = await payment.BeginAsync(User.GetUserId(), ct);
            if (result.Receipt is not null)
                return RedirectToAction("PaymentResult", "Payment", new { IsSuccess = true, refId = result.Receipt });
            if (result.GatewayUrl is not null) return Redirect(result.GatewayUrl);
            if (result.ActivatedFree)
                return RedirectToAction("Index", "Home", new { area = "Seller" });
        }
        catch (HttpRequestException) { }
        catch (System.Text.Json.JsonException) { }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }

        TempData[ErrorMessage] = "شروع یا تکمیل شارژ ممکن نشد. وضعیت پرداخت را بررسی کنید.";
        return RedirectToAction(nameof(MarketChargeInformation));
    }

    [HttpGet("ChargeAccount/{id}")]
    public async Task<IActionResult> ChargeAccount(ulong id, string? authority,
        [FromServices] SellerRenewalPayment payment, CancellationToken ct)
    {
        try
        {
            var receipt = await payment.VerifyAsync(id, User.GetUserId(), authority, ct);
            if (receipt is not null)
                return RedirectToAction("PaymentResult", "Payment", new { IsSuccess = true, refId = receipt });
        }
        catch (HttpRequestException) { }
        catch (System.Text.Json.JsonException) { }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }

        TempData[ErrorMessage] = "تأیید پرداخت تکمیل نشد. اگر مبلغ کسر شده، دوباره پرداخت نکنید.";
        return RedirectToAction(nameof(MarketChargeInformation));
    }

    #region Personal Videos 

    #region EditAndCreateVideos

    [HttpGet]
    public async Task<IActionResult> EditAndCreateVideos()
    {
        return View(await _sellerPersonalVideoService.FillAddOrEditSellerPersonalVideoDTO(User.GetUserId()));
    }

    [HttpPost , ValidateAntiForgeryToken]
    public async Task<IActionResult> EditAndCreateVideos(AddOrEditSellerPersonalVideoDTO model, IFormFile? Image)
    {
        if (ModelState.IsValid)
        {
            var res = await _sellerPersonalVideoService.EditSellerPersonalVideo(User.GetUserId(), model, Image);
            if (res)
            {

                TempData[SuccessMessage] = "عملیات باموفقیت انجام شده است.";
                return RedirectToAction(nameof(PageOfManageSellerInformation));
            }
        }

        TempData[ErrorMessage] = "اطلاعات وارد شده صحیح نمی باشد.";
        return View(model);
    }

    #endregion

    #region Upload Chunk Attachment File

    public IActionResult UploadCourseAttachmentFile(IFormFile? videoFile)
    {
        var result = videoFile.AddChunkFileToServer(FilePaths.SellerPersonalVideoAttachmentFilesChunkServerPath,
            FilePaths.SellerPersonalVideoAttachmentFilesServerPath);

        if (result == null)
        {
            return ApiResponse.SetResponse(ApiResponseStatus.Danger, null,"عملیات باشکست مواجه شده است .");
        }
        else if (result == string.Empty)
        {
            return ApiResponse.SetResponse(ApiResponseStatus.Success, null, "عملیات باموفقیت انجام شده است.");
        }
        else
        {
            return ApiResponse.SetResponse(ApiResponseStatus.Success, result, "عملیات باموفقیت انجام شده است.");
        }
    }

    #endregion

    #region Download Attachment File

    public IActionResult DownloadAttachmentFile(string fileName)
    {
        if (string.IsNullOrEmpty(fileName))
        {
            return NotFound();
        }

        var webRoot = FilePaths.SellerPersonalVideoAttachmentFilesServerPath;

        if (!System.IO.File.Exists(Path.Combine(webRoot, fileName)))
        {
            return NotFound();
        }

        var stream = System.IO.File.OpenRead(Path.Combine(webRoot, fileName));

        var download = this.ResumingFile(stream, "application/octet-stream", fileName);

        return download;
    }

    #endregion

    #endregion
}
