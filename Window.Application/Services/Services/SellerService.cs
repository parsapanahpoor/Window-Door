using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Window.Application.Extensions;
using Window.Application.Generators;
using Window.Application.Interfaces;
using Window.Application.Security;
using Window.Application.Services;
using Window.Application.Services.Implementation;
using Window.Application.Services.Interfaces;
using Window.Application.StaticTools;
using Window.Application.StticTools;
using Window.Data.Context;
using Window.Domain.Entities.Account;
using Window.Domain.Entities.Log;
using Window.Domain.Entities.Market;
using Window.Domain.Entities.Wallet;
using Window.Domain.Entities.Notification;
using Window.Domain.Interfaces;
using Window.Domain.ViewModels.Admin.Log;
using Window.Domain.ViewModels.Admin.PersonalInfo;
using Window.Domain.ViewModels.Seller.PersonalInfo;
using Window.Domain.ViewModels.Site.Inquiry;
using Window.Domain.ViewModels.User;

namespace Window.Application.Services.Services
{
    public class SellerService : ISellerService
    {
        #region Ctor

        private readonly WindowDbContext _context;

        private readonly IUserService _userService;

        private readonly IWalletRepository _walletRepository;

        private readonly ISMSService _smsService;

        private readonly ISmsNotificationQueue? _smsNotifications;

        public SellerService(WindowDbContext context, IUserService userService, IWalletRepository walletRepository,
            ISMSService smsService, ISmsNotificationQueue? smsNotifications = null)
        {
            _context = context;
            _userService = userService;
            _walletRepository = walletRepository;
            _smsService = smsService;
            _smsNotifications = smsNotifications;
        }

        #endregion

        #region Seller Panel

        public Task<int> CountInquiryAppearances(ulong sellerId) =>
            _context.InquirySellerExposures.CountAsync(exposure => exposure.SellerId == sellerId);

        public async Task<int> CountOfTodayUserInInquiry(ulong userId)
        {
            #region Get Market By User Id 

            var marketPersons = await _context.MarketUser.FirstOrDefaultAsync(p => !p.IsDelete && p.UserId == userId);
            if (marketPersons == null) return 0;

            var market = await _context.Market.FirstOrDefaultAsync(p => !p.IsDelete && p.Id == marketPersons.MarketId);
            if (market == null) return 0;

            #endregion

            return await _context.LogForVisitSellerProfiles.Where(p => !p.IsDelete && p.UserId == market.UserId
                            && p.CreateDate.Year == DateTime.Now.Year && p.CreateDate.DayOfYear == DateTime.Now.DayOfYear).CountAsync();
        }

        public async Task<int> CountOfMonthUserInInquiry(ulong userId)
        {
            #region Get Market By User Id 

            var marketPersons = await _context.MarketUser.FirstOrDefaultAsync(p => !p.IsDelete && p.UserId == userId);
            if (marketPersons == null) return 0;

            var market = await _context.Market.FirstOrDefaultAsync(p => !p.IsDelete && p.Id == marketPersons.MarketId);
            if (market == null) return 0;

            #endregion

            return await _context.LogForVisitSellerProfiles.Where(p => !p.IsDelete && p.UserId == market.UserId
                                     && p.CreateDate.Year == DateTime.Now.Year && p.CreateDate.Month == DateTime.Now.Month).CountAsync();
        }

        public async Task<int> CountOfYearUserInInquiry(ulong userId)
        {
            #region Get Market By User Id 

            var marketPersons = await _context.MarketUser.FirstOrDefaultAsync(p => !p.IsDelete && p.UserId == userId);
            if (marketPersons == null) return 0;

            var market = await _context.Market.FirstOrDefaultAsync(p => !p.IsDelete && p.Id == marketPersons.MarketId);
            if (market == null) return 0;

            #endregion

            return await _context.LogForVisitSellerProfiles.Where(p => !p.IsDelete && p.UserId == market.UserId
                                     && p.CreateDate.Year == DateTime.Now.Year).CountAsync();
        }

        public async Task<bool> PayAccountChargeTariff(ulong userId, int price)
        {
            if (!await _context.Users.AnyAsync(p => !p.IsDelete && p.Id == userId))
            {
                return false;
            }

            var wallet = new Wallet
            {
                UserId = userId,
                TransactionType = TransactionType.Withdraw,
                GatewayType = GatewayType.Zarinpal,
                PaymentType = PaymentType.Buy,
                Price = price,
                Description = "Pay Account Charge Tariff",
                IsFinally = true
            };

            await _walletRepository.CreateWalletAsync(wallet);
            return true;
        }

        public async Task<bool> ChargeUserWallet(ulong userId, int price)
        {
            if (!await _context.Users.AnyAsync(p => !p.IsDelete && p.Id == userId))
            {
                return false;
            }

            var wallet = new Wallet
            {
                UserId = userId,
                TransactionType = TransactionType.Deposit,
                GatewayType = GatewayType.Zarinpal,
                PaymentType = PaymentType.ChargeWallet,
                Price = price,
                Description = "Charge User Wallet For Pay Account Charge Tarrif",
                IsFinally = true
            };

            await _walletRepository.CreateWalletAsync(wallet);
            return true;
        }

        public async Task<bool> PayHomeVisitTariff(ulong userId, int price)
        {
            var wallet = new Wallet
            {
                UserId = userId,
                TransactionType = TransactionType.Withdraw,
                GatewayType = GatewayType.Zarinpal,
                PaymentType = PaymentType.Buy,
                Price = price,
                Description = "پرداخت مبلغ ",
                IsFinally = true,
            };

            await _walletRepository.CreateWalletAsync(wallet);
            return true;
        }

        public Task<bool> HasCompletedFirstMonthAsync(ulong marketId, ulong userId) =>
            _context.MarketChargeInfo.AnyAsync(item => !item.IsDelete && item.MarketId == marketId && item.UserId == userId);

        public async Task<bool> ChargeAccount(ulong marketId, ulong userId)
        {
            await using var transaction = await _context.Database.BeginTransactionAsync();
            await SellerFirstMonth.LockAsync(_context, marketId);

            var market = await _context.Market.SingleOrDefaultAsync(item => item.Id == marketId && !item.IsDelete);
            if (market == null) return false;

            await _context.Entry(market).ReloadAsync();
            if (market.IsDelete || market.UserId != userId) return false;

            if (!await StageLegacyChargeAsync(_context, market, market.ActivationTariff)) return false;
            await _context.SaveChangesAsync();
            await transaction.CommitAsync();
            return true;
        }

        // The caller must hold the market lock and commit the charge with its other writes.
        internal static async Task<bool> StageLegacyChargeAsync(WindowDbContext db, Market market, int amount)
        {
            var profile = await db.MarketPersonalInfo
                .Where(item => !item.IsDelete && item.MarketId == market.Id && item.UserId == market.UserId)
                .OrderByDescending(item => item.Id)
                .FirstOrDefaultAsync();
            if (profile == null) return false;

            var lastCharge = await db.MarketChargeInfo
                .Where(item => !item.IsDelete && item.MarketId == market.Id)
                .OrderByDescending(item => item.EndDate)
                .ThenByDescending(item => item.Id)
                .FirstOrDefaultAsync();

            var now = DateTime.Now;
            var startsAt = lastCharge is not null && lastCharge.EndDate > now ? lastCharge.EndDate : now;
            db.MarketChargeInfo.Add(new MarketChargeInfo
            {
                MarketId = market.Id,
                UserId = market.UserId,
                CreateDate = now,
                StartDate = startsAt,
                EndDate = startsAt.AddDays(30),
                CurrentAccountCharge = true,
                Price = amount
            });

            market.MarketPersonalsInfoState = MarketPersonalsInfoState.ActiveMarketAccount;
            market.ActivationTariff = 0;
            profile.MarketPersonalsInfoState = MarketPersonalsInfoState.ActiveMarketAccount;

            return true;
        }

        public Task<StoreProfileProgress?> GetStoreProfileProgressAsync(ulong userId, ulong marketId)
        {
            return _context.Market.AsNoTracking()
                .Where(market => market.Id == marketId && market.UserId == userId && !market.IsDelete)
                .Select(market => new StoreProfileProgress(
                    _context.MarketPersonalInfo.Any(info => info.MarketId == market.Id && info.UserId == userId && !info.IsDelete
                        && info.NationalCode != "" && info.NationalCode != "0"
                        && !info.NationalCode.StartsWith("-")
                        && info.CompanyName != null && info.CompanyName.Trim() != ""
                        && info.Resume != null && info.Resume.Trim() != ""
                        && info.PeriodTimesOfWork != null && info.PeriodTimesOfWork.Trim() != ""
                        && info.WorkAddress != null && info.WorkAddress.Trim() != ""
                        && info.CountryId != null && info.StateId != null && info.CityId != null
                        && info.CompanyLogo != null && info.CompanyLogo.Trim() != ""
                        && info.PhotoOfBusinessLicense != null && info.PhotoOfBusinessLicense.Trim() != ""
                        && info.PhotoOfNationalCode != null && info.PhotoOfNationalCode.Trim() != ""),
                    _context.MarketLinks.Any(link => link.MarketId == market.Id && link.UserId == userId && !link.IsDelete
                        && link.LinkTitle != null && link.LinkTitle.Trim() != "" && link.LinkValue != null && link.LinkValue.Trim() != ""),
                    _context.MarketWorkSamle.Any(sample => sample.MarketId == market.Id && sample.UserId == userId && !sample.IsDelete
                        && sample.WorkSampleTitle != null && sample.WorkSampleTitle.Trim() != ""
                        && sample.WorkSampleImage != null && sample.WorkSampleImage.Trim() != ""),
                    market.MarketPersonalsInfoState))
                .FirstOrDefaultAsync();
        }

