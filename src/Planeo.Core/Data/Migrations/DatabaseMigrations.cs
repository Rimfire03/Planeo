using Microsoft.EntityFrameworkCore;
using Planeo.Core.Services;

namespace Planeo.Core.Data.Migrations;

/// <summary>Étapes de mise à jour du schéma, appliquées par <see cref="Services.DbContextFactory.EnsureDatabaseUpToDate"/>.
/// Règles : ne jamais modifier ni renuméroter une migration publiée, toujours en ajouter une à la fin (SQL brut), et
/// pour chaque migration ajouter l'équivalent portable dans <see cref="ServerMigrations"/> (corps vide si sans effet).
/// La version 1 est le schéma créé directement par EF Core sur une base neuve.</summary>
internal static class DatabaseMigrations
{
    internal static readonly (int Version, string Description, Action<PlaneoDbContext> Apply)[] All =
    {
        (1, "Schéma initial (techniciens, interventions)", _ => { }),
        (2, "Corps de métier (Trades, TechnicianTrades)", CreateTradeTables),
        (3, "Interventions : corps de métier et techniciens requis", AddTaskTradeColumns),
        (4, "Interventions : n° de MP, fréquence et tolérance en jours", AddTaskMpColumns),
        (5, "MP : type, mode et prestataire", AddTaskMpTextColumns),
        (6, "MP : suppression des données mode, prestataire, technicien, tolérance", ClearRemovedMpData),
        (7, "MP : famille", AddTaskFamille),
        (8, "MP : mois de réalisation, fréquences converties en mois", AddTaskMois),
        (9, "MP : durée théorique en heures", AddTaskHeures),
    };

    /// <summary>Mode, prestataire, technicien et tolérance ne sont plus gérés : leurs valeurs sont effacées (les colonnes restent,
    /// vides et ignorées par l'application : les supprimer exigerait de reconstruire la table sur SQLite et de défaire des
    /// contraintes sur les serveurs) et les lignes correspondantes des notes sont retirées.</summary>
    private static void ClearRemovedMpData(PlaneoDbContext db)
    {
        var p = db.Provider;
        foreach (var (col, value) in new[] { ("Mode", "''"), ("Prestataire", "''"), ("ToleranceJours", "0"), ("TechnicianId", "NULL") })
        {
            var exists = p == Services.DatabaseProvider.Sqlite ? SchemaInspector.GetColumns(db, "MaintenanceTasks").Contains(col) : ServerSql.ColumnExists(db, "MaintenanceTasks", col);
            if (exists) db.Database.ExecuteSqlRaw($"UPDATE {ServerSql.Q(p, "MaintenanceTasks")} SET {ServerSql.Q(p, col)} = {value}");
        }

        string[] removed = { "Prestataire", "Technicien", "MP n°" };
        foreach (var t in db.MaintenanceTasks.IgnoreQueryFilters().Where(t => t.Notes != "").ToList())
        {
            var kept = t.Notes.Replace("\r\n", "\n").Split('\n').Where(l => !removed.Any(r => l.StartsWith(r, StringComparison.OrdinalIgnoreCase))).ToList();
            var notes = string.Join("\n", kept).Trim();
            if (notes != t.Notes) t.Notes = notes;
        }
        db.SaveChanges();
    }

    private static void AddTaskHeures(PlaneoDbContext db) =>
        Add(db, "MaintenanceTasks", "HeuresTheoriques", "REAL NULL", "double precision NULL", "double NULL", "float NULL");

    private static void AddTaskMois(PlaneoDbContext db)
    {
        Add(db, "MaintenanceTasks", "Mois", "TEXT NOT NULL DEFAULT ''", "varchar(50) NOT NULL DEFAULT ''", "varchar(50) NOT NULL DEFAULT ''", "nvarchar(50) NOT NULL DEFAULT ''");
        foreach (var trade in db.Trades.IgnoreQueryFilters().Select(t => t.Id).ToList()) MpMonths.ConvertTrade(db, trade, DateTime.Today);
        db.SaveChanges();
    }

