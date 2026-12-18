namespace SurveyX.Toolkit.Contracts;

public enum AccountAccess { Anonymous, Authorized, Denied, Offline, Unknown }
public sealed record AccountSnapshot(AccountAccess Access);
public interface IAccountStatus
{
    ValueTask<AccountSnapshot> GetStatusAsync(CancellationToken cancellationToken);
}

// Closed structured event schema. No file paths, account details, coordinates, or free-form messages.
public enum LocalEventCode { CatalogRequested, CatalogReady, CatalogUnavailable }
public readonly record struct LocalEvent(DateTimeOffset Timestamp, LocalEventCode Code);
public interface ILocalEventSink
{
    void Write(LocalEvent entry);
}
