using System;
using System.Collections.Generic;
using GTA;
using GTA.Math;
using GTA.Native;
using LivingLosSantos.Threats;
using LivingLosSantos.Util;

namespace LivingLosSantos.Traffic
{
    internal sealed class TrafficStats
    {
        public int ProfiledDrivers;
        public int DriversTouched;
        public int HornsBlown;
        public int AccidentsDetected;
        public int SirenYieldsApplied;
    }

    internal sealed class DriverProfile
    {
        public bool Aggressive;
        public int LastAppliedTick;
        public int LastHornTick;
        public float LastSpeed = -1f;
        public int LastSpeedTick;
        public int LastAccidentReportTick;
        public int LastSeenTick;
    }

    /// <summary>
    /// Traffic behaviour: distinct driver temperaments, reactions to accidents,
    /// obstacles and emergency vehicles. The system never spawns traffic, never
    /// takes over mission vehicles and never fights the player's car. It only
    /// nudges ambient AI drivers it is allowed to touch — and only occasionally,
    /// never every frame on every car.
    /// </summary>
    internal sealed class TrafficSystem
    {
        private readonly ModSettings _settings;
        private readonly ThreatBus _threats;
        private readonly Random _rng = new Random();
        private readonly Dictionary<int, DriverProfile> _profiles = new Dictionary<int, DriverProfile>(96);
        private int _lastScanTick;
        private readonly uint _sessionSalt;

        // Standard, well-behaved driving profile: stop for cars/peds/lights,
        // steer around stationary obstacles, change lanes instead of rear-ending.
        private const VehicleDrivingFlags CalmFlags =
            VehicleDrivingFlags.StopForVehicles | VehicleDrivingFlags.StopForPeds
            | VehicleDrivingFlags.SteerAroundStationaryVehicles | VehicleDrivingFlags.SteerAroundObjects
            | VehicleDrivingFlags.StopAtTrafficLights | VehicleDrivingFlags.UseShortCutLinks
            | VehicleDrivingFlags.ChangeLanesAroundObstructions;

        // Impatient but not suicidal: swerves around, mostly obeys lights.
        private const VehicleDrivingFlags AggressiveFlags =
            VehicleDrivingFlags.SwerveAroundAllVehicles | VehicleDrivingFlags.SteerAroundObjects
            | VehicleDrivingFlags.UseShortCutLinks | VehicleDrivingFlags.ChangeLanesAroundObstructions
            | VehicleDrivingFlags.StopForVehicles | VehicleDrivingFlags.StopForPeds;

        public TrafficStats Stats { get; } = new TrafficStats();

        public TrafficSystem(ModSettings settings, ThreatBus threats, int sessionSalt)
        {
            _settings = settings;
            _threats = threats;
            _sessionSalt = (uint)sessionSalt;
        }

        public bool DueForScan(int now) => now - _lastScanTick >= _settings.TrafficScanIntervalMs;

