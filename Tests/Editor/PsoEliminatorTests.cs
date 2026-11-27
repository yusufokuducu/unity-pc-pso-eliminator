using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
#if UNITY_6000_0_OR_NEWER && !UNITY_6000_5_OR_NEWER
using GraphicsStateCollection = UnityEngine.Experimental.Rendering.GraphicsStateCollection;
#endif
using YusufOkuducu.PcPsoEliminator.Editor;

namespace YusufOkuducu.PcPsoEliminator.Tests
{
    public sealed class PsoEliminatorTests
    {
        private sealed class MockUniversalRendererData
        {
            public int m_RenderingMode = 2; // ForwardPlus
        }

        private sealed class MockUniversalRenderPipelineAsset : RenderPipelineAsset
        {
            public bool m_MainLightShadowsSupported = true;
            public int m_MainLightShadowCascadesCount = 4;
            public int m_AdditionalLightsRenderingMode = 1;
            public bool m_AdditionalLightShadowsSupported = true;
            public bool m_SoftShadowsSupported = true;
            public int m_GPUResidentDrawerMode = 1;
            public object[] m_RendererDataList = { new MockUniversalRendererData() };

            protected override RenderPipeline CreatePipeline() => null;
        }

        private const string MultiPassUrpTestShaderSource = @"
Shader ""Custom/PsoTestMultiPassLit""
{
    SubShader
    {
        Pass
        {
            Name ""UniversalForward""
            Tags { ""LightMode"" = ""UniversalForward"" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile _ _FORWARD_PLUS
            #pragma multi_compile _ DOTS_INSTANCING_ON
            #pragma shader_feature_local _NORMALMAP
            float4 vert() : SV_Position { return 0; }
            float4 frag() : SV_Target { return 1; }
            ENDHLSL
        }
        Pass
        {
            Name ""ShadowCaster""
            Tags { ""LightMode"" = ""ShadowCaster"" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            float4 vert() : SV_Position { return 0; }
            float4 frag() : SV_Target { return 0; }
            ENDHLSL
        }
        Pass
        {
            Name ""DepthOnly""
            Tags { ""LightMode"" = ""DepthOnly"" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            float4 vert() : SV_Position { return 0; }
            float4 frag() : SV_Target { return 0; }
            ENDHLSL
        }
        Pass
        {
            Name ""DepthNormals""
            Tags { ""LightMode"" = ""DepthNormals"" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            float4 vert() : SV_Position { return 0; }
            float4 frag() : SV_Target { return 0; }
            ENDHLSL
        }
        Pass
        {
            Name ""GBuffer""
            Tags { ""LightMode"" = ""UniversalGBuffer"" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            float4 vert() : SV_Position { return 0; }
            float4 frag() : SV_Target { return 0; }
            ENDHLSL
        }
        Pass
        {
            Name ""MotionVectors""
            Tags { ""LightMode"" = ""MotionVectors"" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            float4 vert() : SV_Position { return 0; }
            float4 frag() : SV_Target { return 0; }
            ENDHLSL
        }
        Pass
        {
            Name ""Meta""
            Tags { ""LightMode"" = ""Meta"" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            float4 vert() : SV_Position { return 0; }
            float4 frag() : SV_Target { return 0; }
            ENDHLSL
        }
    }
}";

        [Test]
        public void RuntimeHitchDetector_FlagsSevereFrameSpikeAndAttributesCacheMisses()
        {
            var go = new GameObject("TestOrchestrator");
            var manifest = ScriptableObject.CreateInstance<PsoWarmupManifest>();
            Shader testShader = ShaderUtil.CreateShaderAsset(MultiPassUrpTestShaderSource, false);
            var mat = new Material(testShader);
#if UNITY_6000_0_OR_NEWER || YUSUF_DOTNET_TESTS
            GraphicsStateCollection gsc = null;
            GraphicsStateCollection importedMisses = null;
#endif
            try
            {
#if UNITY_6000_0_OR_NEWER || YUSUF_DOTNET_TESTS
                gsc = new GraphicsStateCollection();
                GraphicsStatePsoTracer.ConfigureForCurrentEnvironment(gsc);
#if UNITY_6000_5_OR_NEWER || YUSUF_DOTNET_TESTS
                gsc.WarmUp(default, true).Complete();
                if (gsc.cacheMissCollection != null)
                {
                    gsc.cacheMissCollection.AddVariant(mat, new PassIdentifier(0u, 5u));
                }
                else
#endif
                {
                    importedMisses = new GraphicsStateCollection();
                    GraphicsStatePsoTracer.ConfigureForCurrentEnvironment(importedMisses);
                    importedMisses.AddVariant(mat, new PassIdentifier(0u, 5u));
                    manifest.importedCacheMissCollection = importedMisses;
                }
                manifest.graphicsStateCollection = gsc;
#endif
                var orchestrator = go.AddComponent<AsyncPsoWarmupOrchestrator>();
                orchestrator.BeginWarmup(manifest);
                // Complete warmup first
                int warmupSafety = 0;
                while (!orchestrator.IsCompleted && warmupSafety++ < 64)
                    orchestrator.ExecuteFrameBudgetedWarmupStep();
                Assert.IsTrue(orchestrator.IsCompleted, "Warmup orchestrator should complete without deadlocking on variants-only GraphicsStateCollection.");

                for (int i = 0; i < 30; i++)
                {
                    Assert.IsFalse(orchestrator.DetectRuntimePsoHitch(8.3f, i));
                }

                bool spikeDetected = orchestrator.DetectRuntimePsoHitch(45.0f, 31);
                Assert.IsTrue(spikeDetected);
                Assert.AreEqual(1, orchestrator.DetectedHitches.Count);
                Assert.Greater(orchestrator.DetectedHitches[0].spikeRatio, 4.0f);
#if UNITY_6000_0_OR_NEWER || YUSUF_DOTNET_TESTS
                Assert.AreEqual(1, orchestrator.DetectedHitches[0].attributedCacheMissStates);
                StringAssert.Contains("PsoTestMultiPassLit", orchestrator.DetectedHitches[0].attributedShaderSummary);
#endif
            }
            finally
            {
#if UNITY_6000_5_OR_NEWER || YUSUF_DOTNET_TESTS
                if (gsc != null)
                {
                    if (gsc.cacheMissCollection != null && gsc.cacheMissCollection.isTracing)
                        gsc.cacheMissCollection.EndTrace();
                    gsc.EraseCacheMissCollection();
                }
#endif
#if UNITY_6000_0_OR_NEWER || YUSUF_DOTNET_TESTS
                if (importedMisses != null) UnityEngine.Object.DestroyImmediate(importedMisses);
                if (gsc != null) UnityEngine.Object.DestroyImmediate(gsc);
#endif
                UnityEngine.Object.DestroyImmediate(mat);
                UnityEngine.Object.DestroyImmediate(testShader);
                UnityEngine.Object.DestroyImmediate(manifest);
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void RuntimeHitchDetector_AdaptsTo60FpsBaselineAndRejectsNaNOrEarlyFrames()
        {
            var go = new GameObject("TestOrchestrator60Fps");
            try
            {
                var orchestrator = go.AddComponent<AsyncPsoWarmupOrchestrator>();

                Assert.IsFalse(orchestrator.DetectRuntimePsoHitch(float.NaN, 0));
                Assert.IsFalse(orchestrator.DetectRuntimePsoHitch(-10f, 1));
                Assert.IsFalse(orchestrator.DetectRuntimePsoHitch(float.PositiveInfinity, 2));

                Assert.IsFalse(orchestrator.DetectRuntimePsoHitch(16.67f, 3));
                Assert.AreEqual(16.67f, orchestrator.RollingFrameAverageMs, 0.01f);
                Assert.IsFalse(orchestrator.DetectRuntimePsoHitch(25.0f, 4));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void Manifest_DeduplicatesVariantsCanonicallyIncludingLightModeAndComputesFingerprint()
        {
            var manifest = ScriptableObject.CreateInstance<PsoWarmupManifest>();
            try
            {
                manifest.harvestedRecords.Add(new HarvestedVariantRecord
                {
                    shaderName = "  Universal Render Pipeline/Lit  ",
                    passType = PassType.ScriptableRenderPipeline,
                    lightModePassName = "UniversalForward",
                    keywords = new[] { " _NORMALMAP ", "", null, "_MAIN_LIGHT_SHADOWS", "_NORMALMAP" },
                    sourceAssetPath = "Assets/MatA.mat"
                });
                manifest.harvestedRecords.Add(new HarvestedVariantRecord
                {
                    shaderName = "Universal Render Pipeline/Lit",
                    passType = PassType.ScriptableRenderPipeline,
                    lightModePassName = "UniversalForward",
                    keywords = new[] { "_MAIN_LIGHT_SHADOWS", "_NORMALMAP" },
                    sourceAssetPath = "Assets/MatB.mat"
                });
                manifest.harvestedRecords.Add(new HarvestedVariantRecord
                {
                    shaderName = "Universal Render Pipeline/Lit",
                    passType = PassType.ScriptableRenderPipeline,
                    lightModePassName = "DepthNormals",
                    keywords = new[] { "_NORMALMAP" },
                    sourceAssetPath = "Assets/MatA.mat"
                });
                manifest.harvestedRecords.Add(new HarvestedVariantRecord
                {
                    shaderName = "Universal Render Pipeline/Lit",
                    passType = PassType.MotionVectors,
                    lightModePassName = "MotionVectors",
                    keywords = Array.Empty<string>(),
                    sourceAssetPath = "Assets/MatA.mat"
                });

                int removed = manifest.DeduplicateAndSortRecords();
                Assert.AreEqual(1, removed);
                Assert.AreEqual(3, manifest.harvestedRecords.Count);

                string fp1 = manifest.ComputeDriverAndManifestFingerprint("NVIDIA RTX 4080", "560.94", "Direct3D12");
                string fp2 = manifest.ComputeDriverAndManifestFingerprint("NVIDIA RTX 4080", "560.94", "Direct3D12");
                string fpDriverChanged = manifest.ComputeDriverAndManifestFingerprint("NVIDIA RTX 4080", "561.09", "Direct3D12");

                Assert.AreEqual(fp1, fp2);
                Assert.AreNotEqual(fp1, fpDriverChanged);

                manifest.msaaSampleCounts.Add(4);
                string fpMsaaChanged = manifest.ComputeDriverAndManifestFingerprint("NVIDIA RTX 4080", "560.94", "Direct3D12");
                Assert.AreNotEqual(fp1, fpMsaaChanged);

                string md = manifest.ExportManifestReportToMarkdown();
                StringAssert.Contains("DepthNormals", md);
                StringAssert.Contains("MotionVectors", md);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(manifest);
            }
        }

        [Test]
        public void AsyncWarmupOrchestrator_WarmsAllRuntimePassesIncludingDepthNormalsAndMotionVectors()
        {
            var go = new GameObject("TestWarmupOrchestrator");
            var manifest = ScriptableObject.CreateInstance<PsoWarmupManifest>();
            Shader multiPassShader = ShaderUtil.CreateShaderAsset(MultiPassUrpTestShaderSource, false);
            var mat = new Material(multiPassShader) { name = "TestMultiPassLit" };
            var svc = new ShaderVariantCollection();
#if UNITY_6000_0_OR_NEWER || YUSUF_DOTNET_TESTS
            GraphicsStateCollection gsc = null;
#endif
            try
            {
                manifest.renderTargetProfiles.Clear();
                manifest.renderTargetProfiles.Add(PsoRenderTargetProfile.SdrR8G8B8A8_UNorm);
                manifest.renderTargetProfiles.Add(PsoRenderTargetProfile.HdrR16G16B16A16_SFloat);

                manifest.msaaSampleCounts.Clear();
                manifest.msaaSampleCounts.Add(1);
                manifest.msaaSampleCounts.Add(4);

                svc.Add(new ShaderVariantCollection.ShaderVariant(multiPassShader, PassType.ScriptableRenderPipeline));
                manifest.variantCollection = svc;

#if UNITY_6000_0_OR_NEWER || YUSUF_DOTNET_TESTS
                gsc = new GraphicsStateCollection();
                GraphicsStatePsoTracer.ConfigureForCurrentEnvironment(gsc);
                gsc.AddVariant(mat, new PassIdentifier(0u, 0u));
                manifest.graphicsStateCollection = gsc;
#endif
                manifest.hardwareDrawWarmupMaterials.Add(mat);

                // Verify 7 passes exist (6 runtime + 1 Meta editor-only pass)
                Assert.AreEqual(7, mat.passCount);
                Assert.IsTrue(AsyncPsoWarmupOrchestrator.IsEditorOnlyShaderPass("Meta"));
                Assert.IsFalse(AsyncPsoWarmupOrchestrator.IsEditorOnlyShaderPass("DepthNormals"));
                Assert.IsFalse(AsyncPsoWarmupOrchestrator.IsEditorOnlyShaderPass("MotionVectors"));

                var orchestrator = go.AddComponent<AsyncPsoWarmupOrchestrator>();
                orchestrator.BeginWarmup(manifest);

                Assert.IsTrue(orchestrator.IsWarmingUp);
                Assert.AreEqual(4, orchestrator.ActiveDummyRenderTargetCount);

                int safetySteps = 0;
                while (!orchestrator.IsCompleted && safetySteps++ < 12)
                {
                    orchestrator.ExecuteFrameBudgetedWarmupStep();
                }

                Assert.IsTrue(orchestrator.IsCompleted);
                Assert.IsFalse(orchestrator.IsWarmingUp);
                Assert.AreEqual(1f, orchestrator.ProgressNormalized, 0.001f);
                Assert.AreEqual(0, orchestrator.ActiveDummyRenderTargetCount);
            }
            finally
            {
#if UNITY_6000_5_OR_NEWER || YUSUF_DOTNET_TESTS
                if (gsc != null)
                {
                    if (gsc.cacheMissCollection != null && gsc.cacheMissCollection.isTracing)
                        gsc.cacheMissCollection.EndTrace();
                    gsc.EraseCacheMissCollection();
                }
#endif
#if UNITY_6000_0_OR_NEWER || YUSUF_DOTNET_TESTS
                if (gsc != null) UnityEngine.Object.DestroyImmediate(gsc);
#endif
                UnityEngine.Object.DestroyImmediate(svc);
                UnityEngine.Object.DestroyImmediate(mat);
                UnityEngine.Object.DestroyImmediate(multiPassShader);
                UnityEngine.Object.DestroyImmediate(manifest);
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void Harvester_ExtractsUrp17ForwardPlusGlobalKeywordMatrixAndHarvestsAllSrpPasses()
        {
            var mockUrp = ScriptableObject.CreateInstance<MockUniversalRenderPipelineAsset>();
            Shader shader = ShaderUtil.CreateShaderAsset(MultiPassUrpTestShaderSource, false);
            var mat = new Material(shader)
            {
                name = "HeroArmorMat",
                shaderKeywords = new[] { "_NORMALMAP" }
            };
            bool prevFog = RenderSettings.fog;
            try
            {
                RenderSettings.fog = true;
                RenderSettings.fogMode = FogMode.ExponentialSquared;

                List<string> globalKws = SceneShaderVariantHarvester.ExtractActivePipelineGlobalKeywords(mockUrp);
                CollectionAssert.Contains(globalKws, "_MAIN_LIGHT_SHADOWS_CASCADE");
                CollectionAssert.Contains(globalKws, "_ADDITIONAL_LIGHTS");
                CollectionAssert.Contains(globalKws, "_ADDITIONAL_LIGHT_SHADOWS");
                CollectionAssert.Contains(globalKws, "_SHADOWS_SOFT");
                CollectionAssert.Contains(globalKws, "DOTS_INSTANCING_ON");
                CollectionAssert.Contains(globalKws, "_CLUSTER_LIGHT_LOOP");
                CollectionAssert.Contains(globalKws, "_FORWARD_PLUS");
                CollectionAssert.Contains(globalKws, "FOG_EXP2");

                PsoWarmupManifest manifest = SceneShaderVariantHarvester.BuildManifestFromMaterials(
                    new[] { mat },
                    manifestAssetPath: null,
                    svcAssetPath: null,
                    activeGlobalKeywords: globalKws,
                    scopeSummary: "UnitTestBuildScenes");

                Assert.AreEqual(1, manifest.uniqueShaderCount);
                Assert.AreEqual(1, manifest.uniqueMaterialCount);
                Assert.AreEqual("UnitTestBuildScenes", manifest.harvestScopeSummary);

                PsoManifestHeatmapSummary heatmap = PsoEliminatorMcpBridge.ComputeManifestHeatmap(manifest);
                Assert.GreaterOrEqual(heatmap.depthOnlyPassCount, 2); // DepthOnly + DepthNormals
                Assert.GreaterOrEqual(heatmap.motionVectorsPassCount, 1);
                Assert.GreaterOrEqual(heatmap.shadowCasterPassCount, 1);
#if UNITY_6000_0_OR_NEWER || YUSUF_DOTNET_TESTS
                Assert.GreaterOrEqual(heatmap.graphicsStateCount, 6);
#endif
                Assert.IsTrue(SceneShaderVariantHarvester.EvaluateCiQualityGate(manifest, out _));
            }
            finally
            {
                RenderSettings.fog = prevFog;
                UnityEngine.Object.DestroyImmediate(mat);
                UnityEngine.Object.DestroyImmediate(shader);
                UnityEngine.Object.DestroyImmediate(mockUrp);
            }
        }

        [Test]
        public void McpBridge_AutoFixManifest_MergesCacheMissesDeduplicatesAndPrunesInvalidMaterials()
        {
            var manifest = ScriptableObject.CreateInstance<PsoWarmupManifest>();
            Shader validShader = ShaderUtil.CreateShaderAsset(MultiPassUrpTestShaderSource, false);
            var validMat = new Material(validShader) { name = "ValidMat" };
#if UNITY_6000_0_OR_NEWER || YUSUF_DOTNET_TESTS
            GraphicsStateCollection gsc = null;
            GraphicsStateCollection importedMisses = null;
#endif
            try
            {
                manifest.msaaSampleCounts.Clear();
                manifest.msaaSampleCounts.AddRange(new[] { 0, 3, 4, 4 });

                manifest.hardwareDrawWarmupMaterials.Add(null);
                manifest.hardwareDrawWarmupMaterials.Add(validMat);
                manifest.hardwareDrawWarmupMaterials.Add(validMat); // duplicate

#if UNITY_6000_0_OR_NEWER || YUSUF_DOTNET_TESTS
                gsc = new GraphicsStateCollection();
                GraphicsStatePsoTracer.ConfigureForCurrentEnvironment(gsc);
#if UNITY_6000_5_OR_NEWER || YUSUF_DOTNET_TESTS
                gsc.WarmUp(default, true).Complete();
                if (gsc.cacheMissCollection != null)
                {
                    gsc.cacheMissCollection.AddVariant(validMat, new PassIdentifier(0u, 3u));
                }
                else
#endif
                {
                    importedMisses = new GraphicsStateCollection();
                    GraphicsStatePsoTracer.ConfigureForCurrentEnvironment(importedMisses);
                    importedMisses.AddVariant(validMat, new PassIdentifier(0u, 3u));
                    manifest.importedCacheMissCollection = importedMisses;
                }
                manifest.graphicsStateCollection = gsc;
#endif

                manifest.harvestedRecords.Add(new HarvestedVariantRecord
                {
                    shaderName = "Universal Render Pipeline/Lit",
                    passType = PassType.ScriptableRenderPipeline,
                    keywords = new[] { "_B", "_A" }
                });
                manifest.harvestedRecords.Add(new HarvestedVariantRecord
                {
                    shaderName = "Universal Render Pipeline/Lit",
                    passType = PassType.ScriptableRenderPipeline,
                    keywords = new[] { "_A", "_B" }
                });

                PsoManifestAutoFixReport fix = PsoEliminatorMcpBridge.AutoFixAndOptimizeManifest(manifest);

                Assert.IsTrue(fix.modified);
                Assert.AreEqual(1, fix.duplicateVariantsRemoved);
                Assert.AreEqual(2, fix.invalidMaterialsRemoved);
#if UNITY_6000_0_OR_NEWER || YUSUF_DOTNET_TESTS
                Assert.AreEqual(1, fix.cacheMissesMerged);
                Assert.AreEqual(1, Math.Max(manifest.graphicsStateCollection.totalGraphicsStateCount, manifest.graphicsStateCollection.variantCount));
#endif
                Assert.AreEqual(1, manifest.harvestedRecords.Count);
                Assert.AreEqual(1, manifest.hardwareDrawWarmupMaterials.Count);
                CollectionAssert.AreEqual(new[] { 1, 2, 4 }, manifest.msaaSampleCounts);

                // CI gate fails if null material is injected
                manifest.hardwareDrawWarmupMaterials.Add(null);
                Assert.IsFalse(SceneShaderVariantHarvester.EvaluateCiQualityGate(manifest, out string gateErr));
                StringAssert.Contains("null or unsupported", gateErr);
            }
            finally
            {
#if UNITY_6000_5_OR_NEWER || YUSUF_DOTNET_TESTS
                if (gsc != null)
                {
                    if (gsc.cacheMissCollection != null && gsc.cacheMissCollection.isTracing)
                        gsc.cacheMissCollection.EndTrace();
                    gsc.EraseCacheMissCollection();
                }
#endif
#if UNITY_6000_0_OR_NEWER || YUSUF_DOTNET_TESTS
                if (importedMisses != null) UnityEngine.Object.DestroyImmediate(importedMisses);
                if (gsc != null) UnityEngine.Object.DestroyImmediate(gsc);
#endif
                UnityEngine.Object.DestroyImmediate(validMat);
                UnityEngine.Object.DestroyImmediate(validShader);
                UnityEngine.Object.DestroyImmediate(manifest);
            }
        }

        [Test]
        public void McpBridge_And_LiveLoopbackServer_EnforceNotificationsResourcesAndAuthSecurity()
        {
            var manifest = ScriptableObject.CreateInstance<PsoWarmupManifest>();
            try
            {
                manifest.harvestedRecords.Add(new HarvestedVariantRecord
                {
                    shaderName = "Universal Render Pipeline/Lit",
                    passType = PassType.ShadowCaster,
                    keywords = new[] { "_SHADOWS_SOFT" }
                });

                string initRes = PsoEliminatorMcpBridge.HandleJsonRpcRequest(
                    @"{""jsonrpc"":""2.0"",""id"":1,""method"":""initialize""}", manifest);
                StringAssert.Contains(@"""protocolVersion"":""2024-11-05""", initRes);
                StringAssert.Contains(@"""version"":""2.0.1""", initRes);

                Assert.AreEqual(string.Empty, PsoEliminatorMcpBridge.HandleJsonRpcRequest(
                    @"{""jsonrpc"":""2.0"",""method"":""notifications/initialized""}", manifest));

                StringAssert.Contains(@"""result"":{}", PsoEliminatorMcpBridge.HandleJsonRpcRequest(
                    @"{""jsonrpc"":""2.0"",""id"":2,""method"":""ping""}", manifest));

                StringAssert.Contains(PsoEliminatorMcpBridge.LatestReportResourceUri, PsoEliminatorMcpBridge.HandleJsonRpcRequest(
                    @"{""jsonrpc"":""2.0"",""id"":3,""method"":""resources/list""}", manifest));

                Task.Run(async () =>
                {
                    using (var server = new PsoEliminatorMcpLiveServer(dispatchDirectlyOnBackgroundThreadForTests: true))
                    {
                        server.Start(0, "pso-token-xyz");
                        using (var http = new HttpClient())
                        {
                            var unauth = await http.PostAsync(
                                server.EndpointUrl,
                                new StringContent(@"{""jsonrpc"":""2.0"",""id"":1,""method"":""ping""}", Encoding.UTF8, "application/json"));
                            Assert.AreEqual(HttpStatusCode.Unauthorized, unauth.StatusCode);

                            var badOrigin = new HttpRequestMessage(HttpMethod.Post, server.EndpointUrl)
                            {
                                Content = new StringContent(@"{""jsonrpc"":""2.0"",""id"":1,""method"":""ping""}", Encoding.UTF8, "application/json")
                            };
                            badOrigin.Headers.Add("Authorization", "Bearer pso-token-xyz");
                            badOrigin.Headers.Add("Origin", "https://attacker.invalid");
                            var badResp = await http.SendAsync(badOrigin);
                            Assert.AreEqual(HttpStatusCode.Forbidden, badResp.StatusCode);

                            var okReq = new HttpRequestMessage(HttpMethod.Post, server.EndpointUrl)
                            {
                                Content = new StringContent(@"{""jsonrpc"":""2.0"",""id"":4,""method"":""tools/list""}", Encoding.UTF8, "application/json")
                            };
                            okReq.Headers.Add("Authorization", "Bearer pso-token-xyz");
                            var okResp = await http.SendAsync(okReq);
                            Assert.AreEqual(HttpStatusCode.OK, okResp.StatusCode);
                            string body = await okResp.Content.ReadAsStringAsync();
                            StringAssert.Contains("pso_eliminator.harvest_build_scenes", body);
                            StringAssert.Contains("pso_eliminator.inspect_cache_misses", body);
                        }
                    }
                }).GetAwaiter().GetResult();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(manifest);
            }
        }

        [Test]
        public void UiToolkitWindow_SupportsVirtualized20kVariantsPainterChartAndFiltering()
        {
            var manifest = ScriptableObject.CreateInstance<PsoWarmupManifest>();
            var win = ScriptableObject.CreateInstance<PsoEliminatorWindow>();
            try
            {
                manifest.harvestedRecords.Add(new HarvestedVariantRecord
                {
                    shaderName = "Universal Render Pipeline/Lit",
                    passType = PassType.ScriptableRenderPipeline,
                    lightModePassName = "DepthNormals",
                    keywords = new[] { "_NORMALMAP" }
                });
                manifest.harvestedRecords.Add(new HarvestedVariantRecord
                {
                    shaderName = "Custom/FoliageWind",
                    passType = PassType.MotionVectors,
                    lightModePassName = "MotionVectors",
                    keywords = new[] { "_ALPHATEST_ON" }
                });

                win.CreateGUI();
                Assert.Greater(win.rootVisualElement.childCount, 0);
                Assert.IsNotNull(win.VirtualizedTableView);

                win.SetActiveManifest(manifest);
                Assert.AreEqual(2, win.GetFilteredRecords().Count);

                win.SetPassTypeFilter(PassType.MotionVectors);
                Assert.AreEqual(1, win.GetFilteredRecords().Count);
                Assert.AreEqual("Custom/FoliageWind", win.GetFilteredRecords()[0].shaderName);

                win.SetPassTypeFilter(null);
                win.SetSearchFilter("DepthNormals");
                Assert.AreEqual(1, win.GetFilteredRecords().Count);

                // 20,000 variant stress test on virtualized MultiColumnListView
                for (int i = 0; i < 19998; i++)
                {
                    manifest.harvestedRecords.Add(new HarvestedVariantRecord
                    {
                        shaderName = $"Synthetic/Shader_{i}",
                        passType = PassType.ScriptableRenderPipeline,
                        lightModePassName = "UniversalForward",
                        keywords = Array.Empty<string>()
                    });
                }
                win.SetSearchFilter(string.Empty);
                Assert.AreEqual(20000, win.VirtualizedTableView.itemsSource.Count);
                Assert.IsNotNull(typeof(SceneShaderVariantHarvester).GetMethod("RunMcpAuditJson", Type.EmptyTypes));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(win);
                UnityEngine.Object.DestroyImmediate(manifest);
            }
        }

        [Test]
        public void Harvester_PersistsGraphicsStateCollectionToGraphicsStateFileAcrossReload()
        {
#if UNITY_6000_0_OR_NEWER || YUSUF_DOTNET_TESTS
            Shader testShader = ShaderUtil.CreateShaderAsset(MultiPassUrpTestShaderSource, false);
            var mat = new Material(testShader) { name = "PersistTestMat" };
            string tempDir = "Assets/_PsoEliminatorTempPersistTest";
            string manifestPath = tempDir + "/PersistTestManifest.asset";
            string svcPath = tempDir + "/PersistTestVariants.shadervariants";
            string gscPath = tempDir + "/PersistTestManifest.graphicsstate";
            PsoWarmupManifest manifest = null;

            try
            {
#if !YUSUF_DOTNET_TESTS
                string absDir = System.IO.Path.Combine(System.IO.Directory.GetCurrentDirectory(), tempDir);
                if (!System.IO.Directory.Exists(absDir))
                    System.IO.Directory.CreateDirectory(absDir);
                AssetDatabase.ImportAsset(tempDir, ImportAssetOptions.ForceUpdate);
#endif
                manifest = SceneShaderVariantHarvester.BuildManifestFromMaterials(
                    new[] { mat },
                    manifestAssetPath: manifestPath,
                    svcAssetPath: svcPath,
                    activeGlobalKeywords: new[] { "_MAIN_LIGHT_SHADOWS_CASCADE" },
                    scopeSummary: "PersistReloadTest");

                Assert.IsNotNull(manifest.graphicsStateCollection);
                Assert.AreEqual(gscPath, manifest.graphicsStateFilePath);
                Assert.Greater(manifest.graphicsStateCollection.variantCount, 0);

#if !YUSUF_DOTNET_TESTS
                string absGsc = System.IO.Path.Combine(System.IO.Directory.GetCurrentDirectory(), gscPath);
                Assert.IsTrue(System.IO.File.Exists(absGsc), "Expected .graphicsstate file on disk.");
                Assert.IsTrue(EditorUtility.IsPersistent(manifest.graphicsStateCollection), "Manifest must reference persistent imported .graphicsstate asset.");

                int expectedVariants = manifest.graphicsStateCollection.variantCount;
                Resources.UnloadAsset(manifest);
                PsoWarmupManifest reloaded = AssetDatabase.LoadAssetAtPath<PsoWarmupManifest>(manifestPath);
                Assert.IsNotNull(reloaded);
                Assert.IsNotNull(reloaded.graphicsStateCollection, "graphicsStateCollection must survive asset reload instead of serializing as {fileID: 0}.");
                Assert.AreEqual(expectedVariants, reloaded.graphicsStateCollection.variantCount);
#endif
            }
            finally
            {
#if !YUSUF_DOTNET_TESTS
                AssetDatabase.DeleteAsset(tempDir);
#else
                if (manifest != null)
                {
                    if (manifest.graphicsStateCollection != null) UnityEngine.Object.DestroyImmediate(manifest.graphicsStateCollection);
                    if (manifest.variantCollection != null) UnityEngine.Object.DestroyImmediate(manifest.variantCollection);
                    UnityEngine.Object.DestroyImmediate(manifest);
                }
#endif
                UnityEngine.Object.DestroyImmediate(mat);
                UnityEngine.Object.DestroyImmediate(testShader);
            }
#endif
        }
    }
}
