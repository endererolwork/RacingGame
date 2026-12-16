using Race;
using Unity.Netcode;
using UnityEngine;

namespace Kart {
    /// <summary>
    /// Small on-screen readout: role, ping and how often the local kart was corrected
    /// by the server. Useful together with the Unity Transport debug simulator
    /// (NetworkManager > UnityTransport > Debug Simulator) to test bad connections.
    /// </summary>
    public class NetworkStatsHud : MonoBehaviour {
        const float RefreshInterval = 0.5f;

        string text = string.Empty;
        float nextRefresh;

        void Update() {
            if (Time.unscaledTime < nextRefresh) return;
            nextRefresh = Time.unscaledTime + RefreshInterval;

            NetworkManager manager = NetworkManager.Singleton;
            if (manager == null || !manager.IsListening) {
                text = string.Empty;
                return;
            }

            string role = manager.IsHost ? "Host" : manager.IsServer ? "Server" : "Client";
            ulong rtt = manager.IsServer
                ? 0
                : manager.NetworkConfig.NetworkTransport.GetCurrentRtt(NetworkManager.ServerClientId);

            int corrections = 0;
            NetworkObject player = manager.LocalClient?.PlayerObject;
            if (player != null && player.TryGetComponent(out CarController kart)) {
                corrections = kart.Corrections;
            }

            text = $"{role}  |  RTT {rtt} ms  |  Tick {manager.LocalTime.Tick}  |  Corrections {corrections}";
        }

        void OnGUI() {
            if (string.IsNullOrEmpty(text)) return;
            GUI.Label(new Rect(10, 10, 600, 24), text);
        }
    }
}