        public async Task<SellerStatusSummary?> GetSellerStatusSummaryAsync(ulong userId)
        {
            var market = await _context.Market.AsNoTracking()
                .Where(item => !item.IsDelete && item.UserId == userId)
                .Select(item => new { item.Id, item.MarketPersonalsInfoState, item.ReviewSubmittedAtUtc, item.FirstMonthTariff, item.FirstMonthPaymentReference })
                .FirstOrDefaultAsync();

            // Employees share the store but never receive the owner-only status summary.
            if (market is null) return null;

            var progress = await GetStoreProfileProgressAsync(userId, market.Id);
            var rejectNote = await _context.MarketPersonalInfo.AsNoTracking()
                .Where(info => !info.IsDelete && info.MarketId == market.Id)
                .Select(info => info.RejectDescription)
                .FirstOrDefaultAsync();
            var latestChargeEndDate = await _context.MarketChargeInfo.AsNoTracking()
                .Where(charge => !charge.IsDelete && charge.MarketId == market.Id)
                .OrderByDescending(charge => charge.EndDate)
                .Select(charge => (DateTime?)charge.EndDate)
                .FirstOrDefaultAsync();
            var now = DateTime.Now;
            var hasActiveCoverage = latestChargeEndDate is { } end && end > DateTime.MinValue && end >= now;
            var paymentAllowed = await HasMarketStateForPayAccountCharge(userId);

            // Display-only rule: the summary treats a covered period as current without
            // normalizing the market or charge records. Payment/renewal actions keep their
            // existing rules and normalization paths.
            var renewalAllowed = !hasActiveCoverage;

            var summary = SellerStatusSummaryFactory.Create(
                true,
                market.MarketPersonalsInfoState,
                progress,
                rejectNote,
                latestChargeEndDate,
                paymentAllowed,
                renewalAllowed,
                now,
                market.ReviewSubmittedAtUtc);

            if (summary.Kind != SellerStatusKind.InReview)
                return summary;
            if (market.FirstMonthPaymentReference is not null && latestChargeEndDate is null)
                return summary with { Message = "پرداخت ماه اول ثبت شده است. پس از تأیید پرونده، اشتراک فعال می‌شود." };
            if (market.FirstMonthTariff is > 0 && latestChargeEndDate is null)
                return summary with
                {
                    NextStepName = "پرداخت شارژ ماه اول",
                    Link = new SellerStatusLink("SellerPersonalInfo", "MarketChargeInformation", "پرداخت شارژ ماه اول")
                };
            return summary;
        }

        public async Task<Market?> GetMarketByUserId(ulong userId)
        {
            #region Get Market

            var marketUser = await _context.MarketUser
                                           .AsNoTracking()
                                           .FirstOrDefaultAsync(p => !p.IsDelete && p.UserId == userId);

            if (marketUser == null) 
                                return null;

            var market = await GetMarketByMarketId(marketUser.MarketId);
            if (market == null) return null;

            #endregion

            return market;
        }

        public async Task<int?> GetMarketAccountChargeTariff(ulong userId)
        {
            #region Get Market

            var marketUser = await _context.MarketUser.FirstOrDefaultAsync(p => !p.IsDelete && p.UserId == userId);
            if (marketUser == null) return null;

            var market = await GetMarketByMarketId(marketUser.MarketId);
            if (market == null) return null;

            #endregion

            return market.ActivationTariff;
        }

        public async Task<bool> HasMarketStateForPayAccountCharge(ulong userId)
        {
            #region Get Market

            var marketUser = await _context.MarketUser.FirstOrDefaultAsync(p => !p.IsDelete && p.UserId == userId);
            if (marketUser == null) return false;

            var market = await GetMarketByMarketId(marketUser.MarketId);
            if (market == null) return false;

            if (market.MarketPersonalsInfoState == MarketPersonalsInfoState.WaitingForConfirmPersonalInformations
                || market.MarketPersonalsInfoState == MarketPersonalsInfoState.ActiveMarketAccount
                || market.MarketPersonalsInfoState == MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller
                || market.MarketPersonalsInfoState == MarketPersonalsInfoState.Rejected
                || market.MarketPersonalsInfoState == MarketPersonalsInfoState.Rejected)
            {
                return false;
            }

            #endregion

            #region Check Account Charge Status

            var accountCharge = await _context.MarketChargeInfo.FirstOrDefaultAsync(p => !p.IsDelete && p.MarketId == market.Id && p.CurrentAccountCharge);
            if (accountCharge != null) return false;

            #endregion

            return true;
        }

        public async Task<MarketChargeInfoViewModel?> FillMarketChargeInfoViewModel(ulong userId)
        {
            #region Get Market

            var marketUser = await _context.MarketUser.Include(p => p.Market).FirstOrDefaultAsync(p => !p.IsDelete && p.UserId == userId);
            if (marketUser == null) return null;

            var market = await GetMarketByMarketId(marketUser.MarketId);
            if (market == null) return null;

            #endregion

            #region Fill View Model

            MarketChargeInfoViewModel model = new MarketChargeInfoViewModel()
            {
                ChargePrice = market.ActivationTariff,
                marketId = market.Id,
                MarketName = market.MarketName,
                MarketPersonalsInfoState = market.MarketPersonalsInfoState,
            };

            model.ChargeEndsAt = await _context.MarketChargeInfo.AsNoTracking()
                .Where(item => item.MarketId == market.Id && !item.IsDelete)
                .OrderByDescending(item => item.EndDate)
                .Select(item => (DateTime?)item.EndDate)
                .FirstOrDefaultAsync();

            if (model.ChargeEndsAt is { } endsAt)
                model.DaysOfCharge = Math.Max(0, (int)Math.Ceiling((endsAt - DateTime.Now).TotalDays));


            #endregion

            return model;
        }

        public async Task<InformationOfSellerStateViewModel> FillInformationOfSellerStateViewModel(ulong sellerId)
        {
            InformationOfSellerStateViewModel model = new InformationOfSellerStateViewModel();

            //Get market
            var market = await _context.Market.FirstOrDefaultAsync(p => !p.IsDelete && p.UserId == sellerId);

            //Reject Note
            var rejectNote = await _context.MarketPersonalInfo.FirstOrDefaultAsync(p => !p.IsDelete && p.MarketId == market.Id);

            if (rejectNote != null)
            {
                if (!string.IsNullOrEmpty(rejectNote.RejectDescription))
                {
                    model.RejectNote = rejectNote.RejectDescription;
                }
            }

            model.MarketPersonalsInfoState = market.MarketPersonalsInfoState;

            return model;
        }

        public async Task<bool> IsSellerMaster(ulong masterId)
        {
            return await _context.Market.AnyAsync(p => !p.IsDelete && p.UserId == masterId);
        }

        public async Task<string> GetSellersInfosState(ulong userId)
        {
            #region Get Market By Id 

            var market = await _context.MarketUser.Where(p => !p.IsDelete && p.UserId == userId).Select(p => p.Market).FirstOrDefaultAsync();
            if (market == null) return null;

            #endregion

            //If Seller Registers Now
            if (!await _context.Market.AnyAsync(p => !p.IsDelete && p.UserId == market.UserId)) return "NewUser";

            //If Seller State Is WatingForConfirm Informations
            if (await _context.Market.AnyAsync(p => p.UserId == market.UserId && !p.IsDelete && p.MarketPersonalsInfoState == Domain.Entities.Market.MarketPersonalsInfoState.WaitingForConfirmPersonalInformations)) return "WatingForConfirmInformations";
            if (market.MarketPersonalsInfoState == MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller) return "WaitingForCompleteInfoFromSeller";

            //If Seller State Is Waiting For Payed Money From Seller
            if (await _context.Market.AnyAsync(p => p.UserId == market.UserId && !p.IsDelete && p.MarketPersonalsInfoState == Domain.Entities.Market.MarketPersonalsInfoState.WaitingForPyedFromSeller)) return "WaitingForPyedFromSeller";

            //If Seller State Is Accepted And Active
            if (await _context.Market.AnyAsync(p => p.UserId == market.UserId && !p.IsDelete && p.MarketPersonalsInfoState == Domain.Entities.Market.MarketPersonalsInfoState.ActiveMarketAccount)) return "ActiveSellerAccount";

            //If Seller Informations State Is Accepted 
            if (await _context.Market.AnyAsync(p => p.UserId == market.UserId && !p.IsDelete && p.MarketPersonalsInfoState == Domain.Entities.Market.MarketPersonalsInfoState.AcceptedPersonalInformation)) return "AcceptedPersonalInformation";

            //If Seller Informations State Is DisActived 
            if (await _context.Market.AnyAsync(p => p.UserId == market.UserId && !p.IsDelete && p.MarketPersonalsInfoState == Domain.Entities.Market.MarketPersonalsInfoState.Rejected)) return "Rejected";

            //If Seller State Is DisActived
            if (await _context.Market.AnyAsync(p => p.UserId == market.UserId && !p.IsDelete && p.MarketPersonalsInfoState == Domain.Entities.Market.MarketPersonalsInfoState.DisAcctiveMarketAccount)) return "DisAcctiveSellerAccount";

            return "NewUser";
        }

