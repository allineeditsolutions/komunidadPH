using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Komunidad.Application.Tenancy;

namespace Komunidad.Api.Reports;

internal static class AnnualStatementArchive
{
    internal static byte[] Build(AnnualStatementPackageFile package)
    {
        using var output = new MemoryStream();
        using (var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            var files = new Dictionary<string, string>();
            void AddFile(string name, byte[] bytes)
            {
                Write(archive, name, bytes, package.PreparedAt);
                files.Add(name, Convert.ToHexStringLower(SHA256.HashData(bytes)));
            }

            AddFile("verified-financial-statement.pdf", package.Statement);
            if (package.Certification is { } certification) { AddFile("certification-and-attestation.pdf", certification); }
            if (package.AuditReport is { } report) { AddFile("external-audit-report.pdf", report); }
            AddFile("signed-fund-reconciliation.csv", Encoding.UTF8.GetBytes("\uFEFF" + package.ReconciliationCsv));
            AddFile("summation-of-expenses.csv", Encoding.UTF8.GetBytes("\uFEFF" + package.ExpensesCsv));
            Write(archive, "manifest.json", JsonSerializer.SerializeToUtf8Bytes(new
            {
                schemaVersion = 1,
                package.PackageId,
                package.AssociationId,
                package.AssociationName,
                calendarYear = package.Year,
                package.ReconciliationId,
                package.LedgerSha256,
                package.BoardReference,
                package.SignedAt,
                package.PreparedAt,
                sha256ByFile = files
            }, new JsonSerializerOptions(JsonSerializerOptions.Web) { WriteIndented = true }), package.PreparedAt);
        }
        return output.ToArray();
    }

    private static void Write(ZipArchive archive, string name, byte[] bytes, DateTimeOffset preparedAt)
    {
        var entry = archive.CreateEntry(name, name.EndsWith(".pdf", StringComparison.Ordinal) ? CompressionLevel.NoCompression : CompressionLevel.Fastest);
        entry.LastWriteTime = preparedAt;
        using var stream = entry.Open();
        stream.Write(bytes);
    }
}
