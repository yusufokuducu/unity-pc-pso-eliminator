using System;
using System.Collections;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Unity.Jobs;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace Unity.Jobs
{
    public struct JobHandle
    {
        public bool IsCompleted => true;
        public void Complete() { }
    }
}

namespace UnityEngine
{
    [Flags]
    public enum HideFlags
    {
        None = 0,
        HideAndDontSave = 61
    }

    public enum RuntimePlatform
    {
        WindowsEditor = 7,
        WindowsPlayer = 2,
        LinuxPlayer = 13
    }

    public enum FogMode
    {
        Linear = 1,
        Exponential = 2,
        ExponentialSquared = 3
    }

    public class Object
    {
        public string name { get; set; } = string.Empty;
        public HideFlags hideFlags { get; set; }
        public static void DestroyImmediate(Object obj, bool allowDestroyingAssets = false) { }
        public static T FindFirstObjectByType<T>() where T : Object => null;
        public static T FindAnyObjectByType<T>() where T : Object => null;
    }

    public class ScriptableObject : Object
    {
        public static T CreateInstance<T>() where T : ScriptableObject, new() => new T();
    }

    public class Component : Object
    {
        public GameObject gameObject { get; set; }
    }

    public class MonoBehaviour : Component { }

    public sealed class GameObject : Object
    {
        public GameObject() { }
        public GameObject(string name) { this.name = name; }
        public T AddComponent<T>() where T : Component, new() => new T { gameObject = this };
    }

    public sealed class Shader : Object
    {
        internal readonly List<(string passName, string lightMode)> _passes = new List<(string, string)>();
        internal readonly HashSet<string> _declaredKeywords = new HashSet<string>(StringComparer.Ordinal);
        private readonly bool _supported;

        internal Shader(string name, bool supported = true)
        {
            this.name = name ?? "Hidden/InternalErrorShader";
            _supported = supported;
            _passes.Add(("UniversalForward", "UniversalForward"));
        }

        public bool isSupported => _supported;
        public int passCount => Math.Max(1, _passes.Count);
        public LocalKeywordSpace keywordSpace => new LocalKeywordSpace(_declaredKeywords);

        public ShaderTagId FindPassTagValue(int passIndex, ShaderTagId tagName)
        {
            if (passIndex >= 0 && passIndex < _passes.Count && tagName.name == "LightMode")
                return new ShaderTagId(_passes[passIndex].lightMode);
            return new ShaderTagId(string.Empty);
        }

        public static Shader Find(string name)
        {
            if (string.IsNullOrEmpty(name))
                return null;
            bool supported = name.IndexOf("Broken", StringComparison.OrdinalIgnoreCase) < 0 &&
                             name.IndexOf("Unsupported", StringComparison.OrdinalIgnoreCase) < 0;
            return new Shader(name, supported);
        }
    }

    public sealed class Material : Object
    {
        public Shader shader { get; set; }
        public string[] shaderKeywords { get; set; } = Array.Empty<string>();
        public int passCount => shader != null ? shader.passCount : 1;

        public Material(Shader shader)
        {
            this.shader = shader;
            name = shader != null ? shader.name : "Material";
        }

        public string GetPassName(int pass)
        {
            if (shader != null && pass >= 0 && pass < shader._passes.Count)
                return shader._passes[pass].passName;
            return pass == 0 ? "UniversalForward" : $"Pass{pass}";
        }
    }

    public sealed class ShaderVariantCollection : Object
    {
        public struct ShaderVariant
        {
            public Shader shader;
            public PassType passType;
            public string[] keywords;

            public ShaderVariant(Shader shader, PassType passType, params string[] keywords)
            {
                this.shader = shader;
                this.passType = passType;
                this.keywords = keywords ?? Array.Empty<string>();
            }
        }

        private int _variantCount;
        private int _warmedUpCount;

        public int variantCount => _variantCount;
        public int warmedUpVariantCount => _warmedUpCount;
        public bool isWarmedUp => _warmedUpCount >= _variantCount;

