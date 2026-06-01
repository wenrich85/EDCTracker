namespace MortgageLaw.EdcTracker.Services.Encompass;

public record EncompassTokenResult(
    bool Success,
    int? HttpStatus,
    string? AccessToken,
    int? ExpiresIn,
    string? Error);
