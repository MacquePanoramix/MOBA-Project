using System;
using System.Collections.Generic;
using Moba.LaneSlice;
using UnityEngine;

namespace MobaSimCli
{
    internal enum RewardFamilyId : byte
    {
        FamilyA_CorrectedLegacy = 0,
        FamilyB_TerminalVictory = 1,
        FamilyC_PotentialShaping = 2,
        FamilyD_ProgressiveTeamCurriculum = 3,
    }

    internal struct RewardConfigV4
    {
        public RewardFamilyId family;
        public float halfLifeSeconds; // <= 0 means undiscounted (gamma = 1.0); 300/600/1200/2400 = 5m/10m/20m/40m
        public float gaeLambda;
        public float teamRewardWeight; // 0..1 (e.g. 0.30 micro -> 0.60 lane -> 0.85 skirmish -> 1.00 full)
        public float potentialScale;
        public float outcomeRewardScale;
        public float wCoreStruct;
        public float wEconProg;
        public float wEpicBlessing;
        public float wReadiness;
        public float wLanePressure;

        public string RewardVersionTag
        {
            get
            {
                string f = family == RewardFamilyId.FamilyA_CorrectedLegacy ? "A"
                    : (family == RewardFamilyId.FamilyB_TerminalVictory ? "B"
                    : (family == RewardFamilyId.FamilyC_PotentialShaping ? "C" : "D"));
                int hl = halfLifeSeconds <= 0f ? 0 : Mathf.RoundToInt(halfLifeSeconds);
                int tw = Mathf.RoundToInt(Mathf.Clamp01(teamRewardWeight) * 100f);
                return $"v4r_{f}_hl{hl}_tw{tw}";
            }
        }

        public static RewardConfigV4 CreateFamilyA(float halfLifeSec = 1200f) => new RewardConfigV4
        {
            family = RewardFamilyId.FamilyA_CorrectedLegacy,
            halfLifeSeconds = halfLifeSec,
            gaeLambda = 0.95f,
            teamRewardWeight = 0.55f,
            potentialScale = 2.0f,
            outcomeRewardScale = 4.0f,
            wCoreStruct = 0.35f,
            wEconProg = 0.25f,
            wEpicBlessing = 0.15f,
            wReadiness = 0.15f,
            wLanePressure = 0.10f,
        };

        public static RewardConfigV4 CreateFamilyB(float halfLifeSec = 0f) => new RewardConfigV4
        {
            family = RewardFamilyId.FamilyB_TerminalVictory,
            halfLifeSeconds = halfLifeSec,
            gaeLambda = 0.96f,
            teamRewardWeight = 1.00f,
            potentialScale = 2.0f,
            outcomeRewardScale = 4.0f,
            wCoreStruct = 0.35f,
            wEconProg = 0.25f,
            wEpicBlessing = 0.15f,
            wReadiness = 0.15f,
            wLanePressure = 0.10f,
        };

        public static RewardConfigV4 CreateFamilyC(float halfLifeSec = 1200f) => new RewardConfigV4
        {
            family = RewardFamilyId.FamilyC_PotentialShaping,
            halfLifeSeconds = halfLifeSec,
            gaeLambda = 0.95f,
            teamRewardWeight = 1.00f,
            potentialScale = 2.5f,
            outcomeRewardScale = 4.0f,
            wCoreStruct = 0.35f,
            wEconProg = 0.25f,
            wEpicBlessing = 0.15f,
            wReadiness = 0.15f,
            wLanePressure = 0.10f,
        };

        public static RewardConfigV4 CreateFamilyD(float teamWeight, float halfLifeSec = 1200f) => new RewardConfigV4
        {
            family = RewardFamilyId.FamilyD_ProgressiveTeamCurriculum,
            halfLifeSeconds = halfLifeSec,
            gaeLambda = 0.95f,
            teamRewardWeight = Mathf.Clamp01(teamWeight),
            potentialScale = 2.4f,
            outcomeRewardScale = 4.0f,
            wCoreStruct = 0.35f,
            wEconProg = 0.25f,
            wEpicBlessing = 0.15f,
            wReadiness = 0.15f,
            wLanePressure = 0.10f,
        };
    }

