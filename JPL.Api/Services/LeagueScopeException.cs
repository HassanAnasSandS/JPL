namespace JPL.Api.Services;

/// <summary>Request needs league data but has no (known) league. Returned as HTTP 400.</summary>
public sealed class LeagueScopeException(string message) : Exception(message);
