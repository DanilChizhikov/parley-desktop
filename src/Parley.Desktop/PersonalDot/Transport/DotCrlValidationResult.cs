namespace Parley.Desktop.PersonalDot.Transport;

internal readonly record struct DotCrlValidationResult(DateTimeOffset? Expires, bool Revoked);
