using UnityEngine;

// Put on anything that belongs to the Steam demo only (e.g. the Mixer formula decal in Level_03):
// it switches itself off in the full game.
public class DemoOnly : MonoBehaviour
{
    private void Awake()
    {
        if (!DemoConfig.IsDemo) gameObject.SetActive(false);
    }
}
