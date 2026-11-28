using System;
using System.Collections.Generic;
using GTA;
using GTA.Math;
using LivingLosSantos.Threats;
using LivingLosSantos.Util;

namespace LivingLosSantos.Peds
{
    internal sealed class PedReactionStats
    {
        public int ReactionsTotal;
        public int CopsCalls;
        public int Records;
        public int Helps;
        public int AmbienceAssigned;
        public int Fled;
        public int TrackedPeds;
        public int WantedPanics;
        public int NearMisses;
        public int Bumps;
        public int Gawkers;
    }

    /// <summary>
    /// Hidden per-ped bookkeeping kept on the script side only. Never persisted,
    /// never shown to the player.
    /// </summary>
    internal sealed class PedRecord
    {
        public PedArchetype Archetype;
        public int LastSeenTick;
        public int LastReactTick;
        public int LastCopsCallTick;
        public int LastRecordTick;
        public int LastHelpTick;
        public int LastAmbientTick;
        public int LastWeaponDrawTick;
        public int LastTaskTick;
        public int LastWantedFearTick;
        public int LastNearMissTick;
        public int LastBumpTick;
    }

    /// <summary>
    /// Situational pedestrian reactions: fleeing, cover, phone calls, recording,
    /// helping the injured — plus quiet ambient behaviours (chatting, phones).
    /// Never deletes or creates game-owned peds; mod-spawned peds are the events
    /// system's business.
    /// </summary>
    internal sealed class PedReactionsSystem
    {
        private readonly ModSettings _settings;
        private readonly ThreatBus _threats;
        private readonly Random _rng = new Random();
        private readonly Dictionary<int, PedRecord> _records = new Dictionary<int, PedRecord>(96);
        private readonly List<int> _taskedGamePeds = new List<int>(48);
        private readonly uint _sessionSalt;
        private int _lastAmbientScan;
        private int _lastDangerReportTick;

        public PedReactionStats Stats { get; } = new PedReactionStats();

        // Safe, well-known vanilla ped scenarios for ambient idling.
        private static readonly string[] AmbientScenarios =
        {
            "WORLD_HUMAN_STAND_MOBILE",
            "WORLD_HUMAN_AA_COFFEE",
            "WORLD_HUMAN_STAND_IMPATIENT",
            "WORLD_HUMAN_LEANING",
            "WORLD_HUMAN_BUM_STANDING",
        };

        public PedReactionsSystem(ModSettings settings, ThreatBus threats, int sessionSalt)
        {
            _settings = settings;
            _threats = threats;
            _sessionSalt = (uint)sessionSalt;
        }

        public void OnScan()
        {
            Ped player = null;
            try { player = Game.Player?.Character; } catch { return; }
            if (player == null) return;
            Vector3 playerPos = player.Position;
            int now = Game.GameTime;

            // --- Detect global gunfire / explosion sources once per scan -----------------
            DetectCombatThreats(player, playerPos, now);
            DetectFireThreats(playerPos, now);

            // --- Per-ped reactions ------------------------------------------------------
            Ped[] nearby = World.GetNearbyPeds(playerPos, Math.Max(10f, _settings.PedRadius));
            int reactionsLeft = _settings.MaxReactionsPerScan;
            var injured = new List<Ped>(2);

            if (nearby != null)
            {
                foreach (Ped ped in nearby)
                {
                    if (injured.Count < 2 && ped != null && ped.Exists() && !ped.IsPlayer
                        && (ped.IsInjured || ped.Health <= 125))
                    {
                        injured.Add(ped);
                    }
                }

                foreach (Ped ped in nearby)
                {
                    if (reactionsLeft <= 0) break;
                    if (!Guard.IsSafeToAffectPed(ped, player)) continue;
                    if (ped.IsInVehicle() || ped.IsOnBike) continue;

                    PedRecord record = GetRecord(ped, now);

                    // --- Weapon-drawn awareness (lower intensity, separate cooldown) -----
                    if (now - record.LastWeaponDrawTick > 25000)
                    {
                        WeaponDrawAwareness(ped, player, record, now);
                    }

                    // --- React to threats -------------------------------------------------
                    if (now - record.LastReactTick > 12000)
                    {
                        if (_threats.TryGetNearest(ped.Position, 45f, out Threat threat))
                        {
                            float dist = threat.Position.DistanceTo(ped.Position);
                            if (dist <= threat.Radius + 8f)
                            {
                                if (ReactToThreat(ped, threat, dist, injured, record, now))
                                {
                                    reactionsLeft--;
                                }
                            }
                        }
                    }
                }
            }

            Stats.TrackedPeds = _records.Count;

            // --- "The city is alive" layer (PedLife): wanted-fear, near-miss, bumps -----
            if (_settings.PedLifeEnabled)
            {
                DetectWantedFear(player, playerPos, now);
                DetectNearMiss(player, playerPos, now);
                DetectBumps(player, playerPos, now);
            }

            // --- Ambient behaviours (separate, slower timer) -----------------------------
            if (_settings.AmbientEnabled && now - _lastAmbientScan >= _settings.AmbientIntervalMs)
            {
                _lastAmbientScan = now;
                RunAmbient(nearby, player, playerPos, now);
            }

            PruneRecords(playerPos, now);
        }

