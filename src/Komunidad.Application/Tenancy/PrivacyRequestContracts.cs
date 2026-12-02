namespace Komunidad.Application.Tenancy;

public sealed record SubmitPrivacyRequest(Guid Id, string? Kind, string? Details, bool NotifyByEmail = false);
public sealed record ClosePrivacyRequest(string? Outcome, string? Response, bool ApproveExport = false);
public sealed record PrivacyRequestItem(Guid Id, Guid? RequesterId, string Kind, string Details,
    DateTimeOffset RequestedAt, DateTimeOffset? ClosedAt, string? Outcome, string? Response, DateTimeOffset? ExportAvailableUntil = null,
    bool NotifyByEmail = false, string? EmailStatus = null);
public sealed record PrivacyRequestPage(IReadOnlyList<PrivacyRequestItem> Items, long? NextCursor);
public sealed record ResidentProfile(string AccountName, IReadOnlyList<string> UnitCodes, string? MaskedMobile,
    string? MaskedEmail, bool CommunityUpdates, ResidentMobileStatus? AssociationMobile = null,
    bool MobileVerificationAvailable = false);
public sealed record ResidentMobileStatus(string? Verified, string? Pending, bool StatementSmsEnabled = false);
public sealed record SaveStatementSmsConsent(bool? Enabled);
public sealed record SaveResidentConsent(bool? CommunityUpdates);
