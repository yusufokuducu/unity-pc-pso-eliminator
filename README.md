# Unity PC DX12 & Vulkan PSO Stutter Eliminator (`v2.0.1`)

[![CI](https://github.com/yusufokuducu/unity-pc-pso-eliminator/actions/workflows/ci.yml/badge.svg)](https://github.com/yusufokuducu/unity-pc-pso-eliminator/actions/workflows/ci.yml)
[![Unity 2022.3+ | Unity 6](https://img.shields.io/badge/Unity-2022.3%2B%20%7C%20Unity%206000.6-black?logo=unity)](https://unity.com)
[![Version](https://img.shields.io/badge/version-2.0.1-brightgreen.svg)](CHANGELOG.md)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)

Eliminates **DirectX 12** and **Vulkan** Pipeline State Object (PSO) compilation micro-stutters on PC via **Unity 6 `GraphicsStateCollection` live tracing & cache-miss attribution**, **Build-Scene dependency + URP 17 (`Forward+` / `Deferred+`) global keyword harvesting**, **full SRP pass (`DepthOnly`, `DepthNormals`, `MotionVectors`, `ShadowCaster`) GPU-synced progressive warmup**, **virtualized UI Toolkit + `Painter2D` dashboard**, and **dual-channel Live MCP Server**.

---

## What's New in v2.0.0

- **Unity 6 `GraphicsStateCollection` & Cache-Miss Attribution (`GraphicsStatePsoTracer`)**:
  - Captures complete vertex layout + render-target + shader state via `BeginTrace()` / `EndTrace()`, warms up progressively via `JobHandle`, and inspects `cacheMissCollection` whenever a runtime frame hitch occurs so missed PSOs can be merged in one click.
- **Build-Scenes Dependency Harvester & URP 17 / HDRP Global Keyword Matrix (`SceneShaderVariantHarvester`)**:
  - Crawls only enabled `EditorBuildSettings.scenes` dependencies instead of bloating builds with unused `Assets/` materials, intersecting material keywords with active URP 17 (`_MAIN_LIGHT_SHADOWS_CASCADE`, `_ADDITIONAL_LIGHTS`, `_FORWARD_PLUS`, `_CLUSTER_LIGHT_LOOP`, `DOTS_INSTANCING_ON`) and fog keywords.
- **3-Stage Full-Pass Progressive Prewarmer (`AsyncPsoWarmupOrchestrator`)**:
  - Compiles `GraphicsStateCollection` + `ShaderVariantCollection` + offscreen static/skinned `CommandBuffer` draws across every runtime pass (`DepthNormals`, `MotionVectors`, `GBuffer`, `ShadowCaster`) with optional `AsyncGPUReadback` synchronization.
- **Dual-Channel Live MCP Server (`unity mcp` `[CliCommand]` + Secure `127.0.0.1` HTTP)** and **20,000+ Row Virtualized `MultiColumnListView` + `Painter2D` Charts**:
  - Zero-config `[CliCommand]` tools when `com.unity.pipeline` (`0.8.0-exp.1`) is installed (`pso_eliminator_harvest_build_scenes`, `pso_eliminator_inspect`, `pso_eliminator_autofix`).

---

## Installation (UPM & OpenUPM)

### Via Git URL
```text
https://github.com/yusufokuducu/unity-pc-pso-eliminator.git
```

### Via OpenUPM
```bash
openupm add com.yusufokuducu.pc-pso-eliminator
```

---

## Headless CI Quality Gates & Standalone Tests

```bash
unity -batchmode -quit -projectPath . -executeMethod YusufOkuducu.PcPsoEliminator.Editor.SceneShaderVariantHarvester.RunCiHarvest -failOnCritical
dotnet test DotNetTests~/PcPsoEliminator.Tests.csproj
```

## License

MIT License — see [LICENSE](LICENSE).
