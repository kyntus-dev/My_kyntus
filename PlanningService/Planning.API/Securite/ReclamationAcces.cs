using System.Globalization;
using System.Security.Claims;
using Kyntus.Iam;
using Kyntus.Identity.Jwt;
using Planning.Application.Abstractions;
using Planning.Infrastructure.Services;
using KyntusRoleNames = Kyntus.Messaging.Contracts.KyntusRoleNames;

namespace Planning.API.Securite;

/// <summary>
/// v152 — Accès à une réclamation (et à ses pièces jointes / commentaires) : son auteur, la personne à qui elle est
/// assignée, Admin / RH / Audit, et l'encadrant (rôle de traitement ou « Traiter les demandes » accordé) dont le
/// périmètre couvre l'auteur. Plus de lecture d'une demande d'autrui par son numéro.
/// </summary>
public sealed class ReclamationAcces(IReclamationService service, IReclamationPerimetre perimetre, IPolicyEvaluator policy)
{
    private static readonly string[] RolesTraitement = [KyntusRoleNames.Rh, KyntusRoleNames.Manager, KyntusRoleNames.Rp, KyntusRoleNames.Admin, KyntusRoleNames.Audit];

    public async Task<IReadOnlyCollection<string>?> AuteursAsync(ClaimsPrincipal user, CancellationToken ct)
    {
        var role = user.GetAuthRole();
        var global = !ReclamationPerimetre.VoitTout(role)
            && (await policy.EvaluateAsync(new PolicyRequest(user.GetSubjectId() ?? Guid.Empty, role ?? KyntusRoleNames.Employee, "perimetre.global.View", "platform"), ct)).Allowed;
        return await perimetre.AuteursAsync(user.GetAuthUserId(), user.GetSubjectId(), role, global, ct);
    }

    public static IReadOnlyList<string> Identifiants(ClaimsPrincipal user)
    {
        var res = new List<string>();
        var nameId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!string.IsNullOrWhiteSpace(nameId)) res.Add(nameId);
        if (user.GetAuthUserId() is int a && a > 0) res.Add(a.ToString(CultureInfo.InvariantCulture));
        if (user.GetSubjectId() is Guid g && g != Guid.Empty) res.Add(g.ToString());
        return res;
    }

    /// <summary>null : demande introuvable ; false : refus ; true : accès.</summary>
    public async Task<bool?> PeutVoirAsync(ClaimsPrincipal user, int id, bool traitement, CancellationToken ct)
    {
        var acces = await service.AccesAsync(id);
        if (acces is null) return null;
        var moi = Identifiants(user);
        if (!traitement && moi.Contains(acces.Value.Auteur, StringComparer.OrdinalIgnoreCase)) return true;
        if (acces.Value.Assignee is string a && moi.Contains(a, StringComparer.OrdinalIgnoreCase)) return true;
        var role = user.GetAuthRole();
        var traiteur = RolesKyntusAttribute.EstAutorise(role, RolesTraitement)
            || (await policy.EvaluateAsync(new PolicyRequest(user.GetSubjectId() ?? Guid.Empty, role ?? KyntusRoleNames.Employee, "qualite.admin.View", "platform"), ct)).Allowed;
        if (!traiteur) return false;
        var auteurs = await AuteursAsync(user, ct);
        return auteurs is null || auteurs.Contains(acces.Value.Auteur, StringComparer.OrdinalIgnoreCase);
    }
}
