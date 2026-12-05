using Window.Application.Interfaces;
using Window.Domain.ViewModels.User;
using Window.Web.HttpManager;
using Microsoft.AspNetCore.Mvc;
using Window.Application.Services.Interfaces;
using Window.Application.Extensions;
using Window.Domain.ViewModels.Admin.Log;

namespace Window.Web.Areas.Seller.Controllers
{
    public class HomeController : SellerBaseController
    {
        #region constructor

        private readonly IConfiguration _configuration;
        public IUserService _userService;
        private readonly IProductService _productService;
        private ISellerService _sellerService;
        private readonly IContractService _contractService;

        public HomeController(IConfiguration configuration, IUserService userService, IProductService productService, ISellerService sellerService
                                , IContractService contractService)
        {
            _configuration = configuration;
            _userService = userService;
            _productService = productService;
            _sellerService = sellerService;
            _contractService = contractService;
        }

        #endregion

        #region Index

        public async Task<IActionResult> Index()
        {
            #region Check Is Exist Any Market By This User

            var userId = User.GetUserId();
            var market = await _sellerService.GetMarketByUserId(userId);
            if (market == null)
            {
                TempData[ErrorMessage] = "کاربر عزیز لطفا در ابتدا فروشگاه خود را ثبت کنید.";
                return RedirectToAction("Index", "Home", new { area = "" });
            }

            #endregion

            if (market.UserId == userId)
            {
                await _sellerService.CheckUserCharge(userId);
                ViewData["StoreProfileProgress"] = await _sellerService.GetStoreProfileProgressAsync(userId, market.Id);
                ViewData["SellerStatusSummary"] = await _sellerService.GetSellerStatusSummaryAsync(userId);
            }

            #region Check User Charge

            //var res = await _sellerService.CheckUserCharge(User.GetUserId());
            //if (res == false) return NotFound();

            #endregion

            var sellerState = await _sellerService.GetSellersInfosState(userId);
            ViewData["SellerAccountState"] = sellerState;
            if (sellerState == "ActiveSellerAccount")
            {
                ViewBag.CountOfTodayUserInInquiry = await _sellerService.CountOfTodayUserInInquiry(userId);
                ViewBag.CountOfMonthUserInInquiry = await _sellerService.CountOfMonthUserInInquiry(userId);
                ViewBag.CountOfYearUserInInquiry = await _sellerService.CountOfYearUserInInquiry(userId);
                ViewBag.CountInquiryAppearances = await _sellerService.CountInquiryAppearances(market.UserId);
                ViewBag.CountOfSellerWaitingRequest = await _contractService.CountOfUserWaitingContractRequest(userId);
            }

            return View();
        }

        #endregion

        #region SearchUserModal

        public async Task<IActionResult> SearchUserModal(FilterUserViewModel filter, string baseName)
        {
            filter.TakeEntity = 5;

            var result = await _userService.FilterUsers(filter);

            ViewBag.BaseName = baseName;

            return PartialView("_FilterUsersModalPartial", result);
        }

        #endregion

        #region Load Product Categories

        public async Task<IActionResult> LoadProductTypeCategories(ulong productTypeId)
        {
            var result = await _productService.GetProductTypeCategories(productTypeId);

            return JsonResponseStatus.Success(result);
        }

        #endregion

        #region Load Brands For DrowpDown 

        public async Task<IActionResult> LoadBrands(ulong sellerTypeId)
        {
            var result = await _productService.LoadBrands();

            return JsonResponseStatus.Success(result);
        }

        #endregion

        #region Filter Log 

        public async Task<IActionResult> FilterLogForVisitSellerProfile(FilterLogVisitSellerProfileViewModel filter)
        {
            filter.SellerId = User.GetUserId();
            return View(await _sellerService.FilterLogVisitSellerProfile(filter));
        }

        #endregion
    }
}