        public void Clear() { _variantCount = 0; _warmedUpCount = 0; }
        public bool Add(ShaderVariant variant) { _variantCount++; return true; }
        public bool WarmUpProgressively(int count)
        {
            _warmedUpCount = Math.Min(_variantCount, _warmedUpCount + Math.Max(1, count));
            return isWarmedUp;
        }
    }

    public class Texture : Object { }

    public sealed class RenderTexture : Texture
    {
        public int antiAliasing { get; set; } = 1;
        public RenderTexture(int width, int height, int depth, GraphicsFormat format) { }
        public bool Create() => true;
        public void Release() { }
    }

    public struct BoneWeight
    {
        public int boneIndex0, boneIndex1, boneIndex2, boneIndex3;
        public float weight0, weight1, weight2, weight3;
    }

    public sealed class Mesh : Object
    {
        public Vector3[] vertices { get; set; }
        public Vector3[] normals { get; set; }
        public Vector4[] tangents { get; set; }
        public Vector2[] uv { get; set; }
        public Vector2[] uv2 { get; set; }
        public Color[] colors { get; set; }
        public BoneWeight[] boneWeights { get; set; }
        public Matrix4x4[] bindposes { get; set; }
        public int[] triangles { get; set; }
    }

    public static class Graphics
    {
        public static int LastExecutedDrawCallCount { get; internal set; }
        public static void ExecuteCommandBuffer(CommandBuffer buffer)
        {
            if (buffer != null)
                LastExecutedDrawCallCount = buffer.RecordedDrawMeshCalls;
        }
    }

    public static class SystemInfo
    {
        public static GraphicsDeviceType graphicsDeviceType => GraphicsDeviceType.Direct3D12;
        public static string graphicsDeviceName => "Stub DX12 GPU";
        public static string graphicsDeviceVersion => "1.0.0";
        public static bool supportsAsyncGPUReadback => true;
    }

    public static class Application
    {
        public static bool isBatchMode => false;
        public static RuntimePlatform platform => RuntimePlatform.WindowsPlayer;
    }

    public static class RenderSettings
    {
        public static bool fog { get; set; }
        public static FogMode fogMode { get; set; } = FogMode.ExponentialSquared;
    }

    public static class QualitySettings
    {
        public static string[] names { get; } = { "Low", "Medium", "High", "Ultra" };
        public static int GetQualityLevel() => 2;
    }

    [AttributeUsage(AttributeTargets.Class)]
    public sealed class DisallowMultipleComponent : Attribute { }

    [AttributeUsage(AttributeTargets.Class)]
    public sealed class AddComponentMenu : Attribute
    {
        public AddComponentMenu(string menuName) { }
    }

    [AttributeUsage(AttributeTargets.Class)]
    public sealed class CreateAssetMenuAttribute : Attribute
    {
        public string fileName { get; set; }
        public string menuName { get; set; }
    }

    [AttributeUsage(AttributeTargets.Field)]
    public sealed class HeaderAttribute : Attribute
    {
        public HeaderAttribute(string header) { }
    }

    [AttributeUsage(AttributeTargets.Field)]
    public sealed class RangeAttribute : Attribute
    {
        public RangeAttribute(float min, float max) { }
    }

    [AttributeUsage(AttributeTargets.Field)]
    public sealed class SerializeField : Attribute { }

    public struct Rect
    {
        public float x, y, width, height;
        public Rect(float x, float y, float w, float h) { this.x = x; this.y = y; width = w; height = h; }
    }

    public struct Vector2
    {
        public float x, y;
        public Vector2(float x, float y) { this.x = x; this.y = y; }
        public static Vector2 zero => new Vector2(0, 0);
        public static Vector2 up => new Vector2(0, 1);
        public static Vector2 right => new Vector2(1, 0);
    }

    public struct Vector3
    {
        public float x, y, z;
        public Vector3(float x, float y, float z) { this.x = x; this.y = y; this.z = z; }
        public static Vector3 zero => new Vector3(0, 0, 0);
        public static Vector3 up => new Vector3(0, 1, 0);
        public static Vector3 right => new Vector3(1, 0, 0);
        public static Vector3 back => new Vector3(0, 0, -1);
        public static Vector3 operator *(Vector3 v, float s) => new Vector3(v.x * s, v.y * s, v.z * s);
    }

