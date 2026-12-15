# GlassDock

Une barre d'applications en verre pour Windows 11 : flou réglable derrière la barre, dossiers, aperçus des fenêtres, icônes masquées, remplacement de la barre des tâches.

## Installer

Lancer `GlassDock-Setup.exe`. GlassDock s'installe pour l'utilisateur courant (aucun droit administrateur demandé), démarre avec Windows et apparaît dans les applications installées (Paramètres et Panneau de configuration), d'où il se désinstalle.

## Compiler

Il faut le SDK .NET 10 sur Windows 11.

```
dotnet publish -c Release -p:PublishProfile=Standalone
```

Le programme complet (un seul fichier) est créé dans `dist\standalone\GlassDock.exe`. Renommé en `GlassDock-Setup.exe`, ce même fichier sert de programme d'installation.

## Organisation du code

- Racine : le cœur (démarrage, fenêtre principale, réglages, verre, installation).
- `Fonction\` : une fonction du dock par fichier (aperçus, dossiers, flou, menus, icônes masquées…).
- `Fonctions.cs` : le gestionnaire. Si une fonction plante, il relance seulement celle-là et note tout dans `fonctions.log`.
- `Admin\` : le petit assistant qui permet de réduire, restaurer et fermer les fenêtres des applications administrateur. `Admin\build.cmd` le recompile vers `Assets\GlassDockAdmin.exe`.

Les réglages et journaux de l'utilisateur sont dans `%LOCALAPPDATA%\GlassDock`.
