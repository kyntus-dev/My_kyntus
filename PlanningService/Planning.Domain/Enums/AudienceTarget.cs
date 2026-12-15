namespace Planning.Domain.Enums
{
    public enum AudienceTarget
    {
        All = 0,
        Employees = 1,
        Managers = 2, // Ajouté ici (vérifie si tu veux Managers ou Manager selon ton service)
        Admins = 3,
        Pilotes = 4,
        Coaches = 5,
        RPs = 6,
        Audits= 7,
        EquipeFormation=8,
        Custom = 9
    }
}