
using System.Collections;
using Interactions;
using Interactions.Networking;
using ItemScript;
using Mirror;
using UnityEngine;
using UnityEngine.InputSystem;

namespace PlayerScripts
{
    [RequireComponent(typeof(PlayerInteractionHandler))]
    [RequireComponent(typeof(PlayerStateMachine))]
    public class PlayerInteractionNetwork_MP : NetworkBehaviour
    {
        [Header("References")]
        [SerializeField] private PlayerInteractionHandler interactionHandlerSp;
        [SerializeField] private PlayerStateMachine stateMachine;

        [Header("Input")]
        [SerializeField] private InputActionReference interactAction;

        [Header("Detection")]
        [SerializeField] private Transform detectionOrigin;
        [SerializeField] private LayerMask interactableMask;
        [SerializeField] private float detectionInterval = 0.05f;

        [Header("Forward Detection")]
        [SerializeField] private float forwardDistance = 1.4f;
        [SerializeField] private float forwardRadius = 0.25f;

        [Header("Ground Detection")]
        [SerializeField] private float groundForwardOffset = 0.65f;
        [SerializeField] private float groundHeight = 0.8f;
        [SerializeField] private float groundDistance = 1.3f;
        [SerializeField] private float groundRadius = 0.35f;

        [Header("Duration Settings")]
        [SerializeField] private float interactCooldown = 1.0f;

        [Tooltip("Hedef isini bir kare kacirsa, bu sure boyunca onceki hedef korunur (saniye).")]
        [SerializeField] private float targetGraceSeconds = 0.35f;

        private IInteractable currentInteractable;
        private InteractableType currentInteractableType;

        private bool isInteractOnCooldown;
        private Coroutine detectionRoutine;

        private readonly RaycastHit[] hits = new RaycastHit[12];

        // Hooks for a mode built on top of this stack (versus). Both stay null in co-op, which then behaves as before.
        // InteractOverride: return true when the mode handled or refused the press itself.
        public static System.Func<PlayerInteractionNetwork_MP, Component, bool> InteractOverride;
        // HoverFilter: return true for targets that must not light up for the local player.
        public static System.Func<Component, bool> HoverFilter;

        public IInteractable CurrentInteractable => currentInteractable;
        public InteractableType CurrentInteractableType => currentInteractableType;

        private void Awake()
        {
            if (interactionHandlerSp == null) interactionHandlerSp = GetComponent<PlayerInteractionHandler>();
            if (stateMachine == null) stateMachine = GetComponent<PlayerStateMachine>();

            if (interactionHandlerSp != null)
                interactionHandlerSp.enabled = false;
        }

        public override void OnStartLocalPlayer()
        {
            base.OnStartLocalPlayer();

            int sceneLayers = MpLevelInstaller.InteractableLayers;

            if (sceneLayers != 0)
            {
                int widened = interactableMask.value | sceneLayers;

                if (widened != interactableMask.value)
                {
                    interactableMask = widened;
                    InteractionDebug.Log($"[{name}] interact mask widened to {widened} " +
                                         $"(scene interactable layers {sceneLayers}).");
                }
            }

            InteractionDebug.Log($"[{name}] local player interaction wrapper [{InteractionDebug.Version}]");

            if (interactAction != null && interactAction.action != null)
                InteractionDebug.Log($"[{name}] interact action '{interactAction.action.name}' " +
                                     $"map='{interactAction.action.actionMap?.name}' " +
                                     $"bindings={interactAction.action.bindings.Count} " +
                                     $"enabled={interactAction.action.enabled}");
            else
                Debug.LogError($"[{name}] interactAction is NOT wired - the interact key can never fire.");

            interactAction.action.Enable();
            detectionRoutine = StartCoroutine(TargetDetectionRoutine());

            // SP look-at panel, MP kaynakli: hedef adi + etkilesim etiketi (sadece sahibinde).
            // Not in headless test clients: the key-name query crashes natively without a display.
            if (!Application.isBatchMode)
            LookAtInfoUI.CreateMp(transform.root,
                () =>
                {
                    return TryGetLookAtInfoMp(out LookAtInfo lookInfo) ? lookInfo : default;
                },
                gamepad => interactionHandlerSp.GetInteractBindingLabel(gamepad));
        }

        public override void OnStopLocalPlayer()
        {
            base.OnStopLocalPlayer();

            interactAction.action.Disable();

            if (detectionRoutine != null)
            {
                StopCoroutine(detectionRoutine);
                detectionRoutine = null;
            }

            currentInteractable?.OnHoverOff();
        }

