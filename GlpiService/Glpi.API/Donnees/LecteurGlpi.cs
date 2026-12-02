using System.Data.Common;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using MySqlConnector;

namespace Glpi.API.Donnees;

/// <summary>
/// Lecture de GLPI, STRICTEMENT EN LECTURE SEULE : session et transaction « READ ONLY » (MySQL refuse alors
/// toute écriture, quel que soit le compte), délais courts, uniquement des SELECT sur les tables vérifiées
/// lors de l'audit du 30/11/2026 (GLPI 11.0.5, MySQL 8.0). Le tableau ne lit aucune donnée sur les demandeurs ;
/// seules les alertes mail (v93d) lisent, pour les nouveaux tickets, la description et le nom du demandeur.
/// </summary>
public sealed partial class LecteurGlpi(IOptions<GlpiOptions> options, ILogger<LecteurGlpi> logger)
{
    private readonly GlpiOptions _o = options.Value;

    public bool EstConfigure => !string.IsNullOrWhiteSpace(_o.ConnectionString);

    [GeneratedRegex(@"\((\d+)\)\s*$")]
    private static partial Regex IdEnFinDeNom();

    private string ChaineConnexion() => new MySqlConnectionStringBuilder(_o.ConnectionString)
    {
        ConnectionTimeout = 5,
        DefaultCommandTimeout = 30,
        ConvertZeroDateTime = true,
        AllowUserVariables = false,
        Pooling = true,
    }.ConnectionString;

    public async Task<Instantane> LireAsync(CancellationToken ct)
    {

        TimeZoneInfo? fuseau = null;
        if (_o.DatesEnUtc)
        {
            try { fuseau = TimeZoneInfo.FindSystemTimeZoneById(_o.Fuseau); }
            catch (TimeZoneNotFoundException) { logger.LogWarning("Fuseau {Fuseau} introuvable : dates GLPI laissées en UTC.", _o.Fuseau); }
        }
        DateTime Local(DateTime d) => fuseau is null ? d : TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(d, DateTimeKind.Utc), fuseau);