    /// <summary>
    /// Stage 4A-R RL Reward Families (A/B/C/D), elapsed-time-aware discounting across variable decision intervals,
    /// proper final-transition / truncation bootstrapping, and outcome-free tactical counterfactual targets.
    /// </summary>
    internal static class RewardSystemV4
    {
        public static float ComputeGamma(float dtSeconds, float halfLifeSeconds)
        {
            if (halfLifeSeconds <= 0f) return 1.0f;
            float dt = Mathf.Max(0f, dtSeconds);
            if (dt <= 0f) return 1.0f;
            return Mathf.Clamp(Mathf.Pow(0.5f, dt / halfLifeSeconds), 0.50f, 1.0f);
        }

        public static float ComputePotential(in BotPotentialStateSnapshot ps, in RewardConfigV4 cfg)
        {
            float raw = cfg.wCoreStruct * ps.coreStructAdv +
                        cfg.wEconProg * ps.econProgAdv +
                        cfg.wEpicBlessing * ps.epicBlessingAdv +
                        cfg.wReadiness * ps.combatReadinessAdv +
                        cfg.wLanePressure * ps.lanePressureAdv;
            return Mathf.Clamp(raw, -1f, 1f) * cfg.potentialScale;
        }

        public static void ComputeMacroTrajectoryRewardsAndGae(
            IReadOnlyList<BotMacroDecisionSample> traj,
            BotTrajectorySink sink,
            int actorHeroId,
            float outcome,
            in RewardConfigV4 cfg,
            float[] vals,
            float terminalCriticVal,
            float[] outRewards,
            float[] outAdvantages,
            float[] outReturns)
        {
            int T = traj != null ? traj.Count : 0;
            if (T <= 0) return;

            bool truncated = sink != null && sink.WasTruncated;
            BotPotentialStateSnapshot termPot = sink != null ? sink.TerminalPotentialState : traj[T - 1].potentialState;
            float phiTerminal = ComputePotential(termPot, cfg);

            var phis = new float[T];
            var dtSteps = new float[T];
            var gammas = new float[T];

            for (int t = 0; t < T; t++)
            {
                phis[t] = ComputePotential(traj[t].potentialState, cfg);
                float dt = (t + 1 < T)
                    ? Mathf.Max(0.03f, traj[t + 1].matchTime - traj[t].matchTime)
                    : (sink != null && sink.MatchEndTime > traj[t].matchTime
                        ? (sink.MatchEndTime - traj[t].matchTime)
                        : 1.0f);
                dtSteps[t] = dt;
                gammas[t] = ComputeGamma(dt, cfg.halfLifeSeconds);
            }

            if (cfg.family == RewardFamilyId.FamilyB_TerminalVictory)
            {
                for (int t = 0; t < T - 1; t++) outRewards[t] = 0f;
                outRewards[T - 1] = truncated ? phiTerminal : outcome;
            }
            else if (cfg.family == RewardFamilyId.FamilyC_PotentialShaping)
            {
                for (int t = 0; t < T - 1; t++)
                {
                    outRewards[t] = gammas[t] * phis[t + 1] - phis[t];
                }
                float phiEnd = truncated ? phiTerminal : 0f;
                float termBase = truncated ? 0f : outcome;
                outRewards[T - 1] = termBase + gammas[T - 1] * phiEnd - phis[T - 1];
            }
            else
            {
                // FamilyA_CorrectedLegacy or FamilyD_ProgressiveTeamCurriculum
                bool isTeamCurr = cfg.family == RewardFamilyId.FamilyD_ProgressiveTeamCurriculum;
                float tw = Mathf.Clamp01(cfg.teamRewardWeight);

                for (int t = 0; t < T - 1; t++)
                {
                    BotMacroDecisionSample prev = traj[t];
                    BotMacroDecisionSample cur = traj[t + 1];
                    outRewards[t] = isTeamCurr
                        ? ComputeStepRewardFamilyD(prev, cur, phis[t], phis[t + 1], gammas[t], tw)
                        : ComputeStepRewardFamilyA(prev, cur);
                }

                // Final transition: last recorded decision -> TerminalHeroStats / TerminalPotentialState / MatchEnd
                HeroTelemetryStats termStats = default;
                bool hasTermHero = sink != null && sink.TerminalHeroStats != null &&
                                   sink.TerminalHeroStats.TryGetValue(actorHeroId, out termStats);
                float finalDelta = 0f;
                if (hasTermHero)
                {
                    BotMacroDecisionSample last = traj[T - 1];
                    float dGold = Mathf.Max(0, termStats.totalGoldEarned - last.selfTotalGold) * 0.00035f;
                    float dXp = Mathf.Max(0f, termStats.totalXpEarned - last.selfXp) * 0.00018f;
                    float dStruct = Mathf.Max(0f, termStats.TotalStructureDamage - last.selfStructDmg) * 0.00020f;
                    float dHero = Mathf.Max(0f, termStats.heroDamageEffective - last.selfHeroDmgEff) * 0.00012f;
                    int dDeaths = Mathf.Max(0, termStats.deaths - last.ownDeaths);
                    finalDelta = Mathf.Clamp(dGold + dXp + dStruct + dHero - dDeaths * 0.25f, -1.5f, 1.5f);
                }

                if (isTeamCurr)
                {
                    float shapeEnd = truncated ? (gammas[T - 1] * phiTerminal - phis[T - 1]) : (-phis[T - 1]);
                    float terminalTerm = truncated ? 0f : outcome;
                    outRewards[T - 1] = terminalTerm + tw * 0.5f * shapeEnd + (1f - tw) * finalDelta;
                }
                else
                {
                    outRewards[T - 1] = (truncated ? phiTerminal * 0.5f : outcome) + finalDelta;
                }
            }

            // Variable elapsed-time GAE backward sweep
            float gae = 0f;
            float lam = Mathf.Clamp(cfg.gaeLambda, 0.5f, 0.999f);
            for (int t = T - 1; t >= 0; t--)
            {
                float g = gammas[t];
                float nextV = (t + 1 < T) ? vals[t + 1] : (truncated ? terminalCriticVal : 0f);
                float delta = outRewards[t] + g * nextV - vals[t];
                gae = delta + g * lam * gae;
                outAdvantages[t] = gae;
                outReturns[t] = gae + vals[t];
            }
        }

