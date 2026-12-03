using Microsoft.EntityFrameworkCore;
using Planeo.Core.Data;
using Planeo.Core.Models;
using Planeo.Core.Services;
using Xunit;

namespace Planeo.Tests;

public class PlanningGeneratorTests
{
    private static PlaneoDbContext NewDb()
    {
        var f = new DbContextFactory(Path.Combine(Path.GetTempPath(), $"planeo-test-{Guid.NewGuid():N}.db"));
        f.EnsureDatabaseUpToDate("0.0.0");
        return f.Create();
    }

    private static (Trade trade, List<Technician> techs) Team(PlaneoDbContext db, int n)
    {
        var trade = new Trade { Nom = "CVC" };
        db.Trades.Add(trade);
        var techs = Enumerable.Range(1, n).Select(i => new Technician { Nom = "T" + i, Ordre = i }).ToList();
        db.Technicians.AddRange(techs);
        db.SaveChanges();
        db.TechnicianTrades.AddRange(techs.Select(t => new TechnicianTrade { TechnicianId = t.Id, TradeId = trade.Id }));
        db.SaveChanges();
        return (trade, techs);
    }

    private static void AddMps(PlaneoDbContext db, Trade trade, int count, string months = "/1/", string famille = "", double? hours = null)
    {
        var start = db.MaintenanceTasks.Count();
        for (var i = 0; i < count; i++)
            db.MaintenanceTasks.Add(new MaintenanceTask { Titre = "MP" + (start + i), NumeroMp = start + i + 1, TradeId = trade.Id, Mois = months, Famille = famille, HeuresTheoriques = hours });
        db.SaveChanges();
    }

    private static Dictionary<(int, int, int), int> Snapshot(PlaneoDbContext db, int year) =>
        db.PlanningAssignments.AsNoTracking().Where(a => a.Year == year).ToList().ToDictionary(a => (a.TaskId, a.Month, a.Slot), a => a.TechnicianId);

    [Fact]
    public void SpreadsLoadEvenlyEachMonthAndOverTheYear()
    {
        using var db = NewDb();
        var (trade, techs) = Team(db, 5);
        // 20 MP trimestrielles + 10 MP annuelles réparties sur des mois différents
        for (var i = 0; i < 20; i++) AddMps(db, trade, 1, "/1/4/7/10/");
        for (var m = 1; m <= 10; m++) AddMps(db, trade, 1, $"/{m}/");
        PlanningGenerator.Generate(db, 2026, new DateTime(2026, 1, 1));
        var all = db.PlanningAssignments.AsNoTracking().ToList();
        // total par technicien : écart max 1
        var perTech = techs.Select(t => all.Count(a => a.TechnicianId == t.Id)).ToList();
        Assert.True(perTech.Max() - perTech.Min() <= 1, string.Join(",", perTech));
        // chaque mois : écart max 1
        for (var m = 1; m <= 12; m++)
        {
            var c = techs.Select(t => all.Count(a => a.TechnicianId == t.Id && a.Month == m)).ToList();
            Assert.True(c.Max() - c.Min() <= 1, $"mois {m}: {string.Join(",", c)}");
        }
    }

    [Fact]
    public void RegeneratingSameYearKeepsEveryAssignment()
    {
        using var db = NewDb();
        var (trade, _) = Team(db, 5);
        AddMps(db, trade, 25, "/3/9/");
        PlanningGenerator.Generate(db, 2026, new DateTime(2026, 1, 1));
        var first = Snapshot(db, 2026);
        PlanningGenerator.Generate(db, 2026, new DateTime(2026, 1, 1));
        Assert.Equal(first, Snapshot(db, 2026));
    }

