using Conge.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Conge.Infrastructure.Services;

/// <summary>
/// v124 — Congés HTEL rattachés au mauvais agent. Une période HTEL (fiche n° X) a pu être reprise chez un agent
/// alors que la liaison HTEL (annuaire) désigne aujourd'hui un autre agent pour la fiche X : liaison corrigée
/// après la reprise, ou deux liaisons inversées (ex. fiches 2408 / 5318). Décisions sans base ni réseau (testables).
/// </summary>
public static class PlanRattachementHtel
{
    /// <summary>Période déjà reprise (table conges_htel_importes) et l'agent qui la porte.</summary>
    public sealed record LienAgent(int HtelId, DateTime Du, DateTime Au, Guid DemandeId, bool Synchro, Guid EmployeId);

    /// <summary>
    /// Fiche HTEL → agent désigné par la liaison HTEL de l'annuaire, seulement quand un seul agent la porte
    /// (aucun rapprochement par le nom : rien n'est déplacé sur une ressemblance).
    /// </summary>
    public static IReadOnlyDictionary<int, Guid> ProprietairesParLiaison(IEnumerable<(Guid Id, int? IdTechnicien)> agents) =>
        agents.Where(a => a.IdTechnicien is > 0)
            .GroupBy(a => a.IdTechnicien!.Value)
            .Where(g => g.Select(a => a.Id).Distinct().Count() == 1)
            .ToDictionary(g => g.Key, g => g.First().Id);

    /// <summary>
    /// Périodes portées par un autre agent que celui de la liaison, terminées depuis <paramref name="depuis"/>
    /// (la synchronisation les reprend aussitôt chez le bon agent ; les plus anciennes sont seulement signalées).
    /// </summary>
    public static List<LienAgent> MalRattaches(IEnumerable<LienAgent> liens, IReadOnlyDictionary<int, Guid> proprietaires, DateTime depuis) =>
        liens.Where(l => proprietaires.TryGetValue(l.HtelId, out var p) && p != l.EmployeId && l.Au.Date >= depuis.Date)
            .OrderBy(l => l.Du)
            .ToList();
}

public sealed partial class ImportCongesHtelService
{
    private sealed class LienAgentSql
    {
        public int HtelId { get; set; }
        public DateTime Du { get; set; }
        public DateTime Au { get; set; }
        public Guid DemandeId { get; set; }
        public bool Synchro { get; set; }
        public Guid EmployeId { get; set; }
    }

    private async Task<List<PlanRattachementHtel.LienAgent>> LireLiensAgentsAsync(CancellationToken ct) =>
        (await db.Database.SqlQuery<LienAgentSql>($"""
                SELECT "HtelId", "Du"::timestamp AS "Du", "Au"::timestamp AS "Au", "DemandeId", "Synchro", "EmployeId" FROM conges_htel_importes
                """).ToListAsync(ct))
            .Select(l => new PlanRattachementHtel.LienAgent(l.HtelId, l.Du.Date, l.Au.Date, l.DemandeId, l.Synchro, l.EmployeId))
            .ToList();

    /// <summary>Libellés du rapport : « agent qui le porte → agent de la liaison ».</summary>
    private static List<CongeHtelAVenir> DecrireReattributions(
        IEnumerable<PlanRattachementHtel.LienAgent> liens, IReadOnlyDictionary<int, Guid> proprietaires,
        IReadOnlyDictionary<Guid, string> noms, IReadOnlyDictionary<Guid, double> jours)
    {
        string Nom(Guid id) => noms.TryGetValue(id, out var n) && n.Length > 0 ? n : "Agent";
        return liens.Select(l => new CongeHtelAVenir(
                $"{Nom(l.EmployeId)} → {Nom(proprietaires[l.HtelId])} (fiche HTEL {l.HtelId})",
                l.Du, l.Au, jours.TryGetValue(l.DemandeId, out var j) ? j : 0))
            .ToList();
    }

    /// <summary>
    /// Retire les périodes mal rattachées de l'agent qui les porte, comme un retrait de la synchronisation :
    /// jours rendus à son solde, demande et lien supprimés, absence retirée (planning, présence, paie).
    /// Vrai si tout est enregistré ; sinon rien n'a changé.
    /// </summary>
    private async Task<bool> RetirerMalRattachesAsync(List<PlanRattachementHtel.LienAgent> liens, List<string> erreurs, CancellationToken ct)
    {
        var ids = liens.Select(l => l.DemandeId).Distinct().ToList();
        var synchro = liens.Where(l => l.Synchro).Select(l => l.DemandeId).ToHashSet();
        var demandes = await db.DemandeConges.Where(d => ids.Contains(d.Id)).ToListAsync(ct);
        var employes = demandes.Select(d => d.EmployeId).Distinct().ToList();
        var soldes = await db.SoldeConges.Where(s => employes.Contains(s.EmployeId)).ToListAsync(ct);
        foreach (var d in demandes.Where(d => d.Statut == StatutDemande.Validee && d.TypeConge == TypeConge.Annuel && d.NombreJours > 0))
            soldes.FirstOrDefault(s => s.EmployeId == d.EmployeId && s.Annee == d.DateDebut.Year)?.RestituerSolde(d.NombreJours);

        try
        {
            var tableau = ids.ToArray();
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await db.SaveChangesAsync(ct);
            await db.Database.ExecuteSqlInterpolatedAsync($"""DELETE FROM demande_conge_decisions WHERE "DemandeId" = ANY({tableau})""", ct);
            await db.Database.ExecuteSqlInterpolatedAsync($"""DELETE FROM demandes_conge WHERE "Id" = ANY({tableau})""", ct);
            await db.Database.ExecuteSqlInterpolatedAsync($"""DELETE FROM conges_htel_importes WHERE "DemandeId" = ANY({tableau})""", ct);
            await tx.CommitAsync(ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Synchro HTEL : congés mal rattachés non corrigés.");
            db.ChangeTracker.Clear();
            erreurs.Add("Congés HTEL rattachés au mauvais agent non corrigés (base occupée) : rien n'a été modifié, nouvel essai à la prochaine synchronisation.");
            return false;
        }

        foreach (var d in demandes)
        {
            try
            {
                if (synchro.Contains(d.Id))
                    await publisher.PublishCongeHtelAVenirRetireAsync(d.EmployeId, d.Id, ct);
                else
                    await publisher.PublishCongeHistoriqueRetireAsync(d.EmployeId, d.Id, ct: ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                erreurs.Add($"Absence du {d.DateDebut:dd/MM/yyyy} au {d.DateFin:dd/MM/yyyy} non retirée du planning de l'ancien agent.");
                logger.LogWarning(ex, "Synchro HTEL : absence mal rattachée non retirée pour la demande {DemandeId}.", d.Id);
            }
        }
        logger.LogInformation("Synchro HTEL : {N} congé(s) HTEL rattaché(s) au mauvais agent retiré(s) pour être repris chez le bon.", demandes.Count);
        return true;
    }
}
