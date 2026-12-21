using UnityEngine;

public class StartTutorialButton : MonoBehaviour
{
    public void StartDemo()
    {
        // The demo has no tutorial: controls are explained with pop-ups in the demo level.
        GameManager.Instance.PlayLevel(DemoConfig.IsDemo ? DemoConfig.LevelIndex : 1);
    }
}
