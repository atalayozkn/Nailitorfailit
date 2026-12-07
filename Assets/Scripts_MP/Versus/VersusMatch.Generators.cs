using System.Collections.Generic;
using Mirror;
using UnityEngine;

// Generator sabotage: hit the rival's station generator with the bat and it stops giving power until its owner has pressed
// "use" on it a few times. The server decides, every machine applies the same state.
public partial class VersusMatch
{
    private const int GeneratorRepairPresses = 4;
    private const float GeneratorImmunitySeconds = 8f;  // after a repair it can't be broken again right away
    private const float GeneratorPressInterval = 0.35f;
    private const float GeneratorReach = 4f;            // server side distance check

    private readonly Dictionary<uint, int> generatorDamage = new Dictionary<uint, int>();
    private readonly Dictionary<uint, float> generatorSafeUntil = new Dictionary<uint, float>();
    private readonly Dictionary<uint, float> generatorPressedAt = new Dictionary<uint, float>();

    // The station (netId) whose generator stands in front of `body`, belongs to the other side and still works.
    public uint FindRivalGenerator(Transform body, float reach)
    {
        uint best = 0;
        float nearest = float.MaxValue;

        foreach (Generator_Prototype generator in FindObjectsByType<Generator_Prototype>(FindObjectsSortMode.None))
        {
            if (generator.IsBroken || !IsForeign(generator)) continue;

            NetworkIdentity station = generator.GetComponentInParent<NetworkIdentity>();
            if (station == null) continue;

            Vector3 point = generator.transform.position;
            if (generator.TryGetComponent(out Collider collider)) point = collider.bounds.ClosestPoint(body.position + Vector3.up * 0.6f);

            Vector3 flat = point - body.position;
            flat.y = 0f;
            float distance = flat.magnitude;
            if (distance > reach || (distance > 0.3f && Vector3.Angle(body.forward, flat) > 75f)) continue;
            if (distance >= nearest) continue;

            nearest = distance;
            best = station.netId;
        }

        return best;
    }

    private static Generator_Prototype GeneratorOf(NetworkIdentity station) =>
        station != null ? station.GetComponentInChildren<Generator_Prototype>(true) : null;

    // The identity sits on the player package root, which stays at the spawn point: the walking body is the child.
    private static Vector3 BodyPosition(NetworkIdentity identity)
    {
        PlayerScripts.PlayerNetwork_MP player = identity.GetComponentInChildren<PlayerScripts.PlayerNetwork_MP>(true);
        return player != null ? player.transform.position : identity.transform.position;
    }

    private bool ServerBreakGenerator(NetworkIdentity swinger, uint stationId)
    {
        if (winner != NoWinner) return false;
        if (!NetworkServer.spawned.TryGetValue(stationId, out NetworkIdentity station)) return false;

        Generator_Prototype generator = GeneratorOf(station);
        if (generator == null) return false;

        int owner = OwnerSide(generator);
        int attacker = SideIndexOf(swinger.netId);
        if (owner < 0 || attacker < 0 || owner == attacker) return false;
        if ((generator.transform.position - BodyPosition(swinger)).sqrMagnitude > GeneratorReach * GeneratorReach) return false;
        if (generatorDamage.TryGetValue(stationId, out int left) && left > 0) return false;
        if (generatorSafeUntil.TryGetValue(stationId, out float safe) && Time.time < safe) return false;

        SendGenerator(stationId, GeneratorRepairPresses);
        return true;
    }

    private void OnServerGeneratorRepair(NetworkConnectionToClient conn, VersusGeneratorMessage message)
    {
        if (conn.identity == null || !NetworkServer.spawned.TryGetValue(message.station, out NetworkIdentity station)) return;
        if (!generatorDamage.TryGetValue(message.station, out int left) || left <= 0) return;

        Generator_Prototype generator = GeneratorOf(station);
        if (generator == null || OwnerSide(generator) != SideIndexOf(conn.identity.netId)) return;
        if ((generator.transform.position - BodyPosition(conn.identity)).sqrMagnitude > GeneratorReach * GeneratorReach) return;
        if (generatorPressedAt.TryGetValue(message.station, out float last) && Time.time - last < GeneratorPressInterval) return;
        generatorPressedAt[message.station] = Time.time;

        if (left == 1) generatorSafeUntil[message.station] = Time.time + GeneratorImmunitySeconds;
        SendGenerator(message.station, left - 1);
    }

    private void SendGenerator(uint station, int left)
    {
        generatorDamage[station] = left;
        InteractionDebug.Log($"[VERSUS] generator of station {station}: {(left > 0 ? "broken, " + left + " repair presses left" : "repaired")}");
        NetworkServer.SendToAll(new VersusGeneratorMessage { station = station, left = left }, Channels.Reliable, true);
    }

    private void ApplyGenerator(VersusGeneratorMessage message)
    {
        if (!NetworkClient.spawned.TryGetValue(message.station, out NetworkIdentity station)) return;

        Generator_Prototype generator = GeneratorOf(station);
        if (generator == null) return;

        generator.SetDamage(message.left, GeneratorRepairPresses);
        VersusBrokenGenerator.Show(generator, message.left > 0);
        if (message.left <= 0) VfxManager.Play(VfxId.HazardRepaired, generator.transform.position);
    }

    private void RequestGeneratorRepair(PlayerScripts.PlayerInteractionNetwork_MP player, Generator_Prototype generator)
    {
        NetworkIdentity station = generator.GetComponentInParent<NetworkIdentity>();
        if (station == null) return;

        if (player.TryGetComponent(out PlayerStateMachine state) &&
            (state.currentPlayerState == PlayerStates.Idle || state.currentPlayerState == PlayerStates.Navigation))
        {
            if (player.TryGetComponent(out PlayerInteractionHandler handler)) handler.HoldInteractFor(0.5f);
            state.ChangeToInteractState();
        }

        NetworkClient.Send(new VersusGeneratorMessage { station = station.netId });
    }
}
