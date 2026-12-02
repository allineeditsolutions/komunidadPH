using System.Globalization;
using Komunidad.Application.Tenancy;
using PdfSharp;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;

namespace Komunidad.Api.Reports;

internal static class BoardPackPdf
{
    private static readonly XSolidBrush Ink = new(XColor.FromArgb(19, 38, 50));
    private static readonly XSolidBrush Muted = new(XColor.FromArgb(70, 88, 96));
    private static readonly XSolidBrush Teal = new(XColor.FromArgb(26, 109, 93));
    private static readonly XSolidBrush Pale = new(XColor.FromArgb(239, 246, 244));
    private static readonly XPen Rule = new(XColor.FromArgb(211, 224, 222), .65);
    private const double Left = 40;
    private const double Right = 555;
    private const string Family = "Bitstream Vera Sans";

    static BoardPackPdf() => GlobalFontSettings.FontResolver = new BoardPackFonts();

    internal static byte[] Render(MonthlyBoardPack data)
    {
        using var document = new PdfDocument();
        document.Info.Title = "KomunidadPH Monthly board pack";
        var page = document.AddPage();
        page.Size = PageSize.A4;
        using (var canvas = XGraphics.FromPdfPage(page))
        {
            DrawHeader(canvas, data);
            DrawCollections(canvas, data);
            var next = DrawBudget(canvas, data);
            DrawOpenItems(canvas, data, next);
            DrawFooter(canvas);
        }
        using var output = new MemoryStream();
        document.Save(output, closeStream: false);
        return output.ToArray();
    }

