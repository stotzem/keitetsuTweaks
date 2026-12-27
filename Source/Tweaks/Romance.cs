using HarmonyLib;
using RimWorld;
using Verse;

namespace KeitetsuTweaks.Tweaks
{
    /// <summary>
    /// Romance tweaks. Both settings are read on every call, so they take effect immediately.
    /// Inspired by Less Stupid Romance Attempt by Dazz Aephiex, continued by Mlie. The matching
    /// psychopath tweak is an XML patch (Patches/Colonists.xml).
    /// </summary>
    internal static class Romance
    {
        /// <summary>From this opinion of their partner on, a pawn counts as happy with them.</summary>
        private const int HappyOpinion = 25;

        /// <summary>How much likelier a pawn breaks up with a partner who doesn't match their orientation.</summary>
        private const float MismatchBreakupFactor = 2f;

        private static KeitetsuTweaksSettings Settings => KeitetsuTweaksMod.Settings;

        /// <summary>
        /// Considerate romance: no spontaneous romance attempts by or on pawns who are happy with
        /// their partner, by pawns with a fresh rebuff, or on pawns in a mental state. Attempts
        /// ordered by the player don't use this weight and stay possible.
        /// </summary>
        [HarmonyPatch(typeof(InteractionWorker_RomanceAttempt), nameof(InteractionWorker_RomanceAttempt.RandomSelectionWeight))]
        private static class RomanceAttemptWeight
        {
            private static void Postfix(Pawn initiator, Pawn recipient, ref float __result)
            {
                if (__result > 0f && Settings.considerateRomance
                    && (recipient.InMentalState || RecentlyRebuffed(initiator)
                        || HappilyTaken(initiator) || HappilyTaken(recipient)))
                {
                    __result = 0f;
                }
            }
        }

        /// <summary>Orientation matters: pawns break up more often with a partner of the wrong gender.</summary>
        [HarmonyPatch(typeof(InteractionWorker_Breakup), nameof(InteractionWorker_Breakup.RandomSelectionWeight))]
        private static class BreakupWeight
        {
            private static void Postfix(Pawn initiator, Pawn recipient, ref float __result)
            {
                if (__result > 0f && Settings.orientationMatters && Mismatched(initiator, recipient))
                {
                    __result *= MismatchBreakupFactor;
                }
            }
        }

        /// <summary>Orientation matters: pawns don't propose to a partner of the wrong gender.</summary>
        [HarmonyPatch(typeof(InteractionWorker_MarriageProposal), nameof(InteractionWorker_MarriageProposal.RandomSelectionWeight))]
        private static class ProposalWeight
        {
            private static void Postfix(Pawn initiator, Pawn recipient, ref float __result)
            {
                if (__result > 0f && Settings.orientationMatters && Mismatched(initiator, recipient))
                {
                    __result = 0f;
                }
            }
        }

        /// <summary>Orientation matters: pawns turn down proposals from a partner of the wrong gender.</summary>
        [HarmonyPatch(typeof(InteractionWorker_MarriageProposal), nameof(InteractionWorker_MarriageProposal.AcceptanceChance))]
        private static class ProposalAcceptance
        {
            private static void Postfix(Pawn initiator, Pawn recipient, ref float __result)
            {
                if (__result > 0f && Settings.orientationMatters && Mismatched(recipient, initiator))
                {
                    __result = 0f;
                }
            }
        }

        /// <summary>Whether the pawn remembers a rebuff by anyone. The memory lasts 10 days in vanilla.</summary>
        private static bool RecentlyRebuffed(Pawn pawn) =>
            pawn.needs?.mood != null
            && pawn.needs.mood.thoughts.memories.NumMemoriesOfDef(ThoughtDefOf.RebuffedMyRomanceAttempt) > 0;

        /// <summary>
        /// Whether the pawn is happy with a living partner and not open to another one. The game
        /// asks the ideoligion the same way, so pawns who may have several partners stay open.
        /// </summary>
        private static bool HappilyTaken(Pawn pawn)
        {
            Pawn partner = LovePartnerRelationUtility.ExistingMostLikedLovePartner(pawn, allowDead: false);
            return partner != null
                && pawn.relations.OpinionOf(partner) >= HappyOpinion
                && !new HistoryEvent(pawn.GetHistoryEventForLoveRelationCountPlusOne(),
                    pawn.Named(HistoryEventArgsNames.Doer)).DoerWillingToDo();
        }

        /// <summary>
        /// Whether the partner's gender doesn't match the pawn's orientation. Asexual pawns have no
        /// preferred gender, so no partner is a mismatch for them.
        /// </summary>
        private static bool Mismatched(Pawn pawn, Pawn partner) =>
            pawn.story?.traits != null
            && !pawn.story.traits.HasTrait(TraitDefOf.Asexual)
            && !RelationsUtility.AttractedToGender(pawn, partner.gender);
    }
}