        public void OnScan()
        {
            int now = Game.GameTime;
            _lastScanTick = now;

            Vector3 playerPos = Vector3.Zero;
            Vehicle playerVehicle = null;
            bool playerDriving = false;
            try
            {
                Ped player = Game.Player?.Character;
                if (player != null)
                {
                    playerPos = player.Position;
                    playerDriving = player.IsInVehicle();
                    if (playerDriving) playerVehicle = player.CurrentVehicle;
                }
            }
            catch { return; }

            Vehicle[] vehicles = World.GetNearbyVehicles(playerPos, Math.Max(15f, _settings.TrafficRadius));
            if (vehicles == null) { Stats.ProfiledDrivers = _profiles.Count; return; }

            Districts.DistrictProfile profile = _settings.DistrictsEnabled
                ? Districts.DistrictInfo.GetProfile(playerPos)
                : Districts.DistrictProfile.Standard;
            bool night = Districts.DistrictInfo.IsNight();
            bool badWeather = Districts.DistrictInfo.IsBadWeather();

            float aggressionChance = _settings.AggressiveChance * Districts.DistrictInfo.AggressionModifier(profile);
            if (night) aggressionChance *= 1.15f;
            if (badWeather) aggressionChance *= 0.55f;
            aggressionChance = Helpers.Clamp(aggressionChance * _settings.Aggressiveness, 0f, 0.75f);

            int checkedVehicles = 0;
            int emergencySeen = 0;
            Vector3 emergencyPos = Vector3.Zero;

            foreach (Vehicle vehicle in vehicles)
            {
                if (checkedVehicles++ >= 36) break;
                if (vehicle == null || !vehicle.Exists()) continue;

                // Never touch the player's car, mission vehicles, emergencies or mod spawns.
                if (!Guard.IsSafeToAffectVehicle(vehicle, playerVehicle)) continue;
                VehicleClass cls = vehicle.ClassType;
                if (cls == VehicleClass.Emergency || cls == VehicleClass.Military
                    || cls == VehicleClass.Trains || cls == VehicleClass.Helicopters
                    || cls == VehicleClass.Planes || cls == VehicleClass.Boats) continue;

                Ped driver = vehicle.Driver;
                if (driver == null || !driver.Exists() || driver.IsPlayer) continue;
                if (driver.IsPersistent) continue;
                if (driver.PopulationType == EntityPopulationType.Mission
                    || driver.PopulationType == EntityPopulationType.Replay) continue;

                DriverProfile driverProfile = GetProfile(vehicle, driver, now, aggressionChance);

                // ---- Accident detection (speed drop) ----------------------------------
                float speed = vehicle.Speed;
                DetectSuddenStop(vehicle, driverProfile, speed, now);

                // ---- Apply temperament + driving flags (cooldown-limited) --------------
                if (now - driverProfile.LastAppliedTick >= _settings.DriverCooldownMs)
                {
                    ApplyDriverTemperament(driver, driverProfile, badWeather);
                    driverProfile.LastAppliedTick = now;
                    Stats.DriversTouched++;
                }

                // ---- Reactions to accidents / blocked roads ------------------------------
                if (_settings.AccidentReaction
                    && _threats.TryGetNearest(vehicle.Position, 35f, out Threat threat, ThreatType.Accident))
                {
                    ReactToAccident(vehicle, driver, driverProfile, threat, now);
                }

                // ---- Siren yield ---------------------------------------------------------
                // (an emergency vehicle is spotted in a second pass to keep it cheap)
            }

            // ---- Emergency vehicle siren yield: second, cheap pass over the same scan ----
            if (_settings.SirenYield)
            {
                foreach (Vehicle vehicle in vehicles)
                {
                    if (vehicle == null || !vehicle.Exists()) continue;
                    if (vehicle.ClassType == VehicleClass.Emergency && vehicle.IsSirenActive)
                    {
                        emergencySeen++;
                        emergencyPos = vehicle.Position;
                        break; // one siren source is enough to bias the local flow
                    }
                }

                if (emergencySeen > 0)
                {
                    foreach (Vehicle vehicle in vehicles)
                    {
                        if (vehicle == null || !vehicle.Exists()) continue;
                        if (!Guard.IsSafeToAffectVehicle(vehicle, playerVehicle)) continue;
                        if (vehicle.ClassType == VehicleClass.Emergency) continue;
                        Ped driver = vehicle.Driver;
                        if (driver == null || !driver.Exists() || driver.IsPlayer) continue;
                        float d2 = vehicle.Position.DistanceToSquared(emergencyPos);
                        if (d2 > 45f * 45f) continue;
                        if (!_profiles.TryGetValue(vehicle.Handle, out DriverProfile p)) continue;
                        if (p.Aggressive) continue; // aggressive drivers ignore sirens (harsh but honest)
                        try
                        {
                            driver.VehicleDrivingFlags = CalmFlags;
                            p.LastAppliedTick = now;
                            Stats.SirenYieldsApplied++;
                        }
                        catch { /* flags are best effort */ }
                    }
                }
            }

            // ---- Honk at tailgated players (only when the player drives aggressively) -----
            if (_settings.EnableHorn && playerDriving && playerVehicle != null)
            {
                float playerSpeed = 0f;
                try { playerSpeed = playerVehicle.Speed; } catch { playerSpeed = 0f; }
                if (playerSpeed > 27f) // ~97 km/h
                {
                    foreach (Vehicle vehicle in vehicles)
                    {
                        if (Stats.HornsBlown > 1000000) break;
                        if (vehicle == null || !vehicle.Exists()) continue;
                        float d2 = vehicle.Position.DistanceToSquared(playerPos);
                        if (d2 > 20f * 20f) continue;
                        if (!_profiles.TryGetValue(vehicle.Handle, out DriverProfile p)) continue;
                        if (now - p.LastHornTick > 10000 && Helpers.Roll(p.Aggressive ? 0.25f : 0.12f, _rng))
                        {
                            try { vehicle.SoundHorn(300); } catch { }
                            p.LastHornTick = now;
                            Stats.HornsBlown++;
                            break;
                        }
                    }
                }
            }

            Stats.ProfiledDrivers = _profiles.Count;
            PruneProfiles(now, playerPos);
        }

        // ------------------------------------------------------------------ internals

        private DriverProfile GetProfile(Vehicle vehicle, Ped driver, int now, float aggressionChance)
        {
            if (_profiles.TryGetValue(vehicle.Handle, out DriverProfile profile))
            {
                profile.LastSeenTick = now;
                return profile;
            }

            uint hash = Helpers.StableHash(vehicle.Handle, _sessionSalt);
            float roll = Helpers.Roll01(hash);
            profile = new DriverProfile
            {
                Aggressive = roll < aggressionChance,
                LastSeenTick = now,
            };
            _profiles.Add(vehicle.Handle, profile);
            return profile;
        }

