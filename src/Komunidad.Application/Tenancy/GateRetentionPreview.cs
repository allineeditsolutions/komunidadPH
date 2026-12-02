namespace Komunidad.Application.Tenancy;

public sealed record GateRetentionPreview(DateTimeOffset Cutoff, long Passes, long Entries, long Exits, long OpenVisits);