        /// <summary>Tasked game peds get their tasks cleared when the script dies.</summary>
        public void ClearTaskedPeds()
        {
            foreach (int handle in _taskedGamePeds)
            {
                try
                {
                    Ped ped = Entity.FromHandle(handle) as Ped;
                    if (ped != null && ped.Exists() && !ped.IsPlayer)
                    {
                        ped.Task.ClearAll();
                    }
                }
                catch { /* best effort */ }
            }
            _taskedGamePeds.Clear();
        }

        // ------------------------------------------------------------------ internals

        private PedRecord GetRecord(Ped ped, int now)
        {
            if (!_records.TryGetValue(ped.Handle, out PedRecord record))
            {
                uint hash = Helpers.StableHash(ped.Handle, _sessionSalt);
                record = new PedRecord
                {
                    Archetype = PedArchetypeInfo.Roll(hash),
                    LastSeenTick = now,
                };
                _records.Add(ped.Handle, record);
                if (_records.Count > 128)
                {
                    // Drop the oldest 32 stale entries.
                    var byAge = new List<KeyValuePair<int, PedRecord>>(_records);
                    byAge.Sort((a, b) => a.Value.LastSeenTick.CompareTo(b.Value.LastSeenTick));
                    for (int i = 0; i < 32 && i < byAge.Count; ++i) _records.Remove(byAge[i].Key);
                }
            }
            record.LastSeenTick = now;
            return record;
        }

        private void PruneRecords(Vector3 playerPos, int now)
        {
            // The 128-entry cap inside GetRecord is the primary bound; nothing to do here
            // beyond keeping the method so call sites stay explicit.
        }

        private void DetectCombatThreats(Ped player, Vector3 playerPos, int now)
        {
            try
            {
                if (player.IsShooting || player.IsInMeleeCombat)
                {
                    _threats.Report(ThreatType.Gunfire, playerPos, 45f, 0.9f, 9000, player.Handle);
                }
            }
            catch { /* combat flags are best-effort */ }

            // Any nearby NPC in combat or shooting is worth reacting to.
            try
            {
                Ped[] peds = World.GetNearbyPeds(playerPos, 40f);
                if (peds == null) return;
                int checkedPeds = 0;
                foreach (Ped ped in peds)
                {
                    if (checkedPeds++ >= 32) break;
                    if (ped == null || !ped.Exists() || ped.IsPlayer) continue;
                    if (ped.IsShooting || ped.IsInCombat)
                    {
                        _threats.Report(ThreatType.Gunfire, ped.Position, 40f, 0.8f, 8000, ped.Handle);
                        break; // one report per scan is enough; the bus merges anyway
                    }
                    if (ped.IsInMeleeCombat)
                    {
                        _threats.Report(ThreatType.Fight, ped.Position, 25f, 0.6f, 8000, ped.Handle);
                    }
                }
            }
            catch { /* best effort */ }
        }

        private void DetectFireThreats(Vector3 playerPos, int now)
        {
            try
            {
                Vehicle[] vehicles = World.GetNearbyVehicles(playerPos, 45f);
                if (vehicles == null) return;
                int checkedVehicles = 0;
                foreach (Vehicle vehicle in vehicles)
                {
                    if (checkedVehicles++ >= 20) break;
                    if (vehicle == null || !vehicle.Exists()) continue;
                    if (vehicle.IsOnFire)
                    {
                        _threats.Report(ThreatType.Fire, vehicle.Position, 40f, 0.85f, 10000, vehicle.Handle);
                    }
                }
            }
            catch { /* best effort */ }
        }