        private void ApplyDriverTemperament(Ped driver, DriverProfile profile, bool badWeather)
        {
            try
            {
                if (profile.Aggressive)
                {
                    float aggression = Helpers.Clamp(0.75f * _settings.Aggressiveness, 0.1f, 1.0f);
                    Function.Call(Hash.SET_DRIVER_AGGRESSIVENESS, driver.Handle, aggression);
                    Function.Call(Hash.SET_DRIVER_ABILITY, driver.Handle, Helpers.Clamp(0.45f + 0.2f * _settings.Aggressiveness, 0.1f, 0.9f));
                    driver.DrivingStyle = DrivingStyle.Rushed;
                    driver.VehicleDrivingFlags = AggressiveFlags;
                }
                else
                {
                    float ability = badWeather ? 0.85f : 0.7f;
                    Function.Call(Hash.SET_DRIVER_AGGRESSIVENESS, driver.Handle, Helpers.Clamp(0.15f * _settings.Aggressiveness, 0.0f, 0.5f));
                    Function.Call(Hash.SET_DRIVER_ABILITY, driver.Handle, ability);
                    driver.DrivingStyle = DrivingStyle.Normal;
                    driver.VehicleDrivingFlags = CalmFlags;
                }
            }
            catch (Exception ex)
            {
                ModLog.Warn("ApplyDriverTemperament failed: " + ex.Message);
            }
        }

        /// <summary>
        /// A vehicle that was doing decent speed and is suddenly parked and damaged
        /// almost always means a fresh crash. Report it so peds and other drivers react.
        /// </summary>
        private void DetectSuddenStop(Vehicle vehicle, DriverProfile profile, float speed, int now)
        {
            float previous = profile.LastSpeed;
            int previousTick = profile.LastSpeedTick;
            profile.LastSpeed = speed;
            profile.LastSpeedTick = now;

            if (previous < 0f) return;
            if (now - previousTick > 4000) return; // stale sample; don't compare across minutes
            if (previous < 14f) return;             // wasn't going fast enough to call it a crash
            if (speed > 2.0f) return;               // still moving, not an accident
            if (now - profile.LastAccidentReportTick < 45000) return;

            // Bonus confidence when the car shows damage decals.
            bool damaged = false;
            try { damaged = vehicle.IsDamaged; } catch { damaged = true; }
            if (!damaged && previous < 20f) return; // gentle stop without damage = traffic light, probably

            profile.LastAccidentReportTick = now;
            Stats.AccidentsDetected++;
            float strength = Helpers.Clamp((previous - 12f) / 16f, 0.35f, 1.0f);
            _threats.Report(ThreatType.Accident, vehicle.Position, 30f, strength, 30000, vehicle.Handle);
            if (damaged)
            {
                try { _threats.Report(ThreatType.Injury, vehicle.Position, 18f, strength * 0.7f, 45000, vehicle.Handle); }
                catch { /* injury signal is optional */ }
            }
        }

        private void ReactToAccident(Vehicle vehicle, Ped driver, DriverProfile profile, Threat threat, int now)
        {
            // Calm drivers brake/steer around the wreck; aggressive ones may honk.
            float dist = vehicle.Position.DistanceTo(threat.Position);
            if (dist > 60f) return;

            if (!profile.Aggressive)
            {
                try
                {
                    driver.VehicleDrivingFlags = CalmFlags;
                    // Do not touch DrivingStyle here: steering flags are enough and less disruptive.
                }
                catch { }
            }
            else if (_settings.EnableHorn && dist < 25f)
            {
                float speed = 0f;
                try { speed = vehicle.Speed; } catch { }
                if (speed < 1.0f && now - profile.LastHornTick > 9000 && Helpers.Roll(0.5f, _rng))
                {
                    try { vehicle.SoundHorn(400); } catch { }
                    profile.LastHornTick = now;
                    Stats.HornsBlown++;
                }
            }
        }

        private void PruneProfiles(int now, Vector3 playerPos)
        {
            if (_profiles.Count <= 96) return;
            // Drop the stalest half — profiles are cheap to rebuild.
            var byAge = new List<KeyValuePair<int, DriverProfile>>(_profiles);
            byAge.Sort((a, b) => a.Value.LastSeenTick.CompareTo(b.Value.LastSeenTick));
            int remove = _profiles.Count / 2;
            for (int i = 0; i < remove && i < byAge.Count; ++i)
            {
                _profiles.Remove(byAge[i].Key);
            }
        }

        /// <summary>Density/population natives, applied per frame by the host script when enabled.</summary>
        public static void ApplyDensityMultipliers(ModSettings settings)
        {
            if (!settings.DensityEnabled) return;
            try
            {
                Function.Call(Hash.SET_VEHICLE_DENSITY_MULTIPLIER_THIS_FRAME, settings.VehicleDensity);
                Function.Call(Hash.SET_RANDOM_VEHICLE_DENSITY_MULTIPLIER_THIS_FRAME, settings.RandomVehicleDensity);
                Function.Call(Hash.SET_PARKED_VEHICLE_DENSITY_MULTIPLIER_THIS_FRAME, settings.ParkedVehicleDensity);
                Function.Call(Hash.SET_PED_DENSITY_MULTIPLIER_THIS_FRAME, settings.PedDensity);
                Function.Call(Hash.SET_SCENARIO_PED_DENSITY_MULTIPLIER_THIS_FRAME, settings.PedDensity);
            }
            catch { /* density is cosmetic; never let it break the tick */ }
        }
    }
}
