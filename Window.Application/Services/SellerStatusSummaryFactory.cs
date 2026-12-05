using Window.Domain.Entities.Market;
using Window.Domain.ViewModels.Seller.PersonalInfo;

namespace Window.Application.Services;

public static class SellerStatusSummaryFactory
{
    public static SellerStatusSummary Create(
        bool isOwner,
        MarketPersonalsInfoState? state,
        StoreProfileProgress? progress,
        string? rejectNote,
        DateTime? latestChargeEndDate,
        bool paymentAllowed,
        bool renewalAllowed,
        DateTime now)
    {
        if (!isOwner)
            return new(SellerStatusKind.Unknown, "", "", false);

        if (state is null || !Enum.IsDefined(state.Value))
            return Unknown();

        var expired = IsExpired(latestChargeEndDate, now);

        return state.Value switch
        {
            MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller when expired => Inactive(latestChargeEndDate, renewalAllowed),
            MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller => Incomplete(progress),
            MarketPersonalsInfoState.WaitingForConfirmPersonalInformations => InReview(),
            MarketPersonalsInfoState.Rejected => NeedsCorrection(rejectNote),
            MarketPersonalsInfoState.AcceptedPersonalInformation or MarketPersonalsInfoState.WaitingForPyedFromSeller
                => paymentAllowed ? ApprovedAwaitingCharge() : ApprovedNotEligible(),
            MarketPersonalsInfoState.ActiveMarketAccount when expired => Inactive(latestChargeEndDate, renewalAllowed),
            MarketPersonalsInfoState.ActiveMarketAccount => Active(latestChargeEndDate),
            MarketPersonalsInfoState.DisAcctiveMarketAccount => Inactive(latestChargeEndDate, renewalAllowed),
            _ => Unknown()
        };
    }

    private static SellerStatusSummary Incomplete(StoreProfileProgress? progress)
    {
        if (progress is null)
            return Unknown();

        if (!progress.HasProfile)
        {
            return new(
                SellerStatusKind.FirstLogin,
                "شماره موبایل تأیید شد",
                "شماره موبایل شما تأیید شده و پنل فروشگاه در دسترس است. برای فعال‌سازی، ابتدا اطلاعات و مدارک فروشگاه را تکمیل کنید؛ بررسی مدارک و فعال‌سازی مراحل بعدی هستند.",
                true,
                ResponsibleParty: "شما",
                NextStepName: "اطلاعات فروشگاه",
                Link: new("SellerPersonalInfo", "ManagePersonalInfoLink", "تکمیل اطلاعات فروشگاه"));
        }

        var (nextAction, nextLabel) = progress switch
        {
            { HasLinks: false } => ("AddSellerPersonalLinks", "لینک‌های ارتباطی فروشگاه"),
            { HasWorkSample: false } => ("AddSellerWorkSampleTitle", "نمونه‌کارهای فروشگاه"),
            _ => ("ListOfPersonalInfo", "بازبینی و ارسال اطلاعات")
        };

        return new(
            SellerStatusKind.Incomplete,
            "اطلاعات فروشگاه ناقص است",
            "نوبت شماست. اطلاعات فروشگاه را کامل کنید تا برای بررسی پشتیبانی ارسال شود.",
            true,
            ResponsibleParty: "شما",
            NextStepName: nextLabel,
            Link: new("SellerPersonalInfo", nextAction, "ادامهٔ تکمیل اطلاعات"));
    }

    private static SellerStatusSummary InReview() => new(
        SellerStatusKind.InReview,
        "در انتظار بررسی پشتیبانی",
        "اطلاعات فروشگاه در انتظار بررسی پشتیبانی است. در این مرحله اقدامی از طرف شما لازم نیست.",
        true,
        ResponsibleParty: "پشتیبانی");

    private static SellerStatusSummary NeedsCorrection(string? rejectNote) => new(
        SellerStatusKind.NeedsCorrection,
        "نیاز به اصلاح اطلاعات",
        "اطلاعات فروشگاه شما نیاز به اصلاح دارد. دلیل اعلام‌شده را بررسی کنید و اطلاعات را اصلاح کنید.",
        true,
        ResponsibleParty: "شما",
        Link: new("SellerPersonalInfo", "ManagePersonalInfoLink", "اصلاح اطلاعات"),
        RejectNote: string.IsNullOrWhiteSpace(rejectNote) ? null : rejectNote.Trim());

    private static SellerStatusSummary ApprovedAwaitingCharge() => new(
        SellerStatusKind.ApprovedAwaitingCharge,
        "اطلاعات فروشگاه تأیید شد",
        "اطلاعات فروشگاه شما تأیید شده است. برای فعال‌سازی، شرایط شارژ را ببینید؛ پرداخت از صفحهٔ اطلاعات شارژ آغاز می‌شود.",
        true,
        ResponsibleParty: "شما",
        Link: new("SellerPersonalInfo", "MarketChargeInformation", "مشاهدهٔ شرایط فعال‌سازی"));

    private static SellerStatusSummary ApprovedNotEligible() => new(
        SellerStatusKind.ApprovedNotEligible,
        "اطلاعات فروشگاه تأیید شد",
        "اطلاعات فروشگاه شما تأیید شده است، اما در حال حاضر شرایط فعال‌سازی برای این حساب فراهم نیست. برای پیگیری با پشتیبانی تماس بگیرید.",
        true,
        ResponsibleParty: "شما",
        Link: new("Ticket", "FilterTickets", "پیگیری از پشتیبانی"));

    private static SellerStatusSummary Active(DateTime? endDate) => new(
        SellerStatusKind.Active,
        "فروشگاه فعال است",
        "فروشگاه شما فعال است و ابزارهای فروشندگی در دسترس‌اند.",
        true,
        Link: new("ShopProduct", "FilterShopProducts", "مدیریت کالاها"),
        EndDate: ValidDate(endDate));

    private static SellerStatusSummary Inactive(DateTime? endDate, bool renewalAllowed)
    {
        var action = renewalAllowed
            ? new SellerStatusLink("SellerPersonalInfo", "MarketChargeInformation", "مشاهدهٔ شرایط تمدید")
            : new SellerStatusLink("Ticket", "FilterTickets", "پیگیری از پشتیبانی");

        return new(
            SellerStatusKind.Inactive,
            "فروشگاه غیرفعال است",
            renewalAllowed
                ? "فروشگاه شما غیرفعال است. برای بررسی شرایط تمدید، صفحهٔ اطلاعات شارژ را ببینید."
                : "فروشگاه شما غیرفعال است و شرایط تمدید در حال حاضر برای این حساب فراهم نیست.",
            true,
            ResponsibleParty: renewalAllowed ? "شما" : "پشتیبانی",
            Link: action,
            EndDate: ValidDate(endDate));
    }

    private static SellerStatusSummary Unknown() => new(
        SellerStatusKind.Unknown,
        "وضعیت فروشگاه نامشخص است",
        "وضعیت فروشگاه در حال حاضر قابل نمایش نیست. لطفاً از پشتیبانی پیگیری کنید.",
        true,
        ResponsibleParty: "پشتیبانی",
        Link: new("Ticket", "FilterTickets", "پیگیری از پشتیبانی"));

    private static DateTime? ValidDate(DateTime? value)
        => value is { } date && date > DateTime.MinValue ? date : null;

    private static bool IsExpired(DateTime? value, DateTime now)
        => ValidDate(value) is { } date && date < now;
}