        private void WeaponDrawAwareness(Ped ped, Ped player, PedRecord record, int now)
        {
            try
            {
                WeaponHash current = player.Weapons?.Current.Hash ?? WeaponHash.Unarmed;
                if (current == WeaponHash.Unarmed) return;

                float dist = ped.Position.DistanceTo(player.Position);
                if (dist > 15f) return;

                // Only when the player is actively aiming, or very close with a drawn weapon.
                bool aiming = false;
                try { aiming = Game.Player.IsAiming; } catch { /* ignore */ }
                if (!aiming && dist > 6f) return;

                record.LastWeaponDrawTick = now;

                // Timid and nervous pedestrians get uneasy near a drawn weapon.
                float scareP;
                switch (record.Archetype)
                {
                    case PedArchetype.Timid: scareP = 0.70f; break;
                    case PedArchetype.Nervous: scareP = 0.65f; break;
                    case PedArchetype.Helpful: scareP = 0.30f; break;
                    case PedArchetype.Calm: scareP = 0.30f; break;
                    case PedArchetype.Brave: scareP = 0.05f; break;
                    default: scareP = 0.3f; break;
                }
                scareP *= (aiming ? 1.0f : 0.4f) * _settings.ReactionChance;
                if (Helpers.Roll(scareP, _rng))
                {
                    ped.Task.FleeFrom(player.Position, 10000);
                    MarkTasked(ped);
                    record.LastTaskTick = now;
                    Stats.Fled++;
                }
            }
            catch { /* weapon awareness is best effort */ }
        }

