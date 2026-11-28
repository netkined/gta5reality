using System;

namespace LivingLosSantos.Peds
{
    /// <summary>
    /// Hidden "personality" every nearby ambient NPC gets for the session.
    /// It is stable per ped (derived from the ped handle + a session salt),
    /// never shown to the player and only used to bias reaction probabilities.
    /// </summary>
    internal enum PedArchetype : byte
    {
        Timid = 0,    // пугливый: бежит первым, почти не помогает
        Calm = 1,     // спокойный: чаще всего игнорирует мелочи
        Brave = 2,    // смелый: реже бежит, чаще звонит в полицию
        Helpful = 3,  // готовый помочь: склонен оказывать помощь
        Nervous = 4,  // нервный: чуть что — телефон и кусты
    }

    internal static class PedArchetypeInfo
    {
        // Weights: Calm is the backbone of the crowd, cowards and sheep exist but are not the majority.
        private const int WeightTimid = 22;
        private const int WeightCalm = 40;
        private const int WeightBrave = 12;
        private const int WeightHelpful = 12;
        private const int WeightNervous = 14;

        public static PedArchetype Roll(uint hash)
        {
            uint roll = hash % 100u;
            if (roll < WeightTimid) return PedArchetype.Timid;
            roll -= WeightTimid;
            if (roll < WeightCalm) return PedArchetype.Calm;
            roll -= WeightCalm;
            if (roll < WeightBrave) return PedArchetype.Brave;
            roll -= WeightBrave;
            if (roll < WeightHelpful) return PedArchetype.Helpful;
            return PedArchetype.Nervous;
        }

        /// <summary>Base probability to flee from a dangerous threat, before settings multipliers.</summary>
        public static float FleeBase(PedArchetype a)
        {
            switch (a)
            {
                case PedArchetype.Timid: return 0.85f;
                case PedArchetype.Nervous: return 0.80f;
                case PedArchetype.Calm: return 0.45f;
                case PedArchetype.Helpful: return 0.40f;
                case PedArchetype.Brave: return 0.12f;
                default: return 0.5f;
            }
        }

        /// <summary>Base probability to take out a phone and record a dramatic moment.</summary>
        public static float RecordBase(PedArchetype a)
        {
            switch (a)
            {
                case PedArchetype.Nervous: return 0.40f;
                case PedArchetype.Calm: return 0.18f;
                case PedArchetype.Timid: return 0.12f;
                case PedArchetype.Brave: return 0.28f;
                case PedArchetype.Helpful: return 0.22f;
                default: return 0.2f;
            }
        }

        /// <summary>Base probability to call the police when witnessing something serious.</summary>
        public static float CopsBase(PedArchetype a)
        {
            switch (a)
            {
                case PedArchetype.Brave: return 0.45f;
                case PedArchetype.Helpful: return 0.35f;
                case PedArchetype.Calm: return 0.20f;
                case PedArchetype.Timid: return 0.15f;
                case PedArchetype.Nervous: return 0.15f;
                default: return 0.2f;
            }
        }

        /// <summary>Base probability to rush towards an injured person and tend to them.</summary>
        public static float HelpBase(PedArchetype a)
        {
            switch (a)
            {
                case PedArchetype.Helpful: return 0.65f;
                case PedArchetype.Brave: return 0.35f;
                case PedArchetype.Calm: return 0.12f;
                case PedArchetype.Timid: return 0.02f;
                case PedArchetype.Nervous: return 0.03f;
                default: return 0.1f;
            }
        }
    }
}
