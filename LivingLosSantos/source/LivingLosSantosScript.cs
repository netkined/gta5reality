using System;
using System.Windows.Forms;
using GTA;
using GTA.UI;
using LivingLosSantos.Events;
using LivingLosSantos.Peds;
using LivingLosSantos.Threats;
using LivingLosSantos.Tracking;
using LivingLosSantos.Traffic;
using LivingLosSantos.Util;

namespace LivingLosSantos
{
    /// <summary>
    /// «Живой Лос-Сантос» — living-city script for GTA V (Story Mode).
    ///
    /// Makes Los Santos livelier: ambient pedestrians and drivers get
    /// personalities, react to danger, and rare background events keep the
    /// streets interesting. The script never touches missions, cutscenes,
    /// scripted actors or the player's own story — it observes the world and
    /// nudges ambient life only.
    ///
    /// Controls (configurable in LivingLosSantos.ini):
    ///   F8 — toggle the whole mod on/off (live, without restarting)
    ///   F9 — toggle the debug overlay (requires General.Debug = true to auto-show)
    /// </summary>
    public sealed class LivingLosSantosScript : Script
    {
        private readonly ModSettings _settings;
        private readonly EntityTracker _tracker;
        private readonly ThreatBus _threats;
        private readonly PedReactionsSystem _peds;
        private readonly TrafficSystem _traffic;
        private readonly RandomEventsSystem _events;
        private readonly DebugOverlay _overlay;

        private int _lastPedScan;
        private int _lastEventScan;
        private int _lastTrackerPrune;
        private int _lastThreatPrune;

        public LivingLosSantosScript()
        {
            _settings = ModSettings.Load();
            ModLogContext.DebugEnabled = _settings.Debug;
            foreach (string warning in _settings.Warnings)
            {
                ModLog.Warn("Config: " + warning);
            }

            int sessionSalt = unchecked((int)(DateTime.UtcNow.Ticks ^ 0x5BD1E995L));
            _tracker = new EntityTracker(_settings.MaxSpawnedPeds, _settings.MaxSpawnedVehicles);
            _threats = new ThreatBus();
            _peds = new PedReactionsSystem(_settings, _threats, sessionSalt);
            _traffic = new TrafficSystem(_settings, _threats, sessionSalt);
            _events = new RandomEventsSystem(_settings, _threats, _tracker, sessionSalt);
            _overlay = new DebugOverlay { Visible = _settings.Debug };

            Interval = 0; // per-frame tick; heavy work is internally throttled
            Tick += OnTick;
            KeyDown += OnKeyDown;
            Aborted += OnAborted;

            ModLog.Info("Living Los Santos loaded. Game build: " + SafeGameVersion()
                + " Debug=" + _settings.Debug + " PauseDuringMissions=" + _settings.PauseDuringMissions);
        }

        private void OnTick(object sender, EventArgs e)
        {
            int now = Game.GameTime;

            try
            {
                if (!_settings.Enabled)
                {
                    // Even disabled, keep the abort path trivially reachable and cheap.
                    return;
                }

                bool worldOk = Guard.IsWorldObservable();
                bool systemsOk = worldOk && Guard.SystemsAllowed(_settings.PauseDuringMissions);

                // Density multipliers are the one thing we can apply cheaply every frame.
                if (systemsOk)
                {
                    TrafficSystem.ApplyDensityMultipliers(_settings);
                }

                if (systemsOk)
                {
                    // Pedestrians react on their own timer.
                    if (_settings.PedsEnabled && now - _lastPedScan >= _settings.PedScanIntervalMs)
                    {
                        _lastPedScan = now;
                        _peds.OnScan();
                    }

                    // Drivers are nudged on a slightly slower timer.
                    if (_settings.TrafficEnabled && _traffic.DueForScan(now))
                    {
                        _traffic.OnScan();
                    }

                    // Rare background events, checked once per second.
                    if (now - _lastEventScan >= 1000)
                    {
                        _lastEventScan = now;
                        _events.OnScan();
                    }
                }

                // Book-keeping runs even when systems are paused so nothing leaks.
                if (now - _lastThreatPrune >= 1000)
                {
                    _lastThreatPrune = now;
                    _threats.Prune();
                }
                if (now - _lastTrackerPrune >= 2000)
                {
                    _lastTrackerPrune = now;
                    try { _tracker.Prune(Game.Player.Character.Position); } catch { }
                }

                // Debug overlay
                if (_settings.Debug && _overlay.Visible)
                {
                    _overlay.Draw(_settings, _peds, _traffic, _events, _threats, _tracker);
                }
            }
            catch (Exception ex)
            {
                // The mod must never crash the game loop. Log and keep sailing.
                ModLog.Error("Tick failed", ex);
            }
        }

        private void OnKeyDown(object sender, KeyEventArgs e)
        {
            try
            {
                if (e.KeyCode == _settings.ToggleKey)
                {
                    _settings.ToggleEnabled();
                    Notification.Show(_settings.Enabled
                        ? "~b~Живой Лос-Сантос~s~: включён"
                        : "~b~Живой Лос-Сантос~s~: выключен");
                    ModLog.Info("Toggled by user -> " + (_settings.Enabled ? "ON" : "OFF"));
                }
                else if (e.KeyCode == _settings.DebugKey)
                {
                    _settings.Debug = !_settings.Debug;
                    _overlay.Visible = _settings.Debug;
                    ModLogContext.DebugEnabled = _settings.Debug;
                    Notification.Show(_settings.Debug ? "~b~Живой Лос-Сантос~s~: отладка включена" : "~b~Живой Лос-Сантос~s~: отладка выключена");
                }
            }
            catch (Exception ex)
            {
                ModLog.Error("KeyDown failed", ex);
            }
        }

        private void OnAborted(object sender, EventArgs e)
        {
            try
            {
                _peds.ClearTaskedPeds();
                _events.EndAll();
                _tracker.DeleteAll();
                ModLog.Info("Living Los Santos unloaded cleanly.");
            }
            catch (Exception ex)
            {
                ModLog.Error("Aborted cleanup failed", ex);
            }
        }

        private static string SafeGameVersion()
        {
            try { return Game.Version.ToString(); }
            catch { return "unknown"; }
        }
    }
}
