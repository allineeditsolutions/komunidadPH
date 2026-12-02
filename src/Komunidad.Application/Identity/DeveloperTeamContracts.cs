namespace Komunidad.Application.Identity;

public sealed record DeveloperTeamInviteRequest(string Username, string Role, IReadOnlyList<Guid>? Projects);
public sealed record DeveloperTeamInvitation(Guid Id, Guid TenantId, string Token, DateTimeOffset ExpiresAt, string ProjectName);
public sealed record DeveloperTeamAssignment(Guid UserId, string Username, string Role, string Status, DateTimeOffset? EndsAt);
public sealed record DeveloperTeamPending(Guid Id, string Username, string Role, DateTimeOffset ExpiresAt);
public sealed record DeveloperTeamProject(Guid TenantId, string Name, bool RequiresNotice,
    IReadOnlyList<DeveloperTeamAssignment> Assignments, IReadOnlyList<DeveloperTeamPending> Invitations);
public sealed record DeveloperTeamPortfolio(IReadOnlyList<DeveloperTeamProject> Projects);
