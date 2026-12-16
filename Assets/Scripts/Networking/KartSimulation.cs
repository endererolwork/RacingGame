using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace Race
{
    /// <summary>
    /// Something stepped by <see cref="KartSimulation"/> on every network tick.
    /// </summary>
    public interface ISimulatedKart
    {
        /// <summary>Client only: rewind to the server state and replay if needed.</summary>
        void Reconcile(int tick, float deltaTime);

        /// <summary>Read input for this tick and apply it as forces.</summary>
        void ApplyInput(int tick, float deltaTime);

        /// <summary>Physics has been stepped: record and send state.</summary>
        void AfterPhysicsStep(int tick);
    }

    /// <summary>
    /// Owns the physics clock while a network session is running. Physics is stepped by
    /// hand on Netcode's tick (not by Unity's FixedUpdate) so that the client and the
    /// server move karts in the same fixed steps and the client can replay old ticks.
    /// </summary>
    public static class KartSimulation
    {
        static readonly List<ISimulatedKart> karts = new();
        static NetworkManager networkManager;
        static SimulationMode previousMode;

        public static float DeltaTime { get; private set; } = 1f / 60f;
        public static bool IsRunning => networkManager != null;

        public static void Register(ISimulatedKart kart, NetworkManager manager)
        {
            if (!karts.Contains(kart)) karts.Add(kart);
            if (networkManager != null) return;

            networkManager = manager;
            DeltaTime = 1f / manager.NetworkConfig.TickRate;
            previousMode = Physics.simulationMode;
            Physics.simulationMode = SimulationMode.Script;
            manager.NetworkTickSystem.Tick += OnTick;
        }

        public static void Unregister(ISimulatedKart kart)
        {
            karts.Remove(kart);
            if (karts.Count > 0 || networkManager == null) return;

            if (networkManager.NetworkTickSystem != null)
            {
                networkManager.NetworkTickSystem.Tick -= OnTick;
            }

            networkManager = null;
            Physics.simulationMode = previousMode;
        }

        /// <summary>Steps the physics scene once. Also used by replays.</summary>
        public static void StepPhysics() => Physics.Simulate(DeltaTime);

        static void OnTick()
        {
            int tick = networkManager.LocalTime.Tick;

            // Iterate over a copy: a kart may despawn while we are stepping.
            ISimulatedKart[] snapshot = karts.ToArray();

            foreach (ISimulatedKart kart in snapshot) kart.Reconcile(tick, DeltaTime);
            foreach (ISimulatedKart kart in snapshot) kart.ApplyInput(tick, DeltaTime);

            StepPhysics();

            foreach (ISimulatedKart kart in snapshot) kart.AfterPhysicsStep(tick);
        }

        // Support "Enter Play Mode" without domain reload
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            karts.Clear();
            networkManager = null;
        }
    }
}
