# Changelog

All notable changes to `com.yusufokuducu.pc-pso-eliminator` are documented in this file.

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
