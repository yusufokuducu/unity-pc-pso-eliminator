# Changelog

All notable changes to `com.yusufokuducu.pc-pso-eliminator` are documented in this file.

## [2.0.1] - 2026-11-27

### Fixed
- **Unity `6000.6.0f1` `GraphicsStateCollection` & `com.unity.pipeline` `0.8.0-exp.1` Verification**:
  - Pinned `versionDefines` to `com.unity.pipeline` `0.8.0-exp.1`, referenced `Unity.Pipeline.Attributes`, and fixed `[CliCommand]` attributes to the 2-argument signature with `Tags` (`pso_eliminator_harvest_build_scenes`, `pso_eliminator_inspect`, `pso_eliminator_autofix`).
  - Fixed a Stage-1 warmup infinite loop in `AsyncPsoWarmupOrchestrator` on variants-only or mismatched-platform `GraphicsStateCollection` instances where `totalGraphicsStateCount == 0` kept `isWarmedUp == false`.
  - Properly wired `WarmUpProgressively(..., traceCacheMisses)` and `WarmUp(..., traceCacheMisses)` under `UNITY_6000_5_OR_NEWER` (where `cacheMissCollection` is `null` until cache-miss tracing starts), added Unity 6000.0–6000.4 `UnityEngine.Experimental.Rendering.GraphicsStateCollection` namespace compatibility, set `qualityLevelName`/`graphicsDeviceType`/`runtimePlatform` to avoid mismatch warnings, and added `importedCacheMissCollection` support for offline player cache-miss files.
  - Updated `SceneShaderVariantHarvester` to read URP 17.5 `m_ShadowCascadeCount` and inspect primary SRP subshaders via `ShaderUtil.GetShaderData` so headless batchmode CI harvests all `DepthOnly`, `DepthNormals`, `MotionVectors`, `GBuffer`, and `ShadowCaster` passes.
  - Persisted harvested and cache-miss-merged Unity 6 `GraphicsStateCollection` assets to `.graphicsstate` files via `SaveToFile` + `AssetDatabase.ImportAsset` + persistent asset re-binding (`PersistGraphicsStateCollectionAsset`) so `PsoWarmupManifest.graphicsStateCollection` survives domain reloads and player builds instead of serializing as `{fileID: 0}`.
  - Completed pending `_activeWarmupJob` in `AsyncPsoWarmupOrchestrator.OnDestroy()` and stopped leaking throwaway `ScriptableObject` manifest instances in `PsoEliminatorMcpBridge.FindOrLoadActiveManifest()`.
  - Added missing `#pragma vertex` / `#pragma fragment` directives to EditMode test shaders and updated `.NET 8` stubs to reflect real Unity 6.5+ `cacheMissCollection` lifecycle.

## [2.0.0] - 2026-11-26

### Added
- **Unity 6 `GraphicsStateCollection` Live Tracing & Cache-Miss Hitch Attribution (`GraphicsStatePsoTracer`)**:
  - Live `BeginTrace` / `EndTrace`, `JobHandle`-backed progressive PSO warmup, runtime `cacheMissCollection` inspection, and one-click `MergeCacheMissesIntoCollection` inside `AutoFixAndOptimizeManifest`.
- **Build-Scenes Dependency Crawler & URP 17 / HDRP Global Keyword Matrix (`SceneShaderVariantHarvester`)**:
  - `HarvestBuildScenesToManifest` scans transitive `.mat` dependencies of enabled `EditorBuildSettings.scenes` (avoiding unused prototype material bloat) and intersects with active URP 17 (`Forward+`, `Deferred+`, `DOTS_INSTANCING_ON`, cascades, soft shadows) and fog global keywords.
- **Full SRP Multi-Pass & Optional `AsyncGPUReadback` Prewarmer (`AsyncPsoWarmupOrchestrator`)**:
  - Warms up all non-editor runtime shader passes (`UniversalForward`, `ShadowCaster`, `DepthOnly`, `DepthNormals`, `GBuffer`, `MotionVectors`) with optional non-blocking `AsyncGPUReadback` batch synchronization.
- **Dual-Channel Live MCP Server, Virtualized UI Toolkit & CI Gates**:
  - Unity 6 `[CliCommand]` bindings (`PsoEliminatorPipelineCommands`) + loopback `127.0.0.1` HTTP server (`PsoEliminatorMcpLiveServer`), 20,000+ row `MultiColumnListView`, Light/Dark `PsoEliminatorTheme.uss`, `Painter2D` `PsoPassDistributionChartElement`, `-failOnCritical` CI gate, `Samples~/PsoWarmupDemo`, and complete Unity `.meta` files.

### Fixed
- Fixed Unity `6000.6.0f1` compilation errors caused by non-existent `PassType.DepthOnly`, read-only `ShaderVariantCollection` test properties, `Material`/`Shader` constructors, and `FindFirstObjectByType` deprecation warnings.
- Removed the `Mathf.Min(mat.passCount, 4)` pass cap that previously skipped URP `DepthNormals` (pass 4) and `MotionVectors` (pass 7) PSOs.

## [1.2.0] - 2026-11-18
- Added UI Toolkit PassType heatmap, MCP JSON-RPC 2.0 optimizer bridge, and GitHub Actions CI.

## [1.0.0] - 2026-11-18
- Initial release.
