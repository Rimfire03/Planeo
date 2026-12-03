using Microsoft.EntityFrameworkCore;
using Planeo.Core.Data;

namespace Planeo.Core.Services;

/// <summary>Familles de MP : simple texte porté par chaque MP. La liste d'un corps de métier est l'ensemble des familles de ses
/// MP et de celles du corps de métier lié (familles partagées), donc une famille sans MP n'existe plus (suppression automatique).</summary>
public static class FamilleService
{
    /// <summary>Le corps de métier et celui auquel il est lié, le cas échéant.</summary>
    public static List<int> TradeGroup(PlaneoDbContext db, int tradeId)
    {
        var linked = db.Trades.AsNoTracking().Where(t => t.Id == tradeId).Select(t => t.LinkedTradeId).FirstOrDefault();
        return linked is { } l ? new List<int> { tradeId, l } : new List<int> { tradeId };
    }

    public static List<string> Names(PlaneoDbContext db, int tradeId)
    {
        var group = TradeGroup(db, tradeId);
        return db.MaintenanceTasks.AsNoTracking().Where(t => t.TradeId != null && group.Contains(t.TradeId.Value) && t.Famille != "").Select(t => t.Famille).Distinct()
            .ToList().GroupBy(n => n, StringComparer.CurrentCultureIgnoreCase).Select(g => g.First()).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Affecte la famille (vide = aucune). Un nom déjà existant dans le corps de métier ou son lié, à la casse près, reprend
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

    /// <summary>Lie deux corps de métier (dans les deux sens). Faux si l'un est déjà lié à un autre.</summary>
    public static bool Link(PlaneoDbContext db, int a, int b)
    {
        if (a == b) return false;
        var ta = db.Trades.First(t => t.Id == a); var tb = db.Trades.First(t => t.Id == b);
        if (ta.LinkedTradeId != null || tb.LinkedTradeId != null) return false;
        ta.LinkedTradeId = b; tb.LinkedTradeId = a;
        db.SaveChanges();
        return true;
    }

    /// <summary>Retire le lien du corps de métier (et celui de son partenaire). Les familles restent telles quelles sur les MP.</summary>
    public static void Unlink(PlaneoDbContext db, int tradeId)
    {
        var t = db.Trades.First(x => x.Id == tradeId);
        if (t.LinkedTradeId is { } other && db.Trades.FirstOrDefault(x => x.Id == other) is { } o) o.LinkedTradeId = null;
        t.LinkedTradeId = null;
        db.SaveChanges();
    }
}
