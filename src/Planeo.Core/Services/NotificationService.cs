using Microsoft.EntityFrameworkCore;
using Planeo.Core.Data;

namespace Planeo.Core.Services;

public enum NotificationLevel { Late = 0, Pending = 1 }

public sealed record AppNotification(NotificationLevel Level, string Title, string Detail, DateTime Date);

/// <summary>Centre de notifications : interventions en retard (jour passé, non faites) et interventions du jour.</summary>
public static class NotificationService
{
    public static List<AppNotification> Build(PlaneoDbContext db, DateTime today)
    {
        today = today.Date;
        var open = db.MaintenanceTasks.AsNoTracking().Include(t => t.Technician)
            .Where(t => !t.Done && t.Date <= today).OrderBy(t => t.Date).ToList();
        return open.Select(t =>
        {
            var late = t.Date < today;
            var who = t.Technician?.Nom ?? "non affectée";
            var what = t.Equipement.Length > 0 ? $"{t.Titre} - {t.Equipement}" : t.Titre;
            return new AppNotification(late ? NotificationLevel.Late : NotificationLevel.Pending,
                (late ? "Intervention en retard : " : "Intervention du jour : ") + what, $"{t.Date:dd/MM/yyyy} - {who}", t.Date);
        }).ToList();
    }

    public static int LateCount(PlaneoDbContext db, DateTime today) => Build(db, today).Count(n => n.Level == NotificationLevel.Late);
}
