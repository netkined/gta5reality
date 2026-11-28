using System;
using System.Collections.Generic;
using GTA;

namespace LivingLosSantos.Tracking
{
    internal enum TrackedKind : byte
    {
        Ped = 0,
        Vehicle = 1,
    }

    internal sealed class TrackedEntity
    {
        public int Handle;
        public TrackedKind Kind;
        public string Tag;
        public int SpawnedAt;
        /// <summary>If set, the entity is deleted automatically once this game time (ms) is reached and the entity is far enough.</summary>
        public int DespawnAt = -1;
        /// <summary>If true the tracker removes and deletes the entity itself when it vanishes from the pool.</summary>
        public bool Owned = true;

        public bool Exists()
        {
            if (Handle == 0) return false;
            var entity = Entity.FromHandle(Handle);
            return entity != null && entity.Exists();
        }

        public Entity Resolve()
        {
            if (Handle == 0) return null;
            var entity = Entity.FromHandle(Handle);
            return (entity != null && entity.Exists()) ? entity : null;
        }
    }

    /// <summary>
    /// Keeps handles of everything the mod creates or directly tasks so we can
    /// clean up safely. Game-owned entities (peds the game spawns via normal
    /// population) are never deleted by this tracker; only entities the mod
    /// created are removed on cleanup.
    /// </summary>
    internal sealed class EntityTracker
    {
        private readonly List<TrackedEntity> _items = new List<TrackedEntity>(32);
        private readonly int _maxPeds;
        private readonly int _maxVehicles;

        public EntityTracker(int maxPeds, int maxVehicles)
        {
            _maxPeds = maxPeds;
            _maxVehicles = maxVehicles;
        }

        public int SpawnedPeds
        {
            get
            {
                int count = 0;
                for (int i = 0; i < _items.Count; ++i)
                {
                    if (_items[i].Kind == TrackedKind.Ped && _items[i].Owned) count++;
                }
                return count;
            }
        }

        public int SpawnedVehicles
        {
            get
            {
                int count = 0;
                for (int i = 0; i < _items.Count; ++i)
                {
                    if (_items[i].Kind == TrackedKind.Vehicle && _items[i].Owned) count++;
                }
                return count;
            }
        }

        public bool CanSpawnPed() => SpawnedPeds < _maxPeds;
        public bool CanSpawnVehicle() => SpawnedVehicles < _maxVehicles;

        public bool TryRegisterPed(Ped ped, string tag)
        {
            if (ped == null || !ped.Exists()) return false;
            if (!CanSpawnPed()) return false;
            _items.Add(new TrackedEntity { Handle = ped.Handle, Kind = TrackedKind.Ped, Tag = tag, SpawnedAt = Game.GameTime });
            return true;
        }

        public bool TryRegisterVehicle(Vehicle vehicle, string tag)
        {
            if (vehicle == null || !vehicle.Exists()) return false;
            if (!CanSpawnVehicle()) return false;
            _items.Add(new TrackedEntity { Handle = vehicle.Handle, Kind = TrackedKind.Vehicle, Tag = tag, SpawnedAt = Game.GameTime });
            return true;
        }

        /// <summary>Register an already-spawned entity regardless of caps (used for timed despawns).</summary>
        public void RegisterOwned(Entity entity, TrackedKind kind, string tag, int despawnAt = -1)
        {
            if (entity == null || !entity.Exists()) return;
            _items.Add(new TrackedEntity
            {
                Handle = entity.Handle,
                Kind = kind,
                Tag = tag,
                SpawnedAt = Game.GameTime,
                DespawnAt = despawnAt,
            });
        }

        /// <summary>Mark an already-tracked entity for timed despawn (used for fade-aways).</summary>
        public bool MarkDespawn(int handle, int despawnAt)
        {
            for (int i = 0; i < _items.Count; ++i)
            {
                if (_items[i].Handle == handle)
                {
                    _items[i].DespawnAt = despawnAt;
                    _items[i].Owned = true;
                    return true;
                }
            }
            return false;
        }

        public int ActiveCount => _items.Count;

        public IEnumerable<TrackedEntity> All => _items;

        /// <summary>
        /// Drops entries whose entity no longer exists (game removed it) and handles
        /// timed despawns for entities far from the player.
        /// </summary>
        public void Prune(GTA.Math.Vector3 playerPosition)
        {
            for (int i = _items.Count - 1; i >= 0; --i)
            {
                TrackedEntity item = _items[i];
                Entity entity = item.Resolve();
                if (entity == null)
                {
                    _items.RemoveAt(i);
                    continue;
                }

                if (item.DespawnAt > 0 && Game.GameTime >= item.DespawnAt)
                {
                    float distSq = entity.Position.DistanceToSquared(playerPosition);
                    // Despawn when out of sight or well past the deadline either way.
                    if (distSq > 60f * 60f || Game.GameTime >= item.DespawnAt + 30000)
                    {
                        SafeDelete(entity);
                        _items.RemoveAt(i);
                    }
                }
            }
        }

        /// <summary>Delete every owned (mod-created) entity. Called on script abort.</summary>
        public void DeleteAll()
        {
            for (int i = _items.Count - 1; i >= 0; --i)
            {
                if (!_items[i].Owned) continue;
                Entity entity = _items[i].Resolve();
                if (entity != null) SafeDelete(entity);
            }
            _items.Clear();
        }

        public void Remove(TrackedEntity item)
        {
            _items.Remove(item);
        }

        public static void SafeDelete(Entity entity)
        {
            if (entity == null) return;
            try
            {
                if (!entity.Exists()) return;
                // Vehicles: clear occupants first so we don't delete a driver with passengers' state weirdness.
                Vehicle vehicle = entity as Vehicle;
                if (vehicle != null)
                {
                    foreach (Ped occupant in vehicle.Occupants)
                    {
                        if (occupant != null && occupant.Exists())
                        {
                            try { occupant.Task.ClearAll(); } catch { /* best effort */ }
                        }
                    }
                }
                entity.Delete();
            }
            catch (Exception ex)
            {
                ModLog.Warn("SafeDelete failed for entity: " + ex.Message);
            }
        }
    }
}
