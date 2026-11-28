using GTA;

namespace LivingLosSantos.Util
{
    /// <summary>
    /// Single place that decides whether the mod is allowed to touch the game world.
    /// The rules are deliberately conservative: the mod stays out of missions,
    /// cutscenes, loading screens and pause menus, and never interferes with the
    /// player's own gameplay flow.
    /// </summary>
    internal static class Guard
    {
        /// <summary>
        /// True when the game is in a state where world simulation is safe to observe.
        /// Excludes pause, loading screens and cutscenes.
        /// </summary>
        public static bool IsWorldObservable()
        {
            if (Game.IsPaused) return false;
            if (Game.IsLoading) return false;
            if (Game.IsCutsceneActive) return false;
            return true;
        }

        /// <summary>
        /// True when the full behaviour systems may run. When missions are configured
        /// to be respected, story missions also block the systems (the game and the
        /// mission scripts own the world at that point).
        /// </summary>
        public static bool SystemsAllowed(bool pauseDuringMissions)
        {
            if (!IsWorldObservable()) return false;
            if (pauseDuringMissions && Game.IsMissionActive) return false;
            return true;
        }

        /// <summary>
        /// True when spawning a new random event makes sense right now.
        /// </summary>
        public static bool EventSpawnAllowed(bool pauseDuringMissions)
        {
            if (!SystemsAllowed(pauseDuringMissions)) return false;

            // Don't fight the game's own random events.
            if (Game.IsRandomEventActive) return false;

            // The player is being chased: an extra roadblock would be cruel, not lively.
            if (Game.Player != null && Game.Player.WantedLevel > 1) return false;

            return true;
        }

        /// <summary>
        /// Quick sanity check for an entity the systems want to touch.
        /// </summary>
        public static bool IsSafeToAffectPed(Ped ped, Ped playerCharacter)
        {
            if (ped == null || !ped.Exists()) return false;
            if (ped == playerCharacter) return false;
            if (ped.IsDead || !ped.IsAlive) return false;
            if (ped.IsPlayer) return false;

            // Never touch scripted/mission actors or persistent story characters.
            if (ped.IsPersistent) return false;
            if (ped.PopulationType == EntityPopulationType.Mission
                || ped.PopulationType == EntityPopulationType.Replay) return false;

            return true;
        }

        public static bool IsSafeToAffectVehicle(Vehicle vehicle, Vehicle playerVehicle)
        {
            if (vehicle == null || !vehicle.Exists()) return false;
            if (playerVehicle != null && vehicle == playerVehicle) return false;
            if (vehicle.IsPersistent) return false;
            if (vehicle.PopulationType == EntityPopulationType.Mission
                || vehicle.PopulationType == EntityPopulationType.Replay) return false;
            return true;
        }
    }
}
