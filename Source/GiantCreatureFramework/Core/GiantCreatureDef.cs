using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace GiantCreatureFramework
{
    public enum GiantEntryStyle : byte
    {
        SkyDescent = 0,
        SupersonicComet = 1,
        DropPod = 2,
        FlybyReturn = 3
    }

    public enum GiantEntryLandingZone : byte
    {
        ColonyOutskirtsEdge = 0,
        MapEdge = 1,
        NearRequestedCell = 2
    }

    /// <summary>
    /// Declarative off-map entry animation specification mounted on <see cref="GiantCreatureDef"/>.
    /// While active, the giant Pawn resides unspawned inside <see cref="Skyfaller_GiantEntryIncoming"/>
    /// (off-map, untargetable, with zero map pawn/footprint registration) and is guaranteed to land on
    /// valid standable ground upon completion.
    /// </summary>
    public class GiantEntryAnimationDef
    {
        public bool enabled = true;
        public bool autoTriggerOnLiveMapSpawn = true;
        public bool triggerForPlayerFaction = false;
        public GiantEntryStyle style = GiantEntryStyle.SkyDescent;
        public GiantEntryLandingZone landingZone = GiantEntryLandingZone.ColonyOutskirtsEdge;
        public ThingDef skyfallerDef;

        public GiantAnimDef approachAnim;
        public GiantAnimDef maneuverAnim;
        public GiantAnimDef circleAnim;
        public GiantAnimDef diveAnim;
        public GiantAnimDef flareLandAnim;
        public GiantAnimDef postLandAnim;

        public int durationTicks = 135;
        public int flareDurationTicks = 32;
        public int postLandWingFoldTicks = 32;
        public int postLandTakeoffLockoutTicks = 240;

        public float startOffsetCells = 24f;
        public float startAltitudeCells = 16f;

        public float minDistanceFromColony = 42f;
        public int minEdgeMarginCells = 6;
        public int maxEdgeBandDepthCells = 28;

        public float landingDustScale = 3.6f;
        public float landingCameraShake = 0.45f;
        public Color cometTint = new Color(0.95f, 0.14f, 0.20f, 0.95f);

        public SoundDef approachSoundDef;
        public int approachSoundTicksBeforeImpact = 95;
        public SoundDef landingSoundDef;

        public static GiantEntryAnimationDef FromLegacyFlightEntry(GiantFlightEntryDef legacy)
        {
            if (legacy == null)
            {
                return null;
            }
            return new GiantEntryAnimationDef
            {
                enabled = legacy.enabled,
                autoTriggerOnLiveMapSpawn = true,
                triggerForPlayerFaction = false,
                style = GiantEntryStyle.SkyDescent,
                landingZone = GiantEntryLandingZone.NearRequestedCell,
                approachAnim = legacy.flightAnim,
                durationTicks = Mathf.Max(30, legacy.durationTicks),
                flareDurationTicks = Mathf.Clamp(legacy.durationTicks / 4, 12, 45),
                postLandWingFoldTicks = Mathf.Max(6, legacy.wingFoldTransitionTicks),
                startOffsetCells = Mathf.Max(4f, legacy.startOffsetCells),
                startAltitudeCells = Mathf.Max(2f, legacy.startAltitudeOffset),
                landingDustScale = legacy.landingDustScale,
                landingCameraShake = legacy.landingCameraShake,
                landingSoundDef = legacy.landingSoundDef
            };
        }

        public IEnumerable<string> ValidateConfig(string ownerDefName)
        {
            if (durationTicks < 20 || durationTicks > 1800)
            {
                yield return $"GiantCreatureDef '{ownerDefName}' entryAnimation.durationTicks ({durationTicks}) must lie in [20, 1800].";
            }
            if (flareDurationTicks < 0 || flareDurationTicks > durationTicks)
            {
                yield return $"GiantCreatureDef '{ownerDefName}' entryAnimation.flareDurationTicks ({flareDurationTicks}) must lie in [0, durationTicks ({durationTicks})].";
            }
            if (startOffsetCells < 0f || startOffsetCells > 120f)
            {
                yield return $"GiantCreatureDef '{ownerDefName}' entryAnimation.startOffsetCells ({startOffsetCells:F1}) must lie in [0, 120].";
            }
            if (startAltitudeCells < 1f || startAltitudeCells > 80f)
            {
                yield return $"GiantCreatureDef '{ownerDefName}' entryAnimation.startAltitudeCells ({startAltitudeCells:F1}) must lie in [1, 80].";
            }
            if (minEdgeMarginCells < 1 || minEdgeMarginCells > 60)
            {
                yield return $"GiantCreatureDef '{ownerDefName}' entryAnimation.minEdgeMarginCells ({minEdgeMarginCells}) must lie in [1, 60].";
            }
            if (maxEdgeBandDepthCells < minEdgeMarginCells)
            {
                yield return $"GiantCreatureDef '{ownerDefName}' entryAnimation.maxEdgeBandDepthCells ({maxEdgeBandDepthCells}) must be >= minEdgeMarginCells ({minEdgeMarginCells}).";
            }
            if (minDistanceFromColony < 0f || minDistanceFromColony > 250f)
            {
                yield return $"GiantCreatureDef '{ownerDefName}' entryAnimation.minDistanceFromColony ({minDistanceFromColony:F1}) must lie in [0, 250].";
            }
        }
    }

    /// <summary>
    /// Top-level XML definition binding a giant creature race, PawnKindDef, GiantRigDef,
    /// cross-wall target-locking policy, and off-map entry animation specification.
    /// </summary>
    public class GiantCreatureDef : Def
    {
        public ThingDef raceDef;
        public PawnKindDef pawnKindDef;
        public GiantRigDef rigDef;
        public bool blockCrossWallTargetLock = true;
        public GiantEntryAnimationDef entryAnimation;

        private static readonly Dictionary<ThingDef, GiantCreatureDef> ByRaceDef = new Dictionary<ThingDef, GiantCreatureDef>(16);
        private static readonly Dictionary<PawnKindDef, GiantCreatureDef> ByKindDef = new Dictionary<PawnKindDef, GiantCreatureDef>(16);
        private static readonly Dictionary<GiantRigDef, GiantCreatureDef> ByRigDef = new Dictionary<GiantRigDef, GiantCreatureDef>(16);
        private static int cachedDefCount = -1;

        public static void InvalidateLookupCache()
        {
            cachedDefCount = -1;
            ByRaceDef.Clear();
            ByKindDef.Clear();
            ByRigDef.Clear();
        }

        private static void EnsureLookupBuilt()
        {
            List<GiantCreatureDef> allDefs = DefDatabase<GiantCreatureDef>.AllDefsListForReading;
            int count = allDefs?.Count ?? 0;
            if (cachedDefCount == count)
            {
                return;
            }

            ByRaceDef.Clear();
            ByKindDef.Clear();
            ByRigDef.Clear();

            if (allDefs != null)
            {
                for (int i = 0; i < allDefs.Count; i++)
                {
                    RegisterInLookup(allDefs[i]);
                }
            }
            cachedDefCount = count;
        }

        public static void RegisterForTest(GiantCreatureDef def)
        {
            if (def == null)
            {
                return;
            }
            EnsureLookupBuilt();
            RegisterInLookup(def);
        }

        private static void RegisterInLookup(GiantCreatureDef def)
        {
            if (def == null)
            {
                return;
            }
            if (def.raceDef != null)
            {
                ByRaceDef[def.raceDef] = def;
            }
            if (def.pawnKindDef != null)
            {
                ByKindDef[def.pawnKindDef] = def;
                if (def.pawnKindDef.race != null && !ByRaceDef.ContainsKey(def.pawnKindDef.race))
                {
                    ByRaceDef[def.pawnKindDef.race] = def;
                }
            }
            if (def.rigDef != null && !ByRigDef.ContainsKey(def.rigDef))
            {
                ByRigDef[def.rigDef] = def;
            }
        }

        public static GiantCreatureDef TryGetFor(Pawn pawn, CompGiantRig rig = null)
        {
            if (pawn == null)
            {
                return null;
            }
            EnsureLookupBuilt();
            if (pawn.kindDef != null && ByKindDef.TryGetValue(pawn.kindDef, out GiantCreatureDef byKind))
            {
                return byKind;
            }
            if (pawn.def != null && ByRaceDef.TryGetValue(pawn.def, out GiantCreatureDef byRace))
            {
                return byRace;
            }
            GiantRigDef activeRig = rig?.RigDef ?? GiantFastLookup.TryGetRig(pawn)?.RigDef;
            if (activeRig != null && ByRigDef.TryGetValue(activeRig, out GiantCreatureDef byRig))
            {
                return byRig;
            }
            return null;
        }

        public static GiantCreatureDef TryGetForRace(ThingDef race)
        {
            if (race == null)
            {
                return null;
            }
            EnsureLookupBuilt();
            return ByRaceDef.TryGetValue(race, out GiantCreatureDef def) ? def : null;
        }

        public static GiantCreatureDef TryGetForKind(PawnKindDef kind)
        {
            if (kind == null)
            {
                return null;
            }
            EnsureLookupBuilt();
            if (ByKindDef.TryGetValue(kind, out GiantCreatureDef byKind))
            {
                return byKind;
            }
            return kind.race != null && ByRaceDef.TryGetValue(kind.race, out GiantCreatureDef byRace) ? byRace : null;
        }

        public static GiantEntryAnimationDef ResolveEntryAnimation(Pawn pawn, CompGiantRig rig = null)
        {
            GiantCreatureDef creatureDef = TryGetFor(pawn, rig);
            if (creatureDef?.entryAnimation != null)
            {
                return creatureDef.entryAnimation;
            }
            CompGiantRig effectiveRig = rig ?? (pawn != null ? GiantFastLookup.TryGetRig(pawn) : null);
            if (effectiveRig?.RigDef?.flightEntry != null && effectiveRig.RigDef.flightEntry.enabled)
            {
                return GiantEntryAnimationDef.FromLegacyFlightEntry(effectiveRig.RigDef.flightEntry);
            }
            return null;
        }

        public static bool ShouldBlockCrossWallTargetLock(Pawn pawn, CompGiantRig rig = null)
        {
            if (pawn == null)
            {
                return false;
            }
            GiantCreatureDef creatureDef = TryGetFor(pawn, rig);
            if (creatureDef != null)
            {
                return creatureDef.blockCrossWallTargetLock;
            }
            return true;
        }

        public override void ResolveReferences()
        {
            base.ResolveReferences();
            if (raceDef == null && pawnKindDef?.race != null)
            {
                raceDef = pawnKindDef.race;
            }
            if (rigDef == null && raceDef?.comps != null)
            {
                for (int i = 0; i < raceDef.comps.Count; i++)
                {
                    if (raceDef.comps[i] is CompProperties_GiantRig rigProps && rigProps.rigDef != null)
                    {
                        rigDef = rigProps.rigDef;
                        break;
                    }
                }
            }
        }

        public override IEnumerable<string> ConfigErrors()
        {
            foreach (string err in base.ConfigErrors())
            {
                yield return err;
            }

            if (raceDef == null && pawnKindDef == null)
            {
                yield return $"GiantCreatureDef '{defName}' must specify at least <raceDef> or <pawnKindDef>.";
            }
            if (raceDef != null && raceDef.race == null)
            {
                yield return $"GiantCreatureDef '{defName}' raceDef '{raceDef.defName}' is not a Pawn race ThingDef.";
            }
            if (pawnKindDef != null && raceDef != null && pawnKindDef.race != raceDef)
            {
                yield return $"GiantCreatureDef '{defName}' pawnKindDef '{pawnKindDef.defName}' has race '{pawnKindDef.race?.defName}', which does not match raceDef '{raceDef.defName}'.";
            }
            if (rigDef == null)
            {
                yield return $"GiantCreatureDef '{defName}' has null <rigDef> and could not resolve one from raceDef.";
            }
            if (entryAnimation != null)
            {
                foreach (string entryErr in entryAnimation.ValidateConfig(defName))
                {
                    yield return entryErr;
                }
            }
        }
    }
}
