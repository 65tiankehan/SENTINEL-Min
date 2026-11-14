using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace SentinelMin.Core
{
    public sealed class BotSpawnPositionResolver
    {
        private const float FormationRadius = 5f;
        private const float SampleRadius = 2.5f;
        private const float MinimumSpacing = 2.25f;
        private const float MinimumPlayerDistance = 3f;
        private const float MaximumPlayerDistance = 8f;

        private readonly Action<string> _log;

        public BotSpawnPositionResolver(
            Action<string> log = null)
        {
            _log = log;
        }

        public IReadOnlyList<Vector3> Resolve(
            Component player,
            int count)
        {
            if (player == null)
                throw new ArgumentNullException(nameof(player));
            if (count < 1 || count > 3)
                throw new ArgumentOutOfRangeException(nameof(count));

            Vector3 playerPosition = player.transform.position;
            Vector3 right = player.transform.right;
            right.y = 0f;
            right.Normalize();
            Vector3 forward = player.transform.forward;
            forward.y = 0f;
            forward.Normalize();

            _log?.Invoke(
                "[BotSpawn] position resolve " +
                $"thread={System.Threading.Thread.CurrentThread.ManagedThreadId} " +
                $"syncContext={System.Threading.SynchronizationContext.Current?.GetType().Name ?? "null"} " +
                $"player={playerPosition}");

            BotSpawnAnchorSearchResult anchorSearch =
                BotSpawnPositionSearch.FindNearestAnchorOrPlayer(
                    ToSearchPoint(playerPosition),
                    ToSearchPoint(right),
                    ToSearchPoint(forward),
                    TrySampleAnchor);

            Vector3 navPlayerPosition =
                ToVector3(anchorSearch.Position);
            if (anchorSearch.UsesNativeFallback)
            {
                _log?.Invoke(
                    "[BotSpawn] navmesh unavailable; " +
                    "using EFT native player-relative positions " +
                    $"attempts={anchorSearch.AttemptCount} " +
                    $"hits={anchorSearch.SampleHitCount}");
            }
            else
            {
                _log?.Invoke(
                    "[BotSpawn] navmesh anchor valid " +
                    $"pos={navPlayerPosition} " +
                    $"distance={anchorSearch.DistanceFromPlayer:0.00} " +
                    $"attempts={anchorSearch.AttemptCount} " +
                    $"hits={anchorSearch.SampleHitCount}");
            }

            var positions = new List<Vector3>(count);
            for (int i = 0; i < count; i++)
            {
                BotSpawnOffset offset =
                    BotSpawnFormation.GetOffset(
                        i,
                        count,
                        FormationRadius);
                Vector3 desired =
                    playerPosition +
                    right * offset.X +
                    forward * offset.Z;

                Vector3 resolved;
                if (anchorSearch.UsesNativeFallback)
                {
                    resolved = desired;
                    _log?.Invoke(
                        "[BotSpawn] native position fallback " +
                        $"index={i} pos={resolved}");
                }
                else if (!TryResolveCandidate(
                             navPlayerPosition,
                             playerPosition,
                             right,
                             forward,
                             desired,
                             positions,
                             out resolved,
                             out string source))
                {
                    resolved = desired;
                    _log?.Invoke(
                        "[BotSpawn] native position fallback " +
                        $"after sparse navmesh index={i} " +
                        $"anchorHits={anchorSearch.SampleHitCount} " +
                        $"pos={resolved}");
                }
                else
                {
                    _log?.Invoke(
                        "[BotSpawn] navmesh position resolved " +
                        $"index={i} source={source} pos={resolved}");
                }

                positions.Add(resolved);
            }

            return positions;
        }

        private static bool TrySampleAnchor(
            BotSpawnSearchPoint candidate,
            float sampleRadius,
            out BotSpawnSearchPoint sampled)
        {
            if (NavMesh.SamplePosition(
                    ToVector3(candidate),
                    out NavMeshHit hit,
                    sampleRadius,
                    NavMesh.AllAreas))
            {
                sampled = ToSearchPoint(hit.position);
                return true;
            }

            sampled = default(BotSpawnSearchPoint);
            return false;
        }

        private static bool TryResolveCandidate(
            Vector3 navPlayerPosition,
            Vector3 playerPosition,
            Vector3 right,
            Vector3 forward,
            Vector3 desired,
            IReadOnlyList<Vector3> existing,
            out Vector3 resolved,
            out string source)
        {
            for (int attempt = 0; attempt < 8; attempt++)
            {
                float angle = attempt * 45f;
                Vector3 adjustment =
                    Quaternion.Euler(0f, angle, 0f) *
                    Vector3.forward *
                    (attempt == 0 ? 0f : 0.75f);
                Vector3 candidate = desired + adjustment;

                if (!NavMesh.SamplePosition(
                        candidate,
                        out NavMeshHit hit,
                        SampleRadius,
                        NavMesh.AllAreas))
                    continue;

                if (TryAcceptPosition(
                        navPlayerPosition,
                        playerPosition,
                        existing,
                        hit.position,
                        true,
                        out resolved))
                {
                    source = "formation";
                    return true;
                }
            }

            BotSpawnSearchPoint[] anchorCandidates =
                BotSpawnPositionSearch.CreateAnchorCandidates(
                    ToSearchPoint(navPlayerPosition),
                    ToSearchPoint(right),
                    ToSearchPoint(forward));
            for (int i = 0; i < anchorCandidates.Length; i++)
            {
                Vector3 candidate =
                    ToVector3(anchorCandidates[i]);
                Vector3 sampledPosition;

                if (i == 0)
                {
                    sampledPosition = navPlayerPosition;
                }
                else
                {
                    if (!NavMesh.SamplePosition(
                            candidate,
                            out NavMeshHit hit,
                            SampleRadius,
                            NavMesh.AllAreas))
                    {
                        continue;
                    }

                    sampledPosition = hit.position;
                }

                if (TryAcceptPosition(
                        navPlayerPosition,
                        playerPosition,
                        existing,
                        sampledPosition,
                        i != 0,
                        out resolved))
                {
                    source = i == 0
                        ? "anchor"
                        : "anchor_ring";
                    return true;
                }
            }

            resolved = default(Vector3);
            source = "none";
            return false;
        }

        private static bool TryAcceptPosition(
            Vector3 navPlayerPosition,
            Vector3 playerPosition,
            IReadOnlyList<Vector3> existing,
            Vector3 candidate,
            bool requirePath,
            out Vector3 resolved)
        {
            float playerDistance =
                Vector3.Distance(playerPosition, candidate);
            if (playerDistance < MinimumPlayerDistance ||
                playerDistance > MaximumPlayerDistance)
            {
                resolved = default(Vector3);
                return false;
            }

            for (int i = 0; i < existing.Count; i++)
            {
                if (Vector3.Distance(
                        existing[i],
                        candidate) < MinimumSpacing)
                {
                    resolved = default(Vector3);
                    return false;
                }
            }

            if (requirePath)
            {
                var path = new NavMeshPath();
                if (!NavMesh.CalculatePath(
                        navPlayerPosition,
                        candidate,
                        NavMesh.AllAreas,
                        path) ||
                    path.status != NavMeshPathStatus.PathComplete)
                {
                    resolved = default(Vector3);
                    return false;
                }
            }

            resolved = candidate;
            return true;
        }

        private static BotSpawnSearchPoint ToSearchPoint(
            Vector3 value)
        {
            return new BotSpawnSearchPoint(
                value.x,
                value.y,
                value.z);
        }

        private static Vector3 ToVector3(
            BotSpawnSearchPoint value)
        {
            return new Vector3(
                value.X,
                value.Y,
                value.Z);
        }
    }
}

