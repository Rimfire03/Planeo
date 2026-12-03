using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Planeo.Core.Data;

namespace Planeo.Core.Services;

public sealed record PlanLine(int Month, int? Numero, string Titre, string Famille, double Hours, bool HoursEstimated);

/// <summary>Le planning d'un technicien sur l'année : ses lignes (une par MP et par mois).</summary>
public sealed record TechPlan(string Name, List<PlanLine> Lines)
{
    public int Count(int month) => Lines.Count(l => l.Month == month);
    public double Hours(int month) => Lines.Where(l => l.Month == month).Sum(l => l.Hours);
    public int TotalCount => Lines.Count;
    public double TotalHours => Lines.Sum(l => l.Hours);
}

/// <summary>Planning de charge d'un corps de métier pour une année : récapitulatif (technicien × mois) et planning par technicien.
/// Sert à l'affichage et à l'export Excel. Une durée manquante est comptée à la moyenne du corps de métier (comme la génération).</summary>
public sealed record PlanReport(string TradeName, int Year, double AvgHours, List<TechPlan> Techs)
{
    public static List<int> Years(PlaneoDbContext db, int tradeId)
    {
        var ids = db.MaintenanceTasks.AsNoTracking().Where(t => t.TradeId == tradeId).Select(t => t.Id).ToList();
        return db.PlanningAssignments.AsNoTracking().Where(a => ids.Contains(a.TaskId)).Select(a => a.Year).Distinct().ToList().OrderByDescending(y => y).ToList();
    }

    public static PlanReport Build(PlaneoDbContext db, int tradeId, int year)
    {
        var trade = db.Trades.AsNoTracking().First(t => t.Id == tradeId);
        var tasks = db.MaintenanceTasks.AsNoTracking().Where(t => t.TradeId == tradeId).ToDictionary(t => t.Id);
        var known = tasks.Values.Where(t => t.HeuresTheoriques is > 0 && MpMonths.Parse(t.Mois).Count > 0).Select(t => t.HeuresTheoriques!.Value).ToList();
        var avg = known.Count > 0 ? known.Average() : 1.0;

        var rows = db.PlanningAssignments.AsNoTracking().Where(a => a.Year == year).ToList().Where(a => tasks.ContainsKey(a.TaskId)).ToList();
        var linked = db.TechnicianTrades.AsNoTracking().Where(l => l.TradeId == tradeId).Select(l => l.TechnicianId).ToList();
        var names = db.Technicians.AsNoTracking().ToDictionary(t => t.Id, t => t.Nom);
        var team = db.Technicians.AsNoTracking().Where(t => !t.Inactif && linked.Contains(t.Id)).OrderBy(t => t.Ordre).ThenBy(t => t.Nom).Select(t => t.Id).ToList();
        var ids = team.Concat(rows.Select(r => r.TechnicianId).Where(i => !team.Contains(i)).Distinct().OrderBy(i => i)).ToList();

        var techs = ids.Select(id => new TechPlan(names.TryGetValue(id, out var n) ? (team.Contains(id) ? n : n + " (hors équipe)") : "(technicien supprimé)",
            rows.Where(r => r.TechnicianId == id).OrderBy(r => r.Month).ThenBy(r => tasks[r.TaskId].NumeroMp).Select(r =>
            {
                var t = tasks[r.TaskId];
                var has = t.HeuresTheoriques is > 0;
                return new PlanLine(r.Month, t.NumeroMp, t.Titre, t.Famille, has ? t.HeuresTheoriques!.Value : avg, !has);
            }).ToList())).ToList();
        return new PlanReport(trade.Nom, year, avg, techs);
    }

    /// <summary>Fichier Excel : un onglet « Récapitulatif » (nombre de maintenances et heures par technicien et par mois) puis un
    /// onglet par technicien.</summary>
    public void ExportExcel(string path)
    {
        using var wb = new XLWorkbook();
        var recap = wb.AddWorksheet("Récapitulatif");
        recap.Cell(1, 1).Value = $"{TradeName} - planning de charge {Year}";
        recap.Cell(1, 1).Style.Font.Bold = true;
        var row = 3;
        foreach (var (title, count) in new[] { ("Nombre de maintenances", true), ("Heures", false) })
        {
            recap.Cell(row, 1).Value = title; recap.Cell(row, 1).Style.Font.Bold = true;
            row++;
            recap.Cell(row, 1).Value = "Technicien";
            for (var m = 1; m <= 12; m++) recap.Cell(row, m + 1).Value = MpMonths.ShortNames[m - 1];
            recap.Cell(row, 14).Value = "Total";
            recap.Range(row, 1, row, 14).Style.Font.Bold = true;
            recap.Range(row, 1, row, 14).Style.Fill.BackgroundColor = XLColor.LightGray;
            var first = ++row;
            foreach (var t in Techs)
            {
                recap.Cell(row, 1).Value = t.Name;
                for (var m = 1; m <= 12; m++)
                    if (count) recap.Cell(row, m + 1).Value = t.Count(m); else recap.Cell(row, m + 1).Value = Math.Round(t.Hours(m), 2);
                recap.Cell(row, 14).FormulaA1 = $"SUM(B{row}:M{row})";
                row++;
            }
            recap.Cell(row, 1).Value = "Total";
            for (var c = 2; c <= 14; c++) recap.Cell(row, c).FormulaA1 = $"SUM({recap.Cell(first, c).Address}:{recap.Cell(row - 1, c).Address})";
            recap.Range(row, 1, row, 14).Style.Font.Bold = true;
            row += 2;
        }
        recap.Cell(row, 1).Value = $"Durée manquante comptée à la moyenne du corps de métier ({AvgHours:0.##} h).";
        recap.Columns().AdjustToContents();

        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Récapitulatif" };
        foreach (var t in Techs)
        {
            var sheetName = new string(t.Name.Where(c => !"[]:*?/\\".Contains(c)).ToArray()).Trim();
            if (sheetName.Length == 0) sheetName = "Technicien";
            if (sheetName.Length > 28) sheetName = sheetName[..28];
            var unique = sheetName; var n = 2;
            while (!used.Add(unique)) unique = sheetName + " " + n++;
            var ws = wb.AddWorksheet(unique);
            string[] heads = { "Mois", "N° MP", "Intitulé", "Famille", "Durée (h)" };
            for (var c = 0; c < heads.Length; c++) ws.Cell(1, c + 1).Value = heads[c];
            ws.Range(1, 1, 1, 5).Style.Font.Bold = true;
            ws.Range(1, 1, 1, 5).Style.Fill.BackgroundColor = XLColor.LightGray;
            var r = 2;
            foreach (var l in t.Lines)
            {
                ws.Cell(r, 1).Value = MpMonths.ShortNames[l.Month - 1];
                if (l.Numero is { } num) ws.Cell(r, 2).Value = num;
                ws.Cell(r, 3).Value = l.Titre; ws.Cell(r, 4).Value = l.Famille;
                ws.Cell(r, 5).Value = Math.Round(l.Hours, 2);
                if (l.HoursEstimated) ws.Cell(r, 5).Style.Font.Italic = true;
                r++;
            }
            ws.Cell(r, 3).Value = "Total"; ws.Cell(r, 5).FormulaA1 = $"SUM(E2:E{Math.Max(2, r - 1)})";
            ws.Range(r, 1, r, 5).Style.Font.Bold = true;
            ws.Columns().AdjustToContents();
        }
        wb.SaveAs(path);
    }
}
