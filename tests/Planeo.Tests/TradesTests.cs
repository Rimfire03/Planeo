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
