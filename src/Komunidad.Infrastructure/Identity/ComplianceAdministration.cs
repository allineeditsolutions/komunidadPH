using System.Data;
using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed partial class UnitAccessAdministration
{
    public async Task<ComplianceCalendar> ReadComplianceAsync(bool remindersOnly, CancellationToken ct)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var now = clock.GetUtcNow();
        await RequireComplianceAsync(RolePermissions.ComplianceRead, now, ct);
        var today = PlanToday(now);
        var deadlines = database.ComplianceDeadlines.AsNoTracking();
        if (remindersOnly)
        {
            deadlines = deadlines.Where(x => x.CompletedAt == null && x.DueOn.AddDays(-x.ReminderDays) <= today)
                .OrderBy(x => x.DueOn).ThenBy(x => x.Id).Take(3);
        }
        else
        {
            deadlines = deadlines.OrderBy(x => x.CompletedAt != null).ThenBy(x => x.DueOn).ThenBy(x => x.Id);
        }
        var rows = await deadlines.ToListAsync(ct);
        return new ComplianceCalendar(today, rows.Select(x => ComplianceItemFor(x, today)).ToList());
    }

    public async Task<ComplianceItem> SaveComplianceAsync(SaveComplianceDeadline request, CancellationToken ct)
    {
        var title = request.Title?.Trim();
        var responsible = request.Responsible?.Trim();
        if (title is not { Length: > 0 and <= 160 } || title.Any(char.IsControl) ||
            responsible is not { Length: > 0 and <= 100 } || responsible.Any(char.IsControl) ||
            request.Source is not ("Regulatory" or "Bylaws" or "Contract" or "Vendor" or "Internal") ||
            request.Id == Guid.Empty || request.Revision < 0 || (request.Revision == 0 && request.Completed) ||
            request.ReminderDays is < 0 or > 90 || request.DueOn.Year is < 1900 or > 2100 ||
            request.ReminderRole is not (null or "AssociationAdmin" or "BoardMember" or "PropertyManager" or "Treasurer"))
        {
            throw new AdministrationException("compliance.invalid_deadline");
        }
        var recipientRole = request.ReminderRole is null ? (AssociationRole?)null : Enum.Parse<AssociationRole>(request.ReminderRole);

        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var now = clock.GetUtcNow();
        await RequireComplianceAsync(RolePermissions.ComplianceManage, now, ct);
        var record = await database.ComplianceDeadlines.SingleOrDefaultAsync(x => x.Id == request.Id, ct);
        if (record is null)
        {
            if (request.Revision != 0) { throw new AdministrationException("compliance.not_found", AdministrationError.NotFound); }
            record = new ComplianceDeadline(database.CurrentTenantId!.Value, request.Id, title, request.Source, responsible,
                request.DueOn, request.ReminderDays, recipientRole, now);
            database.ComplianceDeadlines.Add(record);
        }
        else
        {
            var matches = record.Title == title && record.Source == request.Source && record.Responsible == responsible &&
                record.DueOn == request.DueOn && record.ReminderDays == request.ReminderDays && record.ReminderRole == recipientRole &&
                (record.CompletedAt is not null) == request.Completed;
            if (matches) { return ComplianceItemFor(record, PlanToday(now)); }
            if (record.Revision != request.Revision)
            {
                throw new AdministrationException("compliance.stale_deadline", AdministrationError.Conflict);
            }
            record.SetDetails(title, request.Source, responsible, request.DueOn, request.ReminderDays, recipientRole, request.Completed, now);
        }
        try
        {
            await database.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new AdministrationException("compliance.stale_deadline", AdministrationError.Conflict);
        }
        return ComplianceItemFor(record, PlanToday(now));
    }

    private async Task RequireComplianceAsync(string permission, DateTimeOffset now, CancellationToken ct)
    {
        if (!actor.CompletedMfa || actor.UserId is not { } user ||
            !(await AdministrationGuard.ActiveRolesAsync(database, user, now, ct))
                .Any(role => RolePermissions.Grants(role, permission))) { throw Denied(); }
    }

    private static ComplianceItem ComplianceItemFor(ComplianceDeadline row, DateOnly today)
    {
        var status = row.CompletedAt is not null ? "completed" : row.DueOn < today ? "overdue" :
            row.DueOn == today ? "due_today" : row.DueOn <= today.AddDays(row.ReminderDays) ? "due_soon" : "upcoming";
        return new ComplianceItem(row.Id, row.Title, row.Source, row.Responsible, row.DueOn, row.ReminderDays,
            row.CompletedAt, row.Revision, status, row.ReminderRole?.ToString());
    }
}
