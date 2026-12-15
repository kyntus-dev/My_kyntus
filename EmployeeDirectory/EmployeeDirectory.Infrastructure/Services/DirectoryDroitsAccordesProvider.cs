using System.Security.Claims;
using EmployeeDirectory.Application.Abstractions;
using Kyntus.Iam;

namespace EmployeeDirectory.Infrastructure.Services;

/// <summary>
/// v152 — Droits accordés à l'appelant (rôle + compte, retraits déduits), lus directement dans l'annuaire :
/// mêmes clés que <c>GET /api/iam/effective-permissions</c>. Sert au contrôle « rôle écrit en dur OU rubrique
/// accordée » (<see cref="DroitAccordeAuthorizationHandler"/>).
/// </summary>
public sealed class DirectoryDroitsAccordesProvider(IIamReadService iam) : IDroitsAccordesProvider
{
    private static readonly IReadOnlySet<string> Aucun = new HashSet<string>();

    public async Task<IReadOnlySet<string>> GetAsync(ClaimsPrincipal user, CancellationToken ct = default)
    {
        var subject = KyntusAdminClaims.SubjectId(user);
        var role = KyntusAdminClaims.Role(user);
        if (subject is null || string.IsNullOrWhiteSpace(role)) return Aucun;
        var dto = await iam.GetEffectivePermissionsAsync(subject.Value, role, ct);
        return DroitsAccordes.Normaliser(dto.Permissions);
    }
}
