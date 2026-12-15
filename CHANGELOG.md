# Changelog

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