    public struct Vector4
    {
        public float x, y, z, w;
        public Vector4(float x, float y, float z, float w) { this.x = x; this.y = y; this.z = z; this.w = w; }
    }

    public struct Matrix4x4
    {
        public static Matrix4x4 identity => new Matrix4x4();
    }

    public struct Color
    {
        public float r, g, b, a;
        public Color(float r, float g, float b, float a = 1f)
        {
            this.r = r;
            this.g = g;
            this.b = b;
            this.a = a;
        }
        public static Color black => new Color(0f, 0f, 0f, 1f);
        public static Color white => new Color(1f, 1f, 1f, 1f);
    }

    public static class Mathf
    {
        public static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
        public static float Min(float a, float b) => a < b ? a : b;
        public static int Min(int a, int b) => a < b ? a : b;
        public static float Max(float a, float b) => a > b ? a : b;
        public static int Max(int a, int b) => a > b ? a : b;
        public static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);
    }

    public static class Time
    {
        public static int frameCount { get; set; }
        public static float unscaledDeltaTime { get; set; } = 0.0083f;
    }

    public static class Debug
    {
        public static void Log(object message) { }
        public static void LogWarning(object message) { }
        public static void LogError(object message) { }
    }

    public sealed class GUIStyle { }
    public sealed class GUILayoutOption { }

    public static class GUILayout
    {
        public static bool Button(string text, params GUILayoutOption[] options) => false;
        public static GUILayoutOption Height(float h) => new GUILayoutOption();
    }
}

namespace UnityEngine.Experimental.Rendering
{
    public enum GraphicsFormat
    {
        None = 0,
        R8G8B8A8_UNorm = 8,
        R16G16B16A16_SFloat = 48,
        B10G11R11_UFloatPack32 = 59
    }
}

namespace UnityEngine.Rendering
{
    public enum GraphicsDeviceType
    {
        Direct3D11 = 2,
        Direct3D12 = 18,
        Vulkan = 21
    }

    // Matches real UnityEngine.Rendering.PassType (NO fake DepthOnly!)
    public enum PassType
    {
        Normal = 0,
        ForwardBase = 4,
        ForwardAdd = 5,
        ShadowCaster = 8,
        Deferred = 10,
        Meta = 11,
        MotionVectors = 12,
        ScriptableRenderPipeline = 13,
        ScriptableRenderPipelineDefaultUnlit = 14
    }

    public struct ShaderTagId
    {
        public string name { get; }
        public ShaderTagId(string name) { this.name = name ?? string.Empty; }
    }

    public struct PassIdentifier
    {
        public uint SubshaderIndex { get; }
        public uint PassIndex { get; }
        public PassIdentifier(uint subshaderIndex, uint passIndex)
        {
            SubshaderIndex = subshaderIndex;
            PassIndex = passIndex;
        }
    }

    public struct LocalKeyword
    {
        public string name { get; }
        public bool isValid { get; }
        public LocalKeyword(Shader shader, string name)
        {
            this.name = name ?? string.Empty;
            isValid = !string.IsNullOrEmpty(name);
        }
        internal LocalKeyword(string name, bool valid)
        {
            this.name = name ?? string.Empty;
            isValid = valid;
        }
    }

    public struct LocalKeywordSpace
    {
        private readonly HashSet<string> _keywords;
        internal LocalKeywordSpace(HashSet<string> keywords) { _keywords = keywords; }
        public LocalKeyword FindKeyword(string name)
        {
            bool valid = _keywords != null && !string.IsNullOrEmpty(name) && _keywords.Contains(name);
            return new LocalKeyword(name, valid);
        }
    }

    public struct GlobalKeyword
    {
        public string name { get; }
        private GlobalKeyword(string name) { this.name = name ?? string.Empty; }
        public static GlobalKeyword Create(string name) => new GlobalKeyword(name);
    }

