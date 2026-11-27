using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace YusufOkuducu.PcPsoEliminator.Editor
{
    /// <summary>
    /// Zero-GC Painter2D stacked horizontal bar chart for DX12/Vulkan PSO PassType/LightMode distribution.
    /// </summary>
    public sealed class PsoPassDistributionChartElement : VisualElement
    {
        private PsoManifestHeatmapSummary _summary;

        public PsoPassDistributionChartElement()
        {
            name = "passtype-painter-chart";
            AddToClassList("pass-painter-bar");
            generateVisualContent += OnGenerateVisualContent;
        }

        public void SetSummary(PsoManifestHeatmapSummary summary)
        {
            _summary = summary;
            MarkDirtyRepaint();
        }

        private void OnGenerateVisualContent(MeshGenerationContext ctx)
        {
            float w = contentRect.width;
            float h = contentRect.height;
            if (w < 2f || h < 2f)
                return;

            Painter2D p = ctx.painter2D;
            DrawRect(p, 0f, 0f, w, h, new Color(0.12f, 0.12f, 0.14f, 1f));

            if (_summary.totalVariants <= 0)
                return;

            float x = 0f;
            x += DrawSeg(p, x, w * _summary.srpPassRatio, h, new Color(0.28f, 0.64f, 0.92f, 1f));
            x += DrawSeg(p, x, w * _summary.shadowCasterPassRatio, h, new Color(0.92f, 0.62f, 0.16f, 1f));
            x += DrawSeg(p, x, w * _summary.depthOnlyPassRatio, h, new Color(0.24f, 0.76f, 0.42f, 1f));
            x += DrawSeg(p, x, w * _summary.motionVectorsPassRatio, h, new Color(0.20f, 0.82f, 0.78f, 1f));
            x += DrawSeg(p, x, w * _summary.forwardPassRatio, h, new Color(0.68f, 0.44f, 0.88f, 1f));
            DrawSeg(p, x, Mathf.Max(0f, w - x), h, new Color(0.88f, 0.34f, 0.44f, 1f));
        }

        private static float DrawSeg(Painter2D p, float x, float segW, float h, Color col)
        {
            if (segW <= 0.1f) return 0f;
            DrawRect(p, x, 0f, segW, h, col);
            return segW;
        }

        private static void DrawRect(Painter2D p, float x, float y, float w, float h, Color col)
        {
            p.fillColor = col;
            p.BeginPath();
            p.MoveTo(new Vector2(x, y));
            p.LineTo(new Vector2(x + w, y));
            p.LineTo(new Vector2(x + w, y + h));
            p.LineTo(new Vector2(x, y + h));
            p.ClosePath();
            p.Fill();
        }
    }

    public sealed class PsoEliminatorWindow : EditorWindow
    {
        private PsoWarmupManifest _activeManifest;
        private readonly List<HarvestedVariantRecord> _filteredCache = new List<HarvestedVariantRecord>();
        private Vector2 _scroll;
        private string _searchFilter = string.Empty;
        private PassType? _passTypeFilter;

        private VisualElement _heatmapContainer;
        private PsoPassDistributionChartElement _passChart;
        private MultiColumnListView _recordsTable;
        private Label _mcpStatusLabel;

        public PsoWarmupManifest ActiveManifest => _activeManifest;
        public string SearchFilter => _searchFilter;
        public PassType? PassTypeFilter => _passTypeFilter;
        public MultiColumnListView VirtualizedTableView => _recordsTable;

        [MenuItem("Window/Analysis/PC DX12 & Vulkan PSO Stutter Eliminator")]
        public static void ShowWindow()
        {
            var win = GetWindow<PsoEliminatorWindow>("PC PSO Eliminator");
            win.minSize = new Vector2(760f, 540f);
            win.Show();
        }

        private void OnEnable()
        {
            string[] guids = AssetDatabase.FindAssets("t:PsoWarmupManifest");
            if (guids != null && guids.Length > 0)
            {
                _activeManifest = AssetDatabase.LoadAssetAtPath<PsoWarmupManifest>(AssetDatabase.GUIDToAssetPath(guids[0]));
            }
        }

        public void CreateGUI()
        {
            VisualElement root = rootVisualElement;
            if (root == null)
                return;

            root.Clear();
            ApplyThemeStyleSheet(root);
            root.AddToClassList("pso-root");
            root.AddToClassList(EditorGUIUtility.isProSkin ? "theme-dark" : "theme-light");

            var titleLabel = new Label("PC DX12 / Vulkan PSO Stutter Eliminator & GraphicsStateCollection Prewarmer (v2.0)")
            {
                name = "header-title"
            };
            titleLabel.AddToClassList("header-title");
            root.Add(titleLabel);

            var infoBox = new HelpBox(
                "Harvests enabled Build Scenes (EditorBuildSettings.scenes) + active URP 17 / HDRP global keyword matrix across all SRP passes (DepthOnly, DepthNormals, MotionVectors, ShadowCaster) into Unity 6 GraphicsStateCollection & PsoWarmupManifest.",
                HelpBoxMessageType.Info);
            root.Add(infoBox);

            var toolbarRow = new VisualElement { name = "action-toolbar" };
            toolbarRow.AddToClassList("toolbar-row");

            var harvestBuildBtn = new Button(() =>
            {
                _activeManifest = SceneShaderVariantHarvester.HarvestBuildScenesToManifest();
                Selection.activeObject = _activeManifest;
                RefreshUiToolkitView();
            })
            {
                name = "btn-harvest-build",
                text = "Harvest Build Scenes"
            };
            harvestBuildBtn.AddToClassList("toolbar-btn");

            var autoFixBtn = new Button(() =>
            {
                if (_activeManifest != null)
                {
                    PsoEliminatorMcpBridge.AutoFixAndOptimizeManifest(_activeManifest);
                    RefreshUiToolkitView();
                }
            })
            {
                name = "btn-autofix-manifest",
                text = "Merge Misses & Auto-Fix"
            };
            autoFixBtn.AddToClassList("toolbar-btn");

            var mcpBtn = new Button(() =>
            {
                PsoEliminatorMcpLiveServer.ToggleSharedServerMenu();
                UpdateMcpStatusBadge();
            })
            {
                name = "btn-toggle-mcp",
                text = "Toggle Live MCP Server"
            };
            mcpBtn.AddToClassList("toolbar-btn");

            var orchBtn = new Button(AddOrchestratorToScene)
            {
                name = "btn-add-orchestrator",
                text = "Add Async Orchestrator"
            };
            orchBtn.AddToClassList("toolbar-btn");

            var exportBtn = new Button(ExportMarkdownAndJsonReport)
            {
                name = "btn-export",
                text = "Export MD / JSON"
            };
            exportBtn.AddToClassList("toolbar-btn-last");

            toolbarRow.Add(harvestBuildBtn);
            toolbarRow.Add(autoFixBtn);
            toolbarRow.Add(mcpBtn);
            toolbarRow.Add(orchBtn);
            toolbarRow.Add(exportBtn);
            root.Add(toolbarRow);

            _mcpStatusLabel = new Label { name = "mcp-status-label" };
            _mcpStatusLabel.AddToClassList("meta-label");
            root.Add(_mcpStatusLabel);
            UpdateMcpStatusBadge();

            var filterRow = new VisualElement { name = "filter-row" };
            filterRow.AddToClassList("toolbar-row");

            var searchField = new TextField("Search Shader / LightMode / Keyword")
            {
                name = "search-field",
                value = _searchFilter
            };
            searchField.RegisterValueChangedCallback(evt =>
            {
                _searchFilter = evt.newValue ?? string.Empty;
                RefreshUiToolkitView();
            });
            filterRow.Add(searchField);

            AddPassFilterButton(filterRow, "All Passes", null);
            AddPassFilterButton(filterRow, "SRP", PassType.ScriptableRenderPipeline);
            AddPassFilterButton(filterRow, "ShadowCaster", PassType.ShadowCaster);
            AddPassFilterButton(filterRow, "MotionVectors", PassType.MotionVectors);
            AddPassFilterButton(filterRow, "ForwardBase", PassType.ForwardBase);
            root.Add(filterRow);

            _heatmapContainer = new VisualElement { name = "heatmap-container" };
            root.Add(_heatmapContainer);

            _recordsTable = BuildVirtualizedRecordsTable();
            root.Add(_recordsTable);

            RefreshUiToolkitView();
        }

        private MultiColumnListView BuildVirtualizedRecordsTable()
        {
            var table = new MultiColumnListView
            {
                name = "pso-records-table",
                fixedItemHeight = 24f,
                virtualizationMethod = CollectionVirtualizationMethod.FixedHeight,
                selectionType = SelectionType.Single,
                showAlternatingRowBackgrounds = AlternatingRowBackground.ContentOnly
            };
            table.AddToClassList("virtualized-table");

            AddColumn(table, "shader", "Shader", 210f, true, i => _filteredCache[i].shaderName);
            AddColumn(table, "pass", "PassType / LightMode", 170f, false, i =>
                string.IsNullOrEmpty(_filteredCache[i].lightModePassName)
                    ? _filteredCache[i].passType.ToString()
                    : $"{_filteredCache[i].passType} ({_filteredCache[i].lightModePassName})");
            AddColumn(table, "keywords", "Shader Keywords", 240f, true, i =>
                (_filteredCache[i].keywords != null && _filteredCache[i].keywords.Length > 0)
                    ? string.Join(" ", _filteredCache[i].keywords)
                    : "<No Keywords>");
            AddColumn(table, "source", "Source Material", 160f, false, i => _filteredCache[i].sourceAssetPath);

            table.itemsSource = _filteredCache;
            return table;
        }

        private static void AddColumn(
            MultiColumnListView table,
            string colName,
            string title,
            float width,
            bool stretchable,
            Func<int, string> selector)
        {
            table.columns.Add(new Column
            {
                name = colName,
                title = title,
                width = width,
                minWidth = 50f,
                stretchable = stretchable,
                makeCell = () =>
                {
                    var l = new Label();
                    l.AddToClassList("cell-label");
                    return l;
                },
                bindCell = (el, idx) =>
                {
                    if (el is Label l && idx >= 0 && table.itemsSource != null && idx < table.itemsSource.Count)
                        l.text = selector(idx) ?? string.Empty;
                }
            });
        }

        private void UpdateMcpStatusBadge()
        {
            if (_mcpStatusLabel == null) return;
            PsoEliminatorMcpLiveServer srv = PsoEliminatorMcpLiveServer.Shared;
            _mcpStatusLabel.text = srv.IsRunning
                ? $"Live Loopback MCP Server: ONLINE at {srv.EndpointUrl}"
                : "Live Loopback MCP Server: Stopped (Click 'Toggle Live MCP Server' or use `unity mcp`)";
        }

        private static void ApplyThemeStyleSheet(VisualElement root)
        {
            string[] guids = AssetDatabase.FindAssets("PsoEliminatorTheme t:StyleSheet");
            if (guids != null && guids.Length > 0)
            {
                var sheet = AssetDatabase.LoadAssetAtPath<StyleSheet>(AssetDatabase.GUIDToAssetPath(guids[0]));
                if (sheet != null)
                    root.styleSheets.Add(sheet);
            }
        }

        private void AddPassFilterButton(VisualElement parent, string label, PassType? filter)
        {
            var btn = new Button(() =>
            {
                _passTypeFilter = filter;
                RefreshUiToolkitView();
            })
            {
                name = filter.HasValue ? $"btn-pass-{filter.Value}" : "btn-pass-all",
                text = label
            };
            btn.AddToClassList("filter-btn");
            parent.Add(btn);
        }

        public void SetActiveManifest(PsoWarmupManifest manifest)
        {
            _activeManifest = manifest;
            RefreshUiToolkitView();
        }

        public void SetSearchFilter(string query)
        {
            _searchFilter = query ?? string.Empty;
            RefreshUiToolkitView();
        }

        public void SetPassTypeFilter(PassType? passFilter)
        {
            _passTypeFilter = passFilter;
            RefreshUiToolkitView();
        }

        public List<HarvestedVariantRecord> GetFilteredRecords()
        {
            var list = new List<HarvestedVariantRecord>();
            if (_activeManifest == null || _activeManifest.harvestedRecords == null)
                return list;

            string q = (_searchFilter ?? string.Empty).Trim();
            for (int i = 0; i < _activeManifest.harvestedRecords.Count; i++)
            {
                HarvestedVariantRecord rec = _activeManifest.harvestedRecords[i];
                if (_passTypeFilter.HasValue && rec.passType != _passTypeFilter.Value)
                    continue;

                if (!string.IsNullOrEmpty(q))
                {
                    bool match =
                        (!string.IsNullOrEmpty(rec.shaderName) && rec.shaderName.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) ||
                        (!string.IsNullOrEmpty(rec.lightModePassName) && rec.lightModePassName.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) ||
                        (!string.IsNullOrEmpty(rec.sourceAssetPath) && rec.sourceAssetPath.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) ||
                        rec.passType.ToString().IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;

                    if (!match && rec.keywords != null)
                    {
                        for (int k = 0; k < rec.keywords.Length; k++)
                        {
                            if (rec.keywords[k] != null && rec.keywords[k].IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                match = true;
                                break;
                            }
                        }
                    }

                    if (!match)
                        continue;
                }

                list.Add(rec);
            }

            return list;
        }

        public void RefreshUiToolkitView()
        {
            if (_heatmapContainer == null)
                return;

            _heatmapContainer.Clear();
            PsoManifestHeatmapSummary heatmap = PsoEliminatorMcpBridge.ComputeManifestHeatmap(_activeManifest);
            _heatmapContainer.Add(BuildManifestHeatmapCard(heatmap, out _passChart));

            _filteredCache.Clear();
            _filteredCache.AddRange(GetFilteredRecords());
            if (_recordsTable != null)
            {
                _recordsTable.itemsSource = _filteredCache;
                _recordsTable.Rebuild();
            }
        }

        public static VisualElement BuildManifestHeatmapCard(PsoManifestHeatmapSummary h, out PsoPassDistributionChartElement chart)
        {
            var card = new VisualElement { name = "pso-heatmap-card" };
            card.AddToClassList("summary-card");

            var header = new Label(
                $"PSO PassType & GraphicsState Heatmap — Total Variants: {h.totalVariants} (GSC States: {h.graphicsStateCount}) | " +
                $"Shaders: {h.uniqueShaderCount} | Materials: {h.uniqueMaterialCount} | " +
                $"Offscreen RT Targets: {h.offscreenTargetCombinationCount} | Fingerprint: {h.driverFingerprint}")
            {
                name = "heatmap-header"
            };
            card.Add(header);

            chart = new PsoPassDistributionChartElement();
            chart.SetSummary(h);
            card.Add(chart);

            var legend = new Label(
                $"SRP Passes: {h.srpPassCount} ({(h.srpPassRatio * 100f):F0}%) | " +
                $"ShadowCaster: {h.shadowCasterPassCount} ({(h.shadowCasterPassRatio * 100f):F0}%) | " +
                $"DepthOnly/Normals: {h.depthOnlyPassCount} ({(h.depthOnlyPassRatio * 100f):F0}%) | " +
                $"MotionVectors: {h.motionVectorsPassCount} ({(h.motionVectorsPassRatio * 100f):F0}%) | " +
                $"Forward: {h.forwardPassCount} ({(h.forwardPassRatio * 100f):F0}%)");
            legend.AddToClassList("meta-label");
            card.Add(legend);

            return card;
        }

        public static Color GetPassTypeColor(PassType pt)
        {
            switch (pt)
            {
                case PassType.ScriptableRenderPipeline:
                    return new Color(0.28f, 0.64f, 0.92f, 1f);
                case PassType.ShadowCaster:
                    return new Color(0.92f, 0.62f, 0.16f, 1f);
                case PassType.MotionVectors:
                    return new Color(0.20f, 0.82f, 0.78f, 1f);
                default:
                    return new Color(0.68f, 0.44f, 0.88f, 1f);
            }
        }

        private void OnGUI()
        {
            if (rootVisualElement != null && rootVisualElement.childCount > 0)
                return;

            EditorGUILayout.Space(6f);
            EditorGUILayout.LabelField("PC DX12 / Vulkan PSO Stutter Eliminator & Async Prewarmer", EditorStyles.boldLabel);
            if (_activeManifest != null)
            {
                _scroll = EditorGUILayout.BeginScrollView(_scroll);
                foreach (var rec in GetFilteredRecords())
                {
                    EditorGUILayout.LabelField($"[{rec.passType}] {rec.shaderName}");
                }
                EditorGUILayout.EndScrollView();
            }
        }

        private void ExportMarkdownAndJsonReport()
        {
            if (_activeManifest == null) return;
            string path = EditorUtility.SaveFilePanel("Export PSO Warmup Manifest Report", "", "PsoWarmupManifestReport.md", "md");
            if (!string.IsNullOrEmpty(path))
            {
                File.WriteAllText(path, _activeManifest.ExportManifestReportToMarkdown(), Encoding.UTF8);
                string jsonPath = Path.ChangeExtension(path, ".json");
                File.WriteAllText(jsonPath, PsoEliminatorMcpBridge.ExportManifestMcpReportToJson(_activeManifest), Encoding.UTF8);
                EditorUtility.RevealInFinder(path);
            }
        }

        private static void AddOrchestratorToScene()
        {
            var existing = FindAnyObjectByType<AsyncPsoWarmupOrchestrator>();
            if (existing != null)
            {
                Selection.activeGameObject = existing.gameObject;
                return;
            }

            var go = new GameObject("AsyncPsoWarmupOrchestrator");
            Undo.RegisterCreatedObjectUndo(go, "Create AsyncPsoWarmupOrchestrator");
            go.AddComponent<AsyncPsoWarmupOrchestrator>();
            Selection.activeGameObject = go;
        }
    }
}