        await using var cn = new MySqlConnection(ChaineConnexion());
        await cn.OpenAsync(ct);
        await ExecAsync(cn, "SET SESSION TRANSACTION READ ONLY; START TRANSACTION READ ONLY;", ct);
        try
        {
            var tickets = new List<TicketGlpi>(8192);
            await using (var r = await QueryAsync(cn,
                "SELECT id, COALESCE(name, ''), date, solvedate, closedate, status, type, " +
                "COALESCE(itilcategories_id, 0), COALESCE(locations_id, 0) " +
                "FROM glpi_tickets WHERE is_deleted = 0", ct))
            {
                while (await r.ReadAsync(ct))
                {
                    if (r.IsDBNull(2)) continue;
                    tickets.Add(new TicketGlpi(
                        Convert.ToInt32(r.GetValue(0)),
                        r.GetString(1),
                        Local(r.GetDateTime(2)),
                        r.IsDBNull(3) ? null : Local(r.GetDateTime(3)),
                        r.IsDBNull(4) ? null : Local(r.GetDateTime(4)),
                        Convert.ToInt32(r.GetValue(5)),
                        Convert.ToInt32(r.GetValue(6)),
                        Convert.ToInt32(r.GetValue(7)),
                        Convert.ToInt32(r.GetValue(8))));
                }
            }

            var categories = await DictionnaireAsync(cn, "SELECT id, COALESCE(completename, name, '') FROM glpi_itilcategories", ct);
            var lieux = await DictionnaireAsync(cn, "SELECT id, COALESCE(completename, name, '') FROM glpi_locations", ct);

            var membres = new Dictionary<int, string>();
            await using (var cmd = new MySqlCommand(
                "SELECT u.id, COALESCE(u.firstname, ''), COALESCE(u.realname, ''), COALESCE(u.name, '') " +
                "FROM glpi_users u JOIN glpi_groups_users gu ON gu.users_id = u.id " +
                "JOIN glpi_groups g ON g.id = gu.groups_id WHERE g.name = @groupe", cn))
            {
                cmd.Parameters.AddWithValue("@groupe", _o.GroupeSupport);
                await using var r = await cmd.ExecuteReaderAsync(ct);
                while (await r.ReadAsync(ct))
                {
                    var nom = $"{r.GetString(1)} {r.GetString(2)}".Trim();
                    membres[Convert.ToInt32(r.GetValue(0))] = nom.Length > 0 ? nom : r.GetString(3);
                }
            }

            var passages = new List<PassageStatut>(8192);
            await using (var r = await QueryAsync(cn,
                "SELECT items_id, new_value, COALESCE(user_name, ''), date_mod FROM glpi_logs " +
                "WHERE itemtype = 'Ticket' AND id_search_option = 12 AND new_value IN ('5', '6')", ct))
            {
                while (await r.ReadAsync(ct))
                {
                    if (r.IsDBNull(3)) continue;
                    var m = IdEnFinDeNom().Match(r.GetString(2));
                    passages.Add(new PassageStatut(
                        Convert.ToInt32(r.GetValue(0)),
                        int.Parse(r.GetString(1)),
                        m.Success ? int.Parse(m.Groups[1].Value) : null,
                        Local(r.GetDateTime(3))));
                }
            }

            var attribues = new Dictionary<int, List<int>>();
            await using (var r = await QueryAsync(cn, "SELECT tickets_id, users_id FROM glpi_tickets_users WHERE type = 2", ct))
            {
                while (await r.ReadAsync(ct))
                {
                    var t = Convert.ToInt32(r.GetValue(0));
                    if (!attribues.TryGetValue(t, out var l)) attribues[t] = l = [];
                    l.Add(Convert.ToInt32(r.GetValue(1)));
                }
            }

            return new Instantane
            {
                Tickets = tickets,
                Categories = categories,
                Lieux = lieux,
                MembresSupport = membres,
                Passages = passages,
                Attribues = attribues.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray()),
                LuLe = DateTime.UtcNow,
            };
        }
        finally
        {
            try { await ExecAsync(cn, "COMMIT;", CancellationToken.None); }
            catch (Exception ex) { logger.LogDebug(ex, "Fin de transaction GLPI"); }
        }
    }

    /// <summary>
    /// Alertes mail (v93d) : pour quelques NOUVEAUX tickets seulement, lit la description, les noms des
    /// demandeurs et si l'auteur ou un demandeur a le profil GLPI <paramref name="profilRh"/>. Même garde-fous :
    /// session READ ONLY, uniquement des SELECT, valeurs passées en paramètres.
    /// </summary>
    public async Task<Dictionary<int, DetailTicketAlerte>> LireDetailsAlertesAsync(int[] ids, string profilRh, CancellationToken ct)
    {
        var resultat = new Dictionary<int, DetailTicketAlerte>();
        if (ids.Length == 0) return resultat;
        await using var cn = new MySqlConnection(ChaineConnexion());
        await cn.OpenAsync(ct);
        await ExecAsync(cn, "SET SESSION TRANSACTION READ ONLY; START TRANSACTION READ ONLY;", ct);
        try
        {
            var liste = string.Join(", ", ids.Select((_, k) => "@t" + k));
            void ParamsTickets(MySqlCommand c) { for (var k = 0; k < ids.Length; k++) c.Parameters.AddWithValue("@t" + k, ids[k]); }

            var contenus = new Dictionary<int, (string Contenu, int Auteur)>();
            await using (var r = await QueryAsync(cn,
                $"SELECT id, COALESCE(content, ''), COALESCE(users_id_recipient, 0) FROM glpi_tickets WHERE id IN ({liste})", ct, ParamsTickets))
            {
                while (await r.ReadAsync(ct))
                    contenus[Convert.ToInt32(r.GetValue(0))] = (r.GetString(1), Convert.ToInt32(r.GetValue(2)));
            }

            var demandeurs = new Dictionary<int, List<int>>();
            await using (var r = await QueryAsync(cn,
                $"SELECT tickets_id, users_id FROM glpi_tickets_users WHERE type = 1 AND tickets_id IN ({liste})", ct, ParamsTickets))
            {
                while (await r.ReadAsync(ct))
                {
                    var t = Convert.ToInt32(r.GetValue(0));
                    if (!demandeurs.TryGetValue(t, out var l)) demandeurs[t] = l = [];
                    l.Add(Convert.ToInt32(r.GetValue(1)));
                }
            }

            var personnes = contenus.Values.Select(c => c.Auteur).Concat(demandeurs.Values.SelectMany(l => l))
                .Where(u => u > 0).Distinct().ToArray();
            var noms = new Dictionary<int, string>();
            var rh = new HashSet<int>();
            if (personnes.Length > 0)
            {
                var lu = string.Join(", ", personnes.Select((_, k) => "@u" + k));
                void ParamsPersonnes(MySqlCommand c) { for (var k = 0; k < personnes.Length; k++) c.Parameters.AddWithValue("@u" + k, personnes[k]); }
                await using (var r = await QueryAsync(cn,
                    $"SELECT id, COALESCE(firstname, ''), COALESCE(realname, ''), COALESCE(name, '') FROM glpi_users WHERE id IN ({lu})", ct, ParamsPersonnes))
                {
                    while (await r.ReadAsync(ct))
                    {
                        var nom = $"{r.GetString(1)} {r.GetString(2)}".Trim();
                        noms[Convert.ToInt32(r.GetValue(0))] = nom.Length > 0 ? nom : r.GetString(3);
                    }
                }
                await using (var r = await QueryAsync(cn,
                    "SELECT DISTINCT pu.users_id FROM glpi_profiles_users pu JOIN glpi_profiles p ON p.id = pu.profiles_id " +
                    $"WHERE p.name = @profil AND pu.users_id IN ({lu})", ct,
                    c => { c.Parameters.AddWithValue("@profil", profilRh); ParamsPersonnes(c); }))
                {
                    while (await r.ReadAsync(ct)) rh.Add(Convert.ToInt32(r.GetValue(0)));
                }
            }

            foreach (var (id, (contenu, auteur)) in contenus)
            {
                var dem = demandeurs.TryGetValue(id, out var l) ? l : new List<int>();
                resultat[id] = new DetailTicketAlerte(
                    id,
                    contenu,
                    dem.Select(u => noms.TryGetValue(u, out var n) ? n : $"utilisateur {u}").ToList(),
                    rh.Contains(auteur) || dem.Any(rh.Contains),
                    dem.Count > 0);
            }
            return resultat;
        }
        finally
        {
            try { await ExecAsync(cn, "COMMIT;", CancellationToken.None); }
            catch (Exception ex) { logger.LogDebug(ex, "Fin de transaction GLPI (alertes)"); }
        }
    }

    private static async Task ExecAsync(MySqlConnection cn, string sql, CancellationToken ct)
    {
        await using var cmd = new MySqlCommand(sql, cn);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task<DbDataReader> QueryAsync(MySqlConnection cn, string sql, CancellationToken ct, Action<MySqlCommand>? parametres = null)
    {
        // Uniquement des SELECT : garde-fou supplémentaire, en plus de la session « READ ONLY ».
        if (!sql.TrimStart().StartsWith("SELECT ", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Lecture GLPI : seules les requêtes SELECT sont autorisées.");
        var cmd = new MySqlCommand(sql, cn);
        parametres?.Invoke(cmd);
        return await cmd.ExecuteReaderAsync(System.Data.CommandBehavior.Default, ct);
    }

    private static async Task<Dictionary<int, string>> DictionnaireAsync(MySqlConnection cn, string sql, CancellationToken ct)
    {
        var d = new Dictionary<int, string>();
        await using var r = await QueryAsync(cn, sql, ct);
        while (await r.ReadAsync(ct))
            d[Convert.ToInt32(r.GetValue(0))] = r.GetString(1);
        return d;
    }
}
