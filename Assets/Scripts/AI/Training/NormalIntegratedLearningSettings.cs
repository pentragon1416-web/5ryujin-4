using System;
using System.Collections.Generic;

namespace Goryujin.AI
{
    public enum NormalIntegratedExecutionMode
    {
        IsolatedSimulation,
        RealOperation,
    }

    public sealed class NormalIntegratedSearchProfile
    {
        public int Iterations { get; }
        public int RolloutDepth { get; }
        public int CandidateLimit { get; }
        public bool OpeningSamplingEnabled { get; }

        public NormalIntegratedSearchProfile(
            int iterations,
            int rolloutDepth,
            int candidateLimit,
            bool openingSamplingEnabled)
        {
            if (iterations <= 0) throw new ArgumentOutOfRangeException(nameof(iterations));
            if (rolloutDepth < 0) throw new ArgumentOutOfRangeException(nameof(rolloutDepth));
            if (candidateLimit <= 0) throw new ArgumentOutOfRangeException(nameof(candidateLimit));
            Iterations = iterations;
            RolloutDepth = rolloutDepth;
            CandidateLimit = candidateLimit;
            OpeningSamplingEnabled = openingSamplingEnabled;
        }

        public string Fingerprint => Iterations + "/" + RolloutDepth + "/" + CandidateLimit
            + "/" + (OpeningSamplingEnabled ? "sample" : "deterministic");
    }

    public sealed class NormalIntegratedLearningSettings
    {
        public const string ApprovedVersion = "normal-stage5f2-v1";
        public const string ApprovedChampionId = "policy-value-20261123_095119_171";
        public const string PreliminarySuiteId = "normal-formal-preliminary-v1-20261126";
        public const string PreliminarySuiteSha256 =
            "98296A858C62BD0966E0E2152C30B5D12C52D50CB8BC0D25D35BDF20A14E02CD";
        public const string ConfirmationSuiteId = "normal-formal-confirmation-v1-20261126";
        public const string ConfirmationSuiteSha256 =
            "03F84E5F0A6939C8A8CB5A6F4D3B8EF731E0E54FCB12A430B5794BAC5389923D";

        public string Version { get; }
        public NormalIntegratedExecutionMode ExecutionMode { get; }
        public bool RealExecutionEnabled { get; }
        public int IterationNumber { get; }
        public int SelfPlayGameCount { get; }
        public int SelfPlaySeedStart { get; }
        public int SelfPlaySeedEnd { get; }
        public int NextSelfPlaySeed { get; }
        public int SelfPlayWorkers { get; }
        public int FormalEvaluationWorkers { get; }
        public int PreliminaryPairCount { get; }
        public int ConfirmationPairCount { get; }
        public NormalIntegratedSearchProfile TrainingProfile { get; }
        public NormalIntegratedSearchProfile FormalEvaluationProfile { get; }
        public double MemoryWarningFraction { get; }
        public double MemoryStopFraction { get; }
        public NormalAlphaSpendingPolicy AlphaSpending { get; }
        public IReadOnlyList<int> PowerAuditAttempts { get; }

        private NormalIntegratedLearningSettings(NormalIntegratedExecutionMode executionMode)
        {
            Version = ApprovedVersion;
            ExecutionMode = executionMode;
            RealExecutionEnabled = false;
            IterationNumber = 51;
            SelfPlayGameCount = 100;
            SelfPlaySeedStart = 30610;
            SelfPlaySeedEnd = 30709;
            NextSelfPlaySeed = 30710;
            SelfPlayWorkers = 31;
            FormalEvaluationWorkers = 4;
            PreliminaryPairCount = 20;
            ConfirmationPairCount = 100;
            TrainingProfile = new NormalIntegratedSearchProfile(64, 3, 16, true);
            FormalEvaluationProfile = new NormalIntegratedSearchProfile(64, 0, 12, false);
            MemoryWarningFraction = 0.20d;
            MemoryStopFraction = 0.10d;
            AlphaSpending = NormalAlphaSpendingPolicy.Default;
            PowerAuditAttempts = new[] { 1, 5, 10, 20 };
        }

        public static NormalIntegratedLearningSettings CreateStage5F2Simulation() =>
            new NormalIntegratedLearningSettings(NormalIntegratedExecutionMode.IsolatedSimulation);

        public bool IsPowerAuditDue(int completedConfirmationAttempt)
        {
            if (completedConfirmationAttempt <= 0) return false;
            return completedConfirmationAttempt == 1
                || completedConfirmationAttempt == 5
                || completedConfirmationAttempt == 10
                || completedConfirmationAttempt % 20 == 0;
        }

        public void RequireStage5F2Isolation()
        {
            if (ExecutionMode != NormalIntegratedExecutionMode.IsolatedSimulation || RealExecutionEnabled)
                throw new InvalidOperationException("第5-F-2では実学習・正式評価・実モデル更新を開始できません。");
            if (TrainingProfile.Fingerprint == FormalEvaluationProfile.Fingerprint)
                throw new InvalidOperationException("学習用と正式評価用の探索プロファイルが混在しています。");
            if (SelfPlaySeedEnd - SelfPlaySeedStart + 1 != SelfPlayGameCount)
                throw new InvalidOperationException("自己対戦seed範囲が局数と一致しません。");
            if (NextSelfPlaySeed != SelfPlaySeedEnd + 1)
                throw new InvalidOperationException("次回自己対戦seedが連続していません。");
        }
    }
}
