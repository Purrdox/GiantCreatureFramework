using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.Sound;

namespace GiantCreatureFramework
{
    public sealed class GiantEntryMotionOverrideProvider : GiantMotionOverrideProvider
    {
        private static readonly ConcurrentDictionary<int, Skyfaller_GiantEntryIncoming> ActiveByPawnId =
            new ConcurrentDictionary<int, Skyfaller_GiantEntryIncoming>();

        internal static void Register(Pawn pawn, Skyfaller_GiantEntryIncoming skyfaller)
        {
            if (pawn != null && pawn.thingIDNumber != 0 && skyfaller != null)
            {
                ActiveByPawnId[pawn.thingIDNumber] = skyfaller;
            }
        }

        internal static void Unregister(Pawn pawn, Skyfaller_GiantEntryIncoming owner = null)
        {
            if (pawn == null || pawn.thingIDNumber == 0)
            {
                return;
            }
            if (owner == null)
            {
                ActiveByPawnId.TryRemove(pawn.thingIDNumber, out _);
            }
            else if (ActiveByPawnId.TryGetValue(pawn.thingIDNumber, out Skyfaller_GiantEntryIncoming cur) && ReferenceEquals(cur, owner))
            {
                ActiveByPawnId.TryRemove(pawn.thingIDNumber, out _);
            }
        }

        internal static void ClearAll()
        {
            ActiveByPawnId.Clear();
        }

        /// <summary>Expose incoming rigs to submod visual hosts without registering collision, AI or map pawns.</summary>
        public static void AppendActiveVisualRigs(Map map, List<CompGiantRig> destination)
        {
            foreach (var pair in ActiveByPawnId)
            {
                Skyfaller_GiantEntryIncoming entry = pair.Value;
                Pawn pawn = entry?.ContainedGiantPawn;
                if (entry == null || entry.Destroyed || !entry.Spawned || entry.Map != map || pawn == null || pawn.Spawned)
                    continue;
                CompGiantRig rig = GiantFastLookup.TryGetRig(pawn);
                if (rig != null) destination.Add(rig);
            }
        }

        private static bool TryGetActiveSkyfaller(Pawn pawn, out Skyfaller_GiantEntryIncoming skyfaller)
        {
            skyfaller = null;
            if (pawn == null || pawn.thingIDNumber == 0 || pawn.Spawned)
            {
                return false;
            }
            if (!ActiveByPawnId.TryGetValue(pawn.thingIDNumber, out Skyfaller_GiantEntryIncoming found)
                || found == null
                || found.Destroyed
                || !found.Spawned)
            {
                return false;
            }
            skyfaller = found;
            return true;
        }

        public override bool TryGetActiveWorldPos(Pawn pawn, out Vector3 worldPos)
        {
            if (TryGetActiveSkyfaller(pawn, out Skyfaller_GiantEntryIncoming skyfaller))
            {
                worldPos = skyfaller.CurrentAirborneWorldPos;
                return true;
            }
            worldPos = default;
            return false;
        }

        public override bool TryGetLockedFlightHeading(Pawn pawn, out float headingDeg)
        {
            if (TryGetActiveSkyfaller(pawn, out Skyfaller_GiantEntryIncoming skyfaller))
            {
                headingDeg = skyfaller.CurrentHeadingDeg;
                return true;
            }
            headingDeg = 0f;
            return false;
        }

        public override bool HasActiveDisplacement(Pawn pawn)
        {
            return TryGetActiveSkyfaller(pawn, out _);
        }

        public override bool HasActiveHighAltitudeOverride(Pawn pawn)
        {
            return TryGetActiveSkyfaller(pawn, out _);
        }
    }

    public static class GiantEntryUtility
    {
        public readonly struct EntryBypassScope : IDisposable
        {
            private readonly bool active;

            internal EntryBypassScope(bool active)
            {
                this.active = active;
                if (active)
                {
                    tsBypassDepth++;
                }
            }

            public void Dispose()
            {
                if (active && tsBypassDepth > 0)
                {
                    tsBypassDepth--;
                }
            }
        }

        [ThreadStatic]
        private static int tsBypassDepth;

        public static bool IsInBypassScope => tsBypassDepth > 0;

        public static EntryBypassScope EnterBypassScope() => new EntryBypassScope(active: true);

        public static void ClearAllStaticState()
        {
            tsBypassDepth = 0;
            GiantEntryMotionOverrideProvider.ClearAll();
        }

