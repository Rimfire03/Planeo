using Microsoft.EntityFrameworkCore;
using Planeo.Core.Data;
using Planeo.Core.Models;

namespace Planeo.Core.Services;

/// <summary>Une MP à compléter avant de générer le planning : sans mois de réalisation et/ou sans durée théorique. Mois et durée
/// reprennent les valeurs actuelles (texte saisissable).</summary>
public sealed class MissingMp
{
    public int TaskId { get; init; }
    public string Corps { get; init; } = "";
    public int? Numero { get; init; }
    public string Titre { get; init; } = "";
    public bool MissingMonths { get; init; }
    public bool MissingHours { get; init; }
    /// <summary>Mois saisis, ex. « Jan, Avr, Jul, Oct » ou « 1 4 7 10 ».</summary>
    public string Mois { get; set; } = "";
    /// <summary>Durée en heures saisie, ex. « 1,5 ».</summary>
    public string Heures { get; set; } = "";
}

/// <summary>Contrôle des informations nécessaires à la génération du planning de charge, et enregistrement des valeurs saisies.</summary>
public static class MpCompleteness
{
    /// <summary>MP des corps de métier qui ont au moins un technicien actif (les autres ne sont pas planifiés) auxquelles il
    /// manque les mois de réalisation ou la durée théorique.</summary>
    public static List<MissingMp> Missing(PlaneoDbContext db)
    {
        var result = new List<MissingMp>();
        foreach (var trade in db.Trades.AsNoTracking().OrderBy(t => t.Nom).ToList())
        {
            var linked = db.TechnicianTrades.AsNoTracking().Where(l => l.TradeId == trade.Id).Select(l => l.TechnicianId).ToList();
            if (!db.Technicians.AsNoTracking().Any(t => !t.Inactif && linked.Contains(t.Id))) continue;
            foreach (var t in db.MaintenanceTasks.AsNoTracking().Where(t => t.TradeId == trade.Id).OrderBy(t => t.NumeroMp).ThenBy(t => t.Id).ToList())
            {
                var months = MpMonths.Parse(t.Mois);
                var noMonths = months.Count == 0;
                var noHours = !t.PlanificationManuelle && t.HeuresTheoriques is not > 0; // une MP manuelle n'a pas besoin de durée pour l'équilibrage
                if (!noMonths && !noHours) continue;
                result.Add(new MissingMp
                {
                    TaskId = t.Id, Corps = trade.Nom, Numero = t.NumeroMp, Titre = t.Titre, MissingMonths = noMonths, MissingHours = noHours,
                    Mois = string.Join(", ", months.Select(m => MpMonths.ShortNames[m - 1])),
                    Heures = t.HeuresTheoriques is > 0 ? t.HeuresTheoriques.Value.ToString("0.##") : ""
                });
            }
        }
        return result;
    }

    /// <summary>Contrôle les saisies : retourne un message par ligne invalide (mois ou durée illisibles), vide si tout est lisible.</summary>
    public static List<string> Validate(IEnumerable<MissingMp> rows)
    {
        var errors = new List<string>();
        foreach (var r in rows)
        {
            var label = r.Numero is { } n ? $"MP n° {n}" : r.Titre;
            if (r.Mois.Trim().Length > 0 && MpMonths.ParseLoose(r.Mois) is null) errors.Add($"{label} : mois illisibles (« {r.Mois} »).");
            if (r.Heures.Trim().Length > 0 && !TryHours(r.Heures, out _)) errors.Add($"{label} : durée illisible (« {r.Heures} »).");
        }
        return errors;
    }

    /// <summary>Enregistre les mois et durées saisis ; une saisie vide ne change rien. Retourne le nombre de MP modifiées.</summary>
    public static int Apply(PlaneoDbContext db, IEnumerable<MissingMp> rows)
    {
        var changed = 0;
        foreach (var r in rows)
        {
            var t = db.MaintenanceTasks.First(x => x.Id == r.TaskId);
            var touched = false;
            if (r.Mois.Trim().Length > 0 && MpMonths.ParseLoose(r.Mois) is { Count: > 0 } months)
            {
                var fmt = MpMonths.Format(months);
                if (fmt != t.Mois) { t.Mois = fmt; t.FrequenceJours = 0; touched = true; } // les mois remplacent la fréquence en jours
            }
            if (r.Heures.Trim().Length > 0 && TryHours(r.Heures, out var h) && h > 0 && t.HeuresTheoriques != h) { t.HeuresTheoriques = h; touched = true; }
            if (touched) changed++;
        }
        db.SaveChanges();
        return changed;
    }

    private static bool TryHours(string text, out double hours) =>
        double.TryParse(text.Trim().Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out hours);
}
