using Game.Core.Match;
using Mirror;

namespace Game.Net
{
    public sealed partial class MatchStateNet
    {
        [SyncVar] private bool _autoFillEnabled;
        private readonly LobbyAutoFill _autoFill = new();
        public bool AutoFillEnabled => _autoFillEnabled;

        internal void ToggleAutoFill(bool host)
        {
            if (host && IsRoom && _simulation?.Rules.Phase == MatchPhase.Lobby)
            {
                _autoFillEnabled = !_autoFillEnabled;
            }
        }

        private void AdvanceAutoFill(double now)
        {
            uint firstHuman = 0;
            foreach (PlayerInfo player in Players)
            {
                if (!player.IsBot && player.Connected)
                {
                    firstHuman = player.SessionPlayerId;
                    break;
                }
            }

            bool shouldFill = _autoFill.Advance(
                now,
                _autoFillEnabled && IsRoom,
                _simulation?.Rules.Phase == MatchPhase.Lobby,
                firstHuman != 0);
            if (shouldFill)
            {
                for (int i = 0; i < 4 && _manager.Roster.Players.Count < 4; i++)
                {
                    if (!_manager.ChangeBots(true))
                    {
                        break;
                    }
                }
            }

            if (_autoFill.HasFilled && CanStart)
            {
                LobbyAction(firstHuman, 2, Team.A, false, true);
            }
        }
    }
}