    public struct AsyncGPUReadbackRequest
    {
        public bool done => true;
        public bool hasError => false;
    }

    public static class AsyncGPUReadback
    {
        public static AsyncGPUReadbackRequest Request(UnityEngine.Texture src) => new AsyncGPUReadbackRequest();
    }

    public abstract class RenderPipeline
    {
        protected virtual void Render(object context, UnityEngine.Object[] cameras) { }
    }

    public abstract class RenderPipelineAsset : UnityEngine.ScriptableObject
    {
        protected abstract RenderPipeline CreatePipeline();
    }

    public static class GraphicsSettings
    {
        public static RenderPipelineAsset currentRenderPipeline { get; set; }
    }

    public sealed class GraphicsStateCollection : UnityEngine.Object
    {
        public struct ShaderVariant
        {
            public UnityEngine.Shader shader;
            public PassIdentifier passId;
            public LocalKeyword[] keywords;

            public ShaderVariant(UnityEngine.Shader shader, PassIdentifier passId, LocalKeyword[] keywords)
            {
                this.shader = shader;
                this.passId = passId;
                this.keywords = keywords ?? Array.Empty<LocalKeyword>();
            }
        }

        private readonly List<ShaderVariant> _variants = new List<ShaderVariant>();
        private GraphicsStateCollection _cacheMisses;
        private int _completedWarmup;
        private bool _isTracing;
        private bool _isTracingCacheMisses;

        public GraphicsDeviceType graphicsDeviceType { get; set; }
        public UnityEngine.RuntimePlatform runtimePlatform { get; set; }
        public string qualityLevelName { get; set; }
        public bool isTracing => _isTracing;
        public bool isTracingCacheMisses => _isTracingCacheMisses;
        public int variantCount => _variants.Count;
        public int totalGraphicsStateCount => _variants.Count;
        public int completedWarmupCount => _completedWarmup;
        public bool isWarmedUp => _completedWarmup >= totalGraphicsStateCount;
        public GraphicsStateCollection cacheMissCollection => _cacheMisses;

        public bool BeginTrace() { _isTracing = true; return true; }
        public void EndTrace() { _isTracing = false; }
        public bool SaveToFile(string filePath) => !string.IsNullOrWhiteSpace(filePath);

        public bool AddVariant(UnityEngine.Material mat, PassIdentifier passId)
        {
            if (mat == null || mat.shader == null) return false;
            _variants.Add(new ShaderVariant(mat.shader, passId, Array.Empty<LocalKeyword>()));
            return true;
        }

        public bool AddVariant(UnityEngine.Material mat, PassIdentifier passId, GlobalKeyword[] keywords)
        {
            if (mat == null || mat.shader == null) return false;
            var local = new LocalKeyword[keywords != null ? keywords.Length : 0];
            if (keywords != null)
            {
                for (int i = 0; i < keywords.Length; i++)
                    local[i] = new LocalKeyword(mat.shader, keywords[i].name);
            }
            _variants.Add(new ShaderVariant(mat.shader, passId, local));
            return true;
        }

        public bool AddVariant(ShaderVariant v)
        {
            _variants.Add(v);
            return true;
        }

        public void GetVariants(List<ShaderVariant> results)
        {
            if (results == null) return;
            results.Clear();
            results.AddRange(_variants);
        }

        public int GetGraphicsStateCountForVariant(ShaderVariant variant) => 1;

        public void ClearVariants()
        {
            _variants.Clear();
            _completedWarmup = 0;
        }

        public void Append(GraphicsStateCollection other)
        {
            if (other == null) return;
            _variants.AddRange(other._variants);
        }

        public void EraseCacheMissCollection()
        {
            _cacheMisses = null;
            _isTracingCacheMisses = false;
        }

        public JobHandle WarmUp(JobHandle dependency = default, bool traceCacheMisses = false)
        {
            _completedWarmup = totalGraphicsStateCount;
            if (traceCacheMisses)
            {
                _cacheMisses = _cacheMisses ?? new GraphicsStateCollection();
                _cacheMisses.BeginTrace();
                _isTracingCacheMisses = true;
            }
            return default;
        }