    private static void AddTaskFamille(PlaneoDbContext db) =>
        Add(db, "MaintenanceTasks", "Famille", "TEXT NOT NULL DEFAULT ''", "varchar(100) NOT NULL DEFAULT ''", "varchar(100) NOT NULL DEFAULT ''", "nvarchar(100) NOT NULL DEFAULT ''");

    private static void AddTaskMpTextColumns(PlaneoDbContext db)
    {
        foreach (var col in new[] { "TypeMp", "Mode", "Prestataire" })
            Add(db, "MaintenanceTasks", col, "TEXT NOT NULL DEFAULT ''", "varchar(100) NOT NULL DEFAULT ''", "varchar(100) NOT NULL DEFAULT ''", "nvarchar(100) NOT NULL DEFAULT ''");
    }

    private static void AddTaskMpColumns(PlaneoDbContext db)
    {
        Add(db, "MaintenanceTasks", "NumeroMp", "INTEGER NULL", "integer NULL", "int NULL", "int NULL");
        Add(db, "MaintenanceTasks", "FrequenceJours", "INTEGER NOT NULL DEFAULT 0", "integer NOT NULL DEFAULT 0", "int NOT NULL DEFAULT 0", "int NOT NULL DEFAULT 0");
        Add(db, "MaintenanceTasks", "ToleranceJours", "INTEGER NOT NULL DEFAULT 0", "integer NOT NULL DEFAULT 0", "int NOT NULL DEFAULT 0", "int NOT NULL DEFAULT 0");
    }

    private static void AddTaskTradeColumns(PlaneoDbContext db)
    {
        Add(db, "MaintenanceTasks", "TradeId", "INTEGER NULL", "integer NULL", "int NULL", "int NULL");
        Add(db, "MaintenanceTasks", "TechniciensRequis", "INTEGER NOT NULL DEFAULT 1", "integer NOT NULL DEFAULT 1", "int NOT NULL DEFAULT 1", "int NOT NULL DEFAULT 1");
    }

    /// <summary>Crée les deux tables (sans effet si elles existent déjà), portable sur les 4 moteurs.</summary>
    private static void CreateTradeTables(PlaneoDbContext db)
    {
        string[] sql = db.Provider switch
        {
            Services.DatabaseProvider.Sqlite => new[]
            {
                """CREATE TABLE IF NOT EXISTS "Trades" ("Id" INTEGER NOT NULL CONSTRAINT "PK_Trades" PRIMARY KEY AUTOINCREMENT, "SiteId" INTEGER NOT NULL, "Nom" TEXT NOT NULL)""",
                """CREATE TABLE IF NOT EXISTS "TechnicianTrades" ("TechnicianId" INTEGER NOT NULL, "TradeId" INTEGER NOT NULL, CONSTRAINT "PK_TechnicianTrades" PRIMARY KEY ("TechnicianId", "TradeId"), CONSTRAINT "FK_TechnicianTrades_Technicians" FOREIGN KEY ("TechnicianId") REFERENCES "Technicians" ("Id") ON DELETE CASCADE, CONSTRAINT "FK_TechnicianTrades_Trades" FOREIGN KEY ("TradeId") REFERENCES "Trades" ("Id") ON DELETE CASCADE)"""
            },
            Services.DatabaseProvider.PostgreSql => new[]
            {
                """CREATE TABLE IF NOT EXISTS "Trades" ("Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY, "SiteId" integer NOT NULL, "Nom" varchar(200) NOT NULL)""",
                """CREATE TABLE IF NOT EXISTS "TechnicianTrades" ("TechnicianId" integer NOT NULL REFERENCES "Technicians" ("Id") ON DELETE CASCADE, "TradeId" integer NOT NULL REFERENCES "Trades" ("Id") ON DELETE CASCADE, PRIMARY KEY ("TechnicianId", "TradeId"))"""
            },
            Services.DatabaseProvider.SqlServer => new[]
            {
                "IF OBJECT_ID(N'Trades', N'U') IS NULL CREATE TABLE [Trades] ([Id] int IDENTITY(1,1) NOT NULL PRIMARY KEY, [SiteId] int NOT NULL, [Nom] nvarchar(200) NOT NULL)",
                "IF OBJECT_ID(N'TechnicianTrades', N'U') IS NULL CREATE TABLE [TechnicianTrades] ([TechnicianId] int NOT NULL, [TradeId] int NOT NULL, PRIMARY KEY ([TechnicianId], [TradeId]), FOREIGN KEY ([TechnicianId]) REFERENCES [Technicians] ([Id]) ON DELETE CASCADE, FOREIGN KEY ([TradeId]) REFERENCES [Trades] ([Id]) ON DELETE CASCADE)"
            },
            _ => new[]
            {
                "CREATE TABLE IF NOT EXISTS `Trades` (`Id` int NOT NULL AUTO_INCREMENT PRIMARY KEY, `SiteId` int NOT NULL, `Nom` varchar(200) NOT NULL)",
                "CREATE TABLE IF NOT EXISTS `TechnicianTrades` (`TechnicianId` int NOT NULL, `TradeId` int NOT NULL, PRIMARY KEY (`TechnicianId`, `TradeId`), FOREIGN KEY (`TechnicianId`) REFERENCES `Technicians` (`Id`) ON DELETE CASCADE, FOREIGN KEY (`TradeId`) REFERENCES `Trades` (`Id`) ON DELETE CASCADE)"
            }
        };
        foreach (var s in sql) db.Database.ExecuteSqlRaw(s);
    }

