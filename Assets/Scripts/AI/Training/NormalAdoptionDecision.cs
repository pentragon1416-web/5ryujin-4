using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Goryujin.AI
{
    public enum NormalEvaluationState
    {
        AwaitingPreliminary,
        PreliminaryInProgress,
        PreliminaryFailed,
        PreliminaryPassed,
        AwaitingConfirmation,
        ConfirmationInProgress,
        IntermediateCompleted,
        ConfirmationFailed,
        FormalAdoptionCriteriaPassed,
        EvaluationAbnormal,
        EvaluationInterrupted,
    }

    public enum NormalDecisionStage
    {
        Preliminary,
        ConfirmationIntermediate,
        ConfirmationFinal,
    }

    public sealed class NormalAdoptionDecisionSettings
    {
        public const string DefaultCriteriaVersion = "normal-adoption-criteria-v1";

        public string CriteriaVersion { get; }
        public int PreliminaryPairCount { get; }
        public int IntermediatePairCount { get; }
        public int FinalPairCount { get; }
        public double MinimumCandidateWinRate { get; }
        public double BootstrapLowerBoundThreshold { get; }
        public int BootstrapResampleCount { get; }
        public int BootstrapSeed { get; }
        public double BootstrapConfidenceLevel { get; }
        public NormalAlphaSpendingPolicy AlphaSpending { get; }

        public static NormalAdoptionDecisionSettings Default { get; } =
            new NormalAdoptionDecisionSettings(
                DefaultCriteriaVersion,
                preliminaryPairCount: 20,
                intermediatePairCount: 50,
                finalPairCount: 100,
                minimumCandidateWinRate: 0.55d,
                bootstrapLowerBoundThreshold: 0.5d,
                bootstrapResampleCount: PairedEvaluationStatistics.DefaultBootstrapResampleCount,
                bootstrapSeed: 20261126,
                bootstrapConfidenceLevel: PairedEvaluationStatistics.DefaultConfidenceLevel,
                alphaSpending: NormalAlphaSpendingPolicy.Default);

        public NormalAdoptionDecisionSettings(
            string criteriaVersion,
            int preliminaryPairCount,
            int intermediatePairCount,
            int finalPairCount,
            double minimumCandidateWinRate,
            double bootstrapLowerBoundThreshold,
            int bootstrapResampleCount,
            int bootstrapSeed,
            double bootstrapConfidenceLevel,
            NormalAlphaSpendingPolicy alphaSpending)
        {
            if (string.IsNullOrWhiteSpace(criteriaVersion))
                throw new ArgumentException("判定条件バージョンが必要です。", nameof(criteriaVersion));
            if (preliminaryPairCount <= 0) throw new ArgumentOutOfRangeException(nameof(preliminaryPairCount));
            if (intermediatePairCount <= preliminaryPairCount)
                throw new ArgumentOutOfRangeException(nameof(intermediatePairCount));
            if (finalPairCount <= intermediatePairCount)
                throw new ArgumentOutOfRangeException(nameof(finalPairCount));
            if (minimumCandidateWinRate < 0.5d || minimumCandidateWinRate > 1d)
                throw new ArgumentOutOfRangeException(nameof(minimumCandidateWinRate));
            if (bootstrapLowerBoundThreshold < 0d || bootstrapLowerBoundThreshold >= 1d)
                throw new ArgumentOutOfRangeException(nameof(bootstrapLowerBoundThreshold));
            if (bootstrapResampleCount <= 0) throw new ArgumentOutOfRangeException(nameof(bootstrapResampleCount));
            if (bootstrapConfidenceLevel <= 0d || bootstrapConfidenceLevel >= 1d)
                throw new ArgumentOutOfRangeException(nameof(bootstrapConfidenceLevel));

            CriteriaVersion = criteriaVersion;
            PreliminaryPairCount = preliminaryPairCount;
            IntermediatePairCount = intermediatePairCount;
            FinalPairCount = finalPairCount;
            MinimumCandidateWinRate = minimumCandidateWinRate;
            BootstrapLowerBoundThreshold = bootstrapLowerBoundThreshold;
            BootstrapResampleCount = bootstrapResampleCount;
            BootstrapSeed = bootstrapSeed;
            BootstrapConfidenceLevel = bootstrapConfidenceLevel;
            AlphaSpending = alphaSpending ?? throw new ArgumentNullException(nameof(alphaSpending));
        }
    }

    public sealed class NormalAlphaSpendingPolicy
    {
        public const string DefaultVersion = "development-wide-alpha-spending-v2";

        public string Version { get; }
        public double FirstAttemptAlpha { get; }
        public double DecayRatio { get; }
        public double FamilyWiseLimit { get; }

        private readonly bool usesDevelopmentWideFormula;

        public static NormalAlphaSpendingPolicy Default { get; } =
            new NormalAlphaSpendingPolicy(DefaultVersion, 0.05d);

        private NormalAlphaSpendingPolicy(string version, double familyWiseLimit)
        {
            Version = version;
            FirstAttemptAlpha = familyWiseLimit / 2d;
            DecayRatio = double.NaN;
            FamilyWiseLimit = familyWiseLimit;
            usesDevelopmentWideFormula = true;
        }

        public NormalAlphaSpendingPolicy(
            string version,
            double firstAttemptAlpha,
            double decayRatio,
            double familyWiseLimit)
        {
            if (string.IsNullOrWhiteSpace(version))
                throw new ArgumentException("有意水準方式のバージョンが必要です。", nameof(version));
            if (firstAttemptAlpha <= 0d || firstAttemptAlpha >= 1d)
                throw new ArgumentOutOfRangeException(nameof(firstAttemptAlpha));
            if (decayRatio <= 0d || decayRatio >= 1d)
                throw new ArgumentOutOfRangeException(nameof(decayRatio));
            if (familyWiseLimit <= 0d || familyWiseLimit >= 1d)
                throw new ArgumentOutOfRangeException(nameof(familyWiseLimit));
            if ((firstAttemptAlpha / (1d - decayRatio)) > familyWiseLimit + 1e-15d)
                throw new ArgumentException("有意水準の無限和が系列上限を超えます。");
            Version = version;
            FirstAttemptAlpha = firstAttemptAlpha;
            DecayRatio = decayRatio;
            FamilyWiseLimit = familyWiseLimit;
        }

        public double GetAlpha(int confirmationAttemptNumber)
        {
            if (confirmationAttemptNumber <= 0)
                throw new ArgumentOutOfRangeException(nameof(confirmationAttemptNumber));
            if (usesDevelopmentWideFormula)
            {
                double n = confirmationAttemptNumber;
                return FamilyWiseLimit / (n * (n + 1d));
            }
            return FirstAttemptAlpha * Math.Pow(DecayRatio, confirmationAttemptNumber - 1);
        }

        public double GetCumulativeAlpha(int confirmationAttemptCount)
        {
            if (confirmationAttemptCount < 0)
                throw new ArgumentOutOfRangeException(nameof(confirmationAttemptCount));
            if (usesDevelopmentWideFormula)
            {
                double n = confirmationAttemptCount;
                return confirmationAttemptCount == 0
                    ? 0d
                    : FamilyWiseLimit * n / (n + 1d);
            }
            return confirmationAttemptCount == 0
                ? 0d
                : FirstAttemptAlpha
                    * (1d - Math.Pow(DecayRatio, confirmationAttemptCount))
                    / (1d - DecayRatio);
        }
    }

    public sealed class NormalConfirmationAttempt
    {
        public string SeriesId { get; }
        public int AttemptNumber { get; }
        public double AssignedAlpha { get; }
        public string EvaluationId { get; }
        public string CandidateModelId { get; }
        public string CandidateModelSha256 { get; }
        public string IncumbentModelId { get; }
        public string IncumbentModelSha256 { get; }
        public string SuiteId { get; }
        public string SuiteSha256 { get; }
        public string SeedManifestSha256 { get; }
        public bool IsInterrupted { get; internal set; }
        public bool IsCompleted { get; internal set; }

        internal NormalConfirmationAttempt(
            string seriesId,
            int attemptNumber,
            double assignedAlpha,
            PairedEvaluationDatasetIdentity identity)
        {
            SeriesId = seriesId;
            AttemptNumber = attemptNumber;
            AssignedAlpha = assignedAlpha;
            EvaluationId = identity.EvaluationId;
            CandidateModelId = identity.CandidateModelId;
            CandidateModelSha256 = identity.CandidateModelSha256;
            IncumbentModelId = identity.IncumbentModelId;
            IncumbentModelSha256 = identity.IncumbentModelSha256;
            SuiteId = identity.SuiteId;
            SuiteSha256 = identity.SuiteSha256;
            SeedManifestSha256 = identity.SeedManifestSha256;
        }

        internal bool Matches(PairedEvaluationDatasetIdentity identity)
        {
            return string.Equals(EvaluationId, identity.EvaluationId, StringComparison.Ordinal)
                && string.Equals(CandidateModelId, identity.CandidateModelId, StringComparison.Ordinal)
                && string.Equals(CandidateModelSha256, identity.CandidateModelSha256, StringComparison.Ordinal)
                && string.Equals(IncumbentModelId, identity.IncumbentModelId, StringComparison.Ordinal)
                && string.Equals(IncumbentModelSha256, identity.IncumbentModelSha256, StringComparison.Ordinal)
                && string.Equals(SuiteId, identity.SuiteId, StringComparison.Ordinal)
                && string.Equals(SuiteSha256, identity.SuiteSha256, StringComparison.Ordinal)
                && string.Equals(SeedManifestSha256, identity.SeedManifestSha256, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// 同一champion系列の試行番号、候補再評価、局面・シード再利用を管理します。
    /// ファイル保存と障害復元は第5-Eで接続します。
    /// </summary>
    public sealed class NormalEvaluationAttemptRegistry
    {
        private readonly List<NormalConfirmationAttempt> attempts = new List<NormalConfirmationAttempt>();
        private readonly NormalAlphaSpendingPolicy alphaSpending;
        private readonly int initialCompletedAttemptCount;

        public string SeriesId { get; }
        public string IncumbentModelId { get; }
        public string IncumbentModelSha256 { get; }
        public IReadOnlyList<NormalConfirmationAttempt> Attempts => attempts;

        public NormalEvaluationAttemptRegistry(
            string seriesId,
            string incumbentModelId,
            string incumbentModelSha256,
            NormalAlphaSpendingPolicy alphaSpending = null,
            int initialCompletedAttemptCount = 0)
        {
            SeriesId = Require(seriesId, nameof(seriesId));
            IncumbentModelId = Require(incumbentModelId, nameof(incumbentModelId));
            IncumbentModelSha256 = Require(incumbentModelSha256, nameof(incumbentModelSha256));
            this.alphaSpending = alphaSpending ?? NormalAlphaSpendingPolicy.Default;
            if (initialCompletedAttemptCount < 0)
                throw new ArgumentOutOfRangeException(nameof(initialCompletedAttemptCount));
            this.initialCompletedAttemptCount = initialCompletedAttemptCount;
        }

        public NormalConfirmationAttempt Reserve(PairedEvaluationDatasetIdentity identity)
        {
            if (identity == null) throw new ArgumentNullException(nameof(identity));
            if (!string.Equals(identity.IncumbentModelId, IncumbentModelId, StringComparison.Ordinal)
                || !string.Equals(identity.IncumbentModelSha256, IncumbentModelSha256, StringComparison.Ordinal))
                throw new InvalidOperationException("評価系列のchampionとデータの現行モデルが一致しません。");

            NormalConfirmationAttempt sameEvaluation = attempts.Find(
                x => string.Equals(x.EvaluationId, identity.EvaluationId, StringComparison.Ordinal));
            if (sameEvaluation != null)
            {
                if (!sameEvaluation.Matches(identity))
                    throw new InvalidOperationException("同じ評価IDでモデル、局面群またはシードが変更されています。");
                if (sameEvaluation.IsCompleted)
                    throw new InvalidOperationException("完了した評価を再実行できません。");
                sameEvaluation.IsInterrupted = false;
                return sameEvaluation;
            }

            if (attempts.Exists(x => string.Equals(
                    x.CandidateModelSha256,
                    identity.CandidateModelSha256,
                    StringComparison.Ordinal)))
                throw new InvalidOperationException("同一候補を別評価IDで再評価できません。");
            if (attempts.Exists(x => string.Equals(
                    x.SeedManifestSha256,
                    identity.SeedManifestSha256,
                    StringComparison.Ordinal)))
                throw new InvalidOperationException("確認評価のシード群を別候補へ再利用できません。");
            if (attempts.Exists(x => string.Equals(
                    x.SuiteSha256,
                    identity.SuiteSha256,
                    StringComparison.Ordinal)))
                throw new InvalidOperationException("確認評価局面群を別候補へ再利用できません。");

            int number = initialCompletedAttemptCount + attempts.Count + 1;
            var attempt = new NormalConfirmationAttempt(
                SeriesId,
                number,
                alphaSpending.GetAlpha(number),
                identity);
            attempts.Add(attempt);
            return attempt;
        }

        public void MarkInterrupted(string evaluationId)
        {
            NormalConfirmationAttempt attempt = Find(evaluationId);
            if (attempt.IsCompleted) throw new InvalidOperationException("完了評価は中断状態にできません。");
            attempt.IsInterrupted = true;
        }

        public void MarkCompleted(string evaluationId)
        {
            NormalConfirmationAttempt attempt = Find(evaluationId);
            attempt.IsInterrupted = false;
            attempt.IsCompleted = true;
        }

        private NormalConfirmationAttempt Find(string evaluationId)
        {
            NormalConfirmationAttempt value = attempts.Find(
                x => string.Equals(x.EvaluationId, evaluationId, StringComparison.Ordinal));
            if (value == null) throw new KeyNotFoundException("評価IDが登録されていません。");
            return value;
        }

        private static string Require(string value, string name)
        {
            if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("値が必要です。", name);
            return value;
        }
    }

    public sealed class NormalAdoptionDecisionRecord
    {
        private readonly List<string> reasons;

        public NormalDecisionStage Stage { get; }
        public NormalEvaluationState State { get; }
        public bool FormalAdoptionCriteriaMet { get; }
        public string CriteriaVersion { get; }
        public PairedEvaluationSummary Summary { get; }
        public PairedBootstrapInterval Bootstrap { get; }
        public PairedRandomizationTestResult Randomization { get; }
        public int? ConfirmationAttemptNumber { get; }
        public double? AssignedAlpha { get; }
        public double MinimumCandidateWinRate { get; }
        public double BootstrapLowerBoundThreshold { get; }
        public double BootstrapConfidenceLevel { get; }
        public string AlphaSpendingVersion { get; }
        public IReadOnlyList<string> Reasons => reasons;
        public string CanonicalJson { get; }
        public string RecordSha256 { get; }

        internal NormalAdoptionDecisionRecord(
            NormalDecisionStage stage,
            NormalEvaluationState state,
            bool formalAdoptionCriteriaMet,
            string criteriaVersion,
            PairedEvaluationSummary summary,
            PairedBootstrapInterval bootstrap,
            PairedRandomizationTestResult randomization,
            int? confirmationAttemptNumber,
            double? assignedAlpha,
            NormalAdoptionDecisionSettings settings,
            IEnumerable<string> reasons)
        {
            Stage = stage;
            State = state;
            FormalAdoptionCriteriaMet = formalAdoptionCriteriaMet;
            CriteriaVersion = criteriaVersion;
            Summary = summary;
            Bootstrap = bootstrap;
            Randomization = randomization;
            ConfirmationAttemptNumber = confirmationAttemptNumber;
            AssignedAlpha = assignedAlpha;
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            MinimumCandidateWinRate = settings.MinimumCandidateWinRate;
            BootstrapLowerBoundThreshold = settings.BootstrapLowerBoundThreshold;
            BootstrapConfidenceLevel = settings.BootstrapConfidenceLevel;
            AlphaSpendingVersion = settings.AlphaSpending.Version;
            this.reasons = new List<string>(reasons ?? Array.Empty<string>());
            CanonicalJson = BuildCanonicalJson();
            RecordSha256 = PairedEvaluationHash.Text(CanonicalJson);
        }

        public void WriteNew(string path)
        {
            using (var stream = new FileStream(Path.GetFullPath(path), FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                writer.Write(CanonicalJson);
        }

        private string BuildCanonicalJson()
        {
            var builder = new StringBuilder();
            builder.Append('{')
                .Append(Json("evaluationId", Summary.Identity.EvaluationId)).Append(',')
                .Append(Json("candidateModelId", Summary.Identity.CandidateModelId)).Append(',')
                .Append(Json("candidateModelSha256", Summary.Identity.CandidateModelSha256)).Append(',')
                .Append(Json("incumbentModelId", Summary.Identity.IncumbentModelId)).Append(',')
                .Append(Json("incumbentModelSha256", Summary.Identity.IncumbentModelSha256)).Append(',')
                .Append(Json("suiteId", Summary.Identity.SuiteId)).Append(',')
                .Append(Json("suiteSha256", Summary.Identity.SuiteSha256)).Append(',')
                .Append(Json("seedManifestSha256", Summary.Identity.SeedManifestSha256)).Append(',')
                .Append("\"matchSeeds\":[");
            for (int i = 0; i < Summary.MatchSeeds.Count; i++)
            {
                if (i > 0) builder.Append(',');
                builder.Append(Summary.MatchSeeds[i]);
            }
            builder.Append("],")
                .Append(Json("searchProfileId", Summary.Identity.SearchProfileId)).Append(',')
                .Append(Json("searchProfileSha256", Summary.Identity.SearchProfileSha256)).Append(',')
                .Append(Json("criteriaVersion", CriteriaVersion)).Append(',')
                .Append("\"minimumCandidateWinRate\":").Append(Number(MinimumCandidateWinRate)).Append(',')
                .Append("\"bootstrapLowerBoundThreshold\":").Append(Number(BootstrapLowerBoundThreshold)).Append(',')
                .Append("\"bootstrapConfidenceLevel\":").Append(Number(BootstrapConfidenceLevel)).Append(',')
                .Append(Json("bootstrapIntervalRole", "descriptive-percentile-interval")).Append(',')
                .Append(Json("multiplicityControl", "one-sided-randomization-alpha-spending")).Append(',')
                .Append(Json("alphaSpendingVersion", AlphaSpendingVersion)).Append(',')
                .Append(Json("stage", Stage.ToString())).Append(',')
                .Append(Json("state", State.ToString())).Append(',')
                .Append("\"formalAdoptionCriteriaMet\":").Append(Bool(FormalAdoptionCriteriaMet)).Append(',')
                .Append("\"expectedPairCount\":").Append(Summary.ExpectedPairCount).Append(',')
                .Append("\"completePairCount\":").Append(Summary.CompletePairCount).Append(',')
                .Append("\"candidateWinRate\":").Append(Number(Summary.CandidateWinRate)).Append(',')
                .Append("\"bootstrapLower\":").Append(Bootstrap == null ? "null" : Number(Bootstrap.Lower)).Append(',')
                .Append("\"bootstrapUpper\":").Append(Bootstrap == null ? "null" : Number(Bootstrap.Upper)).Append(',')
                .Append("\"bootstrapResamples\":").Append(Bootstrap == null ? "null" : Bootstrap.ResampleCount.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append("\"bootstrapSeed\":").Append(Bootstrap == null ? "null" : Bootstrap.Seed.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append("\"oneSidedPValue\":").Append(Randomization == null ? "null" : Number(Randomization.OneSidedPValue)).Append(',')
                .Append("\"confirmationAttemptNumber\":").Append(ConfirmationAttemptNumber.HasValue ? ConfirmationAttemptNumber.Value.ToString(CultureInfo.InvariantCulture) : "null").Append(',')
                .Append("\"assignedAlpha\":").Append(AssignedAlpha.HasValue ? Number(AssignedAlpha.Value) : "null").Append(',')
                .Append("\"abnormalGameCount\":").Append(Summary.AbnormalGameCount).Append(',')
                .Append("\"illegalMoveCount\":").Append(Summary.IllegalMoveCount).Append(',')
                .Append("\"searchFailureCount\":").Append(Summary.SearchFailureCount).Append(',')
                .Append("\"modelLoadFailureCount\":").Append(Summary.ModelLoadFailureCount).Append(',')
                .Append("\"fallbackCount\":").Append(Summary.FallbackCount).Append(',')
                .Append("\"abnormalTerminationCount\":").Append(Summary.AbnormalTerminationCount).Append(',')
                .Append("\"reasons\":[");
            for (int i = 0; i < reasons.Count; i++)
            {
                if (i > 0) builder.Append(',');
                builder.Append('"').Append(Escape(reasons[i])).Append('"');
            }
            builder.Append("]}\n");
            return builder.ToString();
        }

        private static string Json(string name, string value)
        {
            return "\"" + Escape(name) + "\":\"" + Escape(value) + "\"";
        }

        private static string Escape(string value)
        {
            return (value ?? string.Empty).Replace("\\", "\\\\")
                .Replace("\"", "\\\"")
                .Replace("\r", "\\r")
                .Replace("\n", "\\n");
        }

        private static string Number(double value)
        {
            return value.ToString("R", CultureInfo.InvariantCulture);
        }

        private static string Bool(bool value)
        {
            return value ? "true" : "false";
        }
    }

    public sealed class NormalAdoptionDecisionEngine
    {
        private readonly NormalAdoptionDecisionSettings settings;

        public NormalAdoptionDecisionEngine(NormalAdoptionDecisionSettings settings = null)
        {
            this.settings = settings ?? NormalAdoptionDecisionSettings.Default;
        }

        public NormalAdoptionDecisionRecord DecidePreliminary(PairedEvaluationSummary summary)
        {
            var reasons = new List<string>();
            if (!ValidateSafety(summary, settings.PreliminaryPairCount, reasons))
                return Record(NormalDecisionStage.Preliminary, NormalEvaluationState.EvaluationAbnormal, false, summary, null, null, null, reasons);
            if (summary.CandidateWinRate >= settings.MinimumCandidateWinRate)
            {
                reasons.Add("予備評価の候補得点率が通過基準以上です。確認評価へ進めますが正式採用はしません。");
                return Record(NormalDecisionStage.Preliminary, NormalEvaluationState.PreliminaryPassed, false, summary, null, null, null, reasons);
            }
            reasons.Add("予備評価の候補得点率が通過基準未満です。");
            return Record(NormalDecisionStage.Preliminary, NormalEvaluationState.PreliminaryFailed, false, summary, null, null, null, reasons);
        }

        public NormalAdoptionDecisionRecord DecideIntermediate(
            PairedEvaluationSummary summary,
            NormalConfirmationAttempt attempt)
        {
            var reasons = new List<string>();
            if (!ValidateAttempt(summary, attempt, reasons)
                || !ValidateSafety(summary, settings.IntermediatePairCount, reasons))
                return Record(NormalDecisionStage.ConfirmationIntermediate, NormalEvaluationState.EvaluationAbnormal, false, summary, null, null, attempt, reasons);

            PairedBootstrapInterval bootstrap = Bootstrap(summary);
            PairedRandomizationTestResult randomization =
                PairedEvaluationStatistics.ExactRandomizationOneSidedP(summary);
            reasons.Add("中間確認は情報表示のみで、正式採用を決定しません。");
            return Record(NormalDecisionStage.ConfirmationIntermediate, NormalEvaluationState.IntermediateCompleted, false, summary, bootstrap, randomization, attempt, reasons);
        }

        public NormalAdoptionDecisionRecord DecideFinal(
            PairedEvaluationSummary summary,
            NormalConfirmationAttempt attempt)
        {
            var reasons = new List<string>();
            if (!ValidateAttempt(summary, attempt, reasons)
                || !ValidateSafety(summary, settings.FinalPairCount, reasons))
                return Record(NormalDecisionStage.ConfirmationFinal, NormalEvaluationState.EvaluationAbnormal, false, summary, null, null, attempt, reasons);

            PairedBootstrapInterval bootstrap = Bootstrap(summary);
            PairedRandomizationTestResult randomization =
                PairedEvaluationStatistics.ExactRandomizationOneSidedP(summary);
            bool ratePassed = summary.CandidateWinRate >= settings.MinimumCandidateWinRate;
            bool intervalPassed = bootstrap.Lower > settings.BootstrapLowerBoundThreshold;
            bool pPassed = randomization.OneSidedPValue < attempt.AssignedAlpha;
            reasons.Add(ratePassed ? "候補得点率基準を満たしました。" : "候補得点率基準を満たしません。 ");
            reasons.Add(intervalPassed ? "Bootstrap区間下限が50%を上回りました。" : "Bootstrap区間下限が50%を上回りません。 ");
            reasons.Add(pPassed ? "片側p値が割当有意水準未満です。" : "片側p値が割当有意水準未満ではありません。 ");
            bool passed = ratePassed && intervalPassed && pPassed;
            return Record(
                NormalDecisionStage.ConfirmationFinal,
                passed ? NormalEvaluationState.FormalAdoptionCriteriaPassed : NormalEvaluationState.ConfirmationFailed,
                passed,
                summary,
                bootstrap,
                randomization,
                attempt,
                reasons);
        }

        public static void RequireIndependentStages(
            PairedEvaluationDatasetIdentity preliminary,
            PairedEvaluationDatasetIdentity confirmation)
        {
            if (preliminary == null) throw new ArgumentNullException(nameof(preliminary));
            if (confirmation == null) throw new ArgumentNullException(nameof(confirmation));
            if (string.Equals(preliminary.SuiteSha256, confirmation.SuiteSha256, StringComparison.Ordinal)
                || string.Equals(preliminary.SeedManifestSha256, confirmation.SeedManifestSha256, StringComparison.Ordinal))
                throw new InvalidOperationException("予備評価と確認評価は独立した局面群及びシード群が必要です。");
            if (!string.Equals(preliminary.CandidateModelSha256, confirmation.CandidateModelSha256, StringComparison.Ordinal)
                || !string.Equals(preliminary.IncumbentModelSha256, confirmation.IncumbentModelSha256, StringComparison.Ordinal))
                throw new InvalidOperationException("予備評価と確認評価で比較モデルが変わっています。");
        }

        private PairedBootstrapInterval Bootstrap(PairedEvaluationSummary summary)
        {
            return PairedEvaluationStatistics.BootstrapInterval(
                summary,
                settings.BootstrapResampleCount,
                settings.BootstrapSeed,
                settings.BootstrapConfidenceLevel);
        }

        private static bool ValidateAttempt(
            PairedEvaluationSummary summary,
            NormalConfirmationAttempt attempt,
            List<string> reasons)
        {
            if (attempt == null)
            {
                reasons.Add("確認評価の試行予約がありません。");
                return false;
            }
            if (!attempt.Matches(summary.Identity))
            {
                reasons.Add("試行予約と評価データのモデル、局面群またはシード群が一致しません。");
                return false;
            }
            if (attempt.IsInterrupted)
            {
                reasons.Add("評価が中断状態です。");
                return false;
            }
            return true;
        }

        private static bool ValidateSafety(
            PairedEvaluationSummary summary,
            int requiredPairs,
            List<string> reasons)
        {
            if (summary == null) throw new ArgumentNullException(nameof(summary));
            bool valid = true;
            if (summary.ExpectedPairCount != requiredPairs)
            {
                reasons.Add($"必要ペア数は{requiredPairs}組ですが、予定は{summary.ExpectedPairCount}組です。");
                valid = false;
            }
            if (!string.Equals(
                    summary.Identity.SearchProfileId,
                    NormalSearchProfile.FormalAdoptionEvaluationProfileId,
                    StringComparison.Ordinal)
                || !string.Equals(
                    summary.Identity.SearchProfileSha256,
                    NormalSearchProfile.FormalAdoptionEvaluationV1.SettingsSha256,
                    StringComparison.Ordinal))
            {
                reasons.Add("正式評価用探索プロファイルが一致しません。");
                valid = false;
            }
            if (!summary.AllPairsCompleteAndValid)
            {
                reasons.Add("全ペアが正常完了していません。");
                valid = false;
            }
            if (summary.IllegalMoveCount != 0) { reasons.Add("違法手を検出しました。"); valid = false; }
            if (summary.SearchFailureCount != 0) { reasons.Add("探索失敗を検出しました。"); valid = false; }
            if (summary.ModelLoadFailureCount != 0) { reasons.Add("モデル読込失敗を検出しました。"); valid = false; }
            if (summary.FallbackCount != 0) { reasons.Add("フォールバックを検出しました。"); valid = false; }
            if (summary.AbnormalTerminationCount != 0) { reasons.Add("異常終了を検出しました。"); valid = false; }
            return valid;
        }

        private NormalAdoptionDecisionRecord Record(
            NormalDecisionStage stage,
            NormalEvaluationState state,
            bool passed,
            PairedEvaluationSummary summary,
            PairedBootstrapInterval bootstrap,
            PairedRandomizationTestResult randomization,
            NormalConfirmationAttempt attempt,
            IEnumerable<string> reasons)
        {
            return new NormalAdoptionDecisionRecord(
                stage,
                state,
                passed,
                settings.CriteriaVersion,
                summary,
                bootstrap,
                randomization,
                attempt?.AttemptNumber,
                attempt?.AssignedAlpha,
                settings,
                reasons);
        }
    }

    public sealed class NormalEvaluationWorkflow
    {
        private NormalEvaluationState resumeState;

        public NormalEvaluationState State { get; private set; } = NormalEvaluationState.AwaitingPreliminary;

        public void StartPreliminary()
        {
            Require(NormalEvaluationState.AwaitingPreliminary);
            State = NormalEvaluationState.PreliminaryInProgress;
        }

        public void ApplyPreliminary(NormalAdoptionDecisionRecord decision)
        {
            Require(NormalEvaluationState.PreliminaryInProgress);
            if (decision.Stage != NormalDecisionStage.Preliminary)
                throw new InvalidOperationException("予備評価の判定ではありません。");
            State = decision.State;
        }

        public void QueueConfirmation()
        {
            Require(NormalEvaluationState.PreliminaryPassed);
            State = NormalEvaluationState.AwaitingConfirmation;
        }

        public void StartConfirmation()
        {
            if (State != NormalEvaluationState.AwaitingConfirmation
                && State != NormalEvaluationState.IntermediateCompleted)
                throw new InvalidOperationException("確認評価を開始できる状態ではありません。");
            State = NormalEvaluationState.ConfirmationInProgress;
        }

        public void ApplyConfirmation(NormalAdoptionDecisionRecord decision)
        {
            Require(NormalEvaluationState.ConfirmationInProgress);
            if (decision.Stage == NormalDecisionStage.Preliminary)
                throw new InvalidOperationException("確認評価の判定ではありません。");
            State = decision.State;
        }

        public void MarkAbnormal()
        {
            State = NormalEvaluationState.EvaluationAbnormal;
        }

        public void Interrupt()
        {
            if (State != NormalEvaluationState.PreliminaryInProgress
                && State != NormalEvaluationState.ConfirmationInProgress)
                throw new InvalidOperationException("進行中の評価だけを中断できます。");
            resumeState = State;
            State = NormalEvaluationState.EvaluationInterrupted;
        }

        public void Resume()
        {
            Require(NormalEvaluationState.EvaluationInterrupted);
            State = resumeState;
        }

        private void Require(NormalEvaluationState expected)
        {
            if (State != expected)
                throw new InvalidOperationException($"状態が違います。期待: {expected}, 実際: {State}");
        }
    }
}