        private static float ComputeStepRewardFamilyA(BotMacroDecisionSample prev, BotMacroDecisionSample cur)
        {
            // Corrected legacy reward: uses monotonic totalXpEarned and true TotalStructureDamage
            float dTeamGold = (cur.teamTotalGold - prev.teamTotalGold) * 0.00028f;
            float dTeamKills = (cur.teamKills - prev.teamKills) * 0.14f;
            float dTowers = ((prev.enemyTowersAlive - cur.enemyTowersAlive) - (prev.allyTowersAlive - cur.allyTowersAlive)) * 0.45f;
            float dTeamObj = (cur.teamObjectives - prev.teamObjectives) * 0.40f;
            float teamProg = dTeamGold + dTeamKills + dTowers + dTeamObj;

            float dSelfGold = (cur.selfTotalGold - prev.selfTotalGold) * 0.00042f;
            float dSelfXp = Math.Max(0f, cur.selfXp - prev.selfXp) * 0.00020f;
            float dSelfCs = Math.Max(0, cur.selfCs - prev.selfCs) * 0.035f;
            float dSelfStruct = Math.Max(0f, cur.selfStructDmg - prev.selfStructDmg) * 0.00022f;
            float dDeaths = Math.Max(0, cur.ownDeaths - prev.ownDeaths) * -0.30f;
            float personalProg = dSelfGold + dSelfXp + dSelfCs + dSelfStruct + dDeaths;

            return Mathf.Clamp(0.55f * teamProg + 0.45f * personalProg, -1.8f, 1.8f);
        }

