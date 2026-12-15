using System;
using Game.Net;
using NUnit.Framework;
using UnityEngine;

namespace Game.Tests.EditMode
{
    public sealed class NetworkExperimentTests
    {
        [Test]
        public void Parse_WithoutExplicitOptIn_DoesNotEnableExperiment()
        {
            Assert.That(NetworkExperimentSettings.Parse(new[] { "--lab-input-hz", "10" }), Is.Null);
        }

        [Test]
        public void Parse_SessionAutomationOptions_DoNotConflictWithNetworkExperiment()
        {
            NetworkExperimentSettings settings = NetworkExperimentSettings.Parse(new[]
            {
                "--lab", "--sessionlab-role", "client", "--sessionlab-port", "17777",
                "--sessionlab-scenario", "movement", "--lab-input-hz", "20"
            });

            Assert.That(settings.InputRate, Is.EqualTo(20));
            Assert.That(settings.Weapon, Is.EqualTo(Game.Core.Combat.HarpoonMode.Projectile));
        }

        [TestCase(10, 30)]
        [TestCase(20, 10)]
        [TestCase(30, 20)]
        public void Parse_IndependentRates_PreservesConfiguration(int input, int snapshot)
        {
            NetworkExperimentSettings settings = NetworkExperimentSettings.Parse(new[]
            {
                "--lab", "--lab-prediction", "off", "--lab-input-hz", input.ToString(),
                "--lab-snapshot-hz", snapshot.ToString(), "--lab-rtt-ms", "200",
                "--lab-loss-percent", "5", "--lab-route", "on"
            });

            Assert.That(settings.Prediction, Is.False);
            Assert.That(settings.InputRate, Is.EqualTo(input));
            Assert.That(settings.SnapshotRate, Is.EqualTo(snapshot));
            Assert.That(settings.RttMs, Is.EqualTo(200));
            Assert.That(settings.LossPercent, Is.EqualTo(5));
            Assert.That(settings.Route, Is.True);
        }

        [TestCase("--lab-input-hz", "60")]
        [TestCase("--lab-snapshot-hz", "0")]
        [TestCase("--lab-rtt-ms", "NaN")]
        [TestCase("--lab-loss-percent", "100")]
        [TestCase("--lab-route", "yes")]
        [TestCase("--lab-unknown", "10")]
        public void Parse_InvalidOption_RejectsConfiguration(string key, string value)
        {
            Assert.Throws<ArgumentException>(() => NetworkExperimentSettings.Parse(new[] { "--lab", key, value }));
        }

        [Test]
        public void Parse_MissingOrDuplicateValue_RejectsConfiguration()
        {
            Assert.Throws<ArgumentException>(() => NetworkExperimentSettings.Parse(new[] { "--lab", "--lab-input-hz" }));
            Assert.Throws<ArgumentException>(() => NetworkExperimentSettings.Parse(new[]
            {
                "--lab", "--lab-input-hz", "10", "--lab-input-hz", "20"
            }));
        }

        [Test]
        public void Route_RestStartStopReverseBoundaryRepeat_ProducesOneIntentPerStage()
        {
            var route = new MovementExperimentRoute();
            var origin = new Vector2(-4, 0);
            var current = new Vector2(-4, 2);

            Assert.That(route.TryTarget(0, origin, current, out _), Is.False);
            Assert.That(route.TryTarget(1, origin, current, out Vector2 start), Is.True);
            Assert.That(start, Is.EqualTo(origin + Vector2.up * 4));
            Assert.That(route.TryTarget(2, origin, current, out _), Is.False);
            Assert.That(route.TryTarget(3, origin, current, out Vector2 stop), Is.True);
            Assert.That(stop, Is.EqualTo(current));
            Assert.That(route.TryTarget(4, origin, current, out Vector2 reverse), Is.True);
            Assert.That(reverse.y, Is.EqualTo(-4));
            Assert.That(route.TryTarget(6, origin, current, out Vector2 boundary), Is.True);
            Assert.That(boundary.y, Is.EqualTo(-100));
            Assert.That(route.TryTarget(12, origin, current, out Vector2 home), Is.True);
            Assert.That(home, Is.EqualTo(origin));
            Assert.That(route.TryTarget(21, origin, current, out _), Is.True);
            route.Reset();
            Assert.That(route.TryTarget(1, origin, current, out _), Is.True);
            Assert.That(route.TryTarget(double.NaN, origin, current, out _), Is.False);
        }
    }
}
