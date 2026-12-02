namespace Komunidad.Domain.Identity;

public sealed class OfficerTurnover
{
    public Guid TenantId { get; private set; }
    public Guid Id { get; private set; }
    public long Sequence { get; private set; }
    public Guid OutgoingUserId { get; private set; }
    public Guid SuccessorUserId { get; private set; }
    public AssociationRole Role { get; private set; }
    public DateTimeOffset EffectiveAt { get; private set; }
    public DateTimeOffset SuccessorEndsAt { get; private set; }
    public DateTimeOffset? CancelledAt { get; private set; }

    private OfficerTurnover() { }

    public OfficerTurnover(Guid tenantId, Guid outgoingUserId, Guid successorUserId, AssociationRole role,
        DateTimeOffset effectiveAt, DateTimeOffset successorEndsAt)
    {
        TenantId = tenantId;
        Id = Guid.NewGuid();
        OutgoingUserId = outgoingUserId;
        SuccessorUserId = successorUserId;
        Role = role;
        EffectiveAt = effectiveAt.ToUniversalTime();
        SuccessorEndsAt = successorEndsAt.ToUniversalTime();
    }

    public void Cancel(DateTimeOffset now) => CancelledAt = now;
}
