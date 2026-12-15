using System;
using System.Globalization;
using System.IO;
using Mirror;
using UnityEngine;

namespace Game.Net
{
    public sealed class LoadTestRecorder : MonoBehaviour
    {
        private readonly NetworkTrafficWindow _traffic = new();
        private LoadTestNetworkManager _manager;
        private StreamWriter _writer;
        private double _start = double.NaN;
        private double _last;
        private int _repeat = 1;
        private string _runId;
        private string _commit;
        private long _lastRebuilds;
        private double _lastCost;
        private RuntimePerformanceWindow _performance;
        private Transport _boundTransport;
        private int _lastPublications;
        private long _lastSnapshots;
        public int ObservedTargets { get; private set; }

        private void Awake()
        {
            _manager = GetComponent<LoadTestNetworkManager>();
            _commit = NetworkBuildInfo.Commit();
            _runId = DateTime.UtcNow.ToString("yyyyMMddTHHmmss", CultureInfo.InvariantCulture) + "_" + Guid.NewGuid().ToString("N");
        }

        private void OnEnable()
        {
            _performance = new RuntimePerformanceWindow();
            NetworkDiagnostics.InMessageEvent += Incoming;
            NetworkDiagnostics.OutMessageEvent += Outgoing;
        }

        private void Incoming(NetworkDiagnostics.MessageInfo info)
        {
            _traffic.Message(true, info.bytes, info.count);
        }

        private void Outgoing(NetworkDiagnostics.MessageInfo info)
        {
            _traffic.Message(false, info.bytes, info.count);
        }

        private void Update()
        {
            _performance?.SampleFrame(Time.unscaledDeltaTime);
            try
            {
                Capture();
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                Debug.LogWarning("Load CSV failed: " + exception.Message);
                Close();
                _repeat = 4;
            }
        }

        private void Capture()
        {
            if (_repeat > 3)
            {
                return;
            }

            int connections = NetworkServer.connections.Count;
            if (!NetworkServer.active)
            {
                connections = 0;
                foreach (NetworkIdentity identity in NetworkClient.spawned.Values)
                {
                    if (identity != null && identity.GetComponent<LoadObserverNet>() != null)
                    {
                        connections++;
                    }
                }
            }

            bool ready = connections == 10 && (NetworkServer.active
                || (NetworkClient.ready && NetworkClient.localPlayer != null));
            if (!ready)
            {
                _start = double.NaN;
                if (_writer != null)
                {
                    Close();
                    _repeat = 4;
                }

                return;
            }

            double now = Time.realtimeSinceStartupAsDouble;
            if (double.IsNaN(_start))
            {
                _start = now;
            }

            if (now - _start < 10)
            {
                return;
            }

            if (_writer == null)
            {
                BindTransport();
                _performance.Clear();
                _lastPublications = _manager.Publications;
                _lastSnapshots = _manager.DeliveredTargetSnapshots;
                string directory = Path.Combine(Application.persistentDataPath, "LoadReports");
                Directory.CreateDirectory(directory);
                _writer = new StreamWriter(Path.Combine(directory, _runId + "_" + _repeat + ".csv"));
                _writer.WriteLine("run_id,repeat,role,build_guid,protocol,seed,targets,aoi,radius,cell_size,rebuild_interval_s,network_time,elapsed_s,connections,observed_targets,server_tick,rebuilds,aoi_ms,bytes_in_s,bytes_out_s,messages_in_s,messages_out_s,rtt_ms,commit,send_rate,packing,publication_hz,target_snapshots_in_s,packing_error_units,fps,cpu_main_thread_ms,gc_alloc_bytes_frame,transport_bytes_in_s,transport_bytes_out_s,transport_batches_in_s,transport_batches_out_s,udp_packets_in_s,udp_packets_out_s,performance_source");
                _traffic.Clear();
                _last = now;
                _lastRebuilds = _manager.Interest.Rebuilds;
                _lastCost = _manager.Interest.TotalMilliseconds;
                return;
            }

            if (now - _last < 1)
            {
                return;
            }

            ObservedTargets = 0;
            foreach (NetworkIdentity identity in NetworkClient.spawned.Values)
            {
                if (identity != null && identity.TryGetComponent(out LoadTargetNet target)
                    && (!NetworkServer.active || (NetworkServer.localConnection != null
                        && identity.observers.ContainsKey(NetworkServer.localConnection.connectionId))))
                {
                    ObservedTargets++;
                }
            }

            NetworkTrafficSample traffic = _traffic.Take(now - _last);
            RuntimePerformanceSample performance = _performance.Take();
            double publicationHz = double.NaN;
            double delivered = double.NaN;
            double packingError = double.NaN;
            if (NetworkServer.active)
            {
                publicationHz = (_manager.Publications - _lastPublications) / (now - _last);
                packingError = 0;
                foreach (NetworkIdentity identity in NetworkServer.spawned.Values)
                {
                    if (identity != null && identity.TryGetComponent(out LoadTargetNet target))
                    {
                        packingError = Math.Max(packingError, target.PackingError);
                    }
                }
            }
            else
            {
                delivered = (_manager.DeliveredTargetSnapshots - _lastSnapshots) / (now - _last);
            }

            _lastPublications = _manager.Publications;
            _lastSnapshots = _manager.DeliveredTargetSnapshots;
            LoadTestSettings settings = _manager.Settings;
            string rtt = NetworkClient.isConnected ? (NetworkTime.rtt * 1000).ToString("0.###", CultureInfo.InvariantCulture) : "N/A";
            string observed = NetworkClient.isConnected ? ObservedTargets.ToString(CultureInfo.InvariantCulture) : "N/A";
            string tick = "N/A";
            string rebuilds = "N/A";
            string cost = "N/A";
            if (NetworkServer.active)
            {
                tick = _manager.SimulationTicks.ToString(CultureInfo.InvariantCulture);
                rebuilds = (_manager.Interest.Rebuilds - _lastRebuilds).ToString(CultureInfo.InvariantCulture);
                cost = (_manager.Interest.TotalMilliseconds - _lastCost).ToString(CultureInfo.InvariantCulture);
            }

            _writer.WriteLine(FormattableString.Invariant(
                $"{_runId},{_repeat},{settings.Role},{Application.buildGUID},{Game.Core.NetworkProtocol.ProtocolVersion},{settings.Seed},{settings.Count},{settings.Mode},{settings.Radius},20,{settings.RebuildInterval},{NetworkTime.time},{now - _start - 10},{connections},{observed},{tick},{rebuilds},{cost},{traffic.MessageBytesIn},{traffic.MessageBytesOut},{traffic.MessagesIn},{traffic.MessagesOut},{rtt},{_commit},{settings.SendRate},{settings.HalfPacking},{Number(publicationHz)},{Number(delivered)},{Number(packingError)},{Number(performance.Fps)},{Number(performance.MainThreadMs)},{Number(performance.GcBytesPerFrame)},{traffic.PayloadBytesIn},{traffic.PayloadBytesOut},{traffic.BatchesIn},{traffic.BatchesOut},N/A,N/A,ProfilerRecorder Main Thread ns->ms;GC Allocated In Frame bytes/frame;unscaled frame time"));
            _writer.Flush();
            _last = now;
            _lastRebuilds = _manager.Interest.Rebuilds;
            _lastCost = _manager.Interest.TotalMilliseconds;
            if (now - _start >= 70)
            {
                Close();
                _repeat++;
                _start = now;
            }
        }

