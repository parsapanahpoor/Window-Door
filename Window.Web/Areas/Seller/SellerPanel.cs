using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Window.Domain.Entities.Account;
using Window.Domain.Entities.Market;
using Window.Domain.ViewModels.Seller.PersonalInfo;
using Window.Web.Areas.Seller.Controllers;

namespace Window.Web.Areas.Seller;

public enum SellerNoticeLevel { Error, Warning, Info, Success }

public sealed record SellerLink(string Controller, string Action, string Label, string Icon)
{
    public bool IsStoreManagement => Controller == "SellerPersonalInfo" && Action == "PageOfManageSellerInformation";
}

public sealed record SellerNotice(SellerNoticeLevel Level, string Title, string Message,
    bool TranslateMessage = true, SellerLink? Action = null, StoreProfileProgress? Progress = null)
{
    public string Icon => Level switch
    {
        SellerNoticeLevel.Error => "fa-times-circle",
        SellerNoticeLevel.Warning => "fa-exclamation-triangle",
        SellerNoticeLevel.Info => "fa-info-circle",
        _ => "fa-check-circle"
    };
}

public sealed record SellerStoreStatus(string Label, string ShortLabel, string Style, string Icon);

public sealed record SellerPanel(User User, IReadOnlyList<SellerNotice> Notices, IReadOnlyList<SellerLink> ExtraLinks, SellerStoreStatus? StoreStatus, IReadOnlyList<SellerNotice> OperationNotices)
{
    public static IReadOnlyList<SellerLink> PrimaryLinks { get; } =
    [
        new("Home", "Index", "Dashboard", "fa-th-large"),
        new("ShopOrder", "ManageOrderPage", "Orders", "fa-shopping-cart"),
        new("Ticket", "FilterTickets", "Support", "fa-ticket")
    ];

    private static SellerStoreStatus ApprovalBadge(MarketPersonalsInfoState? state, bool hasCompleteProfile) => state switch
    {
        MarketPersonalsInfoState.WaitingForConfirmPersonalInformations => new("Store under review", "Store status short review", "review", "fa-clock-o"),
        MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller => new("Store profile incomplete", "Store status short incomplete", "correction", "fa-circle-o"),
        MarketPersonalsInfoState.Rejected => new("Store needs correction", "Store status short correction", "correction", "fa-exclamation-circle"),
        MarketPersonalsInfoState.ActiveMarketAccount
            => new("Store active", "Store status short active", "active", "fa-check-circle"),
        MarketPersonalsInfoState.AcceptedPersonalInformation
            => new("Store verified", "Store status short verified", "verified", "fa-check-circle"),
        MarketPersonalsInfoState.WaitingForPyedFromSeller => new("Store fee pending badge", "Store status short payment", "review", "fa-clock-o"),
        MarketPersonalsInfoState.DisAcctiveMarketAccount => new("Store account inactive", "Store status short inactive", "inactive", "fa-pause-circle"),
        _ when hasCompleteProfile => new("Store not yet verified", "Store status short unverified", "review", "fa-clock-o"),
        _ => new("Store profile incomplete", "Store status short incomplete", "correction", "fa-circle-o")
    };

    private static SellerStoreStatus InactiveBadge
        => new("Store account inactive", "Store status short inactive", "inactive", "fa-pause-circle");

    private static SellerStoreStatus SavedProfileBadge
        => new("Store information saved", "Store status short saved", "review", "fa-check");