        private static float ComputeStepRewardFamilyD(
            BotMacroDecisionSample prev,
            BotMacroDecisionSample cur,
            float phiPrev,
            float phiCur,
            float gamma,
            float teamWeight)
        {
            float potDelta = gamma * phiCur - phiPrev;
            int dTeamKills = Math.Max(0, cur.teamKills - prev.teamKills);
            int dEnemyKills = Math.Max(0, cur.enemyKills - prev.enemyKills);
            int dObj = Math.Max(0, cur.teamObjectives - prev.teamObjectives) - Math.Max(0, cur.enemyObjectives - prev.enemyObjectives);
            int dEnemyTowersDown = Math.Max(0, prev.enemyTowersAlive - cur.enemyTowersAlive);
            float teamSignal = potDelta + dTeamKills * 0.06f + dObj * 0.25f + dEnemyTowersDown * 0.30f;

            float dGold = Math.Max(0, cur.selfTotalGold - prev.selfTotalGold) * 0.00032f;
            float dXp = Math.Max(0f, cur.selfXp - prev.selfXp) * 0.00018f;
            float dHeroDmg = Math.Max(0f, cur.selfHeroDmgEff - prev.selfHeroDmgEff) * 0.00012f;
            float dStructDmg = Math.Max(0f, cur.selfStructDmg - prev.selfStructDmg) * 0.00022f;
            float dMonDmg = Math.Max(0f, cur.selfMonsterDmgEff - prev.selfMonsterDmgEff) * 0.00008f;
            float dHealShield = (Math.Max(0f, cur.selfHealingEff - prev.selfHealingEff) +
                                 Math.Max(0f, cur.selfShieldAbsorbed - prev.selfShieldAbsorbed) +
                                 Math.Max(0f, cur.selfDamageMitigated - prev.selfDamageMitigated) * 0.5f) * 0.00015f;
            float dUtility = Math.Max(0f, cur.selfCcSeconds - prev.selfCcSeconds) * 0.04f +
                             Math.Max(0, cur.selfWardsAction - prev.selfWardsAction) * 0.06f;

            int dDeaths = Math.Max(0, cur.ownDeaths - prev.ownDeaths);
            float deathPenalty = 0f;
            if (dDeaths > 0)
            {
                // Beneficial sacrifice distinction: heavily attenuate death penalty if team gained kills, objectives, towers, or heal/shield value
                bool beneficialSacrifice = (dTeamKills > dEnemyKills) || dObj > 0 || dEnemyTowersDown > 0 || dHealShield >= 0.025f;
                deathPenalty = dDeaths * (beneficialSacrifice ? 0.04f : 0.28f);
            }

            float personalSignal = dGold + dXp + dHeroDmg + dStructDmg + dMonDmg + dHealShield + dUtility - deathPenalty;
            return Mathf.Clamp(teamWeight * teamSignal + (1f - teamWeight) * personalSignal, -2.0f, 2.0f);
        }

        /// <summary>
        /// Computes strictly local, outcome-free, action-conditioned tactical targets for each executed
        /// tactical decision relative to counterfactual lookahead alternatives in basePlanScores13.
        /// </summary>
        public static void ComputeTacticalCounterfactualTargets(
            BotTrajectorySink sink,
            List<BotTacticalDecisionSample> outSamples,
            List<float> outTargets)
        {
            if (sink == null || sink.TacticalSamples == null || outSamples == null || outTargets == null) return;
            int n = sink.TacticalSamples.Count;
            for (int ti = 0; ti < n; ti++)
            {
                BotTacticalDecisionSample ts = sink.TacticalSamples[ti];
                if (ts == null || ts.chosenPlanKind < 0 || ts.chosenPlanKind >= BotLearnedValueModel.V4TacOut) continue;

                float localOutcome = 0f;
                bool foundFollowup = false;
                for (int tj = ti + 1; tj < n && tj < ti + 64; tj++)
                {
                    BotTacticalDecisionSample nxt = sink.TacticalSamples[tj];
                    float dtSec = nxt.matchTime - ts.matchTime;
                    if (dtSec > 3.6f) break;
                    if (dtSec >= 0.9f && nxt.actorHeroId == ts.actorHeroId && nxt.enemyActorId == ts.enemyActorId)
                    {
                        float dHeroDmg = Math.Max(0f, nxt.selfHeroDmgEff - ts.selfHeroDmgEff);
                        float dTaken = Math.Max(0f, nxt.selfDmgTakenEff - ts.selfDmgTakenEff);
                        int dKills = Math.Max(0, nxt.selfKills - ts.selfKills);
                        int dAssists = Math.Max(0, nxt.selfAssists - ts.selfAssists);
                        int dDeaths = Math.Max(0, nxt.selfDeaths - ts.selfDeaths);
                        float dCc = Math.Max(0f, nxt.selfCcSeconds - ts.selfCcSeconds);
                        float dHealSh = Math.Max(0f, nxt.selfHealAndShield - ts.selfHealAndShield);

                        float hpSwing = ((nxt.selfHpPct - ts.selfHpPct) - (nxt.enemyHpPct - ts.enemyHpPct)) * 0.42f;
                        float dmgNet = (dHeroDmg / 480f) - (dTaken / 540f);
                        float kad = dKills * 0.50f + dAssists * 0.22f - dDeaths * 0.62f;
                        float util = dCc * 0.08f + dHealSh / 650f;
                        float killBonus = (!nxt.enemyAlive && ts.enemyAlive) ? 0.30f : 0f;
                        float allySave = (ts.allyNearbyMinHpPct < 0.35f && nxt.allyNearbyMinHpPct > ts.allyNearbyMinHpPct + 0.05f) ? 0.14f : 0f;

                        localOutcome = hpSwing + dmgNet + kad + util + killBonus + allySave;
                        foundFollowup = true;
                        break;
                    }
                }

                if (!foundFollowup)
                {
                    localOutcome = (ts.selfHpPct - ts.enemyHpPct) * 0.16f + (ts.predScore * 0.04f);
                }

                // Compare chosen plan's realized local result against counterfactual planner margin
                float altBaseline = 0f;
                if (ts.basePlanScores13 != null && ts.basePlanScores13.Length == BotLearnedValueModel.V4TacOut && ts.legalPlanMask != 0)
                {
                    float bestAlt = float.MinValue;
                    float chosenBase = ts.basePlanScores13[ts.chosenPlanKind];
                    int altCnt = 0;
                    for (int p = 0; p < BotLearnedValueModel.V4TacOut; p++)
                    {
                        if (p == ts.chosenPlanKind || (ts.legalPlanMask & (1 << p)) == 0) continue;
                        if (ts.basePlanScores13[p] > bestAlt) bestAlt = ts.basePlanScores13[p];
                        altCnt++;
                    }
                    if (altCnt > 0)
                    {
                        altBaseline = Mathf.Clamp((chosenBase - bestAlt) * 0.12f, -0.25f, 0.25f);
                    }
                }

                float target = Mathf.Clamp(localOutcome + altBaseline, -0.85f, 0.85f);
                outSamples.Add(ts);
                outTargets.Add(target);
            }
        }

