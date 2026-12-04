using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Profiling;
using UnityEditor.SceneManagement;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.Rendering;

// Perf investigation helpers, runnable headless:
//   -executeMethod PerfDiagnostics.DumpLevelRendering   (env PERFDIAG_SCENE, PERFDIAG_OUT)
//   -executeMethod PerfDiagnostics.AnalyzeSpikeCaptures (env PERFDIAG_DIR = folder with seg_*.raw, PERFDIAG_OUT)
public static class PerfDiagnostics
{
    static string Env(string key, string fallback) => string.IsNullOrEmpty(Environment.GetEnvironmentVariable(key)) ? fallback : Environment.GetEnvironmentVariable(key);

    public static void DumpLevelRendering()
    {
        string scenePath = Env("PERFDIAG_SCENE", "Assets/Scenes/Level_01.unity");
        string outPath = Env("PERFDIAG_OUT", "perfdiag_scene.txt");
        var sb = new StringBuilder();
        EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
        sb.AppendLine("scene " + scenePath);

        foreach (Terrain t in UnityEngine.Object.FindObjectsByType<Terrain>(FindObjectsSortMode.None))
        {
            TerrainData d = t.terrainData;
            sb.AppendLine($"TERRAIN {t.name} size={d.size} detailRes={d.detailResolution} perPatch={d.detailResolutionPerPatch} scatter={d.detailScatterMode} maxScatter={d.maxDetailScatterPerRes}");
            sb.AppendLine($"  detailDistance={t.detailObjectDistance} detailDensityScale={t.detailObjectDensity} shadows={t.shadowCastingMode} instanced={t.drawInstanced} treeDist={t.treeDistance} billboardDist={t.treeBillboardDistance} pixelError={t.heightmapPixelError} basemapDist={t.basemapDistance}");
            var protos = d.detailPrototypes;
            for (int i = 0; i < protos.Length; i++)
            {
                var p = protos[i];
                int[,] layer = d.GetDetailLayer(0, 0, d.detailWidth, d.detailHeight, i);
                long sum = 0; int cells = 0;
                foreach (int v in layer) { sum += v; if (v > 0) cells++; }
                long tris = 0; string meshName = "-"; string shadow = "-"; string mat = "-";
                if (p.usePrototypeMesh && p.prototype != null)
                {
                    foreach (var mf in p.prototype.GetComponentsInChildren<MeshFilter>(true))
                        if (mf.sharedMesh != null) { tris += mf.sharedMesh.triangles.Length / 3; meshName = mf.sharedMesh.name; }
                    var r = p.prototype.GetComponentInChildren<MeshRenderer>(true);
                    if (r != null) { shadow = r.shadowCastingMode.ToString(); mat = r.sharedMaterial ? r.sharedMaterial.shader.name : "-"; }
                }
                sb.AppendLine($"  DETAIL[{i}] {(p.usePrototypeMesh ? p.prototype?.name : p.prototypeTexture?.name)} mesh={meshName} tris={tris} mode={p.renderMode} instancing={p.useInstancing} density={p.density} coverage={p.targetCoverage} w={p.minWidth}-{p.maxWidth} h={p.minHeight}-{p.maxHeight} paintedCells={cells} layerSum={sum} prefabShadow={shadow} shader={mat}");
            }
            // Grass map: 10 m world cells (all layers summed, in % of max), north (+Z) at the top, H = HouseCenter.
            GameObject house = GameObject.Find("HouseCenter");
            Vector3 hp = house ? house.transform.position : Vector3.zero;
            sb.AppendLine($"  HouseCenter={hp} terrainPos={t.transform.position}  grass map, 10m cells, % of full coverage summed over layers (max 300), +Z up:");
            int res = d.detailWidth; float cellsPerMeter = res / d.size.x; int block = Mathf.RoundToInt(10 * cellsPerMeter);
            var all = new int[protos.Length][,];
            for (int i = 0; i < protos.Length; i++) all[i] = d.GetDetailLayer(0, 0, res, res, i);
            for (int by = res / block - 1; by >= 0; by--)
            {
                var row = new StringBuilder("   ");
                for (int bx = 0; bx < res / block; bx++)
                {
                    long s = 0;
                    for (int i = 0; i < protos.Length; i++)
                        for (int y = by * block; y < (by + 1) * block; y++)
                            for (int x = bx * block; x < (bx + 1) * block; x++) s += all[i][y, x];
                    int pct = (int)(s * 100 / (255L * block * block));
                    Vector3 c = t.transform.position + new Vector3((bx + 0.5f) * 10, 0, (by + 0.5f) * 10);
                    bool isHouse = Mathf.Abs(c.x - hp.x) <= 5 && Mathf.Abs(c.z - hp.z) <= 5;
                    row.Append(isHouse ? "  H" : pct.ToString().PadLeft(3)).Append(' ');
                }
                sb.AppendLine(row.ToString());
            }
            sb.AppendLine($"  trees={d.treeInstanceCount} prototypes={d.treePrototypes.Length}");
            foreach (var tp in d.treePrototypes)
            {
                long tris = 0;
                if (tp.prefab) foreach (var mf in tp.prefab.GetComponentsInChildren<MeshFilter>(true)) if (mf.sharedMesh) tris += mf.sharedMesh.triangles.Length / 3;
                int count = d.treeInstances.Count(ti => d.treePrototypes[ti.prototypeIndex] == tp);
                sb.AppendLine($"    TREE {tp.prefab?.name} tris(all LODs)={tris} count={count}");
            }
        }

        // Scene renderers grouped by mesh: instances, tris each, shadow casters, shader.
        var groups = new Dictionary<string, (int count, long tris, int shadow, string shader, bool lod)>();
        long totalTris = 0; int totalShadow = 0, total = 0;
        foreach (var r in UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            if (!r.enabled) continue;
            var mf = r.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) continue;
            long tris = mf.sharedMesh.triangles.Length / 3;
            bool inLod = r.GetComponentInParent<LODGroup>() != null;
            string key = mf.sharedMesh.name;
            groups.TryGetValue(key, out var g);
            g.count++; g.tris = tris; g.shader = r.sharedMaterial ? r.sharedMaterial.shader.name : "-"; g.lod |= inLod;
            if (r.shadowCastingMode != ShadowCastingMode.Off) { g.shadow++; totalShadow++; }
            groups[key] = g;
            totalTris += tris; total++;
        }
        sb.AppendLine($"MESHRENDERERS enabled={total} shadowCasters={totalShadow} totalTris(all LOD levels)={totalTris}");
        foreach (var kv in groups.OrderByDescending(k => k.Value.count * k.Value.tris).Take(30))
            sb.AppendLine($"  {kv.Key}: x{kv.Value.count} tris={kv.Value.tris} sum={kv.Value.count * kv.Value.tris} shadow={kv.Value.shadow} inLOD={kv.Value.lod} shader={kv.Value.shader}");

