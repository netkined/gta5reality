using System.Text;
using GTA.UI;
using LivingLosSantos.Events;
using LivingLosSantos.Peds;
using LivingLosSantos.Threats;
using LivingLosSantos.Tracking;
using LivingLosSantos.Traffic;

namespace LivingLosSantos
{
    /// <summary>
    /// Debug HUD. Drawn only when General.Debug = true and F9 toggled it on.
    /// English on purpose (developer-facing). Never transmits anything anywhere.
    /// </summary>
    internal sealed class DebugOverlay
    {
        public bool Visible;

        public void Draw(ModSettings settings, PedReactionsSystem peds, TrafficSystem traffic,
            RandomEventsSystem events, ThreatBus threats, EntityTracker tracker)
        {
            var text = new StringBuilder(256);
            text.Append("~c~Living Los Santos~s~ [").Append(settings.Enabled ? "ON" : "OFF")
                .Append("]  ").Append(settings.ToggleKey).Append(" toggle | ").Append(settings.DebugKey).Append(" hide\n");
            text.Append("peds: tracked=").Append(peds.Stats.TrackedPeds)
                .Append(" reacts=").Append(peds.Stats.ReactionsTotal)
                .Append(" fled=").Append(peds.Stats.Fled)
                .Append(" cops=").Append(peds.Stats.CopsCalls)
                .Append(" rec=").Append(peds.Stats.Records)
                .Append(" help=").Append(peds.Stats.Helps)
                .Append(" ambient=").Append(peds.Stats.AmbienceAssigned).Append('\n');
            text.Append("life: panic=").Append(peds.Stats.WantedPanics)
                .Append(" nearmiss=").Append(peds.Stats.NearMisses)
                .Append(" bumps=").Append(peds.Stats.Bumps)
                .Append(" gawkers=").Append(peds.Stats.Gawkers).Append('\n');
            text.Append("traffic: drivers=").Append(traffic.Stats.ProfiledDrivers)
                .Append(" touched=").Append(traffic.Stats.DriversTouched)
                .Append(" accidents=").Append(traffic.Stats.AccidentsDetected)
                .Append(" yield=").Append(traffic.Stats.SirenYieldsApplied)
                .Append(" horns=").Append(traffic.Stats.HornsBlown).Append('\n');
            text.Append("events: active=").Append(events.Stats.ActiveEvents)
                .Append(" spawned=").Append(events.Stats.EventsSpawned)
                .Append(" expired=").Append(events.Stats.EventsExpired)
                .Append(" (arg=").Append(events.Stats.Arguments)
                .Append(" crash=").Append(events.Stats.MinorAccidents)
                .Append(" brk=").Append(events.Stats.Breakdowns)
                .Append(" inj=").Append(events.Stats.InjuredPedestrians)
                .Append(" fight=").Append(events.Stats.DriverConflicts)
                .Append(" musk=").Append(events.Stats.Musicians)
                .Append(" dog=").Append(events.Stats.DogWalks)
                .Append(" deal=").Append(events.Stats.CornerDeals).Append(")\n");
            text.Append("threats=").Append(threats.Count)
                .Append(" | spawned: peds=").Append(tracker.SpawnedPeds)
                .Append(" vehicles=").Append(tracker.SpawnedVehicles)
                .Append(" | mission=").Append(GTA.Game.IsMissionActive);

            Screen.ShowHelpTextThisFrame(text.ToString());
        }
    }
}
