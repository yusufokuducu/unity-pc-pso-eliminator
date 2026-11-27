using System;
using System.Collections.Generic;
using System.Diagnostics;
using Unity.Jobs;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
#if UNITY_6000_0_OR_NEWER && !UNITY_6000_5_OR_NEWER
using GraphicsStateCollection = UnityEngine.Experimental.Rendering.GraphicsStateCollection;
#endif

namespace YusufOkuducu.PcPsoEliminator
{
    [Serializable]
    public struct PsoHitchEvent
    {
        public int frameIndex;
        public float frameTimeMs;
        public float rollingAverageMs;
        public float spikeRatio;
        public int attributedCacheMissStates;
        public string attributedShaderSummary;
        public string graphicsDeviceType;
    }

    /// <summary>
    /// Frame-budgeted DX12/Vulkan PSO prewarmer and runtime compilation hitch detector (v2.0).
    /// Orchestrates 3 progressive stages:
    /// 1. Unity 6 GraphicsStateCollection JobHandle-backed progressive PSO warmup.
    /// 2. Legacy ShaderVariantCollection progressive shader compilation.
    /// 3. Full-pass (including URP DepthNormals & MotionVectors) multi-format offscreen CommandBuffer draw binding.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("Performance/PC Async PSO Warmup Orchestrator")]
    public sealed class AsyncPsoWarmupOrchestrator : MonoBehaviour
    {
        [Header("Manifest & Budget")]
        [SerializeField] private PsoWarmupManifest manifest;
        [SerializeField] [Range(0.5f, 16.0f)] private float frameBudgetMilliseconds = 3.5f;
        [SerializeField] private int variantsPerStep = 8;
        [SerializeField] private bool autoStartOnAwake = true;
        [SerializeField] private bool synchronizeBatchWithGpuReadback = false;

        [Header("Runtime Hitch & Cache-Miss Detection")]
        [SerializeField] private bool monitorRuntimeHitches = true;
        [SerializeField] [Range(1.8f, 5.0f)] private float hitchSpikeThresholdMultiplier = 2.5f;
        [SerializeField] private float minimumHitchDurationMs = 22.0f;

        private readonly List<PsoHitchEvent> _detectedHitches = new List<PsoHitchEvent>();
        private readonly List<RenderTexture> _dummyRenderTargets = new List<RenderTexture>();
        private Mesh _dummyQuadMesh;
        private Mesh _dummySkinnedMesh;
        private CommandBuffer _warmupCmd;
        private JobHandle _activeWarmupJob;
        private AsyncGPUReadbackRequest _pendingGpuReadback;
        private bool _waitingForGpuReadback;
        private int _currentMaterialIndex;
        private bool _isWarmingUp;
        private bool _isCompleted;
        private bool _gscStageCompleted;
        private bool _gscWarmupDispatched;
        private int _lastGscCompletedCount;
        private bool _cacheMissTraceRequested;
        private float _rollingFrameMs;
        private int _baselineFramesObserved;

        public bool IsWarmingUp => _isWarmingUp;
        public bool IsCompleted => _isCompleted;
        public IReadOnlyList<PsoHitchEvent> DetectedHitches => _detectedHitches;
        public float RollingFrameAverageMs => _rollingFrameMs;
        public int ActiveDummyRenderTargetCount => _dummyRenderTargets.Count;

        public float ProgressNormalized
        {
            get
            {
                if (_isCompleted) return 1f;
                if (manifest == null) return 0f;

                int totalGsc = 0;
                int warmedGsc = 0;
#if UNITY_6000_0_OR_NEWER || YUSUF_DOTNET_TESTS
                if (manifest.graphicsStateCollection != null)
                {
                    totalGsc = manifest.graphicsStateCollection.totalGraphicsStateCount;
                    warmedGsc = _gscStageCompleted ? totalGsc : manifest.graphicsStateCollection.completedWarmupCount;
                }
#endif
                int totalSvc = manifest.variantCollection != null ? manifest.variantCollection.variantCount : 0;
                int warmedSvc = manifest.variantCollection != null ? manifest.variantCollection.warmedUpVariantCount : 0;
                int totalMats = manifest.hardwareDrawWarmupMaterials != null ? manifest.hardwareDrawWarmupMaterials.Count : 0;
                int totalSteps = totalGsc + totalSvc + totalMats;

                if (totalSteps <= 0) return 1f;
                return Mathf.Clamp01((float)(warmedGsc + warmedSvc + _currentMaterialIndex) / totalSteps);
            }
        }

