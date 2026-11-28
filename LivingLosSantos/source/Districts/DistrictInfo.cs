using System;
using System.Collections.Generic;
using GTA;
using GTA.Math;

namespace LivingLosSantos.Districts
{
    internal enum DistrictProfile : byte
    {
        Standard = 0,
        Wealthy = 1,
        Industrial = 2,
        Nightlife = 3,
    }

    /// <summary>
    /// Maps GTA V minimap zones onto coarse district profiles used to tune
    /// behaviour (more caution at night, more reckless drivers downtown, ...).
    /// Unknown zones fall back to <see cref="DistrictProfile.Standard"/>.
    /// </summary>
    internal static class DistrictInfo
    {
        private static readonly HashSet<string> WealthyZones = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "ROCKFORD_HILLS",
            "VINEWOOD_HILLS",
            "WEST_VINEWOOD",
            "RICHMAN",
            "RICHMAN_GLEN",
            "WIND_TOWER",
            "HILLSIDE_AVE",
        };

        private static readonly HashSet<string> IndustrialZones = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "LA_PUERTA",
            "ELYSIAN_ISLAND",
            "LSIA",
            "DOCKS",
            "TERMINAL",
            "MURIETTA_HEIGHTS",
            "EAST_VINEWOOD",
        };

        private static readonly HashSet<string> NightlifeZones = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "VESPUCCI",
            "DEL_PERRO",
            "DOWNTOWN",
            "HAWICK",
            "MISSION_ROW",
            "LEGION_SQUARE",
        };

        /// <summary>Current game hour (0-23); errors degrade to noon.</summary>
        public static int CurrentHour()
        {
            try
            {
                return World.CurrentTimeOfDay.Hours;
            }
            catch
            {
                return 12;
            }
        }

        public static bool IsNight()
        {
            int h = CurrentHour();
            return h >= 22 || h < 6;
        }

        public static bool IsBadWeather()
        {
            try
            {
                Weather weather = World.Weather;
                switch (weather)
                {
                    case Weather.Raining:
                    case Weather.ThunderStorm:
                    case Weather.Foggy:
                    case Weather.Smog:
                        return true;
                    default:
                        return false;
                }
            }
            catch
            {
                return false;
            }
        }

        public static DistrictProfile GetProfile(Vector3 position)
        {
            string zone = null;
            try
            {
                zone = World.GetZoneDisplayName(position);
            }
            catch
            {
                // Zone name unavailable — treat as standard.
            }

            if (string.IsNullOrEmpty(zone)) return DistrictProfile.Standard;

            if (WealthyZones.Contains(zone)) return DistrictProfile.Wealthy;
            if (IndustrialZones.Contains(zone)) return DistrictProfile.Industrial;
            if (NightlifeZones.Contains(zone)) return DistrictProfile.Nightlife;
            return DistrictProfile.Standard;
        }

        /// <summary>
        /// Multiplier applied to the chance of a random NPC being an aggressive driver.
        /// &gt;1 means more aggressive traffic here.
        /// </summary>
        public static float AggressionModifier(DistrictProfile profile)
        {
            switch (profile)
            {
                case DistrictProfile.Wealthy: return 0.8f;
                case DistrictProfile.Industrial: return 1.35f;
                case DistrictProfile.Nightlife: return 1.2f;
                default: return 1.0f;
            }
        }

        /// <summary>Multiplier applied to the spawn rate of random ambient events.</summary>
        public static float EventRateModifier(DistrictProfile profile)
        {
            switch (profile)
            {
                case DistrictProfile.Nightlife: return 1.35f;
                case DistrictProfile.Industrial: return 1.1f;
                case DistrictProfile.Wealthy: return 0.8f;
                default: return 1.0f;
            }
        }
    }
}
