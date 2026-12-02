using System.Globalization;
using System.Security.Cryptography;
using System.Xml;
using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed partial class UnitAccessAdministration
{
    private const string UnitsSheet = "Units";
    private const string OccupantsSheet = "Occupants";
    private static readonly string[] UnitHeaders = ["Unit code", "Area (m²)", "Location path"];
    private static readonly string[] OccupantHeaders =
        ["Unit code", "Name", "Person type", "Relationship", "Start date", "End date", "Person reference"];
    private sealed record Term(string Name, PropertyPersonKind Kind, OccupancyRelation Relation,
        DateOnly Start, DateOnly? End, string Reference);

    public async Task<PropertyImportResult> ImportPropertyWorkbookAsync(byte[] bytes, string? reviewHash, CancellationToken ct)
    {
        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        if (reviewHash is not null && reviewHash != hash)
        {
            throw new AdministrationException("import.workbook_changed", AdministrationError.Conflict);
        }
        List<ExcelWorkbook.Sheet> sheets;
        try { sheets = ExcelWorkbook.Read(bytes); }
        catch (Exception error) when (error is InvalidDataException or XmlException)
        {
            return new PropertyImportResult(null, hash, 0, 0, [new(0, "import.invalid_workbook")]);
        }

        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        await RequireManagementAsync(ct);
        var committed = await database.PropertyImports.AsNoTracking().SingleOrDefaultAsync(x => x.SourceHash == hash, ct);
        if (committed is not null)
        {
            return new PropertyImportResult(committed.Id, hash, committed.UnitCount, committed.OccupancyCount, []);
        }

        var issues = new List<ImportIssue>();
        var unitsSheet = ReadRows(sheets, UnitsSheet, UnitHeaders, issues);
        var occupantsSheet = ReadRows(sheets, OccupantsSheet, OccupantHeaders, issues);
        if (sheets.Count != 2) { issues.Add(new(0, "import.property_sheets_required")); }
        if (issues.Count > 0) { return new PropertyImportResult(null, hash, 0, 0, issues); }
        if (unitsSheet.Count == 0 && occupantsSheet.Count == 0)
        {
            return new PropertyImportResult(null, hash, 0, 0, [new(0, "import.empty")]);
        }

        var tenant = database.CurrentTenantId!.Value;
        var codes = unitsSheet.Concat(occupantsSheet).Select(x => NormalizeUnitCode(x['A'])).OfType<string>().Distinct().ToArray();
        var units = await database.Units.AsNoTracking().Where(x => codes.Contains(x.Code)).ToDictionaryAsync(x => x.Code, ct);
        var existingIds = units.Values.Select(x => x.Id).ToArray();
        var locations = await ReadLocationsAsync(unitsSheet, ct);
        var newUnits = new List<Unit>();
        foreach (var row in unitsSheet)
        {
            var code = NormalizeUnitCode(row['A']);
            if (code is null) { issues.Add(new(row.Number, "import.invalid_unit_code", UnitsSheet)); continue; }
            if (units.ContainsKey(code)) { issues.Add(new(row.Number, "import.unit_exists", UnitsSheet)); continue; }
            decimal? area = null;
            if (row['B'] is { Length: > 0 } rawArea)
            {
                if (rawArea.Length > 28 || !decimal.TryParse(rawArea, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) ||
                    !IsValidUnitArea(value))
                {
                    issues.Add(new(row.Number, "import.invalid_area", UnitsSheet));
                    continue;
                }
                area = value;
            }
            Guid? nodeId = null;
            if (row['C'] is { Length: > 0 } path)
            {
                if (!locations.TryGetValue(path, out var id))
                {
                    issues.Add(new(row.Number, "import.invalid_location", UnitsSheet));
                    continue;
                }
                nodeId = id;
            }
            var unit = new Unit(tenant, code);
            unit.SetProperty(nodeId, area);
            units.Add(code, unit);
            newUnits.Add(unit);
        }

        var terms = (await (from occupancy in database.UnitOccupancies.AsNoTracking()
                           join person in database.PropertyPeople.AsNoTracking()
                               on new { occupancy.TenantId, occupancy.PersonId } equals new { person.TenantId, PersonId = person.Id }
                           where existingIds.Contains(occupancy.UnitId)
                           select new { occupancy.UnitId, Term = new Term(person.Name, person.Kind, occupancy.Relation,
                               occupancy.StartsOn, occupancy.EndsOn, "") }).ToListAsync(ct)).ToLookup(x => x.UnitId, x => x.Term);
        var workbookTerms = new Dictionary<Guid, List<Term>>();
        var people = new List<PropertyPerson>();
        var references = new Dictionary<string, PropertyPerson>(StringComparer.OrdinalIgnoreCase);
        var newOccupancies = new List<UnitOccupancy>();
        foreach (var row in occupantsSheet)
        {
            var code = NormalizeUnitCode(row['A']);
            if (code is null || !units.TryGetValue(code, out var unit))
            {
                issues.Add(new(row.Number, "import.unknown_unit", OccupantsSheet));
                continue;
            }
            var term = ReadTerm(row);
            if (term is null)
            {
                issues.Add(new(row.Number, "import.invalid_occupant", OccupantsSheet));
                continue;
            }
            var previouslyPlanned = workbookTerms.GetValueOrDefault(unit.Id) ?? [];
            if (terms[unit.Id].Concat(previouslyPlanned).Any(previous => Conflicts(previous, term)))
            {
                issues.Add(new(row.Number, "import.occupancy_overlap", OccupantsSheet));
                continue;
            }

            if (!references.TryGetValue(term.Reference, out var person))
            {
                person = new PropertyPerson(tenant, term.Name, term.Kind);
                people.Add(person);
                if (term.Reference.Length > 0) { references.Add(term.Reference, person); }
            }
            else if (person.Name != term.Name || person.Kind != term.Kind)
            {
                issues.Add(new(row.Number, "import.person_reference_mismatch", OccupantsSheet));
                continue;
            }
            previouslyPlanned.Add(term);
            workbookTerms[unit.Id] = previouslyPlanned;
            newOccupancies.Add(new UnitOccupancy(tenant, unit.Id, person.Id, term.Relation, term.Start, term.End));
        }

        if (issues.Count > 0) { return new PropertyImportResult(null, hash, 0, 0, issues); }
        if (reviewHash is null) { return new PropertyImportResult(null, hash, newUnits.Count, newOccupancies.Count, []); }
        var batch = new PropertyImport(tenant, hash, newUnits.Count, newOccupancies.Count, actor.UserId!.Value, clock.GetUtcNow());
        database.Units.AddRange(newUnits);
        database.PropertyPeople.AddRange(people);
        database.UnitOccupancies.AddRange(newOccupancies);
        database.PropertyImports.Add(batch);
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new PropertyImportResult(batch.Id, hash, batch.UnitCount, batch.OccupancyCount, []);
    }

    private async Task<Dictionary<string, Guid>> ReadLocationsAsync(List<ExcelWorkbook.Row> rows, CancellationToken ct)
    {
        if (!rows.Any(x => x['C'].Length > 0)) { return new(StringComparer.OrdinalIgnoreCase); }
        var nodes = await database.PropertyNodes.AsNoTracking().ToDictionaryAsync(x => x.Id, ct);
        return nodes.Values.Where(x => x.Kind is PropertyNodeKind.Block or PropertyNodeKind.Floor)
            .ToDictionary(Path, x => x.Id, StringComparer.OrdinalIgnoreCase);

        string Path(PropertyNode node) => (node.ParentId is { } id ? Path(nodes[id]) + " / " : "") + node.Kind + " " + node.Code;
    }

    private static List<ExcelWorkbook.Row> ReadRows(List<ExcelWorkbook.Sheet> sheets, string name, string[] headers, List<ImportIssue> issues)
    {
        var matches = sheets.Where(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (matches.Length != 1) { issues.Add(new(0, "import.property_sheet_required", name)); return []; }
        var rows = matches[0].Rows;
        if (rows.Count > ExcelWorkbook.MaxRows + 1) { issues.Add(new(0, "import.too_many_rows", name)); return []; }
        if (rows.Count == 0 || !rows[0].MatchesHeader(headers))
        {
            issues.Add(new(1, "import.property_header_invalid", name));
            return [];
        }
        foreach (var row in rows.Skip(1).Where(x => x.HasUnexpectedColumns(headers.Length)))
        {
            issues.Add(new(row.Number, "import.property_columns_invalid", name));
        }
        return rows.Skip(1).ToList();
    }

    private static Term? ReadTerm(ExcelWorkbook.Row row)
    {
        if (!IsValidPropertyName(row['B']) || !TryParsePropertyEnum<PropertyPersonKind>(row['C'], out var kind) ||
            !TryParsePropertyEnum<OccupancyRelation>(row['D'], out var relation) ||
            !DateOnly.TryParseExact(row['E'], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start) ||
            row['G'].Length > 64 || row['G'].Any(char.IsControl))
        {
            return null;
        }
        DateOnly? end = null;
        if (row['F'] is { Length: > 0 } cell)
        {
            if (!DateOnly.TryParseExact(cell, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) { return null; }
            end = date;
        }
        return IsValidOccupancyTerm(relation, start, end) ? new Term(row['B'], kind, relation, start, end, row['G']) : null;
    }

    private static bool Conflicts(Term previous, Term next) =>
        (previous.End is null || previous.End > next.Start) && (next.End is null || next.End > previous.Start) &&
        previous.Relation == next.Relation &&
        (next.Relation == OccupancyRelation.Owner ||
         (next.Reference.Length > 0 && previous.Reference.Equals(next.Reference, StringComparison.OrdinalIgnoreCase)) ||
         (previous.Name.Equals(next.Name, StringComparison.OrdinalIgnoreCase) && previous.Kind == next.Kind &&
          previous.Start == next.Start && previous.End == next.End));
}