        public static bool RunRewardInvariantSelfTests(out string report)
        {
            // 1. Discount monotonicity across half-lives (5m, 10m, 20m, 40m, undiscounted)
            float g5 = ComputeGamma(60f, 300f);
            float g10 = ComputeGamma(60f, 600f);
            float g20 = ComputeGamma(60f, 1200f);
            float g40 = ComputeGamma(60f, 2400f);
            float gInf = ComputeGamma(60f, 0f);
            if (!(g5 < g10 && g10 < g20 && g20 < g40 && g40 < gInf && Math.Abs(gInf - 1.0f) < 1e-6f))
            {
                report = $"FAIL(Gamma monotonicity: {g5:0.000}, {g10:0.000}, {g20:0.000}, {g40:0.000}, {gInf:0.000})";
                return false;
            }

            // 2. Potential-based shaping telescoping invariance under undiscounted trajectory
            RewardConfigV4 cfgCInf = RewardConfigV4.CreateFamilyC(0f);
            var sink = new BotTrajectorySink
            {
                MatchEndTime = 30f,
                WasTruncated = false,
                WinnerTeam = 0,
            };
            var traj = new List<BotMacroDecisionSample>
            {
                new BotMacroDecisionSample { matchTime = 5f, actorHeroId = 1, potentialState = new BotPotentialStateSnapshot { coreStructAdv = 0.4f } },
                new BotMacroDecisionSample { matchTime = 15f, actorHeroId = 1, potentialState = new BotPotentialStateSnapshot { coreStructAdv = -0.3f, econProgAdv = 0.6f } },
                new BotMacroDecisionSample { matchTime = 25f, actorHeroId = 1, potentialState = new BotPotentialStateSnapshot { coreStructAdv = 0.8f } },
            };
            var vals = new float[3];
            var rews = new float[3];
            var advs = new float[3];
            var rets = new float[3];
            ComputeMacroTrajectoryRewardsAndGae(traj, sink, 1, 4.0f, cfgCInf, vals, 0.5f, rews, advs, rets);
            float phi0 = ComputePotential(traj[0].potentialState, cfgCInf);
            float sumRew = rews[0] + rews[1] + rews[2];
            if (Math.Abs(sumRew - (4.0f - phi0)) > 1e-4f)
            {
                report = $"FAIL(Potential telescoping mismatch: sum={sumRew:0.0000} vs expected={(4.0f - phi0):0.0000})";
                return false;
            }

            // 3. Truncated vs non-truncated terminal bootstrapping check
            var sinkTrunc = new BotTrajectorySink
            {
                MatchEndTime = 30f,
                WasTruncated = true,
                TerminalPotentialState = new BotPotentialStateSnapshot { coreStructAdv = 0.5f },
            };
            var rewsTr = new float[3];
            var advTr = new float[3];
            var retTr = new float[3];
            ComputeMacroTrajectoryRewardsAndGae(traj, sinkTrunc, 1, 0f, cfgCInf, vals, 1.25f, rewsTr, advTr, retTr);
            if (Math.Abs(retTr[2] - (ComputePotential(sinkTrunc.TerminalPotentialState, cfgCInf) - ComputePotential(traj[2].potentialState, cfgCInf) + 1.25f)) > 1e-4f)
            {
                report = $"FAIL(Truncation bootstrap mismatch: ret2={retTr[2]:0.0000})";
                return false;
            }

            // 4. Beneficial sacrifice check in Family D
            var badDeathA = new BotMacroDecisionSample { matchTime = 10f, ownDeaths = 0, teamKills = 2, enemyKills = 2 };
            var badDeathB = new BotMacroDecisionSample { matchTime = 15f, ownDeaths = 1, teamKills = 2, enemyKills = 3 };
            var goodSacB = new BotMacroDecisionSample { matchTime = 15f, ownDeaths = 1, teamKills = 5, enemyKills = 3, enemyTowersAlive = 10 };
            float rUnnecessary = ComputeStepRewardFamilyD(badDeathA, badDeathB, 0f, 0f, 1f, 0.5f);
            float rSacrifice = ComputeStepRewardFamilyD(badDeathA, goodSacB, 0f, 0f, 1f, 0.5f);
            if (!(rSacrifice > rUnnecessary + 0.08f))
            {
                report = $"FAIL(Beneficial sacrifice failed: rSac={rSacrifice:0.000} vs rUnnec={rUnnecessary:0.000})";
                return false;
            }

            // 5. Tactical counterfactual targets MUST be strictly invariant to match winner flip
            var tSinkA = new BotTrajectorySink { WinnerTeam = 0 };
            var tSinkB = new BotTrajectorySink { WinnerTeam = 1 };
            var baseScores = new float[BotLearnedValueModel.V4TacOut];
            baseScores[1] = 0.8f;
            baseScores[4] = 0.5f;
            for (int k = 0; k < 2; k++)
            {
                var targetSink = k == 0 ? tSinkA : tSinkB;
                targetSink.TacticalSamples.Add(new BotTacticalDecisionSample
                {
                    matchTime = 10f, actorHeroId = 1, enemyActorId = 7, selfHpPct = 0.8f, enemyHpPct = 0.8f,
                    chosenPlanKind = 1, legalPlanMask = (1 << 1) | (1 << 4), basePlanScores13 = (float[])baseScores.Clone(),
                });
                targetSink.TacticalSamples.Add(new BotTacticalDecisionSample
                {
                    matchTime = 11.5f, actorHeroId = 1, enemyActorId = 7, selfHpPct = 0.7f, enemyHpPct = 0.3f,
                    selfHeroDmgEff = 400f, selfDmgTakenEff = 100f, chosenPlanKind = 1, legalPlanMask = (1 << 1) | (1 << 4),
                });
            }
            var sA = new List<BotTacticalDecisionSample>();
            var tgtA = new List<float>();
            var sB = new List<BotTacticalDecisionSample>();
            var tgtB = new List<float>();
            ComputeTacticalCounterfactualTargets(tSinkA, sA, tgtA);
            ComputeTacticalCounterfactualTargets(tSinkB, sB, tgtB);
            if (tgtA.Count != 2 || Math.Abs(tgtA[0] - tgtB[0]) > 1e-6f)
            {
                report = $"FAIL(Tactical target leaked WinnerTeam: win={tgtA[0]:0.0000}, loss={tgtB[0]:0.0000})";
                return false;
            }

            report = $"PASS(Gamma5m..Inf=[{g5:0.000}..{gInf:0.000}], TelescopeOK, TruncBootstrapOK, SacrificeDelta={rSacrifice - rUnnecessary:+0.000}, TacWinLossInvarianceOK)";
            return true;
        }
    }
}