    [Fact]
    public void ReplacedTechnicianIsTakenOverByTheNewOne()
    {
        using var db = NewDb();
        var (trade, techs) = Team(db, 5);
        AddMps(db, trade, 25, "/2/8/");
        PlanningGenerator.Generate(db, 2026, new DateTime(2026, 1, 1));
        var before = Snapshot(db, 2026);
        var gone = techs[2];
        db.TechnicianTrades.RemoveRange(db.TechnicianTrades.Where(l => l.TechnicianId == gone.Id));
        db.Technicians.Remove(gone);
        var fresh = new Technician { Nom = "Nouveau", Ordre = 9 };
        db.Technicians.Add(fresh);
        db.SaveChanges();
        db.TechnicianTrades.Add(new TechnicianTrade { TechnicianId = fresh.Id, TradeId = trade.Id });
        db.SaveChanges();
        PlanningGenerator.Generate(db, 2026, new DateTime(2026, 1, 1));
        var after = Snapshot(db, 2026);
        foreach (var (key, tech) in before)
            Assert.Equal(tech == gone.Id ? fresh.Id : tech, after[key]);
    }

    [Fact]
    public void AddingATechnicianTakesAboutASixthFromEachAndKeepsMostOfTheRest()
    {
        using var db = NewDb();
        var (trade, techs) = Team(db, 5);
        for (var m = 1; m <= 12; m++) AddMps(db, trade, 5, $"/{m}/", hours: 1);
        PlanningGenerator.Generate(db, 2026, new DateTime(2026, 1, 1));
        var before = Snapshot(db, 2026);
        var extra = new Technician { Nom = "Sixieme", Ordre = 9 };
        db.Technicians.Add(extra);
        db.SaveChanges();
        db.TechnicianTrades.Add(new TechnicianTrade { TechnicianId = extra.Id, TradeId = trade.Id });
        db.SaveChanges();
        PlanningGenerator.Generate(db, 2026, new DateTime(2026, 1, 1));
        var after = Snapshot(db, 2026);
        var all = after.Values.ToList();
        var counts = techs.Append(extra).Select(t => all.Count(x => x == t.Id)).ToList();
        Assert.True(counts.Max() - counts.Min() <= 1, string.Join(",", counts));
        var moved = before.Count(kv => after[kv.Key] != kv.Value);
        Assert.InRange(moved, 8, 12); // 60 occurrences / 6 techniciens = 10 reprises au total, pas de remaniement général
    }

    [Fact]
    public void LockedMonthsDoNotMoveWhenRegeneratingTheCurrentYear()
    {
        using var db = NewDb();
        var (trade, _) = Team(db, 5);
        for (var m = 1; m <= 12; m++) AddMps(db, trade, 5, $"/{m}/");
        PlanningGenerator.Generate(db, 2026, new DateTime(2026, 1, 1));
        var before = Snapshot(db, 2026);
        var extra = new Technician { Nom = "Sixieme", Ordre = 9 };
        db.Technicians.Add(extra);
        db.SaveChanges();
        db.TechnicianTrades.Add(new TechnicianTrade { TechnicianId = extra.Id, TradeId = trade.Id });
        db.SaveChanges();
        PlanningGenerator.Generate(db, 2026, new DateTime(2026, 5, 10)); // mai en cours : janvier à mai figés
        var after = Snapshot(db, 2026);
        foreach (var kv in before.Where(kv => kv.Key.Item2 <= 5)) Assert.Equal(kv.Value, after[kv.Key]);
    }

    [Fact]
    public void NewYearRotatesTechnicians()
    {
        using var db = NewDb();
        var (trade, _) = Team(db, 5);
        for (var m = 1; m <= 12; m++) AddMps(db, trade, 5, $"/{m}/");
        PlanningGenerator.Generate(db, 2026, new DateTime(2026, 1, 1));
        PlanningGenerator.Generate(db, 2027, new DateTime(2026, 12, 1));
        var a = Snapshot(db, 2026); var b = Snapshot(db, 2027);
        Assert.Equal(a.Count, b.Count);
        Assert.All(a, kv => Assert.NotEqual(kv.Value, b[kv.Key]));
    }

    [Fact]
    public void AnnualMpIsDoneOnceByEachTechnicianOverFiveYears()
    {
        using var db = NewDb();
        var (trade, _) = Team(db, 5);
        for (var m = 1; m <= 12; m++) AddMps(db, trade, 2, $"/{m}/");
        for (var y = 2026; y <= 2030; y++) PlanningGenerator.Generate(db, y, new DateTime(y - 1, 12, 1));
        var all = db.PlanningAssignments.AsNoTracking().ToList();
        foreach (var g in all.GroupBy(a => a.TaskId))
            Assert.Equal(5, g.Select(a => a.TechnicianId).Distinct().Count()); // 5 ans, 5 techniciens : jamais deux fois le même
    }

