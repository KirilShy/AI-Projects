using System;
using NSWorld.World;
using UnityEngine;

namespace NSWorld.Agents.Citizens
{
    public enum Activity
    {
        Sleep = 0,
        Work = 1,
        Shop = 2,
        Leisure = 3,
        Socialise = 4,
        Home = 5
    }

    /// <summary>Where an activity happens: a fixed personal place, or the best available of a type.</summary>
    public enum PlaceBinding
    {
        AssignedHome = 0,
        AssignedWorkplace = 1,
        NearestOfType = 2
    }

    [Serializable]
    public struct ScheduleEntry
    {
        public Activity activity;
        [Range(0f, 24f)] public float startHour;
        [Range(0f, 24f)] public float endHour;
        public PlaceBinding placeBinding;
        [Tooltip("Used when the binding is NearestOfType.")]
        public PoiType placeType;
        [Tooltip("Base utility while this entry is active. Needs can still outbid it.")]
        [Range(0f, 2f)] public float priority;
        [Tooltip("Need this activity mainly serves — used for early exit and for scoring.")]
        public NeedType servesNeed;
    }

    /// <summary>
    /// A citizen's day, as data.
    ///
    /// The schedule expresses intent, not commands: an entry competes with the agent's needs
    /// through the same utility scoring, so a citizen who never got to eat will break from the
    /// work block to find food rather than robotically standing at a desk. Changing the rhythm of
    /// the city — a night shift, a weekend — is editing an asset, not writing code.
    /// </summary>
    [CreateAssetMenu(menuName = "NS World/Daily Schedule", fileName = "DailySchedule")]
    public sealed class DailySchedule : ScriptableObject
    {
        [Tooltip("Random ± offset applied per agent so a whole district does not commute in lockstep.")]
        [Range(0f, 3f)] public float personalOffsetHours = 0.75f;

        public ScheduleEntry[] entries =
        {
            new ScheduleEntry
            {
                activity = Activity.Sleep, startHour = 22.5f, endHour = 7f,
                placeBinding = PlaceBinding.AssignedHome, priority = 1.1f,
                servesNeed = NeedType.Energy
            },
            new ScheduleEntry
            {
                activity = Activity.Work, startHour = 8.5f, endHour = 12.5f,
                placeBinding = PlaceBinding.AssignedWorkplace, priority = 0.9f,
                servesNeed = NeedType.Income
            },
            new ScheduleEntry
            {
                activity = Activity.Shop, startHour = 12.5f, endHour = 13.5f,
                placeBinding = PlaceBinding.NearestOfType, placeType = PoiType.Shop,
                priority = 0.85f, servesNeed = NeedType.Hunger
            },
            new ScheduleEntry
            {
                activity = Activity.Work, startHour = 13.5f, endHour = 17.5f,
                placeBinding = PlaceBinding.AssignedWorkplace, priority = 0.9f,
                servesNeed = NeedType.Income
            },
            new ScheduleEntry
            {
                activity = Activity.Leisure, startHour = 17.5f, endHour = 20f,
                placeBinding = PlaceBinding.NearestOfType, placeType = PoiType.Park,
                priority = 0.7f, servesNeed = NeedType.Recreation
            },
            new ScheduleEntry
            {
                activity = Activity.Home, startHour = 20f, endHour = 22.5f,
                placeBinding = PlaceBinding.AssignedHome, priority = 0.8f,
                servesNeed = NeedType.Energy
            }
        };

        /// <summary>The entry covering an hour of day, with a per-agent offset applied.</summary>
        public bool TryGetActive(float hourOfDay, float offsetHours, out ScheduleEntry entry)
        {
            float shifted = Mathf.Repeat(hourOfDay - offsetHours, 24f);

            for (int i = 0; i < entries.Length; i++)
            {
                ScheduleEntry candidate = entries[i];
                bool wraps = candidate.startHour > candidate.endHour;
                bool inside = wraps
                    ? shifted >= candidate.startHour || shifted < candidate.endHour
                    : shifted >= candidate.startHour && shifted < candidate.endHour;

                if (!inside) continue;
                entry = candidate;
                return true;
            }

            entry = default;
            return false;
        }
    }
}
