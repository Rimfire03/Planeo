# Planeo

![.NET 8](https://img.shields.io/badge/.NET-8-512BD4?logo=dotnet&logoColor=white) ![WPF](https://img.shields.io/badge/UI-WPF-5C2D91) ![Windows](https://img.shields.io/badge/Windows-10%2F11-0078D6?logo=windows&logoColor=white)

Application Windows de planification de la maintenance par technicien.

- Techniciens (nom, couleur, actif/inactif) et interventions planifiées par semaine, avec durée estimée et charge par technicien.
- Interventions récurrentes (hebdomadaire à annuelle) : la suivante est créée à la clôture de la précédente.
- Centre de notifications : interventions en retard et du jour.
- Socle commun avec RelevPro : base SQLite ou serveur (PostgreSQL, MariaDB, SQL Server), multisite, licence, sauvegardes, accès en écriture, mises à jour.
- Thème, licence, notifications et version via les paquets TomLine-core (`TomLine.UI.Wpf`, `TomLine.Notifications`, `TomLine.Licensing`, `TomLine.AppInfo`).

Génération : voir tools/Build-Quiet.ps1 (variable TOMLINE_NUGET_TOKEN requise pour les paquets TomLine.*).
