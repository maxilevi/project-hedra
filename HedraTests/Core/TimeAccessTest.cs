using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Threading;
using Hedra.Core;
using Hedra.Game;
using NUnit.Framework;

namespace HedraTests.Core
{
    [NonParallelizable]
    public class TimeAccessTest
    {
        private bool _paused;
        private float _scale, _legacyScale;
        [SetUp] public void Setup() { _paused = GameSettings.Paused; _scale = Time.TimeScale; _legacyScale = LegacyTime.TimeScale; GameSettings.Paused = false; }
        [TearDown] public void Cleanup()
        {
            GameSettings.Paused = _paused;
            typeof(Time).GetProperty(nameof(Time.TimeScale)).SetValue(null, _scale);
            typeof(LegacyTime).GetProperty(nameof(LegacyTime.TimeScale)).SetValue(null, _legacyScale);
        }
        private static void OnThread(Action Work)
        {
            ExceptionDispatchInfo error = null;
            var thread = new Thread(() => { try { Work(); } catch (Exception exception) { error = ExceptionDispatchInfo.Capture(exception); } }) { IsBackground = true };
            thread.Start(); Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(15)), "Clock test thread must finish"); error?.Throw();
        }

        private sealed class ClockState : IDisposable
        {
            private readonly object _actual, _expected;
            private readonly FieldInfo[] _fields, _legacyFields;
            private readonly object[] _saved, _legacySaved;
            public ClockState(bool Reset)
            {
                Time.RegisterThread(); LegacyTime.RegisterThread();
                _actual = Time.Current; _expected = LegacyTime.Current;
                _fields = typeof(Time.TimeProvider).GetFields(BindingFlags.Instance | BindingFlags.NonPublic);
                _legacyFields = _fields.Select(field => typeof(LegacyTime.TimeProvider).GetField(field.Name, BindingFlags.Instance | BindingFlags.NonPublic)).ToArray();
                _saved = _fields.Select(field => field.GetValue(_actual)).ToArray();
                _legacySaved = _legacyFields.Select(field => field.GetValue(_expected)).ToArray();
                if (!Reset) return;
                // Managed IDs can be reused. Normalize and restore clock values
                // rather than assuming that a newly created thread has no history.
                var empty = new Time.TimeProvider();
                for (var i = 0; i < _fields.Length; i++)
                {
                    var value = _fields[i].GetValue(empty);
                    _fields[i].SetValue(_actual, value); _legacyFields[i].SetValue(_expected, value);
                }
            }
            public void Dispose()
            {
                for (var i = 0; i < _fields.Length; i++)
                {
                    _fields[i].SetValue(_actual, _saved[i]); _legacyFields[i].SetValue(_expected, _legacySaved[i]);
                }
            }
        }

        [Test]
        public void UnregisteredLookupAndRepeatedRegistrationKeepTheirExistingBehavior()
        {
            OnThread(() =>
            {
                var id = Thread.CurrentThread.ManagedThreadId;
                Time.TimeProvider registered = null;
                try { registered = Time.GetProvider(id); } catch (KeyNotFoundException) { }
                if (registered == null) Assert.Throws<KeyNotFoundException>(() => _ = Time.Current);
                else Assert.AreSame(registered, Time.Current);
                Time.RegisterThread(); var provider = Time.Current;
                using var state = new ClockState(false);
                var accumulated = Time.AccumulatedFrameTime;
                Time.Set(.125f, false); Time.IncrementFrame(.25f);
                Time.RegisterThread();
                Assert.AreSame(provider, Time.Current); Assert.AreSame(provider, Time.GetProvider(id));
                Assert.AreEqual(.125f, Time.DeltaTime); Bits(accumulated + .25f, Time.AccumulatedFrameTime);
                // Exercise lazy lookup independently of eager registration.
                typeof(Time).GetField("_current", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, null);
                Assert.AreSame(provider, Time.Current);
            });
        }

        private static void Bits(float Expected, float Actual)
        {
            if (BitConverter.SingleToInt32Bits(Expected) != BitConverter.SingleToInt32Bits(Actual)) Assert.Fail($"Time bits differ: {Expected:R} vs {Actual:R}");
        }
        private static void Compare()
        {
            Bits(LegacyTime.DeltaTime, Time.DeltaTime); Bits(LegacyTime.IndependentDeltaTime, Time.IndependentDeltaTime);
            Bits(LegacyTime.AccumulatedFrameTime, Time.AccumulatedFrameTime);
            Bits(LegacyTime.IndependentAccumulatedFrameTime, Time.IndependentAccumulatedFrameTime);
            Bits(LegacyTime.Frametime, Time.Frametime); Bits(LegacyTime.LastFrameUpdate, Time.LastFrameUpdate);
            Bits(LegacyTime.TimeScale, Time.TimeScale); Assert.AreEqual(LegacyTime.Framerate, Time.Framerate);
            Assert.AreEqual(LegacyTime.Paused, Time.Paused);
        }
        [Test]
        public void LiveTimeValuesPausesAndAccumulationMatchOriginalBits()
        {
            OnThread(() =>
            {
                using var state = new ClockState(true);
                foreach (var paused in new[] { false, true, false })
                foreach (var delta in new[] { 1f / 90, .2f, 0f, -0f, -.125f, float.Epsilon, float.MaxValue,
                    float.PositiveInfinity, float.NegativeInfinity, float.NaN })
                {
                    GameSettings.Paused = paused;
                    Time.Set(delta, false); LegacyTime.Set(delta, false); Compare();
                    Time.IncrementFrame(delta); LegacyTime.IncrementFrame(delta); Compare();
                    Time.Set((double)delta, false); LegacyTime.Set((double)delta, false); Compare();
                    Time.IncrementFrame((double)delta); LegacyTime.IncrementFrame((double)delta); Compare();
                }
            });
        }

        [Test]
        public void SimultaneousRegisteredThreadsKeepIndependentProviders()
        {
            const int count = 6;
            using var ready = new CountdownEvent(count); using var go = new ManualResetEventSlim();
            var providers = new Time.TimeProvider[count]; var errors = new ConcurrentQueue<Exception>();
            var threads = Enumerable.Range(0, count).Select(index => new Thread(() =>
            {
                try { Time.RegisterThread(); providers[index] = Time.Current; Time.Set((index + 1) / 128f, false); }
                catch (Exception exception) { errors.Enqueue(exception); }
                finally { ready.Signal(); }
                go.Wait();
                try
                {
                    for (var i = 0; i < 8192; i++)
                    {
                        Assert.AreSame(providers[index], Time.Current);
                        Bits((index + 1) / 128f, Time.IndependentDeltaTime);
                    }
                    Assert.AreSame(providers[index], Time.GetProvider(Thread.CurrentThread.ManagedThreadId));
                }
                catch (Exception exception) { errors.Enqueue(exception); }
            }) { IsBackground = true }).ToArray();
            foreach (var thread in threads) thread.Start();
            Assert.IsTrue(ready.Wait(TimeSpan.FromSeconds(10))); go.Set();
            foreach (var thread in threads) Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(10)));
            if (errors.TryDequeue(out var error)) ExceptionDispatchInfo.Capture(error).Throw();
            Assert.AreEqual(count, providers.Distinct().Count());
        }

        [Test]
        public void GetProviderUpdatesRemainVisibleThroughTheCachedReference()
        {
            using var ready = new ManualResetEventSlim(); using var changed = new ManualResetEventSlim();
            var id = 0; Time.TimeProvider provider = null; ExceptionDispatchInfo error = null;
            var thread = new Thread(() =>
            {
                try
                {
                    Time.RegisterThread(); id = Thread.CurrentThread.ManagedThreadId; provider = Time.Current;
                    ready.Set(); changed.Wait();
                    Assert.AreSame(provider, Time.Current); Bits(.375f, Time.DeltaTime); Bits(.375f, Time.IndependentDeltaTime);
                }
                catch (Exception exception) { error = ExceptionDispatchInfo.Capture(exception); ready.Set(); }
            }) { IsBackground = true };
            thread.Start(); Assert.IsTrue(ready.Wait(TimeSpan.FromSeconds(10)));
            try { Assert.AreSame(provider, Time.GetProvider(id)); Time.GetProvider(id).Set(.375f, false); }
            finally { changed.Set(); }
            Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(10))); error?.Throw();
        }

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(4)]
        public void MeasureClockReadsWithSharedRegistration(int Workers)
        {
            if (Environment.GetEnvironmentVariable("HEDRA_TIME_BENCHMARK") != "1") Assert.Ignore("Opt-in CPU clock access/contended registry benchmark");
            const int iterations = 16384, samples = 15;
            using var ready = new CountdownEvent(Workers); using var finished = new CountdownEvent(Workers);
            using var phase = new Barrier(Workers + 1);
            var variant = 0; var stop = false;
            var errors = new ConcurrentQueue<Exception>(); var sums = new double[2, Workers];
            var allocations = new long[2, Workers];
            var threads = Enumerable.Range(0, Workers).Select(index => new Thread(() =>
            {
                try
                {
                    using var state = new ClockState(true);
                    Time.Set((index + 1) / 128f, false); LegacyTime.Set((index + 1) / 128f, false);
                    ready.Signal();
                    while (true)
                    {
                        phase.SignalAndWait(); if (stop) break;
                        var selected = variant; var sum = 0.0; var step = (index + 1) / 128f;
                        var before = GC.GetAllocatedBytesForCurrentThread();
                        for (var i = 0; i < iterations; i++)
                        {
                            if (selected == 0)
                            {
                                if ((i & 255) == 0) { LegacyTime.Set(step + ((i >> 8) & 7) * .00001f, false); LegacyTime.IncrementFrame(.001f); }
                                sum += LegacyTime.DeltaTime + LegacyTime.IndependentDeltaTime + LegacyTime.AccumulatedFrameTime
                                    + LegacyTime.IndependentAccumulatedFrameTime + LegacyTime.Frametime + LegacyTime.LastFrameUpdate;
                            }
                            else
                            {
                                if ((i & 255) == 0) { Time.Set(step + ((i >> 8) & 7) * .00001f, false); Time.IncrementFrame(.001f); }
                                sum += Time.DeltaTime + Time.IndependentDeltaTime + Time.AccumulatedFrameTime
                                    + Time.IndependentAccumulatedFrameTime + Time.Frametime + Time.LastFrameUpdate;
                            }
                        }
                        sums[selected,index] = sum; allocations[selected,index] = GC.GetAllocatedBytesForCurrentThread() - before;
                        phase.SignalAndWait();
                    }
                }
                catch (Exception exception) { errors.Enqueue(exception); }
                finally { finished.Signal(); }
            }) { IsBackground = true }).ToArray();
            foreach (var thread in threads) thread.Start();
            Assert.IsTrue(ready.Wait(TimeSpan.FromSeconds(10)));
            var times = new[] { new double[samples], new double[samples] };
            try
            {
                for (var sample = -4; sample < samples; sample++)
                {
                    for (var order = 0; order < 2; order++)
                    {
                        variant = (sample + order + 4) % 2;
                        var start = Stopwatch.GetTimestamp(); phase.SignalAndWait(); phase.SignalAndWait();
                        if (sample >= 0) times[variant][sample] = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
                    }
                    for (var worker = 0; worker < Workers; worker++) Assert.AreEqual(sums[0,worker], sums[1,worker]);
                }
            }
            finally { stop = true; phase.SignalAndWait(); Assert.IsTrue(finished.Wait(TimeSpan.FromSeconds(10))); }
            if (errors.TryDequeue(out var error)) ExceptionDispatchInfo.Capture(error).Throw();
            foreach (var row in times) Array.Sort(row);
            Assert.IsTrue(allocations.Cast<long>().All(bytes => bytes == 0));
            TestContext.Progress.WriteLine($"TIME_ACCESS_BENCH workers={Workers} reads_per_worker={iterations * 6} original_ms={times[0][samples / 2]:F6} optimized_ms={times[1][samples / 2]:F6} warm_allocations=0 changing_values=true identical_sums=true");
        }
    }
}
