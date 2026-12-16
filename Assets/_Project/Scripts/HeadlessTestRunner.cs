using System;
using System.Globalization;
using System.Linq;
using Race;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;

namespace Kart {
    /// <summary>
    /// Automated multiplayer smoke test, driven by command line arguments. Does nothing
    /// unless one of -rg-host / -rg-server / -rg-client is given.
    ///
    ///   RacingGame.exe -batchmode -nographics -rg-host -rg-botdrive -rg-duration 40 -logFile host.log
    ///   RacingGame.exe -batchmode -nographics -rg-client -rg-botdrive -rg-latency 100 -rg-loss 3 -logFile client.log
    ///
    /// -rg-botdrive    the local player's kart is driven by the AI, so it actually races
    /// -rg-duration N  quit after N seconds and print a summary line starting with RG_TEST_SUMMARY
    /// -rg-latency MS / -rg-jitter MS / -rg-loss %   simulated bad network (development builds)
    /// </summary>
    public class HeadlessTestRunner : MonoBehaviour {
        enum Mode { None, Host, Server, Client }

        Mode mode;
        bool botDrive;
        float duration = 30f;
        float startTime;
        float nextLog;
        bool botAttached;
        Vector3 startPosition;
        bool hasStartPosition;
        float distanceDriven;
        Vector3 lastPosition;
        float maxSpeed;
        int errorCount;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Bootstrap() {
            string[] args = Environment.GetCommandLineArgs();
            if (!args.Any(a => a is "-rg-host" or "-rg-server" or "-rg-client")) return;

            var runner = new GameObject(nameof(HeadlessTestRunner)).AddComponent<HeadlessTestRunner>();
            DontDestroyOnLoad(runner.gameObject);
        }

        void Awake() {
            string[] args = Environment.GetCommandLineArgs();
            mode = args.Contains("-rg-host") ? Mode.Host : args.Contains("-rg-server") ? Mode.Server : Mode.Client;
            botDrive = args.Contains("-rg-botdrive");
            duration = ReadFloat(args, "-rg-duration", duration);
            Application.logMessageReceived += CountErrors;
            Application.runInBackground = true;
        }

        void OnDestroy() => Application.logMessageReceived -= CountErrors;

        void CountErrors(string condition, string stackTrace, LogType type) {
            if (type is LogType.Error or LogType.Exception or LogType.Assert) errorCount++;
        }

        void Start() {
            NetworkManager manager = NetworkManager.Singleton;
            if (manager == null) {
                Debug.LogError("RG_TEST no NetworkManager in scene");
                Quit(1);
                return;
            }

            string[] args = Environment.GetCommandLineArgs();
            var transport = manager.GetComponent<UnityTransport>();
            if (transport != null) {
                string ip = ReadString(args, "-rg-ip", "127.0.0.1");
                transport.ConnectionData.Address = ip;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
#pragma warning disable CS0618 // still works in 1.4 when Multiplayer Tools is not installed
                transport.SetDebugSimulatorParameters(
                    (int)ReadFloat(args, "-rg-latency", 0),
                    (int)ReadFloat(args, "-rg-jitter", 0),
                    (int)ReadFloat(args, "-rg-loss", 0));
#pragma warning restore CS0618
#endif
            }

            var startUI = FindObjectOfType<NetworkStartUI>();
            if (startUI != null) startUI.gameObject.SetActive(false);

            bool started = mode switch {
                Mode.Host => manager.StartHost(),
                Mode.Server => manager.StartServer(),
                _ => manager.StartClient(),
            };

            Debug.Log($"RG_TEST started {mode}: {started}");
            if (!started) Quit(1);
            startTime = Time.realtimeSinceStartup;
        }

        void Update() {
            NetworkManager manager = NetworkManager.Singleton;
            if (manager == null) return;

            CarController localKart = null;
            NetworkObject player = manager.LocalClient?.PlayerObject;
            if (player != null) player.TryGetComponent(out localKart);

            if (localKart != null) {
                if (botDrive && !botAttached) AttachBot(localKart);
                TrackDistance(localKart.transform.position, localKart.Velocity.magnitude);
            }

            float elapsed = Time.realtimeSinceStartup - startTime;

            if (elapsed >= nextLog) {
                nextLog = elapsed + 2f;
                LogStatus(manager, localKart, elapsed);
            }

            if (elapsed >= duration) {
                LogSummary(manager, localKart);
                Quit(0);
            }
        }

        void AttachBot(CarController kart) {
            var spawner = FindObjectOfType<KartSpawner>();
            if (spawner == null) return;

            var bot = kart.gameObject.AddComponent<AIInput>();
            bot.AddCircuit(spawner.Circuit);
            bot.AddDriverData(spawner.DriverData);
            kart.SetInput(bot);
            botAttached = true;
            Debug.Log("RG_TEST bot is driving the local kart");
        }

        void TrackDistance(Vector3 position, float speed) {
            if (!hasStartPosition) {
                startPosition = lastPosition = position;
                hasStartPosition = true;
                return;
            }

            float step = Vector3.Distance(lastPosition, position);
            if (step < 20f) distanceDriven += step; // ignore teleports (resets, corrections)
            lastPosition = position;
            maxSpeed = Mathf.Max(maxSpeed, speed);
        }

        void LogStatus(NetworkManager manager, CarController localKart, float elapsed) {
            ulong rtt = manager.IsServer || !manager.IsConnectedClient
                ? 0
                : manager.NetworkConfig.NetworkTransport.GetCurrentRtt(NetworkManager.ServerClientId);

            int karts = FindObjectsOfType<CarController>().Length;
            string local = localKart == null
                ? "no local kart"
                : $"pos {localKart.transform.position:F1} speed {localKart.Velocity.magnitude:F1} corrections {localKart.Corrections}";

            Debug.Log($"RG_TEST t={elapsed:F0}s {mode} connected={manager.IsConnectedClient || manager.IsServer} " +
                      $"clients={(manager.IsServer ? manager.ConnectedClientsIds.Count : -1)} karts={karts} rtt={rtt}ms " +
                      $"tick={manager.LocalTime.Tick} {local}");
        }

        void LogSummary(NetworkManager manager, CarController localKart) {
            int karts = FindObjectsOfType<CarController>().Length;
            Debug.Log("RG_TEST_SUMMARY " + string.Join(" ",
                $"mode={mode}",
                $"connected={manager.IsConnectedClient || manager.IsServer}",
                $"karts={karts}",
                $"localKart={localKart != null}",
                $"distance={distanceDriven:F0}m",
                $"maxSpeed={maxSpeed:F1}",
                $"netDisplacement={(hasStartPosition ? Vector3.Distance(startPosition, lastPosition) : 0):F0}m",
                $"corrections={(localKart != null ? localKart.Corrections : 0)}",
                $"errors={errorCount}"));
        }

        static void Quit(int code) {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit(code);
#endif
        }

        static float ReadFloat(string[] args, string name, float fallback) {
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length &&
                   float.TryParse(args[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out float value)
                ? value
                : fallback;
        }

        static string ReadString(string[] args, string name, string fallback) {
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
        }
    }
}