        public event Action<float> OnWarmupProgress;
        public event Action OnWarmupCompleted;
        public event Action<PsoHitchEvent> OnHitchDetected;

        private void Awake()
        {
            if (autoStartOnAwake && manifest != null)
            {
                BeginWarmup(manifest);
            }
        }

        public void BeginWarmup(PsoWarmupManifest targetManifest)
        {
            manifest = targetManifest;
            if (manifest == null)
            {
                _isCompleted = true;
                _isWarmingUp = false;
                return;
            }

            EnsureOffscreenResources();
            _currentMaterialIndex = 0;
            _isCompleted = false;
            _isWarmingUp = true;
            _gscStageCompleted = false;
            _gscWarmupDispatched = false;
            _lastGscCompletedCount = -1;
            _cacheMissTraceRequested = false;
        }

        public void CancelWarmup()
        {
            _isWarmingUp = false;
            ReleaseOffscreenResources();
        }

        public void ResetHitchDetector()
        {
            _detectedHitches.Clear();
            _rollingFrameMs = 0f;
            _baselineFramesObserved = 0;
        }

        private void Update()
        {
            if (_isWarmingUp)
            {
                ExecuteFrameBudgetedWarmupStep();
            }
            else if (monitorRuntimeHitches)
            {
                DetectRuntimePsoHitch(Time.unscaledDeltaTime * 1000f, Time.frameCount);
            }
        }

