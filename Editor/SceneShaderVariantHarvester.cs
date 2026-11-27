using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
#if UNITY_6000_0_OR_NEWER && !UNITY_6000_5_OR_NEWER
using GraphicsStateCollection = UnityEngine.Experimental.Rendering.GraphicsStateCollection;
#endif

namespace YusufOkuducu.PcPsoEliminator.Editor
{
    /// <summary>
    /// Crawls Build Scenes (EditorBuildSettings.scenes + recursive dependencies), active URP 17 / HDRP
    /// global keyword matrices, and all SRP shader passes (including DepthOnly, DepthNormals, MotionVectors, GBuffer)
    /// to construct lean, accurate ShaderVariantCollection + Unity 6 GraphicsStateCollection manifests.
    /// </summary>
    public static class SceneShaderVariantHarvester
    {
        private static readonly PassType[] CandidatePassTypes =
        {
            PassType.ScriptableRenderPipeline,
            PassType.ScriptableRenderPipelineDefaultUnlit,
            PassType.ShadowCaster,
            PassType.MotionVectors,
            PassType.Deferred,
            PassType.ForwardBase,
            PassType.ForwardAdd,
            PassType.Meta
        };

        /// <summary>
        /// Batchmode / CI entrypoint:
        /// unity -batchmode -quit -projectPath . -executeMethod YusufOkuducu.PcPsoEliminator.Editor.SceneShaderVariantHarvester.RunCiHarvest -failOnCritical
        /// </summary>
        public static void RunCiHarvest()
        {
            string[] args = Environment.GetCommandLineArgs();
            ParseCliOptions(args, out bool failOnCritical, out bool allProjectMaterials);

            PsoWarmupManifest manifest = allProjectMaterials
                ? HarvestProjectMaterialsToManifest()
                : HarvestBuildScenesToManifest();

            string logDir = Path.Combine(Directory.GetCurrentDirectory(), "Logs");
            if (!Directory.Exists(logDir))
                Directory.CreateDirectory(logDir);

            string mdPath = Path.Combine(logDir, "PsoWarmupManifestReport.md");
            string jsonPath = Path.Combine(logDir, "PsoWarmupMcpReport.json");
            File.WriteAllText(mdPath, manifest.ExportManifestReportToMarkdown(), Encoding.UTF8);
            File.WriteAllText(jsonPath, PsoEliminatorMcpBridge.ExportManifestMcpReportToJson(manifest), Encoding.UTF8);

            bool passedGate = EvaluateCiQualityGate(manifest, out string failureReason);
            Debug.Log(
                $"[PcPsoEliminator CI] Harvested {manifest.harvestedRecords.Count} PSO variants across " +
                $"{manifest.uniqueShaderCount} shaders and {manifest.uniqueMaterialCount} materials ({manifest.harvestScopeSummary}). GatePassed={passedGate}. Report saved to {mdPath}");

            if (failOnCritical && !passedGate)
            {
                Debug.LogError($"[PcPsoEliminator CI] Quality gate failed: {failureReason}");
                if (Application.isBatchMode)
                    EditorApplication.Exit(1);
            }
        }

        public static bool EvaluateCiQualityGate(PsoWarmupManifest manifest, out string failureReason)
        {
            failureReason = string.Empty;
            if (manifest == null)
            {
                failureReason = "Manifest is null.";
                return false;
            }

            if (manifest.hardwareDrawWarmupMaterials != null)
            {
                for (int i = 0; i < manifest.hardwareDrawWarmupMaterials.Count; i++)
                {
                    Material m = manifest.hardwareDrawWarmupMaterials[i];
                    if (m == null || m.shader == null || !m.shader.isSupported)
                    {
                        failureReason = "Manifest contains null or unsupported hardware warmup Material references.";
                        return false;
                    }
                }
            }

            return true;
        }

