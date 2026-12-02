namespace Komunidad.Application.Tenancy;

public sealed record VendorDocument(string? Name, bool Required, bool Verified, DateOnly? ExpiresOn);
public sealed record SaveVendorRequest(Guid Id, string? Name, string? Service, decimal? Rating, bool Active,
    int Revision, IReadOnlyList<VendorDocument?>? Documents);
public sealed record VendorDocumentItem(string Name, bool Required, bool Verified, DateOnly? ExpiresOn, string Status);
public sealed record VendorItem(Guid Id, string Name, string Service, decimal? Rating, bool Active, bool Eligible,
    long CompletedJobs, int Revision, IReadOnlyList<VendorDocumentItem> Documents);
public sealed record VendorPage(IReadOnlyList<VendorItem> Items, long? NextCursor);
