using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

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

        public bool BeginLiveTrace()
        {
            if (_activeCollection == null)
                _activeCollection = new GraphicsStateCollection();

            _activeCollection.graphicsDeviceType = SystemInfo.graphicsDeviceType;
            _activeCollection.runtimePlatform = Application.platform;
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
        /// Reads Unity 6's runtime GraphicsStateCollection.cacheMissCollection to pinpoint exact
        /// un-warmed PSOs that caused DX12/Vulkan compilation stutters during gameplay.
        /// </summary>
        public static List<PsoCacheMissRecord> InspectCacheMisses(GraphicsStateCollection sourceCollection)
        {
            var results = new List<PsoCacheMissRecord>();
            if (sourceCollection == null)
                return results;

            GraphicsStateCollection misses = sourceCollection.cacheMissCollection;
            if (misses == null || misses.variantCount <= 0)
                return results;

            var variants = new List<GraphicsStateCollection.ShaderVariant>(misses.variantCount);
            misses.GetVariants(variants);

            for (int i = 0; i < variants.Count; i++)
            {
                GraphicsStateCollection.ShaderVariant v = variants[i];
                int stateCount = misses.GetGraphicsStateCountForVariant(v);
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
        /// Merges any runtime cache-miss PSOs into the target GraphicsStateCollection and clears the miss log.
        /// </summary>
        public static int MergeCacheMissesIntoCollection(GraphicsStateCollection target)
        {
            if (target == null || target.cacheMissCollection == null)
                return 0;

            int missedStates = target.cacheMissCollection.totalGraphicsStateCount;
            if (missedStates <= 0)
                return 0;

            target.Append(target.cacheMissCollection);
            target.EraseCacheMissCollection();
            return missedStates;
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
