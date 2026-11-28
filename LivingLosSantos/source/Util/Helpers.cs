using System;

namespace LivingLosSantos.Util
{
    /// <summary>
    /// Small shared helpers: math, hashing and rolling dice.
    /// </summary>
    internal static class Helpers
    {
        /// <summary>Wraps an angle difference into the [-180, 180) range.</summary>
        public static float AngleDiffDeg(float a, float b)
        {
            float diff = a - b;
            while (diff > 180f) diff -= 360f;
            while (diff < -180f) diff += 360f;
            return diff;
        }

        public static float Clamp(float value, float min, float max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        public static int Clamp(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        /// <summary>
        /// Stable 32-bit hash (FNV-1a style) used to derive per-entity
        /// persistent properties (e.g. the hidden driver temperament).
        /// </summary>
        public static uint StableHash(int handle, uint salt)
        {
            unchecked
            {
                uint hash = 2166136261u ^ salt;
                uint value = (uint)handle;
                for (int i = 0; i < 4; ++i)
                {
                    hash *= 16777619u;
                    hash ^= value & 0xFF;
                    value >>= 8;
                }
                return hash;
            }
        }

        /// <summary>Deterministic pseudo-random in [0, 1) for a 0..100 roll.</summary>
        public static float Roll01(uint hash)
        {
            return (hash % 100000u) / 100000f;
        }

        public static bool Roll(float probability, Random rng)
        {
            return probability > 0f && rng.NextDouble() < probability;
        }
    }
}
