using Glpi.API.Donnees;
using Kyntus.Iam;
using Kyntus.Identity.Jwt;

// Dashboard GLPI — service isolé : il ne lit que GLPI (en lecture seule) et ne touche aucune base MyKyntus.
// Une panne ou une lenteur de GLPI ne concerne que cet écran.
var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<GlpiOptions>(builder.Configuration.GetSection("Glpi"));
builder.Services.AddSingleton<LecteurGlpi>();
builder.Services.AddSingleton<MagasinGlpi>();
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
