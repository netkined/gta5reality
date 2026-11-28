using System;
using System.Collections.Generic;
using GTA;
using GTA.Math;
using LivingLosSantos.Threats;
using LivingLosSantos.Tracking;
using LivingLosSantos.Util;

namespace LivingLosSantos.Events
{
    internal sealed class EventStats
    {
        public int EventsSpawned;
        public int EventsExpired;
        public int ActiveEvents;
        public int LastEventTick;
        public int Arguments;
        public int MinorAccidents;
        public int Breakdowns;
        public int InjuredPedestrians;
        public int DriverConflicts;
        public int Musicians;
        public int DogWalks;
        public int CornerDeals;
    }

    /// <summary>
    /// Rare, self-contained ambient events. Each event spawns at most a handful of
    /// mod-owned entities, lives for a bounded time and cleans up after itself.
    /// Nothing here forces the player to do anything; walking past is always an
    /// option. Spawning is suppressed during missions, cutscenes, pauses, loading
    /// screens, while the player is wanted 2+ stars, or while a vanilla random
    /// event is already playing.
    /// </summary>
    internal sealed class RandomEventsSystem
    {
        private readonly ModSettings _settings;
        private readonly ThreatBus _threats;
        private readonly EntityTracker _tracker;
        private readonly Random _rng = new Random();
        private readonly List<ActiveEvent> _active = new List<ActiveEvent>(4);
        private int _nextEventNotBefore;
        private int _eventIndexSeed;

        public EventStats Stats { get; } = new EventStats();

        public RandomEventsSystem(ModSettings settings, ThreatBus threats, EntityTracker tracker, int sessionSeed)
        {
            _settings = settings;
            _threats = threats;
            _tracker = tracker;
            _rng = new Random(sessionSeed);
            _eventIndexSeed = sessionSeed & 0x7FFFFFFF;
            // First event shows up between 45 and 100 seconds after load.
            _nextEventNotBefore = Game.GameTime + 45000 + (_eventIndexSeed % 55000);
        }

        public void OnScan()
        {
            int now = Game.GameTime;

            // Tick active events, drop finished ones.
            for (int i = _active.Count - 1; i >= 0; --i)
            {
                ActiveEvent ev = _active[i];
                try
                {
                    bool alive = ev.Tick();
                    if (!alive || ev.IsFinished)
                    {
                        ev.End();
                        _active.RemoveAt(i);
                        Stats.EventsExpired++;
                    }
                }
                catch (Exception ex)
                {
                    ModLog.Warn("Event '" + ev.TypeName + "' failed and was closed: " + ex.Message);
                    try { ev.End(); } catch { }
                    _active.RemoveAt(i);
                }
            }

            Stats.ActiveEvents = _active.Count;

            if (!_settings.EventsEnabled) return;
            if (_settings.MaxConcurrentEvents <= 0) return;
            if (_active.Count >= _settings.MaxConcurrentEvents) return;
            if (now < _nextEventNotBefore) return;
            if (!Guard.EventSpawnAllowed(_settings.PauseDuringMissions)) return;

            TrySpawnEvent(now);
        }

        /// <summary>End every active event right now (used on script abort).</summary>
        public void EndAll()
        {
            foreach (ActiveEvent ev in _active)
            {
                try { ev.End(); } catch { /* best effort */ }
            }
            _active.Clear();
            Stats.ActiveEvents = 0;
        }

        // ------------------------------------------------------------------ internals

