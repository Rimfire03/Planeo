using Microsoft.EntityFrameworkCore;
using Planeo.Core.Data;

namespace Planeo.Core.Services;

/// <summary>Familles de MP : simple texte porté par chaque MP. La liste d'un corps de métier est l'ensemble des familles de ses
/// MP, donc une famille sans MP n'existe plus (suppression automatique).</summary>
public static class FamilleService
{
    public static List<string> Names(PlaneoDbContext db, int tradeId) =>
        db.MaintenanceTasks.AsNoTracking().Where(t => t.TradeId == tradeId && t.Famille != "").Select(t => t.Famille).Distinct()
            .ToList().OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList();

    /// <summary>Affecte la famille (vide = aucune). Un nom déjà existant dans le corps de métier, à la casse près, reprend
    /// l'orthographe existante. Retourne la famille retenue.</summary>
    public static string Set(PlaneoDbContext db, int taskId, string? famille)
    {
        var task = db.MaintenanceTasks.First(t => t.Id == taskId);
        var name = (famille ?? "").Trim();
        if (name.Length > 100) name = name[..100].TrimEnd();
        if (name.Length > 0 && task.TradeId is { } trade)
            name = Names(db, trade).FirstOrDefault(n => n.Equals(name, StringComparison.CurrentCultureIgnoreCase)) ?? name;
        task.Famille = name;
        db.SaveChanges();
        return name;
    }
}
