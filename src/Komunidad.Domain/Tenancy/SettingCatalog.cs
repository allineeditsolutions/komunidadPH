using System.Text.Json;
using Komunidad.Domain.Identity;

namespace Komunidad.Domain.Tenancy;

public sealed record SettingDefinition(string Key, string Label, int Layer, string Kind, string HoaDefault,
    string CondoDefault, string? Warning = null, int? Minimum = null, int? Maximum = null,
    AssociationRole? Role = null, string? Permission = null)
{
    public string Default(AssociationType type) => type == AssociationType.Hoa ? HoaDefault : CondoDefault;

    public bool IsValid(JsonElement value) => Kind switch
    {
        "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
        "integer" => value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) &&
            number >= Minimum && number <= Maximum,
        "unitLabel" => value.ValueKind == JsonValueKind.String && value.GetString() is "Lot" or "Unit",
        _ => false
    };
}

public static class SettingCatalog
{
    public const string RolePermissionPrefix = "role_permissions.";
    public const string ScheduledBillingDay = "billing.scheduled_day";
    public const string MonthlyPenaltyPercent = "billing.monthly_penalty_percent";
    public const string ExpenseApprovalLimit = "expenses.treasurer_limit_pesos";
    public const string TenantTransparency = "transparency.tenants_enabled";
    public const string GateRetentionDays = "gate.retention_days";

    public static IReadOnlyList<SettingDefinition> RoleMappings { get; } = Array.AsReadOnly(new[]
    {
        Mapping(AssociationRole.BoardMember, RolePermissions.AuditRead, "Board member · Read audit history"),
        Mapping(AssociationRole.Treasurer, RolePermissions.AuditRead, "Treasurer · Read audit history"),
        Mapping(AssociationRole.Owner, RolePermissions.UnitRead, "Owner · Read assigned units"),
        Mapping(AssociationRole.Resident, RolePermissions.UnitRead, "Resident · Read assigned units"),
        Mapping(AssociationRole.AuthorizedRepresentative, RolePermissions.UnitRead, "Authorized representative · Read assigned units")
    });

    public static IReadOnlyList<SettingDefinition> All { get; } = Array.AsReadOnly<SettingDefinition>(
    [
        new SettingDefinition("association.unit_label", "Unit label", 2, "unitLabel", "\"Lot\"", "\"Unit\""),
        new SettingDefinition("billing.grace_days", "Billing grace days", 2, "integer", "0", "0", Minimum: 0, Maximum: 60),
        new SettingDefinition(MonthlyPenaltyPercent, "Monthly late penalty", 3, "integer", "0", "0",
            "Use 0 to turn off estimates. The approved percentage applies to overdue principal for one month.",
            Minimum: 0, Maximum: 100),
        new SettingDefinition(ScheduledBillingDay, "Scheduled monthly billing day", 3, "integer", "0", "0",
            "Use 1–28 to post dues on that day of each month in Philippine time. Use 0 to turn off scheduled posting.",
            Minimum: 0, Maximum: 28),
        new SettingDefinition("payments.association_absorbs_fee", "Association absorbs the payment fee", 2, "boolean", "false", "false"),
        new SettingDefinition(TenantTransparency, "Tenants can see the transparency page", 2, "boolean", "false", "false",
            "Applies to residents linked to an active lease. They can see association totals."),
        new SettingDefinition(ExpenseApprovalLimit, "Treasurer approval limit", 3, "integer", "20000", "20000",
            "Set the limit in whole pesos. Expenses above it require board approval.", Minimum: 0, Maximum: 100_000_000),
        new SettingDefinition("payments.convenience_fee_enabled", "Enable convenience fees", 3, "boolean", "false", "false",
            "A convenience fee can increase what a resident pays. Confirm the association’s approval before enabling it."),
        new SettingDefinition(GateRetentionDays, "Visitor and gate log retention", 3, "integer", "0", "0",
            "Use 365 days for one year of retention or 0 to pause deletion. Open visits stay on the inside list.", Minimum: 0, Maximum: 3650),
        .. RoleMappings
    ]);

    private static SettingDefinition Mapping(AssociationRole role, string permission, string label)
    {
        var key = RolePermissionPrefix + JsonNamingPolicy.SnakeCaseLower.ConvertName(role.ToString()) + "." + permission;
        var defaultValue = RolePermissions.Grants(role, permission) ? "true" : "false";
        return new SettingDefinition(key, label, 3, "boolean", defaultValue, defaultValue,
            "This change applies to active members with this role in this association.", Role: role, Permission: permission);
    }
}
