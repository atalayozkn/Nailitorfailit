using System.Text;
using Interactions;
using Interactions.Networking;
using ItemScript;
using Mirror;
using UnityEngine;
using UnityEngine.SceneManagement;

public class PlayerInteractRouter_MP : NetworkBehaviour
{
    [Tooltip("Per-player dog bowl. The owner's machine runs the dog, so it owns the number; everyone else copies it.")]
    [SyncVar(hook = nameof(OnBowlFoodChanged))]
    private int bowlFood = -1;

    private FoodBowl cachedBowl;
    private int reportedFood = -1;
    private float nextReportAt;

    // This component sits on the body, the dog and its bowl are under a sibling: always search the whole package.
    private FoodBowl PackageBowl => cachedBowl != null ? cachedBowl : cachedBowl = netIdentity.GetComponentInChildren<FoodBowl>(true);

    public void RequestInteract(Component interactable)
    {
        if (interactable == null) return;

        // Every player package has the same name, so a target inside one is addressed by its identity plus the path under it.
        NetworkIdentity holder = interactable.GetComponentInParent<NetworkIdentity>(true);
        uint holderId = holder != null ? holder.netId : 0;
        string sceneName = interactable.gameObject.scene.name;
        string path = PathOf(interactable.transform, holderId != 0 ? holder.transform : null);

        InteractionDebug.Log($"[{name}] player-routed interact: '{interactable.name}' " +
                             $"({sceneName} :: {path})");

        if (isServer) ServerRoute(holderId, sceneName, path, netIdentity);
        else CmdRequestInteract(holderId, sceneName, path);
    }

    public void RequestFeedBowl(FoodBowl bowl)
    {
        InteractionDebug.Log($"[{name}] feed-bowl request (local entry), bowl='{bowl?.name}'");

        if (isServer) ServerFeedBowl(netIdentity);
        else CmdRequestFeedBowl();
    }

    [Command]
    private void CmdRequestInteract(uint holderId, string sceneName, string path) => ServerRoute(holderId, sceneName, path, netIdentity);

    [Command]
    private void CmdRequestFeedBowl() => ServerFeedBowl(netIdentity);

    [Server]
    private void ServerRoute(uint holderId, string sceneName, string path, NetworkIdentity requester)
    {
        Transform target = Resolve(holderId, sceneName, path);
        if (target == null)
        {
            InteractionDebug.Log($"player-routed interact: '{path}' (holder {holderId}) not found in '{sceneName}', ignored.");
            return;
        }

        IInteractionNetworkProxy proxy = target.GetComponent<IInteractionNetworkProxy>();
        if (proxy != null)
        {
            Component interactable = FindInteractable(target);
            proxy.RequestInteract(requester, interactable);
            return;
        }

        // The bowl and the dog belong to one player's package (in Together there is only the host's): that package's own
        // router handles them, whoever pressed.
        bool isBowl = target.TryGetComponent(out FoodBowl _);
        if (isBowl || target.TryGetComponent(out DogInteractionHelper _))
        {
            NetworkIdentity package = target.GetComponentInParent<NetworkIdentity>(true);
            PlayerInteractRouter_MP owner = package != null ? package.GetComponentInChildren<PlayerInteractRouter_MP>(true) : null;
            if (owner == null) owner = this;

            if (isBowl) owner.ServerFeedBowl(requester, true);
            else if (owner.connectionToClient != null) owner.TargetPetDog();
            return;
        }

        if (target.TryGetComponent(out Shop shop))
        {
            shop.ServerInteract(requester);
            return;
        }

        InteractionDebug.Log($"player-routed interact: '{path}' has no MP handler " +
                             $"(add a proxy or a ServerInteract method).");
    }

    [Server]
    public void ServerFeedBowl(NetworkIdentity requester, bool ownBowl = false)
    {
        FoodBowl bowl = ownBowl ? PackageBowl : ResolveBowlFor(requester);
        if (bowl == null)
        {
            Debug.LogError($"PlayerInteractRouter_MP: no FoodBowl found for " +
                           $"'{requester?.name ?? "host"}'.", this);
            return;
        }

        PlayerInteractionHandler handler = PlayerInteractionResolver.ForIdentity(requester);
        CarriableObject_SP carried = handler != null ? handler.GetCurrentCarriable() : null;

        InteractionDebug.Log($"ServerFeedBowl: bowl='{bowl.name}' handler={(handler != null)} " +
                             $"carried='{(carried != null ? carried.name : "-")}' " +
                             $"type={(carried != null ? carried.carriableType.ToString() : "-")} " +
                             $"food={bowlFood}/{bowl.GetMaxFood()}");

        if (carried == null || carried.carriableType != CarriableType.PetFood)
        {
            InteractionDebug.Log("ServerFeedBowl: refused - the requester is not carrying pet food.");
            return;
        }

        int current = bowlFood < 0 ? bowl.GetCurrentFood() : bowlFood;
        if (current >= bowl.GetMaxFood())
        {
            InteractionDebug.Log("ServerFeedBowl: refused - the bowl is full.");
            return;
        }

        if (carried.TryGetComponent(out CarriableObject_MP carriableMp))
            carriableMp.ServerConsumeNetworked(requester);
        else
            carried.OnConsume();

        if (handler != null) handler.ClearCarriedObject();

        bowlFood = Mathf.Min(current + bowl.GetPerFillAmount(), bowl.GetMaxFood());
        if (connectionToClient != null) TargetAddFood(bowl.GetPerFillAmount());

        InteractionDebug.Log($"ServerFeedBowl: bowl now {bowlFood}/{bowl.GetMaxFood()}");
    }