        private bool ReactToThreat(Ped ped, Threat threat, float dist, List<Ped> injured, PedRecord record, int now)
        {
            PedArchetype arch = record.Archetype;
            bool serious = threat.Type == ThreatType.Gunfire || threat.Type == ThreatType.Explosion
                || threat.Type == ThreatType.Fire || threat.Type == ThreatType.Fight;
            bool emergency = serious || threat.Type == ThreatType.Accident;

            // A reckless car blew past: flinch and stare, don't flee your own sidewalk.
            if (threat.Type == ThreatType.DangerousDriving)
            {
                if (Helpers.Roll(0.55f * _settings.ReactionChance, _rng))
                {
                    ped.Task.Cower(3000);
                    try { ped.Task.LookAt(threat.Position, 4000); } catch { /* look-at is secondary */ }
                    MarkTasked(ped);
                    record.LastReactTick = now;
                    record.LastTaskTick = now;
                    Stats.ReactionsTotal++;
                    return true;
                }
                return false;
            }

            // Act or ignore: most peds do nothing at all on an ordinary day.
            float actChance = serious ? 0.85f : 0.45f;
            actChance *= _settings.ReactionChance;
            if (!Helpers.Roll(Math.Min(actChance, 1f), _rng)) return false;

            // --- Help the injured (highest social priority for the willing) -------------
            if (threat.Type == ThreatType.Injury && injured.Count > 0)
            {
                float p = PedArchetypeInfo.HelpBase(arch) * Norm(_settings.HelpChance, 0.30f) * _settings.ReactionChance;
                if (now - record.LastHelpTick > 60000 && Helpers.Roll(Math.Min(p, 1f), _rng))
                {
                    Ped target = injured[0];
                    ped.Task.GoTo(target.Position, 12000);
                    MarkTasked(ped);
                    record.LastReactTick = now;
                    record.LastHelpTick = now;
                    record.LastTaskTick = now;
                    Stats.Helps++;
                    Stats.ReactionsTotal++;
                    return true;
                }
            }

            // --- Rubbernecking: a few idle bystanders wander over to watch -----------------
            if (_settings.GawkersEnabled
                && (threat.Type == ThreatType.Accident || threat.Type == ThreatType.Injury || threat.Type == ThreatType.Fire)
                && threat.Position.DistanceTo(ped.Position) <= _settings.GawkerRadius)
            {
                if (Helpers.Roll(_settings.GawkerChance * _settings.ReactionChance, _rng))
                {
                    float angle = (float)(_rng.NextDouble() * Math.PI * 2.0);
                    float ring = 1.4f + (float)_rng.NextDouble() * 1.6f;
                    Vector3 spot = new Vector3(
                        threat.Position.X + (float)Math.Cos(angle) * ring,
                        threat.Position.Y + (float)Math.Sin(angle) * ring,
                        threat.Position.Z);
                    ped.Task.GoTo(spot, 12000);
                    MarkTasked(ped);
                    record.LastReactTick = now;
                    record.LastTaskTick = now;
                    Stats.Gawkers++;
                    Stats.ReactionsTotal++;
                    return true;
                }
            }

            // --- Flee ---------------------------------------------------------------------
            float fleeP = PedArchetypeInfo.FleeBase(arch) * Norm(_settings.FleeChance, 0.50f) * _settings.ReactionChance;
            if (threat.Type == ThreatType.Injury) fleeP *= 0.1f;   // nobody flees a medical scene
            if (threat.Type == ThreatType.Accident) fleeP *= 0.6f;
            if (Helpers.Roll(Math.Min(fleeP, 1f), _rng))
            {
                ped.Task.FleeFrom(threat.Position, threat.Strength > 0.7f ? 12000 : 8000);
                MarkTasked(ped);
                record.LastReactTick = now;
                record.LastTaskTick = now;
                Stats.Fled++;
                Stats.ReactionsTotal++;
                return true;
            }

            // --- Call the police ------------------------------------------------------------
            float copsP = PedArchetypeInfo.CopsBase(arch) * Norm(_settings.CopsCallChance, 0.22f) * _settings.ReactionChance;
            if (threat.Type == ThreatType.Accident) copsP *= 0.7f;
            if (threat.Type == ThreatType.Injury) copsP *= 0.5f;
            if (threat.Type == ThreatType.Fire) copsP *= 1.2f;
            if (serious) copsP *= 1.3f;
            if (now - record.LastCopsCallTick > 45000 && Helpers.Roll(Math.Min(copsP, 1f), _rng))
            {
                ped.Task.UseMobilePhone(15000);
                MarkTasked(ped);
                record.LastReactTick = now;
                record.LastCopsCallTick = now;
                record.LastTaskTick = now;
                Stats.CopsCalls++;
                Stats.ReactionsTotal++;
                return true;
            }

            // --- Record on phone --------------------------------------------------------------
            float recordP = PedArchetypeInfo.RecordBase(arch) * Norm(_settings.RecordChance, 0.25f) * _settings.ReactionChance;
            if (now - record.LastRecordTick > 18000 && Helpers.Roll(Math.Min(recordP, 1f), _rng))
            {
                ped.Task.UseMobilePhone(12000);
                try { ped.Task.LookAt(threat.Position, 10000); } catch { /* look-at is secondary */ }
                MarkTasked(ped);
                record.LastReactTick = now;
                record.LastRecordTick = now;
                record.LastTaskTick = now;
                Stats.Records++;
                Stats.ReactionsTotal++;
                return true;
            }

            // --- Freeze / duck (nervous shimmer, nothing dramatic) ---------------------------
            if (emergency && arch != PedArchetype.Brave && Helpers.Roll(0.25f * _settings.ReactionChance, _rng))
            {
                ped.Task.Cower(5000);
                MarkTasked(ped);
                record.LastReactTick = now;
                record.LastTaskTick = now;
                Stats.ReactionsTotal++;
                return true;
            }

            return false;
        }

