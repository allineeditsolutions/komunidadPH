using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Komunidad.Application.Tenancy;

namespace Komunidad.Api.Reports;

internal static class DeveloperHandoverArchive
{
    internal static byte[] Build(DeveloperHandoverSnapshot snapshot)
    {
        using var output = new MemoryStream();
        using (var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            var files = new Dictionary<string, string>();
            foreach (var file in snapshot.Files)
            {
                Write(file.Name, file.Content);
                files.Add(file.Name, Convert.ToHexStringLower(SHA256.HashData(file.Content)));
            }
            Write("manifest.json", JsonSerializer.SerializeToUtf8Bytes(new
            {
                schemaVersion = 1,
                currency = "PHP",
                boardReview = snapshot.BoardReview,
                snapshot = snapshot.Preview,
                sha256ByFile = files
            }, new JsonSerializerOptions(JsonSerializerOptions.Web) { WriteIndented = true }));

            void Write(string name, byte[] content)
            {
                var entry = archive.CreateEntry(name, name.EndsWith(".pdf", StringComparison.Ordinal) ? CompressionLevel.NoCompression : CompressionLevel.Fastest);
                entry.LastWriteTime = snapshot.Preview.AsOf;
                using var stream = entry.Open();
                stream.Write(content);
            }
        }
        return output.ToArray();
    }
}
