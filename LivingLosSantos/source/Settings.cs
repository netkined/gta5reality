using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows.Forms;
using GTA;

namespace LivingLosSantos
{
    /// <summary>
    /// Typed, validated view over the LivingLosSantos.ini file.
    /// Every value is range-checked; out-of-range values are clamped and reported
    /// so a broken config can never push the mod into a dangerous state.
    /// </summary>
    internal sealed class ModSettings
    {
        private ModSettings() { }

        // [General]
        public bool Enabled { get; private set; } = true;
        public bool Debug { get; set; } = false;
        public Keys ToggleKey { get; private set; } = Keys.F8;
        public Keys DebugKey { get; private set; } = Keys.F9;
        public bool PauseDuringMissions { get; private set; } = true;
        public bool DensityEnabled { get; private set; } = false;

        // [Traffic] density multipliers (1.0 = game default)
        public float VehicleDensity { get; private set; } = 1.0f;
        public float RandomVehicleDensity { get; private set; } = 1.0f;
        public float ParkedVehicleDensity { get; private set; } = 1.0f;
        public float PedDensity { get; private set; } = 1.0f;

        // [PedReactions]
        public bool PedsEnabled { get; private set; } = true;
        public float PedRadius { get; private set; } = 45f;
        public int PedScanIntervalMs { get; private set; } = 700;
        public float ReactionChance { get; private set; } = 1.0f;
        public int MaxReactionsPerScan { get; private set; } = 6;
        public float CopsCallChance { get; private set; } = 0.22f;
        public float HelpChance { get; private set; } = 0.30f;
        public float RecordChance { get; private set; } = 0.25f;
        public float FleeChance { get; private set; } = 0.5f;
        public bool AmbientEnabled { get; private set; } = true;
        public int AmbientIntervalMs { get; private set; } = 4500;
        public float AmbientChance { get; private set; } = 0.35f;
        public int MaxAmbientPerScan { get; private set; } = 2;
        public float PhoneUseChance { get; private set; } = 0.4f;

        // [Traffic]
        public bool TrafficEnabled { get; private set; } = true;
        public float TrafficRadius { get; private set; } = 70f;
        public int TrafficScanIntervalMs { get; private set; } = 750;
        public float Aggressiveness { get; private set; } = 1.0f;
        public float AggressiveChance { get; private set; } = 0.12f;
        public bool EnableHorn { get; private set; } = true;
        public bool SirenYield { get; private set; } = true;
        public bool AccidentReaction { get; private set; } = true;
        public int DriverCooldownMs { get; private set; } = 20000;

        // [PedLife] — extra "the city is alive" behaviours for pedestrians
        public bool PedLifeEnabled { get; private set; } = true;
        public bool WantedFear { get; private set; } = true;
        public float WantedFearRadius { get; private set; } = 35f;
        public int WantedFearMinLevel { get; private set; } = 1;
        public float WantedFearChance { get; private set; } = 0.6f;
        public bool NearMiss { get; private set; } = true;
        public float NearMissSpeed { get; private set; } = 14f;
        public float NearMissRadius { get; private set; } = 2.4f;
        public bool NearMissDangerCall { get; private set; } = true;
        public bool BumpReactions { get; private set; } = true;
        public bool GawkersEnabled { get; private set; } = true;
        public float GawkerChance { get; private set; } = 0.35f;
        public float GawkerRadius { get; private set; } = 25f;
        public bool RoutinesEnabled { get; private set; } = true;

