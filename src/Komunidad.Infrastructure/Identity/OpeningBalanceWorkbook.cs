using System.Globalization;
using System.Xml;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Tenancy;

namespace Komunidad.Infrastructure.Identity;

internal static class OpeningBalanceWorkbook
{
    internal sealed record Row(int Number, string Code, long Centavos);

    internal static (List<Row> Rows, List<ImportIssue> Issues) Read(byte[] bytes)
    {
        try
        {
            var sheets = ExcelWorkbook.Read(bytes);
            if (sheets.Count != 1) { return ([], [new(1, "import.single_worksheet_required")]); }
            var source = sheets[0].Rows;
            if (source.Count > ExcelWorkbook.MaxRows + 1) { return ([], [new(0, "import.too_many_rows")]); }
            if (source.Count == 0 || !source[0].MatchesHeader(["Unit code", "Opening balance (PHP)"]))
            {
                return ([], [new(1, "import.invalid_header")]);
            }

            var rows = new List<Row>();
            var issues = new List<ImportIssue>();
            foreach (var row in source.Skip(1))
            {
                var code = row['A'].ToUpperInvariant();
                var amount = row['B'];
                if (row.HasUnexpectedColumns(2) || row.Cells.Count != 2)
                {
                    issues.Add(new(row.Number, "import.invalid_columns"));
                }
                else if (code.Length is 0 or > 64)
                {
                    issues.Add(new(row.Number, "import.invalid_unit_code"));
                }
                else if (amount.Length > 28 ||
                    !decimal.TryParse(amount, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                        CultureInfo.InvariantCulture, out var pesos) ||
                    Math.Abs(pesos) > OpeningBalance.MaxCentavos / 100m || decimal.Round(pesos, 2) != pesos)
                {
                    issues.Add(new(row.Number, "import.invalid_amount"));
                }
                else { rows.Add(new Row(row.Number, code, (long)(pesos * 100m))); }
            }
            if (rows.Count == 0 && issues.Count == 0) { issues.Add(new(0, "import.empty")); }
            return (rows, issues);
        }
        catch (Exception error) when (error is InvalidDataException or XmlException)
        {
            return ([], [new(0, "import.invalid_workbook")]);
        }
    }
}
