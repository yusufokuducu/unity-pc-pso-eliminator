using UnityEngine;

namespace YusufOkuducu.PcPsoEliminator.Samples
{
    /// <summary>
    /// Sample boot-scene controller demonstrating frame-budgeted progressive DX12/Vulkan PSO warmup
    /// and runtime GraphicsStateCollection cache-miss hitch logging.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PsoWarmupBootDemo : MonoBehaviour
    {
        [SerializeField] private PsoWarmupManifest warmupManifest = null;
        [SerializeField] private AsyncPsoWarmupOrchestrator orchestrator = null;

        private void Start()
        {
            if (orchestrator == null)
                orchestrator = gameObject.AddComponent<AsyncPsoWarmupOrchestrator>();

            orchestrator.OnWarmupProgress += p =>
                Debug.Log($"[PsoWarmupDemo] DX12/Vulkan PSO Prewarm Progress: {(p * 100f):F0}%");

            orchestrator.OnWarmupCompleted += () =>
                Debug.Log("[PsoWarmupDemo] All GraphicsStateCollection & SRP pass PSOs warmed up cleanly!");

            orchestrator.OnHitchDetected += hitch =>
                Debug.LogWarning(
                    $"[PsoWarmupDemo] Runtime PSO Hitch @ Frame {hitch.frameIndex}: {hitch.frameTimeMs:F1} ms " +
                    $"(Missed GSC States={hitch.attributedCacheMissStates}, Shader={hitch.attributedShaderSummary})");

            if (warmupManifest != null)
                orchestrator.BeginWarmup(warmupManifest);
        }
    }
}
