using Auth.Domain.Entities;
using Auth.Domain.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;

namespace Auth.Infrastructure.Security;

public class JwtService : IJwtService
{
    private readonly string _secretKey;
    private readonly string _issuer;
    private readonly string _audience;
    private readonly int _accessTokenExpirationMinutes;

    public int AccessTokenExpiresInSeconds => Math.Max(60, _accessTokenExpirationMinutes * 60);

    public JwtService(IConfiguration configuration)
    {
        _secretKey = configuration["JwtSettings:Secret"]
            ?? throw new InvalidOperationException("JWT SecretKey non configurée");
        _issuer = configuration["JwtSettings:Issuer"]
            ?? configuration["Jwt:Issuer"]
            ?? "AuthService";
        _audience = configuration["JwtSettings:Audience"]
            ?? configuration["Jwt:Audience"]
            ?? "AuthServiceClient";
        _accessTokenExpirationMinutes = int.Parse(
            configuration["JwtSettings:AccessTokenExpirationMinutes"]
            ?? configuration["Jwt:AccessTokenExpirationMinutes"]
            ?? "60");
    }

    public string GenerateAccessToken(User user)
    {
        var subjectId = user.SubjectId == Guid.Empty ? Guid.NewGuid() : user.SubjectId;
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, subjectId.ToString()),
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(ClaimTypes.Name, user.Username),
            new(ClaimTypes.Email, user.Email),
            new(ClaimTypes.Role, user.Role?.Name ?? "User"),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
        };
        // v60 — Super Admin : rôle « Admin » inchangé (toute la plateforme le reconnaît) + marqueur signé.
        if (user.EstSuperAdminEffectif)
            claims.Add(new Claim("kyntus_super_admin", "true"));
        // v131 — Mot de passe commun de première connexion : l'interface impose « Mon mot de passe ».
        if (user.DoitChangerMotDePasse)
            claims.Add(new Claim("kyntus_doit_changer_mdp", "true"));

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_secretKey));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var token = new JwtSecurityToken(
            issuer: _issuer,
            audience: _audience,
            claims: claims,
            expires: DateTime.UtcNow.AddMinutes(_accessTokenExpirationMinutes),
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    public string GenerateRefreshToken()
    {
        var randomNumber = new byte[64];
        using var rng = RandomNumberGenerator.Create();
        rng.GetBytes(randomNumber);
        return Convert.ToBase64String(randomNumber);
    }

    public ClaimsPrincipal? ValidateToken(string token)
    {
        var tokenHandler = new JwtSecurityTokenHandler();
        var key = Encoding.UTF8.GetBytes(_secretKey);

        try
        {
            var validationParameters = new TokenValidationParameters
            {
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = new SymmetricSecurityKey(key),
                ValidateIssuer = true,
                ValidIssuer = _issuer,
                ValidateAudience = true,
                ValidAudience = _audience,
                ValidateLifetime = true,
                ClockSkew = TimeSpan.Zero,
            };

            var principal = tokenHandler.ValidateToken(token, validationParameters, out SecurityToken validatedToken);

            if (validatedToken is not JwtSecurityToken jwtToken ||
                !jwtToken.Header.Alg.Equals(SecurityAlgorithms.HmacSha256, StringComparison.InvariantCultureIgnoreCase))
            {
                return null;
            }

            return principal;
        }
        catch
        {
            return null;
        }
    }
}
