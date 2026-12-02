using System.Globalization;
using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;

namespace Komunidad.Infrastructure.Identity;

internal static class ExcelWorkbook
{
    private const int MaxXmlSize = 12 * 1024 * 1024;
    private static readonly XNamespace SheetNamespace = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace Links = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Package = "http://schemas.openxmlformats.org/package/2006/relationships";

    internal const int MaxRows = 1000;
    internal sealed record Sheet(string Name, List<Row> Rows);
    internal sealed record Row(int Number, IReadOnlyDictionary<char, string> Cells, bool HasInvalidCells)
    {
        internal string this[char column] => Cells.GetValueOrDefault(column, "").Trim();
        internal bool MatchesHeader(string[] headers) => Number == 1 && !HasInvalidCells && Cells.Count == headers.Length &&
            headers.Select((title, index) => string.Equals(this[(char)('A' + index)], title, StringComparison.OrdinalIgnoreCase)).All(x => x);
        internal bool HasUnexpectedColumns(int width) => HasInvalidCells || Cells.Keys.Any(x => x >= 'A' + width);
    }

    internal static List<Sheet> Read(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
        if (archive.Entries.Count > 128) { throw new InvalidDataException(); }
        var workbook = Load(archive, "xl/workbook.xml");
        var sheets = workbook.Element(SheetNamespace + "sheets")?.Elements(SheetNamespace + "sheet").Take(3).ToList();
        if (sheets is null) { throw new InvalidDataException(); }
        // A third sheet is enough to reject either import format without expanding its data.
        if (sheets.Count == 3) { return sheets.Select(sheet => new Sheet((string?)sheet.Attribute("name") ?? "", [])).ToList(); }
        var relationships = Load(archive, "xl/_rels/workbook.xml.rels");
        var strings = archive.GetEntry("xl/sharedStrings.xml") is null ? [] :
            Load(archive, "xl/sharedStrings.xml").Elements(SheetNamespace + "si").Select(ReadText).ToArray();
        return sheets.Select(sheet => ReadSheet(archive, sheet, relationships, strings)).ToList();
    }

    private static Sheet ReadSheet(ZipArchive archive, XElement sheet, XElement relationships, string[] strings)
    {
        var id = (string?)sheet.Attribute(Links + "id");
        var links = relationships.Elements(Package + "Relationship").Where(x => (string?)x.Attribute("Id") == id).Take(2).ToList();
        if (id is null || links.Count != 1) { throw new InvalidDataException(); }
        var link = links[0];
        if ((string?)link.Attribute("TargetMode") is not (null or "Internal") ||
            (string?)link.Attribute("Type") != Links.NamespaceName + "/worksheet")
        {
            throw new InvalidDataException();
        }
        var target = (string?)link.Attribute("Target") ?? throw new InvalidDataException();
        target = target.StartsWith('/') ? target[1..] : "xl/" + target;
        if (!target.StartsWith("xl/worksheets/", StringComparison.Ordinal) || target.Contains("..", StringComparison.Ordinal))
        {
            throw new InvalidDataException();
        }
        var data = Load(archive, target).Element(SheetNamespace + "sheetData") ?? throw new InvalidDataException();
        var source = data.Elements(SheetNamespace + "row").Where(row =>
            (string?)row.Attribute("r") == "1" || row.Elements(SheetNamespace + "c").Any(HasInput)).Take(MaxRows + 2);
        var rows = new List<Row>();
        var previous = 0;
        foreach (var row in source)
        {
            var rowNumber = (string?)row.Attribute("r");
            if (!int.TryParse(rowNumber, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ||
                number <= previous || number > 1_048_576)
            {
                throw new InvalidDataException();
            }
            previous = number;
            var cells = new Dictionary<char, string>();
            var invalid = false;
            foreach (var cell in row.Elements(SheetNamespace + "c").Where(HasInput))
            {
                var reference = (string?)cell.Attribute("r");
                if (string.IsNullOrEmpty(reference) || reference[0] is < 'A' or > 'Z' || reference[1..] != rowNumber ||
                    cell.Element(SheetNamespace + "f") is not null || !cells.TryAdd(reference[0], CellValue(cell, strings)))
                {
                    invalid = true;
                }
            }
            rows.Add(new Row(number, cells, invalid));
        }
        return new Sheet((string?)sheet.Attribute("name") ?? "", rows);
    }

    private static XElement Load(ZipArchive archive, string path)
    {
        var entry = archive.GetEntry(path) ?? throw new InvalidDataException();
        if (entry.Length > MaxXmlSize) { throw new InvalidDataException(); }
        using var stream = entry.Open();
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { MaxCharactersInDocument = MaxXmlSize });
        return XElement.Load(reader);
    }

    private static string ReadText(XElement node)
        => string.Concat(node.Elements(SheetNamespace + "t").Concat(node.Elements(SheetNamespace + "r").Elements(SheetNamespace + "t"))
            .Select(x => x.Value));

    private static bool HasInput(XElement cell)
        => cell.Element(SheetNamespace + "f") is not null || cell.Element(SheetNamespace + "v")?.Value.Length > 0 ||
            (cell.Element(SheetNamespace + "is") is { } inline && ReadText(inline).Length > 0);

    private static string CellValue(XElement cell, string[] strings)
    {
        var value = (string?)cell.Element(SheetNamespace + "v") ?? "";
        return (string?)cell.Attribute("t") switch
        {
            "inlineStr" => cell.Element(SheetNamespace + "is") is { } inline ? ReadText(inline) : "",
            "s" when int.TryParse(value, out var index) && index >= 0 && index < strings.Length => strings[index],
            null or "n" or "str" or "d" => value,
            _ => throw new InvalidDataException(),
        };
    }
}
