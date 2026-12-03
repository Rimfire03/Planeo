using Microsoft.EntityFrameworkCore;
using Planeo.Core.Models;
using Planeo.Core.Services;
using Xunit;

namespace Planeo.Tests;

public class TradesTests
{
    private static string TempDb() => Path.Combine(Path.GetTempPath(), $"planeo-test-{Guid.NewGuid():N}.db");

    [Fact]
    public void TechnicianCanHaveSeveralTrades()
    {
        var path = TempDb();
        var factory = new DbContextFactory(path);
        factory.EnsureDatabaseUpToDate("0.0.0");
        using var db = factory.Create();
        var t = new Technician { Nom = "Alice" };
        var a = new Trade { Nom = "Electricité" };
        var b = new Trade { Nom = "CVC" };
        db.AddRange(t, a, b);
        db.SaveChanges();
        db.TechnicianTrades.AddRange(new TechnicianTrade { TechnicianId = t.Id, TradeId = a.Id }, new TechnicianTrade { TechnicianId = t.Id, TradeId = b.Id });
        db.SaveChanges();
        Assert.Equal(2, db.TechnicianTrades.Count(l => l.TechnicianId == t.Id));
    }

    [Fact]
    public void MigrationV2UpgradesAV1Database()
    {
        var path = TempDb();
        var factory = new DbContextFactory(path);
        factory.EnsureDatabaseUpToDate("0.0.0");
        using (var db = factory.Create())
        {
            db.Database.ExecuteSqlRaw("DROP TABLE \"TechnicianTrades\"");
            db.Database.ExecuteSqlRaw("DROP TABLE \"Trades\"");
            db.Database.ExecuteSqlRaw("PRAGMA user_version = 1;");
        }
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        new DbContextFactory(path).EnsureDatabaseUpToDate("0.0.0");
        using var after = new DbContextFactory(path).Create();
        after.Trades.Add(new Trade { Nom = "Plomberie" });
        after.SaveChanges();
        Assert.Equal(1, after.Trades.Count());
    }

    private const string Sample =
        "Date\t4838\tNETTOYAGE CONDENSEUR\tPreventive\t\tInterne\tCHAUF M MAINTENANCE\t\t183\t56\t\t\t\t\t\t\tNETTOYAGE EN INTERNE\t8\tDate/Compteur de MP\r\n" +
        "Date\t4844\tMISE A JOUR TABLEAUX\tPreventive\t\tInterne\tCHAUF M MAINTENANCE\tAUSSERT\t365\t3\t\t\t\t\t\t\tMISE A JOUR\t3\tDate/Compteur de MP\r\n" +
        "Date\t4888\tPOSTE ECS\tPreventive\t\tInterne\tCHAUF Y MAINTENANCE\t\t91\t7\t\t\t\t\t\t\tLIGNE 1\r\n ET COMMANDE SI BESOIN\t7\tDate/Compteur de MP\r\n" +
        "Date\t9999\tINCONNU\tPreventive\t\tInterne\tAUTRE SERVICE\t\t30\t0\t\t\t\t\t\t\tX\t0\tDate/Compteur fixe\r\n";

    [Fact]
    public void ParseHandlesMultilineCells()
    {
        var r = MpImportService.Parse("En-tête\r\n" + Sample);
        Assert.Equal(4, r.Count);
        Assert.Equal(183, r[0].FrequenceJours);
        Assert.Equal("AUSSERT", r[1].TechnicienInterne);
        Assert.Equal("LIGNE 1\n ET COMMANDE SI BESOIN", r[2].Observations);
    }

    [Fact]
    public void ImportDispatchesToTradesAndSkipsDuplicates()
    {
        var factory = new DbContextFactory(TempDb());
        factory.EnsureDatabaseUpToDate("0.0.0");
        using var db = factory.Create();
        db.AddRange(new Trade { Nom = "CVC Moulins" }, new Trade { Nom = "CVC Yzeure" });
        db.SaveChanges();
        var first = MpImportService.Import(db, MpImportService.Parse(Sample), new DateTime(2026, 1, 5));
        Assert.Equal(3, first.Added);
        Assert.Single(first.Unmatched);
        var again = MpImportService.Import(db, MpImportService.Parse(Sample), new DateTime(2026, 1, 5));
        Assert.Equal(0, again.Added);
        Assert.Equal(3, again.Skipped);
        var yzeure = db.Trades.Single(t => t.Nom == "CVC Yzeure");
        Assert.Equal(4888, db.MaintenanceTasks.Single(t => t.TradeId == yzeure.Id).NumeroMp);
    }

    [Fact]
    public void ImportCreatesKnownMissingTrade()
    {
        var factory = new DbContextFactory(TempDb());
        factory.EnsureDatabaseUpToDate("0.0.0");
        using var db = factory.Create();
        var line = "Date\t4042\tFLEXIBLES\tPreventive\t\tMixte\tPLOMB MOULINS\t\t1092\t0\t\t232\tEOH\t\t\t\tOBS\r\nMETTRE MAIL\t0\tDate/Compteur de MP\r\n";
        var r = MpImportService.Import(db, MpImportService.Parse(line), new DateTime(2026, 1, 5));
        Assert.Equal(1, r.Added);
        Assert.Equal(1092, db.MaintenanceTasks.Single().FrequenceJours);
        Assert.Equal("Preventive", db.MaintenanceTasks.Single().TypeMp);
        // MP importée par une version antérieure (sans type/mode/prestataire) : complétée au ré-import, sans doublon.
        var old = db.MaintenanceTasks.Single();
        old.TypeMp = "";
        db.SaveChanges();
        var again = MpImportService.Import(db, MpImportService.Parse(line), new DateTime(2026, 1, 5));
        Assert.Equal(0, again.Added);
        Assert.Equal("Preventive", db.MaintenanceTasks.Single().TypeMp);
        Assert.Equal("Plomberie Moulins", db.Trades.Single(t => t.Id == db.MaintenanceTasks.Single().TradeId).Nom);
    }

