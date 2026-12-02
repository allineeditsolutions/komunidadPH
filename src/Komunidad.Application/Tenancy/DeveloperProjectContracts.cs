namespace Komunidad.Application.Tenancy;

public sealed record SaveDeveloperProject(Guid Id, string? Name, string? Town, string? Template, int PlannedUnits,
    int Phases, DateOnly TargetTurnover, string? Stage = null, int? Revision = null);
public sealed record DeveloperProjectDetails(string Town, int PlannedUnits, int Phases, DateOnly TargetTurnover,
    string Stage, int Revision, int RegisteredUnits, int RecordedOccupancy, int? CollectionRate, int TeamCount,
    bool CanReadCollections = true, bool CanEdit = true, int Readiness = 0, int? SoldUnits = null,
    long? DeveloperDuesCentavos = null);
public sealed record DeveloperProjectItem(Guid TenantId, string Name, string AssociationType, DeveloperProjectDetails? Details,
    bool CanReadHandover = false, IReadOnlyList<DeveloperProjectTeamMember>? AssignedTeam = null);
public sealed record DeveloperProjectTeamMember(string Username, IReadOnlyList<string> Roles);
public sealed record DeveloperProjectSource(Guid TenantId, string Name, bool RequiresNotice);
public sealed record DeveloperProjectPortfolio(DateOnly AsOf, IReadOnlyList<DeveloperProjectItem> Projects,
    IReadOnlyList<DeveloperProjectSource> Sources, bool CanManageTeam = true);

public sealed record DeveloperReadinessEntry(string Requirement, bool Completed, string? Evidence,
    DateTimeOffset? UpdatedAt, int Revision, bool TracksDues);
public sealed record DeveloperReadiness(string ProjectName, DateOnly TargetTurnover, int DaysToTurnover, bool TurnedOver,
    int Completion, bool CanEdit, IReadOnlyList<DeveloperReadinessEntry> Items);
public sealed record SaveDeveloperReadiness(bool? Completed, string? Evidence, int? Revision);

public sealed record DeveloperInventoryChange(DateOnly? StartsOn, DateOnly? SoldOn);
public sealed record DeveloperInventoryRow(Guid UnitId, string Code, DateOnly? StartsOn, DateOnly? SoldOn,
    long? MonthlyDuesCentavos, long OutstandingCentavos);
public sealed record DeveloperInventory(string ProjectName, DateOnly AsOf, int UnsoldUnits, int SoldUnits, int UnclassifiedUnits,
    long MonthlyDuesCentavos, long OutstandingCentavos, bool HasPostedDues, bool CanEdit, bool CanPostPayment, bool CanReversePayment,
    IReadOnlyList<DeveloperInventoryRow> Units, long? NextCursor);
public sealed record DeveloperPaymentReceipt(Guid Id, long AmountCentavos, string Method, string? InvoiceNumber, DateOnly ReceivedOn,
    bool Reversed);
