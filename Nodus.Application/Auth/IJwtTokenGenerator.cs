using Nodus.Domain.Entities;

namespace Nodus.Application.Auth;

public interface IJwtTokenGenerator
{
    string GenerateToken(User user);
}