    [Fact]
    public void YearsStayBalancedWhenTheTeamChangesBetweenYears()
    {
        using var db = NewDb();
        var (trade, techs) = Team(db, 5);
        for (var m = 1; m <= 12; m++) AddMps(db, trade, 5, $"/{m}/");
        PlanningGenerator.Generate(db, 2026, new DateTime(2025, 12, 1));
        var extra = new Technician { Nom = "Sixieme", Ordre = 9 };
        db.Technicians.Add(extra);
        db.SaveChanges();
        db.TechnicianTrades.Add(new TechnicianTrade { TechnicianId = extra.Id, TradeId = trade.Id });
        db.SaveChanges();
        for (var y = 2027; y <= 2031; y++) PlanningGenerator.Generate(db, y, new DateTime(y - 1, 12, 1));
        // 6 techniciens depuis 2027 : chaque année chacun a 10 maintenances (à 2 près) et la plupart des MP changent de technicien
        // chaque année (équilibre mensuel et équilibre entre années sont deux contraintes qui se contrarient : rarement parfait)
        var rows = db.PlanningAssignments.AsNoTracking().Where(a => a.Year >= 2027).ToList();
        foreach (var y in rows.Select(a => a.Year).Distinct())
        {
            var c = techs.Append(extra).Select(t => rows.Count(a => a.Year == y && a.TechnicianId == t.Id)).ToList();
            Assert.True(c.Max() - c.Min() <= 2, $"{y}: {string.Join(",", c)}");
            for (var m = 1; m <= 12; m++) // l'équilibre mensuel reste la priorité
            {
                var cm = techs.Append(extra).Select(t => rows.Count(a => a.Year == y && a.Month == m && a.TechnicianId == t.Id)).ToList();
                Assert.True(cm.Max() - cm.Min() <= 1, $"{y}/{m}: {string.Join(",", cm)}");
            }
        }
        var tasks = rows.GroupBy(a => a.TaskId).ToList();
        Assert.True(tasks.Count(g => g.Select(a => a.TechnicianId).Distinct().Count() == 5) >= tasks.Count * 0.6);
    }

    [Fact]
    public void MissingInfoIsListedValidatedAndApplied()
    {
        using var db = NewDb();
        var (trade, _) = Team(db, 2);
        db.MaintenanceTasks.Add(new MaintenanceTask { Titre = "Complète", NumeroMp = 1, TradeId = trade.Id, Mois = "/3/", HeuresTheoriques = 2 });
        db.MaintenanceTasks.Add(new MaintenanceTask { Titre = "Sans durée", NumeroMp = 2, TradeId = trade.Id, Mois = "/4/" });
        db.MaintenanceTasks.Add(new MaintenanceTask { Titre = "Hebdo", NumeroMp = 3, TradeId = trade.Id, FrequenceJours = 7 });
        var other = new Trade { Nom = "Sans équipe" };
        db.Trades.Add(other);
        db.SaveChanges();
        db.MaintenanceTasks.Add(new MaintenanceTask { Titre = "Hors équipe", NumeroMp = 4, TradeId = other.Id });
        db.SaveChanges();
        var missing = MpCompleteness.Missing(db);
        Assert.Equal(new int?[] { 2, 3 }, missing.Select(m => m.Numero).ToArray()); // le corps de métier sans technicien n'est pas demandé
        Assert.False(missing[0].MissingMonths); Assert.True(missing[0].MissingHours);
        Assert.True(missing[1].MissingMonths);
        missing[1].Mois = "jan, juillet"; missing[1].Heures = "1,5";
        missing[0].Heures = "abc";
        Assert.Single(MpCompleteness.Validate(missing)); // la durée « abc » est refusée
        missing[0].Heures = "";
        Assert.Empty(MpCompleteness.Validate(missing));
        Assert.Equal(1, MpCompleteness.Apply(db, missing)); // la ligne sans saisie ne change rien
        var hebdo = db.MaintenanceTasks.Single(t => t.NumeroMp == 3);
        Assert.Equal("/1/7/", hebdo.Mois); Assert.Equal(0, hebdo.FrequenceJours); Assert.Equal(1.5, hebdo.HeuresTheoriques);
        Assert.Empty(MpCompleteness.Missing(db).Where(m => m.Numero == 3));
    }

