using System;
using System.Collections.Generic;
using GTA;
using GTA.Math;
using LivingLosSantos.Threats;
using LivingLosSantos.Tracking;

namespace LivingLosSantos.Events
{
    // ================================================================== Argument
    /// <summary>
    /// A loud quarrel between two pedestrians on a sidewalk. Prefers two real game
    /// peds that happen to stand nearby; otherwise the mod spawns its own pair.
    /// Nobody gets hurt; they just posture and gesture.
    /// </summary>
    internal sealed class ArgumentEvent : ActiveEvent
    {
        private ArgumentEvent(EntityTracker tracker, float duration)
            : base("argument", tracker, duration) { }

        public static ArgumentEvent TrySpawn(ModSettings settings, ThreatBus threats, EntityTracker tracker, Random rng)
        {
            if (!RandomEventsSystem.TryPickSidewalkPosition(rng, settings, out Vector3 pos)) return null;

            var ev = new ArgumentEvent(tracker, settings.EventDurationSeconds);
            try
            {
                // 1) Try to use two real, idle game peds near the spot.
                Ped[] near = World.GetNearbyPeds(pos, 18f);
                Ped first = null, second = null;
                if (near != null)
                {
                    foreach (Ped ped in near)
                    {
                        if (ped == null || !ped.Exists() || ped.IsPlayer) continue;
                        if (ped.IsInVehicle() || ped.IsOnBike) continue;
                        if (!ped.IsIdle) continue;
                        if (ped.IsPersistent) continue;
                        if (ped.PopulationType == EntityPopulationType.Mission
                            || ped.PopulationType == EntityPopulationType.Replay) continue;
                        if (first == null) { first = ped; continue; }
                        if (ped == first) continue;
                        if (ped.Position.DistanceTo(first.Position) <= 4.0f) { second = ped; break; }
                    }
                }

                if (first != null && second != null)
                {
                    first.AlwaysKeepTask = true;
                    second.AlwaysKeepTask = true;
                    first.Task.ChatTo(second);
                    second.Task.ChatTo(first);
                    ev.TaskedGamePeds.Add(first);
                    ev.TaskedGamePeds.Add(second);
                    return ev;
                }

                // 2) Fall back to a mod-spawned pair (subject to caps).
                if (!tracker.CanSpawnPed()) return null;
                Ped a = World.CreateRandomPed(pos);
                if (a == null || !a.Exists()) return null;
                tracker.RegisterOwned(a, TrackedKind.Ped, "event:argument");
                ev.SpawnedPeds.Add(a);

                Vector3 posB = pos + new Vector3(0.9f, 0.4f, 0f);
                Ped b = World.CreateRandomPed(posB);
                if (b == null || !b.Exists())
                {
                    EntityTracker.SafeDelete(a);
                    ev.SpawnedPeds.Remove(a);
                    return null;
                }
                tracker.RegisterOwned(b, TrackedKind.Ped, "event:argument");
                ev.SpawnedPeds.Add(b);

                a.AlwaysKeepTask = true;
                b.AlwaysKeepTask = true;
                a.BlockPermanentEvents = true;
                b.BlockPermanentEvents = true;
                a.Task.ChatTo(b);
                b.Task.ChatTo(a);
                return ev;
            }
            catch (Exception ex)
            {
                ModLog.Warn("ArgumentEvent spawn failed: " + ex.Message);
                ev.End();
                return null;
            }
        }
    }

    // ================================================================== Minor accident
    /// <summary>
    /// A low-speed rear-end between two cars. One driver ends up on the phone;
    /// both cars flash their hazards. Other peds may react via the threat bus.
    /// </summary>
    internal sealed class MinorAccidentEvent : ActiveEvent
    {
        private MinorAccidentEvent(EntityTracker tracker, float duration)
            : base("minor-accident", tracker, duration) { }

