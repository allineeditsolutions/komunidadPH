namespace Komunidad.Application.Tenancy;

public sealed record PublishTransparencyDocument(Guid Id, string? Title, string? Category, byte[]? Pdf, bool Confirmed);
public sealed record TransparencyDocumentItem(Guid Id, string Title, string Category, DateTimeOffset PublishedAt);
public sealed record TransparencyDocumentPage(IReadOnlyList<TransparencyDocumentItem> Items, long? NextCursor);
