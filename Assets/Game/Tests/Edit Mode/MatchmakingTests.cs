using System.Collections.Generic;
using Game.Core;
using Game.Core.Match;
using Game.Net;
using NUnit.Framework;

namespace Game.Tests.EditMode
{
    public sealed class MatchmakingTests
    {
        [Test]
        public void Cancel_QuickJoin_DoesNotResumeOnNextTick()
        {
            var manager = Setup.NetworkManager(Setup.NetworkSceneLoader(out _, out _), out var root);
            var discovery = root.AddComponent<LanDiscovery>();
            typeof(PudgeNetworkManager).GetProperty(nameof(PudgeNetworkManager.Discovery)).SetValue(manager, discovery);
            using (var controller = new NetworkSessionController(manager))
            {
                try
                {
                    typeof(NetworkSessionController).GetField("_quickJoining",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(controller, true);
                    Assert.That(controller.CanCancel, Is.True);
                    controller.Cancel();
                    controller.Tick();
                    Assert.That(controller.CanCancel, Is.False);
                    Assert.That(controller.Message, Is.EqualTo("Cancelled."));
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(root);
                }
            }
        }

        [Test]
        public void Selection_FiltersIncompatibleProtectedFullAndExpiredRooms()
        {
            var servers = new[]
            {
                new LanServer(1, "192.168.1.1", 10, protocol: 1),
                new LanServer(2, "192.168.1.2", 10, hasPassword: true),
                new LanServer(3, "192.168.1.3", 10, occupied: 4),
                new LanServer(4, "192.168.1.4", 0),
                new LanServer(5, "192.168.1.5", 10, phase: MatchPhase.Playing),
                new LanServer(6, "192.168.1.6", 10, mode: GameMode.RoomFreeForAll),
                new LanServer(7, "192.168.1.7", 10)
            };
            var attempted = new HashSet<long>();
            Assert.That(QuickJoinSelection.TrySelect(servers, GameMode.TeamDuel, 11, attempted, out LanServer selected), Is.True);
            Assert.That(selected.Id, Is.EqualTo(7));
            attempted.Add(7);
            Assert.That(QuickJoinSelection.TrySelect(servers, GameMode.TeamDuel, 11, attempted, out _), Is.False);
        }

        [Test]
        public void Selection_UsesStableOrderingAndSkipsFailedRoom()
        {
            var servers = new[]
            {
                new LanServer(2, "192.168.1.2", 10),
                new LanServer(3, "192.168.1.1", 10),
                new LanServer(1, "192.168.1.1", 10)
            };
            var attempted = new HashSet<long>();
            QuickJoinSelection.TrySelect(servers, GameMode.TeamDuel, 10, attempted, out LanServer first);
            Assert.That(first.Id, Is.EqualTo(1));
            attempted.Add(first.Id);
            QuickJoinSelection.TrySelect(servers, GameMode.TeamDuel, 10, attempted, out LanServer second);
            Assert.That(second.Id, Is.EqualTo(3));
        }

        [Test]
        public void AutoFill_DeadlineDoesNotSlideAndResetsBetweenLobbies()
        {
            var fill = new LobbyAutoFill();
            Assert.That(fill.Advance(10, true, true, true), Is.False);
            Assert.That(fill.Deadline, Is.EqualTo(40));
            Assert.That(fill.Advance(39.9, true, true, true), Is.False);
            Assert.That(fill.Deadline, Is.EqualTo(40));
            Assert.That(fill.Advance(40, true, true, true), Is.True);
            Assert.That(fill.Advance(41, true, false, true), Is.False);
            Assert.That(fill.Deadline, Is.Zero);
            Assert.That(fill.Advance(50, true, true, true), Is.False);
            Assert.That(fill.Deadline, Is.EqualTo(80));
            fill.Advance(51, false, true, true);
            Assert.That(fill.Deadline, Is.Zero);
            fill.Advance(52, true, true, false);
            Assert.That(fill.Deadline, Is.Zero);
        }

        [Test]
        public void AutoFill_RemovedBotIsNotReplacedAfterFirstFill()
        {
            var fill = new LobbyAutoFill();
            var roster = new SessionRoster();
            roster.TryJoin(
                new AuthRequest
                {
                    ProtocolVersion = NetworkProtocol.ProtocolVersion,
                    Nickname = "Alice"
                },
                out _);
            fill.Advance(10, true, true, true);
            Assert.That(fill.Advance(40, true, true, true), Is.True);
            Assert.That(fill.HasFilled, Is.True);

            SessionPlayer bot = roster.AddBot();
            roster.Remove(bot.Info.SessionPlayerId);
            if (fill.Advance(41, true, true, true))
            {
                roster.AddBot();
            }

            Assert.That(roster.Players.Count, Is.EqualTo(1));
            Assert.That(fill.HasFilled, Is.True);
            Assert.That(fill.Deadline, Is.EqualTo(40));
        }

        [TestCase(false, true, true)]
        [TestCase(true, false, true)]
        [TestCase(true, true, false)]
        public void AutoFill_ResetRearmsOneShot(bool enabled, bool lobby, bool hasHumans)
        {
            var fill = new LobbyAutoFill();
            fill.Advance(10, true, true, true);
            Assert.That(fill.Advance(40, true, true, true), Is.True);
            Assert.That(fill.Advance(41, true, true, true), Is.False);

            fill.Advance(42, enabled, lobby, hasHumans);
            Assert.That(fill.HasFilled, Is.False);
            Assert.That(fill.Deadline, Is.Zero);
            Assert.That(fill.Advance(50, true, true, true), Is.False);
            Assert.That(fill.Advance(80, true, true, true), Is.True);
            Assert.That(fill.Advance(81, true, true, true), Is.False);
        }

        [Test]
        public void Fill_RespectsReservedSlotsAndCannotDuplicateBots()
        {
            var roster = new SessionRoster();
            roster.TryJoin(new AuthRequest { ProtocolVersion = NetworkProtocol.ProtocolVersion, Nickname = "Alice" }, out SessionPlayer human);
            roster.Disconnect(human, true);
            for (int i = 0; i < 8; i++)
            {
                roster.AddBot();
            }

            Assert.That(roster.Players.Count, Is.EqualTo(4));
            int bots = 0;
            foreach (PlayerInfo info in roster.Players)
            {
                if (info.IsBot)
                {
                    bots++;
                    Assert.That(info.Ready, Is.True);
                }
            }

            Assert.That(bots, Is.EqualTo(3));
        }
    }
}
