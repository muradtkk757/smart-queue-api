namespace SmartQueue.Api.Exceptions;

/// <summary>
/// Thrown when client input fails business validation rules.
/// </summary>
public sealed class BadRequestException(string message) : Exception(message);
