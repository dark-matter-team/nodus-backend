namespace Nodus.Application.Exceptions;

public abstract class AppException(string message, Exception? innerException = null)
    : Exception(message, innerException);

public sealed class ValidationException(string message) : AppException(message);

public sealed class UnauthorizedException(string message) : AppException(message);

public sealed class ForbiddenException(string message) : AppException(message);

public sealed class NotFoundException(string message) : AppException(message);

public sealed class ConflictException(string message) : AppException(message);

public sealed class ServiceUnavailableException(string message, Exception? innerException = null)
    : AppException(message, innerException);

public sealed class TooManyRequestsException(string message) : AppException(message);