        public static void ParseCliOptions(string[] args, out bool failOnCritical, out bool allProjectMaterials)
        {
            failOnCritical = false;
            allProjectMaterials = false;
            if (args == null) return;

            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], "-failOnCritical", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(args[i], "--fail-on-critical", StringComparison.OrdinalIgnoreCase))
                {
                    failOnCritical = true;
                }
                else if (string.Equals(args[i], "-allProjectMaterials", StringComparison.OrdinalIgnoreCase))
                {
                    allProjectMaterials = true;
                }
            }
        }

        public static string RunMcpAuditJson()
        {
            PsoWarmupManifest manifest = HarvestBuildScenesToManifest();
            string json = PsoEliminatorMcpBridge.ExportManifestMcpReportToJson(manifest);

            string logDir = Path.Combine(Directory.GetCurrentDirectory(), "Logs");
            if (!Directory.Exists(logDir))
                Directory.CreateDirectory(logDir);

            string jsonPath = Path.Combine(logDir, "PsoWarmupMcpReport.json");
            File.WriteAllText(jsonPath, json, Encoding.UTF8);
            Debug.Log($"[PcPsoEliminator MCP] Exported structured JSON PSO manifest report to {jsonPath}");
            return json;
        }

        /// <summary>
        /// Harvests ONLY Materials transitively referenced by enabled EditorBuildSettings.scenes
        /// (preventing unused prototype/test materials in Assets/ from bloating player builds).
        /// Falls back to full-project scan if no enabled build scenes are configured.
        /// </summary>
        public static PsoWarmupManifest HarvestBuildScenesToManifest(
            string manifestAssetPath = "Assets/PsoWarmupManifest.asset",
            string svcAssetPath = "Assets/HarvestedShaderVariants.shadervariants",
            ScriptableObject overridePipelineAsset = null)
        {
            EditorBuildSettingsScene[] buildScenes = EditorBuildSettings.scenes;
            var enabledScenePaths = new List<string>();
            if (buildScenes != null)
            {
                for (int i = 0; i < buildScenes.Length; i++)
                {
                    if (buildScenes[i] != null && buildScenes[i].enabled && !string.IsNullOrEmpty(buildScenes[i].path))
                        enabledScenePaths.Add(buildScenes[i].path);
                }
            }

            if (enabledScenePaths.Count == 0)
            {
                return HarvestProjectMaterialsToManifest(manifestAssetPath, svcAssetPath, overridePipelineAsset);
            }

            string[] depPaths = AssetDatabase.GetDependencies(enabledScenePaths.ToArray(), true);
            var materials = new List<Material>();
            var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (depPaths != null)
            {
                for (int i = 0; i < depPaths.Length; i++)
                {
                    string p = depPaths[i];
                    if (string.IsNullOrEmpty(p) || !p.EndsWith(".mat", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (!seenPaths.Add(p))
                        continue;

                    Material m = AssetDatabase.LoadAssetAtPath<Material>(p);
                    if (m != null && m.shader != null)
                        materials.Add(m);
                }
            }

            List<string> globalKeywords = ExtractActivePipelineGlobalKeywords(overridePipelineAsset);
            PsoWarmupManifest manifest = BuildManifestFromMaterials(
                materials,
                manifestAssetPath,
                svcAssetPath,
                globalKeywords,
                $"BuildScenes({enabledScenePaths.Count})");
            return manifest;
        }

        public static PsoWarmupManifest HarvestProjectMaterialsToManifest(
            string manifestAssetPath = "Assets/PsoWarmupManifest.asset",
            string svcAssetPath = "Assets/HarvestedShaderVariants.shadervariants",
            ScriptableObject overridePipelineAsset = null)
        {
            string[] matGuids = AssetDatabase.FindAssets("t:Material");
            var materials = new List<Material>(matGuids != null ? matGuids.Length : 0);

            if (matGuids != null)
            {
                for (int i = 0; i < matGuids.Length; i++)
                {
                    string path = AssetDatabase.GUIDToAssetPath(matGuids[i]);
                    Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
                    if (m != null && m.shader != null)
                        materials.Add(m);
                }
            }

            List<string> globalKeywords = ExtractActivePipelineGlobalKeywords(overridePipelineAsset);
            return BuildManifestFromMaterials(materials, manifestAssetPath, svcAssetPath, globalKeywords, "AllProjectAssets");
        }

        /// <summary>
        /// Inspects the active URP 17 (UniversalRenderPipelineAsset + UniversalRendererData) or HDRP (HDRenderPipelineAsset)
        /// asset via reflection to derive the active global shader keyword matrix for PC PSO warmup.
        /// </summary>
        public static List<string> ExtractActivePipelineGlobalKeywords(ScriptableObject overridePipelineAsset = null)
        {
            var keywords = new List<string>();
            var unique = new HashSet<string>(StringComparer.Ordinal);

            void AddKw(string kw)
            {
                if (!string.IsNullOrEmpty(kw) && unique.Add(kw))
                    keywords.Add(kw);
            }

            ScriptableObject pipeline = overridePipelineAsset != null
                ? overridePipelineAsset
                : GraphicsSettings.currentRenderPipeline;

            if (pipeline != null)
            {
                Type t = pipeline.GetType();
                string typeName = t.Name;
                const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

                if (typeName.IndexOf("UniversalRenderPipelineAsset", StringComparison.Ordinal) >= 0)
                {
                    bool mainShadows = ReadBool(pipeline, t, flags, "supportsMainLightShadows", "m_MainLightShadowsSupported", true);
                    int cascades = ReadInt(pipeline, t, flags, "shadowCascadeCount", "m_ShadowCascadeCount",
                        ReadInt(pipeline, t, flags, "mainLightShadowCascadesCount", "m_MainLightShadowCascadesCount", 4));
                    if (mainShadows)
                    {
                        AddKw(cascades > 1 ? "_MAIN_LIGHT_SHADOWS_CASCADE" : "_MAIN_LIGHT_SHADOWS");
                    }

                    int addLightsMode = ReadInt(pipeline, t, flags, "additionalLightsRenderingMode", "m_AdditionalLightsRenderingMode", 1);
                    if (addLightsMode == 1) // PerPixel
                        AddKw("_ADDITIONAL_LIGHTS");

                    bool addShadows = ReadBool(pipeline, t, flags, "supportsAdditionalLightShadows", "m_AdditionalLightShadowsSupported", false);
                    if (addShadows)
                        AddKw("_ADDITIONAL_LIGHT_SHADOWS");

                    bool softShadows = ReadBool(pipeline, t, flags, "supportsSoftShadows", "m_SoftShadowsSupported", true);
                    if (softShadows)
                        AddKw("_SHADOWS_SOFT");

                    int grdMode = ReadInt(pipeline, t, flags, "gpuResidentDrawerMode", "m_GPUResidentDrawerMode", 0);
                    if (grdMode != 0)
                        AddKw("DOTS_INSTANCING_ON");

                    // Check UniversalRendererData renderingMode for Forward+ (2) / Deferred+ (3) cluster light loop
                    FieldInfo rendererListField = t.GetField("m_RendererDataList", flags);
                    if (rendererListField?.GetValue(pipeline) is IList rendererList)
                    {
                        for (int r = 0; r < rendererList.Count; r++)
                        {
                            object rd = rendererList[r];
                            if (rd == null) continue;
                            int renderingMode = ReadInt(rd, rd.GetType(), flags, "renderingMode", "m_RenderingMode", 0);
                            if (renderingMode == 2 || renderingMode == 3) // ForwardPlus or DeferredPlus
                            {
                                AddKw("_CLUSTER_LIGHT_LOOP");
                                AddKw("_FORWARD_PLUS");
                            }
                            if (renderingMode == 1 || renderingMode == 3)
                            {
                                AddKw("_GBUFFER_NORMALS_OCT");
                            }
                        }
                    }
                }
                else if (typeName.IndexOf("HDRenderPipelineAsset", StringComparison.Ordinal) >= 0)
                {
                    // HDRP PC global pipeline keywords
                    int hdrpGrd = ReadInt(pipeline, t, flags, "gpuResidentDrawerMode", "m_GPUResidentDrawerMode", 0);
                    if (hdrpGrd != 0)
                        AddKw("DOTS_INSTANCING_ON");
                    AddKw("SHADOW_HIGH");
                    AddKw("LIGHTLOOP_DISABLE_TILE_AND_CLUSTER");
                }
            }

            if (RenderSettings.fog)
            {
                switch (RenderSettings.fogMode)
                {
                    case FogMode.Linear: AddKw("FOG_LINEAR"); break;
                    case FogMode.Exponential: AddKw("FOG_EXP"); break;
                    case FogMode.ExponentialSquared: AddKw("FOG_EXP2"); break;
                }
            }

            keywords.Sort(StringComparer.Ordinal);
            return keywords;
        }

        public static PsoWarmupManifest BuildManifestFromMaterials(
            IReadOnlyList<Material> materials,
            string manifestAssetPath,
            string svcAssetPath,
            IReadOnlyList<string> activeGlobalKeywords = null,
            string scopeSummary = "AllProjectAssets")
        {
            var svc = !string.IsNullOrEmpty(svcAssetPath)
                ? AssetDatabase.LoadAssetAtPath<ShaderVariantCollection>(svcAssetPath)
                : null;

            if (svc == null)
            {
                svc = new ShaderVariantCollection();
                if (!string.IsNullOrEmpty(svcAssetPath))
                    AssetDatabase.CreateAsset(svc, svcAssetPath);
            }
            else
            {
                svc.Clear();
            }

            var manifest = !string.IsNullOrEmpty(manifestAssetPath)
                ? AssetDatabase.LoadAssetAtPath<PsoWarmupManifest>(manifestAssetPath)
                : null;

            if (manifest == null)
            {
                manifest = ScriptableObject.CreateInstance<PsoWarmupManifest>();
                if (!string.IsNullOrEmpty(manifestAssetPath))
                    AssetDatabase.CreateAsset(manifest, manifestAssetPath);
            }

#if UNITY_6000_0_OR_NEWER || YUSUF_DOTNET_TESTS
            if (manifest.graphicsStateCollection == null)
            {
                manifest.graphicsStateCollection = new GraphicsStateCollection
                {
                    name = "HarvestedGraphicsStateCollection"
                };
            }
            else
            {
                manifest.graphicsStateCollection.ClearVariants();
            }
            GraphicsStatePsoTracer.ConfigureForCurrentEnvironment(manifest.graphicsStateCollection);
#endif

            manifest.variantCollection = svc;
            manifest.harvestScopeSummary = scopeSummary ?? "BuildScenes";
            manifest.hardwareDrawWarmupMaterials.Clear();
            manifest.harvestedRecords.Clear();
            manifest.activePipelineGlobalKeywords.Clear();
            if (activeGlobalKeywords != null)
            {
                for (int i = 0; i < activeGlobalKeywords.Count; i++)
                {
                    if (!string.IsNullOrWhiteSpace(activeGlobalKeywords[i]))
                        manifest.activePipelineGlobalKeywords.Add(activeGlobalKeywords[i].Trim());
                }
            }

            GlobalKeyword[] globalKwStructs = BuildGlobalKeywordArray(manifest.activePipelineGlobalKeywords);

            var uniqueShaders = new HashSet<Shader>();
            var seenVariantKeys = new HashSet<string>(StringComparer.Ordinal);
            var lightModeTag = new ShaderTagId("LightMode");

            if (materials != null)
            {
                for (int i = 0; i < materials.Count; i++)
                {
                    Material mat = materials[i];
                    if (mat == null || mat.shader == null || !mat.shader.isSupported)
                        continue;

                    if (mat.shader.name.StartsWith("Hidden/", StringComparison.Ordinal))
                        continue;

                    uniqueShaders.Add(mat.shader);
                    manifest.hardwareDrawWarmupMaterials.Add(mat);

                    string[] combinedKeywords = CombineMaterialAndGlobalKeywords(mat.shader, mat.shaderKeywords, manifest.activePipelineGlobalKeywords);
                    string matPath = AssetDatabase.GetAssetPath(mat);

                    // 1. Inspect all concrete shader passes (including URP DepthOnly, DepthNormals, MotionVectors, HDRP GBuffer/DepthForwardOnly).
                    // Use ShaderUtil.GetShaderData when available so headless/batchmode CI inspects the primary SRP SubShader (Sub[0])
                    // instead of Unity's 1-pass NullGfxDevice fallback SubShader.
                    uint targetSubshaderIdx = 0u;
                    int shaderPassCount = mat.passCount;
                    ShaderData shaderData = ShaderUtil.GetShaderData(mat.shader);
                    ShaderData.Subshader primarySubshader = null;
                    if (shaderData != null && shaderData.SubshaderCount > 0)
                    {
                        int bestSub = Math.Max(0, Math.Min(shaderData.SubshaderCount - 1, shaderData.ActiveSubshaderIndex));
                        ShaderData.Subshader activeSub = shaderData.GetSubshader(bestSub);
                        int bestCount = activeSub != null ? activeSub.PassCount : 0;
                        if (bestCount <= 1 && shaderData.SubshaderCount > 1)
                        {
                            for (int si = 0; si < shaderData.SubshaderCount; si++)
                            {
                                ShaderData.Subshader candidate = shaderData.GetSubshader(si);
                                int cCount = candidate != null ? candidate.PassCount : 0;
                                if (cCount > bestCount)
                                {
                                    bestCount = cCount;
                                    bestSub = si;
                                }
                            }
                        }
                        primarySubshader = shaderData.GetSubshader(bestSub);
                        if (primarySubshader != null && primarySubshader.PassCount > 0)
                        {
                            targetSubshaderIdx = (uint)bestSub;
                            shaderPassCount = primarySubshader.PassCount;
                        }
                    }

                    for (int pIdx = 0; pIdx < shaderPassCount; pIdx++)
                    {
                        string passName;
                        string lightModeName;
                        if (primarySubshader != null)
                        {
                            ShaderData.Pass sdPass = primarySubshader.GetPass(pIdx);
                            if (sdPass == null || sdPass.IsGrabPass)
                                continue;
                            passName = sdPass.Name ?? string.Empty;
                            ShaderTagId sdLm = sdPass.FindTagValue(lightModeTag);
                            lightModeName = !string.IsNullOrEmpty(sdLm.name) ? sdLm.name : passName;
                        }
                        else
                        {
                            passName = mat.GetPassName(pIdx);
                            ShaderTagId lmVal = mat.shader.FindPassTagValue(pIdx, lightModeTag);
                            lightModeName = !string.IsNullOrEmpty(lmVal.name) ? lmVal.name : passName;
                        }

                        if (AsyncPsoWarmupOrchestrator.IsEditorOnlyShaderPass(passName) ||
                            AsyncPsoWarmupOrchestrator.IsEditorOnlyShaderPass(lightModeName))
                            continue;

                        PassType mappedPassType = MapLightModeToPassType(lightModeName);
                        var record = new HarvestedVariantRecord
                        {
                            shaderName = mat.shader.name,
                            passType = mappedPassType,
                            lightModePassName = lightModeName ?? string.Empty,
                            passIndex = pIdx,
                            keywords = combinedKeywords,
                            sourceAssetPath = matPath
                        };

                        if (seenVariantKeys.Add(record.GetCanonicalKey()))
                        {
                            manifest.harvestedRecords.Add(record);
                        }

#if UNITY_6000_0_OR_NEWER || YUSUF_DOTNET_TESTS
                        var passIdentifier = new PassIdentifier(targetSubshaderIdx, (uint)pIdx);
                        if (globalKwStructs.Length > 0)
                            manifest.graphicsStateCollection.AddVariant(mat, passIdentifier, globalKwStructs);
                        else
                            manifest.graphicsStateCollection.AddVariant(mat, passIdentifier);
#endif
                    }

                    // 2. Also populate legacy ShaderVariantCollection across valid Unity PassTypes
                    for (int p = 0; p < CandidatePassTypes.Length; p++)
                    {
                        PassType pt = CandidatePassTypes[p];
                        try
                        {
                            var variant = new ShaderVariantCollection.ShaderVariant(mat.shader, pt, combinedKeywords);
                            svc.Add(variant);

                            var fallbackRec = new HarvestedVariantRecord
                            {
                                shaderName = mat.shader.name,
                                passType = pt,
                                lightModePassName = string.Empty,
                                passIndex = 0,
                                keywords = combinedKeywords,
                                sourceAssetPath = matPath
                            };
                            if (seenVariantKeys.Add(fallbackRec.GetCanonicalKey()))
                            {
                                manifest.harvestedRecords.Add(fallbackRec);
                            }
                        }
                        catch (ArgumentException)
                        {
                            // PassType + keyword combination does not exist in this shader; safely skip
                        }
                    }
                }
            }

            manifest.DeduplicateAndSortRecords();
            manifest.uniqueShaderCount = uniqueShaders.Count;
            manifest.uniqueMaterialCount = manifest.hardwareDrawWarmupMaterials.Count;
            manifest.lastHarvestTimestampUtc = DateTime.UtcNow.ToString("O");

#if UNITY_6000_0_OR_NEWER || YUSUF_DOTNET_TESTS
            PersistGraphicsStateCollectionAsset(manifest, manifestAssetPath);
#endif

            EditorUtility.SetDirty(svc);
            EditorUtility.SetDirty(manifest);
            AssetDatabase.SaveAssets();

            return manifest;
        }

#if UNITY_6000_0_OR_NEWER || YUSUF_DOTNET_TESTS
        /// <summary>
        /// Persists an in-memory or modified Unity 6 GraphicsStateCollection to a project-relative `.graphicsstate`
        /// file, imports it via AssetDatabase, and re-binds the persistent asset reference on the manifest so it
        /// survives domain reloads and player builds instead of serializing as `{fileID: 0}`.
        /// </summary>
        public static bool PersistGraphicsStateCollectionAsset(
            PsoWarmupManifest manifest,
            string preferredManifestAssetPath = null)
        {
            if (manifest == null || manifest.graphicsStateCollection == null)
                return false;

            string gscAssetPath = AssetDatabase.GetAssetPath(manifest.graphicsStateCollection);
            if (string.IsNullOrEmpty(gscAssetPath) || !gscAssetPath.EndsWith(".graphicsstate", StringComparison.OrdinalIgnoreCase))
            {
                if (!string.IsNullOrEmpty(manifest.graphicsStateFilePath) &&
                    manifest.graphicsStateFilePath.EndsWith(".graphicsstate", StringComparison.OrdinalIgnoreCase))
                {
                    gscAssetPath = manifest.graphicsStateFilePath.Replace('\\', '/');
                }
                else
                {
                    string baseManifestPath = !string.IsNullOrEmpty(preferredManifestAssetPath)
                        ? preferredManifestAssetPath
                        : AssetDatabase.GetAssetPath(manifest);

                    if (string.IsNullOrEmpty(baseManifestPath))
                        return false;

                    gscAssetPath = Path.ChangeExtension(baseManifestPath, ".graphicsstate").Replace('\\', '/');
                }
            }

            string fullDiskPath = Path.IsPathRooted(gscAssetPath)
                ? gscAssetPath
                : Path.Combine(Directory.GetCurrentDirectory(), gscAssetPath);

#if !YUSUF_DOTNET_TESTS
            string dir = Path.GetDirectoryName(fullDiskPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);
#endif

            GraphicsStateCollection current = manifest.graphicsStateCollection;
            if (!current.SaveToFile(fullDiskPath))
                return false;

            manifest.graphicsStateFilePath = gscAssetPath;
            AssetDatabase.ImportAsset(gscAssetPath, ImportAssetOptions.ForceUpdate);

            GraphicsStateCollection imported = AssetDatabase.LoadAssetAtPath<GraphicsStateCollection>(gscAssetPath);
            if (imported != null && !ReferenceEquals(imported, current))
            {
                manifest.graphicsStateCollection = imported;
                if (!EditorUtility.IsPersistent(current))
                    UnityEngine.Object.DestroyImmediate(current, false);
            }

            return true;
        }
#endif

        public static PassType MapLightModeToPassType(string lightMode)
        {
            if (string.IsNullOrEmpty(lightMode))
                return PassType.ScriptableRenderPipeline;

            if (string.Equals(lightMode, "ShadowCaster", StringComparison.OrdinalIgnoreCase))
                return PassType.ShadowCaster;
            if (string.Equals(lightMode, "MotionVectors", StringComparison.OrdinalIgnoreCase))
                return PassType.MotionVectors;
            if (string.Equals(lightMode, "Meta", StringComparison.OrdinalIgnoreCase))
                return PassType.Meta;
            if (string.Equals(lightMode, "SRPDefaultUnlit", StringComparison.OrdinalIgnoreCase))
                return PassType.ScriptableRenderPipelineDefaultUnlit;
            if (string.Equals(lightMode, "ForwardBase", StringComparison.OrdinalIgnoreCase))
                return PassType.ForwardBase;
            if (string.Equals(lightMode, "ForwardAdd", StringComparison.OrdinalIgnoreCase))
                return PassType.ForwardAdd;
            if (string.Equals(lightMode, "Deferred", StringComparison.OrdinalIgnoreCase))
                return PassType.Deferred;

            return PassType.ScriptableRenderPipeline;
        }

        private static string[] CombineMaterialAndGlobalKeywords(
            Shader shader,
            string[] materialKeywords,
            List<string> globalKeywords)
        {
            var combined = new List<string>();
            if (materialKeywords != null)
                combined.AddRange(materialKeywords);

            if (globalKeywords != null && shader != null)
            {
                LocalKeywordSpace space = shader.keywordSpace;
                for (int i = 0; i < globalKeywords.Count; i++)
                {
                    string gkw = globalKeywords[i];
                    if (!string.IsNullOrEmpty(gkw) && space.FindKeyword(gkw).isValid)
                        combined.Add(gkw);
                }
            }

            return HarvestedVariantRecord.NormalizeKeywords(combined.ToArray());
        }

        private static GlobalKeyword[] BuildGlobalKeywordArray(List<string> names)
        {
            if (names == null || names.Count == 0)
                return Array.Empty<GlobalKeyword>();

            var arr = new GlobalKeyword[names.Count];
            for (int i = 0; i < names.Count; i++)
                arr[i] = GlobalKeyword.Create(names[i]);
            return arr;
        }

        private static bool ReadBool(object obj, Type t, BindingFlags flags, string propName, string fieldName, bool fallback)
        {
            PropertyInfo p = t.GetProperty(propName, flags);
            if (p != null && p.PropertyType == typeof(bool))
                return (bool)p.GetValue(obj);
            FieldInfo f = t.GetField(fieldName, flags);
            if (f != null && f.FieldType == typeof(bool))
                return (bool)f.GetValue(obj);
            return fallback;
        }

        private static int ReadInt(object obj, Type t, BindingFlags flags, string propName, string fieldName, int fallback)
        {
            PropertyInfo p = t.GetProperty(propName, flags);
            if (p != null && (p.PropertyType == typeof(int) || p.PropertyType.IsEnum))
                return Convert.ToInt32(p.GetValue(obj));
            FieldInfo f = t.GetField(fieldName, flags);
            if (f != null && (f.FieldType == typeof(int) || f.FieldType.IsEnum))
                return Convert.ToInt32(f.GetValue(obj));
            return fallback;
        }
    }
}
