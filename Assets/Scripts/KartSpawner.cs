using System.Collections.Generic;
using Cinemachine;
using Unity.Netcode;
using UnityEngine;
using Utilities;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

namespace Race
{
    /// <summary>
    /// Puts karts on the grid.
    /// Offline (no NetworkManager in the scene): spawns the player and AI karts locally.
    /// Online: approves joining players, gives each one a free grid slot, and fills the
    /// remaining slots with server-controlled AI karts.
    /// </summary>
    public class KartSpawner : MonoBehaviour
    {
        [SerializeField] Circuit circuit;
        [SerializeField] AIDriverData _aiDriverData;
        [SerializeField] GameObject[] aiKartPrefabs;

        [Header("Offline")]
        [SerializeField] GameObject playerKartPrefab;
        [SerializeField] CinemachineVirtualCamera playerCamera;

        [Header("Multiplayer")]
        [Tooltip("Grid slots kept for human players. The rest are filled with AI.")]
        [SerializeField, Min(1)] int maxPlayers = 2;
        [SerializeField] bool fillWithAI = true;

        readonly Dictionary<ulong, int> slotByClient = new();
        NetworkManager networkManager;

        public Circuit Circuit => circuit;
        public AIDriverData DriverData => _aiDriverData;

        int PlayerSlots => Mathf.Min(maxPlayers, circuit.spawnPoints.Length);

        void Start()
        {
            networkManager = NetworkManager.Singleton;

            if (networkManager == null)
            {
                SpawnOffline();
                return;
            }

            // Must be set before StartHost/StartClient, on every machine.
            networkManager.NetworkConfig.ConnectionApproval = true;
            networkManager.ConnectionApprovalCallback = ApproveConnection;
            networkManager.OnServerStarted += SpawnAIKarts;
            networkManager.OnClientDisconnectCallback += FreeSlot;
        }

        void OnDestroy()
        {
            if (networkManager == null) return;

            networkManager.OnServerStarted -= SpawnAIKarts;
            networkManager.OnClientDisconnectCallback -= FreeSlot;
            networkManager.ConnectionApprovalCallback = null;
        }

        #region Online

        void ApproveConnection(NetworkManager.ConnectionApprovalRequest request,
            NetworkManager.ConnectionApprovalResponse response)
        {
            int slot = FindFreeSlot();
            if (slot < 0)
            {
                response.Approved = false; // race is full
                return;
            }

            slotByClient[request.ClientNetworkId] = slot;
            Transform spawnPoint = circuit.spawnPoints[slot];

            response.Approved = true;
            response.CreatePlayerObject = true;
            response.Position = spawnPoint.position;
            response.Rotation = spawnPoint.rotation;
        }

        int FindFreeSlot()
        {
            for (int slot = 0; slot < PlayerSlots; slot++)
            {
                if (!slotByClient.ContainsValue(slot)) return slot;
            }

            return -1;
        }

        void FreeSlot(ulong clientId) => slotByClient.Remove(clientId);

        void SpawnAIKarts()
        {
            if (!fillWithAI || aiKartPrefabs.Length == 0) return;

            for (int slot = PlayerSlots; slot < circuit.spawnPoints.Length; slot++)
            {
                GameObject kart = BuildAIKart(circuit.spawnPoints[slot]);
                kart.GetComponent<NetworkObject>().Spawn(destroyWithScene: true);
            }
        }

        #endregion

        #region Offline

        void SpawnOffline()
        {
            Transform playerSpawn = circuit.spawnPoints[0];
            GameObject playerKart = Instantiate(playerKartPrefab, playerSpawn.position, playerSpawn.rotation);

            if (playerCamera != null)
            {
                playerCamera.Follow = playerKart.transform;
                playerCamera.LookAt = playerKart.transform;
            }

            for (int slot = 1; slot < circuit.spawnPoints.Length; slot++)
            {
                BuildAIKart(circuit.spawnPoints[slot]);
            }
        }

        #endregion

        GameObject BuildAIKart(Transform spawnPoint)
        {
            GameObject prefab = aiKartPrefabs[Random.Range(0, aiKartPrefabs.Length)];
            return new AIKartBuilder(prefab, circuit, _aiDriverData, spawnPoint).Build();
        }
    }

    /// <summary>
    /// Creates an AI kart: instantiates the prefab and gives it an AI driver.
    /// </summary>
    public class AIKartBuilder
    {
        readonly GameObject prefab;
        readonly AIDriverData data;
        readonly Circuit circuit;
        readonly Transform spawnPoint;

        public AIKartBuilder(GameObject prefab, Circuit circuit, AIDriverData data, Transform spawnPoint)
        {
            this.prefab = prefab;
            this.circuit = circuit;
            this.data = data;
            this.spawnPoint = spawnPoint;
        }

        public GameObject Build()
        {
            GameObject instance = Object.Instantiate(prefab, spawnPoint.position, spawnPoint.rotation);
            var aiInput = instance.GetOrAdd<AIInput>();

            aiInput.AddCircuit(circuit);
            aiInput.AddDriverData(data);
            instance.GetComponent<CarController>().SetInput(aiInput);

            return instance;
        }
    }
}
