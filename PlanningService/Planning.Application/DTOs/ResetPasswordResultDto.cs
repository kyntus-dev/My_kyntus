namespace Planning.Application.DTOs;

public class ResetPasswordResultDto
{
    public int UserId { get; set; }
    public string Email { get; set; } = string.Empty;
    public string TemporaryPassword { get; set; } = string.Empty;
    public string? FirstName { get; set; }
    public string? LastName { get; set; }

    /// <summary>v38 : corrections faites sur le compte de connexion (réactivé, déverrouillé, e-mail corrigé…).</summary>
    public List<string> Corrections { get; set; } = [];
}

public class ResetPasswordsByGroupRequest
{
    /// <summary>Pole, Cellule ou Service.</summary>
    public string Scope { get; set; } = string.Empty;
    public string NodeId { get; set; } = string.Empty;
    /// <summary>GUIDs Directory des employés du groupe (aperçu UI). Union avec le miroir Planning.</summary>
    public List<string>? EmployeeGuids { get; set; }

    /// <summary>
    /// v131 — Première connexion : même mot de passe pour tout le groupe (saisi par Admin / RH, jamais renvoyé),
    /// et chaque personne devra choisir le sien à la connexion. Vide : un mot de passe différent par personne.
    /// </summary>
    public string? MotDePasseCommun { get; set; }
}

public class ResetPasswordsByGroupResultDto
{
    public string Scope { get; set; } = string.Empty;
    public string NodeId { get; set; } = string.Empty;
    public int TargetedCount { get; set; }
    public int ResetCount { get; set; }
    public int FailedCount { get; set; }
    public List<ResetPasswordResultDto> Items { get; set; } = [];
    public List<string> Errors { get; set; } = [];
}
