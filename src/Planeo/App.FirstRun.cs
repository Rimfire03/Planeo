using Planeo.Core.Models;
using Planeo.Views.Dialogs;

namespace Planeo;

public partial class App
{
    /// <summary>Choix de l'assistant de première configuration, appliqués une fois la base créée et le site choisi.</summary>
    private static FirstRunResult? PendingFirstRun { get; set; }

    /// <summary>Nom du premier site (la base neuve contient un site par défaut). À appeler avant le choix du site.</summary>
    private static void ApplyFirstRunSite()
    {
        if (PendingFirstRun is null) return;
        var site = Db.Sites.OrderBy(s => s.Id).FirstOrDefault();
        if (site is null) return;
        site.Nom = PendingFirstRun.SiteName;
        Db.SaveChanges();
    }

    /// <summary>Crée une seule fois les deux premiers corps de métier (base vide de corps de métier, poste en écriture).</summary>
    private static void SeedTrades()
    {
        if (Settings.TradesSeeded || IsReadOnly) return;
        if (!Db.Trades.Any())
        {
            Db.Trades.AddRange(new Trade { Nom = "CVC Moulins" }, new Trade { Nom = "CVC Yzeure" });
            Db.SaveChanges();
        }
        Settings.TradesSeeded = true;
        Settings.Save();
    }

    /// <summary>Premier technicien demandé par l'assistant (le site courant est déjà choisi).</summary>
    private static void ApplyFirstRunTechnician()
    {
        var r = PendingFirstRun;
        PendingFirstRun = null;
        if (r is null || r.TechnicianName.Length == 0) return;
        Db.Technicians.Add(new Technician { Nom = r.TechnicianName });
        Db.SaveChanges();
    }
}
