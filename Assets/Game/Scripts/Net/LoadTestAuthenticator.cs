using System.Collections;
using Mirror;
using UnityEngine;

namespace Game.Net
{
    public struct LoadAuthRequest : NetworkMessage
    {
        public int Protocol;
        public int Count;
        public int Seed;
        public byte Mode;
        public float Radius;
        public double Interval;
        public int SendRate;
        public bool HalfPacking;
    }

    public struct LoadAuthResponse : NetworkMessage
    {
        public bool Accepted;
    }

    public sealed class LoadTestAuthenticator : NetworkAuthenticator
    {
        public LoadTestSettings Settings { get; set; }

        public override void OnStartServer()
        {
            NetworkServer.RegisterHandler<LoadAuthRequest>(OnRequest, false);
        }

        public override void OnStopServer()
        {
            NetworkServer.UnregisterHandler<LoadAuthRequest>();
            StopAllCoroutines();
        }

        public override void OnServerAuthenticate(NetworkConnectionToClient connection)
        {
            StartCoroutine(Expire(connection));
        }

        private IEnumerator Expire(NetworkConnectionToClient connection)
        {
            yield return new WaitForSecondsRealtime(5);
            if (!connection.isAuthenticated)
            {
                ServerReject(connection);
            }
        }

        private void OnRequest(NetworkConnectionToClient connection, LoadAuthRequest request)
        {
            if (connection.isAuthenticated)
            {
                return;
            }

            bool accepted = request.Protocol == Game.Core.NetworkProtocol.ProtocolVersion
                && request.Count == Settings.Count && request.Seed == Settings.Seed && request.Mode == (byte)Settings.Mode
                && request.Radius == Settings.Radius && request.Interval == Settings.RebuildInterval
                && request.SendRate == Settings.SendRate && request.HalfPacking == Settings.HalfPacking;
            connection.Send(new LoadAuthResponse { Accepted = accepted });
            if (accepted)
            {
                ServerAccept(connection);
            }
            else
            {
                ServerReject(connection);
            }
        }

        public override void OnStartClient()
        {
            NetworkClient.RegisterHandler<LoadAuthResponse>(OnResponse, false);
        }

        public override void OnStopClient()
        {
            NetworkClient.UnregisterHandler<LoadAuthResponse>();
        }

        public override void OnClientAuthenticate()
        {
            NetworkClient.Send(new LoadAuthRequest
            {
                Protocol = Game.Core.NetworkProtocol.ProtocolVersion,
                Count = Settings.Count,
                Seed = Settings.Seed,
                Mode = (byte)Settings.Mode,
                Radius = Settings.Radius,
                Interval = Settings.RebuildInterval,
                SendRate = Settings.SendRate,
                HalfPacking = Settings.HalfPacking
            });
        }

        private void OnResponse(LoadAuthResponse response)
        {
            if (response.Accepted)
            {
                ClientAccept();
            }
            else
            {
                Debug.LogWarning("Load experiment configuration or protocol mismatch.");
                ClientReject();
            }
        }
    }
}