    [Fact]
    public void TechnicianInSeveralTradesSeesAllOfThemAndKeepsAFairTotalLoad()
    {
        using var db = NewDb();
        var a = new Trade { Nom = "A" }; var b = new Trade { Nom = "B" };
        db.Trades.AddRange(a, b);
        var shared = new Technician { Nom = "Partagé", Ordre = 1 };
        var x = new Technician { Nom = "X", Ordre = 2 }; var y = new Technician { Nom = "Y", Ordre = 3 };
        db.Technicians.AddRange(shared, x, y);
        db.SaveChanges();
        db.TechnicianTrades.AddRange(new TechnicianTrade { TechnicianId = shared.Id, TradeId = a.Id }, new TechnicianTrade { TechnicianId = x.Id, TradeId = a.Id },
            new TechnicianTrade { TechnicianId = shared.Id, TradeId = b.Id }, new TechnicianTrade { TechnicianId = y.Id, TradeId = b.Id });
        db.SaveChanges();
        AddMps(db, a, 12, "/5/", hours: 1);
        AddMps(db, b, 12, "/5/", hours: 1);
        PlanningGenerator.Generate(db, 2026, new DateTime(2026, 1, 1));
        var rows = db.PlanningAssignments.AsNoTracking().ToList();
        var total = new[] { shared, x, y }.Select(t => rows.Count(r => r.TechnicianId == t.Id)).ToList();
        Assert.True(total.Max() - total.Min() <= 2, string.Join(",", total)); // sans charge commune : 12, 12 et 24 pour le partagé
        var report = PlanReport.Build(db, a.Id, 2026);
        var mine = report.Techs.Single(t => t.Name == "Partagé");
        Assert.Equal(new[] { "A", "B" }, mine.Lines.Select(l => l.Trade).Distinct().OrderBy(s => s).ToArray()); // les deux corps de métier
        Assert.True(mine.InSeveralTrades);
        Assert.True(mine.AllCount > mine.TotalCount);
        var path = Path.Combine(Path.GetTempPath(), $"planeo-export-{Guid.NewGuid():N}.xlsx");
        report.ExportExcel(path);
        using var wb = new ClosedXML.Excel.XLWorkbook(path);
        Assert.Contains(wb.Worksheet("Partagé").CellsUsed(), c => c.GetString() == "B"); // l'onglet du technicien liste aussi le corps de métier B
    }

