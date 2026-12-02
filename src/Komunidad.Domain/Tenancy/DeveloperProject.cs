namespace Komunidad.Domain.Tenancy;

public enum ProjectStage { Selling, FirstMoveIns, AssociationOrganized, TurnoverPreparation, TurnedOver }

public sealed class DeveloperProject
{
    public Guid TenantId { get; private set; }
    public Guid SourceAssociationId { get; private set; }
    public Guid ProvisionedBy { get; private set; }
    public string Town { get; private set; } = "";
    public int PlannedUnits { get; private set; }
    public int Phases { get; private set; }
    public DateOnly TargetTurnover { get; private set; }
    public ProjectStage Stage { get; private set; }
    public int Revision { get; private set; }

    private DeveloperProject() { }

    public void Update(string town, int plannedUnits, int phases, DateOnly targetTurnover, ProjectStage stage)
    {
        Town = town;
        PlannedUnits = plannedUnits;
        Phases = phases;
        TargetTurnover = targetTurnover;
        Stage = stage;
        Revision++;
    }
}
