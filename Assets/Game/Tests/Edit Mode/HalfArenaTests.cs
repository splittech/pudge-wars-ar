using System;
using System.IO;
using Game.Net;
using Mirror;
using NUnit.Framework;
using UnityEngine;

namespace Game.Tests.EditMode
{
    public sealed class HalfArenaTests
    {
        [TestCase(false, 21)]
        [TestCase(true, 17)]
        public void TargetSnapshot_ActualSerializer_RoundTripsAtExpectedSize(bool half, int bytes)
        {
            var sourceObject = new GameObject("Source target");
            var copyObject = new GameObject("Copy target");
            sourceObject.SetActive(false);
            copyObject.SetActive(false);
            try
            {
                sourceObject.AddComponent<NetworkIdentity>();
                copyObject.AddComponent<NetworkIdentity>();
                var source = sourceObject.AddComponent<LoadTargetNet>();
                var copy = copyObject.AddComponent<LoadTargetNet>();
                source.Index = 3;
                source.UseHalf = half;
                source.SetServerPosition(new Vector2(99.98f, -72.02f));
                using (var writer = NetworkWriterPool.Get())
                {
                    source.OnSerialize(writer, true);
                    Assert.That(writer.Position, Is.EqualTo(bytes));
                    using (var reader = NetworkReaderPool.Get(writer.ToArray()))
                    {
                        copy.OnDeserialize(reader, true);
                        Assert.That(copy.Index, Is.EqualTo(3));
                        Assert.That(copy.UseHalf, Is.EqualTo(half));
                        Assert.That(Vector2.Distance(copy.ArenaPosition, source.ArenaPosition), Is.LessThanOrEqualTo(0.045f));
                        Assert.That(reader.Remaining, Is.Zero);
                    }
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(sourceObject);
                UnityEngine.Object.DestroyImmediate(copyObject);
            }
        }

        [Test]
        public void Half_WholeArenaSweep_RespectsEuclideanErrorBudget()
        {
            var random = new System.Random(812);
            using (var writer = NetworkWriterPool.Get())
            {
                for (int i = 0; i < 20000; i++)
                {
                    var point = new Vector2((float)(random.NextDouble() * 200 - 100), (float)(random.NextDouble() * 200 - 100));
                    writer.Reset();
                    writer.WriteHalfArenaPosition(point);
                    Assert.That(writer.Position, Is.EqualTo(4));
                    using (var reader = NetworkReaderPool.Get(writer.ToArray()))
                    {
                        Vector2 decoded = reader.ReadHalfArenaPosition();
                        Assert.That(Vector2.Distance(point, decoded), Is.LessThanOrEqualTo(HalfArenaSerialization.MaximumError));
                        Assert.That(reader.Remaining, Is.Zero);
                    }
                }
            }
        }

        [TestCase(-100)]
        [TestCase(0)]
        [TestCase(100)]
        public void Half_Bounds_AreExact(float value)
        {
            using (var writer = NetworkWriterPool.Get())
            {
                writer.WriteHalfArenaPosition(new Vector2(value, value));
                using (var reader = NetworkReaderPool.Get(writer.ToArray()))
                {
                    Assert.That(reader.ReadHalfArenaPosition(), Is.EqualTo(new Vector2(value, value)));
                }
            }
        }

        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        [TestCase(100.1f)]
        [TestCase(-101)]
        public void Half_InvalidInput_IsRejected(float value)
        {
            using (var writer = NetworkWriterPool.Get())
            {
                Assert.Throws<InvalidDataException>(() => writer.WriteHalfArenaPosition(new Vector2(value, 0)));
            }
        }

        [TestCase(0x7c00)]
        [TestCase(0x7e00)]
        [TestCase(0x5800)]
        public void Half_InvalidWireValue_IsRejected(int bits)
        {
            using (var writer = NetworkWriterPool.Get())
            {
                writer.WriteUShort((ushort)bits);
                writer.WriteUShort(0);
                using (var reader = NetworkReaderPool.Get(writer.ToArray()))
                {
                    Assert.Throws<InvalidDataException>(() => reader.ReadHalfArenaPosition());
                }
            }
        }

        [TestCase("10")]
        [TestCase("20")]
        [TestCase("30")]
        [TestCase("60")]
        public void Settings_RatesAndPacking_AreIndependentOfSimulationTick(string rate)
        {
            LoadTestSettings settings = LoadTestSettings.Parse(new[] { "--loadlab-hz", rate, "--loadlab-packing", "half" });
            Assert.That(settings.SendRate, Is.EqualTo(int.Parse(rate)));
            Assert.That(settings.HalfPacking, Is.True);
            Assert.That(ServerTickRunner.StepDelta, Is.EqualTo(1f / 30));
        }

        [Test]
        public void Performance_EmptyWindow_IsUnavailable()
        {
            using (var window = new RuntimePerformanceWindow())
            {
                RuntimePerformanceSample sample = window.Take();
                Assert.That(double.IsNaN(sample.Fps), Is.True);
                Assert.That(double.IsNaN(sample.MainThreadMs), Is.True);
                Assert.That(double.IsNaN(sample.GcBytesPerFrame), Is.True);
            }
        }
    }
}
