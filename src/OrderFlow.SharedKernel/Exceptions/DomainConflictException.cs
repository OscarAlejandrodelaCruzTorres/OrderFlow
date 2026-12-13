namespace OrderFlow.SharedKernel.Exceptions;

public sealed class DomainConflictException(string message)
    : Exception(message);