using Game.Core.Geometry;
using Game.Net;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

namespace Game.Tests.EditMode
{
    public sealed class ArenaInterestTests
    {
        [Test]
        public void Interest_AlwaysShowsOwnedObserverAndSharedObjects()
        {
            var root = new GameObject("Interest test");
            root.SetActive(false);
            var observerObject = new GameObject("Observer");
            observerObject.SetActive(false);
            var sharedObject = new GameObject("Shared");
            sharedObject.SetActive(false);
            try
            {
                var interest = root.AddComponent<ArenaInterestManagement>();
                var identity = observerObject.AddComponent<Mirror.NetworkIdentity>();
                observerObject.AddComponent<LoadObserverNet>();
                var shared = sharedObject.AddComponent<Mirror.NetworkIdentity>();
                var connection = new Mirror.NetworkConnectionToClient(9) { isReady = true };
                typeof(Mirror.NetworkConnection).GetProperty("identity").SetValue(connection, identity);
                Assert.That(interest.OnCheckObserver(identity, connection), Is.True);
                Assert.That(interest.OnCheckObserver(shared, connection), Is.True);
                connection.isReady = false;
                Assert.That(interest.OnCheckObserver(shared, connection), Is.False);
            }
            finally
            {
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(observerObject);
                Object.DestroyImmediate(sharedObject);
            }
        }

        [TestCase(-0.01f, -1)]
        [TestCase(0, 0)]
        [TestCase(19.99f, 0)]
        [TestCase(20, 1)]
        [TestCase(-20, -1)]
        [TestCase(-20.01f, -2)]
        public void Cell_UsesFloorAtPositiveAndNegativeBoundaries(float x, int cell)
        {
            Assert.That(ArenaInterest.Cell(new float2(x, 0)).x, Is.EqualTo(cell));
        }

        [Test]
        public void Grid_NeighborAndExitMargin_PreventBoundaryThrashing()
        {
            Assert.That(ArenaInterest.Visible(float2.zero, new float2(39.9f, 0), ArenaInterestMode.Grid, 30, false), Is.True);
            Assert.That(ArenaInterest.Visible(float2.zero, new float2(40, 0), ArenaInterestMode.Grid, 30, false), Is.False);
            Assert.That(ArenaInterest.Visible(float2.zero, new float2(40, 0), ArenaInterestMode.Grid, 30, true), Is.True);
            Assert.That(ArenaInterest.Visible(float2.zero, new float2(42, 0), ArenaInterestMode.Grid, 30, true), Is.False);
            Assert.That(ArenaInterest.Visible(new float2(20, 0), new float2(42, 0), ArenaInterestMode.Grid, 30, false), Is.True);
        }

        [Test]
        public void Grid_ObserverOscillatingAroundCellBoundary_KeepsStableCell()
        {
            int2 cell = ArenaInterest.Cell(new float2(19.9f, 0));
            cell = ArenaInterest.StableCell(new float2(20.1f, 0), cell);
            Assert.That(cell.x, Is.Zero);
            Assert.That(ArenaInterest.VisibleFromCell(cell, new float2(-10, 0), true), Is.True);
            cell = ArenaInterest.StableCell(new float2(22, 0), cell);
            Assert.That(cell.x, Is.EqualTo(1));
            cell = ArenaInterest.StableCell(new float2(19.9f, 0), cell);
            Assert.That(cell.x, Is.EqualTo(1));
            cell = ArenaInterest.StableCell(new float2(17.9f, 0), cell);
            Assert.That(cell.x, Is.Zero);
        }

        [Test]
        public void Distance_MovingTargetAndObserver_UseConfiguredRadiusAndHysteresis()
        {
            Assert.That(ArenaInterest.Visible(float2.zero, new float2(30, 0), ArenaInterestMode.Distance, 30, false), Is.True);
            Assert.That(ArenaInterest.Visible(float2.zero, new float2(31, 0), ArenaInterestMode.Distance, 30, false), Is.False);
            Assert.That(ArenaInterest.Visible(float2.zero, new float2(31, 0), ArenaInterestMode.Distance, 30, true), Is.True);
            Assert.That(ArenaInterest.Visible(new float2(1, 0), new float2(31, 0), ArenaInterestMode.Distance, 30, false), Is.True);
            Assert.That(ArenaInterest.Visible(float2.zero, new float2(31, 0), ArenaInterestMode.All, 30, false), Is.True);
            Assert.That(ArenaInterest.Visible(float2.zero, new float2(31, 0), ArenaInterestMode.Distance, 40, false), Is.True);
        }

        [Test]
        public void Trajectories_AreRepeatableBoundedAndIndependentOfObservers()
        {
            for (int i = 0; i < 100; i++)
            {
                float2 first = LoadTrajectory.Position(i, 12345, 70);
                Assert.That(first, Is.EqualTo(LoadTrajectory.Position(i, 12345, 70)));
                Assert.That(math.all(math.abs(first) <= 95), Is.True);
                Assert.That(first, Is.Not.EqualTo(LoadTrajectory.Position(i, 12346, 70)));
            }
        }

        [Test]
        public void LocalArenaPose_DoesNotChangeLogicalVisibility()
        {
            var root = new GameObject("Test arena");
            try
            {
                var observer = new float2(-20, 0);
                var target = new float2(0, 0);
                bool before = ArenaInterest.Visible(observer, target, ArenaInterestMode.Grid, 30, false);
                root.transform.SetPositionAndRotation(new Vector3(10, 4, 90), Quaternion.Euler(0, 72, 0));
                root.transform.localScale = Vector3.one * 0.1f;
                Assert.That(ArenaInterest.Visible(observer, target, ArenaInterestMode.Grid, 30, false), Is.EqualTo(before));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [TestCase("10")]
        [TestCase("25")]
        [TestCase("50")]
        [TestCase("100")]
        public void Settings_AllowedCounts_AreIndependentOfFourGameSlots(string count)
        {
            LoadTestSettings settings = LoadTestSettings.Parse(new[] { "--loadlab-count", count, "--loadlab-aoi", "all" });
            Assert.That(settings.Count, Is.EqualTo(int.Parse(count)));
            Assert.That(settings.Mode, Is.EqualTo(ArenaInterestMode.All));
            Assert.That(new SessionRoster().Players.Count, Is.Zero);
        }
    }
}
