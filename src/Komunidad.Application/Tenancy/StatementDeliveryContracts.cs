namespace Komunidad.Application.Tenancy;

public sealed record StatementDeliveryReceipt(int Delivered, int AlreadyDelivered, int NoRecipient);
public sealed record ReceivedStatement(Guid RunId, Guid UnitId, string UnitCode, DateOnly DueOn, DateTimeOffset DeliveredAt);
public sealed record StatementEmailReceipt(int Submitted, int Unconfirmed, int PreviouslyAttempted, int AwaitingVerifiedEmail, int Remaining);
public sealed record StatementSmsReceipt(int Submitted, int Unconfirmed, int Skipped, int PreviouslyAttempted, int Remaining);
