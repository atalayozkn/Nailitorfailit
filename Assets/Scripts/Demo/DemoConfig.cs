using UnityEngine;

// Steam demo settings. The demo is the full game built with the DEMO_BUILD scripting define (see Tools > Demo in the
// editor): only Level 03 ("Demo Level") is playable, single player and co-op, and the end screen points to the full game's store page.
public static class DemoConfig
{
#if DEMO_BUILD
    public static bool IsDemo => true;
#else
    public static bool IsDemo => false;
#endif

    // Index in GameSceneManager.scenes (0 Menu, 1 Tutorial, 2 Level_01, 3 Level_02, 4 Level_03 ...).
    public const int LevelIndex = 4;
    public const string LevelSceneName = "Level_03";
    public const string LevelScenePath = "Assets/Scenes/Level_03.unity";
    public const string LevelDisplayName = "Demo Level";

    // The demo keeps its own save file so that it never touches the full game's progress.
    public const string SaveFileName = "save_demo.json";

    public const uint FullGameAppId = 4577740;
    public const uint DemoAppId = 5217180;

    // The App ID this build runs as on Steam.
    public static uint SteamAppId => IsDemo ? DemoAppId : FullGameAppId;
    public const string FullGameStoreUrl = "https://store.steampowered.com/app/4577740/Nail_It_Or_Fail_It/";
    public const string WishlistLabel = "Wishlist";
    public const string BuyLabel = "Buy Full Game";

    // True for the demo's own level; every other level is closed in the demo.
    public static bool IsAllowedLevel(int levelIndex) => !IsDemo || levelIndex == LevelIndex;

    // Opens the full game's store page (the player wishlists it there).
    public static void OpenWishlist() => OpenStore(Steamworks.EOverlayToStoreFlag.k_EOverlayToStoreFlag_None);

    // Opens the full game's store page with the game already added to the cart.
    public static void OpenBuy() => OpenStore(Steamworks.EOverlayToStoreFlag.k_EOverlayToStoreFlag_AddToCartAndShow);

    private static void OpenStore(Steamworks.EOverlayToStoreFlag flag)
    {
        // In the Steam overlay when it is running in this game (the player never leaves the game).
        bool overlay = false;
        try
        {
            overlay = SteamManager.Initialized && Steamworks.SteamUtils.IsOverlayEnabled();
            if (overlay) Steamworks.SteamFriends.ActivateGameOverlayToStore(new Steamworks.AppId_t(FullGameAppId), flag);
        }
        catch (System.Exception e)
        {
            Debug.LogWarning("[DEMO] Steam overlay store failed: " + e.Message);
            overlay = false;
        }

        Debug.Log($"[DEMO] Store page ({flag}): {(overlay ? "Steam overlay" : "browser")}. steam={SteamManager.Initialized}");
        if (overlay) return;

        // No overlay (game not started from Steam, overlay off ...): the browser opens behind a fullscreen game, so the
        // game steps aside (minimizes) to show it.
        Application.OpenURL(FullGameStoreUrl);
        MinimizeWindow();
    }

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern System.IntPtr GetActiveWindow();
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool ShowWindow(System.IntPtr hWnd, int nCmdShow);

    private static void MinimizeWindow()
    {
        const int SW_MINIMIZE = 6;
        System.IntPtr window = GetActiveWindow();
        if (window != System.IntPtr.Zero) ShowWindow(window, SW_MINIMIZE);
    }
#else
    private static void MinimizeWindow() { }
#endif
}