        private void Update()
        {
            SyncInventory();

            if (!isLocalPlayer) return;

            HandleSlotInput();

            if (interactAction != null && interactAction.action != null && !interactAction.action.enabled)
                interactAction.action.Enable();

            if (isInteractOnCooldown) return;

            if (interactAction == null || interactAction.action == null)
            {
                WarnMissingActionOnce();
                return;
            }

            if (!interactAction.action.IsPressed()) return;

            InteractionDebug.Log($"[{name}] interact key down (target={(currentInteractable as Component)?.name ?? "none"}, " +
                                 $"carried={(interactionHandlerSp.GetCurrentCarriable() != null ? interactionHandlerSp.GetCurrentCarriable().name : "none")})");

            if (currentInteractable == null) RefreshTarget();
            if (currentInteractable == null && interactionHandlerSp.GetCurrentCarriable() == null)
            {
                InteractionDebug.Log($"[{name}] interact basildi ama hedef yok (menzilde etkilesim nesnesi yok).");
                return;
            }

            HandleInteract();
            isInteractOnCooldown = true;
            Invoke(nameof(ResetInteractCooldown), Mathf.Clamp(interactCooldown, 0.05f, 0.3f));
        }

        private IEnumerator TargetDetectionRoutine()
        {
            WaitForSeconds wait = new WaitForSeconds(detectionInterval);

            while (true)
            {
                RefreshTarget();
                yield return wait;
            }
        }

        private float lastTargetTime;
        private bool missingActionWarned;
        private float nextRangeLogAt;

        private void WarnMissingActionOnce()
        {
            if (missingActionWarned) return;

            missingActionWarned = true;

            string referenceState = interactAction == null ? "missing" : "set";
            Debug.LogError($"[{name}] interactAction/action is null - interact input is dead " +
                           $"(reference {referenceState}).");
        }

        private void LogEmptyDetection()
        {
            if (Time.unscaledTime < nextRangeLogAt) return;

            nextRangeLogAt = Time.unscaledTime + 2f;
            InteractionDebug.Log($"[{name}] no interactable in range " +
                                 $"(forward {forwardDistance}m/r{forwardRadius}, ground {groundDistance}m/r{groundRadius}, " +
                                 $"mask={(int)interactableMask.value})");
        }

        // Same data the SP handler feeds the look-at panel with, sourced from the MP wrapper state.
        private bool TryGetLookAtInfoMp(out LookAtInfo info)
        {
            info = default;
            if (!isLocalPlayer || stateMachine.currentPlayerState == PlayerStates.Dead) return false;

            if (currentInteractable is UnityEngine.Object target && target != null)
            {
                if (!(currentInteractable is ILookAtInfo provider)) return false;

                CarriableObject_SP carried = currentInteractableType == InteractableType.Grabbable
                    ? null
                    : interactionHandlerSp.GetCurrentCarriable();
                info = provider.GetLookAtInfo(carried);
                return !string.IsNullOrEmpty(info.Name);
            }

            CarriableObject_SP held = interactionHandlerSp.GetCurrentCarriable();
            if (held == null) return false;
            info = LookAtInfo.Ready(LookAtText.ItemName(held), "Drop");
            return true;
        }

        private void RefreshTarget()
        {
            IInteractable interactable = FindForwardInteractable();

            if (interactable == null)
            {
                interactable = FindGroundInteractable();
            }

            if (interactable == null)
            {
                if (currentInteractable != null &&
                    Time.unscaledTime - lastTargetTime <= targetGraceSeconds)
                {
                    return;
                }

                if (currentInteractable == null) LogEmptyDetection();

                SetCurrentInteractable(null);
                return;
            }

            lastTargetTime = Time.unscaledTime;
            SetCurrentInteractable(interactable);
        }

        private void SetCurrentInteractable(IInteractable interactable)
        {
            if (interactable == currentInteractable) return;

            currentInteractable?.OnHoverOff();
            currentInteractable = interactable;

            if (currentInteractable == null)
            {
                currentInteractableType = default;
                return;
            }

            currentInteractableType = currentInteractable.InteractableType;
            if (HoverFilter == null || !(currentInteractable is Component hovered) || !HoverFilter(hovered))
                currentInteractable.OnHoverOn();
        }

        private void HandleInteract()
        {
            CarriableObject_SP currentCarriable = interactionHandlerSp.GetCurrentCarriable();

            if (currentCarriable == null && currentInteractable == null) return;

            if (InteractOverride != null && currentInteractable is Component target && InteractOverride(this, target)) return;

            if (currentCarriable != null && currentInteractable == null)
            {
                RequestDrop(currentCarriable);
                return;
            }

            if (currentCarriable != null && currentInteractableType == InteractableType.Grabbable)
            {
                // With a free inventory slot the held item is stowed by the pickup, otherwise it is swapped out.
                if (interactionHandlerSp.PickupWouldSwap()) RequestDrop(currentCarriable);
                DispatchInteract(currentInteractable);
                return;
            }

            DispatchInteract(currentInteractable);
            stateMachine.ChangeToInteractState();
        }

