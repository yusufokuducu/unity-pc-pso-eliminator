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
            float4 vert() : SV_Position { return 0; }
            float4 frag() : SV_Target { return 0; }
            ENDHLSL
        }
        Pass
        {
            Name ""DepthOnly""
            Tags { ""LightMode"" = ""DepthOnly"" }
            HLSLPROGRAM
            float4 vert() : SV_Position { return 0; }
            float4 frag() : SV_Target { return 0; }
            ENDHLSL
        }
        Pass
        {
            Name ""DepthNormals""
            Tags { ""LightMode"" = ""DepthNormals"" }
            HLSLPROGRAM
            float4 vert() : SV_Position { return 0; }
            float4 frag() : SV_Target { return 0; }
            ENDHLSL
        }
        Pass
        {
            Name ""GBuffer""
            Tags { ""LightMode"" = ""UniversalGBuffer"" }
            HLSLPROGRAM
            float4 vert() : SV_Position { return 0; }
            float4 frag() : SV_Target { return 0; }
            ENDHLSL
        }
        Pass
        {
            Name ""MotionVectors""
            Tags { ""LightMode"" = ""MotionVectors"" }
            HLSLPROGRAM
            float4 vert() : SV_Position { return 0; }
            float4 frag() : SV_Target { return 0; }
            ENDHLSL
        }
        Pass
        {
            Name ""Meta""
            Tags { ""LightMode"" = ""Meta"" }
            HLSLPROGRAM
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
            try
            {
#if UNITY_6000_0_OR_NEWER || YUSUF_DOTNET_TESTS
                var gsc = new GraphicsStateCollection();
                gsc.cacheMissCollection.AddVariant(mat, new PassIdentifier(0u, 5u));
                manifest.graphicsStateCollection = gsc;
#endif
                var orchestrator = go.AddComponent<AsyncPsoWarmupOrchestrator>();
                orchestrator.BeginWarmup(manifest);
                // Complete warmup first
                while (!orchestrator.IsCompleted)
                    orchestrator.ExecuteFrameBudgetedWarmupStep();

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
                var gsc = new GraphicsStateCollection();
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
            try
            {
                manifest.msaaSampleCounts.Clear();
                manifest.msaaSampleCounts.AddRange(new[] { 0, 3, 4, 4 });

                manifest.hardwareDrawWarmupMaterials.Add(null);
                manifest.hardwareDrawWarmupMaterials.Add(validMat);
                manifest.hardwareDrawWarmupMaterials.Add(validMat); // duplicate

#if UNITY_6000_0_OR_NEWER || YUSUF_DOTNET_TESTS
                var gsc = new GraphicsStateCollection();
                gsc.cacheMissCollection.AddVariant(validMat, new PassIdentifier(0u, 3u));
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
                Assert.AreEqual(1, manifest.graphicsStateCollection.totalGraphicsStateCount);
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
                StringAssert.Contains(@"""version"":""2.0.0""", initRes);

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
    }
}
