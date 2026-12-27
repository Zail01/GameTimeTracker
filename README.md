# GameTime Tracker

Application Windows WPF pour suivre localement le temps passé dans les jeux. Version source importée : **V13.1**.

## Fonctionnalités

- Détection automatique des jeux installés dans les bibliothèques Steam, Epic Games, GOG, Ubisoft Connect et Xbox détectées.
- Ajout manuel d'un jeu avec sélection de son exécutable `.exe`.
- Renommage, suppression et exclusion persistante de processus.
- Suivi des sessions avec consolidation du temps cumulé à la clôture.
- Sauvegarde locale JSON et récupération des sessions actives au redémarrage.
- Onglet « Jeux suivis » limité aux jeux joués aujourd'hui, avec temps de jeu calculé sur la journée locale et découpage des sessions à minuit.
- Statistiques filtrables, historique des sessions et export CSV.
- Récapitulatif annuel avec classements, série de jours joués et graphique quotidien.
- Démarrage automatique avec Windows, configurable depuis l'application.

## Données locales

Les données sont stockées dans `%LOCALAPPDATA%\\GameTimeTracker\\gametime.json`. Le fichier contient les jeux, leurs cumuls, les sessions, les sessions actives et les processus ignorés. Il ne doit pas être supprimé lors d'une mise à jour.

## Compilation sous Windows

Lancer depuis PowerShell à la racine du dépôt :

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File ".\\build-windows.ps1"
```

Le script installe le SDK .NET 10 dans le profil utilisateur s'il est absent, puis publie une application autonome x64 dans le dossier `dist`.

## Licence

Ce projet est distribué sous licence MIT. Voir `LICENSE`.

## État de la mise à jour automatique

La base V13.1 ne contient pas encore le système d'auto-mise à jour. Celui-ci est prévu pour une version ultérieure et devra vérifier les releases GitHub au démarrage, télécharger et vérifier le paquet, appliquer la mise à jour via un processus auxiliaire, puis relancer l'application. En cas d'échec réseau ou d'installation, la version existante devra rester utilisable.
