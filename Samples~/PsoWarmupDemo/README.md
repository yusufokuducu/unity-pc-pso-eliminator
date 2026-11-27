# PC DX12 & Vulkan PSO Warmup Boot Sample

1. Open **Window > Analysis > PC DX12 & Vulkan PSO Stutter Eliminator** and click **Harvest Build Scenes** to generate `Assets/PsoWarmupManifest.asset`.
2. Attach `PsoWarmupBootDemo` to an object in your initial loading/boot scene and assign the generated `PsoWarmupManifest`.
3. Enter Play Mode or build a DirectX 12 / Vulkan player to progressively warm up `GraphicsStateCollection`, `ShaderVariantCollection`, and full SRP multi-pass draw states (`DepthOnly`, `DepthNormals`, `MotionVectors`, `ShadowCaster`).