        public JobHandle WarmUpProgressively(int count, JobHandle dependency = default, bool traceCacheMisses = false)
        {
            _completedWarmup = Math.Min(totalGraphicsStateCount, _completedWarmup + Math.Max(1, count));
            if (traceCacheMisses)
            {
                _cacheMisses = _cacheMisses ?? new GraphicsStateCollection();
                _cacheMisses.BeginTrace();
                _isTracingCacheMisses = true;
            }
            return default;
        }
    }

    public sealed class CommandBuffer : IDisposable
    {
        public string name { get; set; }
        public int RecordedDrawMeshCalls { get; private set; }
        public void Clear() { RecordedDrawMeshCalls = 0; }
        public void SetRenderTarget(UnityEngine.RenderTexture rt) { }
        public void ClearRenderTarget(bool clearDepth, bool clearColor, UnityEngine.Color backgroundColor) { }
        public void DrawMesh(UnityEngine.Mesh mesh, UnityEngine.Matrix4x4 matrix, UnityEngine.Material material, int submeshIndex, int shaderPass)
        {
            RecordedDrawMeshCalls++;
        }
        public void Dispose() { }
    }
}

namespace Unity.Pipeline.Commands
{
    [AttributeUsage(AttributeTargets.Method)]
    public sealed class CliCommandAttribute : Attribute
    {
        public bool MainThreadRequired { get; set; } = true;
        public string[] Tags { get; set; }
        public CliCommandAttribute(string name, string description) { }
    }

    [AttributeUsage(AttributeTargets.Parameter)]
    public sealed class CliArgAttribute : Attribute
    {
        public bool Required { get; set; }
        public CliArgAttribute(string name, string description = "") { }
    }
}

namespace UnityEditor
{
    public enum MessageType { None, Info, Warning, Error }

    [AttributeUsage(AttributeTargets.Method)]
    public sealed class MenuItem : Attribute
    {
        public MenuItem(string itemName) { }
    }

    public sealed class EditorBuildSettingsScene
    {
        public string path { get; set; }
        public bool enabled { get; set; }
        public EditorBuildSettingsScene() { }
        public EditorBuildSettingsScene(string path, bool enabled) { this.path = path; this.enabled = enabled; }
    }

    public static class EditorBuildSettings
    {
        public static EditorBuildSettingsScene[] scenes { get; set; } = Array.Empty<EditorBuildSettingsScene>();
    }

    public static class EditorApplication
    {
        public static Action update;
        public static void Exit(int returnValue) { }
    }

    public static class AssemblyReloadEvents
    {
        public static Action beforeAssemblyReload;
    }

    public static class EditorGUIUtility
    {
        public static bool isProSkin => true;
    }

    public sealed class ShaderData
    {
        public sealed class Pass
        {
            public string Name { get; set; }
            public bool IsGrabPass { get; set; }
            public ShaderTagId FindTagValue(ShaderTagId tagName) => new ShaderTagId(string.Empty);
        }

        public sealed class Subshader
        {
            public int PassCount => 0;
            public Pass GetPass(int index) => null;
        }

        public int ActiveSubshaderIndex => 0;
        public int SubshaderCount => 0;
        public Subshader GetSubshader(int index) => null;
    }

    public static class ShaderUtil
    {
        public static ShaderData GetShaderData(UnityEngine.Shader shader) => null;

