using Microsoft.EntityFrameworkCore;
using Planeo.Core.Data;
using Planeo.Core.Models;

namespace Planeo.Core.Services;

/// <summary>Mois de réalisation d'une MP, même mécanique que l'application Filtres : liste "/1/4/7/10/", préréglages
/// « N fois par an » (un mois tous les 12 / N mois) et mois de départ qui répartit le mieux la charge entre les MP du corps de métier.</summary>
public static class MpMonths
{
    public static readonly string[] ShortNames = { "Jan", "Fév", "Mar", "Avr", "Mai", "Jun", "Jul", "Aoû", "Sep", "Oct", "Nov", "Déc" };

    /// <summary>Nombres de passages par an proposés (12 / N doit être entier).</summary>
    public static readonly int[] TimesPerYear = { 1, 2, 3, 4, 6, 12 };

    public static List<int> Parse(string? text) =>
        string.IsNullOrWhiteSpace(text) ? new List<int>()
            : text.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(s => int.TryParse(s, out var m) ? m : 0)
                .Where(m => m is >= 1 and <= 12).Distinct().OrderBy(m => m).ToList();

    public static string Format(IEnumerable<int> months)
    {
        var d = months.Where(m => m is >= 1 and <= 12).Distinct().OrderBy(m => m).ToList();
        return d.Count == 0 ? "" : "/" + string.Join("/", d) + "/";
    }

    /// <summary>Lecture tolérante d'une saisie : numéros (« 1 4 7 10 », « 1,4,7 ») ou noms français, courts ou longs (« Jan, avr »,
    /// « janvier juillet »). Null si un mot n'est pas un mois.</summary>
    public static List<int>? ParseLoose(string? text)
    {
        var months = new List<int>();
        foreach (var raw in (text ?? "").Split(new[] { ' ', ',', ';', '/', '-' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var w = new string(raw.Trim().ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD)
                .Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark).ToArray());
            int m;
            if (int.TryParse(w, out var n)) m = n;
            else if (w.StartsWith("juil") || w.StartsWith("jul")) m = 7;
            else if (w.StartsWith("juin") || w.StartsWith("jun")) m = 6;
            else m = Array.FindIndex(new[] { "jan", "fev", "mar", "avr", "mai", "-", "-", "aou", "sep", "oct", "nov", "dec" }, p => w.StartsWith(p)) + 1;
            if (m is < 1 or > 12) return null;
            if (!months.Contains(m)) months.Add(m);
        }
        return months.OrderBy(x => x).ToList();
    }

    public static string Display(string? text) => string.Join(", ", Parse(text).Select(m => ShortNames[m - 1]));

    /// <summary>Fréquence en jours → passages par an (1, 2, 3, 4, 6 ou 12), ou null si elle ne se ramène pas à des mois
    /// (hebdomadaire, tous les 14 jours, pluriannuelle…).</summary>
    public static int? TimesFromDays(int days)
    {
        if (days <= 0) return null;
        var times = (int)Math.Round(365.0 / days);
        return TimesPerYear.Contains(times) && Math.Abs(days * times - 365) <= 12 ? times : null;
    }

    /// <summary>Texte de la fréquence en jours quand elle n'a pas été convertie en mois.</summary>
    public static string FrequencyText(int days) => days switch
    {
        <= 0 => "",
        7 => "Hebdomadaire",
        >= 360 and <= 370 => "Annuelle",
        >= 725 and <= 735 => "Tous les 2 ans",
        >= 1085 and <= 1100 => "Tous les 3 ans",
        _ => $"Tous les {days} j"
    };

    /// <summary>Charge de chaque mois : nombre de MP qui l'ont dans leur liste.</summary>
    public static double[] Load(IEnumerable<string?> moisLists)
    {
        var load = new double[12];
        foreach (var l in moisLists) foreach (var m in Parse(l)) load[m - 1]++;
        return load;
    }

    /// <summary>Mois de départ qui répartit le mieux la charge (somme la plus faible), à égalité le plus proche du mois courant.</summary>
    public static int BestStart(double[] load, int times, DateTime today)
    {
        var interval = 12 / times;
        double Total(int start) => Enumerable.Range(0, times).Sum(i => load[(start + i * interval) % 12]);
        return Enumerable.Range(0, 12).OrderBy(Total).ThenBy(i => (i - (today.Month - 1) + 12) % 12).First();
    }

    /// <summary>Les mois (1-12) d'un préréglage « N fois par an » à partir du mois de départ (0-11).</summary>
    public static List<int> For(int times, int start) =>
        Enumerable.Range(0, times).Select(i => (start + i * (12 / times)) % 12 + 1).OrderBy(m => m).ToList();

    /// <summary>Convertit en mois la fréquence en jours des MP d'un corps de métier qui n'ont pas encore de mois, dans l'ordre
    /// des n° de MP, chacune au mois de départ le moins chargé. La fréquence en jours est alors remise à 0. Retourne le nombre
    /// de MP converties (les autres gardent leur fréquence en jours). N'enregistre pas.</summary>
    public static int ConvertTrade(PlaneoDbContext db, int tradeId, DateTime today)
    {
        var tasks = db.MaintenanceTasks.IgnoreQueryFilters().Where(t => t.TradeId == tradeId).ToList();
        var load = Load(tasks.Select(t => t.Mois));
        var converted = 0;
        foreach (var t in tasks.Where(t => t.Mois.Length == 0 && t.FrequenceJours > 0).OrderBy(t => t.NumeroMp).ThenBy(t => t.Id))
        {
            if (TimesFromDays(t.FrequenceJours) is not { } times) continue;
            var months = For(times, BestStart(load, times, today));
            t.Mois = Format(months);
            t.FrequenceJours = 0;
            foreach (var m in months) load[m - 1]++;
            converted++;
        }
        return converted;
    }
}
