using System.Data;
using System.Globalization;
using System.Text;
using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed partial class UnitAccessAdministration
{
    public async Task<MemberRosterFile> ExportMemberRosterAsync(CancellationToken ct)
    {
        DateOnly date;
        DateTimeOffset generatedAt;
        (string Csv, int Count) roster;
        await using (var read = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct))
        {
            generatedAt = clock.GetUtcNow();
            await RequireHoaRosterAccessAsync(generatedAt, ct);
            date = PlanToday(generatedAt);
            roster = await ReadRosterReferenceAsync(date, ct);
        }

        await using var audit = await database.Database.BeginTransactionAsync(ct);
        await RequireHoaRosterAccessAsync(clock.GetUtcNow(), ct);
        await database.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT komunidad.record_member_roster_export({date}, {generatedAt}, {roster.Count})", ct);
        await audit.CommitAsync(ct);
        return new MemberRosterFile(date, roster.Csv);
    }

    private async Task<(string Csv, int Count)> ReadRosterReferenceAsync(DateOnly date, CancellationToken ct)
    {
        var rows = await (
                from occupancy in database.UnitOccupancies.AsNoTracking()
                where (occupancy.Relation == OccupancyRelation.Owner || occupancy.Relation == OccupancyRelation.CoOwner)
                    && occupancy.StartsOn <= date && (occupancy.EndsOn == null || occupancy.EndsOn > date)
                join person in database.PropertyPeople.AsNoTracking()
                    on new { occupancy.TenantId, Id = occupancy.PersonId } equals new { person.TenantId, person.Id }
                join unit in database.Units.AsNoTracking()
                    on new { occupancy.TenantId, Id = occupancy.UnitId } equals new { unit.TenantId, unit.Id }
                join block in database.PropertyNodes.AsNoTracking().Where(x => x.Kind == PropertyNodeKind.Block)
                    on new { unit.TenantId, Id = unit.PropertyNodeId } equals new { block.TenantId, Id = (Guid?)block.Id } into blocks
                from block in blocks.DefaultIfEmpty()
                join phase in database.PropertyNodes.AsNoTracking().Where(x => x.Kind == PropertyNodeKind.Phase)
                    on new { unit.TenantId, Id = block.ParentId } equals new { phase.TenantId, Id = (Guid?)phase.Id } into phases
                from phase in phases.DefaultIfEmpty()
                select new MemberRosterRow(person.Id, person.Name, unit.Code, occupancy.Relation,
                    block == null ? null : block.Code, phase == null ? null : phase.Code)).ToListAsync(ct);

        var nameOrder = StringComparer.Create(CultureInfo.GetCultureInfo("fil-PH"), ignoreCase: true);
        var roster = rows.GroupBy(row => (row.PersonId, row.UnitCode))
            .Select(group => group.OrderBy(row => row.Relation).First())
            .OrderBy(row => row.Name, nameOrder).ThenBy(row => row.UnitCode, StringComparer.Ordinal)
            .ThenBy(row => row.Name, StringComparer.Ordinal).ThenBy(row => row.PersonId).ToList();
        var csv = new StringBuilder("As of,Name,Ownership,Phase,Block,Lot / unit code\r\n");
        var dateText = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        foreach (var row in roster)
        {
            csv.Append(dateText).Append(',').Append(FinanceCsvCell(row.Name)).Append(',')
                .Append(row.Relation == OccupancyRelation.Owner ? "Owner" : "Co-owner").Append(',')
                .Append(FinanceCsvCell(row.Phase ?? "")).Append(',').Append(FinanceCsvCell(row.Block ?? "")).Append(',')
                .Append(FinanceCsvCell(row.UnitCode)).Append("\r\n");
        }

        return (csv.ToString(), roster.Count);
    }

    private async Task<Guid> RequireHoaRosterAccessAsync(DateTimeOffset now, CancellationToken ct)
    {
        if (!actor.CompletedMfa || actor.UserId is not { } user ||
            !(await AdministrationGuard.ActiveRolesAsync(database, user, now, ct))
                .Any(role => RolePermissions.Grants(role, RolePermissions.MemberRosterExport))) { throw Denied(); }
        if (await database.Associations.Select(x => x.Type).SingleAsync(ct) != AssociationType.Hoa)
        {
            throw new AdministrationException("report.member_roster_requires_hoa");
        }
        return user;
    }

    private static string FinanceCsvCell(string value)
    {
        // Quoted fields still need a text prefix when a spreadsheet would evaluate them as a formula.
        var content = value.AsSpan();
        while (!content.IsEmpty && (char.IsWhiteSpace(content[0]) || char.IsControl(content[0]) ||
            char.GetUnicodeCategory(content[0]) == UnicodeCategory.Format))
        {
            content = content[1..];
        }
        if (!content.IsEmpty && content[0] is '=' or '+' or '-' or '@' or '＝' or '＋' or '－' or '＠')
        {
            value = "'" + value;
        }
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    private sealed record MemberRosterRow(Guid PersonId, string Name, string UnitCode, OccupancyRelation Relation, string? Block, string? Phase);
}
