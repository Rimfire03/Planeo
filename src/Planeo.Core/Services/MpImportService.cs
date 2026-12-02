using Microsoft.EntityFrameworkCore;
using Planeo.Core.Data;
using Planeo.Core.Models;

namespace Planeo.Core.Services;

/// <summary>Une ligne de l'export des maintenances préventives (MP) de l'ancienne GMAO (colonnes séparées par des tabulations).</summary>
public sealed record MpRecord(int Numero, string Titre, string Type, string Mode, string Corps, string TechnicienInterne,
    int FrequenceJours, int ToleranceJours, string Contrat, string PrestataireNumero, string Prestataire, string TechnicienExterne,
    string Observations, string Calcul);

public sealed record MpImportResult(int Added, int Skipped, List<string> Unmatched);

/// <summary>Import des MP : lecture du texte tabulé (cellules multi-lignes comprises) puis création des interventions.</summary>
public static class MpImportService
{
    private const int FieldCount = 19;

    /// <summary>Libellés de corps de métier de l'ancienne GMAO → corps de métier de Planeo (comparaison sans casse).</summary>
    public static readonly Dictionary<string, string> DefaultAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["CHAUF M MAINTENANCE"] = "CVC Moulins",
        ["CHAUF Y MAINTENANCE"] = "CVC Yzeure",
        ["PLOMB MOULINS"] = "Plomberie Moulins",
        ["PLOMB YZEURE"] = "Plomberie Yzeure"
    };

    /// <summary>Lit les lignes d'export : une ligne commence par « Date », puis le n° de MP ; une cellule (observations) peut
    /// contenir des retours à la ligne, la ligne n'est complète qu'à 19 colonnes.</summary>
    public static List<MpRecord> Parse(string text)
    {
        var result = new List<MpRecord>();
        var buffer = (string?)null;
        foreach (var raw in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            if (buffer is null)
            {
                if (!raw.StartsWith("Date\t", StringComparison.Ordinal)) continue; // en-tête ou ligne vide
                buffer = raw;
            }
            else buffer += "\n" + raw;

            var f = buffer.Split('\t');
            if (f.Length < FieldCount) continue; // cellule multi-ligne : la suite arrive à la ligne suivante
            buffer = null;
            if (!int.TryParse(f[1].Trim(), out var numero)) continue;
            string S(int i) => f[i].Trim();
            result.Add(new MpRecord(numero, S(2), S(3), S(5), S(6), S(7), ToInt(S(8)), ToInt(S(9)), S(10), S(11), S(12), S(13),
                string.Join("\t", f[16..^2]).Trim(), S(FieldCount - 1)));
        }
        return result;
    }

    private static int ToInt(string s) => int.TryParse(s, out var v) ? Math.Max(0, v) : 0;

    /// <summary>Crée une intervention par MP (n° déjà présent : ignorée ; corps de métier inconnu : listé dans <c>Unmatched</c>).
    /// La date prévue est <paramref name="today"/> faute de date dans l'export : à replanifier ensuite.</summary>
    public static MpImportResult Import(PlaneoDbContext db, IEnumerable<MpRecord> records, DateTime today)
    {
        var trades = db.Trades.AsNoTracking().ToList();
        var technicians = db.Technicians.AsNoTracking().ToList();
        var existing = db.MaintenanceTasks.Where(t => t.NumeroMp != null).ToList().GroupBy(t => t.NumeroMp!.Value).ToDictionary(g => g.Key, g => g.ToList());
        var known = existing.Keys.ToHashSet();
        int added = 0, skipped = 0;
        var unmatched = new List<string>();

        foreach (var r in records)
        {
            if (known.Contains(r.Numero))
            {
                // MP importée avec une version plus ancienne : complète type, mode et prestataire sans rien écraser.
                if (existing.TryGetValue(r.Numero, out var olds))
                    foreach (var o in olds.Where(o => o.TypeMp.Length == 0 && o.Mode.Length == 0 && o.Prestataire.Length == 0))
                        (o.TypeMp, o.Mode, o.Prestataire) = (r.Type, r.Mode, r.Prestataire);
                skipped++;
                continue;
            }
            var aliased = DefaultAliases.TryGetValue(r.Corps, out var tradeName);
            tradeName ??= r.Corps;
            var trade = trades.FirstOrDefault(t => t.Nom.Equals(tradeName, StringComparison.OrdinalIgnoreCase));
            if (trade is null && aliased)
            {
                // Corps de métier connu mais pas encore créé (ex. Plomberie) : créé à la volée.
                trade = new Trade { Nom = tradeName };
                db.Trades.Add(trade);
                db.SaveChanges();
                trades.Add(trade);
            }
            if (trade is null) { unmatched.Add($"MP {r.Numero} : corps de métier « {r.Corps} » inconnu"); continue; }

            var tech = technicians.FirstOrDefault(t => t.Nom.Equals(r.TechnicienInterne, StringComparison.OrdinalIgnoreCase));
            db.MaintenanceTasks.Add(new MaintenanceTask
            {
                NumeroMp = r.Numero, Titre = r.Titre.Length > 300 ? r.Titre[..300] : r.Titre, TradeId = trade.Id, TechnicianId = tech?.Id,
                TypeMp = r.Type, Mode = r.Mode, Prestataire = r.Prestataire,
                FrequenceJours = r.FrequenceJours, ToleranceJours = r.ToleranceJours, Date = today.Date, Notes = Notes(r, tech is null)
            });
            known.Add(r.Numero);
            added++;
        }
        db.SaveChanges();
        return new MpImportResult(added, skipped, unmatched);
    }

    private static string Notes(MpRecord r, bool withTechnician)
    {
        var lines = new List<string>();
        if (r.PrestataireNumero.Length > 0) lines.Add("Prestataire n° " + r.PrestataireNumero);
        if (r.Contrat.Length > 0) lines.Add("Contrat n° " + r.Contrat);
        if (withTechnician && r.TechnicienInterne.Length > 0) lines.Add("Technicien : " + r.TechnicienInterne);
        if (r.TechnicienExterne.Length > 0) lines.Add("Technicien externe : " + r.TechnicienExterne);
        if (r.Calcul.Length > 0) lines.Add("Prochaine MP calculée à partir de : " + r.Calcul);
        if (r.Observations.Length > 0 && !r.Observations.Equals(r.Titre, StringComparison.OrdinalIgnoreCase)) lines.Add(r.Observations);
        return string.Join("\n", lines);
    }
}