        private void RunAmbient(Ped[] nearby, Ped player, Vector3 playerPos, int now)
        {
            if (nearby == null) return;

            // Gather idle, safe candidates.
            var candidates = new List<Ped>(16);
            foreach (Ped ped in nearby)
            {
                if (candidates.Count >= 12) break;
                if (!Guard.IsSafeToAffectPed(ped, player)) continue;
                if (ped.IsInVehicle() || ped.IsOnBike) continue;
                if (!ped.IsIdle) continue;
                PedRecord record = GetRecord(ped, now);
                if (now - record.LastTaskTick < 15000) continue;
                if (now - record.LastAmbientTick < 120000) continue;
                if (_threats.TryGetNearest(ped.Position, 25f, out Threat _)) continue; // involved in something
                candidates.Add(ped);
            }

            if (candidates.Count == 0) return;

            Districts.DistrictProfile profile = _settings.DistrictsEnabled
                ? Districts.DistrictInfo.GetProfile(playerPos)
                : Districts.DistrictProfile.Standard;
            bool night = Districts.DistrictInfo.IsNight();
            bool badWeather = Districts.DistrictInfo.IsBadWeather();

            float baseChance = _settings.AmbientChance;
            if (night) baseChance *= 0.75f;
            if (badWeather) baseChance *= 0.30f;
            if (profile == Districts.DistrictProfile.Nightlife && night) baseChance *= 1.4f;

            int assigned = 0;
            var used = new HashSet<Ped>();

            // --- Pair up two nearby idlers for a short chat (most natural ambient) ---
            for (int i = 0; i < candidates.Count && assigned < _settings.MaxAmbientPerScan; ++i)
            {
                Ped a = candidates[i];
                if (used.Contains(a)) continue;

                for (int j = i + 1; j < candidates.Count; ++j)
                {
                    Ped b = candidates[j];
                    if (used.Contains(b)) continue;
                    float dist = a.Position.DistanceTo(b.Position);
                    if (dist > 1.6f) continue;

                    if (Helpers.Roll(baseChance, _rng))
                    {
                        try
                        {
                            a.Task.ChatTo(b);
                            // ChatTo only assigns one side; make it mutual.
                            b.Task.ChatTo(a);
                            used.Add(a);
                            used.Add(b);
                            PedRecord ra = GetRecord(a, now);
                            PedRecord rb = GetRecord(b, now);
                            ra.LastAmbientTick = rb.LastAmbientTick = now;
                            ra.LastTaskTick = rb.LastTaskTick = now;
                            MarkTasked(a);
                            MarkTasked(b);
                            Stats.AmbienceAssigned += 2;
                            assigned += 2;
                        }
                        catch { /* ambient is best effort */ }
                        break;
                    }
                }
            }

            // --- Solo behaviours: phone, loiter scenarios ---------------------------------
            foreach (Ped ped in candidates)
            {
                if (assigned >= _settings.MaxAmbientPerScan) break;
                if (used.Contains(ped)) continue;
                if (!Helpers.Roll(baseChance * 0.9f, _rng)) continue;

                PedRecord record = GetRecord(ped, now);
                try
                {
                    if (Helpers.Roll(_settings.PhoneUseChance, _rng))
                    {
                        ped.Task.UseMobilePhone(20000);
                    }
                    else
                    {
                        ped.Task.StartScenario(PickRoutineScenario(), ped.Heading);
                    }
                    record.LastAmbientTick = now;
                    record.LastTaskTick = now;
                    MarkTasked(ped);
                    Stats.AmbienceAssigned++;
                    assigned++;
                }
                catch { /* ambient is best effort */ }
            }
        }

        /// <summary>
        /// Pedestrians panic at a wanted player. Wanted 1 star = cowering and edging away;
        /// 2+ stars = sprinting for cover. Per-ped cooldown keeps it from looking robotic.
        /// </summary>
        private void DetectWantedFear(Ped player, Vector3 playerPos, int now)
        {
            if (!_settings.WantedFear) return;
            int wanted = 0;
            try { wanted = Game.Player.WantedLevel; } catch { return; }
            if (wanted < _settings.WantedFearMinLevel) return;

            Ped[] nearby = null;
            try { nearby = World.GetNearbyPeds(playerPos, _settings.WantedFearRadius); }
            catch { return; }
            if (nearby == null) return;

            int panicked = 0;
            foreach (Ped ped in nearby)
            {
                if (panicked >= 4) break;
                if (!Guard.IsSafeToAffectPed(ped, player)) continue;
                if (ped.IsInVehicle() || ped.IsOnBike) continue;
                PedRecord record = GetRecord(ped, now);
                if (now - record.LastWantedFearTick < 15000) continue;
                if (!Helpers.Roll(_settings.WantedFearChance, _rng)) continue;

                try
                {
                    if (wanted <= 1)
                    {
                        ped.Task.Cower(4500);
                    }
                    else
                    {
                        ped.Task.FleeFrom(playerPos, 8000);
                    }
                    record.LastWantedFearTick = now;
                    record.LastTaskTick = now;
                    MarkTasked(ped);
                    Stats.WantedPanics++;
                    panicked++;
                }
                catch { /* fear is best effort */ }
            }
        }

