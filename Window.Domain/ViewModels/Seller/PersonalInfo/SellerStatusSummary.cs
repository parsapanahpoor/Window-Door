namespace Window.Domain.ViewModels.Seller.PersonalInfo;

public enum SellerStatusKind
{
    FirstLogin,
    Incomplete,
    InReview,
    NeedsCorrection,
    ApprovedAwaitingCharge,
    ApprovedNotEligible,
    Active,
    Inactive,
    Unknown
}

public sealed record SellerStatusLink(string Controller, string Action, string Label);

public sealed record SellerStatusSummary(
    SellerStatusKind Kind,
    string Title,
    string Message,
    bool IsOwner,
    string? ResponsibleParty = null,
    string? NextStepName = null,
    SellerStatusLink? Link = null,
    DateTime? EndDate = null,
    string? RejectNote = null,
    DateTime? SubmittedAt = null)
{
    public string Tone => Kind switch
    {
        SellerStatusKind.FirstLogin or SellerStatusKind.Incomplete => "warning",
        SellerStatusKind.InReview => "info",
        SellerStatusKind.NeedsCorrection => "error",
        SellerStatusKind.ApprovedAwaitingCharge or SellerStatusKind.Active => "success",
        SellerStatusKind.Inactive => "inactive",
        _ => "neutral"
    };
}
