using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Game.Net;
using Mirror;
using UnityEngine;

namespace Game.App
{
    public sealed class LoadAcceptanceRecorder : MonoBehaviour
    {
        private readonly HashSet<int> _seen = new();
        private readonly Dictionary<int, double> _lastSamples = new();
        private StreamWriter _writer;
        private StreamWriter _simulationWriter;
        private int _pose;
        private bool _poseApplied;
        private double _nextFlush;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Create()
        {
            if (!Debug.isDebugBuild || Array.IndexOf(Environment.GetCommandLineArgs(), "--loadaccept-output") < 0)
            {
                return;
            }

            new GameObject("Load acceptance recorder").AddComponent<LoadAcceptanceRecorder>();
        }

        private static string Option(string name, string fallback)
        {
            string[] arguments = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(arguments, name);
            return index >= 0 && index + 1 < arguments.Length ? arguments[index + 1] : fallback;
        }

        private void Awake()
        {
            string directory = Option("--loadaccept-output", Application.persistentDataPath);
            string name = Option("--loadaccept-name", "snapshots");
            _pose = int.Parse(Option("--loadaccept-pose", "0"), CultureInfo.InvariantCulture);
            Directory.CreateDirectory(directory);
            _writer = new StreamWriter(Path.Combine(directory, name + ".csv"));
            _writer.WriteLine("server,network_time,index,initial,reappeared,x,y,world_x,world_y,world_z,local_error,pose,own_visible");
            if (name == "server")
            {
                _simulationWriter = new StreamWriter(Path.Combine(directory, "simulation.csv"));
                _simulationWriter.WriteLine("network_time,index,x,y");
            }
            LoadTargetNet.SnapshotObserved += Observe;
        }

        private void Update()
        {
            if (!_poseApplied && NetworkManager.singleton is LoadTestNetworkManager manager && manager.ArenaRoot != null)
            {
                if (_pose > 0)
                {
                    manager.ArenaRoot.SetPositionAndRotation(
                        new Vector3(_pose * 3, _pose, -_pose * 2),
                        Quaternion.Euler(0, _pose * 17, 0));
                    manager.ArenaRoot.localScale = Vector3.one * (0.02f * (_pose + 1));
                }

                _poseApplied = true;
            }

            if (Time.realtimeSinceStartupAsDouble >= _nextFlush)
            {
                _nextFlush = Time.realtimeSinceStartupAsDouble + 1;
                _writer.Flush();
                if (_simulationWriter != null && NetworkServer.active)
                {
                    foreach (NetworkIdentity identity in NetworkServer.spawned.Values)
                    {
                        if (identity != null && identity.TryGetComponent(out LoadTargetNet target))
                        {
                            Vector2 point = target.ArenaPosition;
                            _simulationWriter.WriteLine(FormattableString.Invariant(
                                $"{NetworkTime.time:R},{target.Index},{point.x:R},{point.y:R}"));
                        }
                    }

                    _simulationWriter.Flush();
                }
            }
        }

        private void Observe(LoadTargetNet target, double time, Vector2 point, bool initial, bool server)
        {
            bool reappeared = false;
            if (!server)
            {
                if (!initial && _lastSamples.TryGetValue(target.Index, out double previous) && time - previous < 1)
                {
                    return;
                }

                if (initial)
                {
                    reappeared = !_seen.Add(target.Index);
                }

                _lastSamples[target.Index] = time;
            }

            Vector3 local = target.transform.localPosition;
            Vector3 world = target.transform.position;
            double error = Vector2.Distance(new Vector2(local.x, local.z), point);
            bool ownVisible = NetworkClient.localPlayer != null
                && NetworkClient.spawned.ContainsKey(NetworkClient.localPlayer.netId);
            _writer.WriteLine(FormattableString.Invariant(
                $"{server},{time:R},{target.Index},{initial},{reappeared},{point.x:R},{point.y:R},{world.x:R},{world.y:R},{world.z:R},{error:R},{(_poseApplied ? _pose : 0)},{ownVisible}"));
        }

        private void OnDestroy()
        {
            LoadTargetNet.SnapshotObserved -= Observe;
            _writer?.Dispose();
            _simulationWriter?.Dispose();
        }
    }
}
