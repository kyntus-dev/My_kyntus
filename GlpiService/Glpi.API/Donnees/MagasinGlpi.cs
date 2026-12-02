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

    // ── Relecture à la demande (« Actualiser ») ──
    private readonly SemaphoreSlim _reveil = new(0, 1);

    /// <summary>Réveille la boucle de lecture pour relire GLPI tout de suite.</summary>
    public void DemanderLecture()
    {
        if (_reveil.CurrentCount == 0)
        {
            try { _reveil.Release(); }
            catch (SemaphoreFullException) { }
        }
    }

    /// <summary>Attend la fin du délai ou une demande de relecture.</summary>
    public Task<bool> AttendreProchaineLectureAsync(TimeSpan delai, CancellationToken ct) => _reveil.WaitAsync(delai, ct);

    /// <summary>Attend qu'une lecture plus récente que <paramref name="apres"/> soit faite (ou un échec).</summary>
    public async Task AttendreLectureAsync(DateTime? apres, TimeSpan max, CancellationToken ct)
    {
        var debut = DateTime.UtcNow;
        while (DateTime.UtcNow - debut < max && !ct.IsCancellationRequested)
        {
            var c = Courant;
            if (c is not null && (apres is null || c.LuLe > apres.Value)) return;
            if (DerniereTentative is { } t && t > debut && DerniereErreur is not null) return;
            await Task.Delay(250, ct);
        }
    }
}

/// <summary>Relit GLPI au démarrage puis toutes les N minutes (une seule lecture pour tous les utilisateurs).</summary>
public sealed class ActualisationGlpi(LecteurGlpi lecteur, MagasinGlpi magasin, AlertesGlpi alertes,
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
        var delai = TimeSpan.FromSeconds(options.Value.DelaiActualisation());
        var journaliser = true; // première lecture, et première après un échec : dans le journal ; ensuite en débogage
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var i = await lecteur.LireAsync(stoppingToken);
                magasin.Remplacer(i);
                logger.Log(journaliser ? LogLevel.Information : LogLevel.Debug,
                    "GLPI relu : {Tickets} tickets, {Passages} passages, {Membres} membres Support IT (toutes les {Secondes} s).",
                    i.Tickets.Count, i.Passages.Count, i.MembresSupport.Count, delai.TotalSeconds);
                journaliser = false;
                // Alertes mail : après la mise à jour du tableau, jamais bloquant pour lui (erreurs gérées dedans).
                await alertes.TraiterAsync(i, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // Message court, sans chaîne de connexion.
                magasin.Echec("GLPI indisponible : " + ex.GetType().Name);
                journaliser = true;
                logger.LogWarning("Lecture GLPI impossible : {Type} {Message}", ex.GetType().Name, ex.Message);
            }
            try { await magasin.AttendreProchaineLectureAsync(delai, stoppingToken); }
            catch (OperationCanceledException) { return; }
        }
    }
}
