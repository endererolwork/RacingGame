using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;

namespace Kart {
    public class NetworkStartUI : MonoBehaviour {
        [SerializeField] Button startHostButton;
        [SerializeField] Button startClientButton;
        
        void Start() {
            startHostButton.onClick.AddListener(StartHost);
            startClientButton.onClick.AddListener(StartClient);
        }
        
        void StartHost() {
            Debug.Log("Starting host");
            NetworkManager.Singleton.StartHost();
            Hide();
        }

        void StartClient() {
            Debug.Log("Starting client");
            NetworkManager.Singleton.StartClient();
            Hide();
        }

        void Hide() {
            // The stats readout lives on its own object because this one is switched off.
            new GameObject(nameof(NetworkStatsHud)).AddComponent<NetworkStatsHud>();
            gameObject.SetActive(false);
        }
    }
}