    [Fact]
    public void LinkedTradesShareFamiliesAndBalanceThemGlobally()
    {
        using var db = NewDb();
        var a = new Trade { Nom = "A" }; var b = new Trade { Nom = "B" }; var c = new Trade { Nom = "C" };
        db.Trades.AddRange(a, b, c);
        var s = new Technician { Nom = "S", Ordre = 1 }; var x = new Technician { Nom = "X", Ordre = 2 }; var y = new Technician { Nom = "Y", Ordre = 3 };
        db.Technicians.AddRange(s, x, y);
        db.SaveChanges();
        db.TechnicianTrades.AddRange(new TechnicianTrade { TechnicianId = s.Id, TradeId = a.Id }, new TechnicianTrade { TechnicianId = x.Id, TradeId = a.Id },
            new TechnicianTrade { TechnicianId = s.Id, TradeId = b.Id }, new TechnicianTrade { TechnicianId = y.Id, TradeId = b.Id });
        db.SaveChanges();

        Assert.False(FamilleService.Link(db, a.Id, a.Id));
        Assert.True(FamilleService.Link(db, a.Id, b.Id));
        Assert.False(FamilleService.Link(db, a.Id, c.Id)); // A est déjà liée
        Assert.Equal(b.Id, db.Trades.Single(t => t.Id == a.Id).LinkedTradeId);
        Assert.Equal(a.Id, db.Trades.Single(t => t.Id == b.Id).LinkedTradeId);

        // familles partagées : une famille créée dans A est proposée dans B (et pas dans C)
        AddMps(db, a, 6, "/2/4/6/8/10/12/", famille: "Chaudières");
        Assert.Equal(new[] { "Chaudières" }, FamilleService.Names(db, b.Id));
        Assert.Empty(FamilleService.Names(db, c.Id));
        var bTask = new MaintenanceTask { Titre = "B1", NumeroMp = 900, TradeId = b.Id, Mois = "/1/" };
        db.MaintenanceTasks.Add(bTask);
        db.SaveChanges();
        Assert.Equal("Chaudières", FamilleService.Set(db, bTask.Id, "chaudières")); // même famille, orthographe reprise
        db.MaintenanceTasks.Remove(bTask);
        db.SaveChanges();

        AddMps(db, b, 6, "/1/3/5/7/9/11/", famille: "Chaudières");
        PlanningGenerator.Generate(db, 2026, new DateTime(2026, 1, 1));
        var fam = db.MaintenanceTasks.Where(t => t.Famille == "Chaudières").Select(t => t.Id).ToList();
        var counts = new[] { s, x, y }.Select(t => db.PlanningAssignments.Count(r => fam.Contains(r.TaskId) && r.TechnicianId == t.Id)).ToList();
        Assert.Equal(72, counts.Sum());
        Assert.True(counts.Max() - counts.Min() <= 3, string.Join(",", counts)); // ~24 par technicien : le partagé ne cumule pas deux parts

        FamilleService.Unlink(db, b.Id);
        Assert.Null(db.Trades.Single(t => t.Id == a.Id).LinkedTradeId);
        Assert.Null(db.Trades.Single(t => t.Id == b.Id).LinkedTradeId);
    }

    [Fact]
    public void ManualMpKeepsTheTechnicianEnteredByHandAndAutoMpsBalanceAroundIt()
    {
        using var db = NewDb();
        var (trade, techs) = Team(db, 3);
        db.MaintenanceTasks.Add(new MaintenanceTask { Titre = "Horaires", NumeroMp = 1, TradeId = trade.Id, Mois = "/1/2/3/4/5/6/", PlanificationManuelle = true });
        db.SaveChanges();
        AddMps(db, trade, 6, "/1/2/3/4/5/6/");
        var manualId = db.MaintenanceTasks.First(t => t.PlanificationManuelle).Id;

        var slots = PlanningGenerator.ManualSlots(db, 2026);
        Assert.Equal(6, slots.Count);
        Assert.All(slots, s => Assert.Null(s.TechnicianId));

        var manual = slots.ToDictionary(s => (s.TaskId, s.Month, s.Slot), _ => techs[0].Id); // tout confié au premier technicien
        PlanningGenerator.Generate(db, 2026, new DateTime(2026, 1, 1), manual);
        var rows = db.PlanningAssignments.AsNoTracking().ToList();
        Assert.All(rows.Where(r => r.TaskId == manualId), r => Assert.Equal(techs[0].Id, r.TechnicianId));
        // les MP automatiques compensent : chaque technicien finit avec 12 passages à 2 près
        var totals = techs.Select(t => rows.Count(r => r.TechnicianId == t.Id)).ToList();
        Assert.True(totals.Max() - totals.Min() <= 2, string.Join(",", totals));
        Assert.True(rows.Count(r => r.TaskId != manualId && r.TechnicianId == techs[0].Id) < rows.Count(r => r.TaskId != manualId && r.TechnicianId == techs[1].Id));

        // la régénération sans nouvelle saisie garde les passages manuels ; le formulaire les pré-remplit
        PlanningGenerator.Generate(db, 2026, new DateTime(2026, 1, 1));
        Assert.All(db.PlanningAssignments.AsNoTracking().Where(r => r.TaskId == manualId), r => Assert.Equal(techs[0].Id, r.TechnicianId));
        Assert.All(PlanningGenerator.ManualSlots(db, 2026), s => Assert.Equal(techs[0].Id, s.TechnicianId));
    }