        private void OnGUI()
        {
            GUILayout.Label($"Load: {_manager.Settings.Role} | {_manager.Settings.Mode} | targets {ObservedTargets}/{_manager.Settings.Count} | connections {NetworkServer.connections.Count}/10 | rebuilds {_manager.Interest.Rebuilds} | AOI ms {_manager.Interest.TotalMilliseconds:0.00}");
        }

        private void Close()
        {
            _writer?.Dispose();
            _writer = null;
        }

        private void OnDisable()
        {
            _performance?.Dispose();
            if (_boundTransport != null)
            {
                _boundTransport.OnClientDataReceived -= ClientIn;
                _boundTransport.OnClientDataSent -= ClientOut;
                _boundTransport.OnServerDataReceived -= ServerIn;
                _boundTransport.OnServerDataSent -= ServerOut;
            }
            NetworkDiagnostics.InMessageEvent -= Incoming;
            NetworkDiagnostics.OutMessageEvent -= Outgoing;
            Close();
        }

        private void BindTransport()
        {
            if (_boundTransport != null)
            {
                return;
            }

            _boundTransport = _manager.transport;
            _boundTransport.OnClientDataReceived += ClientIn;
            _boundTransport.OnClientDataSent += ClientOut;
            _boundTransport.OnServerDataReceived += ServerIn;
            _boundTransport.OnServerDataSent += ServerOut;
        }

        private void ClientIn(ArraySegment<byte> data, int channel)
        {
            _traffic.Payload(true, data.Count);
        }

        private void ClientOut(ArraySegment<byte> data, int channel)
        {
            _traffic.Payload(false, data.Count);
        }

        private void ServerIn(int id, ArraySegment<byte> data, int channel)
        {
            _traffic.Payload(true, data.Count);
        }

        private void ServerOut(int id, ArraySegment<byte> data, int channel)
        {
            _traffic.Payload(false, data.Count);
        }

        private static string Number(double value) => double.IsFinite(value) ? value.ToString("0.######", CultureInfo.InvariantCulture) : "N/A";
    }
}
