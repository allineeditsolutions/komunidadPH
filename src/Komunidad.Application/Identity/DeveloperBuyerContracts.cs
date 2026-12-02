namespace Komunidad.Application.Identity;

public sealed record DeveloperBuyerRequest(Guid UnitId, string Username, string? Email = null);
public sealed record DeveloperBuyerPending(Guid Id, string Username, DateTimeOffset ExpiresAt);
public sealed record DeveloperBuyerUnit(Guid UnitId, string Code, bool HasOwnerAccess, DeveloperBuyerPending? Pending);
public sealed record DeveloperBuyerDirectory(IReadOnlyList<DeveloperBuyerUnit> Items, long? NextCursor, bool CanEmail = false);
public sealed record DeveloperBuyerInvitation(InvitationCreated Invitation, string ProjectName, string UnitCode);