        // [RandomEvents]
        public bool EventsEnabled { get; private set; } = true;
        public float EventFrequencyMinutes { get; private set; } = 7f;
        public int MaxConcurrentEvents { get; private set; } = 2;
        public float SpawnDistanceMin { get; private set; } = 55f;
        public float SpawnDistanceMax { get; private set; } = 110f;
        public float EventDurationSeconds { get; private set; } = 45f;
        public bool EnableArguments { get; private set; } = true;
        public bool EnableMinorAccidents { get; private set; } = true;
        public bool EnableBreakdowns { get; private set; } = true;
        public bool EnableInjuredPedestrians { get; private set; } = true;
        public bool EnableDriverConflicts { get; private set; } = true;
        public bool EnableMusician { get; private set; } = true;
        public bool EnableDogWalk { get; private set; } = true;
        public bool EnableCornerDeal { get; private set; } = true;
        public float ChanceArguments { get; private set; } = 0.30f;
        public float ChanceMinorAccidents { get; private set; } = 0.20f;
        public float ChanceBreakdowns { get; private set; } = 0.25f;
        public float ChanceInjured { get; private set; } = 0.10f;
        public float ChanceConflicts { get; private set; } = 0.15f;
        public float ChanceMusician { get; private set; } = 0.18f;
        public float ChanceDogWalk { get; private set; } = 0.12f;
        public float ChanceCornerDeal { get; private set; } = 0.15f;

        // [Limits]
        public int MaxSpawnedPeds { get; private set; } = 8;
        public int MaxSpawnedVehicles { get; private set; } = 4;

        // [Districts]
        public bool DistrictsEnabled { get; private set; } = true;

        /// <summary>Live on/off switch bound to the toggle key.</summary>
        public void ToggleEnabled()
        {
            Enabled = !Enabled;
        }

        /// <summary>Human-readable configuration problems found during load (for the log).</summary>
        public List<string> Warnings { get; } = new List<string>();