        private void DispatchInteract(IInteractable interactable)
        {
            InteractionDebug.Log($"[{name}] dispatch on '{(interactable as Component)?.name ?? "?"}' " +
                                 $"type={interactable?.InteractableType}");

            if (interactable is Component component)
            {
                if (component.TryGetComponent(out CarriableObject_MP carriableMp))
                {
                    InteractionDebug.Log($"[{name}] -> pickup/drop of networked carriable '{component.name}'");
                    carriableMp.NotifyPickedUp(interactionHandlerSp);
                    return;
                }

                IInteractionNetworkProxy proxy = component.GetComponentInParent<IInteractionNetworkProxy>();

                if (proxy is NetworkBehaviour proxyBehaviour && proxyBehaviour.netIdentity == null)
                {
                    InteractionDebug.Log($"[{name}] proxy {proxy.GetType().Name} on '{component.name}' " +
                                         "has no NetworkIdentity; routing through the player instead");
                    proxy = null;
                }

                if (proxy != null)
                {
                    InteractionDebug.Log($"[{name}] -> proxy {proxy.GetType().Name} for '{component.name}'");

                    proxy.RequestInteract(netIdentity, component);
                    return;
                }

                NetworkIdentity ownIdentity = netIdentity;

                if (ownIdentity != null && TryGetComponent(out PlayerInteractRouter_MP router))
                {
                    InteractionDebug.Log($"[{name}] -> player-routed interact for '{component.name}'");
                    router.RequestInteract(component);
                    return;
                }

                bool clientOnly = NetworkClient.active && !NetworkServer.active;

                if (clientOnly)
                {
                    InteractionDebug.Log($"[{name}] -> NO PROXY for '{component.name}' " +
                                         "- client'ta yerel etkilesim BLOKLANDI (hayalet obje olusmasin)");
                    return;
                }

                InteractionDebug.Log($"[{name}] -> NO PROXY for '{component.name}' (host yerel fallback)");
            }

            interactable.OnInteract();
        }

        #region INVENTORY LAYOUT

        // Every machine replays the pick-ups, drops and slot changes on its own copy of the inventory. One step missed or
        // applied in another order left a copy different for good: the host then saw another item in hand than the
        // player did, so placing a tile or feeding the dog did nothing. The server's copy is the one that counts, so it
        // publishes its layout and a client copy that stays different takes it over.
        public struct InventoryLayout
        {
            public uint first, second, third;
            public int active;

            public uint this[int i] => i == 0 ? first : i == 1 ? second : third;
        }

        private const float LayoutCheckInterval = 0.25f;
        // Longer than any request / answer round trip, so a change still on its way is not mistaken for drift.
        private const float LayoutDriftSeconds = 1.5f;

        [SyncVar] private InventoryLayout serverLayout;
        private float nextLayoutCheckAt;
        private float driftSince = -1f;

        private void SyncInventory()
        {
            if (interactionHandlerSp == null || netIdentity == null || netId == 0 || Time.unscaledTime < nextLayoutCheckAt) return;
            nextLayoutCheckAt = Time.unscaledTime + LayoutCheckInterval;

            InventoryLayout local = ReadLayout();

            if (isServer)
            {
                if (!local.Equals(serverLayout)) serverLayout = local;
                return;
            }

            PlayerStateMachine state = interactionHandlerSp.GetComponentInParent<PlayerStateMachine>(true);
            bool busy = state != null && (state.currentPlayerState == PlayerStates.Emote ||
                                          state.currentPlayerState == PlayerStates.Dead ||
                                          state.currentPlayerState == PlayerStates.Stunned);

            if (busy || local.Equals(serverLayout))
            {
                driftSince = -1f;
                return;
            }

            if (driftSince < 0f) driftSince = Time.unscaledTime;
            if (Time.unscaledTime - driftSince < LayoutDriftSeconds) return;
            driftSince = -1f;

            var items = new CarriableObject_SP[PlayerInteractionHandler.InventorySize];
            for (int i = 0; i < items.Length; i++)
            {
                if (serverLayout[i] == 0) continue;
                if (!NetworkClient.spawned.TryGetValue(serverLayout[i], out NetworkIdentity item)) return; // not here yet
                items[i] = item.GetComponent<CarriableObject_SP>();
            }

            CarriableObject_MP.HealCount++;
            InteractionDebug.Log($"[MP-HEAL] '{name}': inventory differed from the server's, layout re-applied.");
            interactionHandlerSp.ForceNetworkedLayout(items, serverLayout.active);
        }

