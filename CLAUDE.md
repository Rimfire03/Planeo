# Consignes pour Claude

## Git

- Toujours committer et pousser directement sur la branche `main` (consigne permanente du propriétaire). Pas de branche de
  travail ni de pull request sauf demande explicite. Avant de modifier : synchroniser avec `main` (fast-forward uniquement).

## Projet

Planeo : planning de maintenance par technicien (WPF .NET 8, EF Core, SQLite ou serveur). Même socle que RelevPro
(licence TomLine.Licensing, multisite, sauvegardes, accès en écriture, mises à jour, thème TomLine.UI.Wpf). Domaine dans
`src/Planeo.Core/Models/Maintenance.cs` (Technician, MaintenanceTask), règles dans `PlanningService`, notifications dans
`NotificationService`. Schéma : `DatabaseMigrations` (v1 = schéma EF Core ; toute évolution = nouvelle migration + équivalent serveur).
Produit de licence : slug `planeo` (à créer côté serveur de licences).

## Release

Voir `tools\Release.ps1` (incrémenter `<Version>` dans `Planeo.csproj`, committer, pousser, puis lancer le script). L'exe
publié doit être signé avec le certificat global « TomLine prod&co » (`tools\Sign-Release.ps1`), jamais de .pfx commité.