        public static ModSettings Load()
        {
            string path = ModLog.GetIniPath();
            var ini = ScriptSettings.Load(path);
            var s = new ModSettings();

            s.Enabled = s.GetBool(ini, "General", "Enabled", true);
            s.Debug = s.GetBool(ini, "General", "Debug", false);
            s.ToggleKey = s.GetKey(ini, "General", "ToggleKey", Keys.F8);
            s.DebugKey = s.GetKey(ini, "General", "DebugKey", Keys.F9);
            s.PauseDuringMissions = s.GetBool(ini, "General", "PauseDuringMissions", true);
            s.DensityEnabled = s.GetBool(ini, "General", "DensityEnabled", false);

            s.VehicleDensity = s.GetFloat(ini, "Density", "VehicleDensity", 1.0f, 0.0f, 2.0f);
            s.RandomVehicleDensity = s.GetFloat(ini, "Density", "RandomVehicleDensity", 1.0f, 0.0f, 2.0f);
            s.ParkedVehicleDensity = s.GetFloat(ini, "Density", "ParkedVehicleDensity", 1.0f, 0.0f, 2.0f);
            s.PedDensity = s.GetFloat(ini, "Density", "PedDensity", 1.0f, 0.0f, 2.0f);

            s.PedsEnabled = s.GetBool(ini, "PedReactions", "Enable", true);
            s.PedRadius = s.GetFloat(ini, "PedReactions", "Radius", 45f, 10f, 120f);
            s.PedScanIntervalMs = s.GetInt(ini, "PedReactions", "ScanIntervalMs", 700, 250, 5000);
            s.ReactionChance = s.GetFloat(ini, "PedReactions", "ReactionChance", 1.0f, 0.0f, 3.0f);
            s.MaxReactionsPerScan = s.GetInt(ini, "PedReactions", "MaxReactionsPerScan", 6, 1, 24);
            s.CopsCallChance = s.GetFloat(ini, "PedReactions", "CopsCallChance", 0.22f, 0.0f, 1.0f);
            s.HelpChance = s.GetFloat(ini, "PedReactions", "HelpChance", 0.30f, 0.0f, 1.0f);
            s.RecordChance = s.GetFloat(ini, "PedReactions", "RecordChance", 0.25f, 0.0f, 1.0f);
            s.FleeChance = s.GetFloat(ini, "PedReactions", "FleeChance", 0.5f, 0.0f, 1.0f);
            s.AmbientEnabled = s.GetBool(ini, "PedReactions", "AmbientEnabled", true);
            s.AmbientIntervalMs = s.GetInt(ini, "PedReactions", "AmbientIntervalMs", 4500, 1000, 30000);
            s.AmbientChance = s.GetFloat(ini, "PedReactions", "AmbientChance", 0.35f, 0.0f, 1.0f);
            s.MaxAmbientPerScan = s.GetInt(ini, "PedReactions", "MaxAmbientPerScan", 2, 1, 8);
            s.PhoneUseChance = s.GetFloat(ini, "PedReactions", "PhoneUseChance", 0.4f, 0.0f, 1.0f);

            s.PedLifeEnabled = s.GetBool(ini, "PedLife", "Enable", true);
            s.WantedFear = s.GetBool(ini, "PedLife", "WantedFear", true);
            s.WantedFearRadius = s.GetFloat(ini, "PedLife", "WantedFearRadius", 35f, 10f, 80f);
            s.WantedFearMinLevel = s.GetInt(ini, "PedLife", "WantedFearMinLevel", 1, 1, 4);
            s.WantedFearChance = s.GetFloat(ini, "PedLife", "WantedFearChance", 0.6f, 0.0f, 1.0f);
            s.NearMiss = s.GetBool(ini, "PedLife", "NearMiss", true);
            s.NearMissSpeed = s.GetFloat(ini, "PedLife", "NearMissSpeed", 14f, 8f, 40f);
            s.NearMissRadius = s.GetFloat(ini, "PedLife", "NearMissRadius", 2.4f, 1f, 6f);
            s.NearMissDangerCall = s.GetBool(ini, "PedLife", "NearMissDangerCall", true);
            s.BumpReactions = s.GetBool(ini, "PedLife", "BumpReactions", true);
            s.GawkersEnabled = s.GetBool(ini, "PedLife", "GawkersEnabled", true);
            s.GawkerChance = s.GetFloat(ini, "PedLife", "GawkerChance", 0.35f, 0.0f, 1.0f);
            s.GawkerRadius = s.GetFloat(ini, "PedLife", "GawkerRadius", 25f, 5f, 60f);
            s.RoutinesEnabled = s.GetBool(ini, "PedLife", "RoutinesEnabled", true);

            s.TrafficEnabled = s.GetBool(ini, "Traffic", "Enable", true);
            s.TrafficRadius = s.GetFloat(ini, "Traffic", "Radius", 70f, 15f, 150f);
            s.TrafficScanIntervalMs = s.GetInt(ini, "Traffic", "ScanIntervalMs", 750, 250, 5000);
            s.Aggressiveness = s.GetFloat(ini, "Traffic", "Aggressiveness", 1.0f, 0.0f, 3.0f);
            s.AggressiveChance = s.GetFloat(ini, "Traffic", "AggressiveChance", 0.12f, 0.0f, 0.8f);
            s.EnableHorn = s.GetBool(ini, "Traffic", "EnableHorn", true);
            s.SirenYield = s.GetBool(ini, "Traffic", "SirenYield", true);
            s.AccidentReaction = s.GetBool(ini, "Traffic", "AccidentReaction", true);
            s.DriverCooldownMs = s.GetInt(ini, "Traffic", "DriverCooldownMs", 20000, 2000, 120000);

            s.EventsEnabled = s.GetBool(ini, "RandomEvents", "Enable", true);
            s.EventFrequencyMinutes = s.GetFloat(ini, "RandomEvents", "EventFrequencyMinutes", 7f, 1f, 60f);
            s.MaxConcurrentEvents = s.GetInt(ini, "RandomEvents", "MaxConcurrentEvents", 2, 0, 5);
            s.SpawnDistanceMin = s.GetFloat(ini, "RandomEvents", "SpawnDistanceMin", 55f, 25f, 200f);
            s.SpawnDistanceMax = s.GetFloat(ini, "RandomEvents", "SpawnDistanceMax", 110f, 25f, 250f);
            s.EventDurationSeconds = s.GetFloat(ini, "RandomEvents", "EventDurationSeconds", 45f, 10f, 180f);
            s.EnableArguments = s.GetBool(ini, "RandomEvents", "EnableArguments", true);
            s.EnableMinorAccidents = s.GetBool(ini, "RandomEvents", "EnableMinorAccidents", true);
            s.EnableBreakdowns = s.GetBool(ini, "RandomEvents", "EnableBreakdowns", true);
            s.EnableInjuredPedestrians = s.GetBool(ini, "RandomEvents", "EnableInjuredPedestrians", true);
            s.EnableDriverConflicts = s.GetBool(ini, "RandomEvents", "EnableDriverConflicts", true);
            s.EnableMusician = s.GetBool(ini, "RandomEvents", "EnableMusician", true);
            s.EnableDogWalk = s.GetBool(ini, "RandomEvents", "EnableDogWalk", true);
            s.EnableCornerDeal = s.GetBool(ini, "RandomEvents", "EnableCornerDeal", true);
            s.ChanceArguments = s.GetFloat(ini, "RandomEvents", "ChanceArguments", 0.30f, 0.0f, 1.0f);
            s.ChanceMinorAccidents = s.GetFloat(ini, "RandomEvents", "ChanceMinorAccidents", 0.20f, 0.0f, 1.0f);
            s.ChanceBreakdowns = s.GetFloat(ini, "RandomEvents", "ChanceBreakdowns", 0.25f, 0.0f, 1.0f);
            s.ChanceInjured = s.GetFloat(ini, "RandomEvents", "ChanceInjured", 0.10f, 0.0f, 1.0f);
            s.ChanceConflicts = s.GetFloat(ini, "RandomEvents", "ChanceConflicts", 0.15f, 0.0f, 1.0f);
            s.ChanceMusician = s.GetFloat(ini, "RandomEvents", "ChanceMusician", 0.18f, 0.0f, 1.0f);
            s.ChanceDogWalk = s.GetFloat(ini, "RandomEvents", "ChanceDogWalk", 0.12f, 0.0f, 1.0f);
            s.ChanceCornerDeal = s.GetFloat(ini, "RandomEvents", "ChanceCornerDeal", 0.15f, 0.0f, 1.0f);

            s.MaxSpawnedPeds = s.GetInt(ini, "Limits", "MaxSpawnedPeds", 8, 0, 32);
            s.MaxSpawnedVehicles = s.GetInt(ini, "Limits", "MaxSpawnedVehicles", 4, 0, 16);
            s.DistrictsEnabled = s.GetBool(ini, "Districts", "Enable", true);

            if (s.SpawnDistanceMax < s.SpawnDistanceMin)
            {
                s.Warnings.Add("RandomEvents.SpawnDistanceMax < SpawnDistanceMin; swapped them.");
                float t = s.SpawnDistanceMin;
                s.SpawnDistanceMin = s.SpawnDistanceMax;
                s.SpawnDistanceMax = t;
            }

            float weightSum = s.ChanceArguments + s.ChanceMinorAccidents + s.ChanceBreakdowns
                + s.ChanceInjured + s.ChanceConflicts
                + (s.EnableMusician ? s.ChanceMusician : 0f)
                + (s.EnableDogWalk ? s.ChanceDogWalk : 0f)
                + (s.EnableCornerDeal ? s.ChanceCornerDeal : 0f);
            if (weightSum <= 0f)
            {
                s.Warnings.Add("All RandomEvents.Chance* weights are zero; random events will never spawn.");
            }

            return s;
        }

