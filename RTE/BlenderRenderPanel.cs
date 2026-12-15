using System;
using System.Collections.Generic;
using System.IO;
using Battlehub.RTCommon;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Doris.BlenderRender.RTE
{
    public class BlenderRenderPanel : MonoBehaviour
    {
        const string LastDurationKey = "Doris.BlenderRender.LastDuration.";

        BlenderRenderSettings _s;
        readonly BlenderRenderer _renderer = new BlenderRenderer();
        readonly List<Camera> _cameras = new List<Camera>();
        IRTE _rte;
        RuntimeWindow _lastSceneWindow;
        string _blenderExe;
        string _lastOutput;

        Segmented _engine;
        Segmented _quality;
        Segmented _output;
        TMP_Text _startLabel;
        TMP_Text _openLabel;
        TMP_Text _engineHint;
        TMP_Text _qualityHint;
        TMP_Dropdown _resolution;
        TMP_Dropdown _camera;
        TMP_Dropdown _sea;
        TMP_Text _seaHint;
        TMP_Dropdown _sky;
        TMP_Dropdown _format;
        TMP_Dropdown _look;
        TMP_Dropdown _exposure;
        static readonly float[] ExposureSteps = { -1f, 0f, 1f, 2f, 3f };
        TMP_InputField _folder;
        TMP_Text _blenderStatus;
        TMP_Text _duration;
        GameObject _blenderPathRow;
        TMP_InputField _blenderPath;
        GameObject _idleGroup;
        GameObject _runGroup;
        GameObject _resultGroup;
        TMP_Text _progressText;
        TMP_Text _percentText;
        RectTransform _progressFill;
        TMP_Text _resultText;
        Button _openImage;

        void Awake()
        {
            _s = BlenderRenderSettings.Load();
            _rte = IOC.Resolve<IRTE>();
            Build();
        }

        void OnEnable()
        {
            if (_engine == null)
                return;
            RefreshCameras();
            RefreshBlender();
            RefreshHints();
            RefreshOutput();
        }

        void OnDestroy()
        {
            _renderer.Cancel();
            _s?.Save();
        }

        void Update()
        {
            var active = _rte?.ActiveWindow;
            if (active != null && active.WindowType == RuntimeWindowType.Scene)
                _lastSceneWindow = active;

            if (_renderer.IsBusy)
            {
                float p = _renderer.Progress;
                _progressFill.anchorMax = new Vector2(p, 1f);
                _percentText.text = $"{Mathf.RoundToInt(p * 100f)} %";
                _progressText.text = _renderer.Status;
            }
        }

        void Build()
        {
            var root = (RectTransform)transform;
            UiKit.Stretch(root);
            var bgRt = UiKit.Create("Background", root);
            UiKit.Stretch(bgRt);
            var bg = bgRt.gameObject.AddComponent<Image>();
            bg.color = UiKit.Background;

            var viewport = UiKit.Create("Viewport", root);
            UiKit.Stretch(viewport);
            viewport.gameObject.AddComponent<RectMask2D>();
            var content = UiKit.Column(viewport, "Content", 0, 0f);
            var contentRt = (RectTransform)content.transform;
            contentRt.anchorMin = new Vector2(0f, 1f);
            contentRt.anchorMax = new Vector2(1f, 1f);
            contentRt.pivot = new Vector2(0.5f, 1f);
            contentRt.offsetMin = Vector2.zero;
            contentRt.offsetMax = Vector2.zero;
            content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            if (!TryGetComponent<ScrollRect>(out var scroll))
                scroll = gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport;
            scroll.content = contentRt;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 25f;

            var c = content.transform;

            var sec = Section(c);
            UiKit.Label(sec, "Moteur", UiKit.SmallFont, UiKit.Muted);
            _engine = new Segmented(sec, new[] { "EEVEE", "Cycles" }, (int)_s.engine, i =>
            {
                _s.engine = (RenderEngine)i;
                RefreshHints();
            });
            _engineHint = Hint(sec);

            sec = Section(c);
            UiKit.Label(sec, "Qualité", UiKit.SmallFont, UiKit.Muted);
            _quality = new Segmented(sec, new[] { "Aperçu", "Standard", "Final" }, (int)_s.quality, i =>
            {
                _s.quality = (RenderQuality)i;
                RefreshHints();
            });
            _qualityHint = Hint(sec);

            sec = Section(c);
            _resolution = UiKit.Dropdown(FieldRow(sec, "Résolution"), new[] { "" }, 0, i => _s.resolution = BlenderRenderSettings.ResolutionOrder[i]);
            _camera = UiKit.Dropdown(FieldRow(sec, "Caméra"), new[] { "Vue active" }, 0, _ => RefreshResolutionLabels());

            sec = Section(c);
            _sea = UiKit.Dropdown(FieldRow(sec, "Mer"), new[] { "Océan (état de mer actuel)", "Plan calme", "Aucune" }, (int)_s.sea, i =>
            {
                _s.sea = (SeaMode)i;
                RefreshHints();
            });
            _seaHint = Hint(sec);
            _sky = UiKit.Dropdown(FieldRow(sec, "Ciel"), new[] { "Ciel de la scène (HDRI)", "Couleur unie" }, (int)_s.sky, i => _s.sky = (SkyMode)i);

            sec = Section(c);
            _look = UiKit.Dropdown(FieldRow(sec, "Couleurs"), new[] { "Comme Unity", "Filmique (AgX)" }, _s.viewTransform == "AgX" ? 1 : 0, i => _s.viewTransform = i == 1 ? "AgX" : "Standard");
            _exposure = UiKit.Dropdown(FieldRow(sec, "Exposition"), new[] { "-1 EV", "0 EV", "+1 EV", "+2 EV", "+3 EV" }, ExposureIndex(_s.exposure), i => _s.exposure = ExposureSteps[i]);

            sec = Section(c);
            UiKit.Label(sec, "Sortie", UiKit.SmallFont, UiKit.Muted);
            _output = new Segmented(FieldRow(sec, "Fichiers"), new[] { "Image", ".blend", "Les deux" }, (int)_s.output, i =>
            {
                _s.output = (OutputMode)i;
                RefreshOutput();
            });
            _format = UiKit.Dropdown(FieldRow(sec, "Format"), new[] { "PNG", "EXR" }, (int)_s.format, i => _s.format = (ImageFormat)i);
            UiKit.Toggle(sec, "Ouvrir le résultat à la fin", _s.openWhenDone, v => _s.openWhenDone = v);
            _folder = UiKit.Input(FieldRow(sec, "Dossier"), _s.outputFolder, _s.ResolvedOutputFolder, v => _s.outputFolder = v.Trim());

            sec = Section(c, false);
            var statusRow = UiKit.Row(sec, "BlenderStatus", 8f, 18f);
            _blenderStatus = UiKit.Label(statusRow.transform, "", UiKit.SmallFont);
            UiKit.Layout(_blenderStatus, -1f, 1f);
            _duration = UiKit.Label(statusRow.transform, "", UiKit.SmallFont, UiKit.Muted, TextAlignmentOptions.MidlineRight);
            UiKit.Layout(_duration, -1f, 0f, 120f);

            var pathRow = FieldRow(sec, "Blender");
            _blenderPathRow = pathRow.parent.gameObject;
            _blenderPath = UiKit.Input(pathRow, _s.blenderPath, "C:\\...\\blender.exe", v =>
            {
                _s.blenderPath = v.Trim().Trim('"');
                RefreshBlender();
            });

            _idleGroup = UiKit.Column(sec, "Idle", 0, 0f).gameObject;
            _startLabel = UiKit.Button(_idleGroup.transform, "Lancer le rendu", StartRender, UiKit.Accent, 30f).GetComponentInChildren<TMP_Text>();

            _runGroup = UiKit.Column(sec, "Running", 0, 6f).gameObject;
            var progressRow = UiKit.Row(_runGroup.transform, "ProgressRow", 8f, 18f);
            _progressText = UiKit.Label(progressRow.transform, "", UiKit.SmallFont);
            _progressText.textWrappingMode = TextWrappingModes.NoWrap;
            UiKit.Layout(_progressText, -1f, 1f);
            _percentText = UiKit.Label(progressRow.transform, "0 %", UiKit.SmallFont, UiKit.TextColor, TextAlignmentOptions.MidlineRight);
            UiKit.Layout(_percentText, -1f, 0f, 44f);
            UiKit.ProgressBar(_runGroup.transform, out _progressFill);
            UiKit.Button(_runGroup.transform, "Annuler", () => _renderer.Cancel(), UiKit.Control, 26f);
            _runGroup.SetActive(false);

            _resultGroup = UiKit.Column(sec, "Result", 0, 6f).gameObject;
            _resultText = UiKit.Label(_resultGroup.transform, "", UiKit.SmallFont);
            UiKit.Layout(_resultText, 32f);
            var resultButtons = UiKit.Row(_resultGroup.transform, "ResultButtons", 6f, 24f);
            resultButtons.childForceExpandWidth = true;
            _openImage = UiKit.Button(resultButtons.transform, "Ouvrir l'image", () => OpenResult(_lastOutput), UiKit.Control);
            _openLabel = _openImage.GetComponentInChildren<TMP_Text>();
            UiKit.Layout(_openImage, -1f, 1f);
            var openFolder = UiKit.Button(resultButtons.transform, "Ouvrir le dossier", () => OpenPath(_lastOutput != null ? Path.GetDirectoryName(_lastOutput) : _s.ResolvedOutputFolder), UiKit.Control);
            UiKit.Layout(openFolder, -1f, 1f);
            _resultGroup.SetActive(false);

            RefreshCameras();
            RefreshBlender();
            RefreshHints();
            RefreshOutput();
        }

        static int ExposureIndex(float ev)
        {
            int best = 1;
            for (int i = 0; i < ExposureSteps.Length; i++)
                if (Mathf.Abs(ExposureSteps[i] - ev) < Mathf.Abs(ExposureSteps[best] - ev))
                    best = i;
            return best;
        }

        static Transform Section(Transform parent, bool separator = true)
        {
            var col = UiKit.Column(parent, "Section", 10, 6f);
            if (separator)
                UiKit.Separator(parent);
            return col.transform;
        }

        static TMP_Text Hint(Transform parent)
        {
            var t = UiKit.Label(parent, "", UiKit.SmallFont, UiKit.Muted);
            UiKit.Layout(t, 16f);
            return t;
        }

        static Transform FieldRow(Transform parent, string label)
        {
            var row = UiKit.Row(parent, label, 8f);
            var l = UiKit.Label(row.transform, label);
            UiKit.Layout(l, -1f, 0f, 78f);
            var holder = UiKit.Create("Field", row.transform);
            var v = holder.gameObject.AddComponent<VerticalLayoutGroup>();
            v.childControlWidth = true;
            v.childControlHeight = true;
            v.childForceExpandWidth = true;
            v.childForceExpandHeight = true;
            UiKit.Layout(v, -1f, 1f);
            return holder;
        }

        void RefreshHints()
        {
            _engine.Select((int)_s.engine);
            _quality.Select((int)_s.quality);
            _engineHint.text = _s.engine == RenderEngine.Cycles
                ? "Réaliste, lancer de rayons sur carte graphique"
                : "Rapide, quelques secondes par image";
            _qualityHint.text = $"{_s.Samples} échantillons, débruitage activé";
            _seaHint.text = _s.sea == SeaMode.None ? "" : RenderEnvironmentCollector.DescribeSeaSummary();
            _seaHint.gameObject.SetActive(_s.sea != SeaMode.None);
            float last = PlayerPrefs.GetFloat(LastDurationKey + _s.engine + _s.quality, -1f);
            _duration.text = last > 0f ? $"Dernier rendu : {FormatSeconds(last)}" : "";
        }

        void RefreshOutput()
        {
            _output.Select((int)_s.output);
            _format.interactable = _s.RendersImage;
            _format.captionText.alpha = _s.RendersImage ? 1f : 0.4f;
            _startLabel.text = _s.RendersImage ? "Lancer le rendu" : "Exporter le .blend";
        }

        void RefreshBlender()
        {
            _blenderExe = BlenderLocator.Find(_s.blenderPath);
            if (_blenderExe != null)
            {
                _blenderStatus.text = $"{BlenderLocator.DescribeVersion(_blenderExe)} détecté";
                _blenderStatus.color = UiKit.Success;
            }
            else
            {
                _blenderStatus.text = "Blender introuvable : indiquez blender.exe";
                _blenderStatus.color = UiKit.Error;
            }
            _blenderPathRow.SetActive(_blenderExe == null || !string.IsNullOrEmpty(_s.blenderPath));
        }

        void RefreshCameras()
        {
            _cameras.Clear();
            var windowCams = new HashSet<Camera>();
            if (_rte?.Windows != null)
                foreach (var w in _rte.Windows)
                    if (w != null && w.Camera != null)
                        windowCams.Add(w.Camera);
            foreach (var cam in Camera.allCameras)
            {
                if (cam == null || windowCams.Contains(cam) || cam.cameraType != CameraType.Game)
                    continue;
                if ((cam.gameObject.hideFlags & HideFlags.HideInHierarchy) != 0)
                    continue;
                _cameras.Add(cam);
            }
            var names = new List<string> { "Vue active" };
            foreach (var cam in _cameras)
                names.Add(cam.name);
            UiKit.SetOptions(_camera, names, Mathf.Min(_camera.value, names.Count - 1));
            RefreshResolutionLabels();
        }

        void RefreshResolutionLabels()
        {
            var cam = SelectedCamera();
            var labels = new List<string>();
            foreach (var mode in BlenderRenderSettings.ResolutionOrder)
            {
                var saved = _s.resolution;
                _s.resolution = mode;
                bool known = cam != null || !BlenderRenderSettings.FollowsView(mode);
                var size = known ? _s.ResolveResolution(cam) : Vector2Int.zero;
                _s.resolution = saved;
                string name = mode == ResolutionMode.ViewX1 ? "Vue ×1"
                    : mode == ResolutionMode.ViewX2 ? "Vue ×2"
                    : mode == ResolutionMode.Hd720 ? "720p"
                    : mode == ResolutionMode.Hd1080 ? "1080p Full HD"
                    : mode == ResolutionMode.Qhd1440 ? "1440p"
                    : "2160p 4K";
                labels.Add(known ? $"{name} ({size.x} × {size.y})" : name);
            }
            UiKit.SetOptions(_resolution, labels, Mathf.Max(0, Array.IndexOf(BlenderRenderSettings.ResolutionOrder, _s.resolution)));
        }

        Camera SelectedCamera()
        {
            int i = _camera != null ? _camera.value : 0;
            if (i > 0 && i - 1 < _cameras.Count && _cameras[i - 1] != null)
                return _cameras[i - 1];
            var window = _lastSceneWindow != null ? _lastSceneWindow : _rte?.GetWindow(RuntimeWindowType.Scene);
            if (window != null && window.Camera != null)
                return window.Camera;
            return Camera.main;
        }

        async void StartRender()
        {
            if (_renderer.IsBusy)
                return;
            _s.outputFolder = _folder.text.Trim();
            _s.Save();
            RefreshBlender();
            if (_blenderExe == null)
            {
                ShowResult("Blender introuvable : indiquez le chemin de blender.exe.", UiKit.Error, false);
                return;
            }
            var cam = SelectedCamera();
            if (cam == null)
            {
                ShowResult("Aucune caméra disponible.", UiKit.Error, false);
                return;
            }

            _idleGroup.SetActive(false);
            _resultGroup.SetActive(false);
            _runGroup.SetActive(true);
            _progressFill.anchorMax = new Vector2(0f, 1f);
            _percentText.text = "0 %";
            _progressText.text = "Préparation…";

            var engine = _s.engine;
            var quality = _s.quality;
            bool rendered = _s.RendersImage;
            var result = await _renderer.RenderAsync(cam, _s);
            if (this == null)
                return;

            _runGroup.SetActive(false);
            _idleGroup.SetActive(true);
            if (result.success)
            {
                _lastOutput = result.outputPath;
                if (rendered)
                {
                    PlayerPrefs.SetFloat(LastDurationKey + engine + quality, result.seconds);
                    PlayerPrefs.Save();
                }
                var warn = result.warnings.Count > 0 ? $" · {result.warnings.Count} avertissement(s) dans la console" : "";
                var files = Path.GetFileName(result.outputPath);
                if (rendered && result.blendPath != null)
                    files += " + .blend";
                ShowResult($"Terminé en {FormatSeconds(result.seconds)} : {files}{warn}", UiKit.Success, true);
                RefreshHints();
                if (_s.openWhenDone)
                    OpenResult(result.outputPath);
            }
            else if (result.cancelled)
            {
                ShowResult("Rendu annulé.", UiKit.Muted, false);
            }
            else
            {
                var first = result.error ?? "Erreur inconnue";
                int nl = first.IndexOf('\n');
                if (nl > 0)
                    first = first.Substring(0, nl);
                ShowResult(first + " (détails dans la console)", UiKit.Error, false);
            }
        }

        void ShowResult(string text, Color color, bool canOpen)
        {
            _resultGroup.SetActive(true);
            _resultText.text = text;
            _resultText.color = color;
            _openImage.interactable = canOpen && _lastOutput != null;
            _openLabel.text = IsBlend(_lastOutput) ? "Ouvrir dans Blender" : "Ouvrir l'image";
        }

        static bool IsBlend(string path) =>
            !string.IsNullOrEmpty(path) && string.Equals(Path.GetExtension(path), ".blend", StringComparison.OrdinalIgnoreCase);

        void OpenResult(string path)
        {
            if (!IsBlend(path) || _blenderExe == null || !File.Exists(path))
            {
                OpenPath(path);
                return;
            }
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = _blenderExe,
                    Arguments = "\"" + path + "\"",
                    UseShellExecute = false,
                    WorkingDirectory = Path.GetDirectoryName(path),
                });
            }
            catch (Exception e)
            {
                Debug.LogWarning("[BlenderRender] " + e.Message);
                OpenPath(path);
            }
        }

        static void OpenPath(string path)
        {
            if (string.IsNullOrEmpty(path) || (!File.Exists(path) && !Directory.Exists(path)))
                return;
            Application.OpenURL(new Uri(path).AbsoluteUri);
        }

        static string FormatSeconds(float s) =>
            s < 90f ? $"{Mathf.RoundToInt(s)} s" : $"{Mathf.FloorToInt(s / 60f)} min {Mathf.RoundToInt(s % 60f):00} s";
    }
}