        public static UnityEngine.Shader CreateShaderAsset(string source, bool performUpkeep = false)
        {
            string shaderName = "Custom/GeneratedTestShader";
            Match nm = Regex.Match(source ?? string.Empty, @"Shader\s+""([^""]+)""");
            if (nm.Success)
                shaderName = nm.Groups[1].Value;

            var shader = new UnityEngine.Shader(shaderName, supported: true);
            shader._passes.Clear();

            MatchCollection passMatches = Regex.Matches(source ?? string.Empty, @"Pass\s*\{([\s\S]*?)\n\s*\}", RegexOptions.Multiline);
            if (passMatches.Count == 0)
            {
                shader._passes.Add(("UniversalForward", "UniversalForward"));
            }
            else
            {
                for (int i = 0; i < passMatches.Count; i++)
                {
                    string body = passMatches[i].Groups[1].Value;
                    Match pName = Regex.Match(body, @"Name\s+""([^""]+)""");
                    Match lmName = Regex.Match(body, @"""LightMode""\s*=\s*""([^""]+)""");
                    string resolvedName = pName.Success ? pName.Groups[1].Value : $"Pass{i}";
                    string resolvedLm = lmName.Success ? lmName.Groups[1].Value : resolvedName;
                    shader._passes.Add((resolvedName, resolvedLm));
                }
            }

            MatchCollection pragmas = Regex.Matches(source ?? string.Empty, @"#pragma\s+(?:multi_compile|shader_feature)\w*\s+([^\r\n]+)");
            for (int p = 0; p < pragmas.Count; p++)
            {
                string[] toks = pragmas[p].Groups[1].Value.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                for (int k = 0; k < toks.Length; k++)
                {
                    if (toks[k] != "_")
                        shader._declaredKeywords.Add(toks[k].Trim());
                }
            }

            return shader;
        }
    }

    public class EditorWindow : UnityEngine.ScriptableObject
    {
        public UnityEngine.Vector2 minSize { get; set; }
        public UnityEngine.UIElements.VisualElement rootVisualElement { get; } = new UnityEngine.UIElements.VisualElement();
        public static T GetWindow<T>(string title) where T : EditorWindow, new() => new T();
        public void Show() { }
    }

    public static class EditorStyles
    {
        public static UnityEngine.GUIStyle boldLabel { get; } = new UnityEngine.GUIStyle();
        public static UnityEngine.GUIStyle miniLabel { get; } = new UnityEngine.GUIStyle();
        public static UnityEngine.GUIStyle helpBox { get; } = new UnityEngine.GUIStyle();
    }

    public static class EditorGUILayout
    {
        public static void Space(float width = 6f) { }
        public static void LabelField(string label, params object[] args) { }
        public static void HelpBox(string message, MessageType type) { }
        public static UnityEngine.Object ObjectField(string label, UnityEngine.Object obj, Type objType, bool allowSceneObjects) => obj;
        public static void BeginHorizontal() { }
        public static void EndHorizontal() { }
        public static void BeginVertical(params object[] args) { }
        public static void EndVertical() { }
        public static UnityEngine.Vector2 BeginScrollView(UnityEngine.Vector2 pos) => pos;
        public static void EndScrollView() { }
    }

    public enum ImportAssetOptions { Default = 0, ForceUpdate = 1 }

    public static class EditorUtility
    {
        public static void SetDirty(UnityEngine.Object target) { }
        public static bool IsPersistent(UnityEngine.Object target) => false;
        public static string SaveFilePanel(string title, string directory, string defaultName, string extension) => string.Empty;
        public static void RevealInFinder(string path) { }
    }

    public static class Selection
    {
        public static UnityEngine.Object activeObject { get; set; }
        public static UnityEngine.GameObject activeGameObject { get; set; }
    }

    public static class Undo
    {
        public static void RegisterCreatedObjectUndo(UnityEngine.Object obj, string name) { }
        public static void RecordObject(UnityEngine.Object obj, string name) { }
    }

    public static class AssetDatabase
    {
        public static string[] FindAssets(string filter) => Array.Empty<string>();
        public static string GUIDToAssetPath(string guid) => string.Empty;
        public static string[] GetDependencies(string[] pathNames, bool recursive = true) => Array.Empty<string>();
        public static T LoadAssetAtPath<T>(string assetPath) where T : UnityEngine.Object => null;
        public static string GetAssetPath(UnityEngine.Object assetObject) => string.Empty;
        public static void CreateAsset(UnityEngine.Object asset, string path) { }
        public static void ImportAsset(string path, ImportAssetOptions options = ImportAssetOptions.Default) { }
        public static bool DeleteAsset(string path) => true;
        public static void SaveAssets() { }
    }
}

