using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using GLTFast;
using GLTFast.Export;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Doris.BlenderRender
{
    public class BlenderRenderResult
    {
        public bool success;
        public bool cancelled;
        public string outputPath;
        public string blendPath;
        public string error;
        public string log;
        public float seconds;
        public int objectCount;
        public long triangleCount;
        public List<string> warnings = new List<string>();
    }

    public sealed class BlenderRenderer
    {
        public const string ScriptResource = "DorisBlenderRender/unity_render.py";
        const string Tag = "[BlenderRender] ";

        static readonly Regex CyclesSample = new Regex(@"Sample (\d+)/(\d+)", RegexOptions.Compiled);
        static readonly Regex EeveeSample = new Regex(@"Rendering (\d+) / (\d+) samples", RegexOptions.Compiled);

        volatile string _status = "";
        float _progress;
        CancellationTokenSource _cts;

        public bool IsBusy { get; private set; }
        public string Status => _status;
        public float Progress => Volatile.Read(ref _progress);

        public void Cancel() => _cts?.Cancel();

        public static string DefaultOutputPath(Camera cam, BlenderRenderSettings s)
        {
            var name = cam != null ? cam.name : "Camera";
            foreach (var c in Path.GetInvalidFileNameChars())
                name = name.Replace(c, '_');
            var ext = s.format == ImageFormat.Exr ? "exr" : "png";
            return Path.Combine(s.ResolvedOutputFolder, $"Rendu_{name}_{DateTime.Now:yyyyMMdd_HHmmss}.{ext}");
        }

        public async Task<BlenderRenderResult> RenderAsync(Camera cam, BlenderRenderSettings s, string outputPath = null, CancellationToken cancellation = default)
        {
            var result = new BlenderRenderResult();
            if (IsBusy)
                return Fail(result, "Un rendu est déjà en cours.");
            if (cam == null)
                return Fail(result, "Aucune caméra.");

            result.outputPath = Path.GetFullPath(string.IsNullOrEmpty(outputPath) ? DefaultOutputPath(cam, s) : outputPath);
            IsBusy = true;
            _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            var token = _cts.Token;
            var sw = Stopwatch.StartNew();
            string tempDir = null;
            ProxyScene proxies = null;
            try
            {
                SetProgress(0f, "Recherche de Blender…");
                var blender = BlenderLocator.Find(s.blenderPath);
                if (blender == null)
                    return Fail(result, "Blender introuvable. Renseignez son chemin ou la variable d'environnement BLENDER_PATH.");
                var script = Resources.Load<TextAsset>(ScriptResource);
                if (script == null)
                    return Fail(result, "Script Blender introuvable dans les ressources du package.");

                tempDir = Path.Combine(Application.temporaryCachePath, "BlenderRender", Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(tempDir);
                Directory.CreateDirectory(Path.GetDirectoryName(result.outputPath));

                SetProgress(0.02f, "Collecte des objets visibles…");
                proxies = RenderSceneCollector.Collect(cam, s);
                result.warnings.AddRange(proxies.Warnings);
                result.objectCount = proxies.ObjectCount;
                result.triangleCount = proxies.TriangleCount;
                if (proxies.ObjectCount == 0)
                    return Fail(result, "Aucun objet visible à rendre.");
                var procedural = proxies.Procedural.Describe(tempDir, result.warnings);
                token.ThrowIfCancellationRequested();

                SetProgress(0.05f, $"Export glTF de {proxies.ObjectCount} objets ({proxies.TriangleCount:N0} triangles)…");
                var gltfPath = Path.Combine(tempDir, "scene.glb");
                if (!await ExportGltf(proxies.Root, gltfPath))
                    return Fail(result, "L'export glTF a échoué (voir la console).");
                proxies.Dispose();
                proxies = null;
                token.ThrowIfCancellationRequested();

                SetProgress(0.2f, "Capture du ciel et des lumières…");
                var size = s.ResolveResolution(cam);
                var job = new RenderJob
                {
                    gltfPath = gltfPath,
                    outputPath = result.outputPath,
                    saveBlend = s.SavesBlend ? Path.ChangeExtension(result.outputPath, ".blend") : "",
                    renderImage = s.RendersImage,
                    camera = RenderEnvironmentCollector.DescribeCamera(cam),
                    output = new RenderJob.OutputDesc
                    {
                        width = size.x,
                        height = size.y,
                        format = s.format == ImageFormat.Exr ? "OPEN_EXR" : "PNG",
                        viewTransform = s.viewTransform,
                        exposure = s.exposure,
                    },
                    engine = new RenderJob.EngineDesc
                    {
                        name = s.engine == RenderEngine.Cycles ? "CYCLES" : "EEVEE",
                        samples = s.Samples,
                        denoise = true,
                        raytracing = s.quality != RenderQuality.Preview,
                    },
                    lights = RenderEnvironmentCollector.DescribeLights(cam, s),
                    world = RenderEnvironmentCollector.DescribeWorld(cam, s, tempDir, result.warnings),
                    sea = RenderEnvironmentCollector.DescribeSea(cam, s),
                    procedural = procedural,
                };
                job.output.exposure += RenderEnvironmentCollector.PipelineExposure(job.lights);
                foreach (var w in result.warnings)
                    Debug.LogWarning(Tag + w);

                var jobPath = Path.Combine(tempDir, "job.json");
                var scriptPath = Path.Combine(tempDir, "unity_render.py");
                var jobJson = JsonUtility.ToJson(job, true);
                var scriptText = script.text;
                await Task.Run(() =>
                {
                    File.WriteAllText(jobPath, jobJson, new UTF8Encoding(false));
                    File.WriteAllText(scriptPath, scriptText, new UTF8Encoding(false));
                }, token);

                SetProgress(0.25f, "Démarrage de Blender…");
                var (exitCode, log) = await RunBlender(blender, scriptPath, jobPath, s, token);
                result.log = log;
                result.blendPath = string.IsNullOrEmpty(job.saveBlend) ? null : job.saveBlend;
                if (!job.renderImage)
                    result.outputPath = result.blendPath;
                if (exitCode != 0 || !File.Exists(result.outputPath) || (result.blendPath != null && !File.Exists(result.blendPath)))
                    return Fail(result, $"Blender a échoué (code {exitCode}).\n{Tail(log, 40)}");

                result.success = true;
                result.seconds = (float)sw.Elapsed.TotalSeconds;
                SetProgress(1f, $"Terminé en {result.seconds:0} s");
                Debug.Log($"{Tag}{(job.renderImage ? "Rendu" : "Export .blend")} terminé en {result.seconds:0.0} s : {result.outputPath}");
                return result;
            }
            catch (OperationCanceledException)
            {
                result.cancelled = true;
                return Fail(result, "Rendu annulé.");
            }
            catch (Exception e)
            {
                return Fail(result, e.ToString());
            }
            finally
            {
                proxies?.Dispose();
                IsBusy = false;
                _cts.Dispose();
                _cts = null;
                if (tempDir != null)
                {
                    if (s.keepTempFiles)
                        Debug.Log(Tag + "Fichiers temporaires conservés dans " + tempDir);
                    else
                        try { Directory.Delete(tempDir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                }
            }
        }

        static async Task<bool> ExportGltf(GameObject root, string path)
        {
            var settings = new ExportSettings
            {
                Format = GltfFormat.Binary,
                ComponentMask = ComponentType.Mesh,
                PreservedVertexAttributes = VertexAttributeUsage.AllTexCoords | VertexAttributeUsage.Color,
                ImageDestination = ImageDestination.MainBuffer,
            };
            var goSettings = new GameObjectExportSettings
            {
                OnlyActiveInHierarchy = true,
                DisabledComponents = true,
            };
            var export = new GameObjectExport(settings, goSettings, Pipeline.Current == PipelineKind.Other ? new StandardMaterialExport() : null);
            if (!export.AddScene(new[] { root }, "UnityScene"))
                return false;
            return await export.SaveToFileAndDispose(path);
        }

        async Task<(int exitCode, string log)> RunBlender(string blender, string script, string jobPath, BlenderRenderSettings s, CancellationToken token)
        {
            var psi = new ProcessStartInfo
            {
                FileName = blender,
                Arguments = $"-b --factory-startup -noaudio --python-exit-code 1 -P {Quote(script)} -- {Quote(jobPath)}",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                WorkingDirectory = Path.GetDirectoryName(jobPath),
            };

            var log = new StringBuilder();
            var exited = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using (var p = new Process { StartInfo = psi, EnableRaisingEvents = true })
            {
                DataReceivedEventHandler onLine = (_, e) =>
                {
                    if (e.Data == null) return;
                    lock (log) log.AppendLine(e.Data);
                    ParseLine(e.Data);
                };
                p.OutputDataReceived += onLine;
                p.ErrorDataReceived += onLine;
                p.Exited += (_, __) => exited.TrySetResult(true);

                if (!p.Start())
                    throw new Exception("Impossible de démarrer Blender : " + blender);
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();

                var timeout = s.timeoutSeconds > 0 ? TimeSpan.FromSeconds(s.timeoutSeconds) : Timeout.InfiniteTimeSpan;
                using (var delayCts = CancellationTokenSource.CreateLinkedTokenSource(token))
                {
                    Task finished;
                    try
                    {
                        finished = await Task.WhenAny(exited.Task, Task.Delay(timeout, delayCts.Token));
                    }
                    finally
                    {
                        delayCts.Cancel();
                    }
                    if (finished != exited.Task)
                    {
                        TryKill(p);
                        token.ThrowIfCancellationRequested();
                        throw new TimeoutException($"Blender n'a pas terminé en {s.timeoutSeconds} s.");
                    }
                }
                if (token.IsCancellationRequested)
                {
                    TryKill(p);
                    token.ThrowIfCancellationRequested();
                }
                await Task.Run(() => p.WaitForExit());
                string text;
                lock (log) text = log.ToString();
                return (p.ExitCode, text);
            }
        }

        void ParseLine(string line)
        {
            if (line.StartsWith(Tag, StringComparison.Ordinal))
            {
                var msg = line.Substring(Tag.Length);
                if (msg.StartsWith("PROGRESS ", StringComparison.Ordinal))
                {
                    var parts = msg.Split(new[] { ' ' }, 3);
                    if (parts.Length == 3 && float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
                        SetProgress(0.25f + 0.1f * Mathf.Clamp01(v), parts[2]);
                }
                else if (msg.StartsWith("STATS ", StringComparison.Ordinal))
                {
                    ParseStats(msg.Substring(6));
                }
                return;
            }
            ParseStats(line);
        }

        void ParseStats(string text)
        {
            var m = CyclesSample.Match(text);
            if (!m.Success)
                m = EeveeSample.Match(text);
            if (m.Success && int.TryParse(m.Groups[1].Value, out var cur) && int.TryParse(m.Groups[2].Value, out var total) && total > 0)
            {
                float f = Mathf.Clamp01(cur / (float)total);
                SetProgress(0.35f + 0.62f * f, $"Rendu… échantillon {cur} / {total}");
                return;
            }
            if (text.Contains("Loading render kernels"))
                _status = "Chargement des noyaux de rendu (long la première fois)…";
            else if (text.Contains("Synchronizing") || text.Contains("Updating"))
                _status = "Préparation du rendu…";
        }

        void SetProgress(float value, string message)
        {
            Volatile.Write(ref _progress, Mathf.Clamp01(value));
            _status = message;
        }

        BlenderRenderResult Fail(BlenderRenderResult r, string message)
        {
            r.success = false;
            r.error = message;
            _status = r.cancelled ? message : "Échec : " + FirstLine(message);
            if (r.cancelled)
                Debug.Log(Tag + message);
            else
                Debug.LogError(Tag + message);
            return r;
        }

        static string FirstLine(string s)
        {
            int i = s.IndexOf('\n');
            return i < 0 ? s : s.Substring(0, i);
        }

        static string Tail(string text, int lines)
        {
            if (string.IsNullOrEmpty(text)) return "";
            var all = text.Split('\n');
            int start = Math.Max(0, all.Length - lines);
            return string.Join("\n", all, start, all.Length - start);
        }

        static void TryKill(Process p)
        {
            try
            {
                if (!p.HasExited) p.Kill();
            }
            catch (InvalidOperationException)
            {
            }
        }

        static string Quote(string path) => "\"" + path.Replace("\"", "\\\"") + "\"";
    }
}