        private bool GetBool(ScriptSettings ini, string section, string name, bool fallback)
        {
            string raw = GetRaw(ini, section, name);
            if (raw == null) return fallback;
            if (bool.TryParse(raw, out bool value)) return value;
            // Tolerate Russian yes/no style too.
            string lower = raw.Trim().ToLowerInvariant();
            if (lower == "1" || lower == "yes" || lower == "on" || lower == "true" || lower == "да" || lower == "вкл") return true;
            if (lower == "0" || lower == "no" || lower == "off" || lower == "false" || lower == "нет" || lower == "выкл") return false;
            Warnings.Add($"[{section}] {name}: cannot parse '{raw}' as bool; using {fallback}.");
            return fallback;
        }

        private float GetFloat(ScriptSettings ini, string section, string name, float fallback, float min, float max)
        {
            string raw = GetRaw(ini, section, name);
            float value = fallback;
            if (raw != null)
            {
                if (!float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
                {
                    Warnings.Add($"[{section}] {name}: cannot parse '{raw}' as a number; using {fallback}.");
                    value = fallback;
                }
            }
            float clamped = Util.Helpers.Clamp(value, min, max);
            if (Math.Abs(clamped - value) > 0.0001f)
            {
                Warnings.Add($"[{section}] {name}: value {value.ToString(CultureInfo.InvariantCulture)} is out of range [{min}..{max}]; clamped to {clamped.ToString(CultureInfo.InvariantCulture)}.");
            }
            return clamped;
        }

        private int GetInt(ScriptSettings ini, string section, string name, int fallback, int min, int max)
        {
            string raw = GetRaw(ini, section, name);
            int value = fallback;
            if (raw != null)
            {
                if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
                {
                    Warnings.Add($"[{section}] {name}: cannot parse '{raw}' as an integer; using {fallback}.");
                    value = fallback;
                }
            }
            int clamped = Util.Helpers.Clamp(value, min, max);
            if (clamped != value)
            {
                Warnings.Add($"[{section}] {name}: value {value} is out of range [{min}..{max}]; clamped to {clamped}.");
            }
            return clamped;
        }

        private Keys GetKey(ScriptSettings ini, string section, string name, Keys fallback)
        {
            string raw = GetRaw(ini, section, name);
            if (raw == null) return fallback;
            if (Enum.TryParse(raw.Trim(), true, out Keys key))
            {
                if (key == Keys.None)
                {
                    Warnings.Add($"[{section}] {name}: 'None' is not a useful hotkey; using {fallback}.");
                    return fallback;
                }
                return key;
            }
            Warnings.Add($"[{section}] {name}: cannot parse '{raw}' as a key name (e.g. F8); using {fallback}.");
            return fallback;
        }

        private static string GetRaw(ScriptSettings ini, string section, string name)
        {
            // ScriptSettings has no direct "exists" check; ask for the value with a sentinel default.
            const string sentinel = "\u0001__LLS_MISSING__\u0001";
            string value = ini.GetValue(section, name, sentinel);
            if (value == sentinel) return null;
            return value;
        }
    }