namespace UnityEngine.UIElements
{
    public enum FlexDirection { Column, ColumnReverse, Row, RowReverse }
    public enum Align { Auto, FlexStart, Center, FlexEnd, Stretch }
    public enum Justify { FlexStart, Center, FlexEnd, SpaceBetween, SpaceAround }
    public enum Wrap { NoWrap, Wrap, WrapReverse }
    public enum WhiteSpace { Normal, NoWrap }
    public enum HelpBoxMessageType { None, Info, Warning, Error }
    public enum CollectionVirtualizationMethod { FixedHeight, DynamicHeight }
    public enum SelectionType { None, Single, Multiple }
    public enum AlternatingRowBackground { None, ContentOnly, All }

    public sealed class StyleSheet : UnityEngine.ScriptableObject { }

    public sealed class VisualElementStyleSheetSet
    {
        public void Add(StyleSheet styleSheet) { }
    }

    public sealed class Painter2D
    {
        public float lineWidth { get; set; }
        public UnityEngine.Color strokeColor { get; set; }
        public UnityEngine.Color fillColor { get; set; }
        public void BeginPath() { }
        public void MoveTo(UnityEngine.Vector2 pos) { }
        public void LineTo(UnityEngine.Vector2 pos) { }
        public void ClosePath() { }
        public void Stroke() { }
        public void Fill() { }
    }

    public sealed class MeshGenerationContext
    {
        public Painter2D painter2D { get; } = new Painter2D();
    }

    public struct Length
    {
        public float value { get; set; }
        public Length(float value) { this.value = value; }
        public static Length Percent(float value) => new Length(value);
        public static implicit operator Length(float v) => new Length(v);
    }

    public struct StyleLength
    {
        public Length value { get; set; }
        public StyleLength(Length v) { value = v; }
        public StyleLength(float v) { value = new Length(v); }
        public static implicit operator StyleLength(float v) => new StyleLength(v);
        public static implicit operator StyleLength(Length v) => new StyleLength(v);
    }

    public struct StyleFloat
    {
        public float value { get; set; }
        public StyleFloat(float v) { value = v; }
        public static implicit operator StyleFloat(float v) => new StyleFloat(v);
    }

    public struct StyleColor
    {
        public UnityEngine.Color value { get; set; }
        public StyleColor(UnityEngine.Color c) { value = c; }
        public static implicit operator StyleColor(UnityEngine.Color c) => new StyleColor(c);
    }

    public struct StyleEnum<T> where T : struct, Enum
    {
        public T value { get; set; }
        public StyleEnum(T v) { value = v; }
        public static implicit operator StyleEnum<T>(T v) => new StyleEnum<T>(v);
    }

    public sealed class IStyle
    {
        public StyleEnum<FlexDirection> flexDirection { get; set; }
        public StyleEnum<Align> alignItems { get; set; }
        public StyleEnum<Justify> justifyContent { get; set; }
        public StyleEnum<Wrap> flexWrap { get; set; }
        public StyleFloat flexGrow { get; set; }
        public StyleFloat flexShrink { get; set; }
        public StyleLength width { get; set; }
        public StyleLength height { get; set; }
        public StyleLength minWidth { get; set; }
        public StyleLength minHeight { get; set; }
        public StyleLength maxHeight { get; set; }
        public StyleLength marginTop { get; set; }
        public StyleLength marginBottom { get; set; }
        public StyleLength marginLeft { get; set; }
        public StyleLength marginRight { get; set; }
        public StyleLength paddingTop { get; set; }
        public StyleLength paddingBottom { get; set; }
        public StyleLength paddingLeft { get; set; }
        public StyleLength paddingRight { get; set; }
        public StyleLength borderTopWidth { get; set; }
        public StyleLength borderBottomWidth { get; set; }
        public StyleLength borderRightWidth { get; set; }
        public StyleColor backgroundColor { get; set; }
        public StyleColor borderTopColor { get; set; }
        public StyleColor borderBottomColor { get; set; }
        public StyleColor borderLeftColor { get; set; }
        public StyleColor borderRightColor { get; set; }
        public StyleColor color { get; set; }
        public StyleLength fontSize { get; set; }
        public StyleEnum<WhiteSpace> whiteSpace { get; set; }
    }

