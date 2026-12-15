using System;
using Game.Net;
using Mirror;
using UnityEngine;

namespace Game.App
{
    public sealed class LoadTestBootstrap : MonoBehaviour
    {
        [SerializeField] private GameObject _targetPrefab;
        [SerializeField] private GameObject _observerPrefab;
        [SerializeField] private Transform _arenaRoot;
        private LoadTestNetworkManager _manager;
        private LoadTestSettings _settings;
        private double _started;

        private void Start()
        {
            if (!Debug.isDebugBuild)
            {
                enabled = false;
                return;
            }

            _settings = LoadTestSettings.Parse(Environment.GetCommandLineArgs());
            _started = Time.realtimeSinceStartupAsDouble;
            Application.runInBackground = true;
            Application.targetFrameRate = 60;
            Camera arenaCamera = _arenaRoot.GetComponentInChildren<Camera>();
            if (arenaCamera != null)
            {
                arenaCamera.orthographicSize = 110 * Mathf.Abs(_arenaRoot.lossyScale.x);
            }
            var root = new GameObject("Load experiment network");
            root.SetActive(false);
            _manager = root.AddComponent<LoadTestNetworkManager>();
            _manager.Settings = _settings;
            _manager.ArenaRoot = _arenaRoot;
            _manager.TargetPrefab = _targetPrefab;
            _manager.playerPrefab = _observerPrefab;
            _manager.networkAddress = _settings.Address;
            root.SetActive(true);
            root.AddComponent<LoadTestRecorder>();
            if (_settings.Role == "server")
            {
                _manager.StartServer();
            }
            else if (_settings.Role == "client")
            {
                _manager.StartClient();
            }
            else
            {
                _manager.StartHost();
            }
        }

        private void Update()
        {
            if (_settings != null && Time.realtimeSinceStartupAsDouble - _started >= _settings.Duration)
            {
#if UNITY_EDITOR
                UnityEditor.EditorApplication.isPlaying = false;
#else
                Application.Quit();
#endif
            }
        }
    }
}
