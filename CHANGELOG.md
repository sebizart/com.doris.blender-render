# Changelog

## 0.4.4
- Matériaux procéduraux NI (« NI/Hull Procedural », « NI/Crane Procedural ») recréés en nœuds dans Blender, sans bake : peinture et ligne de flottaison, marquages (UV2), usure, rouille, coulures, coulures sous les trous, salissures, relief et normal map de détail (triplanaire, cylindrique ou UV).
- Fonctionne en build : seuls les paramètres du matériau, ses textures et les trous du renderer sont exportés avec le rendu.
- Les textures utilitaires (bruit, masques, détail…) ne sont plus prises pour la couleur de base des shaders inconnus.

## 0.4.3
- Choix de sortie dans la fenêtre : Image, .blend ou les deux. En mode .blend, la scène est préparée et enregistrée sans rendu d'image.
- Le .blend enregistré garde le chemin de l'image comme chemin de sortie.
- « Ouvrir le résultat » ouvre le .blend dans Blender quand seul le .blend est produit.
- L'ancienne case « Conserver le fichier .blend » est reprise automatiquement (cochée → Les deux).

## 0.4.2
- Résolutions standard 16:9 : 720p, 1080p, 1440p et 4K (champ vertical de la caméra conservé), en plus de Vue ×1 et Vue ×2 qui reprennent le cadrage exact de la vue.
- Sélection des objets à exporter calculée sur le cadrage de l'image rendue (plus d'objets manquants sur les bords en 16:9).

## 0.4.1
- Corrigé : les listes déroulantes de la fenêtre Rendu Blender n'affichaient pas leur valeur (libellé trop bas pour la police, masqué par la troncature).
- Flèche des listes recentrée.
- Retrait de fichiers de cache Python publiés par erreur en 0.4.0.

## 0.4.0
- Mer refaite côté Blender : maillage dense autour de la caméra (fin près d'elle, jusqu'à 8 km), houle et clapot superposés, creux réglé sur le vent (hauteur significative d'une mer de vent établie).
- Nouveau shader d'eau : micro-vagues en relief, crêtes plus claires, moutons sur les crêtes hautes et raides selon le vent, rugosité qui augmente au loin.
- Cycles : tessellation adaptative de la surface.
- Vue sous l'eau : la surface vue de dessous garde les vagues.

## 0.3.0
- Coque NI_Hull : couleur de base cuite dans une texture dans l'éditeur, couleur de la face arrière conservée dans Blender.
- Option « Inclure dans les builds release » du Plugin Manager (symbole `DORIS_BLENDER_RENDER_RELEASE`).
- Corrigé : la restauration d'un layout RTE contenant la fenêtre Rendu Blender échouait (fenêtre enregistrée seulement à l'ouverture du menu).
- Publication sur GitHub.

## 0.2.0
- Maillages reconstruits avant l'export : demi-précision, UV à 4 composantes, quads, maillages non lisibles (relus sur la carte graphique), lignes et points ignorés.
- Shaders inconnus traduits vers le Lit du pipeline (couleur, texture, métal, brillance, normal map, émission, transparence) ; Built-in, URP, HDRP et pipeline maison.
- Couleurs de sommets exportées pour les shaders qui les utilisent (Shader Graph et .shader analysés), conversion sRGB vers linéaire si le shader la fait.
- Faces arrière toujours visibles dans Blender (shaders double face).
- Câbles : LineRenderer et TrailRenderer exportés ; textes TextMeshPro ignorés.
- Interface `IRenderGeometryProvider` pour la géométrie dessinée par code (instances fusionnées) ; branchée sur SplineChainGenerator.
- Lumières HDRP en unités physiques, exposition HDRP.
- Battlehub optionnel (symbole `DORIS_BATTLEHUB` posé automatiquement).
- Vue sous l'eau : surface transparente et volume d'eau au brouillard Crest ; réglages Couleurs (Comme Unity / AgX) et Exposition.
- Un dossier de rendus par projet ; activation par le Plugin Manager (`DORIS_BLENDER_RENDER`).

## 0.1.0
- Première version : rendu EEVEE ou Cycles de la vue d'une caméra Unity via Blender en arrière-plan, mer Crest, ciel HDRI, fenêtre Rendu Blender dans le Runtime Editor.
