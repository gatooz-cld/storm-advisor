# Storm Advisor

Mod pour **Against the Storm** (PC). Pendant la partie, il note de **S** (le meilleur) à **E** (le pire) :

- les **piliers** (cornerstones) ;
- les **ordres** (quêtes) ;
- les **plans de bâtiments** ;
- les groupes de **nouveaux venus**.

La lettre se place dans le coin en haut à gauche de chaque choix. Aucun panneau ne s'ouvre tout seul. Le petit chiffre est le rang parmi les choix proposés (1 = le meilleur), et le meilleur a un contour blanc. Les écarts entre choix proposés ensemble sont accentués pour mieux les départager. Le mod affiche seulement : il ne clique jamais et ne change rien à ta partie.

## Installation

1. Installe [r2modman](https://thunderstore.io/package/ebkr/r2modman/) et choisis **Against the Storm**.
2. Dans **Online**, installe **BepInExPack**.
3. Télécharge le zip de la [dernière version](https://github.com/gatooz-cld/storm-advisor/releases/latest).
4. **Settings → Import local mod**, puis choisis `StormAdvisor-x.y.z.zip`.
5. Lance le jeu avec **Start modded**.

Sans r2modman : installe BepInEx 5 dans le dossier du jeu, puis copie `StormAdvisor.dll` dans `BepInEx\plugins`.

## Touches

| Touche | Effet |
| --- | --- |
| F7 | Afficher ou masquer les notes |
| F8 | Ouvrir ou fermer le panneau des raisons, en haut à gauche (fermé par défaut) |
| F10 | Écrire `BepInEx\StormAdvisor-diagnostic-partie.txt` (ou `-carte.txt` hors partie) |

Touches, taille des lettres et mode « tout en haut à gauche » : `BepInEx\config\gatooz.stormadvisor.cfg`.

Tu n'es pas d'accord avec une note ? Ajoute une ligne `Nom = S` dans `BepInEx\config\StormAdvisor-notes-perso.txt`. Le fichier est relu pendant la partie.

## Mises à jour automatiques

À chaque lancement, le mod regarde s'il existe une version plus récente sur GitHub, vérifie son empreinte, l'installe et t'affiche un message. Elle devient active au lancement suivant. Pour désactiver : `Automatique = false` dans `BepInEx\config\gatooz.stormadvisor.cfg`. r2modman peut continuer d'afficher l'ancien numéro de version.

## Ce que le mod regarde dans ta partie

Espèces et besoins, stocks, bâtiments et plans, année, hostilité, impatience, réputation (proche de la victoire, il favorise ce qui rapporte tout de suite), objectifs des quêtes, places de logement, gisements, fertilité annoncée de la carte et terre fertile découverte. Les clairières non découvertes sont ignorées : le mod ne révèle jamais leur contenu. Une information illisible ne change pas la note.

## Avant la partie

- Carte du monde : une lettre sur chaque case où tu peux t'installer (distance jusqu'à la rune la plus proche, lieux spéciaux sur la case et autour, fertilité, difficulté de la région).
- Embarquement : une lettre par caravane et par bonus (utilité comparée au prix en points ; un produit que la région ne fournit pas vaut moins, car le stock ne sert qu'une fois). Entre caravanes, seules les différences comptent, jugées selon la région. Une espèce cachée par « ? » n'est jamais prise en compte.

## Comment les notes sont calculées

Ce sont des conseils, pas des statistiques de victoire.

- **Piliers** : une note de base (deux tier lists de la communauté, complétées par des notes estimées pour les piliers absents de ces listes), corrigée selon tes espèces, ta production, tes bâtiments, l'année, l'hostilité, l'impatience et ce que tu perdrais.
- **Plans** : besoins de tes espèces, ce que tu produis déjà, ingrédients disponibles, étoiles des recettes, spécialités.
- **Ordres** : valeur des récompenses, et faisabilité avec tes stocks et ta production.
- **Nouveaux venus** : nombre, besoins déjà couverts, métiers utiles, produits apportés.


## Limites connues

Le mod est compilé et son moteur est testé sur une imitation du jeu, et il tourne dans le vrai jeu (1.11.5R). Le mod lit le jeu par réflexion : si un nom interne diffère, une note manque, sans planter. Dans ce cas, ouvre la fenêtre de choix concernée, appuie sur F10 et envoie le fichier de diagnostic.

## Développement

```
dotnet run --project tests
dotnet build StormAdvisor.csproj -c Release
python3 tools/pack.py
```

Pour publier : change le numéro de version (`src/Plugin.cs`, `StormAdvisor.csproj`, `manifest.json`) et pousse sur `main`. GitHub teste, compile et crée la Release.

`data/*.tsv` est généré par `tools/gen.py` à partir des énumérations d'[AgainstTheStormAPI](https://github.com/JamesVeug/AgainstTheStormAPI) (jeu 1.9.3R) et des recettes d'[againstthestorm.wiki](https://againstthestorm.wiki). Tier lists : [gameplay.tips](https://gameplay.tips/guides/against-the-storm-cornerstone-tier-list.html), [clashiverse](https://clashiverse.com/against-the-storm-cornerstone-tier-list/).