    private static void DrawHeader(XGraphics canvas, MonthlyBoardPack data)
    {
        canvas.DrawRectangle(Teal, Left, 39, 32, 4);
        Draw(canvas, "KomunidadPH", Font(11, bold: true), Teal, Left, 53);
        Draw(canvas, "Monthly board pack", Font(27, bold: true), Ink, Left, 70);
        var name = string.Join(' ', data.AssociationName.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var nameFont = Font(11);
        while (canvas.MeasureString(name, nameFont).Width > Right - Left)
        {
            var breaks = StringInfo.ParseCombiningCharacters(name.TrimEnd('…'));
            name = name[..breaks[^1]] + "…";
        }
        Draw(canvas, name, nameFont, Ink, Left, 109);
        Draw(canvas, $"{FormatDate(data.Month, "MMMM yyyy")}  |  Activity through {FormatDate(data.Through, "dd MMM yyyy")} (PH)",
            Font(10), Muted, Left, 129);
    }

    private static void DrawCollections(XGraphics canvas, MonthlyBoardPack data)
    {
        Draw(canvas, "Monthly financial summary", Font(14, bold: true), Ink, Left, 159);
        var items = new (string Label, long Amount)[]
        {
            ("Gross collections", data.GrossCollectionsCentavos), ("Collection adjustments", data.CollectionAdjustmentsCentavos),
            ("Net collections", data.NetCollectionsCentavos), ("Approved expenses", data.ApprovedExpensesCentavos),
        };
        const double gutter = 8;
        var box = (Right - Left - gutter * (items.Length - 1)) / items.Length;
        for (var index = 0; index < items.Length; index++)
        {
            var x = Left + index * (box + gutter);
            canvas.DrawRectangle(Pale, x, 183, box, 55);
            Draw(canvas, items[index].Label, Font(8.5), Muted, x + 9, 192);
            var value = Money(items[index].Amount);
            var amountFont = Font(10, bold: true);
            if (canvas.MeasureString(value, amountFont).Width > box - 18) { amountFont = Font(8, bold: true); }
            Draw(canvas, value, amountFont, Ink, x + 9, 207);
            Draw(canvas, "PHP", Font(7), Muted, x + 9, 222);
        }
    }

    private static double DrawBudget(XGraphics canvas, MonthlyBoardPack data)
    {
        Draw(canvas, "Budget vs actual", Font(14, bold: true), Ink, Left, 263);
        Draw(canvas, data.HasApprovedBudget
            ? "Latest approved annual budget compared with approved spending through the selected month (PHP)."
            : "Spending through the selected month (PHP). An approved annual budget is unavailable.",
            Font(9), Muted, Left, 284);
        const double category = 114;
        const double budget = 360;
        const double actual = 456;
        const double remaining = Right - 8;
        canvas.DrawRectangle(Pale, Left, 305, Right - Left, 22);
        var heading = Font(8.5, bold: true);
        Draw(canvas, "Fund", heading, Ink, Left + 8, 311);
        Draw(canvas, "Category", heading, Ink, category, 311);
        DrawRight(canvas, "Annual budget", heading, Ink, budget, 311);
        DrawRight(canvas, "Actual YTD", heading, Ink, actual, 311);
        DrawRight(canvas, "Remaining", heading, Ink, remaining, 311);
        var y = 327d;
        var text = Font(9);
        foreach (var line in data.BudgetLines)
        {
            Draw(canvas, line.Fund, text, Ink, Left + 8, y + 4);
            Draw(canvas, line.Category, text, Ink, category, y + 4);
            DrawRight(canvas, data.HasApprovedBudget ? Money(line.BudgetCentavos) : "—", text, Ink, budget, y + 4);
            DrawRight(canvas, Money(line.ActualCentavos), text, Ink, actual, y + 4);
            DrawRight(canvas, data.HasApprovedBudget ? Money(line.BudgetCentavos - line.ActualCentavos) : "—",
                text, Ink, remaining, y + 4);
            y += 16;
            canvas.DrawLine(Rule, Left, y, Right, y);
        }
        if (data.BudgetLines.Count == 0)
        {
            Draw(canvas, "No budget or approved spending entries for this period.", text, Muted, Left + 8, y + 7);
            y += 23;
        }
        return y + 21;
    }

    private static void DrawOpenItems(XGraphics canvas, MonthlyBoardPack data, double y)
    {
        Draw(canvas, "Open items", Font(14, bold: true), Ink, Left, y);
        Draw(canvas, $"Association-wide queues as of {FormatDate(data.PreparedOn, "dd MMM yyyy")} (PH).",
            Font(9), Muted, Left, y + 21);
        var items = new (string Label, int Count)[]
        {
            ("Deposits awaiting review", data.OpenItems.Deposits), ("Unresolved charge disputes", data.OpenItems.Disputes),
            ("Expenses awaiting decision", data.OpenItems.Expenses), ("Budget proposals awaiting decision", data.OpenItems.Budgets),
            ("Settings changes awaiting decision", data.OpenItems.Settings),
        };
        y += 41;
        var text = Font(9);
        foreach (var item in items)
        {
            Draw(canvas, item.Label, text, Ink, Left + 8, y);
            DrawRight(canvas, item.Count.ToString("N0", CultureInfo.InvariantCulture), text, Ink, Right - 8, y);
            canvas.DrawLine(Rule, Left, y + 15, Right, y + 15);
            y += 18;
        }
    }

    private static void DrawFooter(XGraphics canvas)
    {
        canvas.DrawLine(Rule, Left, 752, Right, 752);
        Draw(canvas, "Powered by", Font(8.5), Muted, Left, 781);
        using var logo = OpenResource("all-i-need-horizontal.png");
        using var image = XImage.FromStream(logo);
        canvas.DrawImage(image, Left + 60, 760, 150, 150 * image.PointHeight / image.PointWidth);
        DrawRight(canvas, "Board reporting  |  1", Font(8.5), Muted, Right, 781);
    }

    private static string Money(long cents) => (cents / 100m).ToString("N2", CultureInfo.InvariantCulture);
    private static string FormatDate(DateOnly date, string format) => date.ToString(format, CultureInfo.InvariantCulture);
    private static XFont Font(double size, bool bold = false) => new(Family, size, bold ? XFontStyleEx.Bold : XFontStyleEx.Regular);

    private static void Draw(XGraphics canvas, string text, XFont font, XBrush brush, double x, double y) =>
        canvas.DrawString(text, font, brush, new XRect(x, y, 0, 0), XStringFormats.TopLeft);

    private static void DrawRight(XGraphics canvas, string text, XFont font, XBrush brush, double x, double y) =>
        Draw(canvas, text, font, brush, x - canvas.MeasureString(text, font).Width, y);

    private static Stream OpenResource(string name) => typeof(BoardPackPdf).Assembly.GetManifestResourceStream(
        $"Komunidad.Api.Reports.{name}") ?? throw new InvalidOperationException($"Missing PDF asset {name}.");

    private sealed class BoardPackFonts : IFontResolver
    {
        public FontResolverInfo? ResolveTypeface(string familyName, bool bold, bool italic) =>
            familyName.Equals(Family, StringComparison.OrdinalIgnoreCase) && !italic ? new(bold ? "VeraBd" : "Vera") : null;

        public byte[] GetFont(string faceName)
        {
            using var stream = OpenResource($"Fonts.{faceName}.ttf");
            using var bytes = new MemoryStream();
            stream.CopyTo(bytes);
            return bytes.ToArray();
        }
    }
}
