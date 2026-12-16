# Toggle Screensaver

Petite application WPF (.NET 8, Windows) pour activer/désactiver la mise en veille
de l'écran et du système en un clic.

![Marmotte endormie](sleep.png)

## Télécharger

[**⬇ Télécharger l'installeur (ToggleScreensaver-win-Setup.exe)**](https://github.com/Maf38/toggle-screensaver/releases/latest/download/ToggleScreensaver-win-Setup.exe)

Installeur [Velopack](https://velopack.io) pour Windows (x64) : installation par utilisateur
dans `%LocalAppData%\ToggleScreensaver`, sans droits administrateur ni .NET à installer,
avec raccourcis Bureau et menu Démarrer.
L'application **se met à jour toute seule** : elle vérifie les releases GitHub au lancement puis
toutes les 4 h, télécharge la nouvelle version en arrière-plan et l'installe à la fermeture
(ou tout de suite via Paramètres → Mises à jour). La désinstallation (Paramètres Windows)
retire aussi l'entrée de lancement automatique.

## Fonctionnement

L'application appelle l'API Win32 [`SetThreadExecutionState`](https://learn.microsoft.com/windows/win32/api/winbase/nf-winbase-setthreadexecutionstate) :

- **Veille désactivée** : `ES_CONTINUOUS | ES_DISPLAY_REQUIRED | ES_SYSTEM_REQUIRED`
  empêche l'écran de s'éteindre et la machine de se mettre en veille tant que
  l'application reste ouverte.
- **Veille activée (normal)** : `ES_CONTINUOUS` rétablit le comportement par défaut
  de Windows.

L'état normal est systématiquement rétabli à la fermeture de l'application.

## Paramètres

L'onglet **Paramètres** enregistre chaque changement immédiatement.

| Option | Description |
| --- | --- |
| Lancer avec Windows | Démarre l'application à l'ouverture de session (clé `Run` de l'utilisateur). Démarrée ainsi, elle reste dans la zone de notification si cette option est active, sinon elle est réduite dans la barre des tâches. |
| Veille désactivée par défaut au lancement | État initial de l'application (activé par défaut). |
| Zone de notification | L'application vit dans la zone de notification : plus de bouton dans la barre des tâches, fermer ou réduire la fenêtre la masque. Menu clic droit : basculer, ouvrir, quitter ; double-clic : ouvrir. |
| Plage horaire | Réactive la veille automatiquement sur une plage (21:30 → 05:30 par défaut, peut passer minuit, pas de 5 min). À la fin de la plage, l'état par défaut est rétabli. Un basculement manuel pendant la plage reste valable jusqu'à la prochaine borne. |
| Extinction automatique des écrans | Éteint les écrans cochés chaque jour à l'heure choisie (22:00 par défaut, décochée au départ). Se déclenche au franchissement de l'heure : lancer l'application après l'heure, ou reprendre après une veille du PC, n'éteint rien. |
| Mettre le PC en veille si Windows ne le fait pas | Activé par défaut. Contournement : après une extinction des écrans faite par l'application, Windows ne met parfois plus le PC en veille de lui-même. Si la veille est autorisée, que personne n'a touché au PC et que le délai de veille de Windows est dépassé d'une minute, l'application déclenche la veille (`SetSuspendState`), sauf flux audio actif. Les autres blocages (téléchargement, analyse de disque…) ne sont pas visibles sans droits administrateur et sont ignorés : décocher l'option si une tâche de fond doit continuer. Décisions journalisées dans `%APPDATA%\ToggleScreensaver\sleep-assist.log` ; explication complète dans l'infobulle (i) des Paramètres. |
| Compte à rebours avant extinction | Activé par défaut, 5 s (1 à 30 s), couleur bleu électrique (sélecteur de couleur Windows). Voir « Éteindre les écrans ». Décoché : extinction immédiate, comme avant. |
| Raccourcis clavier globaux | Deux raccourcis, utilisables depuis n'importe où : basculer la veille (`Ctrl + Alt + S` par défaut) et éteindre les écrans (`Maj + F8` par défaut). Un message s'affiche si une combinaison est déjà prise. |

L'onglet **Principal** ne contient que l'essentiel : le bouton de bascule et la case
« Veille automatique de 21h30 à 05h30 » (la même que la plage horaire ci-dessus). Case décochée,
le bouton pilote la veille toute la journée ; cochée, la veille est réactivée automatiquement
sur la plage. Cocher ou décocher la case ne modifie jamais l'état courant (hors entrée dans la plage).

## Éteindre les écrans

**Éteindre les écrans** éteint les écrans **sans mettre le PC en veille** : les tâches de fond
continuent. Déclenchable de quatre façons : le bouton de l'onglet Principal, le menu de l'icône de
notification, le menu du clic droit sur le bouton de la barre des tâches (jump list) et le raccourci
`Maj + F8`. Ce n'est pas une bascule : l'application attend que touches et boutons de souris soient
relâchés (3 s au plus), puis 0,5 s, car le moindre mouvement, clic ou relâchement de touche rallume
les écrans. Ils se rallument ensuite au moindre mouvement de souris ou touche.

- **Tous les écrans cochés** (par défaut) : commande Windows standard `SC_MONITORPOWER`, fiable partout.
- **Une partie seulement** (sous le bouton, une case par écran ; un écran branché plus tard est coché par défaut) :
  commande DDC/CI (code VCP `0xD6`) envoyée écran par écran. Windows ignore alors que l'écran est
  éteint : l'application le rallume elle-même à la prochaine activité clavier/souris, ou à sa fermeture.
  Tous les moniteurs ne supportent pas DDC/CI (à activer dans le menu OSD de l'écran) ; sinon, un message l'indique.
- L'extinction peut aussi être programmée chaque jour à une heure donnée (Paramètres).
- **Compte à rebours** (désactivable dans les Paramètres) : avant d'éteindre, un gros décompte
  translucide (5, 4, 3, 2, 1, 0 par défaut) s'affiche sur chaque écran visé, quel que soit le déclencheur
  (bouton, raccourci, jump list ou heure programmée). **Un clic dessus annule l'extinction**, de même que
  relancer l'extinction (raccourci, menu) pendant le décompte. Durée et couleur se règlent dans les Paramètres.

L'icône de la fenêtre et de la zone de notification change avec l'état : croissant de lune
quand la veille est activée, écran avec un soleil quand elle est désactivée (écran toujours allumé).

Les réglages sont stockés en JSON dans `%APPDATA%\ToggleScreensaver\settings.json`
(un simple fichier suffit pour une poignée d'options ; SQLite serait disproportionné).
Une seule instance tourne à la fois : relancer l'exécutable ramène la fenêtre au premier plan.

## Workflow Git

Git flow classique : `main` (versions livrées) et `develop` (intégration) sont protégées —
pull request obligatoire, check CI `build` requis (plus `check-tag` pour `main`), pas de
force-push ni de suppression. Le travail se fait dans des branches `feature/*` créées depuis
`develop` et fusionnées par PR ; les corrections urgentes passent par `hotfix/*` depuis `main`.

## Prérequis

- Windows
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)

## Compilation et exécution

```bash
dotnet run
```

Lancée depuis les sources, l'application fonctionne normalement mais sans mises à jour
automatiques (réservées à une installation via l'installeur).

## Publier une version

1. Sur `develop`, poser un tag de version et le pousser : `git tag v1.1.0 && git push origin v1.1.0`.
   Le workflow [`release.yml`](.github/workflows/release.yml) compile, empaquette avec Velopack
   (`vpk pack`) et crée la release GitHub (installeur + paquets de mise à jour + notes générées).
2. Ouvrir une PR `develop` → `main`. Le check `check-tag` refuse la fusion si le commit n'a pas
   de tag `vX.Y.Z` ; le check `build` compile le projet.
3. Les installations existantes récupèrent la nouvelle version automatiquement.

## Structure

| Fichier | Rôle |
| --- | --- |
| `MainWindow.xaml(.cs)` | Interface : onglets Principal et Paramètres |
| `App.xaml.cs` | Démarrage, instance unique, application des réglages |
| `SleepController.cs` | Appel P/Invoke `SetThreadExecutionState` et état courant |
| `SleepScheduler.cs` | Plage horaire de veille automatique |
| `ScreenController.cs` / `ScreenOffScheduler.cs` | Extinction des écrans (tous ou certains) et son heure programmée |
| `SleepAssist.cs` / `AudioActivity.cs` | Veille forcée après une extinction des écrans par l'appli (contournement) et détection des flux audio actifs |
| `CountdownWindow.xaml(.cs)` | Voile de compte à rebours sur un écran (un clic = annulation) |
| `AppSettings.cs` | Réglages et persistance JSON |
| `TrayService.cs` / `IconFactory.cs` | Zone de notification et icônes lune/soleil |
| `HotkeyManager.cs` | Raccourci clavier global |
| `StartupRegistration.cs` | Lancement avec Windows |
| `UpdateService.cs` | Mises à jour automatiques (Velopack + releases GitHub) |
| `sleep.png` / `sleep.ico` | Illustration et icône |
