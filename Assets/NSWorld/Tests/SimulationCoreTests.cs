using System.Collections.Generic;
using NSWorld.Agents;
using NSWorld.Core;
using NSWorld.World;
using NUnit.Framework;

namespace NSWorld.Tests
{
    /// <summary>
    /// Tests for the pure simulation logic — the parts with no Unity dependency, which is exactly
    /// why they were designed that way. Time arithmetic and need decay are load-bearing for every
    /// behaviour in the project and are cheap to get subtly wrong.
    /// </summary>
    public sealed class SimulationTimeTests
    {
        [Test]
        public void DecomposesIntoDayHourMinute()
        {
            var time = new SimulationTime(SimulationTime.SecondsPerDay * 2 + 13 * 3600 + 45 * 60);

            Assert.AreEqual(2, time.Day);
            Assert.AreEqual(13, time.Hour);
            Assert.AreEqual(45, time.Minute);
            Assert.AreEqual(13.75f, time.HourOfDay, 0.001f);
        }

        [Test]
        public void IsWithinHandlesWindowsThatWrapPastMidnight()
        {
            var lateNight = SimulationTime.FromHours(23.5);
            var earlyMorning = SimulationTime.FromHours(3f);
            var midday = SimulationTime.FromHours(12f);

            // The sleep block 22:30 → 07:00 is the case that breaks naive comparisons.
            Assert.IsTrue(lateNight.IsWithin(22.5f, 7f));
            Assert.IsTrue(earlyMorning.IsWithin(22.5f, 7f));
            Assert.IsFalse(midday.IsWithin(22.5f, 7f));
        }

        [Test]
        public void SecondsUntilHourWrapsToTheNextDay()
        {
            var time = SimulationTime.FromHours(23f);
            Assert.AreEqual(2 * 3600d, time.SecondsUntilHour(1f), 0.001d);
        }

        [Test]
        public void PhaseFollowsHourOfDay()
        {
            Assert.AreEqual(DayPhase.Night, SimulationTime.FromHours(2f).Phase);
            Assert.AreEqual(DayPhase.Morning, SimulationTime.FromHours(9f).Phase);
            Assert.AreEqual(DayPhase.Evening, SimulationTime.FromHours(19f).Phase);
        }
    }

    public sealed class NeedSetTests
    {
        static NeedSet Build(float startValue = 1f, float decayPerHour = 0.1f, float weight = 1f)
        {
            var needs = new NeedSet();
            needs.Configure(new[]
            {
                new NeedConfig
                {
                    need = NeedType.Hunger, startValue = startValue,
                    decayPerHour = decayPerHour, urgentBelow = 0.3f, weight = weight
                }
            });
            return needs;
        }

        [Test]
        public void DecaysWithSimulatedHours()
        {
            NeedSet needs = Build();
            needs.Advance(5f);
            Assert.AreEqual(0.5f, needs.Get(NeedType.Hunger), 0.0001f);
        }

        [Test]
        public void ClampsToZeroAndOne()
        {
            NeedSet needs = Build(startValue: 0.1f);
            needs.Advance(100f);
            Assert.AreEqual(0f, needs.Get(NeedType.Hunger));

            needs.Restore(NeedType.Hunger, 10f);
            Assert.AreEqual(1f, needs.Get(NeedType.Hunger));
        }

        [Test]
        public void UrgencyRisesFasterThanTheDeficit()
        {
            NeedSet needs = Build(startValue: 1f);

            needs.Set(NeedType.Hunger, 0.5f);
            float halfEmpty = needs.Urgency(NeedType.Hunger);
            needs.Set(NeedType.Hunger, 0.25f);
            float threeQuartersEmpty = needs.Urgency(NeedType.Hunger);

            // Squared urgency: halving the remaining need more than doubles the pressure, which is
            // what stops agents drifting toward whichever need is marginally lowest.
            Assert.Greater(threeQuartersEmpty, halfEmpty * 2f);
        }

        [Test]
        public void MostUrgentPicksTheHighestWeightedDeficit()
        {
            var needs = new NeedSet();
            needs.Configure(new[]
            {
                new NeedConfig { need = NeedType.Hunger, startValue = 0.5f, weight = 1f },
                new NeedConfig { need = NeedType.Energy, startValue = 0.6f, weight = 3f }
            });

            // Energy is less depleted but matters far more — weighting must win.
            Assert.AreEqual(NeedType.Energy, needs.MostUrgent());
        }
    }

    public sealed class TickSchedulerTests
    {
        sealed class CountingTickable : ISimulationTickable
        {
            public int Ticks;
            public float LastDelta;
            public TickGroup TickGroup { get; set; } = TickGroup.Realtime;

            public void OnSimulationTick(SimulationTickContext context)
            {
                Ticks++;
                LastDelta = context.DeltaSeconds;
            }
        }

        [Test]
        public void RealtimeGroupTicksEveryFrame()
        {
            var scheduler = new TickScheduler();
            var tickable = new CountingTickable();
            scheduler.Register(tickable);

            for (int i = 0; i < 3; i++)
                scheduler.Tick(new SimulationTime(i), 0.016f);

            Assert.AreEqual(3, tickable.Ticks);
        }

        [Test]
        public void SlowGroupIsSpreadAcrossItsInterval()
        {
            var scheduler = new TickScheduler();
            var tickables = new List<CountingTickable>();

            for (int i = 0; i < 60; i++)
            {
                var tickable = new CountingTickable { TickGroup = TickGroup.Slow };
                tickables.Add(tickable);
                scheduler.Register(tickable);
            }

            // A single frame must not tick the whole 1 Hz bucket — that spike is the thing the
            // scheduler exists to prevent.
            scheduler.Tick(new SimulationTime(0.016f), 0.016f);

            int ticked = 0;
            for (int i = 0; i < tickables.Count; i++) ticked += tickables[i].Ticks;
            Assert.Less(ticked, tickables.Count);
            Assert.Greater(ticked, 0);
        }

        [Test]
        public void UnregisterStopsFurtherTicks()
        {
            var scheduler = new TickScheduler();
            var tickable = new CountingTickable();
            scheduler.Register(tickable);

            scheduler.Tick(new SimulationTime(0.1f), 0.016f);
            scheduler.Unregister(tickable);
            scheduler.Tick(new SimulationTime(0.2f), 0.016f);

            Assert.AreEqual(1, tickable.Ticks);
        }
    }

    public sealed class EventBusTests
    {
        [Test]
        public void DeliversToSubscribersAndStopsAfterUnsubscribe()
        {
            var bus = new EventBus();
            int received = 0;
            void Handler(DayElapsedEvent _) => received++;

            bus.Subscribe<DayElapsedEvent>(Handler);
            bus.Publish(new DayElapsedEvent(1));
            bus.Unsubscribe<DayElapsedEvent>(Handler);
            bus.Publish(new DayElapsedEvent(2));

            Assert.AreEqual(1, received);
        }

        [Test]
        public void AThrowingSubscriberDoesNotBlockTheOthers()
        {
            var bus = new EventBus();
            int received = 0;

            bus.Subscribe<DayElapsedEvent>(_ => throw new System.InvalidOperationException("boom"));
            bus.Subscribe<DayElapsedEvent>(_ => received++);

            UnityEngine.TestTools.LogAssert.ignoreFailingMessages = true;
            bus.Publish(new DayElapsedEvent(1));
            UnityEngine.TestTools.LogAssert.ignoreFailingMessages = false;

            Assert.AreEqual(1, received);
        }
    }
}
