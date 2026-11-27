using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
#if UNITY_6000_0_OR_NEWER && !UNITY_6000_5_OR_NEWER
using GraphicsStateCollection = UnityEngine.Experimental.Rendering.GraphicsStateCollection;
#endif

namespace YusufOkuducu.PcPsoEliminator
{
    [Serializable]
    public struct PsoCacheMissRecord
    {
        public string shaderName;
        public uint subshaderIndex;
        public uint passIndex;
        public string[] keywords;
        public int missedGraphicsStateCount;
    }

    /// <summary>
    /// Wraps Unity 6's native GraphicsStateCollection API for live DX12/Vulkan PSO tracing,
    /// runtime cache-miss hitch attribution (cacheMissCollection), and incremental collection merging.
    /// </summary>
    public sealed class GraphicsStatePsoTracer
    {
#if UNITY_6000_0_OR_NEWER || YUSUF_DOTNET_TESTS
        private GraphicsStateCollection _activeCollection;

        public GraphicsStateCollection ActiveCollection => _activeCollection;
        public bool IsTracing => _activeCollection != null && _activeCollection.isTracing;

        public GraphicsStatePsoTracer(GraphicsStateCollection existing = null)
        {
            _activeCollection = existing ?? new GraphicsStateCollection();
        }

        public static void ConfigureForCurrentEnvironment(GraphicsStateCollection collection)
        {
            if (collection == null)
                return;

            collection.graphicsDeviceType = SystemInfo.graphicsDeviceType;
            collection.runtimePlatform = Application.platform;
            string[] qualityNames = QualitySettings.names;
            int qIdx = QualitySettings.GetQualityLevel();
            if (qualityNames != null && qIdx >= 0 && qIdx < qualityNames.Length)
                collection.qualityLevelName = qualityNames[qIdx];
        }

        public bool BeginLiveTrace()
        {
            if (_activeCollection == null)
                _activeCollection = new GraphicsStateCollection();

            ConfigureForCurrentEnvironment(_activeCollection);
            return _activeCollection.BeginTrace();
        }

        public void EndLiveTrace()
        {
            if (_activeCollection != null && _activeCollection.isTracing)
                _activeCollection.EndTrace();
        }

        public bool SaveTraceToFile(string filePath)
        {
            if (_activeCollection == null || string.IsNullOrWhiteSpace(filePath))
                return false;
            EndLiveTrace();
            return _activeCollection.SaveToFile(filePath);
        }

        /// <summary>
        /// Inspects all shader variants and graphics state counts stored in a GraphicsStateCollection.
        /// </summary>
        public static List<PsoCacheMissRecord> InspectCollectionVariants(GraphicsStateCollection collection)
        {
            var results = new List<PsoCacheMissRecord>();
            if (collection == null || collection.variantCount <= 0)
                return results;

            var variants = new List<GraphicsStateCollection.ShaderVariant>(collection.variantCount);
            collection.GetVariants(variants);

            for (int i = 0; i < variants.Count; i++)
            {
                GraphicsStateCollection.ShaderVariant v = variants[i];
                int stateCount = collection.GetGraphicsStateCountForVariant(v);
                string[] kwNames = ExtractLocalKeywordNames(v.keywords);

                results.Add(new PsoCacheMissRecord
                {
                    shaderName = v.shader != null ? v.shader.name : "<UnknownShader>",
                    subshaderIndex = v.passId.SubshaderIndex,
                    passIndex = v.passId.PassIndex,
                    keywords = kwNames,
                    missedGraphicsStateCount = stateCount
                });
            }

            return results;
        }

        /// <summary>
        /// Reads Unity 6.5+'s runtime GraphicsStateCollection.cacheMissCollection (or an imported cache-miss
        /// collection loaded from a player build) to pinpoint exact un-warmed PSOs causing DX12/Vulkan stutters.
        /// </summary>
        public static List<PsoCacheMissRecord> InspectCacheMisses(
            GraphicsStateCollection sourceCollection,
            GraphicsStateCollection externalMissCollection = null)
        {
            if (externalMissCollection != null && externalMissCollection.variantCount > 0)
                return InspectCollectionVariants(externalMissCollection);

#if UNITY_6000_5_OR_NEWER || YUSUF_DOTNET_TESTS
            if (sourceCollection == null)
                return new List<PsoCacheMissRecord>();

            return InspectCollectionVariants(sourceCollection.cacheMissCollection);
#else
            return new List<PsoCacheMissRecord>();
#endif
        }

        /// <summary>
        /// Merges runtime cache-miss PSOs (either Unity 6.5+ native cacheMissCollection or an imported player
        /// cache-miss collection) into the target GraphicsStateCollection and clears the miss log.
        /// </summary>
        public static int MergeCacheMissesIntoCollection(
            GraphicsStateCollection target,
            GraphicsStateCollection externalMissCollection = null)
        {
            if (target == null)
                return 0;

            bool usingNativeCacheMiss = false;
            GraphicsStateCollection misses = externalMissCollection;
#if UNITY_6000_5_OR_NEWER || YUSUF_DOTNET_TESTS
            if (misses == null && target.cacheMissCollection != null)
            {
                misses = target.cacheMissCollection;
                usingNativeCacheMiss = true;
            }
#endif
            if (misses == null)
                return 0;

            if (misses.isTracing)
                misses.EndTrace();

            int missedEntries = Math.Max(misses.totalGraphicsStateCount, misses.variantCount);
            if (missedEntries <= 0)
                return 0;

#if UNITY_6000_5_OR_NEWER || YUSUF_DOTNET_TESTS
            target.Append(misses);
            if (usingNativeCacheMiss)
                target.EraseCacheMissCollection();
#else
            var variants = new List<GraphicsStateCollection.ShaderVariant>(misses.variantCount);
            misses.GetVariants(variants);
            for (int i = 0; i < variants.Count; i++)
            {
                GraphicsStateCollection.ShaderVariant v = variants[i];
                if (v.shader != null)
                    target.AddVariant(v.shader, v.passId, v.keywords);
            }
#endif
            return missedEntries;
        }

        private static string[] ExtractLocalKeywordNames(LocalKeyword[] keywords)
        {
            if (keywords == null || keywords.Length == 0)
                return Array.Empty<string>();

            var list = new List<string>(keywords.Length);
            for (int i = 0; i < keywords.Length; i++)
            {
                if (!string.IsNullOrEmpty(keywords[i].name))
                    list.Add(keywords[i].name);
            }
            return list.ToArray();
        }
#else
        public bool IsTracing => false;
        public bool BeginLiveTrace() => false;
        public void EndLiveTrace() { }
        public bool SaveTraceToFile(string filePath) => false;
#endif
    }
}
