using System;
using System.Globalization;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Scales the terrain detail (grass) coverage north (+Z) of HouseCenter by a factor, all layers.
// Headless: -executeMethod GrassThinTool.ThinNorth (env GRASSTHIN_SCENE, GRASSTHIN_FACTOR, GRASSTHIN_MARGIN).
// Git keeps the previous TerrainData; there is no in-project backup.
public static class GrassThinTool
{
    static string Env(string key, string fallback) => string.IsNullOrEmpty(Environment.GetEnvironmentVariable(key)) ? fallback : Environment.GetEnvironmentVariable(key);

    public static void ThinNorth()
    {
        string scenePath = Env("GRASSTHIN_SCENE", "Assets/Scenes/Level_01.unity");
        float factor = float.Parse(Env("GRASSTHIN_FACTOR", "0.35"), CultureInfo.InvariantCulture);
        float margin = float.Parse(Env("GRASSTHIN_MARGIN", "5"), CultureInfo.InvariantCulture);

        EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
        GameObject house = GameObject.Find("HouseCenter");
        Terrain terrain = UnityEngine.Object.FindFirstObjectByType<Terrain>();
        if (house == null || terrain == null) { Debug.LogError("[GRASSTHIN] HouseCenter or Terrain missing"); Exit(1); return; }

        TerrainData d = terrain.terrainData;
        int res = d.detailWidth;
        float startZ = house.transform.position.z + margin;
        int startRow = Mathf.Clamp(Mathf.CeilToInt((startZ - terrain.transform.position.z) / d.size.z * res), 0, res);

        long before = 0, after = 0;
        for (int layer = 0; layer < d.detailPrototypes.Length; layer++)
        {
            int[,] map = d.GetDetailLayer(0, 0, res, res, layer);
            for (int y = startRow; y < res; y++)
                for (int x = 0; x < res; x++)
                {
                    before += map[y, x];
                    map[y, x] = Mathf.RoundToInt(map[y, x] * factor);
                    after += map[y, x];
                }
            d.SetDetailLayer(0, 0, layer, map);
        }

        EditorUtility.SetDirty(d);
        AssetDatabase.SaveAssets();
        Debug.Log($"[GRASSTHIN] {scenePath} rows {startRow}-{res} (z >= {startZ:0.0}) factor {factor}: coverage {before} -> {after}");
        Exit(0);
    }

    static void Exit(int code)
    {
        if (Application.isBatchMode) EditorApplication.Exit(code);
    }
}
