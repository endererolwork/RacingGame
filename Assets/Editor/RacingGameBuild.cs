using System.Collections.Generic;
using System.Reflection;
using Unity.Netcode;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Race.EditorTools
{
    /// <summary>
    /// Build helpers, usable from the menu or from the command line:
    /// Unity.exe -batchmode -quit -projectPath . -executeMethod Race.EditorTools.RacingGameBuild.BuildWindowsDevelopment
    /// </summary>
    public static class RacingGameBuild
    {
        const string BuildPath = "Builds/Windows/RacingGame.exe";

        static readonly string[] Scenes = { "Assets/Scenes/Level1.unity" };

        static readonly string[] NetworkPrefabs =
        {
            "Assets/Prefabs/Cars/Kart.prefab",
            "Assets/Prefabs/Cars/RedCar.prefab",
            "Assets/Prefabs/Cars/CarGray.prefab",
        };

        /// <summary>
        /// Copied prefabs keep the NetworkObject id of the prefab they were copied from,
        /// and Netcode then cannot tell them apart. This regenerates the ids.
        /// </summary>
        [MenuItem("RacingGame/Regenerate Network Prefab Ids")]
        public static bool RegenerateNetworkPrefabIds()
        {
            // The method name differs between Netcode versions; OnValidate calls it in all of them.
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            MethodInfo generate = typeof(NetworkObject).GetMethod("GenerateGlobalObjectIdHash", flags)
                                  ?? typeof(NetworkObject).GetMethod("OnValidate", flags);
            if (generate == null)
            {
                Debug.LogWarning("[RacingGame] Could not find a way to regenerate NetworkObject ids; reimport the car prefabs by hand");
            }

            // GlobalObjectIdHash is internal in Netcode, so it is read by reflection.
            FieldInfo hashField = typeof(NetworkObject).GetField("GlobalObjectIdHash",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

            var seen = new Dictionary<uint, string>();
            bool unique = true;

            foreach (string path in NetworkPrefabs)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab == null || !prefab.TryGetComponent(out NetworkObject networkObject))
                {
                    Debug.LogError($"[RacingGame] {path} has no NetworkObject");
                    unique = false;
                    continue;
                }

                uint before = hashField != null ? (uint)hashField.GetValue(networkObject) : 0u;
                generate?.Invoke(networkObject, null);
                uint hash = hashField != null ? (uint)hashField.GetValue(networkObject) : 0u;

                // Only save when the id really changed, so builds do not rewrite the prefabs.
                if (hash != before) EditorUtility.SetDirty(networkObject);
                Debug.Log($"[RacingGame] {path} GlobalObjectIdHash={hash}");

                if (seen.TryGetValue(hash, out string other))
                {
                    Debug.LogError($"[RacingGame] {path} has the same id as {other}");
                    unique = false;
                }

                seen[hash] = path;
            }

            AssetDatabase.SaveAssets();
            return unique;
        }

        [MenuItem("RacingGame/Build Windows (Development)")]
        public static void BuildWindowsDevelopment()
        {
            bool idsOk = RegenerateNetworkPrefabIds();

            BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = Scenes,
                locationPathName = BuildPath,
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.Development,
            });

            bool buildOk = report.summary.result == BuildResult.Succeeded;
            Debug.Log($"[RacingGame] Build {report.summary.result}, {report.summary.totalErrors} errors, ids unique: {idsOk}");

            if (Application.isBatchMode)
            {
                EditorApplication.Exit(buildOk && idsOk ? 0 : 1);
            }
        }
    }
}
