using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using Cysharp.Threading.Tasks;
using io.github.ykysnk.utils;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Progress = UnityEditor.Progress;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>
    ///     Walks the loaded scenes (optionally only the active one) and collects hierarchy, component and mesh load
    ///     statistics. Unity API access stays on the main thread in small time slices behind a Unity background progress
    ///     indicator, and the scan never modifies the scenes.
    /// </summary>
    internal sealed class SceneComplexityScanner
    {
        private const int MaxHeaviestRoots = 30;
        private const int MaxHeaviestObjects = 25;
        private const int MaxHeaviestSubtrees = 25;
        private const int MaxLoggedWarnings = 10;

        private readonly Dictionary<int, MeshStats> _meshStats = new();
        private readonly HashSet<int> _materialIds = new();
        private readonly HashSet<int> _processedMaterials = new();
        private readonly HashSet<int> _textureIds = new();

        private string _progressTitle = "Performance Diagnostics - Scene Scan";
        private int _progressId = -1;
        private CancellationTokenSource? _cancelSource;
        private readonly Stopwatch _yieldWatch = new();
        private double _nextProgressTime;
        private bool _cancelled;
        private int _loggedWarnings;
        private int _totalWarnings;

        /// <summary>
        ///     Scans the selected scenes. The Unity progress indicator is always finished before returning, including when
        ///     the scan is cancelled or throws.
        /// </summary>
        internal async UniTask<SceneComplexityResult> ScanAsync(PerformanceSceneScope scope,
            CancellationToken cancellationToken = default)
        {
            var result = new SceneComplexityResult { Scope = scope };
            _progressTitle = PerformanceText.L("label.performance.progress.scene.title",
                "Performance Diagnostics - Scene Scan");
            _nextProgressTime = 0.0;
            _cancelled = false;
            _loggedWarnings = 0;
            _totalWarnings = 0;
            _meshStats.Clear();
            _materialIds.Clear();
            _processedMaterials.Clear();
            _textureIds.Clear();
            _progressId = Progress.Start(_progressTitle,
                PerformanceText.L("label.performance.progress.scene.preparing", "Preparing scene scan..."),
                Progress.Options.Managed);
            _cancelSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var token = _cancelSource.Token;
            if (_progressId >= 0)
            {
                Progress.RegisterCancelCallback(_progressId, () =>
                {
                    if (_cancelSource == null || EditorApplication.isCompiling || EditorApplication.isUpdating)
                        return false;
                    _cancelSource.Cancel();
                    return true;
                });
            }

            var watch = Stopwatch.StartNew();
            var failed = false;
            try
            {
                var scenes = CollectScenes(scope);
                result.SceneCount = scenes.Count;
                if (scenes.Count == 0)
                {
                    result.Empty = true;
                    result.SceneNames = PerformanceText.L("label.performance.scene.none", "(none)");
                    return result;
                }

                var sceneNames = new List<string>(scenes.Count);
                var rootsByScene = new List<GameObject[]>(scenes.Count);
                var totalRoots = 0;

                foreach (var scene in scenes)
                {
                    token.ThrowIfCancellationRequested();
                    var displayName = string.IsNullOrEmpty(scene.name)
                        ? PerformanceText.L("label.performance.scene.untitled", "(untitled)")
                        : scene.name;
                    sceneNames.Add(displayName);
                    result.SceneNames = string.Join(", ", sceneNames);

                    GameObject[] roots;
                    try
                    {
                        roots = scene.GetRootGameObjects();
                    }
                    catch (Exception e)
                    {
                        LogWarningOnce($"Could not read root objects of scene '{scene.name}': {e.Message}");
                        roots = Array.Empty<GameObject>();
                    }

                    rootsByScene.Add(roots);
                    totalRoots += roots.Length;
                }

                result.SceneNames = string.Join(", ", sceneNames);

                if (UpdateProgress(
                        PerformanceText.Lf("label.performance.progress.scene", "Scanning scene {0}: {1}",
                            sceneNames[0], string.Empty), 0f, true))
                {
                    _cancelled = true;
                    result.Cancelled = true;
                    return result;
                }

                var rootRows = new List<SceneRankRow>();
                var objectCandidates = new List<NodeInfo>();
                var subtreeCandidates = new List<NodeInfo>();
                var rootsDone = 0;
                _yieldWatch.Restart();

                for (var s = 0; s < scenes.Count && !_cancelled; s++)
                {
                    var sceneName = sceneNames[s];
                    var roots = rootsByScene[s];
                    foreach (var root in roots)
                    {
                        if (_cancelled) break;
                        if (root == null)
                        {
                            rootsDone++;
                            continue;
                        }

                        var progress = totalRoots > 0 ? (float)rootsDone / totalRoots : 1f;
                        var info = PerformanceText.Lf("label.performance.progress.scene",
                            "Scanning scene {0}: {1}", sceneName, root.name);
                        if (UpdateProgress(info, progress, true))
                        {
                            _cancelled = true;
                            break;
                        }

                        result.Roots++;
                        await ScanRoot(root, sceneName, result, rootRows, objectCandidates, subtreeCandidates, info,
                            progress, token);
                        if (_cancelled || token.IsCancellationRequested)
                        {
                            _cancelled = true;
                            break;
                        }

                        rootsDone++;
                        if (_yieldWatch.ElapsedMilliseconds >= 8)
                        {
                            await UniTask.Yield(PlayerLoopTiming.Update, token);
                            _yieldWatch.Restart();
                        }
                    }
                }

                if (_cancelled)
                {
                    result.Cancelled = true;
                    return result;
                }

                result.UniqueMaterials = _materialIds.Count;
                result.UniqueTextures = _textureIds.Count;

                BuildRankings(result, rootRows, objectCandidates, subtreeCandidates);
                BuildAdvice(result);
            }
            catch (OperationCanceledException)
            {
                _cancelled = true;
                result.Cancelled = true;
            }
            catch (Exception e)
            {
                failed = true;
                Utils.LogError(nameof(SceneComplexityScanner), $"Scene complexity scan failed: {e}");
                result.Cancelled = true;
            }
            finally
            {
                FinishProgress(failed
                    ? Progress.Status.Failed
                    : result.Cancelled || _cancelled
                        ? Progress.Status.Canceled
                        : Progress.Status.Succeeded);
                if (_cancelSource != null)
                {
                    _cancelSource.Dispose();
                    _cancelSource = null;
                }

                watch.Stop();
                result.ElapsedSeconds = watch.Elapsed.TotalSeconds;
            }

            if (_totalWarnings > _loggedWarnings)
                Utils.LogWarning(nameof(SceneComplexityScanner),
                    $"{_totalWarnings - _loggedWarnings} more object(s) could not be inspected; only the first {MaxLoggedWarnings} warning(s) were logged.");

            return result;
        }

        private static List<Scene> CollectScenes(PerformanceSceneScope scope)
        {
            var scenes = new List<Scene>();
            if (scope == PerformanceSceneScope.ActiveScene)
            {
                var active = SceneManager.GetActiveScene();
                if (active.IsValid() && active.isLoaded) scenes.Add(active);
                return scenes;
            }

            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (scene.IsValid() && scene.isLoaded) scenes.Add(scene);
            }

            return scenes;
        }

        private async UniTask ScanRoot(GameObject root, string sceneName, SceneComplexityResult result,
            List<SceneRankRow> rootRows, List<NodeInfo> objectCandidates, List<NodeInfo> subtreeCandidates,
            string progressInfo, float progress, CancellationToken token)
        {
            Transform rootTransform;
            try
            {
                rootTransform = root.transform;
            }
            catch (Exception e)
            {
                LogWarningOnce($"Could not read transform of '{root.name}': {e.Message}");
                return;
            }

            if (rootTransform == null) return;

            var nodes = new List<NodeInfo>();
            var rootMaterials = new HashSet<int>();
            var stack = new Stack<PendingNode>();
            stack.Push(new PendingNode(rootTransform, 0, -1));

            while (stack.Count > 0)
            {
                if (UpdateProgress(progressInfo, progress))
                {
                    _cancelled = true;
                    return;
                }

                if (_yieldWatch.ElapsedMilliseconds >= 8)
                {
                    await UniTask.Yield(PlayerLoopTiming.Update, token);
                    _yieldWatch.Restart();
                }

                var pending = stack.Pop();
                var transform = pending.Transform;
                if (transform == null) continue;

                GameObject gameObject;
                try
                {
                    gameObject = transform.gameObject;
                }
                catch (Exception e)
                {
                    LogWarningOnce($"Could not read a GameObject in scene '{sceneName}': {e.Message}");
                    continue;
                }

                if (gameObject == null) continue;

                var nodeIndex = nodes.Count;
                var node = new NodeInfo
                {
                    Target = gameObject,
                    SceneName = sceneName,
                    ParentIndex = pending.ParentIndex,
                    Depth = pending.Depth,
                    DirectChildren = transform.childCount
                };
                nodes.Add(node);

                result.GameObjects++;
                if (gameObject.activeInHierarchy) result.ActiveGameObjects++;
                else result.InactiveGameObjects++;
                if (pending.Depth > result.MaxDepth) result.MaxDepth = pending.Depth;

                Component[] components;
                try
                {
                    components = gameObject.GetComponents<Component>();
                }
                catch (Exception e)
                {
                    LogWarningOnce($"Could not read components of '{gameObject.name}': {e.Message}");
                    components = Array.Empty<Component>();
                }

                node.DirectComponents = components.Length;
                foreach (var component in components)
                {
                    if (component == null)
                    {
                        result.MissingComponents++;
                        continue;
                    }

                    result.Components++;
                    if (component is Transform)
                    {
                        result.Transforms++;
                        continue;
                    }

                    if (component is Behaviour behaviour)
                    {
                        result.Behaviours++;
                        if (behaviour is MonoBehaviour) result.MonoBehaviours++;
                    }

                    if (component is Renderer renderer)
                    {
                        result.Renderers++;
                        node.DirectRenderers++;

                        if (renderer is SkinnedMeshRenderer skinned)
                        {
                            result.SkinnedMeshRenderers++;
                            node.DirectSkinnedRenderers++;
                            ProcessMesh(skinned.sharedMesh, node, result);
                        }
                        else if (renderer is MeshRenderer)
                        {
                            result.MeshRenderers++;
                        }

                        ProcessRendererMaterials(renderer, rootMaterials);
                    }
                    else if (component is MeshFilter meshFilter)
                    {
                        result.MeshFilters++;
                        ProcessMesh(meshFilter.sharedMesh, node, result);
                    }

                    if (component is Light) result.Lights++;
                    if (component is Animator) result.Animators++;
                    if (component is ParticleSystem) result.ParticleSystems++;
                    if (component is AudioSource) result.AudioSources++;
                    if (component is Camera) result.Cameras++;
                    if (component is Canvas) result.Canvases++;
                }

                node.SubtreeObjects = 1;
                node.SubtreeComponents = node.DirectComponents;
                node.SubtreeRenderers = node.DirectRenderers;
                node.SubtreeSkinnedRenderers = node.DirectSkinnedRenderers;
                node.SubtreeTriangles = node.DirectTriangles;
                node.MaxDepthInSubtree = node.Depth;

                // Push children in reverse order so they are visited in hierarchy order.
                for (var i = transform.childCount - 1; i >= 0; i--)
                {
                    Transform child;
                    try
                    {
                        child = transform.GetChild(i);
                    }
                    catch (Exception e)
                    {
                        LogWarningOnce($"Could not read a child of '{gameObject.name}': {e.Message}");
                        continue;
                    }

                    if (child != null) stack.Push(new PendingNode(child, pending.Depth + 1, nodeIndex));
                }
            }

            if (nodes.Count == 0) return;

            // Bottom-up subtree aggregation. Parents always precede their children in the pre-order list.
            for (var i = nodes.Count - 1; i >= 1; i--)
            {
                var node = nodes[i];
                var parentIndex = node.ParentIndex;
                if (parentIndex < 0 || parentIndex >= nodes.Count) continue;

                var parent = nodes[parentIndex];
                parent.SubtreeObjects += node.SubtreeObjects;
                parent.SubtreeComponents += node.SubtreeComponents;
                parent.SubtreeRenderers += node.SubtreeRenderers;
                parent.SubtreeSkinnedRenderers += node.SubtreeSkinnedRenderers;
                parent.SubtreeTriangles += node.SubtreeTriangles;
                if (node.MaxDepthInSubtree > parent.MaxDepthInSubtree)
                    parent.MaxDepthInSubtree = node.MaxDepthInSubtree;
            }

            var rootNode = nodes[0];
            var rootMaxDepth = rootNode.MaxDepthInSubtree - rootNode.Depth;
            var rootScore = ComputeSubtreeScore(rootNode.SubtreeObjects, rootNode.SubtreeComponents,
                rootNode.SubtreeRenderers, rootNode.SubtreeSkinnedRenderers, rootNode.SubtreeTriangles,
                rootMaterials.Count);
            rootRows.Add(new SceneRankRow
            {
                Target = rootNode.Target,
                SceneName = sceneName,
                Title = root.name,
                HierarchyPath = BuildHierarchyPath(rootTransform),
                DirectComponents = rootNode.DirectComponents,
                DirectRenderers = rootNode.DirectRenderers,
                DirectSkinnedRenderers = rootNode.DirectSkinnedRenderers,
                DirectTriangles = rootNode.DirectTriangles,
                DirectChildren = rootNode.DirectChildren,
                SubtreeObjects = rootNode.SubtreeObjects,
                SubtreeComponents = rootNode.SubtreeComponents,
                SubtreeRenderers = rootNode.SubtreeRenderers,
                SubtreeSkinnedRenderers = rootNode.SubtreeSkinnedRenderers,
                SubtreeTriangles = rootNode.SubtreeTriangles,
                SubtreeMaterials = rootMaterials.Count,
                MaxDepth = rootMaxDepth,
                Score = rootScore,
                Severity = SubtreeSeverity(rootNode.SubtreeObjects, rootNode.SubtreeRenderers,
                    rootNode.SubtreeSkinnedRenderers, rootNode.SubtreeTriangles, rootScore)
            });

            for (var i = 0; i < nodes.Count; i++)
            {
                var node = nodes[i];
                node.DirectScore = ComputeDirectScore(node.DirectComponents, node.DirectRenderers,
                    node.DirectSkinnedRenderers, node.DirectTriangles);
                node.SubtreeScore = ComputeSubtreeScore(node.SubtreeObjects, node.SubtreeComponents,
                    node.SubtreeRenderers, node.SubtreeSkinnedRenderers, node.SubtreeTriangles, 0);
                node.DirectSeverity = DirectSeverity(node.DirectComponents, node.DirectScore);
                node.SubtreeSeverity = SubtreeSeverity(node.SubtreeObjects, node.SubtreeRenderers,
                    node.SubtreeSkinnedRenderers, node.SubtreeTriangles, node.SubtreeScore);

                objectCandidates.Add(node);
                if (i > 0) subtreeCandidates.Add(node);
            }
        }

        private void ProcessMesh(Mesh? mesh, NodeInfo node, SceneComplexityResult result)
        {
            if (mesh == null) return;

            try
            {
                var instanceId = mesh.GetInstanceID();
                if (!_meshStats.TryGetValue(instanceId, out var stats))
                {
                    stats = ReadMeshStats(mesh);
                    _meshStats[instanceId] = stats;
                    result.UniqueMeshes++;
                    result.TotalVertices += stats.Vertices;
                    result.TotalTriangles += stats.Triangles;
                }

                node.DirectTriangles += stats.Triangles;
            }
            catch (Exception)
            {
                // Destroyed or unreadable meshes simply do not contribute to the estimate.
            }
        }

        private static MeshStats ReadMeshStats(Mesh mesh)
        {
            var vertices = 0;
            long triangles = 0;

            try
            {
                vertices = mesh.vertexCount;
            }
            catch (Exception)
            {
                return new MeshStats(0, 0);
            }

            try
            {
                var subMeshCount = mesh.subMeshCount;
                for (var i = 0; i < subMeshCount; i++)
                {
                    long indexCount = mesh.GetIndexCount(i);
                    triangles += indexCount / 3;
                }
            }
            catch (Exception)
            {
                try
                {
                    triangles = mesh.triangles.Length / 3;
                }
                catch (Exception)
                {
                    triangles = 0;
                }
            }

            return new MeshStats(vertices, triangles);
        }

        private void ProcessRendererMaterials(Renderer renderer, HashSet<int> rootMaterials)
        {
            Material[]? materials;
            try
            {
                materials = renderer.sharedMaterials;
            }
            catch (Exception)
            {
                return;
            }

            if (materials == null) return;

            foreach (var material in materials)
            {
                if (material == null) continue;

                int instanceId;
                try
                {
                    instanceId = material.GetInstanceID();
                }
                catch (Exception)
                {
                    continue;
                }

                rootMaterials.Add(instanceId);
                _materialIds.Add(instanceId);

                if (_processedMaterials.Add(instanceId)) ProcessMaterialTextures(material);
            }
        }

        private void ProcessMaterialTextures(Material material)
        {
            try
            {
                var propertyNames = material.GetTexturePropertyNames();
                foreach (var propertyName in propertyNames)
                {
                    Texture? texture;
                    try
                    {
                        texture = material.GetTexture(propertyName);
                    }
                    catch (Exception)
                    {
                        continue;
                    }

                    if (texture != null) _textureIds.Add(texture.GetInstanceID());
                }
            }
            catch (Exception)
            {
                // Fall back to the main texture when a material or shader cannot list its properties.
            }

            try
            {
                var mainTexture = material.mainTexture;
                if (mainTexture != null) _textureIds.Add(mainTexture.GetInstanceID());
            }
            catch (Exception)
            {
                // Missing shaders or destroyed materials are skipped.
            }
        }

        private static void BuildRankings(SceneComplexityResult result, List<SceneRankRow> rootRows,
            List<NodeInfo> objectCandidates, List<NodeInfo> subtreeCandidates)
        {
            rootRows.Sort((a, b) =>
            {
                var byScore = b.Score.CompareTo(a.Score);
                if (byScore != 0) return byScore;
                return b.SubtreeObjects.CompareTo(a.SubtreeObjects);
            });
            for (var i = 0; i < rootRows.Count && i < MaxHeaviestRoots; i++) result.HeaviestRoots.Add(rootRows[i]);

            objectCandidates.Sort((a, b) =>
            {
                var byScore = b.DirectScore.CompareTo(a.DirectScore);
                if (byScore != 0) return byScore;
                var byComponents = b.DirectComponents.CompareTo(a.DirectComponents);
                if (byComponents != 0) return byComponents;
                return b.SubtreeObjects.CompareTo(a.SubtreeObjects);
            });
            for (var i = 0; i < objectCandidates.Count && i < MaxHeaviestObjects; i++)
                result.HeaviestGameObjects.Add(objectCandidates[i].ToRow(objectCandidates[i].DirectScore,
                    objectCandidates[i].DirectSeverity));

            subtreeCandidates.Sort((a, b) =>
            {
                var byScore = b.SubtreeScore.CompareTo(a.SubtreeScore);
                if (byScore != 0) return byScore;
                return b.SubtreeObjects.CompareTo(a.SubtreeObjects);
            });
            for (var i = 0; i < subtreeCandidates.Count && i < MaxHeaviestSubtrees; i++)
                result.HeaviestSubtrees.Add(subtreeCandidates[i].ToRow(subtreeCandidates[i].SubtreeScore,
                    subtreeCandidates[i].SubtreeSeverity));
        }

        private static void BuildAdvice(SceneComplexityResult result)
        {
            if (result.GameObjects >= 3000)
                AddAdvice(result, PerformanceSeverity.Critical, "label.performance.advice.objects.critical",
                    "Scene has {0} GameObjects. Very large hierarchies slow scene loading, hierarchy repaint and serialization. Disable or split unused outfits and accessories.",
                    N(result.GameObjects));
            else if (result.GameObjects >= 1500)
                AddAdvice(result, PerformanceSeverity.Warning, "label.performance.advice.objects.warning",
                    "Scene has {0} GameObjects. Large hierarchies slow the Hierarchy window and scene view; consider splitting or removing unused groups.",
                    N(result.GameObjects));

            if (result.SkinnedMeshRenderers >= 100)
                AddAdvice(result, PerformanceSeverity.Critical, "label.performance.advice.skinned.critical",
                    "Scene has {0} SkinnedMeshRenderers. Each skinned mesh costs CPU and GPU time every frame; merge meshes, reduce blendshapes and hide unused outfits.",
                    N(result.SkinnedMeshRenderers));
            else if (result.SkinnedMeshRenderers >= 50)
                AddAdvice(result, PerformanceSeverity.Warning, "label.performance.advice.skinned.warning",
                    "Scene has {0} SkinnedMeshRenderers. Consider merging meshes and disabling unused outfits.",
                    N(result.SkinnedMeshRenderers));

            if (result.Renderers >= 500)
                AddAdvice(result, PerformanceSeverity.Critical, "label.performance.advice.renderers.critical",
                    "Scene has {0} Renderers. Many renderers increase draw calls and editor scene overhead; combine meshes and share materials where possible.",
                    N(result.Renderers));
            else if (result.Renderers >= 250)
                AddAdvice(result, PerformanceSeverity.Warning, "label.performance.advice.renderers.warning",
                    "Scene has {0} Renderers. Check whether unused outfits or accessories can be disabled or removed.",
                    N(result.Renderers));

            if (result.Animators >= 50)
                AddAdvice(result, PerformanceSeverity.Critical, "label.performance.advice.animators.critical",
                    "Scene has {0} Animators. Every Animator evaluates its controller in the editor; disable unused ones and avoid one controller per accessory.",
                    N(result.Animators));
            else if (result.Animators >= 25)
                AddAdvice(result, PerformanceSeverity.Warning, "label.performance.advice.animators.warning",
                    "Scene has {0} Animators. Check for unused or duplicate animators that can be disabled.",
                    N(result.Animators));

            if (result.Behaviours >= 2000)
                AddAdvice(result, PerformanceSeverity.Warning, "label.performance.advice.behaviours",
                    "Scene has {0} Behaviours (including MonoBehaviours and VRChat components). Many enabled components increase editor overhead and serialization time.",
                    N(result.Behaviours));

            if (result.MissingComponents > 0)
                AddAdvice(result, PerformanceSeverity.Warning, "label.performance.advice.missing",
                    "{0} component slot(s) contain missing scripts. Remove or repair them; missing scripts spam warnings and slow scene operations.",
                    N(result.MissingComponents));

            if (result.TotalTriangles >= 5000000)
                AddAdvice(result, PerformanceSeverity.Critical, "label.performance.advice.triangles.critical",
                    "Referenced meshes contain about {0} triangles. This is very heavy for a VRChat avatar and slows scene view and avatar loading.",
                    N(result.TotalTriangles));
            else if (result.TotalTriangles >= 1500000)
                AddAdvice(result, PerformanceSeverity.Warning, "label.performance.advice.triangles.warning",
                    "Referenced meshes contain about {0} triangles. Check whether hidden or unused outfits still contribute meshes.",
                    N(result.TotalTriangles));

            if (result.UniqueMaterials >= 800)
                AddAdvice(result, PerformanceSeverity.Warning, "label.performance.advice.materials",
                    "Renderers use {0} unique materials. Many materials increase draw calls and editor memory; merge atlases and reuse materials.",
                    N(result.UniqueMaterials));

            if (result.UniqueTextures >= 300)
                AddAdvice(result, PerformanceSeverity.Warning, "label.performance.advice.textures",
                    "Materials reference {0} unique textures. Oversized textures inflate memory and import time; check compression and resolution.",
                    N(result.UniqueTextures));

            if (result.MaxDepth >= 64)
                AddAdvice(result, PerformanceSeverity.Warning, "label.performance.advice.depth",
                    "Hierarchy depth reaches {0}. Deep hierarchies make transform updates and editing slower; flatten deep bone or accessory chains.",
                    N(result.MaxDepth));

            if (result.Advice.Count == 0)
                AddAdvice(result, PerformanceSeverity.Info, "label.performance.advice.ok",
                    "No threshold hints were triggered. If the editor still feels slow, check the Overview stalls and the Project Assets scan.");
        }

        private static void AddAdvice(SceneComplexityResult result, PerformanceSeverity severity, string key,
            string fallback, params object?[] args)
        {
            result.Advice.Add(new PerformanceAdvice(severity, PerformanceText.Lf(key, fallback, args)));
        }

        private static string BuildHierarchyPath(Transform? transform)
        {
            if (transform == null) return string.Empty;

            var names = new List<string>();
            for (var current = transform; current != null; current = current.parent) names.Add(current.name);

            names.Reverse();
            return string.Join("/", names);
        }

        private static double ComputeSubtreeScore(int objects, int components, int renderers, int skinned,
            long triangles, int materials) =>
            objects + components + renderers * 5.0 + skinned * 10.0 + triangles / 1000.0 + materials * 2.0;

        private static double ComputeDirectScore(int components, int renderers, int skinned, long triangles) =>
            components + renderers * 5.0 + skinned * 10.0 + triangles / 1000.0;

        private static PerformanceSeverity SubtreeSeverity(int objects, int renderers, int skinned, long triangles,
            double score)
        {
            if (objects >= 1000 || renderers >= 300 || skinned >= 40 || triangles >= 1000000 || score >= 10000.0)
                return PerformanceSeverity.Critical;
            if (objects >= 300 || renderers >= 100 || skinned >= 15 || triangles >= 300000 || score >= 2000.0)
                return PerformanceSeverity.Warning;
            return PerformanceSeverity.Info;
        }

        private static PerformanceSeverity DirectSeverity(int components, double score)
        {
            if (components >= 20 || score >= 100.0) return PerformanceSeverity.Critical;
            if (components >= 8 || score >= 30.0) return PerformanceSeverity.Warning;
            return PerformanceSeverity.Info;
        }

        private static string N(long value) => value.ToString("N0", CultureInfo.InvariantCulture);

        private void LogWarningOnce(string message)
        {
            _totalWarnings++;
            if (_loggedWarnings >= MaxLoggedWarnings) return;
            _loggedWarnings++;
            Utils.LogWarning(nameof(SceneComplexityScanner), message);
        }

        private bool UpdateProgress(string info, float progress, bool force = false)
        {
            if (_cancelled || (_cancelSource != null && _cancelSource.IsCancellationRequested))
            {
                _cancelled = true;
                return true;
            }

            var now = EditorApplication.timeSinceStartup;
            if (!force && now < _nextProgressTime) return false;

            _nextProgressTime = now + 0.05;
            if (_progressId >= 0)
            {
                try
                {
                    Progress.Report(_progressId, Mathf.Clamp01(progress), info);
                }
                catch (Exception)
                {
                }
            }

            return false;
        }

        private void FinishProgress(Progress.Status status)
        {
            var progressId = _progressId;
            _progressId = -1;
            if (progressId < 0) return;
            try
            {
                Progress.UnregisterCancelCallback(progressId);
            }
            catch (Exception)
            {
            }

            try
            {
                Progress.Finish(progressId, status);
            }
            catch (Exception)
            {
            }
        }

        private readonly struct MeshStats
        {
            internal readonly int Vertices;
            internal readonly long Triangles;

            internal MeshStats(int vertices, long triangles)
            {
                Vertices = vertices;
                Triangles = triangles;
            }
        }

        private readonly struct PendingNode
        {
            internal readonly Transform Transform;
            internal readonly int Depth;
            internal readonly int ParentIndex;

            internal PendingNode(Transform transform, int depth, int parentIndex)
            {
                Transform = transform;
                Depth = depth;
                ParentIndex = parentIndex;
            }
        }

        private sealed class NodeInfo
        {
            internal GameObject? Target;
            internal string SceneName = string.Empty;
            internal int ParentIndex;
            internal int Depth;
            internal int DirectComponents;
            internal int DirectRenderers;
            internal int DirectSkinnedRenderers;
            internal long DirectTriangles;
            internal int DirectChildren;
            internal int SubtreeObjects;
            internal int SubtreeComponents;
            internal int SubtreeRenderers;
            internal int SubtreeSkinnedRenderers;
            internal long SubtreeTriangles;
            internal int MaxDepthInSubtree;
            internal double DirectScore;
            internal double SubtreeScore;
            internal PerformanceSeverity DirectSeverity;
            internal PerformanceSeverity SubtreeSeverity;

            internal SceneRankRow ToRow(double score, PerformanceSeverity severity)
            {
                var target = Target;
                var transform = target != null ? target.transform : null;
                var title = target != null ? target.name : string.Empty;
                var maxDepth = MaxDepthInSubtree - Depth;

                return new SceneRankRow
                {
                    Target = target,
                    SceneName = SceneName,
                    Title = title,
                    HierarchyPath = BuildHierarchyPath(transform),
                    DirectComponents = DirectComponents,
                    DirectRenderers = DirectRenderers,
                    DirectSkinnedRenderers = DirectSkinnedRenderers,
                    DirectTriangles = DirectTriangles,
                    DirectChildren = DirectChildren,
                    SubtreeObjects = SubtreeObjects,
                    SubtreeComponents = SubtreeComponents,
                    SubtreeRenderers = SubtreeRenderers,
                    SubtreeSkinnedRenderers = SubtreeSkinnedRenderers,
                    SubtreeTriangles = SubtreeTriangles,
                    SubtreeMaterials = 0,
                    MaxDepth = maxDepth,
                    Score = score,
                    Severity = severity
                };
            }
        }
    }
}
