using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

// Tools > Demo > Create Mixer Formula Decal: builds the decal material and a prefab with a URP Decal Projector.
// Drag Assets/Prefabs/Demo/Demo_MixerFormula_Decal.prefab onto the wall next to the Mixer in Level_03 and turn it so the
// projector's blue (Z) axis points into the wall. The prefab carries DemoOnly, so the full game hides it.
public static class DemoDecalSetup
{
    private const string TexturePath = "Assets/Art/Demo/Demo_MixerFormula_Decal.png";
    private const string MaterialPath = "Assets/Art/Demo/Demo_MixerFormula_Decal.mat";
    private const string PrefabFolder = "Assets/Prefabs/Demo";
    private const string PrefabPath = PrefabFolder + "/Demo_MixerFormula_Decal.prefab";

    // Board picture is 2048 x 1357: keep that ratio on the wall (2 m wide).
    private static readonly Vector3 DecalSize = new Vector3(2f, 2f * 1357f / 2048f, 0.4f);

    [MenuItem("Tools/Demo/Create Mixer Formula Decal")]
    public static void Create()
    {
        var importer = AssetImporter.GetAtPath(TexturePath) as TextureImporter;
        if (importer == null)
        {
            Debug.LogError($"[DEMO] {TexturePath} not found.");
            return;
        }

        importer.textureType = TextureImporterType.Default;
        importer.alphaIsTransparency = true;
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.maxTextureSize = 2048;
        importer.SaveAndReimport();

        Shader shader = Shader.Find("Shader Graphs/Decal");
        if (shader == null)
        {
            Debug.LogError("[DEMO] URP decal shader 'Shader Graphs/Decal' not found.");
            return;
        }

        var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
        if (material == null)
        {
            material = new Material(shader);
            AssetDatabase.CreateAsset(material, MaterialPath);
        }

        material.shader = shader;
        material.SetTexture("Base_Map", AssetDatabase.LoadAssetAtPath<Texture2D>(TexturePath));
        material.enableInstancing = true;
        EditorUtility.SetDirty(material);

        if (!Directory.Exists(PrefabFolder)) Directory.CreateDirectory(PrefabFolder);

        var go = new GameObject("Demo_MixerFormula_Decal");
        var projector = go.AddComponent<DecalProjector>();
        projector.material = material;
        projector.size = DecalSize;
        projector.pivot = new Vector3(0f, 0f, DecalSize.z * 0.5f);
        go.AddComponent<DemoOnly>();

        PrefabUtility.SaveAsPrefabAsset(go, PrefabPath);
        Object.DestroyImmediate(go);
        AssetDatabase.SaveAssets();

        Selection.activeObject = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        Debug.Log($"[DEMO] Mixer formula decal ready: {PrefabPath}. Place it on the wall next to the Mixer in Level_03.");
    }

    // Tools > Demo > Place Mixer Formula On Wall: open Level_03 and run it. Finds the Mixer (or uses the selected object),
    // looks for the nearest wall around it and sticks the formula board there at eye height. Undo (Ctrl+Z) removes it.
    [MenuItem("Tools/Demo/Place Mixer Formula On Wall")]
    public static void PlaceOnWall()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        if (prefab == null)
        {
            Create();
            prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (prefab == null) return;
        }

        Transform mixer = Selection.activeTransform;
        if (mixer == null || mixer.GetComponentInParent<Mixer>() == null)
        {
            Mixer found = Object.FindAnyObjectByType<Mixer>(FindObjectsInactive.Exclude);
            if (found == null && mixer == null)
            {
                EditorUtility.DisplayDialog("Mixer Formula", "No Mixer in the open scene. Open Level_03 (or select the object to put the board next to) and try again.", "OK");
                return;
            }
            if (found != null) mixer = found.transform;
        }
        else
        {
            mixer = mixer.GetComponentInParent<Mixer>().transform;
        }

        Bounds bounds = new Bounds(mixer.position, Vector3.one);
        foreach (Renderer r in mixer.GetComponentsInChildren<Renderer>()) bounds.Encapsulate(r.bounds);
        float floorY = bounds.min.y;
        float boardY = floorY + 1.6f;

        Physics.SyncTransforms();
        Vector3 origin = new Vector3(bounds.center.x, floorY + 1.2f, bounds.center.z);

        RaycastHit best = default;
        bool hasHit = false;
        for (int i = 0; i < 16; i++)
        {
            Vector3 dir = Quaternion.Euler(0f, i * 22.5f, 0f) * Vector3.forward;
            foreach (RaycastHit hit in Physics.RaycastAll(origin, dir, 8f, ~0, QueryTriggerInteraction.Ignore))
            {
                if (hit.transform.IsChildOf(mixer)) continue;
                if (Mathf.Abs(hit.normal.y) > 0.3f) continue; // floors, roofs, slopes
                if (hit.collider.attachedRigidbody != null && !hit.collider.attachedRigidbody.isKinematic) continue; // props
                if (!hasHit || hit.distance < best.distance) { best = hit; hasHit = true; }
            }
        }

        if (!hasHit)
        {
            EditorUtility.DisplayDialog("Mixer Formula", "No wall found within 8 m of the Mixer. The board was placed next to the Mixer; move it onto a wall by hand.", "OK");
        }

        var board = (GameObject)PrefabUtility.InstantiatePrefab(prefab, SceneManager.GetActiveScene());
        Undo.RegisterCreatedObjectUndo(board, "Place Mixer Formula");

        if (hasHit)
        {
            Vector3 normal = new Vector3(best.normal.x, 0f, best.normal.z).normalized;
            board.transform.position = new Vector3(best.point.x, boardY, best.point.z) + normal * 0.05f;
            board.transform.rotation = Quaternion.LookRotation(-normal, Vector3.up); // projector Z goes into the wall
        }
        else
        {
            board.transform.position = new Vector3(bounds.max.x + 0.5f, boardY, bounds.center.z);
        }

        EditorSceneManager.MarkSceneDirty(board.scene);
        Selection.activeGameObject = board;
        SceneView.lastActiveSceneView?.FrameSelected();
        Debug.Log($"[DEMO] Mixer formula board placed{(hasHit ? $" on '{best.collider.name}'" : "")}. Check it in the Scene view and save the scene (Ctrl+S).");
    }
}