        public static MinorAccidentEvent TrySpawn(ModSettings settings, ThreatBus threats, EntityTracker tracker, Random rng)
        {
            if (!tracker.CanSpawnVehicle() || !tracker.CanSpawnPed()) return null;
            if (!RandomEventsSystem.TryPickStreetPosition(rng, settings, out Vector3 pos, out float heading)) return null;

            var ev = new MinorAccidentEvent(tracker, settings.EventDurationSeconds);
            try
            {
                Vector3 forward = Forward(heading);

                Vehicle rear = World.CreateRandomVehicle(pos, heading);
                if (rear == null || !rear.Exists()) return null;
                tracker.RegisterOwned(rear, TrackedKind.Vehicle, "event:accident");
                ev.SpawnedVehicles.Add(rear);
                try
                {
                    rear.EngineHealth = 260f;
                    rear.IsLeftIndicatorLightOn = true;
                    rear.IsRightIndicatorLightOn = true;
                }
                catch { }

                // Second car ahead, the one that got rear-ended.
                Vehicle front = null;
                if (tracker.CanSpawnVehicle())
                {
                    Vector3 posFront = pos + forward * 3.4f;
                    front = World.CreateRandomVehicle(posFront, heading + (float)(rng.NextDouble() * 16.0 - 8.0));
                    if (front != null && front.Exists())
                    {
                        tracker.RegisterOwned(front, TrackedKind.Vehicle, "event:accident");
                        ev.SpawnedVehicles.Add(front);
                        try
                        {
                            front.EngineHealth = 140f;
                            front.IsLeftIndicatorLightOn = true;
                            front.IsRightIndicatorLightOn = true;
                        }
                        catch { }
                    }
                }

                // Driver of the rear car, already out or calling from inside.
                Ped driver = World.CreateRandomPed(pos);
                if (driver != null && driver.Exists())
                {
                    tracker.RegisterOwned(driver, TrackedKind.Ped, "event:accident-driver");
                    ev.SpawnedPeds.Add(driver);
                    driver.AlwaysKeepTask = true;
                    driver.BlockPermanentEvents = true;
                    Vehicle seat = front ?? rear;
                    driver.SetIntoVehicle(seat, VehicleSeat.Driver);
                    int durationMs = (int)(settings.EventDurationSeconds * 1000f);
                    driver.Task.UseMobilePhone(Math.Max(8000, durationMs - 5000));
                }

                // Tell the world something crashed: peds will notice, record or help.
                threats.Report(ThreatType.Accident, pos, 30f, 0.55f, 25000, front != null ? front.Handle : rear.Handle);
                if (rng.NextDouble() < 0.5)
                {
                    threats.Report(ThreatType.Injury, pos, 12f, 0.35f, 30000, front != null ? front.Handle : rear.Handle);
                }
                return ev;
            }
            catch (Exception ex)
            {
                ModLog.Warn("MinorAccidentEvent spawn failed: " + ex.Message);
                ev.End();
                return null;
            }
        }

        private static Vector3 Forward(float headingDeg)
        {
            float rad = headingDeg * (float)Math.PI / 180f;
            return new Vector3((float)Math.Sin(rad), (float)Math.Cos(rad), 0f);
        }
    }

    // ================================================================== Breakdown
    /// <summary>
    /// A car with a dead engine parked at the roadside, driver on the phone or
    /// standing in front of the open hood.
    /// </summary>
    internal sealed class BreakdownEvent : ActiveEvent
    {
        private BreakdownEvent(EntityTracker tracker, float duration)
            : base("breakdown", tracker, duration) { }