        public void ExecuteFrameBudgetedWarmupStep()
        {
            if (manifest == null)
            {
                CompleteWarmup();
                return;
            }

            long budgetTicks = (long)(Mathf.Max(0.25f, frameBudgetMilliseconds) * (Stopwatch.Frequency / 1000.0));
            long startTicks = Stopwatch.GetTimestamp();

#if UNITY_6000_0_OR_NEWER || YUSUF_DOTNET_TESTS
            // Stage 1: Native Unity 6 GraphicsStateCollection JobHandle progressive warmup
            GraphicsStateCollection gsc = manifest.graphicsStateCollection;
            if (gsc != null && !_gscStageCompleted)
            {
                if (!_activeWarmupJob.IsCompleted)
                {
                    OnWarmupProgress?.Invoke(ProgressNormalized);
                    return;
                }

                _activeWarmupJob.Complete();

                if (_gscWarmupDispatched)
                {
                    int nowCompleted = gsc.completedWarmupCount;
                    if (gsc.isWarmedUp || gsc.totalGraphicsStateCount <= 0 || nowCompleted <= _lastGscCompletedCount)
                    {
                        _gscStageCompleted = true;
                    }
                    _lastGscCompletedCount = nowCompleted;
                }

                if (!_gscStageCompleted)
                {
                    if (gsc.isWarmedUp)
                    {
#if UNITY_6000_5_OR_NEWER || YUSUF_DOTNET_TESTS
                        if (monitorRuntimeHitches && !_cacheMissTraceRequested && !gsc.isTracingCacheMisses && gsc.cacheMissCollection == null)
                        {
                            _activeWarmupJob = gsc.WarmUp(default, true);
                            _cacheMissTraceRequested = true;
                            _gscWarmupDispatched = true;
                            _lastGscCompletedCount = gsc.completedWarmupCount;
                            OnWarmupProgress?.Invoke(ProgressNormalized);
                            return;
                        }
#endif
                        _gscStageCompleted = true;
                    }
                    else if (gsc.totalGraphicsStateCount <= 0)
                    {
                        // Variants-only or empty GraphicsStateCollection: run a single warmup pass so Stage 1 never deadlocks
                        if (gsc.variantCount > 0 || monitorRuntimeHitches)
                        {
#if UNITY_6000_5_OR_NEWER || YUSUF_DOTNET_TESTS
                            bool enableMissTrace = monitorRuntimeHitches && !gsc.isTracingCacheMisses && gsc.cacheMissCollection == null;
                            _activeWarmupJob = gsc.WarmUp(default, enableMissTrace);
                            if (enableMissTrace)
                                _cacheMissTraceRequested = true;
#else
                            _activeWarmupJob = gsc.WarmUp(default);
#endif
                            _gscWarmupDispatched = true;
                            _lastGscCompletedCount = gsc.completedWarmupCount;
                            OnWarmupProgress?.Invoke(ProgressNormalized);
                            return;
                        }

                        _gscStageCompleted = true;
                    }
                    else
                    {
                        int step = Mathf.Max(1, variantsPerStep);
                        _lastGscCompletedCount = gsc.completedWarmupCount;
#if UNITY_6000_5_OR_NEWER || YUSUF_DOTNET_TESTS
                        bool isFinalBatch = (_lastGscCompletedCount + step) >= gsc.totalGraphicsStateCount;
                        bool enableMissTrace = monitorRuntimeHitches && isFinalBatch && !gsc.isTracingCacheMisses;
                        _activeWarmupJob = gsc.WarmUpProgressively(step, default, enableMissTrace);
                        if (enableMissTrace)
                            _cacheMissTraceRequested = true;
#else
                        _activeWarmupJob = gsc.WarmUpProgressively(step, default);
#endif
                        _gscWarmupDispatched = true;
                        OnWarmupProgress?.Invoke(ProgressNormalized);
                        return;
                    }
                }
            }
#endif

            // Stage 2: Progressive ShaderVariantCollection warmup
            ShaderVariantCollection svc = manifest.variantCollection;
            if (svc != null && !svc.isWarmedUp)
            {
                while (!svc.isWarmedUp && (Stopwatch.GetTimestamp() - startTicks) < budgetTicks)
                {
                    if (svc.WarmUpProgressively(Mathf.Max(1, variantsPerStep)))
                        break;
                }

                OnWarmupProgress?.Invoke(ProgressNormalized);
                return;
            }

            // Stage 3: Full-pass Hardware PSO Draw-State Binding (including DepthNormals & MotionVectors!)
            if (_waitingForGpuReadback)
            {
                if (!_pendingGpuReadback.done)
                    return;
                _waitingForGpuReadback = false;
            }

            List<Material> mats = manifest.hardwareDrawWarmupMaterials;
            if (mats != null && _currentMaterialIndex < mats.Count)
            {
                EnsureOffscreenResources();
                _warmupCmd.Clear();

                for (int rtIdx = 0; rtIdx < _dummyRenderTargets.Count; rtIdx++)
                {
                    RenderTexture targetRt = _dummyRenderTargets[rtIdx];
                    if (targetRt == null) continue;

                    _warmupCmd.SetRenderTarget(targetRt);
                    _warmupCmd.ClearRenderTarget(true, true, Color.black);
                }

                while (_currentMaterialIndex < mats.Count && (Stopwatch.GetTimestamp() - startTicks) < budgetTicks)
                {
                    Material mat = mats[_currentMaterialIndex++];
                    if (mat != null && mat.shader != null && mat.shader.isSupported)
                    {
                        int totalPasses = mat.passCount;
                        for (int rtIdx = 0; rtIdx < _dummyRenderTargets.Count; rtIdx++)
                        {
                            _warmupCmd.SetRenderTarget(_dummyRenderTargets[rtIdx]);
                            for (int p = 0; p < totalPasses; p++)
                            {
                                string passName = mat.GetPassName(p);
                                if (IsEditorOnlyShaderPass(passName))
                                    continue;

                                _warmupCmd.DrawMesh(_dummyQuadMesh, Matrix4x4.identity, mat, 0, p);
                                if (_dummySkinnedMesh != null)
                                {
                                    _warmupCmd.DrawMesh(_dummySkinnedMesh, Matrix4x4.identity, mat, 0, p);
                                }
                            }
                        }
                    }
                }

                Graphics.ExecuteCommandBuffer(_warmupCmd);
                if (synchronizeBatchWithGpuReadback && SystemInfo.supportsAsyncGPUReadback && _dummyRenderTargets.Count > 0 && _dummyRenderTargets[0] != null)
                {
                    _pendingGpuReadback = AsyncGPUReadback.Request(_dummyRenderTargets[0]);
                    _waitingForGpuReadback = true;
                }

                OnWarmupProgress?.Invoke(ProgressNormalized);

                if (_currentMaterialIndex >= mats.Count && !_waitingForGpuReadback)
                {
                    CompleteWarmup();
                }
                return;
            }

            CompleteWarmup();
        }

