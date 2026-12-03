namespace Planeo.Core.Models;

/// <summary>Récurrence d'une intervention de maintenance préventive (null = intervention ponctuelle).</summary>
public enum Recurrence { Hebdo = 0, Mensuel = 1, Trimestriel = 2, Semestriel = 3, Annuel = 4 }

/// <summary>Technicien de maintenance auquel des interventions sont affectées.</summary>
public class Technician : ISiteScoped
{
    public int Id { get; set; }
    public int SiteId { get; set; }
    public string Nom { get; set; } = string.Empty;

    /// <summary>Couleur d'affichage au format #RRGGBB.</summary>
    public string Couleur { get; set; } = "#2563EB";

    /// <summary>Technicien inactif : n'est plus proposé pour de nouvelles interventions, l'historique est conservé.</summary>
    public bool Inactif { get; set; }
    public int Ordre { get; set; }
}

/// <summary>Corps de métier (électricité, plomberie, CVC...) : un technicien peut en avoir plusieurs.</summary>
public class Trade : ISiteScoped
{
    public int Id { get; set; }
    public int SiteId { get; set; }
    public string Nom { get; set; } = string.Empty;

    /// <summary>Corps de métier lié (par paires, dans les deux sens) : leurs familles sont partagées et leur équilibrage est global.</summary>
    public int? LinkedTradeId { get; set; }
}

/// <summary>Lien technicien ↔ corps de métier (relation plusieurs-à-plusieurs).</summary>
public class TechnicianTrade
{
    public int TechnicianId { get; set; }
    public int TradeId { get; set; }
}

/// <summary>Intervention de maintenance planifiée à une date. Quand une intervention
/// récurrente est terminée, la suivante est créée automatiquement (voir <see cref="Services.PlanningService.Complete"/>).</summary>
public class MaintenanceTask : ISiteScoped
{
    public int Id { get; set; }
    public int SiteId { get; set; }
    public string Titre { get; set; } = string.Empty;

    /// <summary>Équipement ou local concerné (texte libre).</summary>
    public string Equipement { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;
    /// <summary>Corps de métier de l'intervention (null = aucun). Simple identifiant : la suppression d'un corps de métier
    /// remet ce champ à null côté application (voir TradesViewModel).</summary>
    public int? TradeId { get; set; }

    /// <summary>N° de la maintenance préventive dans l'ancienne GMAO (import), sert à ne pas importer deux fois la même.</summary>
    public int? NumeroMp { get; set; }

    /// <summary>Type de MP (Preventive, Contrôle, Tâches récurrentes…).</summary>
    public string TypeMp { get; set; } = string.Empty;

    /// <summary>Mois de réalisation imposés, format "/1/4/7/10/" (vide = non imposé), comme la périodicité des filtres.</summary>
    public string Mois { get; set; } = string.Empty;

    /// <summary>Récurrence en jours (0 = aucune ; si &gt; 0, elle remplace <see cref="Recurrence"/> pour la reconduction).</summary>
    public int FrequenceJours { get; set; }

    /// <summary>Famille de la MP (texte libre, vide = aucune). Il n'y a pas de table : une famille n'existe que tant qu'au moins
    /// une MP du corps de métier la porte, donc elle disparaît d'elle-même avec sa dernière MP.</summary>
    public string Famille { get; set; } = string.Empty;

    /// <summary>MP hors planification automatique (liée aux horaires de travail des techniciens, équilibrage impossible) : à la
    /// génération, le technicien de chaque passage est saisi à la main (voir PlanningGenerator.ManualSlots).</summary>
    public bool PlanificationManuelle { get; set; }

    /// <summary>Durée théorique de réalisation, en heures (null = non renseignée).</summary>
    public double? HeuresTheoriques { get; set; }

    /// <summary>Nombre de techniciens nécessaires pour réaliser l'intervention.</summary>
    public int TechniciensRequis { get; set; } = 1;

    /// <summary>Jour prévu de l'intervention.</summary>
    public DateTime Date { get; set; } = DateTime.Today;

    /// <summary>Durée estimée, en minutes (sert à la charge par technicien).</summary>
    public int DureeMinutes { get; set; } = 60;
    public Recurrence? Recurrence { get; set; }
    public bool Done { get; set; }
    public DateTime? CompletedAt { get; set; }
    public string CompletedBy { get; set; } = string.Empty;
}

/// <summary>Une ligne du planning de charge : un technicien pour une MP, un mois d'une année (<see cref="Slot"/> : rang du
/// technicien quand la MP en demande plusieurs). Pas de clé étrangère vers le technicien : si le technicien disparaît, la ligne
/// reste et sera reprise par la génération suivante (voir PlanningGenerator).</summary>
public class PlanningAssignment : ISiteScoped
{
    public int Id { get; set; }
    public int SiteId { get; set; }
    public int TaskId { get; set; }
    public int Year { get; set; }
    public int Month { get; set; }
    public int Slot { get; set; }
    public int TechnicianId { get; set; }
}
