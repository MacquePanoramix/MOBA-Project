using System;
using System.Collections.Generic;
using UnityEngine;

namespace Moba.LaneSlice
{
    [Serializable]
    public struct BotPingMessage
    {
        public int id;
        public BotPingKind kind;
        public int senderHeroId;
        public string laneId;
        public Vector2 location;
        public int targetId;
        public float confidence;
        public float createdTime;
        public float expiresTime;
    }

    public sealed class BotTeamCampRecord
    {
        public string campId = string.Empty;
        public bool expectedAlive = true;
        public float lastObservedTime = -999f;
        public float estimatedRespawnTime;
    }

    public sealed class BotTeamClaim
    {
        public int heroId;
        public float expiresTime;
    }

    /// <summary>
    /// Strictly Fog-of-War legal shared team camp observations &amp; soft intent claims.
    /// Updated ONLY by allied observations and public respawn timers; never reads enemy FoW state.
    /// </summary>
    public sealed class BotTeamSharedMemory
    {
        private readonly Dictionary<string, BotTeamCampRecord> camps =
            new Dictionary<string, BotTeamCampRecord>(StringComparer.Ordinal);
        private readonly Dictionary<string, BotTeamClaim> claims =
            new Dictionary<string, BotTeamClaim>(StringComparer.Ordinal);

        public void ReportCampObservation(string campId, bool alive, float observedTime, float estimatedRespawnTime)
        {
            if (string.IsNullOrEmpty(campId)) return;
            if (!camps.TryGetValue(campId, out BotTeamCampRecord rec))
            {
                rec = new BotTeamCampRecord { campId = campId };
                camps[campId] = rec;
            }
            if (observedTime >= rec.lastObservedTime)
            {
                rec.expectedAlive = alive;
                rec.lastObservedTime = observedTime;
                rec.estimatedRespawnTime = estimatedRespawnTime;
            }
        }

        public bool TryGetCampObservation(string campId, out BotTeamCampRecord rec)
        {
            if (string.IsNullOrEmpty(campId))
            {
                rec = null;
                return false;
            }
            return camps.TryGetValue(campId, out rec);
        }

        public void SetClaim(string claimKey, int heroId, float now, float ttlSeconds = 4.5f)
        {
            if (string.IsNullOrEmpty(claimKey) || heroId <= 0) return;
            claims[claimKey] = new BotTeamClaim
            {
                heroId = heroId,
                expiresTime = now + Mathf.Clamp(ttlSeconds, 1.0f, 12.0f),
            };
        }

        public int GetActiveClaimant(string claimKey, float now)
        {
            if (string.IsNullOrEmpty(claimKey)) return 0;
            if (!claims.TryGetValue(claimKey, out BotTeamClaim claim)) return 0;
            if (now >= claim.expiresTime)
            {
                claims.Remove(claimKey);
                return 0;
            }
            return claim.heroId;
        }
    }

    /// <summary>
    /// Decentralized team ping & intent bus (one bus per team).
    /// Bots emit bounded, decaying player-like pings and independently evaluate whether to cooperate.
    /// Zero omniscient global commander state.
    /// </summary>
    public sealed class BotTeamCommBus
    {
        public const float DefaultCooldownSeconds = 4.0f;
        public const float DefaultTtlSeconds = 10.0f;

        private readonly List<BotPingMessage> activePings = new List<BotPingMessage>(24);
        private readonly Dictionary<long, float> lastSenderKindEmitTime = new Dictionary<long, float>();
        private readonly BotTeamSharedMemory sharedMemory = new BotTeamSharedMemory();
        private int nextPingId = 1;

        public LaneTeam Team { get; }
        public BotTeamSharedMemory SharedMemory => sharedMemory;

        public BotTeamCommBus(LaneTeam team)
        {
            Team = team;
        }

        public bool TryEmitPing(
            int senderHeroId,
            BotPingKind kind,
            Vector2 location,
            float now,
            string laneId = "",
            int targetId = 0,
            float confidence = 1f,
            float ttlSeconds = DefaultTtlSeconds,
            float spamCooldownSeconds = DefaultCooldownSeconds)
        {
            if (senderHeroId <= 0) return false;
            PruneExpired(now);

            long key = ((long)senderHeroId << 8) | (uint)kind;
            if (lastSenderKindEmitTime.TryGetValue(key, out float prevTime) &&
                now - prevTime < Mathf.Max(0.5f, spamCooldownSeconds))
            {
                return false;
            }

            // Prevent cross-sender spatial ping storms for identical intent near the same spot
            for (int i = 0; i < activePings.Count; i++)
            {
                BotPingMessage existing = activePings[i];
                if (existing.kind == kind &&
                    now - existing.createdTime < 3.5f &&
                    (existing.location - location).sqrMagnitude <= 64f)
                {
                    return false;
                }
            }

            lastSenderKindEmitTime[key] = now;
            activePings.Add(new BotPingMessage
            {
                id = nextPingId++,
                kind = kind,
                senderHeroId = senderHeroId,
                laneId = laneId ?? string.Empty,
                location = location,
                targetId = targetId,
                confidence = Mathf.Clamp01(confidence),
                createdTime = now,
                expiresTime = now + Mathf.Clamp(ttlSeconds, 2.5f, 20.0f),
            });
            return true;
        }

        public void PruneExpired(float now)
        {
            for (int i = activePings.Count - 1; i >= 0; i--)
            {
                if (now >= activePings[i].expiresTime)
                {
                    activePings.RemoveAt(i);
                }
            }
        }

        public int GetActivePings(float now, List<BotPingMessage> dst)
        {
            PruneExpired(now);
            dst.Clear();
            for (int i = 0; i < activePings.Count; i++)
            {
                dst.Add(activePings[i]);
            }
            return dst.Count;
        }

        public int ActiveCount(float now)
        {
            PruneExpired(now);
            return activePings.Count;
        }
    }
}
