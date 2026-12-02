using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Planning.Domain.Entities;
using Planning.Infrastructure.Persistence;
using Planning.Infrastructure.Services.Notifications;

namespace Planning.UnitTests;

/// <summary>v109 — chaque notification porte la personne qui a fait l'action (carte de notification).</summary>
public class AuteurNotificationsV109Tests
{
    private static (ServiceProvider Sp, HttpContextAccessor Http) Services()
    {
        var http = new HttpContextAccessor();
        var nomBase = Guid.NewGuid().ToString();
        var services = new ServiceCollection();
        services.AddSingleton<IHttpContextAccessor>(http);
        services.AddSingleton(sp => new AuteurNotificationsInterceptor(
            sp.GetRequiredService<IHttpContextAccessor>(),
            sp.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<AuteurNotificationsInterceptor>.Instance));
        services.AddDbContext<AppDbContext>((sp, o) => o
            .UseInMemoryDatabase(nomBase)
            .AddInterceptors(sp.GetRequiredService<AuteurNotificationsInterceptor>()));
        return (services.BuildServiceProvider(), http);
    }

    private static void Connecter(HttpContextAccessor http, int authId, string login = "m.bouchaniata") =>
        http.HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, authId.ToString()), new Claim(ClaimTypes.Name, login)], "jwt")),
        };

    private static PlanningNotification Notif(int pour) => new()
    {
        UserId = pour, AuthUserId = 900 + pour, WeekCode = "NOTIF-CONGE-1", SubServiceName = "Congé validé", Message = "Votre congé a été validé.",
    };

    [Fact]
    public async Task L_utilisateur_connecte_est_l_auteur_prenom_NOM()
    {
        var (sp, http) = Services();
        using (var scope = sp.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Users.Add(new User { Id = 1, AuthUserId = 42, FirstName = "Mohamed", LastName = "Bouchaniata", Email = "m@k.ma", PasswordHash = "x", IsActive = true });
            await db.SaveChangesAsync();
        }
        Connecter(http, 42);
        using (var scope = sp.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.PlanningNotifications.AddRange(Notif(2), Notif(3));
            await db.SaveChangesAsync();
            Assert.All(await db.PlanningNotifications.ToListAsync(), n =>
            {
                Assert.Equal("Mohamed BOUCHANIATA", n.AuteurNom);
                Assert.Equal(42, n.AuteurAuthId);
            });
        }
    }

    [Fact]
    public async Task Sans_utilisateur_connecte_pas_d_auteur_et_l_auteur_fourni_est_garde()
    {
        var (sp, http) = Services();
        using (var scope = sp.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.PlanningNotifications.Add(Notif(2));                                     // rappel automatique
            var fournie = Notif(3);
            fournie.AuteurNom = "Sara RH";                                              // décision reçue d'un autre service
            db.PlanningNotifications.Add(fournie);
            await db.SaveChangesAsync();
        }
        Connecter(http, 77, login: "inconnu.planning");                                 // compte absent du Planning
        using (var scope = sp.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.PlanningNotifications.Add(Notif(4));
            await db.SaveChangesAsync();
            var l = await db.PlanningNotifications.OrderBy(n => n.UserId).ToListAsync();
            Assert.Null(l[0].AuteurNom);
            Assert.Null(l[0].AuteurAuthId);
            Assert.Equal("Sara RH", l[1].AuteurNom);
            Assert.Equal("inconnu.planning", l[2].AuteurNom);                            // repli : identifiant de connexion
            Assert.Equal(77, l[2].AuteurAuthId);
        }
    }

    [Theory]
    [InlineData("Mohamed", "Bouchaniata", "x", "Mohamed BOUCHANIATA")]
    [InlineData(" ", null, "omar.elmahi", "omar.elmahi")]
    [InlineData("Omar", "", "x", "Omar")]
    public void Format_du_nom(string? prenom, string? nom, string repli, string attendu) =>
        Assert.Equal(attendu, AuteurNotificationsInterceptor.Format(prenom, nom, repli));
}
