# Doris Blender Render

Rendu EEVEE ou Cycles de la vue d'une caméra Unity, calculé par Blender lancé en arrière-plan (sans interface).

```
Unity (thread principal)              Unity (thread de fond)      Blender -b (processus séparé)
────────────────────────────          ──────────────────────      ────────────────────────────────────
objets visibles (frustum, LOD0,   →   scene.glb (glTFast :     →  import glTF (Principled BSDF)
skinned, terrains en maillage)        maillages, matériaux,       caméra, soleil, lampes
caméra, lumières, état de mer     →   textures) + job.json        ciel HDRI, mer (océan Blender)
ciel capturé en cubemap           →   sky.exr                     EEVEE ou Cycles → PNG / EXR et/ou .blend
```

## Installation dans un autre projet

1. Copier le dossier `Packages/com.doris.blender-render` dans le dossier `Packages/` du projet cible (package embarqué). glTFast 6.15.1 est installé automatiquement comme dépendance.
2. Installer **Blender 4.2 LTS ou plus récent** sur chaque poste (testé avec 5.3). Il est détecté automatiquement dans `Program Files\Blender Foundation`, via la variable `BLENDER_PATH` ou le `PATH`. Sinon, indiquer le chemin dans la fenêtre.
3. Projets Battlehub Runtime Editor : la fenêtre apparaît dans le menu **Window > Rendu Blender**, sans rien ajouter à la scène.

Le package contient deux assemblies :

| Assembly | Rôle | Dépendances |
|---|---|---|
| `Doris.BlenderRender` | Collecte, export glTF, lancement de Blender, réglages | glTFast, Crest (facultatif) |
| `Doris.BlenderRender.RTE` | Fenêtre Battlehub construite par code | Battlehub.RTEditor, TextMeshPro, uGUI |

Projet sans Battlehub : supprimer le dossier `RTE/` et appeler l'API directement.

```csharp
var renderer = new BlenderRenderer();
var settings = BlenderRenderSettings.Load();
var result = await renderer.RenderAsync(Camera.main, settings);
if (!result.success) Debug.LogError(result.error);
```

`renderer.Progress` (0 à 1) et `renderer.Status` peuvent être lus à chaque frame pendant le rendu. `renderer.Cancel()` arrête Blender.

## Mer

* Avec **Crest 5** dans le projet (détecté automatiquement par `versionDefines`), le niveau de la mer, la vitesse et la direction du vent sont lus sur `WaterRenderer.Instance`. Les maillages de Crest sont exclus de l'export.
* Côté Blender, la mer est recréée par le plugin (les vagues de Crest ne sont pas transférées) :
  * maillage polaire centré sous la caméra, de plus en plus dense en s'approchant d'elle, jusqu'à 8 km, puis un plan jusqu'à l'horizon ;
  * deux modificateurs **Ocean** en déplacement : la houle (tuile d'au moins `oceanPatchSize` m, agrandie avec le vent) et un clapot court de 60 m ; leur hauteur est mesurée puis réglée sur le creux attendu pour le vent ;
  * shader d'eau : micro-vagues en relief qui s'estompent au loin, crêtes plus claires, moutons sur les crêtes hautes et raides dont la surface suit le vent ;
  * en Cycles, tessellation adaptative de la surface.
* Caméra sous le niveau de la mer : la surface devient transparente (réfraction) et un volume d'eau est ajouté sous la surface. Son absorption (`_Crest_Absorption`, en m⁻¹) et sa diffusion (`_Crest_Scattering`) sont lues sur le matériau de surface Crest, sinon `defaultAbsorption` / `defaultScattering`. Densité de diffusion : `underwaterScatterDensity`.
* La surface de la mer ne projette pas d'ombre : le soleil éclaire le fond, atténué par le volume d'eau.
* Autre système d'eau : implémenter `ISeaStateProvider` et l'enregistrer avec `SeaStateProviders.Register(...)`.

## Réglages (`BlenderRenderSettings`)

Les réglages sont enregistrés dans les PlayerPrefs (`Doris.BlenderRender.Settings`).

| Réglage | Rôle |
|---|---|
| `engine`, `quality` | EEVEE (16 / 64 / 256 échantillons) ou Cycles (32 / 128 / 512), débruitage OIDN |
| `resolution` | Vue ×1 / Vue ×2 : cadrage exact de la vue (taille de la vue ou double) ; 720p, 1080p, 1440p, 4K : formats 16:9, champ vertical de la caméra conservé |
| `sea`, `sky`, `format`, `output`, `outputFolder` | Voir la fenêtre ; `output` : `Image`, `Blend` ou `Both` |
| `sunStrengthFactor` (π), `pointPowerFactor` (4π²) | Conversion des intensités Unity vers Blender (W/m² pour le soleil, W pour les lampes) |
| `skyStrength`, `skyRotationDeg` | Intensité et rotation du ciel HDRI dans Blender |
| `terrainMaxResolution` | Résolution maximale des terrains convertis en maillage (257 par défaut) |
| `viewTransform` | Transformation de couleur Blender (`AgX` par défaut, `Standard` pour coller à Unity sans tone mapping) |
| `keepTempFiles` | Conserve `scene.glb`, `job.json`, `sky.exr` dans `Application.temporaryCachePath/BlenderRender` |

## Matériaux et éclairage

* Les couleurs, valeurs et textures posées par `MaterialPropertyBlock` (par objet ou par sous-maillage) sont appliquées sur des copies temporaires des matériaux avant l'export.
* L'éclairage ambiant d'Unity (`RenderSettings.ambientProbe`) éclaire la scène dans Blender quand le ciel n'est pas capturé ; le fond vu par la caméra garde la couleur de fond de la caméra.

## Builds

* Plugin de test : compilé dans l'éditeur et les builds Development. Pour l'inclure dans un build release, cocher « Inclure dans les builds release » dans **Doris > Plugin Manager** (symbole `DORIS_BLENDER_RENDER_RELEASE`).
* Les shaders d'export de glTFast sont inclus dans les builds par `Resources/DorisBlenderRender/glTFExportShaders.shadervariants`.
* Le script Blender est embarqué comme TextAsset (`Resources/DorisBlenderRender/unity_render.py.txt`) et écrit dans le dossier temporaire à chaque rendu.

## Limites

* Matériaux : URP Lit est converti fidèlement (couleur, métal, rugosité, normal map, émission, transparence). Les shaders procéduraux NI (« NI/Hull Procedural », « NI/Crane Procedural ») sont recréés en nœuds dans Blender, en éditeur comme en build. Les autres shaders Shader Graph ou personnalisés sont approximés par glTFast.
* Terrains : convertis en maillage avec la première couche de texture seulement.
* Non exportés : particules, lignes, décalques, objets en static batching (avertissement dans la console), déformations faites sur GPU.
* Blender doit être installé sur la machine ; il est lancé comme programme séparé (licence GPL non transmise au projet).

Test du script sans Unity :

```
blender -b --factory-startup -P unity_render.py -- job.json
```