        public static bool IsTerrainSolidDryGround(TerrainDef terrain)
        {
            if (terrain == null)
            {
                return false;
            }
            if (terrain.passability == Traversability.Impassable || terrain.IsWater || terrain.waterBodyType != WaterBodyType.None)
            {
                return false;
            }
            string defName = terrain.defName;
            if (!string.IsNullOrEmpty(defName))
            {
                if (defName.IndexOf("Water", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    defName.IndexOf("Ocean", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    defName.IndexOf("Lava", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    defName.IndexOf("Chasm", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    defName.IndexOf("Vacuum", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    defName.IndexOf("Space", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return false;
                }
            }
            return true;
        }

        public static bool IsStrictOpenGroundCell(
            Map map,
            Pawn pawn,
            CompGiantRig rig,
            IntVec3 c,
            Area homeArea = null,
            bool requireUnroofed = true)
        {
            if (map == null || !c.InBounds(map) || c.Fogged(map))
            {
                return false;
            }
            if (requireUnroofed && c.Roofed(map))
            {
                return false;
            }
            if (!requireUnroofed && GiantDestructionUtility.HasThickRoofAt(map, c))
            {
                return false;
            }
            if (homeArea != null && homeArea[c])
            {
                return false;
            }
            if (!c.Standable(map))
            {
                return false;
            }
            Building edifice = c.GetEdifice(map);
            if (edifice != null)
            {
                return false;
            }
            TerrainDef terrain = map.terrainGrid?.TerrainAt(c);
            if (!IsTerrainSolidDryGround(terrain))
            {
                return false;
            }
            GiantFootprintMapComponent mapComp = GiantFootprintMapComponent.GetFast(map);
            if (mapComp != null && rig != null && mapComp.GetCollisionOwnerAt(c) is CompGiantRig other && other != rig)
            {
                return false;
            }
            return true;
        }

        public static bool IsPadFootprintClearHeadless(
            IntVec3 mapSize,
            IntVec3 anchor,
            int padRadius,
            IReadOnlyList<IntVec3> extraOffsets,
            Func<IntVec3, bool> isCellOpenGround)
        {
            if (isCellOpenGround == null)
            {
                return false;
            }
            if ((uint)anchor.x >= (uint)mapSize.x || (uint)anchor.z >= (uint)mapSize.z || !isCellOpenGround(anchor))
            {
                return false;
            }

            int r = Mathf.Clamp(padRadius, 0, 5);
            for (int dz = -r; dz <= r; dz++)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    if (dx == 0 && dz == 0)
                    {
                        continue;
                    }
                    IntVec3 c = new IntVec3(anchor.x + dx, 0, anchor.z + dz);
                    if ((uint)c.x >= (uint)mapSize.x || (uint)c.z >= (uint)mapSize.z || !isCellOpenGround(c))
                    {
                        return false;
                    }
                }
            }

            if (extraOffsets != null && extraOffsets.Count > 0)
            {
                for (int i = 0; i < extraOffsets.Count; i++)
                {
                    IntVec3 c = anchor + extraOffsets[i];
                    if ((uint)c.x >= (uint)mapSize.x || (uint)c.z >= (uint)mapSize.z || !isCellOpenGround(c))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        public static int ComputeEdgeDistance(IntVec3 mapSize, IntVec3 c)
        {
            int dX = Mathf.Min(c.x, mapSize.x - 1 - c.x);
            int dZ = Mathf.Min(c.z, mapSize.z - 1 - c.z);
            return Mathf.Min(dX, dZ);
        }

        public static float ComputeMinDistanceToAnchors(IntVec3 cell, IReadOnlyList<IntVec3> colonyAnchors, IntVec3 mapSize)
        {
            if (colonyAnchors == null || colonyAnchors.Count == 0)
            {
                IntVec3 center = new IntVec3(mapSize.x / 2, 0, mapSize.z / 2);
                return cell.DistanceTo(center);
            }

            float minSq = float.MaxValue;
            for (int i = 0; i < colonyAnchors.Count; i++)
            {
                float dSq = (cell - colonyAnchors[i]).LengthHorizontalSquared;
                if (dSq < minSq)
                {
                    minSq = dSq;
                }
            }
            return Mathf.Sqrt(minSq);
        }

        /// <summary>
        /// Pure deterministic headless solver for selecting a standable open ground landing cell
        /// inside the map's outer edge band while staying far away from all colony anchors.
        /// </summary>
        public static bool TryFindColonyOutskirtsLandingCellHeadless(
            IntVec3 mapSize,
            IReadOnlyList<IntVec3> colonyAnchors,
            int minEdgeMargin,
            int maxEdgeBandDepth,
            float minDistanceFromColony,
            int padClearanceRadius,
            IReadOnlyList<IntVec3> extraFootprintOffsets,
            Func<IntVec3, bool> isCellOpenGround,
            IntVec3 preferredHint,
            uint tieBreakSeed,
            out IntVec3 landingCell)
        {
            landingCell = IntVec3.Invalid;
            if (mapSize.x <= 4 || mapSize.z <= 4 || isCellOpenGround == null)
            {
                return false;
            }

            int halfMinDim = Mathf.Min(mapSize.x, mapSize.z) / 2;
            int safeMinMargin = Mathf.Clamp(minEdgeMargin, 2, Mathf.Max(2, halfMinDim - 2));
            int safeMaxDepth = Mathf.Clamp(maxEdgeBandDepth, safeMinMargin + 1, Mathf.Max(safeMinMargin + 1, halfMinDim - 1));
            int basePad = Mathf.Clamp(padClearanceRadius, 0, 4);

            // Pass 0: Strict edge band + full pad clearance + >= minDistanceFromColony
            if (ScanEdgeBandBestCandidate(
                mapSize,
                colonyAnchors,
                safeMinMargin,
                safeMaxDepth,
                minDistanceFromColony,
                basePad,
                extraFootprintOffsets,
                isCellOpenGround,
                preferredHint,
                tieBreakSeed,
                out landingCell))
            {
                return true;
            }

            // Pass 1: Strict edge band + core 1-cell clearance + >= minDistanceFromColony * 0.75f
            int reducedPad = Mathf.Min(basePad, 1);
            if (ScanEdgeBandBestCandidate(
                mapSize,
                colonyAnchors,
                safeMinMargin,
                safeMaxDepth,
                minDistanceFromColony * 0.75f,
                reducedPad,
                null,
                isCellOpenGround,
                preferredHint,
                tieBreakSeed,
                out landingCell))
            {
                return true;
            }

            // Pass 2: Small/cramped map fallback — stay in edge band and strictly maximize distance from colony
            if (ScanEdgeBandBestCandidate(
                mapSize,
                colonyAnchors,
                Mathf.Max(2, safeMinMargin - 2),
                Mathf.Min(halfMinDim - 1, safeMaxDepth + 12),
                0f,
                0,
                null,
                isCellOpenGround,
                preferredHint,
                tieBreakSeed,
                out landingCell))
            {
                return true;
            }

            // Pass 3: Last-resort whole-map open ground maximizing distance from colony
            return ScanEdgeBandBestCandidate(
                mapSize,
                colonyAnchors,
                1,
                halfMinDim,
                0f,
                0,
                null,
                isCellOpenGround,
                preferredHint,
                tieBreakSeed,
                out landingCell);
        }

        private static bool ScanEdgeBandBestCandidate(
            IntVec3 mapSize,
            IReadOnlyList<IntVec3> colonyAnchors,
            int minEdgeMargin,
            int maxEdgeBandDepth,
            float requiredMinColonyDist,
            int padRadius,
            IReadOnlyList<IntVec3> extraOffsets,
            Func<IntVec3, bool> isCellOpenGround,
            IntVec3 preferredHint,
            uint tieBreakSeed,
            out IntVec3 bestCell)
        {
            bestCell = IntVec3.Invalid;
            float bestScore = float.MinValue;
            int step = (mapSize.x >= 160 && mapSize.z >= 160 && padRadius >= 1) ? 2 : 1;
            bool hasHint = preferredHint.IsValid
                && (uint)preferredHint.x < (uint)mapSize.x
                && (uint)preferredHint.z < (uint)mapSize.z;

            for (int z = minEdgeMargin; z < mapSize.z - minEdgeMargin; z += step)
            {
                for (int x = minEdgeMargin; x < mapSize.x - minEdgeMargin; x += step)
                {
                    IntVec3 cand = new IntVec3(x, 0, z);
                    int edgeDist = ComputeEdgeDistance(mapSize, cand);
                    if (edgeDist < minEdgeMargin || edgeDist > maxEdgeBandDepth)
                    {
                        continue;
                    }

                    float colonyDist = ComputeMinDistanceToAnchors(cand, colonyAnchors, mapSize);
                    if (colonyDist < requiredMinColonyDist)
                    {
                        continue;
                    }

                    if (!IsPadFootprintClearHeadless(mapSize, cand, padRadius, extraOffsets, isCellOpenGround))
                    {
                        continue;
                    }

                    // Favor strong separation from colony, comfortable buffer inside map edge (avoiding tight corners),
                    // and deterministic variety across raids via tieBreakSeed.
                    float cappedColonyBonus = Mathf.Min(colonyDist, Mathf.Max(requiredMinColonyDist + 36f, 85f)) * 2.4f;
                    float idealEdgeMid = (minEdgeMargin + maxEdgeBandDepth) * 0.45f;
                    float edgeComfortPenalty = Mathf.Abs(edgeDist - idealEdgeMid) * 0.55f;

                    int cornerX = Mathf.Min(x, mapSize.x - 1 - x);
                    int cornerZ = Mathf.Min(z, mapSize.z - 1 - z);
                    float extremeCornerPenalty = (cornerX < minEdgeMargin + 5 && cornerZ < minEdgeMargin + 5) ? 14f : 0f;

                    float hintBonus = 0f;
                    if (hasHint)
                    {
                        float hintDist = cand.DistanceTo(preferredHint);
                        hintBonus = Mathf.Max(0f, 18f - hintDist * 0.18f);
                    }

                    uint h = unchecked((uint)(x * 73856093) ^ (uint)(z * 19349663) ^ (tieBreakSeed * 83492791u));
                    h ^= h >> 13;
                    h *= 1274126177u;
                    h ^= h >> 16;
                    float jitter = (h & 0x3FFu) / 1023f * 16f;

                    float score = cappedColonyBonus - edgeComfortPenalty - extremeCornerPenalty + hintBonus + jitter;
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestCell = cand;
                    }
                }
            }

            return bestCell.IsValid;
        }

        public static List<IntVec3> CollectColonyAnchors(Map map)
        {
            var anchors = new List<IntVec3>(64);
            if (map == null)
            {
                return anchors;
            }

            List<Building> buildings = map.listerBuildings?.allBuildingsColonist;
            if (buildings != null && buildings.Count > 0)
            {
                int stride = Mathf.Max(1, buildings.Count / 96);
                for (int i = 0; i < buildings.Count; i += stride)
                {
                    Building b = buildings[i];
                    if (b != null && b.Spawned && b.Position.IsValid)
                    {
                        anchors.Add(b.Position);
                    }
                }
            }

            IReadOnlyList<Pawn> colonists = map.mapPawns?.FreeColonistsSpawned;
            if (colonists != null)
            {
                for (int i = 0; i < colonists.Count; i++)
                {
                    Pawn p = colonists[i];
                    if (p != null && p.Spawned && p.Position.IsValid)
                    {
                        anchors.Add(p.Position);
                    }
                }
            }

            if (Faction.OfPlayerSilentFail != null && map.mapPawns != null)
            {
                IReadOnlyList<Pawn> playerPawns = map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayerSilentFail);
                if (playerPawns != null && playerPawns.Count > 0)
                {
                    int stride = Mathf.Max(1, playerPawns.Count / 32);
                    for (int i = 0; i < playerPawns.Count; i += stride)
                    {
                        Pawn p = playerPawns[i];
                        if (p != null && p.Spawned && p.Position.IsValid)
                        {
                            anchors.Add(p.Position);
                        }
                    }
                }
            }

            Area_Home home = map.areaManager?.Home;
            if (home != null && home.TrueCount > 0)
            {
                int stride = Mathf.Max(1, home.TrueCount / 48);
                int idx = 0;
                foreach (IntVec3 hc in home.ActiveCells)
                {
                    if ((idx++ % stride) == 0)
                    {
                        anchors.Add(hc);
                    }
                }
            }

            return anchors;
        }

        private static IntVec3 ResolveColonyReachabilityTarget(Map map, IReadOnlyList<IntVec3> anchors)
        {
            if (map == null)
            {
                return IntVec3.Invalid;
            }
            if (anchors != null)
            {
                for (int i = 0; i < anchors.Count; i++)
                {
                    IntVec3 a = anchors[i];
                    if (a.InBounds(map) && a.Standable(map))
                    {
                        return a;
                    }
                    IntVec3 near = CellFinder.StandableCellNear(a, map, 4f);
                    if (near.IsValid && near.Standable(map))
                    {
                        return near;
                    }
                }
            }
            IntVec3 center = CellFinder.StandableCellNear(map.Center, map, 16f);
            return center.IsValid ? center : IntVec3.Invalid;
        }

        public static bool TryFindColonyOutskirtsLandingCell(
            Map map,
            Pawn pawn,
            CompGiantRig rig,
            GiantEntryAnimationDef entryDef,
            IntVec3 preferredHint,
            out IntVec3 landingCell)
        {
            landingCell = IntVec3.Invalid;
            if (map == null)
            {
                return false;
            }

            List<IntVec3> colonyAnchors = CollectColonyAnchors(map);
            Area_Home homeArea = map.areaManager?.Home;
            IntVec3 reachTarget = ResolveColonyReachabilityTarget(map, colonyAnchors);
            TraverseParms reachParms = TraverseParms.For(TraverseMode.PassDoors, Danger.Deadly);

            int minMargin = entryDef?.minEdgeMarginCells ?? 6;
            int maxDepth = entryDef?.maxEdgeBandDepthCells ?? 28;
            float minColonyDist = entryDef?.minDistanceFromColony ?? 42f;
            int padRadius = Mathf.Clamp((rig?.RigDef?.coreClearanceRadius ?? 1) + 1, 1, 3);
            IReadOnlyList<IntVec3> extraOffsets = rig?.Footprint?.LandingCollisionOffsets;
            uint seed = unchecked((uint)((pawn?.thingIDNumber ?? 17) * 2654435761u) ^ (uint)(Find.TickManager?.TicksGame ?? 1));

            bool CellOpenAndReachable(IntVec3 c)
            {
                if (!IsStrictOpenGroundCell(map, pawn, rig, c, homeArea, requireUnroofed: true))
                {
                    return false;
                }
                if (reachTarget.IsValid && map.reachability != null && !map.reachability.CanReach(c, reachTarget, PathEndMode.OnCell, reachParms))
                {
                    return false;
                }
                return true;
            }

            if (TryFindColonyOutskirtsLandingCellHeadless(
                map.Size,
                colonyAnchors,
                minMargin,
                maxDepth,
                minColonyDist,
                padRadius,
                extraOffsets,
                CellOpenAndReachable,
                preferredHint,
                seed,
                out landingCell))
            {
                return true;
            }

            // Relax reachability only if map is entirely walled off with no doors
            return TryFindColonyOutskirtsLandingCellHeadless(
                map.Size,
                colonyAnchors,
                minMargin,
                maxDepth,
                minColonyDist * 0.5f,
                Mathf.Min(1, padRadius),
                null,
                c => IsStrictOpenGroundCell(map, pawn, rig, c, homeArea: null, requireUnroofed: true),
                preferredHint,
                seed,
                out landingCell);
        }

        public static IntVec3 ResolveGuaranteedGroundLandingCell(
            Map map,
            Pawn pawn,
            CompGiantRig rig,
            IntVec3 requestedCell,
            GiantEntryAnimationDef entryDef)
        {
            if (map == null)
            {
                return requestedCell;
            }

            GiantEntryLandingZone zone = entryDef?.landingZone ?? GiantEntryLandingZone.ColonyOutskirtsEdge;
            if (zone == GiantEntryLandingZone.ColonyOutskirtsEdge)
            {
                if (TryFindColonyOutskirtsLandingCell(map, pawn, rig, entryDef, requestedCell, out IntVec3 outskirtsCell))
                {
                    return outskirtsCell;
                }
            }
            else if (zone == GiantEntryLandingZone.MapEdge)
            {
                var emptyAnchors = Array.Empty<IntVec3>();
                int minMargin = entryDef?.minEdgeMarginCells ?? 6;
                int maxDepth = entryDef?.maxEdgeBandDepthCells ?? 26;
                int padRadius = Mathf.Clamp(rig?.RigDef?.coreClearanceRadius ?? 1, 1, 3);
                uint seed = unchecked((uint)((pawn?.thingIDNumber ?? 31) * 2246822519u));
                if (TryFindColonyOutskirtsLandingCellHeadless(
                    map.Size,
                    emptyAnchors,
                    minMargin,
                    maxDepth,
                    0f,
                    padRadius,
                    rig?.Footprint?.LandingCollisionOffsets,
                    c => IsStrictOpenGroundCell(map, pawn, rig, c, homeArea: null, requireUnroofed: true),
                    requestedCell,
                    seed,
                    out IntVec3 edgeCell))
                {
                    return edgeCell;
                }
            }

            IntVec3 origin = requestedCell.IsValid && requestedCell.InBounds(map) ? requestedCell : map.Center;
            int clearRadius = Mathf.Clamp(rig?.RigDef?.coreClearanceRadius ?? 1, 0, 3);
            if (SafeLandingSpotResolver.TryResolveSafeLandingCellHeadless(
                map.Size,
                origin,
                rig?.Footprint?.LandingCollisionOffsets,
                c => IsPadFootprintClearHeadless(map.Size, c, clearRadius, null, cell => IsStrictOpenGroundCell(map, pawn, rig, cell, homeArea: null, requireUnroofed: true)),
                32,
                out IntVec3 nearOpen))
            {
                return nearOpen;
            }

            return EnsureFinalTouchdownGroundCell(map, pawn, rig, origin, entryDef);
        }

        public static IntVec3 EnsureFinalTouchdownGroundCell(
            Map map,
            Pawn pawn,
            CompGiantRig rig,
            IntVec3 candidate,
            GiantEntryAnimationDef entryDef)
        {
            if (map == null)
            {
                return candidate;
            }

            IntVec3 start = candidate.IsValid && candidate.InBounds(map) ? candidate : map.Center;
            if (IsStrictOpenGroundCell(map, pawn, rig, start, homeArea: null, requireUnroofed: true))
            {
                int r = Mathf.Clamp(rig?.RigDef?.coreClearanceRadius ?? 1, 0, 2);
                if (IsPadFootprintClearHeadless(map.Size, start, r, null, c => IsStrictOpenGroundCell(map, pawn, rig, c, homeArea: null, requireUnroofed: true)))
                {
                    return start;
                }
            }

            if (SafeLandingSpotResolver.TryResolveSafeLandingCellHeadless(
                map.Size,
                start,
                rig?.Footprint?.LandingCollisionOffsets,
                c => IsStrictOpenGroundCell(map, pawn, rig, c, homeArea: null, requireUnroofed: true),
                32,
                out IntVec3 unroofedGround))
            {
                return unroofedGround;
            }

            if (SafeLandingSpotResolver.TryResolveSafeLandingCell(map, pawn, rig, start, 32, out IntVec3 anyStandableGround))
            {
                return anyStandableGround;
            }

            IntVec3 fallback = CellFinder.StandableCellNear(start, map, 40f, c => IsTerrainSolidDryGround(map.terrainGrid?.TerrainAt(c)));
            if (fallback.IsValid)
            {
                return fallback;
            }

            fallback = CellFinder.StandableCellNear(map.Center, map, 60f);
            return fallback.IsValid ? fallback : start;
        }

        public static bool TrySpawnWithEntryAnimation(
            Pawn pawn,
            IntVec3 requestedCell,
            Map map,
            Rot4 rot,
            out Skyfaller_GiantEntryIncoming skyfaller,
            GiantEntryAnimationDef overrideEntry = null)
        {
            skyfaller = null;
            if (pawn == null || map == null || pawn.Destroyed || pawn.Dead)
            {
                return false;
            }

            CompGiantRig rig = GiantFastLookup.TryGetRig(pawn);
            if (rig == null)
            {
                return false;
            }

            GiantEntryAnimationDef entryDef = overrideEntry ?? GiantCreatureDef.ResolveEntryAnimation(pawn, rig);
            if (entryDef == null || !entryDef.enabled)
            {
                return false;
            }

            ThingDef skyfallerThingDef = entryDef.skyfallerDef
                ?? DefDatabase<ThingDef>.GetNamedSilentFail("GCF_Skyfaller_GiantEntryIncoming");
            if (skyfallerThingDef == null)
            {
                return false;
            }

            if (pawn.Spawned)
            {
                pawn.DeSpawn(DestroyMode.Vanish);
            }

            IntVec3 landingCell = ResolveGuaranteedGroundLandingCell(map, pawn, rig, requestedCell, entryDef);
            if (!landingCell.IsValid || !landingCell.InBounds(map))
            {
                return false;
            }

            if (!(ThingMaker.MakeThing(skyfallerThingDef) is Skyfaller_GiantEntryIncoming created))
            {
                return false;
            }

            GiantCreatureDef creatureDef = GiantCreatureDef.TryGetFor(pawn, rig);
            created.ConfigureEntry(pawn, rig, creatureDef, entryDef, map, landingCell, rot);
            if (!created.innerContainer.TryAddOrTransfer(pawn, canMergeWithExistingStacks: false))
            {
                return false;
            }

            using (EnterBypassScope())
            {
                GenSpawn.Spawn(created, landingCell, map, Rot4.FromAngleFlat(created.CurrentHeadingDeg), WipeMode.Vanish);
            }

            GiantEntryMotionOverrideProvider.Register(pawn, created);
            skyfaller = created;
            return true;
        }
    }

    /// <summary>
    /// Off-map incoming Skyfaller carrier for GiantCreatureFramework entry animations.
    /// Holds the giant Pawn inside <see cref="Skyfaller.innerContainer"/> so the giant is strictly
    /// NOT on the map (<c>pawn.Spawned == false</c>, untargetable, absent from mapPawns/attackTargetsCache/BossHUD)
    /// throughout its descent, then guarantees grounded touchdown on valid standable terrain in <see cref="Impact"/>.
    /// </summary>
    public class Skyfaller_GiantEntryIncoming : Skyfaller
    {
        private GiantCreatureDef creatureDef;
        private Vector2 startGroundXZ;
        private Vector2 endGroundXZ;
        private Vector2 currentGroundXZ;
        private Vector2 currentVisualXZ;
        private float startAltitudeCells = 16f;
        private float currentAltitudeCells = 16f;
        private float headingDeg;
        private int totalDurationTicks = 135;
        private int elapsedEntryTicks;
        private bool approachSoundPlayed;
        private bool configured;
        private int trajectoryVersion;
        private GiantEntryStyle trajectoryStyle;
        private Vector2 trajectoryCenter;
        private float trajectoryHalfWidth;
        private float trajectoryDirection = 1f;
        private GiantEntryTrajectory trajectory;
        private float currentBankDeg;
        private float currentPitchDeg;
        private GiantEntryFlightPhase currentPhase;

        public Pawn ContainedGiantPawn =>
            innerContainer != null && innerContainer.Count > 0 ? innerContainer[0] as Pawn : null;

        public float CurrentHeadingDeg => headingDeg;
        public float CurrentAltitudeCells => currentAltitudeCells;
        public float CurrentBankDeg => currentBankDeg;
        public float CurrentPitchDeg => currentPitchDeg;
        public GiantEntryFlightPhase CurrentEntryPhase => currentPhase;
        public int ElapsedEntryTicks => elapsedEntryTicks;
        public int TotalEntryTicks => totalDurationTicks;

        public float CurrentHeightRatio01 =>
            startAltitudeCells > 0.05f ? Mathf.Clamp01(currentAltitudeCells / startAltitudeCells) : 0f;

        public Vector3 CurrentGroundWorldPos =>
            new Vector3(currentGroundXZ.x, 0f, currentGroundXZ.y);

        public Vector3 CurrentAirborneWorldPos =>
            new Vector3(currentVisualXZ.x, CompGiantRig.HighAirborneBaseAltitudeY, currentVisualXZ.y);

        private GiantEntryAnimationDef ResolveEntryDef(Pawn pawn, CompGiantRig rig)
        {
            if (creatureDef?.entryAnimation != null)
            {
                return creatureDef.entryAnimation;
            }
            return GiantCreatureDef.ResolveEntryAnimation(pawn, rig);
        }

        public void ConfigureEntry(
            Pawn pawn,
            CompGiantRig rig,
            GiantCreatureDef ownerCreatureDef,
            GiantEntryAnimationDef entryDef,
            Map map,
            IntVec3 landingCell,
            Rot4 fallbackRot)
        {
            creatureDef = ownerCreatureDef;
            totalDurationTicks = Mathf.Max(20, entryDef?.durationTicks ?? 135);
            ticksToImpact = totalDurationTicks;
            elapsedEntryTicks = 0;
            approachSoundPlayed = false;

            Vector3 landWorld = landingCell.ToVector3Shifted();
            endGroundXZ = new Vector2(landWorld.x, landWorld.z);

            IntVec3 mapSize = map.Size;
            float dW = landWorld.x;
            float dE = mapSize.x - landWorld.x;
            float dS = landWorld.z;
            float dN = mapSize.z - landWorld.z;

            Vector2 outwardEdgeDir = new Vector2(-1f, 0f);
            float minD = dW;
            if (dE < minD) { minD = dE; outwardEdgeDir = new Vector2(1f, 0f); }
            if (dS < minD) { minD = dS; outwardEdgeDir = new Vector2(0f, -1f); }
            if (dN < minD) { outwardEdgeDir = new Vector2(0f, 1f); }

            // Add slight natural diagonal angle toward map interior
            Vector2 toCenter = new Vector2(mapSize.x * 0.5f - endGroundXZ.x, mapSize.z * 0.5f - endGroundXZ.y);
            Vector2 approachOutward = toCenter.sqrMagnitude > 4f
                ? (outwardEdgeDir * 0.72f - toCenter.normalized * 0.28f).normalized
                : outwardEdgeDir;

            float horizOffset = entryDef != null ? Mathf.Max(0f, entryDef.startOffsetCells) : 22f;
            if (entryDef != null && entryDef.style == GiantEntryStyle.DropPod)
            {
                horizOffset = Mathf.Min(horizOffset, 3.5f);
            }
            startGroundXZ = endGroundXZ + approachOutward * horizOffset;
            currentGroundXZ = startGroundXZ;

            startAltitudeCells = Mathf.Max(2f, entryDef?.startAltitudeCells ?? 16f);
            currentAltitudeCells = startAltitudeCells;
            currentVisualXZ = currentGroundXZ + new Vector2(0f, currentAltitudeCells);

            Vector2 flightDir = endGroundXZ - startGroundXZ;
            if (flightDir.sqrMagnitude > 0.04f)
            {
                headingDeg = SkeletalKinematics.NormalizeAngle360(Mathf.Atan2(flightDir.x, flightDir.y) * Mathf.Rad2Deg);
            }
            else if (toCenter.sqrMagnitude > 0.25f)
            {
                headingDeg = SkeletalKinematics.NormalizeAngle360(Mathf.Atan2(toCenter.x, toCenter.y) * Mathf.Rad2Deg);
            }
            else
            {
                headingDeg = fallbackRot.IsValid ? fallbackRot.AsAngle : 180f;
            }

            if (entryDef?.style == GiantEntryStyle.SupersonicComet || entryDef?.style == GiantEntryStyle.FlybyReturn)
            {
                trajectoryVersion = 1;
                trajectoryStyle = entryDef.style;
                trajectoryCenter = endGroundXZ;
                trajectoryHalfWidth = Mathf.Max(28f, entryDef.startOffsetCells);
                if (map == Find.CurrentMap && Find.CameraDriver != null)
                {
                    CellRect view = Find.CameraDriver.CurrentViewRect;
                    trajectoryCenter = new Vector2((view.minX + view.maxX + 1) * .5f, (view.minZ + view.maxZ + 1) * .5f);
                    trajectoryHalfWidth = Mathf.Max(trajectoryHalfWidth, view.Width * .5f + 14f);
                }
                trajectoryDirection = (pawn.thingIDNumber & 1) == 0 ? 1f : -1f;
                UpdateTrajectoryKinematics(entryDef, out _);
                startGroundXZ = currentGroundXZ;
            }

            if (pawn != null)
            {
                pawn.Rotation = Rot4.FromAngleFlat(headingDeg);
            }
            configured = true;
            rig?.PrepareOffMapEntryAnimation(entryDef, headingDeg);
        }

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            int savedTicks = ticksToImpact;
            bool wasConfigured = configured;
            base.SpawnSetup(map, respawningAfterLoad);

            if (wasConfigured && !respawningAfterLoad && savedTicks > 0)
            {
                ticksToImpact = savedTicks;
            }

            Pawn pawn = ContainedGiantPawn;
            if (pawn != null)
            {
                CompGiantRig rig = GiantFastLookup.TryGetRig(pawn);
                if (rig != null)
                {
                    GiantFastLookup.Register(pawn, rig);
                }
                GiantEntryMotionOverrideProvider.Register(pawn, this);
                if (respawningAfterLoad && rig != null)
                {
                    GiantEntryAnimationDef entryDef = ResolveEntryDef(pawn, rig);
                    UpdateTrajectoryKinematics(entryDef, out _);
                    rig.StepOffMapEntryAnimationTick(entryDef, headingDeg, elapsedEntryTicks, totalDurationTicks, ticksToImpact, 0f,
                        currentBankDeg, currentPitchDeg, currentPhase);
                }
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Defs.Look(ref creatureDef, "gcf_entryCreatureDef");
            Scribe_Values.Look(ref startGroundXZ, "gcf_entryStartXZ", Vector2.zero);
            Scribe_Values.Look(ref endGroundXZ, "gcf_entryEndXZ", Vector2.zero);
            Scribe_Values.Look(ref currentGroundXZ, "gcf_entryCurGroundXZ", Vector2.zero);
            Scribe_Values.Look(ref currentVisualXZ, "gcf_entryCurVisXZ", Vector2.zero);
            Scribe_Values.Look(ref startAltitudeCells, "gcf_entryStartAlt", 16f);
            Scribe_Values.Look(ref currentAltitudeCells, "gcf_entryCurAlt", 16f);
            Scribe_Values.Look(ref headingDeg, "gcf_entryHeadingDeg", 180f);
            Scribe_Values.Look(ref totalDurationTicks, "gcf_entryTotalDur", 135);
            Scribe_Values.Look(ref elapsedEntryTicks, "gcf_entryElapsed", 0);
            Scribe_Values.Look(ref approachSoundPlayed, "gcf_entryApproachSound", defaultValue: false);
            Scribe_Values.Look(ref configured, "gcf_entryConfigured", defaultValue: false);
            Scribe_Values.Look(ref trajectoryVersion, "gcf_entryTrajectoryVersion", 0);
            Scribe_Values.Look(ref trajectoryStyle, "gcf_entryTrajectoryStyle", GiantEntryStyle.SkyDescent);
            Scribe_Values.Look(ref trajectoryCenter, "gcf_entryTrajectoryCenter", Vector2.zero);
            Scribe_Values.Look(ref trajectoryHalfWidth, "gcf_entryTrajectoryHalfWidth", 28f);
            Scribe_Values.Look(ref trajectoryDirection, "gcf_entryTrajectoryDirection", 1f);
        }

        private void UpdateTrajectoryKinematics(GiantEntryAnimationDef entryDef, out float movedGroundCells)
        {
            int dur = Mathf.Max(1, totalDurationTicks);
            float t = Mathf.Clamp01((float)elapsedEntryTicks / dur);

            if (trajectoryVersion > 0)
            {
                trajectory ??= new GiantEntryTrajectory(trajectoryStyle, trajectoryCenter, endGroundXZ,
                    trajectoryHalfWidth, startAltitudeCells, trajectoryDirection);
                GiantEntryTrajectory.Sample sample = trajectory.Evaluate(t);
                movedGroundCells = Vector2.Distance(currentGroundXZ, sample.Ground);
                currentGroundXZ = sample.Ground;
                currentAltitudeCells = sample.Height;
                currentVisualXZ = sample.Ground + new Vector2(0, sample.Height);
                headingDeg = sample.Heading;
                currentBankDeg = sample.Bank;
                currentPitchDeg = sample.Pitch;
                currentPhase = sample.Phase;
                return;
            }

            float horizEase;
            float altEase;
            if (entryDef != null && entryDef.style == GiantEntryStyle.SupersonicComet)
            {
                // High-speed supersonic streak followed by sharp dragon-jet flare right above landing zone
                horizEase = 1f - Mathf.Pow(1f - t, 2.75f);
                altEase = 1f - Mathf.Pow(1f - t, 2.25f);
            }
            else if (entryDef != null && entryDef.style == GiantEntryStyle.DropPod)
            {
                horizEase = t;
                altEase = t * t * (3f - 2f * t);
            }
            else
            {
                // Swooping aerial descent with smooth braking flare onto ground
                horizEase = 1f - Mathf.Pow(1f - t, 2.15f);
                altEase = 1f - Mathf.Pow(1f - t, 1.75f);
            }

            Vector2 prevGround = currentGroundXZ;
            currentGroundXZ = Vector2.Lerp(startGroundXZ, endGroundXZ, horizEase);
            currentAltitudeCells = startAltitudeCells * (1f - altEase);
            currentVisualXZ = currentGroundXZ + new Vector2(0f, currentAltitudeCells);
            movedGroundCells = Vector2.Distance(prevGround, currentGroundXZ);
        }

        protected override void Tick()
        {
            Pawn pawn = ContainedGiantPawn;
            if (pawn == null || pawn.Destroyed)
            {
                if (!Destroyed)
                {
                    Destroy(DestroyMode.Vanish);
                }
                return;
            }

            GiantEntryMotionOverrideProvider.Register(pawn, this);
            CompGiantRig rig = GiantFastLookup.TryGetRig(pawn);
            GiantEntryAnimationDef entryDef = ResolveEntryDef(pawn, rig);

            elapsedEntryTicks++;
            UpdateTrajectoryKinematics(entryDef, out float movedCells);

            if (rig != null)
            {
                rig.StepOffMapEntryAnimationTick(
                    entryDef,
                    headingDeg,
                    elapsedEntryTicks,
                    totalDurationTicks,
                    Mathf.Max(0, ticksToImpact - 1),
                    movedCells,
                    currentBankDeg, currentPitchDeg, currentPhase);
            }

            Map map = Map;
            if (map != null && entryDef != null)
            {
                if (!approachSoundPlayed
                    && entryDef.approachSoundDef != null
                    && ticksToImpact <= Mathf.Max(1, entryDef.approachSoundTicksBeforeImpact))
                {
                    approachSoundPlayed = true;
                    entryDef.approachSoundDef.PlayOneShot(new TargetInfo(Position, map));
                }

            }

            // Base Skyfaller.Tick decrements ticksToImpact and invokes Impact() at <= 0
            base.Tick();
        }

        public override void DynamicDrawPhaseAt(DrawPhase phase, Vector3 drawLoc, bool flip = false)
        {
            Pawn pawn = ContainedGiantPawn;
            if (pawn != null && !pawn.Destroyed)
            {
                GiantEntryMotionOverrideProvider.Register(pawn, this);
                CompGiantRig rig = GiantFastLookup.TryGetRig(pawn);
                GiantEntryAnimationDef entryDef = ResolveEntryDef(pawn, rig);
                bool concealedInDropPod = entryDef != null && entryDef.style == GiantEntryStyle.DropPod && ticksToImpact > 14;

                if (!concealedInDropPod)
                {
                    if (phase == DrawPhase.EnsureInitialized && rig != null)
                    {
                        rig.FlushPendingDynamicMeshesOnMainThread(ignoreViewportCull: true);
                    }
                    pawn.Rotation = Rot4.FromAngleFlat(headingDeg);
                    pawn.DynamicDrawPhaseAt(phase, CurrentAirborneWorldPos, false);
                }
            }

            base.DynamicDrawPhaseAt(phase, drawLoc, flip);
        }

        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            Pawn pawn = ContainedGiantPawn;
            if (pawn == null || pawn.Destroyed)
            {
                return;
            }

            CompGiantRig rig = GiantFastLookup.TryGetRig(pawn);
            GiantEntryAnimationDef entryDef = ResolveEntryDef(pawn, rig);

            if (rig != null)
            {
                rig.DrawOffMapEntryShadow(CurrentGroundWorldPos, headingDeg, CurrentHeightRatio01);
            }
            else
            {
                DrawDropSpotShadow();
            }

            if (entryDef != null && entryDef.style == GiantEntryStyle.DropPod && ticksToImpact > 14)
            {
                Vector3 podPos = CurrentAirborneWorldPos;
                Graphic podGraphic = GraphicDatabase.Get<Graphic_Single>(
                    "Things/Special/DropPod",
                    ShaderDatabase.Cutout,
                    new Vector2(4.2f, 4.2f),
                    Color.white);
                podGraphic?.Draw(podPos, Rot4.North, this, 0f);
            }
        }

        protected override void Impact()
        {
            Map map = Map;
            Pawn pawn = ContainedGiantPawn;
            if (pawn != null)
            {
                GiantEntryMotionOverrideProvider.Unregister(pawn, this);
                CompGiantRig rig = GiantFastLookup.TryGetRig(pawn);
                GiantEntryAnimationDef entryDef = ResolveEntryDef(pawn, rig);

                innerContainer.Remove(pawn);

                if (map != null && !pawn.Destroyed)
                {
                    IntVec3 groundCell = GiantEntryUtility.EnsureFinalTouchdownGroundCell(map, pawn, rig, Position, entryDef);
                    Rot4 landRot = Rot4.FromAngleFlat(headingDeg);
                    using (GiantEntryUtility.EnterBypassScope())
                    {
                        GenSpawn.Spawn(pawn, groundCell, map, landRot, WipeMode.Vanish);
                    }
                    pawn.Rotation = landRot;
                    rig?.CompleteOffMapEntryTouchdown(entryDef, headingDeg);
                    Find.MusicManagerPlay?.CheckTransitions();
                }
            }

            if (!Destroyed)
            {
                Destroy(DestroyMode.Vanish);
            }
        }

        public override void Destroy(DestroyMode mode = DestroyMode.Vanish)
        {
            Pawn pawn = ContainedGiantPawn;
            if (pawn != null)
            {
                GiantEntryMotionOverrideProvider.Unregister(pawn, this);
            }
            base.Destroy(mode);
        }
    }

    [HarmonyPatch(typeof(GenSpawn), nameof(GenSpawn.Spawn),
        new[] { typeof(Thing), typeof(IntVec3), typeof(Map), typeof(Rot4), typeof(WipeMode), typeof(bool), typeof(bool) })]
    internal static class HarmonyPatches_GiantEntry
    {
        [HarmonyPrefix]
        public static bool GenSpawn_Spawn_Prefix(
            Thing newThing,
            IntVec3 loc,
            Map map,
            Rot4 rot,
            bool respawningAfterLoad,
            ref Thing __result)
        {
            if (GiantEntryUtility.IsInBypassScope
                || respawningAfterLoad
                || !(newThing is Pawn pawn)
                || map == null
                || Current.ProgramState != ProgramState.Playing
                || MapGenerator.mapBeingGenerated == map
                || GiantArenaService.IsArenaActive)
            {
                return true;
            }

            if (pawn.Dead || pawn.Downed || !GiantFastLookup.MightBeGiant(pawn))
            {
                return true;
            }

            CompGiantRig rig = GiantFastLookup.TryGetRig(pawn);
            if (rig == null || rig.HasCompletedEntryAnimation)
            {
                return true;
            }

            GiantEntryAnimationDef entryDef = GiantCreatureDef.ResolveEntryAnimation(pawn, rig);
            if (entryDef == null || !entryDef.enabled || !entryDef.autoTriggerOnLiveMapSpawn)
            {
                return true;
            }

            if (pawn.Faction != null && pawn.Faction == Faction.OfPlayerSilentFail && !entryDef.triggerForPlayerFaction)
            {
                return true;
            }

            if (GiantEntryUtility.TrySpawnWithEntryAnimation(pawn, loc, map, rot, out _, entryDef))
            {
                __result = pawn;
                return false;
            }

            return true;
        }
    }
}
