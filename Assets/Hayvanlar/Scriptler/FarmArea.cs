using UnityEngine;

// The fenced patch farm animals wander in. Moving this object moves the whole area with it.
public class FarmArea : MonoBehaviour
{
    [Tooltip("Size of the walkable patch in local space (x = width, z = depth).")]
    [SerializeField] private Vector2 size = new(17f, 14f);
    [SerializeField] private Vector3 offset;

    public Vector3 RandomPoint()
    {
        var local = offset + new Vector3(Random.Range(-0.5f, 0.5f) * size.x, 0f, Random.Range(-0.5f, 0.5f) * size.y);
        return transform.TransformPoint(local);
    }

    public bool Contains(Vector3 world, float margin = 0f)
    {
        var local = transform.InverseTransformPoint(world) - offset;
        return Mathf.Abs(local.x) <= size.x * 0.5f - margin && Mathf.Abs(local.z) <= size.y * 0.5f - margin;
    }

    public Vector3 Clamp(Vector3 world, float margin = 0f)
    {
        var local = transform.InverseTransformPoint(world) - offset;
        float hx = Mathf.Max(0f, size.x * 0.5f - margin), hz = Mathf.Max(0f, size.y * 0.5f - margin);
        local.x = Mathf.Clamp(local.x, -hx, hx);
        local.z = Mathf.Clamp(local.z, -hz, hz);
        var result = transform.TransformPoint(local + offset);
        result.y = world.y;
        return result;
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.matrix = transform.localToWorldMatrix;
        Gizmos.color = new Color(1f, 0.85f, 0.3f, 0.9f);
        Gizmos.DrawWireCube(offset + Vector3.up * 0.05f, new Vector3(size.x, 0.1f, size.y));
    }
}
