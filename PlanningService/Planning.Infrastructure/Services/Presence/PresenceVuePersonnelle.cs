using Microsoft.EntityFrameworkCore;
using Planning.Infrastructure.Persistence;

namespace Planning.Infrastructure.Services.Presence;

/// <summary>
/// v197 — « Tableau de présence : sa ligne seulement » : comptes (par adresse e-mail) qui, quel que soit leur rôle,
/// ne voient dans le tableau des présences (et l'export paie) que leur propre ligne, en lecture.
/// Réglé par Admin / RH dans Congés › Paramètres › Exceptions (même écran que les exceptions de congés).
/// </summary>
public static class PresenceVuePersonnelle
{
    public static Task EnsureTableAsync(AppDbContext db, CancellationToken ct = default) =>
        db.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS presence_vue_personnelle (
                "Email" character varying(256) NOT NULL PRIMARY KEY,
                "UpdatedAt" timestamp with time zone NOT NULL DEFAULT now()
            );
            """,
            ct);

    public static string Normaliser(string? email) => (email ?? "").Trim().ToLowerInvariant();

    /// <summary>Vrai si ce compte ne voit que sa ligne. Faux si la table n'existe pas encore (base de test, etc.).</summary>
    public static async Task<bool> ActiveAsync(AppDbContext db, string? email, CancellationToken ct = default)
    {
        var e = Normaliser(email);
        if (e.Length == 0 || !db.Database.IsRelational()) return false;
        try
        {
            return await db.Database
                .SqlQueryRaw<int>("SELECT 1 AS \"Value\" FROM presence_vue_personnelle WHERE \"Email\" = {0}", e)
                .AnyAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false;
        }
    }

    public static async Task<IReadOnlyList<string>> ListerAsync(AppDbContext db, CancellationToken ct = default) =>
        await db.Database.SqlQueryRaw<string>("SELECT \"Email\" AS \"Value\" FROM presence_vue_personnelle ORDER BY 1").ToListAsync(ct);

    public static async Task DefinirAsync(AppDbContext db, string email, bool actif, CancellationToken ct = default)
    {
        var e = Normaliser(email);
        if (e.Length == 0) throw new ArgumentException("Adresse e-mail manquante.");
        if (actif)
            await db.Database.ExecuteSqlRawAsync(
                "INSERT INTO presence_vue_personnelle (\"Email\", \"UpdatedAt\") VALUES ({0}, now()) ON CONFLICT (\"Email\") DO UPDATE SET \"UpdatedAt\" = now()", [e], ct);
        else
            await db.Database.ExecuteSqlRawAsync("DELETE FROM presence_vue_personnelle WHERE \"Email\" = {0}", [e], ct);
    }
}