        /// <summary>
        /// A car blowing past close to a standing ped: flinch. If it was really fast,
        /// report a fleeting "dangerous driving" signal so others flinch too.
        /// </summary>
        private void DetectNearMiss(Ped player, Vector3 playerPos, int now)
        {
            if (!_settings.NearMiss) return;
            if (!player.IsInVehicle()) return;
            Vehicle vehicle = player.CurrentVehicle;
            if (vehicle == null || !vehicle.Exists()) return;
            float speed = 0f;
            try { speed = vehicle.Speed; } catch { return; }
            if (speed < _settings.NearMissSpeed) return;

            Ped[] nearby = null;
            try { nearby = World.GetNearbyPeds(vehicle.Position, _settings.NearMissRadius + 2f); }
            catch { return; }
            if (nearby == null) return;

            int flinched = 0;
            foreach (Ped ped in nearby)
            {
                if (flinched >= 3) break;
                if (!Guard.IsSafeToAffectPed(ped, player)) continue;
                if (ped.IsInVehicle() || ped.IsOnBike) continue;
                float d = ped.Position.DistanceTo(vehicle.Position);
                if (d > _settings.NearMissRadius) continue;
                PedRecord record = GetRecord(ped, now);
                if (now - record.LastNearMissTick < 10000) continue;
                if (!Helpers.Roll(0.65f, _rng)) continue;

                try
                {
                    ped.Task.Cower(3000);
                    record.LastNearMissTick = now;
                    record.LastTaskTick = now;
                    MarkTasked(ped);
                    Stats.NearMisses++;
                    flinched++;
                }
                catch { /* near-miss is best effort */ }
            }

            // Very fast + deaths-wish: nearby peds "report" it via the threat bus.
            if (_settings.NearMissDangerCall && speed > _settings.NearMissSpeed * 1.45f)
            {
                if (now - _lastDangerReportTick >= 8000)
                {
                    _lastDangerReportTick = now;
                    _threats.Report(ThreatType.DangerousDriving, vehicle.Position, 16f, 0.5f, 6000, vehicle.Handle);
                }
            }
        }

        /// <summary>
        /// Bumping into a standing ped on foot: startled flinch or an annoyed
        /// "watch where you're going" stance.
        /// </summary>
        private void DetectBumps(Ped player, Vector3 playerPos, int now)
        {
            if (!_settings.BumpReactions) return;
            if (player.IsInVehicle()) return;
            float playerSpeed = 0f;
            try { playerSpeed = player.Speed; } catch { }
            if (playerSpeed < 2.2f) return; // standing still: no reaction expected

            Ped[] nearby = null;
            try { nearby = World.GetNearbyPeds(playerPos, 2.0f); }
            catch { return; }
            if (nearby == null) return;

            int bumped = 0;
            foreach (Ped ped in nearby)
            {
                if (bumped >= 2) break;
                if (!Guard.IsSafeToAffectPed(ped, player)) continue;
                if (ped.IsInVehicle() || ped.IsOnBike) continue;
                bool touching = false;
                try { touching = ped.IsTouching(player); } catch { touching = ped.Position.DistanceTo(playerPos) < 1.1f; }
                if (!touching) continue;

                PedRecord record = GetRecord(ped, now);
                if (now - record.LastBumpTick < 20000) continue;
                record.LastBumpTick = now;

                float roll = (float)_rng.NextDouble();
                try
                {
                    if (roll < 0.45f)
                    {
                        ped.Task.Cower(2500);
                    }
                    else if (roll < 0.75f)
                    {
                        ped.Task.StartScenario("WORLD_HUMAN_STAND_IMPATIENT", ped.Heading);
                    }
                    else
                    {
                        ped.Task.FleeFrom(playerPos, 3000);
                    }
                    record.LastTaskTick = now;
                    MarkTasked(ped);
                    Stats.Bumps++;
                    bumped++;
                }
                catch { /* bump is best effort */ }
            }
        }

