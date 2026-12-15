using System.Text.RegularExpressions;

namespace Kyntus.Iam.Tests;

/// <summary>
/// Lot 3 (v161) — Le catalogue des droits existe en deux exemplaires : serveur (Annuaire,
/// <c>PlatformAccessCatalog.cs</c>) et écran (<c>platform-capability.catalog.ts</c>). Ils doivent déclarer les
/// mêmes rubriques, sinon un droit coché à l'écran n'a pas d'effet côté serveur, ou l'inverse
/// (cas rencontré à la v152 : rubriques présentes d'un seul côté).
/// </summary>
public class CatalogueDroitsContratTests
{
    private const string Serveur = "EmployeeDirectory/EmployeeDirectory.Application/Iam/PlatformAccessCatalog.cs";
    private const string Ecran = "projet_kyntus_service_planning-frontend/src/app/core/platform-access/platform-capability.catalog.ts";

    private static string Racine()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "Kyntus.slnx"))) return d.FullName;
        throw new InvalidOperationException("Racine du dépôt (Kyntus.slnx) introuvable depuis " + AppContext.BaseDirectory);
    }

    private static HashSet<string> RubriquesServeur(out string[] retirees)
    {
        var cs = File.ReadAllText(Path.Combine(Racine(), Serveur));
        var m = Regex.Match(cs, @"RubriquesRetirees\s*=\s*\[([^\]]*)\]");
        retirees = m.Success ? Regex.Matches(m.Groups[1].Value, "\"([^\"]+)\"").Select(x => x.Groups[1].Value).ToArray() : [];
        return Regex.Matches(cs, @"\bS\(""([^""]+)""").Select(x => x.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
    }

    private static HashSet<string> RubriquesEcran() =>
        Regex.Matches(File.ReadAllText(Path.Combine(Racine(), Ecran)), @"\bid:\s*'([^']+)'")
            .Select(x => x.Groups[1].Value).ToHashSet(StringComparer.Ordinal);

    [Fact]
    public void Les_deux_catalogues_declarent_les_memes_rubriques()
    {
        var serveur = RubriquesServeur(out _);
        var ecran = RubriquesEcran();
        Assert.True(serveur.Count > 50, $"catalogue serveur illisible ({serveur.Count} rubriques)");
        Assert.Equal(Array.Empty<string>(), ecran.Except(serveur).OrderBy(x => x).ToArray());   // à l'écran seulement
        Assert.Equal(Array.Empty<string>(), serveur.Except(ecran).OrderBy(x => x).ToArray());   // au serveur seulement
    }

    [Fact]
    public void Une_rubrique_retiree_n_est_plus_proposee_nulle_part()
    {
        var serveur = RubriquesServeur(out var retirees);
        var ecran = RubriquesEcran();
        Assert.True(retirees.Length > 0, "liste RubriquesRetirees introuvable");
        Assert.Equal(Array.Empty<string>(), retirees.Where(r => serveur.Contains(r) || ecran.Contains(r)).ToArray());
    }
}
