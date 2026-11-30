using EmployeeDirectory.Application.Abstractions;
using EmployeeDirectory.Application.Dtos;
using MediatR;

namespace EmployeeDirectory.Application.Reconcile;

public record VerifyDirectoryReconcileQuery : IRequest<DirectoryReconcileVerifyDto>;

public sealed class VerifyDirectoryReconcileQueryHandler(IDirectoryReconciliationService reconcile)
    : IRequestHandler<VerifyDirectoryReconcileQuery, DirectoryReconcileVerifyDto>
{
    public Task<DirectoryReconcileVerifyDto> Handle(VerifyDirectoryReconcileQuery request, CancellationToken ct) =>
        reconcile.VerifyAsync(ct);
}

public record ReconcileDirectoryCommand : IRequest<DirectoryReconcileReportDto>;

public sealed class ReconcileDirectoryCommandHandler(IDirectoryReconciliationService reconcile)
    : IRequestHandler<ReconcileDirectoryCommand, DirectoryReconcileReportDto>
{
    public Task<DirectoryReconcileReportDto> Handle(ReconcileDirectoryCommand request, CancellationToken ct) =>
        reconcile.ReconcileAsync(ct);
}

public record DeduplicateActiveNodeIncumbentsCommand(Guid? ChangedBy) : IRequest<int>;

public sealed class DeduplicateActiveNodeIncumbentsCommandHandler(IDirectoryWriteService write)
    : IRequestHandler<DeduplicateActiveNodeIncumbentsCommand, int>
{
    public Task<int> Handle(DeduplicateActiveNodeIncumbentsCommand request, CancellationToken ct) =>
        write.DeduplicateActiveNodeIncumbentsAsync(request.ChangedBy, ct);
}

/// <summary>v94 — Responsabilités retirées par la réconciliation, avec leur état actuel (lecture seule).</summary>
public record ListerRetraitsReconciliationQuery : IRequest<IReadOnlyList<RetraitReconciliationDto>>;

public sealed class ListerRetraitsReconciliationQueryHandler(IDirectoryWriteService write)
    : IRequestHandler<ListerRetraitsReconciliationQuery, IReadOnlyList<RetraitReconciliationDto>>
{
    public Task<IReadOnlyList<RetraitReconciliationDto>> Handle(ListerRetraitsReconciliationQuery request, CancellationToken ct) =>
        write.ListerRetraitsReconciliationAsync(ct);
}

/// <summary>v94 — Réinscrit les responsabilités choisies (lignes d'historique du dédoublonnage).</summary>
public record RestaurerRetraitsReconciliationCommand(IReadOnlyList<Guid> HistoriqueIds, Guid? ChangedBy)
    : IRequest<RestaurationRetraitsDto>;

public sealed class RestaurerRetraitsReconciliationCommandHandler(IDirectoryWriteService write)
    : IRequestHandler<RestaurerRetraitsReconciliationCommand, RestaurationRetraitsDto>
{
    public Task<RestaurationRetraitsDto> Handle(RestaurerRetraitsReconciliationCommand request, CancellationToken ct) =>
        write.RestaurerRetraitsReconciliationAsync(request.HistoriqueIds, request.ChangedBy, ct);
}
