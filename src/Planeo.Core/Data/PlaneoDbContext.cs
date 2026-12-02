using Planeo.Core.Models;
using Planeo.Core.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Planeo.Core.Data;

public class PlaneoDbContext : DbContext
{
    private readonly DbTarget _target;
    private readonly bool _readOnly;

    // Version du serveur MariaDB/MySQL détectée une fois par serveur (la détection ouvre une connexion).
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, ServerVersion> MySqlVersions = new();

    public PlaneoDbContext(string dbPath, bool readOnly = false) : this(DbTarget.ForFile(dbPath), readOnly) { }

    public PlaneoDbContext(DbTarget target, bool readOnly = false)
    {
        _target = target;
        _readOnly = readOnly;
    }

    public DatabaseProvider Provider => _target.Provider;

    /// <summary>Site affiché (module MultiSite) : toutes les lectures, modifications et suppressions des tables propres à un site sont limitées à ce site (filtre de requête global), et les lignes ajoutées lui sont rattachées. Modifiable à tout moment ; 1 = site principal.</summary>
    public int CurrentSiteId { get; set; } = 1;

    public DbSet<Site> Sites => Set<Site>();
    public DbSet<SharedAsset> SharedAssets => Set<SharedAsset>();
    public DbSet<Technician> Technicians => Set<Technician>();
    public DbSet<MaintenanceTask> MaintenanceTasks => Set<MaintenanceTask>();
    public DbSet<Trade> Trades => Set<Trade>();
    public DbSet<TechnicianTrade> TechnicianTrades => Set<TechnicianTrade>();

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        // Journal SQLite par défaut (DELETE) volontairement conservé : le mode WAL ne fonctionne pas sur
        // un disque réseau. Le délai d'attente couvre les lectures qui tombent pendant une écriture.
        switch (_target.Provider)
        {
            case DatabaseProvider.Sqlite:
                var connectionString = new SqliteConnectionStringBuilder
                {
                    DataSource = _target.FilePath,
                    Mode = _readOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWriteCreate,
                    DefaultTimeout = 30
                }.ToString();
                optionsBuilder.UseSqlite(connectionString);
                break;

            case DatabaseProvider.PostgreSql:
                optionsBuilder.UseNpgsql(_target.Server!.BuildConnectionString());
                break;

            case DatabaseProvider.MariaDb:
                var mysql = _target.Server!.BuildConnectionString();
                optionsBuilder.UseMySql(mysql, MySqlVersions.GetOrAdd(mysql, ServerVersion.AutoDetect));
                break;

            case DatabaseProvider.SqlServer:
                optionsBuilder.UseSqlServer(_target.Server!.BuildConnectionString());
                break;
        }

        // Contexte partagé pour toute la session : sans suivi, chaque requête relit la base et voit donc
        // les modifications enregistrées entre-temps par le poste rédacteur.
        if (_readOnly) optionsBuilder.UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);
        // Serveur : pas de mode lecture seule natif comme SQLite, donc toute écriture est refusée par un intercepteur.
        if (_readOnly && _target.IsServer) optionsBuilder.AddInterceptors(ReadOnlyGuard.Instance);
    }

    // Suivi de la dernière saisie sur serveur (pas de déclencheurs SQLite) : voir DatabaseWriteTracking.
    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        if (_readOnly && _target.IsServer) throw ReadOnlyGuard.Error();

        foreach (var entry in ChangeTracker.Entries<ISiteScoped>())
            if (entry.State == EntityState.Added && entry.Entity.SiteId == 0) entry.Entity.SiteId = CurrentSiteId;

        var changed = Provider != DatabaseProvider.Sqlite && ChangeTracker.HasChanges();
        var result = base.SaveChanges(acceptAllChangesOnSuccess);
        if (changed && result > 0) DatabaseWriteTracking.StampServer(this);
        return result;
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SharedAsset>().HasKey(a => a.Key);

        modelBuilder.Entity<Technician>().Property(t => t.Nom).HasMaxLength(200);
        modelBuilder.Entity<Technician>().Property(t => t.Couleur).HasMaxLength(9);
        modelBuilder.Entity<MaintenanceTask>().Property(t => t.Titre).HasMaxLength(300);
        modelBuilder.Entity<MaintenanceTask>().Property(t => t.Equipement).HasMaxLength(300);
        modelBuilder.Entity<MaintenanceTask>().HasOne(t => t.Technician).WithMany().HasForeignKey(t => t.TechnicianId).OnDelete(DeleteBehavior.SetNull);
        modelBuilder.Entity<MaintenanceTask>().HasIndex(t => t.Date);
        modelBuilder.Entity<Trade>().Property(t => t.Nom).HasMaxLength(200);
        modelBuilder.Entity<MaintenanceTask>().Property(t => t.TypeMp).HasMaxLength(100);
        modelBuilder.Entity<MaintenanceTask>().Property(t => t.Mode).HasMaxLength(100);
        modelBuilder.Entity<MaintenanceTask>().Property(t => t.Prestataire).HasMaxLength(100);
        modelBuilder.Entity<TechnicianTrade>().HasKey(l => new { l.TechnicianId, l.TradeId });
        modelBuilder.Entity<TechnicianTrade>().HasOne<Technician>().WithMany().HasForeignKey(l => l.TechnicianId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<TechnicianTrade>().HasOne<Trade>().WithMany().HasForeignKey(l => l.TradeId).OnDelete(DeleteBehavior.Cascade);

        // MultiSite : chaque table propre à un site est limitée au site courant du contexte.
        foreach (var type in modelBuilder.Model.GetEntityTypes().Select(e => e.ClrType).Where(t => typeof(ISiteScoped).IsAssignableFrom(t)).ToList())
        {
            var e = System.Linq.Expressions.Expression.Parameter(type, "e");
            var filter = System.Linq.Expressions.Expression.Lambda(
                System.Linq.Expressions.Expression.Equal(
                    System.Linq.Expressions.Expression.Property(e, nameof(ISiteScoped.SiteId)),
                    System.Linq.Expressions.Expression.Property(System.Linq.Expressions.Expression.Constant(this), nameof(CurrentSiteId))),
                e);
            modelBuilder.Entity(type).HasQueryFilter(filter);
        }
    }
}

/// <summary>Refuse toute commande d'écriture sur un poste en lecture seule connecté à un serveur de base de données
/// (voir <see cref="ServerWriteLock"/>).</summary>
internal sealed class ReadOnlyGuard : Microsoft.EntityFrameworkCore.Diagnostics.DbCommandInterceptor
{
    public static readonly ReadOnlyGuard Instance = new();

    public static InvalidOperationException Error() =>
        new("Ce poste est en lecture seule : un autre poste a l'accès en écriture à la base. Aucune modification n'a été enregistrée.");

    public override Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> NonQueryExecuting(
        System.Data.Common.DbCommand command, Microsoft.EntityFrameworkCore.Diagnostics.CommandEventData eventData,
        Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result) => throw Error();

    public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> NonQueryExecutingAsync(
        System.Data.Common.DbCommand command, Microsoft.EntityFrameworkCore.Diagnostics.CommandEventData eventData,
        Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result, CancellationToken cancellationToken = default) => throw Error();
}