        private void TrySpawnEvent(int now)
        {
            var weights = new List<KeyValuePair<EventKind, float>>(8);
            if (_settings.EnableArguments) weights.Add(new KeyValuePair<EventKind, float>(EventKind.Argument, _settings.ChanceArguments));
            if (_settings.EnableMinorAccidents) weights.Add(new KeyValuePair<EventKind, float>(EventKind.MinorAccident, _settings.ChanceMinorAccidents));
            if (_settings.EnableBreakdowns) weights.Add(new KeyValuePair<EventKind, float>(EventKind.Breakdown, _settings.ChanceBreakdowns));
            if (_settings.EnableInjuredPedestrians) weights.Add(new KeyValuePair<EventKind, float>(EventKind.InjuredPedestrian, _settings.ChanceInjured));
            if (_settings.EnableDriverConflicts) weights.Add(new KeyValuePair<EventKind, float>(EventKind.DriverConflict, _settings.ChanceConflicts));
            if (_settings.EnableMusician) weights.Add(new KeyValuePair<EventKind, float>(EventKind.StreetMusician, _settings.ChanceMusician));
            if (_settings.EnableDogWalk) weights.Add(new KeyValuePair<EventKind, float>(EventKind.DogWalk, _settings.ChanceDogWalk));
            if (_settings.EnableCornerDeal) weights.Add(new KeyValuePair<EventKind, float>(EventKind.CornerDeal, _settings.ChanceCornerDeal));
            if (weights.Count == 0) return;

            // Nightlife districts draw more street drama.
            Districts.DistrictProfile profile = _settings.DistrictsEnabled
                ? Districts.DistrictInfo.GetProfile(playerPosition())
                : Districts.DistrictProfile.Standard;
            float rate = Districts.DistrictInfo.EventRateModifier(profile);

            float total = 0f;
            foreach (var w in weights) total += w.Value;
            if (total <= 0f) return;

            float pick = (float)_rng.NextDouble() * total;
            EventKind kind = weights[weights.Count - 1].Key;
            float acc = 0f;
            foreach (var w in weights)
            {
                acc += w.Value;
                if (pick <= acc) { kind = w.Key; break; }
            }

            ActiveEvent spawned = SpawnEvent(kind);
            if (spawned != null)
            {
                _active.Add(spawned);
                Stats.EventsSpawned++;
                Stats.LastEventTick = now;
                switch (kind)
                {
                    case EventKind.Argument: Stats.Arguments++; break;
                    case EventKind.MinorAccident: Stats.MinorAccidents++; break;
                    case EventKind.Breakdown: Stats.Breakdowns++; break;
                    case EventKind.InjuredPedestrian: Stats.InjuredPedestrians++; break;
                    case EventKind.DriverConflict: Stats.DriverConflicts++; break;
                    case EventKind.StreetMusician: Stats.Musicians++; break;
                    case EventKind.DogWalk: Stats.DogWalks++; break;
                    case EventKind.CornerDeal: Stats.CornerDeals++; break;
                }
            }

            // Next event window: jittered around the configured frequency.
            double minutes = _settings.EventFrequencyMinutes / Math.Max(0.25f, rate);
            double jitter = 0.6 + _rng.NextDouble() * 0.8; // 60%..140%
            double milliseconds = minutes * 60.0 * 1000.0 * jitter;
            _nextEventNotBefore = Game.GameTime + (int)Math.Max(60_000.0, milliseconds);
        }

        private Vector3 playerPosition()
        {
            try { return Game.Player.Character.Position; } catch { return Vector3.Zero; }
        }

        private ActiveEvent SpawnEvent(EventKind kind)
        {
            switch (kind)
            {
                case EventKind.Argument: return ArgumentEvent.TrySpawn(_settings, _threats, _tracker, _rng);
                case EventKind.MinorAccident: return MinorAccidentEvent.TrySpawn(_settings, _threats, _tracker, _rng);
                case EventKind.Breakdown: return BreakdownEvent.TrySpawn(_settings, _threats, _tracker, _rng);
                case EventKind.InjuredPedestrian: return InjuredPedestrianEvent.TrySpawn(_settings, _threats, _tracker, _rng);
                case EventKind.DriverConflict: return DriverConflictEvent.TrySpawn(_settings, _threats, _tracker, _rng);
                case EventKind.StreetMusician: return StreetMusicianEvent.TrySpawn(_settings, _threats, _tracker, _rng);
                case EventKind.DogWalk: return DogWalkEvent.TrySpawn(_settings, _threats, _tracker, _rng);
                case EventKind.CornerDeal: return CornerDealEvent.TrySpawn(_settings, _threats, _tracker, _rng);
                default: return null;
            }
        }

        private enum EventKind : byte
        {
            Argument = 0,
            MinorAccident = 1,
            Breakdown = 2,
            InjuredPedestrian = 3,
            DriverConflict = 4,
            StreetMusician = 5,
            DogWalk = 6,
            CornerDeal = 7,
        }

        // ------------------------------------------------------------ spawn helpers

        /// <summary>Random offset around the origin; the caller rejects forward-of-camera candidates.</summary>
        internal static Vector3 PickOffset(Random rng, float minDist, float maxDist)
        {
            float angleDeg = (float)(rng.NextDouble() * 360.0);
            float dist = minDist + (float)(rng.NextDouble() * Math.Max(1f, maxDist - minDist));
            float radians = angleDeg * (float)Math.PI / 180f;
            return new Vector3((float)Math.Sin(radians) * dist, (float)Math.Cos(radians) * dist, 0f);
        }