    [Fact]
    public void MigrationV6ClearsRemovedMpData()
    {
        var path = TempDb();
        var factory = new DbContextFactory(path);
        factory.EnsureDatabaseUpToDate("0.0.0");
        using (var db = factory.Create())
        {
            db.Database.ExecuteSqlRaw("ALTER TABLE \"MaintenanceTasks\" ADD COLUMN \"Mode\" TEXT NOT NULL DEFAULT ''");
            db.Database.ExecuteSqlRaw("ALTER TABLE \"MaintenanceTasks\" ADD COLUMN \"Prestataire\" TEXT NOT NULL DEFAULT ''");
            db.Database.ExecuteSqlRaw("ALTER TABLE \"MaintenanceTasks\" ADD COLUMN \"ToleranceJours\" INTEGER NOT NULL DEFAULT 0");
            db.Database.ExecuteSqlRaw("INSERT INTO \"MaintenanceTasks\" (SiteId, Titre, Equipement, Notes, Date, DureeMinutes, Done, CompletedBy, TechniciensRequis, FrequenceJours, TypeMp, Famille, Mois, Mode, Prestataire, ToleranceJours, PlanificationManuelle) VALUES (1, 'T', '', 'Prestataire : EOH' || char(10) || 'Contrat n° 5' || char(10) || 'Technicien : X', '2026-01-01', 60, 0, '', 1, 30, 'Preventive', '', '', 'Mixte', 'EOH', 7, 0)");
            db.Database.ExecuteSqlRaw("PRAGMA user_version = 5;");
        }
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        new DbContextFactory(path).EnsureDatabaseUpToDate("0.0.0");
        using var after = new DbContextFactory(path).Create();
        Assert.Equal("Contrat n° 5", after.MaintenanceTasks.Single().Notes);
        Assert.Equal(0L, after.Database.SqlQueryRaw<long>("SELECT ToleranceJours AS Value FROM MaintenanceTasks").Single());
        Assert.Equal("", after.Database.SqlQueryRaw<string>("SELECT Prestataire AS Value FROM MaintenanceTasks").Single());
    }

    [Fact]
    public void FamilleLivesOnlyWithItsMps()
    {
        var factory = new DbContextFactory(TempDb());
        factory.EnsureDatabaseUpToDate("0.0.0");
        using var db = factory.Create();
        var trade = new Trade { Nom = "CVC Moulins" };
        db.Trades.Add(trade);
        db.SaveChanges();
        var a = new MaintenanceTask { Titre = "A", TradeId = trade.Id };
        var b = new MaintenanceTask { Titre = "B", TradeId = trade.Id };
        db.MaintenanceTasks.AddRange(a, b);
        db.SaveChanges();
        Assert.Equal("Filtres", FamilleService.Set(db, a.Id, " Filtres "));
        Assert.Equal("Filtres", FamilleService.Set(db, b.Id, "filtres"));
        Assert.Equal(new[] { "Filtres" }, FamilleService.Names(db, trade.Id));
        FamilleService.Set(db, a.Id, "");
        Assert.Equal(new[] { "Filtres" }, FamilleService.Names(db, trade.Id));
        FamilleService.Set(db, b.Id, null);
        Assert.Empty(FamilleService.Names(db, trade.Id));
    }

    [Fact]
    public void FrequencyInDaysDrivesNextDate()
    {
        var factory = new DbContextFactory(TempDb());
        factory.EnsureDatabaseUpToDate("0.0.0");
        using var db = factory.Create();
        db.MaintenanceTasks.Add(new MaintenanceTask { Titre = "Pompes", FrequenceJours = 61, Date = new DateTime(2026, 1, 1) });
        db.SaveChanges();
        var next = PlanningService.Complete(db, db.MaintenanceTasks.Single().Id, "t", DateTime.Now)!;
        Assert.Equal(new DateTime(2026, 3, 3), next.Date);
    }

    [Fact]
    public void TaskKeepsTradeAndRequiredTechnicians()
    {
        var factory = new DbContextFactory(TempDb());
        factory.EnsureDatabaseUpToDate("0.0.0");
        using var db = factory.Create();
        var trade = new Trade { Nom = "CVC Moulins" };
        db.Trades.Add(trade);
        db.SaveChanges();
        db.MaintenanceTasks.Add(new MaintenanceTask { Titre = "Filtres", TradeId = trade.Id, TechniciensRequis = 2, Recurrence = Recurrence.Mensuel });
        db.SaveChanges();
        var next = PlanningService.Complete(db, db.MaintenanceTasks.Single().Id, "test", DateTime.Now)!;
        Assert.Equal(trade.Id, next.TradeId);
        Assert.Equal(2, next.TechniciensRequis);
    }
}