        private InventoryLayout ReadLayout() => new InventoryLayout
        {
            first = SlotNetId(0),
            second = SlotNetId(1),
            third = SlotNetId(2),
            active = interactionHandlerSp.GetActiveSlot()
        };

        private uint SlotNetId(int index)
        {
            CarriableObject_SP item = interactionHandlerSp.GetSlotItem(index);
            return item != null && item.TryGetComponent(out NetworkIdentity identity) ? identity.netId : 0;
        }

        #endregion

        #region INVENTORY SLOTS

        // 1/2/3 (and the numpad) pick a slot, gamepad dpad down/up cycle. The owner checks that the switch is allowed
        // (calm state), the server tells every machine, and each copy of the handler applies the same change.
        private void HandleSlotInput()
        {
            if (Application.isBatchMode || ChatUI.IsAnyOpen) return;

            int wanted = -1;
            int size = PlayerInteractionHandler.InventorySize;

            Keyboard keyboard = Keyboard.current;
            if (keyboard != null)
            {
                if (keyboard.digit1Key.wasPressedThisFrame || keyboard.numpad1Key.wasPressedThisFrame) wanted = 0;
                else if (keyboard.digit2Key.wasPressedThisFrame || keyboard.numpad2Key.wasPressedThisFrame) wanted = 1;
                else if (keyboard.digit3Key.wasPressedThisFrame || keyboard.numpad3Key.wasPressedThisFrame) wanted = 2;
            }

            Gamepad pad = Gamepad.current;
            if (wanted < 0 && pad != null)
            {
                int active = interactionHandlerSp.GetActiveSlot();
                if (pad.dpad.down.wasPressedThisFrame) wanted = (active + 1) % size;
                else if (pad.dpad.up.wasPressedThisFrame) wanted = (active + size - 1) % size;
            }

            if (wanted >= 0) RequestSlot(wanted);
        }

        public void RequestSlot(int index)
        {
            if (!interactionHandlerSp.CanSelectSlot(index)) return;

            if (isServer) RpcApplySlot(index);
            else CmdSelectSlot(index);
        }

        [Command]
        private void CmdSelectSlot(int index)
        {
            if (index < 0 || index >= PlayerInteractionHandler.InventorySize) return;
            RpcApplySlot(index);
        }

        [ClientRpc]
        private void RpcApplySlot(int index)
        {
            interactionHandlerSp.ApplyNetworkedSlot(index);
        }

        #endregion

        private void RequestDrop(CarriableObject_SP carriable)
        {
            if (carriable.TryGetComponent(out CarriableObject_MP carriableMp))
            {
                carriableMp.NotifyDropped(interactionHandlerSp);
                return;
            }

            carriable.OnDrop();
        }

        #region UTILITIES

        private IInteractable FindForwardInteractable()
        {
            int count = Physics.SphereCastNonAlloc(detectionOrigin.position, forwardRadius, detectionOrigin.forward, hits, forwardDistance, interactableMask);
            return GetClosestInteractable(count, detectionOrigin.position);
        }

        private IInteractable FindGroundInteractable()
        {
            Vector3 origin = transform.position + transform.forward * groundForwardOffset + Vector3.up * groundHeight;
            int count = Physics.SphereCastNonAlloc(origin, groundRadius, Vector3.down, hits, groundDistance, interactableMask);
            return GetClosestInteractable(count, origin);
        }

        // The nearest interactable. A sphere cast reports distance 0 for every collider it already overlaps at its start, so a
        // big collider (a floor or blueprint slab, a wide station) next to the player tied with - and often beat - the small
        // object right in front of them: the focus jumped to something farther away (most visible in the Compete level). The
        // distance to the object's centre breaks those ties and weighs a little in general.
        private IInteractable GetClosestInteractable(int hitCount, Vector3 origin)
        {
            float bestScore = float.MaxValue;
            IInteractable closestInteractable = null;

            for (int i = 0; i < hitCount; i++)
            {
                Collider hitCollider = hits[i].collider;
                if (hitCollider == null) continue;
                if (!hitCollider.TryGetComponent<IInteractable>(out var interactable)) continue;

                float score = hits[i].distance + 0.35f * Vector3.Distance(origin, hitCollider.bounds.center);
                if (score >= bestScore) continue;

                bestScore = score;
                closestInteractable = interactable;
            }
            return closestInteractable;
        }

        private void ResetInteractCooldown()
        {
            isInteractOnCooldown = false;
        }

        #endregion
    }
}
