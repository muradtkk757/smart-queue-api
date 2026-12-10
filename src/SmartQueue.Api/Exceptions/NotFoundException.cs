namespace SmartQueue.Api.Exceptions;

/// <summary>
/// Thrown when a requested queue resource does not exist.
/// </summary>
public sealed class NotFoundException(string message) : Exception(message);