        public async Task<AddSellerPersonalInfoResul> AddSellerPersonalInfo(AddSellerPersonalInfoViewModel info, ulong userId)
        {
            #region Data Validations

            if (!Window.Domain.Validation.NationalCodeText.IsValid(info.NationalCode))
                return AddSellerPersonalInfoResul.Faild;

            if (info.CompanyLogo is null || info.PhotoOfNationalCode is null || info.PhotoOfBusinessLicense is null
                || !SellerDocumentImage.TryNormalize(info.CompanyLogo, out var logo, out _)
                || !SellerDocumentImage.TryNormalize(info.PhotoOfBusinessLicense, out var license, out _)
                || !SellerDocumentImage.TryNormalize(info.PhotoOfNationalCode, out var national, out _))
                return AddSellerPersonalInfoResul.ImagesNotFound;

            await using var transaction = await _context.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            await _context.Database.ExecuteSqlRawAsync(
                "SELECT 1 FROM [Market] WITH (UPDLOCK, ROWLOCK) WHERE [UserId] = {0} AND [IsDelete] = 0",
                new object[] { userId });

            if (!await _context.Users.AnyAsync(p => p.Id == userId && !p.IsDelete))
            {
                return AddSellerPersonalInfoResul.Faild;
            }

            if (await _context.MarketPersonalInfo.AnyAsync(p => p.UserId == userId && !p.IsDelete))
            {
                return AddSellerPersonalInfoResul.Faild;
            }

            #endregion

            #region Add Personal Info 

            #region Get Market 

            var market = await _context.Market.FirstOrDefaultAsync(m => m.UserId == userId && !m.IsDelete);
            if (market is null) return AddSellerPersonalInfoResul.Faild;

            #endregion

            #region Fill Entities

            MarketPersonalInfo marketPersonalInfos = new MarketPersonalInfo
            {
                NationalCode = info.NationalCode,
                CompanyName = info.CompanyName,
                Resume = info.Resume,
                PeriodTimesOfWork = info.PeriodTimesOfWork,
                WorkAddress = info.WorkAddress,
                MarketPersonalsInfoState = MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller,
                UserId = userId,
                MarketId = market.Id,
                SellerType = info.SellerType,
                CountryId = info.CountryId,
                CityId = info.CityId,
                StateId = info.StateId,
            };

            #endregion

            #region Add Images

            var newImages = new List<string>();
            try
            {
                marketPersonalInfos.CompanyLogo = SaveProfileImage(logo!, isPrivate: false, newImages);
                marketPersonalInfos.PhotoOfBusinessLicense = SaveProfileImage(license!, isPrivate: true, newImages);
                marketPersonalInfos.PhotoOfNationalCode = SaveProfileImage(national!, isPrivate: true, newImages);
                await _context.MarketPersonalInfo.AddAsync(marketPersonalInfos);
                // Legacy Add stores the initial dossier, but does not submit it for review.
                market.MarketPersonalsInfoState = MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller;
                await _context.SaveChangesAsync();
                await transaction.CommitAsync();
            }
            catch (Exception error)
            {
                try { await transaction.RollbackAsync(); } catch { }
                foreach (var name in newImages) TryRemoveProfileImage(name);
                if (error is IOException or UnauthorizedAccessException or DbUpdateException)
                    return AddSellerPersonalInfoResul.Faild;
                throw;
            }

            #endregion

            #endregion

            return AddSellerPersonalInfoResul.Success;
        }

        public async Task<bool> IsExistSellerPersonalInformations(ulong userId)
        {
            var user = await _context.Users.AnyAsync(p => p.Id == userId && !p.IsDelete);
            if (user == null) return false;

            var userPersonalInfo = await _context.MarketPersonalInfo.FirstOrDefaultAsync(p => p.UserId == userId && !p.IsDelete && p.MarketPersonalsInfoState == MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller);
            if (userPersonalInfo == null) return false;

            return true;
        }

        public async Task<AddSellerLinksResult> AddSellerLinksFromSeller(AddSellerLinksViewModel links)
        {
            #region Model State Validations

            if (!await _context.Users.AnyAsync(p => p.Id == links.UserId && !p.IsDelete))
            {
                return AddSellerLinksResult.Faild;
            }

            #endregion

            #region Get Market 

            var market = await GetMarket(links.UserId.Value);
            if (market == null) return AddSellerLinksResult.Faild;

            #endregion

            #region Add Links Method 

            MarketLinks addSellerLinksViewModel = new MarketLinks
            {
                UserId = links.UserId.Value,
                LinkTitle = links.LinkTitle,
                LinkValue = links.LinkValue,
                MarketId = market.Id,
            };

            await using var transaction = await _context.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            await _context.MarketLinks.AddAsync(addSellerLinksViewModel);
            await SellerReviewTransition.ApplyAsync(_context, _smsNotifications, links.UserId.Value);
            await _context.SaveChangesAsync();

            #endregion

            await transaction.CommitAsync();
            return AddSellerLinksResult.Success;
        }