    public class VisualElement
    {
        private readonly List<VisualElement> _children = new List<VisualElement>();
        private readonly HashSet<string> _classes = new HashSet<string>(StringComparer.Ordinal);
        public string name { get; set; } = string.Empty;
        public string tooltip { get; set; } = string.Empty;
        public object userData { get; set; }
        public UnityEngine.Rect contentRect { get; set; } = new UnityEngine.Rect(0, 0, 320, 24);
        public Action<MeshGenerationContext> generateVisualContent { get; set; }
        public VisualElementStyleSheetSet styleSheets { get; set; } = new VisualElementStyleSheetSet();
        public IStyle style { get; } = new IStyle();
        public int childCount => _children.Count;
        public IReadOnlyList<VisualElement> Children => _children;
        public void Add(VisualElement child) { if (child != null) _children.Add(child); }
        public void Clear() => _children.Clear();
        public void AddToClassList(string className) { if (!string.IsNullOrEmpty(className)) _classes.Add(className); }
        public void MarkDirtyRepaint() { }
    }

    public sealed class Column
    {
        public string name { get; set; }
        public string title { get; set; }
        public Length width { get; set; }
        public Length minWidth { get; set; }
        public bool stretchable { get; set; }
        public Func<VisualElement> makeCell { get; set; }
        public Action<VisualElement, int> bindCell { get; set; }
    }

    public sealed class Columns
    {
        private readonly List<Column> _cols = new List<Column>();
        public int Count => _cols.Count;
        public void Add(Column c) { if (c != null) _cols.Add(c); }
    }

    public class MultiColumnListView : VisualElement
    {
        public float fixedItemHeight { get; set; } = 24f;
        public CollectionVirtualizationMethod virtualizationMethod { get; set; }
        public SelectionType selectionType { get; set; }
        public AlternatingRowBackground showAlternatingRowBackgrounds { get; set; }
        public Columns columns { get; } = new Columns();
        public IList itemsSource { get; set; }
        public void Rebuild() { }
    }

    public class Label : VisualElement
    {
        public string text { get; set; }
        public Label() : this(string.Empty) { }
        public Label(string text) { this.text = text ?? string.Empty; }
    }

    public class Button : VisualElement
    {
        public event Action clicked;
        public string text { get; set; }
        public Button() : this(null) { }
        public Button(Action clickEvent) { if (clickEvent != null) clicked += clickEvent; }
        public void InvokeClick() => clicked?.Invoke();
    }

    public sealed class ChangeEvent<T>
    {
        public T previousValue { get; set; }
        public T newValue { get; set; }
    }

    public delegate void EventCallback<in TEventType>(TEventType evt);

    public class TextField : VisualElement
    {
        private string _value = string.Empty;
        private EventCallback<ChangeEvent<string>> _callback;
        public string label { get; set; }
        public string value
        {
            get => _value;
            set
            {
                string prev = _value;
                _value = value ?? string.Empty;
                _callback?.Invoke(new ChangeEvent<string> { previousValue = prev, newValue = _value });
            }
        }
        public TextField() : this(string.Empty) { }
        public TextField(string label) { this.label = label; }
        public void SetValueWithoutNotify(string newValue) { _value = newValue ?? string.Empty; }
        public void RegisterValueChangedCallback(EventCallback<ChangeEvent<string>> callback) { _callback += callback; }
    }

    public class ScrollView : VisualElement { }

    public class ProgressBar : VisualElement
    {
        public string title { get; set; }
        public float lowValue { get; set; } = 0f;
        public float highValue { get; set; } = 100f;
        public float value { get; set; }
    }

    public class HelpBox : VisualElement
    {
        public string text { get; set; }
        public HelpBoxMessageType messageType { get; set; }
        public HelpBox() { }
        public HelpBox(string text, HelpBoxMessageType messageType)
        {
            this.text = text;
            this.messageType = messageType;
        }
    }
}
