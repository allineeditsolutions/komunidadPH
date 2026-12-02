namespace Komunidad.Application.Audit;

public sealed record AuditContext(Guid? ActorId = null, Guid? RequestId = null);