    private static void Add(PlaneoDbContext db, string table, string col, string sqlite, string pg, string maria, string mssql)
    {
        var p = db.Provider;
        var exists = p == Services.DatabaseProvider.Sqlite ? SchemaInspector.GetColumns(db, table).Contains(col) : ServerSql.ColumnExists(db, table, col);
        if (exists) return;
        var (type, add) = p switch
        {
            Services.DatabaseProvider.Sqlite => (sqlite, "ADD COLUMN"),
            Services.DatabaseProvider.PostgreSql => (pg, "ADD COLUMN"),
            Services.DatabaseProvider.SqlServer => (mssql, "ADD"),
            _ => (maria, "ADD COLUMN")
        };
        db.Database.ExecuteSqlRaw($"ALTER TABLE {ServerSql.Q(p, table)} {add} {ServerSql.Q(p, col)} {type}");
    }

    /// <summary>Dernière version déjà contenue dans le schéma créé par EF Core sur un serveur.</summary>
    internal const int ServerBaselineVersion = 1;

    internal static readonly (int Version, string Description, Action<PlaneoDbContext> Apply)[] ServerMigrations =
    {
        (2, "Corps de métier (Trades, TechnicianTrades)", CreateTradeTables),
        (3, "Interventions : corps de métier et techniciens requis", AddTaskTradeColumns),
        (4, "Interventions : n° de MP, fréquence et tolérance en jours", AddTaskMpColumns),
        (5, "MP : type, mode et prestataire", AddTaskMpTextColumns),
        (6, "MP : suppression des données mode, prestataire, technicien, tolérance", ClearRemovedMpData),
        (7, "MP : famille", AddTaskFamille),
        (8, "MP : mois de réalisation, fréquences converties en mois", AddTaskMois),
        (9, "MP : durée théorique en heures", AddTaskHeures),
    };

    internal static IReadOnlyList<(int Version, string Description, Action<PlaneoDbContext> Apply)> ServerPlan(int fromVersion)
    {
        var plan = new List<(int Version, string Description, Action<PlaneoDbContext> Apply)>();
        foreach (var m in All.Where(m => m.Version > Math.Max(fromVersion, ServerBaselineVersion)))
        {
            var server = ServerMigrations.Where(s => s.Version == m.Version).ToList();
            if (server.Count == 0)
                throw new InvalidOperationException(
                    $"Mise à jour de base v{m.Version} ({m.Description}) sans équivalent pour les serveurs (DatabaseMigrations.ServerMigrations).");
            plan.Add(server[0]);
        }
        return plan;
    }
}
