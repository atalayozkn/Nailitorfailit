using UnityEngine;

public class StartDemoButton : MonoBehaviour
{
    public void StartDemo()
    {
        GameManager.Instance.PlayLevel(DemoConfig.IsDemo ? DemoConfig.LevelIndex : 2);
    }
}