        public static BreakdownEvent TrySpawn(ModSettings settings, ThreatBus threats, EntityTracker tracker, Random rng)
        {
            if (!tracker.CanSpawnVehicle() || !tracker.CanSpawnPed()) return null;
            if (!RandomEventsSystem.TryPickStreetPosition(rng, settings, out Vector3 pos, out float heading)) return null;

            var ev = new BreakdownEvent(tracker, settings.EventDurationSeconds * 1.4f);
            try
            {
                // Nudge the car towards the curb.
                float rad = heading * (float)Math.PI / 180f;
                Vector3 forward = new Vector3((float)Math.Sin(rad), (float)Math.Cos(rad), 0f);
                Vector3 right = new Vector3(forward.Y, -forward.X, 0f);
                float side = rng.NextDouble() < 0.5 ? 1f : -1f;
                Vector3 parkPos = pos + right * (2.3f + (float)rng.NextDouble() * 0.9f) * side;
                parkPos.Z = pos.Z;

                Vehicle car = World.CreateRandomVehicle(parkPos, heading);
                if (car == null || !car.Exists()) return null;
                tracker.RegisterOwned(car, TrackedKind.Vehicle, "event:breakdown");
                ev.SpawnedVehicles.Add(car);
                try
                {
                    car.EngineHealth = 110f;
                    car.IsEngineRunning = false;
                    car.IsLeftIndicatorLightOn = true;
                    car.IsRightIndicatorLightOn = true;
                    car.AreBrakeLightsOn = true;
                }
                catch { }

                Ped driver = World.CreateRandomPed(parkPos);
                if (driver != null && driver.Exists())
                {
                    tracker.RegisterOwned(driver, TrackedKind.Ped, "event:breakdown-driver");
                    ev.SpawnedPeds.Add(driver);
                    driver.AlwaysKeepTask = true;
                    driver.BlockPermanentEvents = true;

                    int durationMs = (int)(settings.EventDurationSeconds * 1.4f * 1000f);
                    if (rng.NextDouble() < 0.45)
                    {
                        // On the phone, sitting in the car waiting for the tow truck.
                        driver.SetIntoVehicle(car, VehicleSeat.Driver);
                        driver.Task.UseMobilePhone(Math.Max(9000, durationMs - 6000));
                    }
                    else
                    {
                        // Walking over to the engine and staying there; the GoTo task
                        // naturally leaves him standing in front of the car.
                        Vector3 spot = parkPos + forward * 1.9f;
                        driver.Task.GoTo(spot, 15000);
                    }
                }
                return ev;
            }
            catch (Exception ex)
            {
                ModLog.Warn("BreakdownEvent spawn failed: " + ex.Message);
                ev.End();
                return null;
            }
        }
    }

    // ================================================================== Injured pedestrian
    /// <summary>
    /// Someone lying on the sidewalk. Nearby helpful peds are drawn to the scene
    /// through the injury threat; when it is over, the ped gets up and wanders off.
    /// </summary>
    internal sealed class InjuredPedestrianEvent : ActiveEvent
    {
        private InjuredPedestrianEvent(EntityTracker tracker, float duration)
            : base("injured-pedestrian", tracker, duration) { }

        public static InjuredPedestrianEvent TrySpawn(ModSettings settings, ThreatBus threats, EntityTracker tracker, Random rng)
        {
            if (!tracker.CanSpawnPed()) return null;
            if (!RandomEventsSystem.TryPickSidewalkPosition(rng, settings, out Vector3 pos)) return null;

            var ev = new InjuredPedestrianEvent(tracker, settings.EventDurationSeconds);
            try
            {
                Ped injured = World.CreateRandomPed(pos);
                if (injured == null || !injured.Exists()) return null;
                tracker.RegisterOwned(injured, TrackedKind.Ped, "event:injured");
                ev.SpawnedPeds.Add(injured);

                injured.AlwaysKeepTask = true;
                injured.BlockPermanentEvents = true;
                int durationMs = (int)(settings.EventDurationSeconds * 1000f);
                injured.Ragdoll(Math.Max(5000, durationMs - 4000), RagdollType.Relax);

                // Draw any caring souls in the area (see PedReactionsSystem, HelpBase).
                threats.Report(ThreatType.Injury, pos, 28f, 0.8f, durationMs, injured.Handle);
                return ev;
            }
            catch (Exception ex)
            {
                ModLog.Warn("InjuredPedestrianEvent spawn failed: " + ex.Message);
                ev.End();
                return null;
            }
        }

        public override void End()
        {
            if (Ended) return;
            Ended = true;

            foreach (Ped injured in SpawnedPeds)
            {
                try
                {
                    if (injured != null && injured.Exists() && injured.IsAlive)
                    {
                        injured.CancelRagdoll();
                        injured.ClearVisibleDamage();
                        injured.AlwaysKeepTask = false;
                        injured.BlockPermanentEvents = false;
                        injured.Task.ClearAll();
                        injured.Task.WanderAround();
                        // He gets up and mingles with the crowd; the tracker removes him later.
                        Tracker.MarkDespawn(injured.Handle, Game.GameTime + 45000);
                    }
                    else
                    {
                        EntityTracker.SafeDelete(injured);
                    }
                }
                catch (Exception ex)
                {
                    ModLog.Warn("InjuredPedestrianEvent cleanup: " + ex.Message);
                    EntityTracker.SafeDelete(injured);
                }
            }
            // NOTE: spawned peds intentionally NOT deleted here; they are handed off
            // to the tracker with a timed despawn so the fade-away looks natural.
        }
    }

