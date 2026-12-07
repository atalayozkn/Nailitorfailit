using System.Collections.Generic;
using ItemScript;
using Mirror;
using UnityEngine;

// A loose item that ends up inside or under a placed floor tile can't be picked up any more and bugs the tile. This puts it
// back on top. Runs in singleplayer and, in multiplayer, on the server only (which then tells everyone).
public class BuriedItemRescue : MonoBehaviour
{
    private const float Interval = 0.5f;
    private const float MaxTileThickness = 0.6f; // only flat (floor) tiles; walls have nothing "under" them
    private const float MaxDepth = 1.5f;         // an item further below belongs to a lower floor
    private const float Margin = 0.03f;
    private const float LiftGap = 0.1f;

    private readonly List<Collider> tiles = new List<Collider>();
    private float nextCheckAt;
    private float nextTileScanAt;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Boot()
    {
        if (FindAnyObjectByType<BuriedItemRescue>() != null) return;

        var go = new GameObject("BuriedItemRescue");
        DontDestroyOnLoad(go);
        go.AddComponent<BuriedItemRescue>();
    }

    private void Update()
    {
        if (Time.time < nextCheckAt) return;
        nextCheckAt = Time.time + Interval;

        if (NetworkClient.active && !NetworkServer.active) return;

        if (Time.time >= nextTileScanAt)
        {
            nextTileScanAt = Time.time + 3f;
            ScanTiles();
        }

        if (tiles.Count == 0) return;

        foreach (CarriableObject_SP item in FindObjectsByType<CarriableObject_SP>(FindObjectsSortMode.None))
        {
            if (item.transform.parent != null || item.IsOccupied() || item.IsStowed) continue;
            if (!item.TryGetComponent(out Rigidbody body) || body.isKinematic) continue;
            if (!TryGetBounds(item, out Bounds bounds)) continue;
            if (!TryFindTileAbove(bounds.center, out float top)) continue;

            // Keep the item's own offset between its pivot and its lowest point, so it lands on the tile and not inside it.
            Vector3 position = item.transform.position;
            position.y += top + LiftGap - bounds.min.y;
            Move(item, body, position);
            Debug.Log($"[RESCUE] '{item.name}' was under a tile, moved on top (y={position.y:0.00}).");
        }
    }

    private void ScanTiles()
    {
        tiles.Clear();

        foreach (MonoBehaviour behaviour in FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (behaviour is IBuildableTile && behaviour.TryGetComponent(out Collider collider)) tiles.Add(collider);
        }
    }

    private bool TryFindTileAbove(Vector3 point, out float top)
    {
        top = 0f;

        foreach (Collider tile in tiles)
        {
            if (tile == null || !tile.enabled || tile.isTrigger || !tile.gameObject.activeInHierarchy) continue;

            Bounds b = tile.bounds;
            if (b.size.y > MaxTileThickness) continue;
            if (point.x < b.min.x || point.x > b.max.x || point.z < b.min.z || point.z > b.max.z) continue;
            if (point.y > b.max.y - Margin || point.y < b.max.y - MaxDepth) continue;

            top = b.max.y;
            return true;
        }

        return false;
    }

    private static bool TryGetBounds(CarriableObject_SP item, out Bounds bounds)
    {
        bounds = default;
        bool found = false;

        foreach (Collider collider in item.GetComponentsInChildren<Collider>())
        {
            if (!collider.enabled || collider.isTrigger) continue;

            if (!found) bounds = collider.bounds;
            else bounds.Encapsulate(collider.bounds);
            found = true;
        }

        return found;
    }

    private static void Move(CarriableObject_SP item, Rigidbody body, Vector3 position)
    {
        if (NetworkServer.active && item.TryGetComponent(out CarriableObject_MP networked))
        {
            if (networked.Carrier == null) networked.ServerDropFromStationAt(position, Vector3.zero);
            return;
        }

        item.transform.position = position;
        body.position = position;
        body.linearVelocity = Vector3.zero;
        body.angularVelocity = Vector3.zero;
        body.WakeUp();
    }
}