        var lights = UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None);
        sb.AppendLine($"LIGHTS {lights.Length}: " + string.Join(", ", lights.Select(l => $"{l.name}({l.type},{l.shadows},{l.lightmapBakeType})")));
        var ps = UnityEngine.Object.FindObjectsByType<ParticleSystem>(FindObjectsSortMode.None);
        sb.AppendLine($"PARTICLES {ps.Length}: " + string.Join(", ", ps.GroupBy(p => p.name).Select(g => $"{g.Key} x{g.Count()} max={g.First().main.maxParticles}").Take(20)));
        var rp = GraphicsSettings.currentRenderPipeline;
        sb.AppendLine($"PIPELINE {rp?.name} quality={QualitySettings.names[QualitySettings.GetQualityLevel()]}");

        File.WriteAllText(outPath, sb.ToString());
        Debug.Log("[PERFDIAG] wrote " + outPath);
        if (Application.isBatchMode) EditorApplication.Exit(0);
    }

    public static void AnalyzeSpikeCaptures()
    {
        string dir = Env("PERFDIAG_DIR", "");
        string outPath = Env("PERFDIAG_OUT", "perfdiag_spikes.txt");
        float minMs = float.Parse(Env("PERFDIAG_MINMS", "40"), System.Globalization.CultureInfo.InvariantCulture);
        var sb = new StringBuilder();
        var totals = new Dictionary<string, (int frames, double ms)>();

        foreach (string raw in Directory.GetFiles(dir, "*.raw").OrderBy(f => f))
        {
            if (!ProfilerDriver.LoadProfile(raw, false)) { sb.AppendLine("could not load " + raw); continue; }
            sb.AppendLine("== " + Path.GetFileName(raw) + $" frames {ProfilerDriver.firstFrameIndex}-{ProfilerDriver.lastFrameIndex}");
            for (int f = ProfilerDriver.firstFrameIndex; f <= ProfilerDriver.lastFrameIndex; f++)
            {
                using (var view = ProfilerDriver.GetHierarchyFrameDataView(f, 0, HierarchyFrameDataView.ViewModes.MergeSamplesWithTheSameName, HierarchyFrameDataView.columnTotalTime, false))
                {
                    if (view == null || !view.valid || view.frameTimeMs < minMs) continue;
                    sb.AppendLine($"  frame {f} {view.frameTimeMs:0.0}ms");

                    // Heaviest path: follow the child with the largest total time.
                    var path = new StringBuilder();
                    var children = new List<int>();
                    int id = view.GetRootItemID();
                    for (int depth = 0; depth < 12; depth++)
                    {
                        view.GetItemChildren(id, children);
                        if (children.Count == 0) break;
                        int best = children.OrderByDescending(c => view.GetItemColumnDataAsFloat(c, HierarchyFrameDataView.columnTotalTime)).First();
                        float ms = view.GetItemColumnDataAsFloat(best, HierarchyFrameDataView.columnTotalTime);
                        if (ms < 1f) break;
                        path.Append(" > ").Append(view.GetItemName(best)).Append(' ').Append(ms.ToString("0.0"));
                        id = best;
                    }
                    sb.AppendLine("    path:" + path);

                    // Optional: total time of every item whose name contains one of PERFDIAG_GREP (comma list), e.g. cameras and passes.
                    string grep = Env("PERFDIAG_GREP", "");
                    if (grep.Length > 0)
                    {
                        string[] keys = grep.Split(',');
                        var found = new Stack<(int id, int depth)>();
                        found.Push((view.GetRootItemID(), 0));
                        var kids = new List<int>();
                        while (found.Count > 0)
                        {
                            var (cur, depth) = found.Pop();
                            view.GetItemChildren(cur, kids);
                            foreach (int c in kids)
                            {
                                string n = view.GetItemName(c);
                                float tot = view.GetItemColumnDataAsFloat(c, HierarchyFrameDataView.columnTotalTime);
                                if (keys.Any(k => n.Contains(k)) && tot >= 0.3f) sb.AppendLine($"    grep d{depth} {tot,6:0.0}ms {n}");
                                found.Push((c, depth + 1));
                            }
                        }
                    }

                    // Top self-time items anywhere in the frame.
                    var self = new List<(string, float)>();
                    var stack = new Stack<int>();
                    stack.Push(view.GetRootItemID());
                    while (stack.Count > 0)
                    {
                        int cur = stack.Pop();
                        view.GetItemChildren(cur, children);
                        foreach (int c in children)
                        {
                            stack.Push(c);
                            float s = view.GetItemColumnDataAsFloat(c, HierarchyFrameDataView.columnSelfTime);
                            if (s > 0.5f) self.Add((view.GetItemName(c), s));
                        }
                    }
                    foreach (var (name, ms) in self.OrderByDescending(x => x.Item2).Take(8))
                    {
                        sb.AppendLine($"    self {ms,6:0.0}ms {name}");
                        totals.TryGetValue(name, out var t);
                        totals[name] = (t.frames + 1, t.ms + ms);
                    }
                }
            }
        }

        sb.AppendLine("== TOTAL self time across spike frames");
        foreach (var kv in totals.OrderByDescending(k => k.Value.ms).Take(25))
            sb.AppendLine($"  {kv.Value.ms,8:0.0}ms in {kv.Value.frames} frames  {kv.Key}");

        File.WriteAllText(outPath, sb.ToString());
        Debug.Log("[PERFDIAG] wrote " + outPath);
        if (Application.isBatchMode) EditorApplication.Exit(0);
    }
}