    // ================================================================== Street musician
    /// <summary>
    /// A busker performing on a sidewalk with the engine's musician scenario.
    /// Up to two real idle peds nearby stop to watch (LookAt), which reads as
    /// a small spontaneous audience.
    /// </summary>
    internal sealed class StreetMusicianEvent : ActiveEvent
    {
        private StreetMusicianEvent(EntityTracker tracker, float duration)
            : base("street-musician", tracker, duration) { }

        public static StreetMusicianEvent TrySpawn(ModSettings settings, ThreatBus threats, EntityTracker tracker, Random rng)
        {
            if (!tracker.CanSpawnPed()) return null;
            if (!RandomEventsSystem.TryPickSidewalkPosition(rng, settings, out Vector3 pos)) return null;

            var ev = new StreetMusicianEvent(tracker, settings.EventDurationSeconds * 1.5f);
            try
            {
                float heading = (float)(rng.NextDouble() * 360.0);
                Ped musician = World.CreateRandomPed(pos, heading);
                if (musician == null || !musician.Exists()) return null;
                tracker.RegisterOwned(musician, TrackedKind.Ped, "event:musician");
                ev.SpawnedPeds.Add(musician);

                musician.AlwaysKeepTask = true;
                musician.BlockPermanentEvents = true;
                try { musician.Task.StartScenario("WORLD_HUMAN_MUSICIAN", heading); }
                catch { /* unknown scenario on this build: ped simply stands */ }

                // Recruit a tiny audience from idle game peds who happen to pass by.
                Ped[] near = World.GetNearbyPeds(pos, 7f);
                int recruited = 0;
                if (near != null)
                {
                    foreach (Ped ped in near)
                    {
                        if (recruited >= 2) break;
                        if (ped == null || !ped.Exists() || ped.IsPlayer) continue;
                        if (ped.IsInVehicle() || ped.IsOnBike) continue;
                        if (!ped.IsIdle || ped.IsPersistent) continue;
                        if (ped.PopulationType == EntityPopulationType.Mission
                            || ped.PopulationType == EntityPopulationType.Replay) continue;
                        try
                        {
                            ped.AlwaysKeepTask = true;
                            ped.Task.LookAt(musician, 15000);
                            ev.TaskedGamePeds.Add(ped);
                            recruited++;
                        }
                        catch { /* audience is optional */ }
                    }
                }
                return ev;
            }
            catch (Exception ex)
            {
                ModLog.Warn("StreetMusicianEvent spawn failed: " + ex.Message);
                ev.End();
                return null;
            }
        }
    }

    // ================================================================== Dog walk
    /// <summary>
    /// A person strolling a sheepdog through the block. The dog is an animal
    /// ped model spawned by the mod and follows its owner via a follow-offset
    /// task; the owner wanders a small circle and eventually the pair is cleaned up.
    /// </summary>
    internal sealed class DogWalkEvent : ActiveEvent
    {
        private DogWalkEvent(EntityTracker tracker, float duration)
            : base("dog-walk", tracker, duration) { }

