using Microsoft.EntityFrameworkCore;
using Planeo.Core.Data;
using Planeo.Core.Models;

namespace Planeo.Core.Services;

/// <summary>Règles du planning : interventions d'une semaine, charge par technicien, clôture avec reconduction.</summary>
public static class PlanningService
{
    /// <summary>Interventions dont le jour est dans [<paramref name="from"/>, <paramref name="to"/>[, filtrées par technicien
    /// (<paramref name="technicianId"/> : 0 = non affectées, null = tous).</summary>
    public static List<MaintenanceTask> Range(PlaneoDbContext db, DateTime from, DateTime to, int? technicianId = null, int? tradeId = null)
    {
        var q = db.MaintenanceTasks.AsNoTracking().Include(t => t.Technician).Where(t => t.Date >= from.Date && t.Date < to.Date);
        if (tradeId is { } tid) q = q.Where(t => t.TradeId == tid);
        if (technicianId is { } id) q = id == 0 ? q.Where(t => t.TechnicianId == null) : q.Where(t => t.TechnicianId == id);
        return q.OrderBy(t => t.Date).ThenBy(t => t.Titre).ToList();
    }

    /// <summary>Marque l'intervention faite ; si elle est récurrente, crée la suivante (même technicien, jour de la période suivante).
    /// Retourne la nouvelle intervention, ou null si ponctuelle ou déjà faite.</summary>
    public static MaintenanceTask? Complete(PlaneoDbContext db, int taskId, string by, DateTime now)
    {
        var task = db.MaintenanceTasks.First(t => t.Id == taskId);
        if (task.Done) return null;
        task.Done = true;
        task.CompletedAt = now;
        task.CompletedBy = by;
        MaintenanceTask? next = null;
        if (task.FrequenceJours > 0 || task.Recurrence is not null)
        {
            next = new MaintenanceTask
            {
                Titre = task.Titre, Equipement = task.Equipement, Notes = task.Notes, TechnicianId = task.TechnicianId,
                TradeId = task.TradeId, TechniciensRequis = task.TechniciensRequis, DureeMinutes = task.DureeMinutes, Recurrence = task.Recurrence,
                NumeroMp = task.NumeroMp, FrequenceJours = task.FrequenceJours, ToleranceJours = task.ToleranceJours,
                Date = task.FrequenceJours > 0 ? task.Date.Date.AddDays(task.FrequenceJours) : Next(task.Recurrence!.Value, task.Date)
            };
            db.MaintenanceTasks.Add(next);
        }
        db.SaveChanges();
        return next;
    }

    /// <summary>Date de la reconduction : un pas de la récurrence après la date prévue (et non après la date de clôture,
    /// pour ne pas décaler le calendrier de maintenance).</summary>
    public static DateTime Next(Recurrence rec, DateTime date) => Periods.Next(rec, date.Date);

    public static void Reopen(PlaneoDbContext db, int taskId)
    {
        var task = db.MaintenanceTasks.First(t => t.Id == taskId);
        task.Done = false; task.CompletedAt = null; task.CompletedBy = string.Empty;
        db.SaveChanges();
    }

    /// <summary>Lundi de la semaine de <paramref name="d"/>.</summary>
    public static DateTime WeekStart(DateTime d) => Periods.Start(Recurrence.Hebdo, d);

    public static string Name(Recurrence? r) => r is null ? "Ponctuelle" : Periods.Name(r.Value);
}
