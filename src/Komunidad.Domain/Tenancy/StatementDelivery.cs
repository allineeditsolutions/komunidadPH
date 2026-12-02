namespace Komunidad.Domain.Tenancy;

public sealed class StatementDelivery
{
    public Guid TenantId { get; private set; }
    public Guid RunId { get; private set; }
    public Guid UnitId { get; private set; }
    public Guid GrantId { get; private set; }
    public Guid RecipientId { get; private set; }
    public Guid? OccupancyId { get; private set; }
    public Guid DeliveredBy { get; private set; }
    public DateTimeOffset DeliveredAt { get; private set; }

    private StatementDelivery() { }

    public StatementDelivery(BillingRun run, UnitGrant grant, Guid? occupancyId, Guid sender, DateTimeOffset now)
    {
        TenantId = run.TenantId;
        RunId = run.Id;
        UnitId = grant.UnitId;
        GrantId = grant.Id;
        RecipientId = grant.UserId;
        OccupancyId = occupancyId;
        DeliveredBy = sender;
        DeliveredAt = now.ToUniversalTime();
    }
}