        public async Task UpdateSellerStateAfterEditPersonalInfo(ulong userId)
        {
            await using var transaction = await _context.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            await SellerReviewTransition.ApplyAsync(_context, _smsNotifications, userId);
            await _context.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        public async Task<List<AddSellerLinksViewModel>> GetSellerLinksForShowInAddSellerLinksPage(ulong userId)
        {
            return await _context.MarketLinks.Where(p => !p.IsDelete && p.UserId == userId)
                                    .Select(p => new AddSellerLinksViewModel
                                    {
                                        UserId = p.UserId,
                                        LinkTitle = p.LinkTitle,
                                        LinkValue = p.LinkValue,
                                        Id = p.Id
                                    }).ToListAsync();
        }

        public async Task<bool> IsExistAnySellerInfo(ulong userId)
        {
            return await _context.MarketPersonalInfo.AnyAsync(p => p.UserId == userId && !p.IsDelete);
        }

        public async Task<bool> DeleteSellerLink(ulong linkId, ulong userId)
        {
            var link = await _context.MarketLinks.FirstOrDefaultAsync(p => !p.IsDelete && p.UserId == userId && p.Id == linkId);
            if (link == null) return false;

            link.IsDelete = true;

            _context.MarketLinks.Update(link);
            await _context.SaveChangesAsync();

            return true;
        }

        public async Task<List<AddSellerWorkSampleViewModel>> GetSellerWorkSampleForShowInAddSellerLinksPage(ulong userId)
        {
            return await _context.MarketWorkSamle.Where(p => !p.IsDelete && p.UserId == userId)
                                    .Select(p => new AddSellerWorkSampleViewModel
                                    {
                                        UserId = p.UserId,
                                        WorkSampleImage = p.WorkSampleImage,
                                        WorkSampleTitle = p.WorkSampleTitle,
                                        Id = p.Id
                                    }).ToListAsync();
        }

        public async Task<AddSellerWorkSampleResult> AddSellerWorkSample(AddSellerWorkSampleViewModel workSample, IFormFile workSampleImage)
        {
            #region Data Validations 

            if (!await _context.Users.AnyAsync(p => !p.IsDelete && p.Id == workSample.UserId))
            {
                return AddSellerWorkSampleResult.Faild;
            }

            if (workSampleImage == null || !workSampleImage.IsImage())
            {
                return AddSellerWorkSampleResult.ImageNotFound;
            }

            #endregion

            #region Get Market 

            var market = await GetMarket(workSample.UserId.Value);
            if (market == null) return AddSellerWorkSampleResult.Faild;

            #endregion

            await using var transaction = await _context.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            #region Add Work Sample 

            MarketWorkSamle marketWorkSample = new MarketWorkSamle
            {
                UserId = workSample.UserId.Value,
                WorkSampleTitle = workSample.WorkSampleTitle,
                MarketId = market.Id,
            };

            #region Add Image

            if (workSampleImage != null && workSampleImage.IsImage())
            {
                var imageName = CodeGenerator.GenerateUniqCode() + Path.GetExtension(workSampleImage.FileName);
                workSampleImage.AddImageToServer(imageName, FilePaths.SellerInfoPathServer, 270, 270, FilePaths.SellerInfoPathThumbServer);
                marketWorkSample.WorkSampleImage = imageName;
            }

            #endregion

            await _context.MarketWorkSamle.AddAsync(marketWorkSample);
            await _context.SaveChangesAsync();

            #endregion

            await SellerReviewTransition.ApplyAsync(_context, _smsNotifications, workSample.UserId.Value);
            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            return AddSellerWorkSampleResult.Success;
        }

        public async Task<bool> DeleteSellerWorkSample(ulong workSampleId, ulong userId)
        {
            var workSample = await _context.MarketWorkSamle.FirstOrDefaultAsync(p => !p.IsDelete && p.UserId == userId && p.Id == workSampleId);
            if (workSample == null) return false;

            workSample.IsDelete = true;

            _context.MarketWorkSamle.Update(workSample);
            await _context.SaveChangesAsync();

            return true;
        }

        public async Task<Market?> GetMarket(ulong userId)
        {
            return await _context.Market.FirstOrDefaultAsync(p => !p.IsDelete && p.UserId == userId);
        }

        public async Task<bool> IsUserFillAllOfPersonalInfoFiles(ulong userId)
        {
            var pesonalInfo = await _context.MarketPersonalInfo.FirstOrDefaultAsync(p => p.UserId == userId && !p.IsDelete && p.MarketPersonalsInfoState != MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller);
            if (pesonalInfo == null) return false;

            var sellerLinks = await _context.MarketLinks.FirstOrDefaultAsync(p => p.UserId == userId && !p.IsDelete);
            if (sellerLinks == null) return false;

            var sellerWorkSample = await _context.MarketWorkSamle.FirstOrDefaultAsync(p => p.UserId == userId && !p.IsDelete);
            if (sellerWorkSample == null) return false;

            return true;
        }

        public async Task<bool> IsUserJustFillUserPersonalInfo(ulong userId)
        {
            var pesonalInfo = await _context.MarketPersonalInfo.FirstOrDefaultAsync(p => p.UserId == userId && !p.IsDelete && p.MarketPersonalsInfoState == MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller);
            if (pesonalInfo == null) return false;

            var sellerLinks = await _context.MarketLinks.FirstOrDefaultAsync(p => p.UserId == userId && !p.IsDelete);
            if (sellerLinks != null) return false;

            var sellerWorkSample = await _context.MarketWorkSamle.FirstOrDefaultAsync(p => p.UserId == userId && !p.IsDelete);
            if (sellerWorkSample != null) return false;

            return true;
        }

        public async Task<bool> IsUserJustFillUserPersonalLinks(ulong userId)
        {
            var pesonalInfo = await _context.MarketPersonalInfo.FirstOrDefaultAsync(p => p.UserId == userId && !p.IsDelete && p.MarketPersonalsInfoState == MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller); ;
            if (pesonalInfo == null) return false;

            var sellerLinks = await _context.MarketLinks.FirstOrDefaultAsync(p => p.UserId == userId && !p.IsDelete);
            if (sellerLinks == null) return false;

            var sellerWorkSample = await _context.MarketWorkSamle.FirstOrDefaultAsync(p => p.UserId == userId && !p.IsDelete);
            if (sellerWorkSample != null) return false;

            return true;
        }

        public async Task<bool> SendSMSForSellerForSeenProfile(ulong userId)
        {
            #region Validation User

            var user = await _context.Users.FirstOrDefaultAsync(p => p.Id == userId && !p.IsDelete);
            if (user == null) return false;

            var sellerPersonalInfo = await _context.MarketPersonalInfo.Include(p => p.Market).FirstOrDefaultAsync(p => p.UserId == userId && !p.IsDelete && p.MarketPersonalsInfoState != MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller);
            if (sellerPersonalInfo == null) return false;

            var sellerLinks = await _context.MarketLinks.Where(p => p.UserId == userId && !p.IsDelete).ToListAsync();
            if (sellerLinks == null) return false;

            var sellerWorkSamples = await _context.MarketWorkSamle.Where(p => p.UserId == userId && !p.IsDelete).ToListAsync();
            if (sellerWorkSamples == null) return false;

            #endregion

            #region Get Allet Text Message

            var text = await _context.SiteSettings.FirstOrDefaultAsync();
            if (text != null)
            {
                var message = text.AlertForSellerForSeenProfile;
                await _smsService.SendSimpleSMS(user.Mobile, message);
            }

            #endregion

            return true;
        }

        public async Task<bool> SendSMSForDisActiveUsers(ulong marketId, bool threetoday, bool day, bool fifteenday)
        {
            #region Validation Market

            var market = await _context.Market.Include(p => p.User).FirstOrDefaultAsync(p => !p.IsDelete && p.Id == marketId);
            if (market == null) return false;

            #endregion

            #region Get Allet Text Message

            var text = await _context.SiteSettings.FirstOrDefaultAsync();
            if (text != null)
            {

                if (threetoday == true)
                {
                    var message = text.SMSForDisActiveFrom3Day;
                    await _smsService.SendSimpleSMS(market.User.Mobile, message);
                }

                if (day == true)
                {
                    var message = text.SMSForDisActiveFromToday;
                    await _smsService.SendSimpleSMS(market.User.Mobile, message);
                }

                if (fifteenday == true)
                {
                    var message = text.SMSForDisActiveFrom15Day;
                    await _smsService.SendSimpleSMS(market.User.Mobile, message);
                }

            }

            #endregion

            return true;
        }


        public async Task LogForSellerVisitProfile(ulong userId)
        {
            #region Fill Model

            LogForVisitSellerProfile model = new LogForVisitSellerProfile()
            {
                CreateDate = DateTime.Now,
                IsDelete = false,
                UserId = userId
            };

            #endregion

            #region Add Method

            await _context.LogForVisitSellerProfiles.AddAsync(model);
            await _context.SaveChangesAsync();

            #endregion
        }

        //Check That Is Exist Any Market By This Seller Id
        public async Task<bool> CheckThatIsExistAnyMarketByThisSellerId(ulong sellerId)
        {
            #region Get Market By Id 

            var market = await _context.MarketUser.Where(p => !p.IsDelete && p.UserId == sellerId).Select(p => p.Market).FirstOrDefaultAsync();
            if (market == null) return false;

            #endregion

            return true;
        }

        public Task<ListOfPersonalInfoViewModel> FillListOfPersonalInfoViewModel(ulong userId)
            => FillPersonalInfoViewModel(userId, includeIncomplete: false, requireOwner: false);

        public async Task<ListOfPersonalInfoViewModel> FillOwnerPersonalInfoViewModel(ulong userId)
        {
            var isOwner = await _context.Market.AnyAsync(p => !p.IsDelete && p.UserId == userId);
            if (!isOwner) return null;

            return await FillPersonalInfoViewModel(userId, includeIncomplete: true, requireOwner: true);
        }

        private async Task<ListOfPersonalInfoViewModel> FillPersonalInfoViewModel(ulong userId, bool includeIncomplete, bool requireOwner)
        {
            #region Validation User

            var user = await _context.Users.FirstOrDefaultAsync(p => p.Id == userId && !p.IsDelete);
            if (user == null) return null;

            var profileQuery = _context.MarketPersonalInfo.AsNoTracking()
                .Include(p => p.Market)
                .Where(p => p.UserId == userId && !p.IsDelete);
            if (requireOwner)
                profileQuery = profileQuery.Where(p => !p.Market.IsDelete && p.Market.UserId == userId);
            if (!includeIncomplete)
                profileQuery = profileQuery.Where(p => p.MarketPersonalsInfoState != MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller);

            var sellerPersonalInfo = await profileQuery.FirstOrDefaultAsync();
            if (sellerPersonalInfo == null) return null;

            var sellerLinks = await _context.MarketLinks.Where(p => p.UserId == userId && !p.IsDelete).ToListAsync();
            if (sellerLinks == null) return null;

            var sellerWorkSamples = await _context.MarketWorkSamle.Where(p => p.UserId == userId && !p.IsDelete).ToListAsync();
            if (sellerWorkSamples == null) return null;

            #endregion

            #region Fill View Model 

            ListOfPersonalInfoViewModel model = new ListOfPersonalInfoViewModel
            {
                CompanyLogo = sellerPersonalInfo.CompanyLogo,
                CompanyName = sellerPersonalInfo.CompanyName,
                NationalCode = sellerPersonalInfo.NationalCode,
                PeriodTimesOfWork = sellerPersonalInfo.PeriodTimesOfWork,
                PhotoOfBusinessLicense = sellerPersonalInfo.PhotoOfBusinessLicense,
                PhotoOfNationalCode = sellerPersonalInfo.PhotoOfNationalCode,
                Resume = sellerPersonalInfo.Resume,
                WorkAddress = sellerPersonalInfo.WorkAddress,
                RejectedNote = sellerPersonalInfo.RejectDescription,
                MarketPersonalsInfoState = sellerPersonalInfo.Market.MarketPersonalsInfoState,
                SellerType = sellerPersonalInfo.SellerType,
                CountryId = sellerPersonalInfo.CountryId ?? 0,
                StateId = sellerPersonalInfo.StateId ?? 0,
                CityId = sellerPersonalInfo.CityId ?? 0,
                ActivationTariff = await _context.Market.Where(p => !p.IsDelete && p.UserId == userId).Select(p => p.ActivationTariff).FirstOrDefaultAsync(),
                SelersPersonalVideos = await _context.SelersPersonalVideos.AsNoTracking().FirstOrDefaultAsync(p=> !p.IsDelete && p.UserId == userId)
            };

            model.MarketWorkSamples = await _context.MarketWorkSamle.Where(p => !p.IsDelete && p.UserId == userId)
                                        .Select(p => new AddSellerWorkSampleViewModel
                                        {
                                            UserId = userId,
                                            Id = p.Id,
                                            WorkSampleImage = p.WorkSampleImage,
                                            WorkSampleTitle = p.WorkSampleTitle
                                        }).ToListAsync();

            model.MarketLinks = await _context.MarketLinks.Where(p => !p.IsDelete && p.UserId == userId)
                                       .Select(p => new AddSellerLinksViewModel
                                       {
                                           UserId = userId,
                                           Id = p.Id,
                                           LinkTitle = p.LinkTitle,
                                           LinkValue = p.LinkValue
                                       }).ToListAsync();

            model.MarketChargeInfos = await _context.MarketChargeInfo.Where(p => !p.IsDelete && p.UserId == userId).ToListAsync();

            #region Initial Scores

            AddScoreToTheSellerViewModel score = new AddScoreToTheSellerViewModel();

            #region Keyfiate Kar

            var sellerScores = await _context.ScoreForMarkets
                                       .AsNoTracking()
                                       .Where(p => !p.IsDelete && p.UserId == userId)
                                       .ToListAsync();

            if (sellerScores != null && sellerScores.Any())
            {
                var sum = sellerScores.Sum(p => p.Score);
                var count = sellerScores.Count();
                int res = sum / count;

                score.KeyfiateKar = res;
            }

            #endregion

            #region sehat

            var sehat = await _context.SehateEtelaAt
                                                .AsNoTracking()
                                                .Where(p => !p.IsDelete && p.UserId == userId)
                                                .ToListAsync();

            if (sehat != null && sehat.Any())
            {
                score.SehateEtelaAt = sehat.Sum(p => p.Score) / sehat.Count();
            }

            #endregion

            #region pasazForosh

            var pasazForosh = await _context.KhadamatePasAzForosh
                                                       .AsNoTracking()
                                                       .Where(p => !p.IsDelete && p.UserId == userId)
                                                       .ToListAsync();

            if (pasazForosh != null && pasazForosh.Any())
            {
                score.KhadamatePasAzForosh = pasazForosh.Sum(p => p.Score) / pasazForosh.Count();
            }

            #endregion

            #region pasokh Goie

            var pasokhGoie = await _context.PasokhGoie
                                         .AsNoTracking()
                                         .Where(p => !p.IsDelete && p.UserId == userId)
                                         .ToListAsync();

            if (pasokhGoie != null && pasokhGoie.Any())
            {
                score.PasokhGoie = pasokhGoie.Sum(p => p.Score) / pasokhGoie.Count();
            }

            #endregion

            #region taAhode Zaman

            var taAhodeZaman = await _context.TaAhodeZamaneTahvil
                                                      .AsNoTracking()
                                                      .Where(p => !p.IsDelete && p.UserId == userId)
                                                      .ToListAsync();

            if (taAhodeZaman != null && taAhodeZaman.Any())
            {
                score.TaAhodZamaneTahvil = taAhodeZaman.Sum(p => p.Score) / taAhodeZaman.Count();
            }

            #endregion

            if (score != null)
            {
                model.Score = score;
            }

            #endregion

            #endregion

            return model;
        }

        public async Task<ListOfPersonalInfoForInquiryViewModel> FillListOfPersonalInfoForInquiryViewModel(ulong userId)
        {
            #region Validation User

            var user = await _context.Users.FirstOrDefaultAsync(p => p.Id == userId && !p.IsDelete);
            if (user == null) return null;

            var sellerPersonalInfo = await _context.MarketPersonalInfo.Include(p => p.Market).FirstOrDefaultAsync(p => p.UserId == userId && !p.IsDelete && p.MarketPersonalsInfoState != MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller);
            if (sellerPersonalInfo == null) return null;

            var sellerLinks = await _context.MarketLinks.Where(p => p.UserId == userId && !p.IsDelete).ToListAsync();
            if (sellerLinks == null) return null;

            var sellerWorkSamples = await _context.MarketWorkSamle.Where(p => p.UserId == userId && !p.IsDelete).ToListAsync();
            if (sellerWorkSamples == null) return null;

            #endregion

            #region Fill View Model 

            ListOfPersonalInfoForInquiryViewModel model = new ListOfPersonalInfoForInquiryViewModel
            {
                CompanyLogo = sellerPersonalInfo.CompanyLogo,
                CompanyName = sellerPersonalInfo.CompanyName,
                PeriodTimesOfWork = sellerPersonalInfo.PeriodTimesOfWork,
                PhotoOfBusinessLicense = sellerPersonalInfo.PhotoOfBusinessLicense,
                PhotoOfNationalCode = sellerPersonalInfo.PhotoOfNationalCode,
                Resume = sellerPersonalInfo.Resume,
                WorkAddress = sellerPersonalInfo.WorkAddress,
            };

            model.MarketWorkSamples = await _context.MarketWorkSamle.Where(p => !p.IsDelete && p.UserId == userId)
                                        .Select(p => new AddSellerWorkSampleViewModel
                                        {
                                            UserId = userId,
                                            Id = p.Id,
                                            WorkSampleImage = p.WorkSampleImage,
                                            WorkSampleTitle = p.WorkSampleTitle
                                        }).ToListAsync();

            model.MarketLinks = await _context.MarketLinks.Where(p => !p.IsDelete && p.UserId == userId)
                                       .Select(p => new AddSellerLinksViewModel
                                       {
                                           UserId = userId,
                                           Id = p.Id,
                                           LinkTitle = p.LinkTitle,
                                           LinkValue = p.LinkValue
                                       }).ToListAsync();

            #endregion

            return model;
        }


        public async Task<bool> AddSellerWorkSampleInModal(AddSellerWorkSampleViewModel workSample)
        {
            #region Data Validations 

            if (!await _context.Users.AnyAsync(p => !p.IsDelete && p.Id == workSample.UserId))
            {
                return false;
            }

            #endregion

            #region Get market 

            var market = await GetMarket(workSample.UserId.Value);
            if (market == null) return false;

            #endregion

            await using var transaction = await _context.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            #region Add Work Sample 

            MarketWorkSamle sellerWorkSample = new MarketWorkSamle
            {
                UserId = workSample.UserId.Value,
                WorkSampleTitle = workSample.WorkSampleTitle,
                WorkSampleImage = workSample.WorkSampleImage,
                MarketId = market.Id,
            };

            await _context.MarketWorkSamle.AddAsync(sellerWorkSample);
            await _context.SaveChangesAsync();

            #endregion

            await SellerReviewTransition.ApplyAsync(_context, _smsNotifications, workSample.UserId.Value);
            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            return true;
        }

        public async Task<UpdateSellerPersonalInfoResul> UpdateSellerPersonalInfoFromSellerPanel(ListOfPersonalInfoViewModel info, ulong userId, bool submitForReview = false)
        {
            #region Data Validations

            if (!Window.Domain.Validation.NationalCodeText.IsValid(info.NationalCode))
                return UpdateSellerPersonalInfoResul.Faild;

            if (!await _context.Users.AnyAsync(p => p.Id == userId && !p.IsDelete))
            {
                return UpdateSellerPersonalInfoResul.Faild;
            }

            #endregion

            #region update Personal Info 

            #region Get Personal Info 

            await using var reviewTransaction = await _context.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            if (submitForReview)
            {
                await _context.Database.ExecuteSqlRawAsync(
                    "SELECT 1 FROM [Market] WITH (UPDLOCK, ROWLOCK) WHERE [UserId] = {0} AND [IsDelete] = 0",
                    new object[] { userId });
            }

            var market = await _context.Market.FirstOrDefaultAsync(m => m.UserId == userId && !m.IsDelete);
            if (market == null) return UpdateSellerPersonalInfoResul.NotFound;

            // Eligibility is derived from the owned market state before any profile row
            // or file is written. This also covers owners without a profile row.
            if (submitForReview)
            {
                // A retry after a successful submit in the same cycle is idempotent.
                if (market.MarketPersonalsInfoState == MarketPersonalsInfoState.WaitingForConfirmPersonalInformations)
                    return UpdateSellerPersonalInfoResul.Success;

                if (market.MarketPersonalsInfoState is not (MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller
                    or MarketPersonalsInfoState.Rejected))
                    return UpdateSellerPersonalInfoResul.SubmissionNotAllowed;
            }

            var sellerPersonalInfo = await _context.MarketPersonalInfo.Include(p => p.Market).FirstOrDefaultAsync(p => p.UserId == userId && !p.IsDelete && !p.Market.IsDelete && p.Market.UserId == userId);
            var isNewProfile = sellerPersonalInfo == null;

            if (isNewProfile)
            {
                if (!submitForReview) return UpdateSellerPersonalInfoResul.NotFound;

                sellerPersonalInfo = new MarketPersonalInfo
                {
                    UserId = userId,
                    MarketId = market.Id,
                    MarketPersonalsInfoState = MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller
                };
                _context.MarketPersonalInfo.Add(sellerPersonalInfo);
            }

            #endregion

            var replacements = new (IFormFile? File, string? Previous, Action<string> SetName, bool IsPrivate)[]
            {
                (info.ImageCompanyLogo, sellerPersonalInfo.CompanyLogo, name => sellerPersonalInfo.CompanyLogo = name, false),
                (info.ImageOfBusinessLicense, sellerPersonalInfo.PhotoOfBusinessLicense, name => sellerPersonalInfo.PhotoOfBusinessLicense = name, true),
                (info.ImageOfNationalCode, sellerPersonalInfo.PhotoOfNationalCode, name => sellerPersonalInfo.PhotoOfNationalCode = name, true)
            };
            if (isNewProfile && replacements.Any(image => image.File is null))
                return UpdateSellerPersonalInfoResul.ImagesNotFound;
            for (var i = 0; i < replacements.Length; i++)
            {
                var replacement = replacements[i];
                if (replacement.File is null) continue;
                if (!SellerDocumentImage.TryNormalize(replacement.File, out var normalized, out _))
                    return UpdateSellerPersonalInfoResul.ImagesNotFound;
                replacement.File = normalized;
                replacements[i] = replacement;
            }

            #region Detect a real change and the review cycle

            var hasChanges = isNewProfile
                || sellerPersonalInfo.NationalCode != info.NationalCode
                || sellerPersonalInfo.CompanyName != info.CompanyName
                || sellerPersonalInfo.Resume != info.Resume
                || sellerPersonalInfo.PeriodTimesOfWork != info.PeriodTimesOfWork
                || sellerPersonalInfo.WorkAddress != info.WorkAddress
                || sellerPersonalInfo.SellerType != info.SellerType
                || sellerPersonalInfo.CountryId != info.CountryId
                || sellerPersonalInfo.CityId != info.CityId
                || sellerPersonalInfo.StateId != info.StateId
                || replacements.Any(image => image.File != null);

            if (!hasChanges && !submitForReview)
                return UpdateSellerPersonalInfoResul.Success;

            #endregion

            #region Fill Entities

            sellerPersonalInfo.NationalCode = info.NationalCode;
            sellerPersonalInfo.CompanyName = info.CompanyName;

            sellerPersonalInfo.Resume = info.Resume;
            sellerPersonalInfo.PeriodTimesOfWork = info.PeriodTimesOfWork;
            sellerPersonalInfo.WorkAddress = info.WorkAddress;
            sellerPersonalInfo.SellerType = info.SellerType;
            sellerPersonalInfo.CountryId = info.CountryId;
            sellerPersonalInfo.CityId = info.CityId;
            sellerPersonalInfo.StateId = info.StateId;

            #endregion

            var newImages = new List<string>();

            try
            {
                foreach (var replacement in replacements)
                {
                    if (replacement.File == null) continue;

                    replacement.SetName(SaveProfileImage(replacement.File, replacement.IsPrivate, newImages));
                }
                await _context.SaveChangesAsync();

                if (submitForReview && !market.FirstMonthTariff.HasValue
                    && !market.ReviewSubmittedAtUtc.HasValue
                    && !await _context.MarketChargeInfo.AnyAsync(item => item.MarketId == market.Id && !item.IsDelete))
                {
                    market.FirstMonthTariff = await _context.SiteSettings
                        .Where(item => !item.IsDelete).OrderBy(item => item.Id)
                        .Select(item => item.SellerFirstMonthTariff).FirstOrDefaultAsync();
                }

                await SellerReviewTransition.ApplyAsync(_context, _smsNotifications, userId, force: submitForReview);
                await _context.SaveChangesAsync();

                await reviewTransaction.CommitAsync();
            }
            catch (Exception error)
            {
                try { await reviewTransaction.RollbackAsync(); } catch { /* already rolled back */ }
                // Cleanup targets only the files created by this attempt; never hide an unexpected cause.
                foreach (var name in newImages) TryRemoveProfileImage(name);
                if (error is IOException or UnauthorizedAccessException or DbUpdateException or SixLabors.ImageSharp.ImageFormatException)
                    return UpdateSellerPersonalInfoResul.Faild;
                throw;
            }

            foreach (var replacement in replacements)
                if (replacement.File != null) TryRemoveProfileImage(replacement.Previous);

            #endregion
            return UpdateSellerPersonalInfoResul.Success;
        }

        private static string SaveProfileImage(IFormFile normalized, bool isPrivate, List<string> newImages)
        {
            var name = (isPrivate ? "private-" : string.Empty) + Guid.NewGuid().ToString("N") + ".jpg";
            newImages.Add(name);
            if (isPrivate)
                SellerDocumentImage.Save(normalized, name, FilePaths.SellerPrivateDocumentPathServer);
            else
                SellerDocumentImage.Save(normalized, name, FilePaths.SellerInfoPathServer, FilePaths.SellerInfoPathThumbServer);
            return name;
        }

        private static void TryRemoveProfileImage(string? name)
        {
            if (string.IsNullOrWhiteSpace(name) || Path.GetFileName(name) != name) return;
            try
            {
                if (SellerPrivateDocument.IsPrivateName(name))
                    File.Delete(Path.Combine(FilePaths.SellerPrivateDocumentPathServer, name));
                else
                    name.DeleteImage(FilePaths.SellerInfoPathServer, FilePaths.SellerInfoPathThumbServer);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                System.Diagnostics.Trace.TraceWarning("Seller profile image cleanup failed: {0}", error.GetType().Name);
            }
        }

        public async Task<bool> CheckUserCharge(ulong UserId)
        {
            var market = await _context.MarketUser
                .Include(p => p.Market)
                .Where(p => !p.IsDelete && p.UserId == UserId)
                .Select(p => p.Market)
                .FirstOrDefaultAsync();
            if (market == null) return false;

            if (market.MarketPersonalsInfoState is MarketPersonalsInfoState.ActiveMarketAccount
                or MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller)
            {
                var latestCharge = await _context.MarketChargeInfo
                    .Where(p => !p.IsDelete && p.MarketId == market.Id)
                    .OrderByDescending(p => p.EndDate)
                    .FirstOrDefaultAsync();

                if (latestCharge != null && latestCharge.EndDate < DateTime.Now)
                {
                    latestCharge.CurrentAccountCharge = false;
                    market.MarketPersonalsInfoState = MarketPersonalsInfoState.DisAcctiveMarketAccount;

                    var sellerInfo = await _context.MarketPersonalInfo
                        .FirstOrDefaultAsync(p => !p.IsDelete && p.MarketId == market.Id && p.UserId == UserId);
                    if (sellerInfo != null)
                        sellerInfo.MarketPersonalsInfoState = MarketPersonalsInfoState.DisAcctiveMarketAccount;

                    await _context.SaveChangesAsync();
                }
            }

            return true;
        }
        #endregion

        #region Admin Side

        public async Task<Market?> GetMarketByMarketId(ulong marketId)
        {
            return await _context.Market
                                 .AsNoTracking()
                                 .FirstOrDefaultAsync(p => !p.IsDelete && p.Id == marketId);
        }

        public async Task<bool> ChangeMarketStateFromAdminPanel(ListOfPersonalInfoViewModel model, ulong marketId)
        {
            if (!Enum.IsDefined(model.MarketPersonalsInfoState)
                || model.ActivationTariff < 0
                || (model.MarketPersonalsInfoState == MarketPersonalsInfoState.Rejected
                    && string.IsNullOrWhiteSpace(model.RejectedNote)))
                return false;

            await using var transaction = await _context.Database.BeginTransactionAsync();
            await _context.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM [Market] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {marketId} AND [IsDelete] = 0");
            var market = await _context.Market.SingleOrDefaultAsync(item => item.Id == marketId && !item.IsDelete);
            if (market == null) return false;
            await _context.Entry(market).ReloadAsync();
            if (market.IsDelete) return false;
            if (model.ExpectedMarketState.HasValue &&
                (market.MarketPersonalsInfoState != model.ExpectedMarketState || market.ReviewCycleId != model.ExpectedReviewCycle))
                return false;
            if (model.RequirePendingReview &&
                (market.MarketPersonalsInfoState != MarketPersonalsInfoState.WaitingForConfirmPersonalInformations
                 || market.ReviewCycleId != model.ExpectedReviewCycle))
                return false;

            var info = await _context.MarketPersonalInfo
                .FirstOrDefaultAsync(p => !p.IsDelete && p.MarketId == market.Id && p.UserId == market.UserId);
            if (info == null) return false;

            var nextState = model.MarketPersonalsInfoState;
            if (model.ExpectedMarketState.HasValue)
            {
                if (nextState == MarketPersonalsInfoState.ActiveMarketAccount &&
                    !await _context.MarketChargeInfo.AnyAsync(item => item.MarketId == market.Id && !item.IsDelete && item.EndDate >= DateTime.Now))
                    return false;

                if (nextState == MarketPersonalsInfoState.WaitingForPyedFromSeller && market.FirstMonthPaymentReference is not null &&
                    !await _context.MarketChargeInfo.AnyAsync(item => item.MarketId == market.Id && !item.IsDelete))
                    return false;
            }
            var renewalTariff = nextState == MarketPersonalsInfoState.Rejected ? market.ActivationTariff : model.ActivationTariff;
            if (nextState == MarketPersonalsInfoState.AcceptedPersonalInformation)
            {
                if (market.MarketPersonalsInfoState == MarketPersonalsInfoState.ActiveMarketAccount)
                    return false;

                var hasPriorPeriod = await _context.MarketChargeInfo.AnyAsync(item => item.MarketId == market.Id && !item.IsDelete);
                if (!hasPriorPeriod && (market.FirstMonthTariff.HasValue ||
                    (market.ReviewSubmittedAtUtc.HasValue &&
                     market.MarketPersonalsInfoState == MarketPersonalsInfoState.WaitingForConfirmPersonalInformations)))
                {
                    var paid = market.FirstMonthPaymentReference is not null;
                    if (!paid)
                    {
                        if (market.FirstMonthAuthority is not null && market.FirstMonthTariff != model.ActivationTariff)
                            return false;

                        market.FirstMonthTariff = model.ActivationTariff;
                        renewalTariff = 0;
                    }

                    if (paid || market.FirstMonthTariff == 0)
                    {
                        if (await _context.MarketChargeInfo.AnyAsync(item => item.MarketId == market.Id && !item.IsDelete))
                            return false;
                        SellerFirstMonth.Activate(_context, market, info, market.FirstMonthTariff.Value);
                        nextState = MarketPersonalsInfoState.ActiveMarketAccount;
                    }
                    else
                    {
                        nextState = MarketPersonalsInfoState.WaitingForPyedFromSeller;
                        renewalTariff = market.FirstMonthTariff.Value;
                    }
                }
            }

            if (model.ExpectedMarketState.HasValue && nextState != model.ExpectedMarketState.Value && _smsNotifications is not null)
            {
                var mobile = await _context.Users.Where(user => user.Id == market.UserId
                        && !user.IsDelete && !user.IsBan && user.IsMobileConfirm
                        && !EF.Property<bool>(user, MobileLoginKey.Excluded))
                    .Select(user => user.Mobile)
                    .SingleOrDefaultAsync();
                if (MobileNumber.Normalize(mobile) is { } recipient)
                {
                    var companyName = string.IsNullOrWhiteSpace(info.CompanyName) ? market.MarketName : info.CompanyName.Trim();
                    var statusLabel = nextState switch
                    {
                        MarketPersonalsInfoState.AcceptedPersonalInformation or MarketPersonalsInfoState.WaitingForPyedFromSeller
                            => "تأییدشده، در انتظار پرداخت",
                        MarketPersonalsInfoState.ActiveMarketAccount => "فعال",
                        MarketPersonalsInfoState.DisAcctiveMarketAccount => "غیرفعال",
                        MarketPersonalsInfoState.Rejected => "نیازمند اصلاح",
                        MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller => "در انتظار تکمیل اطلاعات",
                        _ => "در انتظار بررسی"
                    };
                    await _smsNotifications.EnqueueAsync(SmsNotificationKind.SellerInformationStatusChanged,
                        $"SellerInformationStatusChanged:{market.Id}:{Guid.NewGuid():N}", recipient,
                        companyName is { Length: > 200 } ? companyName[..200] : companyName,
                        statusLabel, recipientUserId: market.UserId);
                }
            }

            market.MarketPersonalsInfoState = nextState;
            market.ActivationTariff = renewalTariff;
            info.MarketPersonalsInfoState = nextState;
            info.RejectDescription = model.MarketPersonalsInfoState == MarketPersonalsInfoState.Rejected
                ? model.RejectedNote?.Trim()
                : null;

            _context.Market.Update(market);
            _context.MarketPersonalInfo.Update(info);
            await _context.SaveChangesAsync();
            await transaction.CommitAsync();
            return true;
        }

        public async Task<List<MarketPersonalInfo>?> WaitingForAcceptSellerPErsonalInfos()
        {
            return await _context.MarketPersonalInfo
                .Include(u => u.User)
                .Include(p => p.Market)
                .Where(p => !p.IsDelete && p.MarketPersonalsInfoState == MarketPersonalsInfoState.WaitingForConfirmPersonalInformations)
                .OrderByDescending(p => p.CreateDate)
                .ToListAsync();
        }


        public async Task<ListOfSellersInfoViewModel> FilterPersonalInfo(ListOfSellersInfoViewModel filter)
        {
            var query = from market in _context.Market.AsNoTracking()
                        where !market.IsDelete && !market.User.IsDelete
                        from profile in _context.MarketPersonalInfo
                            .Where(info => !info.IsDelete && info.MarketId == market.Id && info.UserId == market.UserId)
                            .OrderByDescending(info => info.Id)
                            .Take(1).DefaultIfEmpty()
                        select new
                        {
                            Market = market,
                            market.User,
                            Profile = profile,
                            CreateDate = profile == null ? market.CreateDate : profile.CreateDate
                        };

            if (filter.MarketPersonalsInfoState is MarketPersonalsInfoState.WaitingForPyedFromSeller
                or MarketPersonalsInfoState.AcceptedPersonalInformation)
                query = query.Where(item => item.Market.MarketPersonalsInfoState == MarketPersonalsInfoState.WaitingForPyedFromSeller
                    || item.Market.MarketPersonalsInfoState == MarketPersonalsInfoState.AcceptedPersonalInformation);
            else if (filter.MarketPersonalsInfoState.HasValue)
                query = query.Where(item => item.Market.MarketPersonalsInfoState == filter.MarketPersonalsInfoState.Value);

            if (!string.IsNullOrWhiteSpace(filter.MarketName))
                query = query.Where(item => item.Market.MarketName.Contains(filter.MarketName.Trim()));

            if (filter.PaymentStatus == "paid")
                query = query.Where(item => item.Market.FirstMonthPaymentReference != null);
            else if (filter.PaymentStatus == "unpaid")
                query = query.Where(item => item.Market.FirstMonthTariff > 0 && item.Market.FirstMonthPaymentReference == null);
            else if (filter.PaymentStatus == "free")
                query = query.Where(item => item.Market.FirstMonthTariff == 0);

            if (filter.SellerType.HasValue)
                query = query.Where(item => item.Profile != null && item.Profile.SellerType == filter.SellerType.Value);

            #region filter

            if ((!string.IsNullOrEmpty(filter.Mobile)))
            {
                query = query.Where(u => u.User.Mobile.Contains(filter.Mobile));
            }
            if ((!string.IsNullOrEmpty(filter.Username)))
            {
                query = query.Where(u => u.User.Username.Contains(filter.Username));
            }

            if (TryParseSellerFilterDate(filter.FromDate, out var fromDate))
                query = query.Where(item => item.CreateDate >= fromDate);

            if (TryParseSellerFilterDate(filter.ToDate, out var toDate) && toDate.Date < DateTime.MaxValue.Date)
            {
                var nextDay = toDate.AddDays(1);
                query = query.Where(item => item.CreateDate < nextDay);
            }
            if (filter.CountryId.HasValue)
            {
                query = query.Where(p => p.Profile != null && p.Profile.CountryId == filter.CountryId);
            }

            if (filter.StateId.HasValue)
            {
                query = query.Where(p => p.Profile != null && p.Profile.StateId == filter.StateId);
            }

            if (filter.CityId.HasValue)
            {
                query = query.Where(p => p.Profile != null && p.Profile.CityId == filter.CityId);
            }

            #endregion

            #region paging

            var ordered = filter.OrderType == FilterUserViewModel.FilterUserOrderType.CreateDate_ASC
                ? query.OrderBy(item => item.CreateDate).ThenBy(item => item.Market.Id)
                : query.OrderByDescending(item => item.CreateDate).ThenByDescending(item => item.Market.Id);
            await filter.Paging(ordered.Select(item => new SellerListRow(
                item.Market, item.User, item.Profile != null)));

            #endregion

            return filter;
        }

        private static bool TryParseSellerFilterDate(string? value, out DateTime date)
        {
            date = default;
            if (string.IsNullOrWhiteSpace(value)) return false;
            var parts = value.Trim().Split('/');
            if (parts.Length != 3 || !int.TryParse(parts[0], out var year)
                || !int.TryParse(parts[1], out var month) || !int.TryParse(parts[2], out var day))
                return false;

            try
            {
                date = new DateTime(year, month, day, new PersianCalendar());
                return true;
            }
            catch (ArgumentOutOfRangeException)
            {
                return false;
            }
        }
        public async Task<LogForBrandsViewModel> FilterLogForBrands(LogForBrandsViewModel filter)
        {
            var query = _context.LogForBrands
           .Include(u => u.MainBrand)
           .Where(p => !p.IsDelete)
           .OrderByDescending(p => p.CreateDate)
           .AsQueryable();

            switch (filter.OrderType)
            {
                case FilterUserViewModel.FilterUserOrderType.CreateDate_DES:
                    query = query.OrderByDescending(u => u.CreateDate);
                    break;
                case FilterUserViewModel.FilterUserOrderType.CreateDate_ASC:
                    query = query.OrderBy(u => u.CreateDate);
                    break;
            }

            #region filter

            if ((!string.IsNullOrEmpty(filter.BrandName)))
            {
                query = query.Where(u => u.MainBrand.BrandName.Contains(filter.BrandName));
            }

            if (!string.IsNullOrEmpty(filter.FromDate))
            {
                var spliteDate = filter.FromDate.Split('/');
                int year = int.Parse(spliteDate[0]);
                int month = int.Parse(spliteDate[1]);
                int day = int.Parse(spliteDate[2]);
                DateTime fromDate = new DateTime(year, month, day, new PersianCalendar());

                query = query.Where(s => s.CreateDate >= fromDate);
            }

            if (!string.IsNullOrEmpty(filter.ToDate))
            {
                var spliteDate = filter.ToDate.Split('/');
                int year = int.Parse(spliteDate[0]);
                int month = int.Parse(spliteDate[1]);
                int day = int.Parse(spliteDate[2]);
                DateTime toDate = new DateTime(year, month, day, new PersianCalendar());

                query = query.Where(s => s.CreateDate <= toDate);
            }

            if (filter.CountryId.HasValue)
            {
                query = query.Where(p => p.CountryId == filter.CountryId);
            }

            if (filter.StateId.HasValue)
            {
                query = query.Where(p => p.StateId == filter.StateId);
            }

            if (filter.CityId.HasValue)
            {
                query = query.Where(p => p.CityId == filter.CityId);
            }

            #endregion

            #region paging

            await filter.Paging(query);

            #endregion

            return filter;
        }


        public async Task<FilterLogVisitSellerProfileViewModel> FilterLogVisitSellerProfile(FilterLogVisitSellerProfileViewModel filter)
        {
            var query = _context.LogForVisitSellerProfiles
           .Include(u => u.User)
           .ThenInclude(p => p.SellersPersonalInfos)
           .Where(p => !p.IsDelete)
           .OrderByDescending(p => p.CreateDate)
           .AsQueryable();

            switch (filter.OrderType)
            {
                case FilterUserViewModel.FilterUserOrderType.CreateDate_DES:
                    query = query.OrderByDescending(u => u.CreateDate);
                    break;
                case FilterUserViewModel.FilterUserOrderType.CreateDate_ASC:
                    query = query.OrderBy(u => u.CreateDate);
                    break;
            }

            #region filter

            if ((!string.IsNullOrEmpty(filter.SellerMobile)))
            {
                query = query.Where(u => u.User.Mobile.Contains(filter.SellerMobile));
            }

            if ((!string.IsNullOrEmpty(filter.Username)))
            {
                query = query.Where(u => u.User.Username.Contains(filter.Username));
            }

            if (filter.SellerId.HasValue)
            {
                #region Get Market By User Id 

                var marketPersons = await _context.MarketUser.FirstOrDefaultAsync(p => !p.IsDelete && p.UserId == filter.SellerId);

                var market = await _context.Market.FirstOrDefaultAsync(p => !p.IsDelete && p.Id == marketPersons.MarketId);

                #endregion

                query = query.Where(u => u.User.Id == market.UserId);
            }

            if (!string.IsNullOrEmpty(filter.FromDate))
            {
                var spliteDate = filter.FromDate.Split('/');
                int year = int.Parse(spliteDate[0]);
                int month = int.Parse(spliteDate[1]);
                int day = int.Parse(spliteDate[2]);
                DateTime fromDate = new DateTime(year, month, day, new PersianCalendar());

                query = query.Where(s => s.CreateDate >= fromDate);
            }

            if (!string.IsNullOrEmpty(filter.ToDate))
            {
                var spliteDate = filter.ToDate.Split('/');
                int year = int.Parse(spliteDate[0]);
                int month = int.Parse(spliteDate[1]);
                int day = int.Parse(spliteDate[2]);
                DateTime toDate = new DateTime(year, month, day, new PersianCalendar());

                query = query.Where(s => s.CreateDate <= toDate);
            }

            if (filter.CountryId.HasValue)
            {
                query = query.Where(p => p.User.SellersPersonalInfos.CountryId == filter.CountryId);
            }

            if (filter.StateId.HasValue)
            {
                query = query.Where(p => p.User.SellersPersonalInfos.StateId == filter.StateId);
            }

            if (filter.CityId.HasValue)
            {
                query = query.Where(p => p.User.SellersPersonalInfos.CityId == filter.CityId);
            }

            #endregion

            #region paging

            await filter.Paging(query);

            #endregion

            return filter;
        }

        public async Task<PersonalInfoDetailAdminSideViewModel> PersonalInfoDetail(ulong id)
        {
            #region Get Personal Info

            var personalInfo = await _context.MarketPersonalInfo.FirstOrDefaultAsync(p => p.Id == id && !p.IsDelete);

            #endregion

            #region Fill View Model

            PersonalInfoDetailAdminSideViewModel model = new PersonalInfoDetailAdminSideViewModel
            {
                UserId = personalInfo.UserId,
                User = await _context.Users.FirstOrDefaultAsync(p => p.Id == personalInfo.UserId && !p.IsDelete),
                CompanyLogo = personalInfo?.CompanyLogo,
                CompanyName = personalInfo?.CompanyName,
                NationalCode = personalInfo.NationalCode,
                PeriodTimesOfWork = personalInfo?.PeriodTimesOfWork,
                PhotoOfBusinessLicense = personalInfo?.PhotoOfBusinessLicense,
                PhotoOfNationalCode = personalInfo?.PhotoOfNationalCode,
                RejectedNote = personalInfo.RejectDescription,
                Resume = personalInfo.Resume,
                MarketLinks = await _context.MarketLinks.Where(p => p.UserId == personalInfo.UserId && !p.IsDelete).ToListAsync(),
                MarketWorkSamples = await _context.MarketWorkSamle.Where(p => p.UserId == personalInfo.UserId && !p.IsDelete).ToListAsync(),
                MarketPersonalsInfoState = personalInfo.MarketPersonalsInfoState,
                WorkAddress = personalInfo.WorkAddress
            };

            #endregion

            return model;
        }

        public async Task<FilterLogForInquiryViewModel> FilterLogForInquiryViewModel(FilterLogForInquiryViewModel filter)
        {
            var query = _context.LogForInquiry
           .Include(u => u.State)
           .Include(p => p.Country)
           .Include(p => p.City)
           .Where(p => !p.IsDelete)
           .OrderByDescending(p => p.CreateDate)
           .AsQueryable();

            switch (filter.OrderType)
            {
                case FilterUserViewModel.FilterUserOrderType.CreateDate_DES:
                    query = query.OrderByDescending(u => u.CreateDate);
                    break;
                case FilterUserViewModel.FilterUserOrderType.CreateDate_ASC:
                    query = query.OrderBy(u => u.CreateDate);
                    break;
            }

            #region filter

            var fromValid = Window.Domain.ViewModels.Admin.Log.FilterLogForInquiryViewModel.TryReadDate(filter.FromDate, out var fromDate);
            var toValid = Window.Domain.ViewModels.Admin.Log.FilterLogForInquiryViewModel.TryReadDate(filter.ToDate, out var toDate);
            if (!fromValid || !toValid || fromDate > toDate) query = query.Where(_ => false);
            if (fromDate.HasValue) query = query.Where(log => log.CreateDate >= fromDate.Value);
            if (toValid && toDate.HasValue)
            {
                var exclusiveEnd = toDate.Value.AddDays(1);
                query = query.Where(log => log.CreateDate < exclusiveEnd);
            }

            if (filter.CountryId.HasValue)
            {
                query = query.Where(p => p.CountryId == filter.CountryId);
            }

            if (filter.StateId.HasValue)
            {
                query = query.Where(p => p.StateId == filter.StateId);
            }

            if (filter.CityId.HasValue)
            {
                query = query.Where(p => p.CityId == filter.CityId);
            }

            if (filter.SellerType == Domain.Enums.SellerType.SellerType.Aluminium)
            {
                query = query.Where(p => p.SellerType == Domain.Enums.SellerType.SellerType.Aluminium);
            }

            if (filter.SellerType == Domain.Enums.SellerType.SellerType.UPVCAlminium)
            {
                query = query.Where(p => p.SellerType == Domain.Enums.SellerType.SellerType.UPVCAlminium);
            }

            if (filter.SellerType == Domain.Enums.SellerType.SellerType.UPC)
            {
                query = query.Where(p => p.SellerType == Domain.Enums.SellerType.SellerType.UPC);
            }

            #endregion

            #region paging

            await filter.Paging(query);

            #endregion

            return filter;
        }

        #endregion

        #region Site Side 

        //Update Seller Activation Tariff After Seen Seller Profile By User 
        public async Task UpdateSellerActivationTariff(ulong userId, bool listOfInquiry, bool sellerDetail)
        {
            var tariffValue = 0;

            #region Get Market By Seller Id 

            var market = await _context.Market
                                       .FirstOrDefaultAsync(p => !p.IsDelete && p.UserId == userId);

            #endregion

            #region Update Activation Tariff

            if (listOfInquiry == true)
            {
                var listOfInquiryTariff = await _context.SiteSettings
                                                        .AsNoTracking()
                                                        .Where(p => !p.IsDelete)
                                                        .Select(p => p.ChargeTariffAboutListOfInquiry)
                                                        .FirstOrDefaultAsync();
                if (listOfInquiryTariff != 0)
                {
                    tariffValue = listOfInquiryTariff;
                }
            }

            if (sellerDetail == true)
            {
                var sellerDetailTariff = await _context.SiteSettings
                                                        .AsNoTracking()
                                                        .Where(p => !p.IsDelete)
                                                        .Select(p => p.ChargeTariffAboutSellerDetail)
                                                        .FirstOrDefaultAsync();
                if (sellerDetailTariff != 0)
                {
                    tariffValue = sellerDetailTariff;
                }
            }

            market.ActivationTariff = market.ActivationTariff + tariffValue;

            _context.Market.Update(market);
            await _context.SaveChangesAsync();

            #endregion
        }

        #endregion
    }
}
