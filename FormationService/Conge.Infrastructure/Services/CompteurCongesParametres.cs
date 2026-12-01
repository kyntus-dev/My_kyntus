using System.Globalization;
using Conge.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Conge.Infrastructure.Services;

/// <summary>
/// v105 — Début de l'historique repris de l'API HTEL : point de départ au plus tôt du compteur cumulé
/// des congés (table <c>conges_parametres</c>, créée au démarrage ; aucune table existante modifiée).
/// <list type="bullet">
/// <item>Fixé au 1er janvier de la plus ancienne année reprise de l'API HTEL (jamais avancé ensuite) ;</item>
/// <item>absent tant qu'aucun historique n'est repris : le solde annuel d'avant la v105 s'applique ;</item>
/// <item>retiré si toute la reprise HTEL est annulée.</item>
/// </list>
/// </summary>
public static class CompteurCongesParametres
{
    public const string CleDebut = "compteur_debut";

    public const string CreerTable = """
        CREATE TABLE IF NOT EXISTS conges_parametres (
            "Cle" character varying(60) NOT NULL PRIMARY KEY,
            "Valeur" character varying(200) NOT NULL,
            "ModifieLe" timestamp with time zone NOT NULL DEFAULT now()
        );
        """;

    /// <summary>Première ouverture : départ = 1er janvier de la plus ancienne année déjà reprise de HTEL.</summary>
    public const string InitialiserDepuisHistorique = """
        INSERT INTO conges_parametres ("Cle", "Valeur", "ModifieLe")
        SELECT 'compteur_debut', to_char(make_date(min(extract(year FROM d."DateDebut"))::int, 1, 1), 'YYYY-MM-DD'), now()
        FROM conges_htel_importes h
        JOIN demandes_conge d ON d."Id" = h."DemandeId"
        HAVING count(*) > 0
        ON CONFLICT ("Cle") DO NOTHING;
        """;

    private sealed class Ligne
    {
        public string Valeur { get; set; } = string.Empty;
    }

    /// <summary>Début de l'historique, ou null (compteur cumulé pas encore ouvert, ou base sans la table).</summary>
    public static async Task<DateOnly?> LireDebutAsync(CongeDbContext db, CancellationToken ct)
    {
        try
        {
            var v = await db.Database
                .SqlQuery<Ligne>($"""SELECT "Valeur" FROM conges_parametres WHERE "Cle" = {CleDebut}""")
                .FirstOrDefaultAsync(ct);
            // v107 — départ effectif : au plus tard le 1er janvier de l'année précédente.
            return v is not null && DateOnly.TryParseExact(v.Valeur, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
                ? Conge.Domain.Entities.CompteurConges.DebutEffectif(d, DateOnly.FromDateTime(DateTime.Today))
                : null;
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return null;
        }
    }

    /// <summary>Recule le début de l'historique au 1er janvier de <paramref name="annee"/> (jamais ne l'avance).</summary>
    public static Task FixerDebutAsync(CongeDbContext db, int annee, CancellationToken ct)
    {
        var date = new DateOnly(annee, 1, 1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO conges_parametres ("Cle", "Valeur", "ModifieLe") VALUES ({CleDebut}, {date}, now())
            ON CONFLICT ("Cle") DO UPDATE SET "Valeur" = LEAST(conges_parametres."Valeur", EXCLUDED."Valeur"), "ModifieLe" = now()
            """, ct);
    }

    /// <summary>v105.1 — Départ fixé à la main par les RH (date exacte, peut avancer ou reculer).</summary>
    public static Task DefinirDebutAsync(CongeDbContext db, DateOnly debut, CancellationToken ct)
    {
        var date = debut.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO conges_parametres ("Cle", "Valeur", "ModifieLe") VALUES ({CleDebut}, {date}, now())
            ON CONFLICT ("Cle") DO UPDATE SET "Valeur" = EXCLUDED."Valeur", "ModifieLe" = now()
            """, ct);
    }

    public static Task RetirerDebutAsync(CongeDbContext db, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync($"""DELETE FROM conges_parametres WHERE "Cle" = {CleDebut}""", ct);
}