    /// <summary>
    /// Minimal, crash-proof file logger. Disabled unless Debug is on, except for errors which are always recorded.
    /// </summary>
    internal static class ModLog
    {
        private static string _path;

        public static string GetIniPath() => Path.ChangeExtension(GetScriptFilename(), ".ini");
        public static string GetLogPath() => Path.ChangeExtension(GetScriptFilename(), ".log");

        private static string GetScriptFilename()
        {
            // The filename of the assembly that hosts this script.
            var location = typeof(ModLog).Assembly.Location;
            return string.IsNullOrEmpty(location) ? "LivingLosSantos.dll" : location;
        }

        public static void Info(string message) => Write("INFO", message, requireDebug: true);
        public static void Warn(string message) => Write("WARN", message, requireDebug: false);
        public static void Error(string message, Exception ex = null)
        {
            Write("ERROR", ex == null ? message : message + " :: " + ex, requireDebug: false);
        }

        private static void Write(string level, string message, bool requireDebug)
        {
            try
            {
                if (requireDebug && !(ModLogContext.DebugEnabled)) return;
                if (_path == null) _path = GetLogPath();
                string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
                    + " [" + level + "] " + message + Environment.NewLine;
                File.AppendAllText(_path, line);
            }
            catch
            {
                // Logging must never take the script down.
            }
        }
    }

    /// <summary>Set once from the script entry point so ModLog knows whether debug is on.</summary>
    internal static class ModLogContext
    {
        public static bool DebugEnabled;
    }
}
