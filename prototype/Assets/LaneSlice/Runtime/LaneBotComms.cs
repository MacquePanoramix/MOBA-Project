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
        private int nextPingId = 1;

        public LaneTeam Team { get; }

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