        public static DogWalkEvent TrySpawn(ModSettings settings, ThreatBus threats, EntityTracker tracker, Random rng)
        {
            if (!tracker.CanSpawnPed()) return null;          // owner
            if (!RandomEventsSystem.TryPickSidewalkPosition(rng, settings, out Vector3 pos)) return null;

            var ev = new DogWalkEvent(tracker, settings.EventDurationSeconds * 1.6f);
            try
            {
                float heading = (float)(rng.NextDouble() * 360.0);
                Ped owner = World.CreateRandomPed(pos, heading);
                if (owner == null || !owner.Exists()) return null;
                tracker.RegisterOwned(owner, TrackedKind.Ped, "event:dogwalk");
                ev.SpawnedPeds.Add(owner);

                owner.AlwaysKeepTask = true;
                owner.BlockPermanentEvents = true;
                int durationMs = (int)(settings.EventDurationSeconds * 1.6f * 1000f);
                owner.Task.WanderAround(pos, 10f);

                // The sheepdog itself — an animal ped model, tracked as a spawned ped.
                Model dogModel = new Model("a_c_shepherd");
                Vector3 dogPos = pos + new Vector3(0.8f, 0.6f, 0f);
                Ped dog = World.CreatePed(dogModel, dogPos, heading);
                if (dog != null && dog.Exists())
                {
                    tracker.RegisterOwned(dog, TrackedKind.Ped, "event:dogwalk-dog");
                    ev.SpawnedPeds.Add(dog);
                    dog.AlwaysKeepTask = true;
                    dog.BlockPermanentEvents = true;
                    try
                    {
                        dog.Task.FollowToOffsetFromEntity(owner, new Vector3(0.9f, 0.9f, 0f),
                            3.2f, durationMs, 9f, persistFollowing: true);
                    }
                    catch
                    {
                        // Follow failed (SHVDN/build quirk): keep the dog wandering loosely instead.
                        try { dog.Task.WanderAround(pos, 9f); } catch { /* best effort */ }
                    }
                }
                // If the dog failed to spawn, the walk still works — person out with air.
                return ev;
            }
            catch (Exception ex)
            {
                ModLog.Warn("DogWalkEvent spawn failed: " + ex.Message);
                ev.End();
                return null;
            }
        }
    }

    // ================================================================== Corner deal
    /// <summary>
    /// Two peds leaning against a parked car having a hushed, suspicious-looking
    /// chat — the universal "shady corner" vignette. Completely legal, all vibe.
    /// </summary>
    internal sealed class CornerDealEvent : ActiveEvent
    {
        private CornerDealEvent(EntityTracker tracker, float duration)
            : base("corner-deal", tracker, duration) { }

        public static CornerDealEvent TrySpawn(ModSettings settings, ThreatBus threats, EntityTracker tracker, Random rng)
        {
            if (tracker.SpawnedVehicles > settings.MaxSpawnedVehicles - 1) return null;
            if (tracker.SpawnedPeds > settings.MaxSpawnedPeds - 2) return null;
            if (!RandomEventsSystem.TryPickStreetPosition(rng, settings, out Vector3 pos, out float heading)) return null;

            var ev = new CornerDealEvent(tracker, settings.EventDurationSeconds * 1.3f);
            try
            {
                Vector3 forward = Forward(heading);
                Vector3 right = new Vector3(forward.Y, -forward.X, 0f);
                float side = rng.NextDouble() < 0.5 ? 1f : -1f;
                Vector3 parkPos = pos + right * 2.6f * side;

                Vehicle car = World.CreateRandomVehicle(parkPos, heading);
                if (car == null || !car.Exists()) return null;
                tracker.RegisterOwned(car, TrackedKind.Vehicle, "event:corner-deal");
                ev.SpawnedVehicles.Add(car);
                try { car.IsEngineRunning = false; } catch { }

                Ped a = World.CreateRandomPed(parkPos + forward * 2.1f);
                Ped b = World.CreateRandomPed(parkPos - forward * 0.6f);
                if (a == null || !a.Exists())
                {
                    if (b != null && b.Exists()) EntityTracker.SafeDelete(b);
                    EntityTracker.SafeDelete(car);
                    return null;
                }
                tracker.RegisterOwned(a, TrackedKind.Ped, "event:corner-deal");
                ev.SpawnedPeds.Add(a);
                if (b != null && b.Exists())
                {
                    tracker.RegisterOwned(b, TrackedKind.Ped, "event:corner-deal");
                    ev.SpawnedPeds.Add(b);
                }

                a.AlwaysKeepTask = true;
                a.BlockPermanentEvents = true;
                float facingA = (float)(rng.NextDouble() * 360.0);
                try { a.Task.StartScenario("WORLD_HUMAN_LEANING", facingA); } catch { }

                if (b != null && b.Exists())
                {
                    b.AlwaysKeepTask = true;
                    b.BlockPermanentEvents = true;
                    string scenarioB = rng.NextDouble() < 0.35 ? "WORLD_HUMAN_SMOKING" : "WORLD_HUMAN_LEANING";
                    try { b.Task.StartScenario(scenarioB, b.Heading); } catch { }
                    try { a.Task.LookAt(b, 15000); } catch { }
                }
                return ev;
            }
            catch (Exception ex)
            {
                ModLog.Warn("CornerDealEvent spawn failed: " + ex.Message);
                ev.End();
                return null;
            }
        }