    public static SellerPanel Create(User user, string? state, bool isMaster, ITempDataDictionary tempData,
        StoreProfileProgress? storeProgress = null, SellerStatusSummary? statusSummary = null, string? marketName = null)
    {
        var profile = new SellerLink("Account", "EditProfile", "Edit profile", "fa-user");
        var store = new SellerLink("SellerPersonalInfo", "PageOfManageSellerInformation", "Store information", "fa-cog");
        var notices = new List<SellerNotice>();
        var accountNotice = !isMaster ? null : state switch
        {
            "NewUser" => new SellerNotice(SellerNoticeLevel.Warning, "Complete store information",
                "Complete your store information to activate seller tools.", Action: isMaster ? store : null),
            "WatingForConfirmInformations" => new SellerNotice(SellerNoticeLevel.Info, "Store information under review",
                "Support is reviewing your submitted information."),
            "WaitingForPyedFromSeller" or "AcceptedPersonalInformation" => new SellerNotice(SellerNoticeLevel.Info,
                "Store information verified", "See the store status for the next step."),
            "Rejected" => new SellerNotice(SellerNoticeLevel.Error, "Store information needs correction",
                "Support could not approve your information. Review your store details.", Action: isMaster ? store : null),
            "DisAcctiveSellerAccount" => new SellerNotice(SellerNoticeLevel.Error, "Store inactive",
                "See the store status for the next step.", Action: isMaster ? store : null),
            _ => null
        };
        if (isMaster && storeProgress is { Percent: < 100 })
        {
            var notice = !storeProgress.HasProfile
                ? new SellerNotice(SellerNoticeLevel.Warning, "Complete store information",
                    "Complete your store information to activate seller tools.",
                    Action: new("SellerPersonalInfo", "AddPersonalInfo", "Continue store setup", "fa-arrow-circle-left"),
                    Progress: storeProgress)
                : new SellerNotice(SellerNoticeLevel.Info, "Optional profile sections",
                    "Required store information is saved. Links and work samples are optional parts of your profile.",
                    Action: new("SellerPersonalInfo", "ListOfPersonalInfo", "View and edit information", "fa-arrow-circle-left"),
                    Progress: storeProgress);
            notices.Add(notice);
        }
        if (accountNotice != null && (state != "NewUser" || !notices.Any(notice => notice.Progress != null)))
            notices.Add(accountNotice);
        if (isMaster && string.IsNullOrWhiteSpace(marketName))
            notices.Add(new(SellerNoticeLevel.Warning, "Add your store name",
                "Enter your store name in your profile so customers can see it.", Action: profile));

        (string Key, SellerNoticeLevel Level)[] flashKeys =
        [
            (SellerBaseController.ErrorMessage, SellerNoticeLevel.Error), (SellerBaseController.SwalError, SellerNoticeLevel.Error),
            (SellerBaseController.WarningMessage, SellerNoticeLevel.Warning), ("warning", SellerNoticeLevel.Warning),
            (SellerBaseController.InfoMessage, SellerNoticeLevel.Info), (SellerBaseController.SwalInfo, SellerNoticeLevel.Info),
            (SellerBaseController.SuccessMessage, SellerNoticeLevel.Success), (SellerBaseController.SwalSuccess, SellerNoticeLevel.Success)
        ];
        var operationNotices = new List<SellerNotice>();
        var flashMessages = new HashSet<(SellerNoticeLevel, string)>();
        foreach (var (key, level) in flashKeys)
        {
            if (tempData.TryGetValue(key, out var value) && value is string message && !string.IsNullOrWhiteSpace(message)
                && flashMessages.Add((level, message)))
                operationNotices.Add(new(level, level.ToString(), message, TranslateMessage: false));

            tempData.Remove(key);
        }

        var links = new List<SellerLink> { new("OrderCheque", "ManageOrderChequesPages", "Manage cheques", "fa-credit-card"), profile };
        if (isMaster)
        {
            links.Add(store);
            if (state == "ActiveSellerAccount")
            {
                links.AddRange([
                    new("User", "Index", "Employees", "fa-users"),
                    new("User", "AddNewUser", "Add employee", "fa-user-plus"),
                    new("Contarct", "ListOfContracts", "Contract requests", "fa-file-text-o"),
                    new("Product", "FilterProducts", "Inquiry products", "fa-list-ul"),
                    new("Product", "CreateProduct", "Add inquiry product", "fa-plus"),
                    new("Product", "CreateGlassPricing", "Glass pricing", "fa-th-large"),
                    new("ShopProduct", "FilterShopProducts", "Store products", "fa-cubes"),
                    new("ShopProduct", "CreateProduct", "Add store product", "fa-plus-square")
                ]);
            }
        }

        var approvalState = storeProgress?.State ?? (state switch
        {
            "WatingForConfirmInformations" => MarketPersonalsInfoState.WaitingForConfirmPersonalInformations,
            "WaitingForCompleteInfoFromSeller" => MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller,
            "Rejected" => MarketPersonalsInfoState.Rejected,
            "ActiveSellerAccount" => MarketPersonalsInfoState.ActiveMarketAccount,
            "AcceptedPersonalInformation" => MarketPersonalsInfoState.AcceptedPersonalInformation,
            "WaitingForPyedFromSeller" => MarketPersonalsInfoState.WaitingForPyedFromSeller,
            "DisAcctiveSellerAccount" => MarketPersonalsInfoState.DisAcctiveMarketAccount,
            _ => (MarketPersonalsInfoState?)null
        });
        SellerStoreStatus? storeStatus = null;
        if (isMaster)
        {
            storeStatus = statusSummary switch
            {
                { IsOwner: true, Kind: SellerStatusKind.Inactive } => InactiveBadge,
                { IsOwner: true, Kind: SellerStatusKind.Incomplete } => SavedProfileBadge,
                _ => ApprovalBadge(approvalState, storeProgress?.CompletedSteps == StoreProfileProgress.TotalSteps)
            };
        }

        return new(user, notices.OrderBy(notice => notice.Level).ToArray(), links, storeStatus, operationNotices);
    }
}