        /// <summary>
        /// Time-of-day weighted pick of ambient solo scenarios. Morning rush
        /// favors clipboards, lunch hours coffee, evenings smokes, nights drinks;
        /// nightlife districts stay louder. Falls back to the original list.
        /// </summary>
        private string PickRoutineScenario()
        {
            if (!_settings.RoutinesEnabled)
            {
                return AmbientScenarios[_rng.Next(AmbientScenarios.Length)];
            }

            int hour = Districts.DistrictInfo.CurrentHour();
            bool night = Districts.DistrictInfo.IsNight();
            bool nightlife = false;
            try
            {
                if (_settings.DistrictsEnabled)
                {
                    nightlife = Districts.DistrictInfo.GetProfile(Game.Player.Character.Position)
                        == Districts.DistrictProfile.Nightlife;
                }
            }
            catch { nightlife = false; }

            // (scenario, weight) tuples; weights are relative.
            var table = new List<KeyValuePair<string, int>>();
            if (hour >= 7 && hour <= 10)
            {
                table.Add(new KeyValuePair<string, int>("WORLD_HUMAN_CLIPBOARD", 3));
                table.Add(new KeyValuePair<string, int>("WORLD_HUMAN_STAND_IMPATIENT", 2));
                table.Add(new KeyValuePair<string, int>("WORLD_HUMAN_STAND_MOBILE", 2));
                table.Add(new KeyValuePair<string, int>("WORLD_HUMAN_LEANING", 1));
            }
            else if (hour >= 11 && hour <= 14)
            {
                table.Add(new KeyValuePair<string, int>("WORLD_HUMAN_AA_COFFEE", 3));
                table.Add(new KeyValuePair<string, int>("WORLD_HUMAN_STAND_MOBILE", 2));
                table.Add(new KeyValuePair<string, int>("WORLD_HUMAN_CLIPBOARD", 2));
                table.Add(new KeyValuePair<string, int>("WORLD_HUMAN_LEANING", 2));
                table.Add(new KeyValuePair<string, int>("WORLD_HUMAN_DRINKING", 1));
            }
            else if (hour >= 17 && hour <= 21)
            {
                table.Add(new KeyValuePair<string, int>("WORLD_HUMAN_SMOKING", 2));
                table.Add(new KeyValuePair<string, int>("WORLD_HUMAN_DRINKING", 2));
                table.Add(new KeyValuePair<string, int>("WORLD_HUMAN_AA_COFFEE", 1));
                table.Add(new KeyValuePair<string, int>("WORLD_HUMAN_LEANING", 2));
                table.Add(new KeyValuePair<string, int>("WORLD_HUMAN_STAND_MOBILE", 2));
            }
            else if (night)
            {
                table.Add(new KeyValuePair<string, int>("WORLD_HUMAN_DRINKING", nightlife ? 4 : 2));
                table.Add(new KeyValuePair<string, int>("WORLD_HUMAN_SMOKING", 2));
                table.Add(new KeyValuePair<string, int>("WORLD_HUMAN_LEANING", 1));
                if (nightlife)
                {
                    table.Add(new KeyValuePair<string, int>("WORLD_HUMAN_MUSICIAN", 1));
                    table.Add(new KeyValuePair<string, int>("WORLD_HUMAN_DRINKING", 2));
                }
            }
            else
            {
                table.Add(new KeyValuePair<string, int>("WORLD_HUMAN_SMOKING", 1));
                table.Add(new KeyValuePair<string, int>("WORLD_HUMAN_STAND_MOBILE", 2));
                table.Add(new KeyValuePair<string, int>("WORLD_HUMAN_LEANING", 2));
                table.Add(new KeyValuePair<string, int>("WORLD_HUMAN_AA_COFFEE", 1));
                table.Add(new KeyValuePair<string, int>("WORLD_HUMAN_STAND_IMPATIENT", 1));
            }

            int total = 0;
            foreach (var entry in table) total += entry.Value;
            int pick = _rng.Next(total);
            int acc = 0;
            foreach (var entry in table)
            {
                acc += entry.Value;
                if (pick < acc) return entry.Key;
            }
            return AmbientScenarios[_rng.Next(AmbientScenarios.Length)];
        }

        private void MarkTasked(Ped ped)
        {
            _taskedGamePeds.Add(ped.Handle);
            if (_taskedGamePeds.Count > 48) _taskedGamePeds.RemoveAt(0);
        }

        /// <summary>Normalize a settings value against its shipped default (1.0 = default behaviour).</summary>
        private static float Norm(float value, float defaultValue)
        {
            if (defaultValue <= 0f) return value <= 0f ? 0f : 2f;
            return Helpers.Clamp(value / defaultValue, 0f, 2.5f);
        }
    }
}
