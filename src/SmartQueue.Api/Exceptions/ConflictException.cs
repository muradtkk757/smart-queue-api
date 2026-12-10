namespace SmartQueue.Api.Exceptions;

/// <summary>
/// Thrown when an operation conflicts with the current state of a queue entry.
/// </summary>
public sealed class ConflictException(string message) : Exception(message);