    [Fact]
    public void SameTwoTechniciansAreNeverPairedTwiceOnTheSameMp()
    {
        using var db = NewDb();
        var (trade, techs) = Team(db, 5);
        db.MaintenanceTasks.Add(new MaintenanceTask { Titre = "Duo", NumeroMp = 1, TradeId = trade.Id, Mois = "/1/4/7/10/", TechniciensRequis = 2 });
        db.SaveChanges();
        AddMps(db, trade, 6, "/2/5/8/11/");
        var duo = db.MaintenanceTasks.First(t => t.Titre == "Duo").Id;
        PlanningGenerator.Generate(db, 2026, new DateTime(2026, 1, 1));
        PlanningGenerator.Generate(db, 2027, new DateTime(2026, 12, 1));
        var pairs = db.PlanningAssignments.AsNoTracking().Where(a => a.TaskId == duo).ToList()
            .GroupBy(a => (a.Year, a.Month)).Select(g => string.Join("-", g.Select(a => a.TechnicianId).OrderBy(i => i))).ToList();
        Assert.Equal(8, pairs.Count);
        Assert.Equal(8, pairs.Distinct().Count()); // 8 passages, 8 binômes différents (10 possibles avec 5 techniciens)
    }

    [Fact]
    public void ReportAndExcelExportCoverEveryTechnician()
    {
        using var db = NewDb();
        var (trade, techs) = Team(db, 3);
        AddMps(db, trade, 6, "/1/7/", hours: 2);
        PlanningGenerator.Generate(db, 2026, new DateTime(2026, 1, 1));
        Assert.Equal(new[] { 2026 }, PlanReport.Years(db, trade.Id));
        var report = PlanReport.Build(db, trade.Id, 2026);
        Assert.Equal(3, report.Techs.Count);
        Assert.Equal(12, report.Techs.Sum(t => t.TotalCount));
        Assert.Equal(24.0, report.Techs.Sum(t => t.TotalHours));
        var path = Path.Combine(Path.GetTempPath(), $"planeo-export-{Guid.NewGuid():N}.xlsx");
        report.ExportExcel(path);
        using var wb = new ClosedXML.Excel.XLWorkbook(path);
        Assert.Equal(4, wb.Worksheets.Count); // récapitulatif + 3 techniciens
        Assert.Equal("Récapitulatif", wb.Worksheet(1).Name);
    }

    [Fact]
    public void FamilyIsSharedAmongTechnicians()
    {
        using var db = NewDb();
        var (trade, techs) = Team(db, 5);
        AddMps(db, trade, 5, "/6/", famille: "Chaudières");
        AddMps(db, trade, 15, "/6/");
        PlanningGenerator.Generate(db, 2026, new DateTime(2026, 1, 1));
        var familyIds = db.MaintenanceTasks.Where(t => t.Famille == "Chaudières").Select(t => t.Id).ToList();
        var counts = techs.Select(t => db.PlanningAssignments.Count(a => familyIds.Contains(a.TaskId) && a.TechnicianId == t.Id)).ToList();
        Assert.All(counts, c => Assert.Equal(1, c));
    }

    [Fact]
    public void RequiredTechniciansAreDistinctAndMpsWithoutMonthsAreIgnored()
    {
        using var db = NewDb();
        var (trade, _) = Team(db, 3);
        db.MaintenanceTasks.Add(new MaintenanceTask { Titre = "Duo", NumeroMp = 1, TradeId = trade.Id, Mois = "/4/", TechniciensRequis = 2 });
        db.MaintenanceTasks.Add(new MaintenanceTask { Titre = "Hebdo", NumeroMp = 2, TradeId = trade.Id, FrequenceJours = 7 });
        db.SaveChanges();
        var r = PlanningGenerator.Generate(db, 2026, new DateTime(2026, 1, 1)).Single();
        Assert.Equal(1, r.MpIgnored);
        var rows = db.PlanningAssignments.ToList();
        Assert.Equal(2, rows.Count);
        Assert.Equal(2, rows.Select(a => a.TechnicianId).Distinct().Count());
    }
}
