using Komunidad.Domain.Identity;

namespace Komunidad.Application.Identity;

public enum AdministrationError { Invalid, Forbidden, Conflict, NotFound, Unavailable }

public sealed class AdministrationException(string code, AdministrationError kind = AdministrationError.Invalid) : Exception(code)
{
    public string Code { get; } = code;
    public AdministrationError Kind { get; } = kind;
}

public sealed record AdministrationActor(Guid? UserId = null, bool CompletedMfa = false);
public sealed record PrivacyNotice(string Version, string Text, string Hash);
public interface IPrivacyNoticeProvider { PrivacyNotice GetCurrent(); }

public sealed record CreateInvitationRequest(string Username, string Role, DateTimeOffset? StartsAt,
    DateTimeOffset? EndsAt, DateTimeOffset? ExpiresAt, string Purpose);
public sealed record AcceptInvitationRequest(Guid TenantId, Guid InvitationId, string Token,
    string Username, string? Password, string PrivacyNoticeVersion);
public sealed record InvitationCreated(Guid Id, Guid TenantId, string Token, DateTimeOffset ExpiresAt);
public sealed record InvitationItem(long Sequence, Guid Id, string Username, string Role, string Purpose,
    DateTimeOffset ExpiresAt, DateTimeOffset StartsAt, DateTimeOffset? EndsAt, string Status);
public sealed record MembershipItem(long Sequence, Guid UserId, string Role, DateTimeOffset StartsAt,
    DateTimeOffset? EndsAt, bool IsRevoked);
public sealed record AdministrationPage<T>(IReadOnlyList<T> Items, long? NextCursor);
public sealed record RevokeMembershipRequest(string Reason);

public interface IInvitationService
{
    Task<InvitationCreated> CreateAsync(CreateInvitationRequest request, CancellationToken cancellationToken);
    Task<AdministrationPage<InvitationItem>> ListAsync(long after, int limit, CancellationToken cancellationToken);
    Task RevokeAsync(Guid invitationId, CancellationToken cancellationToken);
    Task<bool> AcceptAsync(AcceptInvitationRequest request, CancellationToken cancellationToken);
}

public interface IMembershipAdministration
{
    Task<AdministrationPage<MembershipItem>> ListAsync(long after, int limit, CancellationToken cancellationToken);
    Task RevokeAsync(Guid userId, string role, string reason, CancellationToken cancellationToken);
}
