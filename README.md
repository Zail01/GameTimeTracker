# GameTime Tracker

Application Windows WPF pour suivre localement le temps passé dans les jeux. Version de développement : **V14.0.2**.

## Fonctionnalités

- Détection automatique des jeux installés dans les bibliothèques Steam, Epic Games, GOG, Ubisoft Connect et Xbox détectées.
- Ajout manuel d'un jeu avec sélection de son exécutable `.exe`.
- Renommage, suppression et exclusion persistante de processus.
- Suivi des sessions avec consolidation du temps cumulé à la clôture.
- Sauvegarde locale JSON et récupération des sessions actives au redémarrage.
- Onglet « Jeux suivis » limité aux jeux joués aujourd'hui, avec temps de jeu calculé sur la journée locale et découpage des sessions à minuit.
- Statistiques filtrables, historique des sessions et export CSV.
- Démarrage automatique avec Windows.
- Temps joué total de la journée et nombre de jeux joués aujourd'hui dans l'interface.
- Bouton « ? » en bas à droite pour afficher la version de l'application.
- Vérification des mises à jour GitHub par le lanceur, avant l'ouverture de la fenêtre principale. Les mises à jour sont téléchargées, vérifiées par SHA-256 et installées automatiquement au démarrage.

## Données locales

Les données sont stockées dans `%LOCALAPPDATA%\GameTimeTracker\gametime.json`. Le fichier contient les jeux, leurs cumuls, les sessions, les sessions actives et les processus ignorés. Il ne doit pas être supprimé lors d'une mise à jour. Le journal du lanceur est écrit dans `%LOCALAPPDATA%\GameTimeTracker\updater.log`.

## Lancement et mises à jour

Lancer `GameTimeTracker.exe` ou `GameTimeTracker.Launcher.exe`. L'application redirige les lancements directs vers le lanceur, qui vérifie la dernière release de `Zail01/GameTimeTracker` avant de démarrer la fenêtre. Si GitHub est inaccessible, si aucune release n'est disponible ou si le téléchargement échoue, la version locale est lancée sans modification.

Le lanceur reste séparé de l'exécutable principal afin de pouvoir remplacer celui-ci sans essayer d'écraser un fichier en cours d'utilisation. Les mises à jour utilisent les assets `GameTimeTracker-update.zip` et `GameTimeTracker-update.sha256` publiés dans chaque GitHub Release. Le paquet de mise à jour ne remplace ni le lanceur ni les données utilisateur.

**Important pour la première installation :** la V13.1 ne contient pas encore le lanceur. Il faut installer manuellement une première release contenant les deux exécutables (V14.0.0 ou ultérieure). Les mises à jour suivantes pourront ensuite être automatiques.

## Compilation sous Windows

Lancer depuis PowerShell à la racine du dépôt :

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File ".\build-windows.ps1"
```

Le script installe le SDK .NET 10 dans le profil utilisateur s'il est absent, puis publie l'application et le lanceur autonomes x64 dans le dossier `dist`.

## Publication des releases

Pour publier la première version sans utiliser Git en ligne de commande :

1. Ouvrir l'onglet **Actions** du dépôt.
2. Sélectionner **Build and publish release**, puis **Run workflow**.
3. Choisir la branche `main` et saisir le tag `v14.0.2`.

Le workflow crée le tag et la GitHub Release, compile l'application sur Windows, puis publie :

- un paquet portable contenant l'application, le lanceur et `version.txt` pour l'installation initiale ;
- le paquet `GameTimeTracker-update.zip` pour les mises à jour ;
- son fichier de somme de contrôle `GameTimeTracker-update.sha256`.

Pour les versions suivantes, pousser un tag Git `v*` déclenche automatiquement le même workflow.

## Licence

Ce projet est distribué sous licence MIT. Voir `LICENSE`.
