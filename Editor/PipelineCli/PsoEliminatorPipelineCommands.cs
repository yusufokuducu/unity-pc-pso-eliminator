#if YUSUF_UNITY_PIPELINE_CLI
using Unity.Pipeline.Commands;

namespace YusufOkuducu.PcPsoEliminator.Editor.PipelineCli
{
    public static class PsoEliminatorPipelineCommands
    {
        [CliCommand("pso_eliminator", "harvest_build_scenes", "Harvest DX12/Vulkan PSO variants & Unity 6 GraphicsStateCollection from enabled Build Scenes", MainThreadRequired = true)]
        public static string HarvestBuildScenes()
        {
            PsoWarmupManifest manifest = SceneShaderVariantHarvester.HarvestBuildScenesToManifest();
            return PsoEliminatorMcpBridge.ExportManifestMcpReportToJson(manifest);
        }

        [CliCommand("pso_eliminator", "inspect", "Inspect the active PsoWarmupManifest, driver fingerprint, and PassType heatmap", MainThreadRequired = true)]
        public static string InspectManifest()
        {
            return PsoEliminatorMcpBridge.HandleJsonRpcRequest(
                @"{""jsonrpc"":""2.0"",""id"":1,""method"":""tools/call"",""params"":{""name"":""pso_eliminator.inspect_manifest""}}");
        }

        [CliCommand("pso_eliminator", "autofix", "Deduplicate variants, sanitize MSAA/RenderTarget profiles, and prune invalid materials", MainThreadRequired = true)]
        public static string AutoFixManifest()
        {
            return PsoEliminatorMcpBridge.HandleJsonRpcRequest(
                @"{""jsonrpc"":""2.0"",""id"":1,""method"":""tools/call"",""params"":{""name"":""pso_eliminator.autofix_manifest""}}");
        }
    }
}
#endif
