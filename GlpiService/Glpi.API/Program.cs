using Glpi.API.Donnees;
using Kyntus.Iam;
using Kyntus.Identity.Jwt;

// Dashboard GLPI — service isolé : il ne lit que GLPI (en lecture seule) et ne touche aucune base MyKyntus.
// v93d : alertes mail sur les nouveaux tickets (réglages dans un fichier du service, jamais dans GLPI).
// Une panne ou une lenteur de GLPI ne concerne que cet écran.
var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<GlpiOptions>(builder.Configuration.GetSection("Glpi"));
builder.Services.AddSingleton<LecteurGlpi>();
builder.Services.AddSingleton<MagasinGlpi>();
builder.Services.AddSingleton<EnvoiMailGlpi>();
builder.Services.AddSingleton<AlertesGlpi>();
builder.Services.AddHostedService<ActualisationGlpi>();

var directoryBaseUrl = builder.Configuration["Directory:BaseUrl"] ?? "http://employee-directory-backend:8080";
builder.Services.AddKyntusJwtAuthentication(builder.Configuration);
builder.Services.AddKyntusIamViaDirectoryHttp(directoryBaseUrl);
builder.Services.AddKyntusAdminRestrictions(builder.Configuration);
builder.Services.AddControllers();

var app = builder.Build();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.UseKyntusAdminRestrictions();
app.MapControllers();
app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "glpi" }));
app.Run();

public partial class Program;