        internal static bool TryPickStreetPosition(Random rng, ModSettings settings, out Vector3 position, out float heading)
        {
            Vector3 playerPos = Vector3.Zero;
            Vector3 camDir = Vector3.Zero;
            try
            {
                Ped player = Game.Player.Character;
                if (player == null) { position = Vector3.Zero; heading = 0f; return false; }
                playerPos = player.Position;
                camDir = GameplayCamera.Direction;
            }
            catch
            {
                position = Vector3.Zero; heading = 0f; return false;
            }

            for (int attempt = 0; attempt < 4; ++attempt)
            {
                float baseHeading = (float)(rng.NextDouble() * 360.0);
                Vector3 offset = PickOffset(rng, settings.SpawnDistanceMin, settings.SpawnDistanceMax);
                Vector3 candidate = playerPos + offset;
                candidate.Z = playerPos.Z;

                // Reject anything that ended up inside the forward camera cone.
                Vector3 to = candidate - playerPos;
                float len = to.Length();
                if (len > 1f)
                {
                    Vector3 dir = to / len;
                    if (dir.X * camDir.X + dir.Y * camDir.Y > 0.82f) continue; // ~35° cone
                }

                Vector3 street = World.GetNextPositionOnStreet(candidate, true);
                if (street == Vector3.Zero) continue;
                position = street;
                heading = baseHeading;
                return true;
            }

            position = Vector3.Zero; heading = 0f; return false;
        }

        internal static bool TryPickSidewalkPosition(Random rng, ModSettings settings, out Vector3 position)
        {
            Vector3 playerPos = Vector3.Zero;
            try
            {
                Ped player = Game.Player.Character;
                if (player == null) { position = Vector3.Zero; return false; }
                playerPos = player.Position;
            }
            catch { position = Vector3.Zero; return false; }

            for (int attempt = 0; attempt < 4; ++attempt)
            {
                Vector3 offset = PickOffset(rng, settings.SpawnDistanceMin, settings.SpawnDistanceMax);
                Vector3 candidate = playerPos + offset;
                candidate.Z = playerPos.Z;
                Vector3 safe = World.GetSafeCoordForPed(candidate, true);
                if (safe == Vector3.Zero)
                {
                    // Fall back to any safe coordinate (a road edge is still better than a rooftop).
                    safe = World.GetSafeCoordForPed(candidate, false);
                    if (safe == Vector3.Zero) continue;
                }
                position = safe;
                return true;
            }
            position = Vector3.Zero;
            return false;
        }
    }

    /// <summary>
    /// Base class for active events. Handles common lifecycle: a hard timeout,
    /// early termination when all mod-created entities vanished, and a single,
    /// idempotent End().
    /// </summary>
    internal abstract class ActiveEvent
    {
        public string TypeName { get; }
        public int EndTick { get; protected set; }
        protected bool Ended;
        protected readonly List<Ped> SpawnedPeds = new List<Ped>(4);
        protected readonly List<Vehicle> SpawnedVehicles = new List<Vehicle>(2);
        protected readonly List<Ped> TaskedGamePeds = new List<Ped>(4);
        protected readonly EntityTracker Tracker;

        protected ActiveEvent(string typeName, EntityTracker tracker, float durationSeconds)
        {
            TypeName = typeName;
            Tracker = tracker;
            EndTick = Game.GameTime + (int)(durationSeconds * 1000f);
        }

        public bool IsFinished => Game.GameTime >= EndTick || (SpawnedPeds.Count + SpawnedVehicles.Count > 0 && !AnyModEntityExists());

        public virtual bool Tick()
        {
            return !Ended;
        }

        protected bool AnyModEntityExists()
        {
            foreach (Ped ped in SpawnedPeds)
            {
                if (ped != null && ped.Exists()) return true;
            }
            foreach (Vehicle vehicle in SpawnedVehicles)
            {
                if (vehicle != null && vehicle.Exists()) return true;
            }
            return false;
        }

        /// <summary>
        /// Shut the event down: clear tasks of game peds we involved, delete
        /// mod-spawned entities, release tracker registrations.
        /// </summary>
        public virtual void End()
        {
            if (Ended) return;
            Ended = true;

            foreach (Ped ped in TaskedGamePeds)
            {
                try
                {
                    if (ped != null && ped.Exists() && !ped.IsPlayer)
                    {
                        ped.Task.ClearAll();
                        PedMarkFree(ped);
                    }
                }
                catch { /* best effort */ }
            }

            // Vehicles first (occupants), then peds.
            foreach (Vehicle vehicle in SpawnedVehicles)
            {
                EntityTracker.SafeDelete(vehicle);
            }
            foreach (Ped ped in SpawnedPeds)
            {
                EntityTracker.SafeDelete(ped);
            }
        }

        protected void TrackSpawnedPed(Ped ped, string tag)
        {
            SpawnedPeds.Add(ped);
            Tracker.RegisterOwned(ped, TrackedKind.Ped, tag);
        }

        protected void TrackSpawnedVehicle(Vehicle vehicle, string tag)
        {
            SpawnedVehicles.Add(vehicle);
            Tracker.RegisterOwned(vehicle, TrackedKind.Vehicle, tag);
        }

        private static void PedMarkFree(Ped ped)
        {
            try
            {
                ped.AlwaysKeepTask = false;
                ped.BlockPermanentEvents = false;
            }
            catch { /* best effort */ }
        }
    }
}