        public static bool IsEditorOnlyShaderPass(string passName)
        {
            if (string.IsNullOrEmpty(passName))
                return false;

            return string.Equals(passName, "Meta", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(passName, "SceneSelectionPass", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(passName, "ScenePickingPass", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(passName, "Picking", StringComparison.OrdinalIgnoreCase);
        }

        public bool DetectRuntimePsoHitch(float currentFrameMs, int frameIndex)
        {
            if (float.IsNaN(currentFrameMs) || float.IsInfinity(currentFrameMs) || currentFrameMs <= 0.01f)
                return false;

            if (_baselineFramesObserved == 0)
            {
                _rollingFrameMs = currentFrameMs;
                _baselineFramesObserved = 1;
                return false;
            }

            bool isHitch = _baselineFramesObserved >= 5 &&
                           currentFrameMs > (_rollingFrameMs * hitchSpikeThresholdMultiplier) &&
                           currentFrameMs > minimumHitchDurationMs;

            if (isHitch)
            {
                int cacheMissStates = 0;
                string shaderSummary = string.Empty;

#if UNITY_6000_0_OR_NEWER || YUSUF_DOTNET_TESTS
                if (manifest != null && (manifest.graphicsStateCollection != null || manifest.importedCacheMissCollection != null))
                {
                    List<PsoCacheMissRecord> misses = GraphicsStatePsoTracer.InspectCacheMisses(
                        manifest.graphicsStateCollection,
                        manifest.importedCacheMissCollection);
                    for (int i = 0; i < misses.Count; i++)
                        cacheMissStates += Math.Max(1, misses[i].missedGraphicsStateCount);
                    if (misses.Count > 0)
                        shaderSummary = $"{misses[0].shaderName} (Pass {misses[0].passIndex})";
                }
#endif

                var evt = new PsoHitchEvent
                {
                    frameIndex = frameIndex,
                    frameTimeMs = currentFrameMs,
                    rollingAverageMs = _rollingFrameMs,
                    spikeRatio = currentFrameMs / Mathf.Max(0.1f, _rollingFrameMs),
                    attributedCacheMissStates = cacheMissStates,
                    attributedShaderSummary = shaderSummary,
                    graphicsDeviceType = SystemInfo.graphicsDeviceType.ToString()
                };
                _detectedHitches.Add(evt);
                OnHitchDetected?.Invoke(evt);
            }

            _baselineFramesObserved++;
            _rollingFrameMs = Mathf.Lerp(_rollingFrameMs, Mathf.Min(currentFrameMs, _rollingFrameMs * 1.5f), 0.08f);
            return isHitch;
        }

        private void CompleteWarmup()
        {
            _activeWarmupJob.Complete();
            _isWarmingUp = false;
            _isCompleted = true;
            ReleaseOffscreenResources();
            OnWarmupProgress?.Invoke(1f);
            OnWarmupCompleted?.Invoke();
        }

        private void EnsureOffscreenResources()
        {
            if (_dummyRenderTargets.Count == 0)
            {
                List<PsoRenderTargetProfile> profiles = (manifest != null && manifest.renderTargetProfiles != null && manifest.renderTargetProfiles.Count > 0)
                    ? manifest.renderTargetProfiles
                    : new List<PsoRenderTargetProfile> { PsoRenderTargetProfile.SdrR8G8B8A8_UNorm };

                List<int> msaaCounts = (manifest != null && manifest.msaaSampleCounts != null && manifest.msaaSampleCounts.Count > 0)
                    ? manifest.msaaSampleCounts
                    : new List<int> { 1 };

                var createdCombos = new HashSet<int>();

                for (int i = 0; i < profiles.Count; i++)
                {
                    GraphicsFormat fmt = MapProfileToGraphicsFormat(profiles[i]);
                    for (int m = 0; m < msaaCounts.Count; m++)
                    {
                        int validMsaa = SanitizeMsaaSampleCount(msaaCounts[m]);
                        int comboKey = ((int)profiles[i] << 8) | validMsaa;
                        if (!createdCombos.Add(comboKey))
                            continue;

                        var rt = new RenderTexture(4, 4, 24, fmt)
                        {
                            name = $"PSO_Warmup_DummyRT_{profiles[i]}_MSAA{validMsaa}x",
                            antiAliasing = validMsaa,
                            hideFlags = HideFlags.HideAndDontSave
                        };
                        rt.Create();
                        _dummyRenderTargets.Add(rt);
                    }
                }
            }

            if (_dummyQuadMesh == null)
            {
                _dummyQuadMesh = new Mesh
                {
                    name = "PSO_Warmup_DummyStaticTriangle",
                    hideFlags = HideFlags.HideAndDontSave,
                    vertices = new[] { Vector3.zero, Vector3.up * 0.01f, Vector3.right * 0.01f },
                    normals = new[] { Vector3.back, Vector3.back, Vector3.back },
                    tangents = new[] { new Vector4(1, 0, 0, 1), new Vector4(1, 0, 0, 1), new Vector4(1, 0, 0, 1) },
                    uv = new[] { Vector2.zero, Vector2.up, Vector2.right },
                    uv2 = new[] { Vector2.zero, Vector2.up, Vector2.right },
                    colors = new[] { Color.black, Color.black, Color.black },
                    triangles = new[] { 0, 1, 2 }
                };
            }

            if (_dummySkinnedMesh == null)
            {
                var bw = new BoneWeight { boneIndex0 = 0, weight0 = 1f };
                _dummySkinnedMesh = new Mesh
                {
                    name = "PSO_Warmup_DummySkinnedTriangle",
                    hideFlags = HideFlags.HideAndDontSave,
                    vertices = new[] { Vector3.zero, Vector3.up * 0.01f, Vector3.right * 0.01f },
                    normals = new[] { Vector3.back, Vector3.back, Vector3.back },
                    tangents = new[] { new Vector4(1, 0, 0, 1), new Vector4(1, 0, 0, 1), new Vector4(1, 0, 0, 1) },
                    uv = new[] { Vector2.zero, Vector2.up, Vector2.right },
                    uv2 = new[] { Vector2.zero, Vector2.up, Vector2.right },
                    colors = new[] { Color.black, Color.black, Color.black },
                    boneWeights = new[] { bw, bw, bw },
                    bindposes = new[] { Matrix4x4.identity },
                    triangles = new[] { 0, 1, 2 }
                };
            }

            if (_warmupCmd == null)
            {
                _warmupCmd = new CommandBuffer { name = "AsyncPsoWarmupPass" };
            }
        }

        public static int SanitizeMsaaSampleCount(int samples)
        {
            if (samples >= 8) return 8;
            if (samples >= 4) return 4;
            if (samples >= 2) return 2;
            return 1;
        }

        private static GraphicsFormat MapProfileToGraphicsFormat(PsoRenderTargetProfile profile)
        {
            switch (profile)
            {
                case PsoRenderTargetProfile.HdrR16G16B16A16_SFloat:
                    return GraphicsFormat.R16G16B16A16_SFloat;
                case PsoRenderTargetProfile.HdrB10G11R11_UFloatPack32:
                    return GraphicsFormat.B10G11R11_UFloatPack32;
                default:
                    return GraphicsFormat.R8G8B8A8_UNorm;
            }
        }

        private void ReleaseOffscreenResources()
        {
            _activeWarmupJob.Complete();
            if (_warmupCmd != null)
            {
                _warmupCmd.Dispose();
                _warmupCmd = null;
            }
            for (int i = 0; i < _dummyRenderTargets.Count; i++)
            {
                RenderTexture rt = _dummyRenderTargets[i];
                if (rt != null)
                {
                    rt.Release();
                    DestroyImmediate(rt);
                }
            }
            _dummyRenderTargets.Clear();

            if (_dummyQuadMesh != null)
            {
                DestroyImmediate(_dummyQuadMesh);
                _dummyQuadMesh = null;
            }

            if (_dummySkinnedMesh != null)
            {
                DestroyImmediate(_dummySkinnedMesh);
                _dummySkinnedMesh = null;
            }
        }

        private void OnDestroy()
        {
#if UNITY_6000_0_OR_NEWER || YUSUF_DOTNET_TESTS
            _activeWarmupJob.Complete();
#endif
#if UNITY_6000_5_OR_NEWER || YUSUF_DOTNET_TESTS
            if (manifest != null && manifest.graphicsStateCollection != null &&
                manifest.graphicsStateCollection.isTracingCacheMisses &&
                manifest.graphicsStateCollection.cacheMissCollection != null)
            {
                manifest.graphicsStateCollection.cacheMissCollection.EndTrace();
            }
#endif
            ReleaseOffscreenResources();
        }
    }
}