    // The owner's bowl is the real one: add there, Update reports the new level.
    [TargetRpc]
    private void TargetAddFood(int amount)
    {
        if (PackageBowl == null) return;
        PackageBowl.ApplyNetworkedFood(PackageBowl.GetCurrentFood() + amount);
        reportedFood = -1;
    }

    [TargetRpc]
    private void TargetPetDog()
    {
        DogInteractionHelper dog = netIdentity.GetComponentInChildren<DogInteractionHelper>(true);
        if (dog != null) dog.OnInteract();
    }

    // The dog eats on its owner's machine only, so that machine tells the others how full the bowl is.
    private void Update()
    {
        if (!isOwned || Time.unscaledTime < nextReportAt) return;
        nextReportAt = Time.unscaledTime + 0.25f;

        if (PackageBowl == null) return;
        int food = PackageBowl.GetCurrentFood();
        if (food == reportedFood) return;
        reportedFood = food;

        if (isServer) bowlFood = food;
        else CmdReportBowlFood(food);
    }

    [Command]
    private void CmdReportBowlFood(int food) => bowlFood = food;

    private void OnBowlFoodChanged(int oldValue, int newValue)
    {
        if (newValue < 0 || isOwned) return;

        if (PackageBowl != null) PackageBowl.ApplyNetworkedFood(newValue);
    }

    private FoodBowl ResolveBowlFor(NetworkIdentity requester)
    {
        if (requester != null)
        {
            FoodBowl owned = requester.GetComponentInChildren<FoodBowl>(true);
            if (owned != null) return owned;
        }

        return PackageBowl;
    }

    private static Transform Resolve(uint holderId, string sceneName, string path)
    {
        if (holderId != 0)
        {
            if (!NetworkServer.spawned.TryGetValue(holderId, out NetworkIdentity holder)) return null;
            return string.IsNullOrEmpty(path) ? holder.transform : holder.transform.Find(path);
        }

        Scene scene = SceneManager.GetSceneByName(sceneName);
        if (!scene.IsValid() || string.IsNullOrEmpty(path)) return null;

        Transform target = FindByPath(scene, path);
        return target != null ? target : FindShopByPathTail(scene, path);
    }

    private static Transform FindByPath(Scene scene, string path)
    {
        int slash = path.IndexOf('/');
        string rootName = slash < 0 ? path : path.Substring(0, slash);

        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (root.name != rootName) continue;

            Transform found = slash < 0 ? root.transform : root.transform.Find(path.Substring(slash + 1));
            if (found != null) return found;
        }

        return null;
    }

    private static Transform FindShopByPathTail(Scene scene, string path)
    {
        foreach (Shop shop in UnityEngine.Object.FindObjectsByType<Shop>(
                     FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (shop == null) continue;
            if (shop.gameObject.scene != scene) continue;

            string candidate = PathOf(shop.transform);

            if (candidate == path || candidate.EndsWith("/" + path) || path.EndsWith("/" + candidate))
            {
                InteractionDebug.Log($"player-routed interact: matched '{shop.name}' by path tail " +
                                     $"('{candidate}').");
                return shop.transform;
            }
        }

        return null;
    }

    private static Component FindInteractable(Transform target)
    {
        foreach (Component c in target.GetComponents<Component>())
        {
            if (c is IInteractable) return c;
        }

        return target;
    }

    // Path from the scene root, or from below `stop` when given.
    private static string PathOf(Transform t, Transform stop = null)
    {
        if (t == stop) return string.Empty;
        var sb = new StringBuilder(t.name);

        while (t.parent != null && t.parent != stop)
        {
            t = t.parent;
            sb.Insert(0, t.name + "/");
        }

        return sb.ToString();
    }
}
