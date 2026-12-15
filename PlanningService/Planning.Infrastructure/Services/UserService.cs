using System.Security.Claims;
using Kyntus.Iam;
using Kyntus.Identity.Jwt;
using Kyntus.Messaging.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Planning.Infrastructure.Messaging.Publishers;
using Planning.Infrastructure.Persistence;
using Planning.Infrastructure.Security;
using Planning.Application.DTOs;
using Planning.Application.Abstractions;
using Planning.Application.Users;
using Planning.Domain.Entities;

using Planning.Application.Abstractions.EmployeeImport;

namespace Planning.Infrastructure.Services;

public partial class UserService : IUserService, Planning.Application.Abstractions.IAgentReaffectation
{
    /// <summary>
    /// Réponse d'inscription du service Auth. v165 : type imbriqué privé (au lieu d'un type « file », visible dans un
    /// seul fichier) pour être utilisable par toutes les parties de la classe ; même forme, même lecture JSON.
    /// </summary>
    private record AuthRegisterResult(int Id, string Email, Guid SubjectId);
    private readonly AppDbContext _context;
    private readonly IEmployePublisher _employePublisher;
    private readonly HttpClient _httpClient;
    private readonly IDirectoryEmployeeEnsureClient _directoryEmployeeEnsure;
    private readonly IDirectoryEmployeeWriteClient _directoryEmployeeWrite;
    private readonly IDirectoryHierarchyClient _directoryHierarchy;
    private readonly IDirectoryOrgWriteClient _directoryOrg;
    private readonly IConfiguration _configuration;
    private readonly ILogger<UserService> _logger;
    private readonly IEmployeeFieldService _fieldService;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly IRebacClient _rebac;
    private readonly IPlanningPerimeterResolver _perimeter;
    /// <summary>v62 : cloche de l'application (agent prévenu de sa réaffectation).</summary>
    private readonly IAppNotifier? _notifier;

    public UserService(
           AppDbContext context,
           IEmployePublisher employePublisher,
           HttpClient httpClient,
           IDirectoryEmployeeEnsureClient directoryEmployeeEnsure,
           IDirectoryEmployeeWriteClient directoryEmployeeWrite,
           IDirectoryHierarchyClient directoryHierarchy,
           IDirectoryOrgWriteClient directoryOrg,
           IConfiguration configuration,
           ILogger<UserService> logger,
           IEmployeeFieldService fieldService,
           IHttpContextAccessor httpContextAccessor,
           IRebacClient rebac,
           IPlanningPerimeterResolver perimeter,
           IAppNotifier? notifier = null)
    {
        _context = context;
        _employePublisher = employePublisher;
        _httpClient = httpClient;
        _directoryEmployeeEnsure = directoryEmployeeEnsure;
        _directoryEmployeeWrite = directoryEmployeeWrite;
        _directoryHierarchy = directoryHierarchy;
        _directoryOrg = directoryOrg;
        _configuration = configuration;
        _logger = logger;
        _fieldService = fieldService;
        _httpContextAccessor = httpContextAccessor;
        _rebac = rebac;
        _perimeter = perimeter;
        _notifier = notifier;
    }

    private static readonly OrgNameContext EmptyOrgNameContext = new(new(), new(), new());

    /// <summary>
    /// Noms d'activité lus dans Employee Directory, gardés 60 s : la liste des employés (et chaque
    /// écran qui la charge) n'interroge plus Directory à chaque ouverture.
    /// </summary>
    private static (DateTime Le, OrgNameContext Contexte)? _orgNameCache;
    private static readonly TimeSpan OrgNameCacheDuree = TimeSpan.FromSeconds(60);

    private static bool IsUniqueConstraintViolation(DbUpdateException ex)
    {
        for (var inner = ex.InnerException; inner is not null; inner = inner.InnerException)
        {
            var message = inner.Message ?? string.Empty;
            if (message.Contains("23505", StringComparison.Ordinal)
                || message.Contains("unique constraint", StringComparison.OrdinalIgnoreCase)
                || message.Contains("duplicate key", StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private void DetachPendingAddedUsers()
    {
        foreach (var entry in _context.ChangeTracker.Entries<User>().ToList())
        {
            if (entry.State == EntityState.Added)
                entry.State = EntityState.Detached;
        }
    }

    private static string FormatPersistenceError(Exception ex)
    {
        for (var inner = ex; inner is not null; inner = inner.InnerException!)
        {
            var m = inner.Message ?? string.Empty;
            if (m.Contains("IX_Users_Email", StringComparison.OrdinalIgnoreCase)
                || (m.Contains("duplicate key", StringComparison.OrdinalIgnoreCase)
                    && m.Contains("Email", StringComparison.OrdinalIgnoreCase)))
            {
                return "Email déjà présent dans Planning. Relancez l'import : la ligne sera mise à jour.";
            }
        }

        var current = ex;
        while (current.InnerException is not null)
            current = current.InnerException;

        var msg = current.Message ?? ex.Message;
        if (msg.Contains("See the inner exception", StringComparison.OrdinalIgnoreCase)
            && ex.InnerException is not null)
            return FormatPersistenceError(ex.InnerException);

        return msg;
    }

    private bool IsDirectoryEnsureRequired() =>
        _configuration.GetValue("Directory:RequireEnsureOnWrite", false);

    private bool IsDirectoryWriteMaster() =>
        _configuration.GetValue("Directory:WriteMaster", true);

    public async Task RestoreSubServicePlacementAsync(int planningUserId, int subServiceId, CancellationToken ct = default)
    {
        var user = await _context.Users
            .Include(u => u.Role)
            .FirstOrDefaultAsync(u => u.Id == planningUserId, ct);
        if (user is null)
            return;

        user.SubServiceId = subServiceId;
        await _context.SaveChangesAsync(ct);

        if (IsDirectoryWriteMaster())
            await _directoryEmployeeWrite.TryUpdateEmployeeAsync(user, ct);
        else
            await _directoryEmployeeEnsure.TryEnsureFromPlanningAsync(user);
    }
}
