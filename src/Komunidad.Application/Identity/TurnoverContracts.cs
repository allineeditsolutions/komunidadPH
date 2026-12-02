namespace Komunidad.Application.Identity;

public sealed record TurnoverRequest(Guid OutgoingUserId, Guid SuccessorUserId, string Role,
    DateTimeOffset SuccessorEndsAt, DateTimeOffset? ExpectedEffectiveAt);

public sealed record TurnoverPlan(Guid OutgoingUserId, Guid SuccessorUserId, string Role,
    DateTimeOffset EffectiveAt, DateTimeOffset SuccessorEndsAt);

public sealed record TurnoverItem(Guid Id, long Sequence, TurnoverPlan Plan, string Status, DateTimeOffset? CancelledAt);
