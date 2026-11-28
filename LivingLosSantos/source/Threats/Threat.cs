using System;
using System.Collections.Generic;
using GTA;
using GTA.Math;

namespace LivingLosSantos.Threats
{
    public enum ThreatType : byte
    {
        Gunfire = 0,
        Explosion = 1,
        Fire = 2,
        Accident = 3,
        Fight = 4,
        DangerousDriving = 5,
        Injury = 6,
    }

    /// <summary>
    /// A short-lived "something is worth reacting to" signal shared between the
    /// pedestrian and traffic systems.
    /// </summary>
    internal struct Threat
    {
        public ThreatType Type;
        public Vector3 Position;
        public float Radius;
        /// <summary>0..1 subjective intensity; scales reaction distances and timers.</summary>
        public float Strength;
        /// <summary>Game.GameTime milliseconds at which the threat expires.</summary>
        public int ExpiresAt;
        /// <summary>Handle of the entity that caused the threat, or -1.</summary>
        public int SourceHandle;
    }

    /// <summary>
    /// Central registry of active threats. Threats are reported by the traffic
    /// system (crashes), by player/ped weapon detection and by events, and are
    /// consumed by pedestrian reactions.
    /// </summary>
    internal sealed class ThreatBus
    {
        private readonly List<Threat> _threats = new List<Threat>(16);
        private const int MaxThreats = 32;

        public int Count => _threats.Count;

        public void Report(ThreatType type, Vector3 position, float radius, float strength, int durationMs, int sourceHandle = -1)
        {
            int now = Game.GameTime;

            // Merge: refresh an existing similar threat instead of stacking duplicates.
            for (int i = 0; i < _threats.Count; ++i)
            {
                Threat existing = _threats[i];
                if (existing.Type == type && existing.Position.DistanceTo(position) < 6f)
                {
                    _threats[i] = new Threat
                    {
                        Type = type,
                        Position = (existing.Position + position) / 2f,
                        Radius = Math.Max(existing.Radius, radius),
                        Strength = Math.Max(existing.Strength, strength),
                        ExpiresAt = now + durationMs,
                        SourceHandle = sourceHandle,
                    };
                    return;
                }
            }

            if (_threats.Count >= MaxThreats)
            {
                // Drop the weakest/oldest entry to make room.
                int index = 0;
                for (int i = 1; i < _threats.Count; ++i)
                {
                    if (_threats[i].ExpiresAt < _threats[index].ExpiresAt) index = i;
                }
                _threats.RemoveAt(index);
            }

            _threats.Add(new Threat
            {
                Type = type,
                Position = position,
                Radius = radius,
                Strength = Util.Helpers.Clamp(strength, 0.05f, 1.0f),
                ExpiresAt = now + durationMs,
                SourceHandle = sourceHandle,
            });
        }

        public void Prune()
        {
            int now = Game.GameTime;
            for (int i = _threats.Count - 1; i >= 0; --i)
            {
                if (_threats[i].ExpiresAt <= now) _threats.RemoveAt(i);
            }
        }

        public bool TryGetNearest(Vector3 position, float maxDistance, out Threat nearest, ThreatType? typeFilter = null)
        {
            float best = maxDistance * maxDistance + 1f;
            int found = -1;
            for (int i = 0; i < _threats.Count; ++i)
            {
                Threat t = _threats[i];
                if (typeFilter.HasValue && t.Type != typeFilter.Value) continue;
                float d2 = t.Position.DistanceToSquared(position);
                float limit = Math.Max(maxDistance, t.Radius);
                if (d2 < limit * limit && d2 < best)
                {
                    best = d2;
                    found = i;
                }
            }

            if (found >= 0)
            {
                nearest = _threats[found];
                return true;
            }

            nearest = default(Threat);
            return false;
        }

        public IEnumerable<Threat> GetNear(Vector3 position, float maxDistance)
        {
            for (int i = 0; i < _threats.Count; ++i)
            {
                Threat t = _threats[i];
                float limit = Math.Max(maxDistance, t.Radius);
                if (t.Position.DistanceToSquared(position) <= limit * limit)
                {
                    yield return t;
                }
            }
        }
    }
}
