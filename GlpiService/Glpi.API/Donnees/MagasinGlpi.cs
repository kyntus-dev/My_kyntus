namespace Glpi.API.Donnees;

/// <summary>
/// Garde la dernière photographie de GLPI. Si GLPI ne répond pas, l'ancienne reste affichée (avec sa date)
/// et l'erreur est signalée ; le reste de MyKyntus n'est jamais concerné.
/// </summary>
public sealed class MagasinGlpi
{
    private readonly object _verrou = new();
    public Instantane? Courant { get; private set; }
    public string? DerniereErreur { get; private set; }
    public DateTime? DerniereTentative { get; private set; }

    public void Remplacer(Instantane i)
    {
        lock (_verrou) { Courant = i; DerniereErreur = null; DerniereTentative = DateTime.UtcNow; }
    }

    public void Echec(string message)
    {
        lock (_verrou) { DerniereErreur = message; DerniereTentative = DateTime.UtcNow; }
    }
}

/// <summary>Relit GLPI au démarrage puis toutes les N minutes (une seule lecture pour tous les utilisateurs).</summary>
public sealed class ActualisationGlpi(LecteurGlpi lecteur, MagasinGlpi magasin,
    Microsoft.Extensions.Options.IOptions<GlpiOptions> options, ILogger<ActualisationGlpi> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!lecteur.EstConfigure)
        {
            magasin.Echec("Connexion GLPI non configurée (Glpi__ConnectionString).");
            logger.LogWarning("Dashboard GLPI : connexion non configurée, aucune lecture.");
            return;
        }
        var delai = TimeSpan.FromMinutes(Math.Clamp(options.Value.ActualisationMinutes, 1, 60));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var i = await lecteur.LireAsync(stoppingToken);
                magasin.Remplacer(i);
                logger.LogInformation("GLPI relu : {Tickets} tickets, {Passages} passages, {Membres} membres Support IT.",
                    i.Tickets.Count, i.Passages.Count, i.MembresSupport.Count);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // Message court, sans chaîne de connexion.
                magasin.Echec("GLPI indisponible : " + ex.GetType().Name);
                logger.LogWarning("Lecture GLPI impossible : {Type} {Message}", ex.GetType().Name, ex.Message);
            }
            try { await Task.Delay(delai, stoppingToken); }
            catch (OperationCanceledException) { return; }
        }
    }
}