        private static Vector3 Forward(float headingDeg)
        {
            float rad = headingDeg * (float)Math.PI / 180f;
            return new Vector3((float)Math.Sin(rad), (float)Math.Cos(rad), 0f);
        }
    }

    // ================================================================== Driver conflict
    /// <summary>
    /// Two cars nose-to-nose on a street, both drivers out, gesturing at each other.
    /// </summary>
    internal sealed class DriverConflictEvent : ActiveEvent
    {
        private DriverConflictEvent(EntityTracker tracker, float duration)
            : base("driver-conflict", tracker, duration) { }

        public static DriverConflictEvent TrySpawn(ModSettings settings, ThreatBus threats, EntityTracker tracker, Random rng)
        {
            if (tracker.SpawnedVehicles > settings.MaxSpawnedVehicles - 2) return null;
            if (tracker.SpawnedPeds > settings.MaxSpawnedPeds - 2) return null;
            if (!RandomEventsSystem.TryPickStreetPosition(rng, settings, out Vector3 pos, out float heading)) return null;

            var ev = new DriverConflictEvent(tracker, settings.EventDurationSeconds);
            try
            {
                float rad = heading * (float)Math.PI / 180f;
                Vector3 forward = new Vector3((float)Math.Sin(rad), (float)Math.Cos(rad), 0f);
                Vector3 right = new Vector3(forward.Y, -forward.X, 0f);

                Vehicle a = World.CreateRandomVehicle(pos, heading);
                if (a == null || !a.Exists()) return null;
                tracker.RegisterOwned(a, TrackedKind.Vehicle, "event:conflict");
                ev.SpawnedVehicles.Add(a);

                Vehicle b = null;
                if (tracker.CanSpawnVehicle())
                {
                    Vector3 posB = pos + forward * 4.4f;
                    b = World.CreateRandomVehicle(posB, heading + 180f + (float)(rng.NextDouble() * 24.0 - 12.0));
                    if (b != null && b.Exists())
                    {
                        tracker.RegisterOwned(b, TrackedKind.Vehicle, "event:conflict");
                        ev.SpawnedVehicles.Add(b);
                    }
                }

                try
                {
                    a.IsLeftIndicatorLightOn = true;
                    a.IsRightIndicatorLightOn = true;
                    if (b != null)
                    {
                        b.IsLeftIndicatorLightOn = true;
                        b.IsRightIndicatorLightOn = true;
                    }
                }
                catch { }

                Ped dA = World.CreateRandomPed(pos + right * 1.3f);
                Ped dB = b != null ? World.CreateRandomPed((pos + forward * 4.4f) - right * 1.3f) : null;

                if (dA != null && dA.Exists())
                {
                    tracker.RegisterOwned(dA, TrackedKind.Ped, "event:conflict-driver");
                    ev.SpawnedPeds.Add(dA);
                }
                if (dB != null && dB.Exists())
                {
                    tracker.RegisterOwned(dB, TrackedKind.Ped, "event:conflict-driver");
                    ev.SpawnedPeds.Add(dB);
                }

                if (dA != null && dA.Exists() && dB != null && dB.Exists())
                {
                    dA.AlwaysKeepTask = true;
                    dB.AlwaysKeepTask = true;
                    dA.BlockPermanentEvents = true;
                    dB.BlockPermanentEvents = true;
                    dA.Task.ChatTo(dB);
                    dB.Task.ChatTo(dA);
                }

                threats.Report(ThreatType.Fight, pos, 15f, 0.45f, 25000, a.Handle);
                return ev;
            }
            catch (Exception ex)
            {
                ModLog.Warn("DriverConflictEvent spawn failed: " + ex.Message);
                ev.End();
                return null;
            }
        }
    }
}
