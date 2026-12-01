using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Goryujin.AI
{
    public enum NormalManagedModelState
    {
        Champion,
        Checkpoint,
        Candidate,
        PreliminaryPassed,
        ConfirmationFailed,
        FormalAdoptionCriteriaPassed,
        Archived,
    }

    public enum NormalCheckpointAction
    {
        CheckpointUpdateCandidate,
        MaintainCheckpoint,
        RestartFromChampion,
        PendingInsufficientEvaluation,
        UpdateProhibitedAbnormal,
    }

    public sealed class NormalModelEvaluationReference
    {
        public string EvaluationId { get; }
        public NormalDecisionStage Stage { get; }
        public int PairCount { get; }
        public double CandidateWinRate { get; }
        public string ResultRecordSha256 { get; }

        public NormalModelEvaluationReference(
            string evaluationId,
            NormalDecisionStage stage,
            int pairCount,
            double candidateWinRate,
            string resultRecordSha256)
        {
            EvaluationId = Require(evaluationId, nameof(evaluationId));
            if (!Enum.IsDefined(typeof(NormalDecisionStage), stage))
                throw new ArgumentOutOfRangeException(nameof(stage));
            if (pairCount <= 0) throw new ArgumentOutOfRangeException(nameof(pairCount));
            if (double.IsNaN(candidateWinRate) || double.IsInfinity(candidateWinRate)
                || candidateWinRate < 0d || candidateWinRate > 1d)
                throw new ArgumentOutOfRangeException(nameof(candidateWinRate));
            Stage = stage;
            PairCount = pairCount;
            CandidateWinRate = candidateWinRate;
            ResultRecordSha256 = RequireSha256(resultRecordSha256, nameof(resultRecordSha256));
        }

        private static string Require(string value, string name)
        {
            if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("値が必要です。", name);
            return value;
        }

        private static string RequireSha256(string value, string name)
        {
            if (!NormalManagedModelRecord.IsSha256(value))
                throw new ArgumentException("SHA-256は64桁の16進数で指定してください。", name);
            return value.ToUpperInvariant();
        }
    }

    /// <summary>
    /// モデルファイルを変更せず、ライフサイクル上の役割と系譜を記録する不変データです。
    /// </summary>
    public sealed class NormalManagedModelRecord
    {
        private readonly List<NormalModelEvaluationReference> evaluations;

        public string ModelId { get; }
        public string Sha256 { get; }
        public DateTimeOffset CreatedUtc { get; }
        public int TrainingIteration { get; }
        public string ParentModelId { get; }
        public string ParentModelSha256 { get; }
        public string TrainingStartChampionId { get; }
        public string TrainingStartChampionSha256 { get; }
        public int Generation { get; }
        public NormalManagedModelState State { get; }
        public string StateReason { get; }
        public string StoragePath { get; }
        public IReadOnlyList<NormalModelEvaluationReference> Evaluations => evaluations;

        public NormalManagedModelRecord(
            string modelId,
            string sha256,
            DateTimeOffset createdUtc,
            int trainingIteration,
            string parentModelId,
            string parentModelSha256,
            string trainingStartChampionId,
            string trainingStartChampionSha256,
            int generation,
            NormalManagedModelState state,
            string stateReason,
            string storagePath,
            IEnumerable<NormalModelEvaluationReference> evaluations = null)
        {
            ModelId = Require(modelId, nameof(modelId));
            Sha256 = RequireSha256(sha256, nameof(sha256));
            if (createdUtc == default(DateTimeOffset))
                throw new ArgumentOutOfRangeException(nameof(createdUtc));
            if (trainingIteration < 0) throw new ArgumentOutOfRangeException(nameof(trainingIteration));
            if ((string.IsNullOrWhiteSpace(parentModelId)) != (string.IsNullOrWhiteSpace(parentModelSha256)))
                throw new ArgumentException("親モデルIDとSHA-256は両方指定するか、両方空にしてください。");
            if (!string.IsNullOrWhiteSpace(parentModelSha256) && !IsSha256(parentModelSha256))
                throw new ArgumentException("親モデルSHA-256が不正です。", nameof(parentModelSha256));
            TrainingStartChampionId = Require(trainingStartChampionId, nameof(trainingStartChampionId));
            TrainingStartChampionSha256 = RequireSha256(
                trainingStartChampionSha256,
                nameof(trainingStartChampionSha256));
            if (generation < 0) throw new ArgumentOutOfRangeException(nameof(generation));
            if (!Enum.IsDefined(typeof(NormalManagedModelState), state))
                throw new ArgumentOutOfRangeException(nameof(state));

            CreatedUtc = createdUtc.ToUniversalTime();
            TrainingIteration = trainingIteration;
            ParentModelId = parentModelId ?? string.Empty;
            ParentModelSha256 = string.IsNullOrWhiteSpace(parentModelSha256)
                ? string.Empty
                : parentModelSha256.ToUpperInvariant();
            Generation = generation;
            State = state;
            StateReason = Require(stateReason, nameof(stateReason));
            StoragePath = Require(storagePath, nameof(storagePath));
            this.evaluations = new List<NormalModelEvaluationReference>(
                evaluations ?? Array.Empty<NormalModelEvaluationReference>());
            if (this.evaluations.Any(x => x == null))
                throw new ArgumentException("評価参照にnullは指定できません。", nameof(evaluations));
        }

        public bool Matches(string modelId, string sha256)
        {
            return string.Equals(ModelId, modelId, StringComparison.Ordinal)
                && string.Equals(Sha256, sha256, StringComparison.OrdinalIgnoreCase);
        }

        internal static bool IsSha256(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length != 64) return false;
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F')))
                    return false;
            }
            return true;
        }

        private static string Require(string value, string name)
        {
            if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("値が必要です。", name);
            return value;
        }

        private static string RequireSha256(string value, string name)
        {
            if (!IsSha256(value))
                throw new ArgumentException("SHA-256は64桁の16進数で指定してください。", name);
            return value.ToUpperInvariant();
        }
    }

    public sealed class NormalCheckpointManagementSettings
    {
        public const string DefaultCriteriaVersion = "normal-checkpoint-management-v1";

        public string CriteriaVersion { get; }
        public double MinimumCandidateWinRate { get; }
        public int MaximumConsecutiveGenerations { get; }
        public int RequiredPreliminaryPairCount { get; }

        public static NormalCheckpointManagementSettings Default { get; } =
            new NormalCheckpointManagementSettings(
                DefaultCriteriaVersion,
                minimumCandidateWinRate: 0.50d,
                maximumConsecutiveGenerations: 5,
                requiredPreliminaryPairCount: 20);

        public NormalCheckpointManagementSettings(
            string criteriaVersion,
            double minimumCandidateWinRate,
            int maximumConsecutiveGenerations,
            int requiredPreliminaryPairCount)
        {
            if (string.IsNullOrWhiteSpace(criteriaVersion))
                throw new ArgumentException("判定条件バージョンが必要です。", nameof(criteriaVersion));
            if (double.IsNaN(minimumCandidateWinRate)
                || double.IsInfinity(minimumCandidateWinRate)
                || minimumCandidateWinRate < 0.5d
                || minimumCandidateWinRate > 1d)
                throw new ArgumentOutOfRangeException(nameof(minimumCandidateWinRate));
            if (maximumConsecutiveGenerations < 1 || maximumConsecutiveGenerations > 100)
                throw new ArgumentOutOfRangeException(nameof(maximumConsecutiveGenerations));
            if (requiredPreliminaryPairCount < 1 || requiredPreliminaryPairCount > 10000)
                throw new ArgumentOutOfRangeException(nameof(requiredPreliminaryPairCount));

            CriteriaVersion = criteriaVersion;
            MinimumCandidateWinRate = minimumCandidateWinRate;
            MaximumConsecutiveGenerations = maximumConsecutiveGenerations;
            RequiredPreliminaryPairCount = requiredPreliminaryPairCount;
        }
    }

    public sealed class NormalCheckpointEvaluationContract
    {
        public string PreliminarySuiteId { get; }
        public string PreliminarySuiteSha256 { get; }
        public string SearchProfileId { get; }
        public string SearchProfileSha256 { get; }

        public NormalCheckpointEvaluationContract(
            string preliminarySuiteId,
            string preliminarySuiteSha256,
            string searchProfileId,
            string searchProfileSha256)
        {
            PreliminarySuiteId = Require(preliminarySuiteId, nameof(preliminarySuiteId));
            PreliminarySuiteSha256 = RequireSha(preliminarySuiteSha256, nameof(preliminarySuiteSha256));
            SearchProfileId = Require(searchProfileId, nameof(searchProfileId));
            SearchProfileSha256 = RequireSha(searchProfileSha256, nameof(searchProfileSha256));
        }

        private static string Require(string value, string name)
        {
            if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("値が必要です。", name);
            return value;
        }

        private static string RequireSha(string value, string name)
        {
            if (!NormalManagedModelRecord.IsSha256(value))
                throw new ArgumentException("SHA-256は64桁の16進数で指定してください。", name);
            return value.ToUpperInvariant();
        }
    }

    public sealed class NormalCheckpointDecisionInput
    {
        public int TrainingIteration { get; }
        public NormalManagedModelRecord Candidate { get; }
        public NormalManagedModelRecord Champion { get; }
        public NormalManagedModelRecord CurrentCheckpoint { get; }
        public PairedEvaluationSummary PreliminarySummary { get; }
        public PairedEvaluationSummary ConfirmationSummary { get; }
        public NormalAdoptionDecisionRecord FormalAdoptionDecision { get; }
        public NormalCheckpointEvaluationContract EvaluationContract { get; }
        public bool EvaluationAuthenticityConfirmed { get; }
        public bool EvaluationIntegrityConfirmed { get; }

        public NormalCheckpointDecisionInput(
            int trainingIteration,
            NormalManagedModelRecord candidate,
            NormalManagedModelRecord champion,
            NormalManagedModelRecord currentCheckpoint,
            PairedEvaluationSummary preliminarySummary,
            NormalCheckpointEvaluationContract evaluationContract,
            bool evaluationAuthenticityConfirmed,
            bool evaluationIntegrityConfirmed,
            PairedEvaluationSummary confirmationSummary = null,
            NormalAdoptionDecisionRecord formalAdoptionDecision = null)
        {
            if (trainingIteration < 0) throw new ArgumentOutOfRangeException(nameof(trainingIteration));
            TrainingIteration = trainingIteration;
            Candidate = candidate ?? throw new ArgumentNullException(nameof(candidate));
            Champion = champion ?? throw new ArgumentNullException(nameof(champion));
            CurrentCheckpoint = currentCheckpoint ?? throw new ArgumentNullException(nameof(currentCheckpoint));
            PreliminarySummary = preliminarySummary;
            EvaluationContract = evaluationContract ?? throw new ArgumentNullException(nameof(evaluationContract));
            EvaluationAuthenticityConfirmed = evaluationAuthenticityConfirmed;
            EvaluationIntegrityConfirmed = evaluationIntegrityConfirmed;
            ConfirmationSummary = confirmationSummary;
            FormalAdoptionDecision = formalAdoptionDecision;
        }
    }

    public sealed class NormalTrainingBaseDecision
    {
        public NormalManagedModelRecord BaseModel { get; }
        public bool RestartedFromChampion { get; }
        public int NextGeneration { get; }
        public string Reason { get; }

        internal NormalTrainingBaseDecision(
            NormalManagedModelRecord baseModel,
            bool restartedFromChampion,
            int nextGeneration,
            string reason)
        {
            BaseModel = baseModel;
            RestartedFromChampion = restartedFromChampion;
            NextGeneration = nextGeneration;
            Reason = reason;
        }
    }

    public sealed class NormalCheckpointDecisionRecord
    {
        private readonly List<string> reasons;

        public NormalCheckpointAction Action { get; }
        public bool FormalAdoptionCriteriaMet { get; }
        public int CurrentGeneration { get; }
        public int PlannedGeneration { get; }
        public double? PreliminaryWinRate { get; }
        public double? ConfirmationWinRate { get; }
        public string CriteriaVersion { get; }
        public double MinimumCandidateWinRate { get; }
        public int MaximumConsecutiveGenerations { get; }
        public IReadOnlyList<string> Reasons => reasons;
        public string CanonicalJson { get; }
        public string RecordSha256 { get; }

        internal NormalCheckpointDecisionRecord(
            NormalCheckpointAction action,
            bool formalAdoptionCriteriaMet,
            NormalCheckpointDecisionInput input,
            NormalCheckpointManagementSettings settings,
            int plannedGeneration,
            IEnumerable<string> reasons)
        {
            Action = action;
            FormalAdoptionCriteriaMet = formalAdoptionCriteriaMet;
            CurrentGeneration = input.CurrentCheckpoint.Generation;
            PlannedGeneration = plannedGeneration;
            PreliminaryWinRate = input.PreliminarySummary == null
                ? (double?)null
                : input.PreliminarySummary.CandidateWinRate;
            ConfirmationWinRate = input.ConfirmationSummary == null
                ? (double?)null
                : input.ConfirmationSummary.CandidateWinRate;
            CriteriaVersion = settings.CriteriaVersion;
            MinimumCandidateWinRate = settings.MinimumCandidateWinRate;
            MaximumConsecutiveGenerations = settings.MaximumConsecutiveGenerations;
            this.reasons = new List<string>(reasons ?? Array.Empty<string>());
            CanonicalJson = BuildCanonicalJson(input);
            RecordSha256 = PairedEvaluationHash.Text(CanonicalJson);
        }

        public void WriteNew(string path)
        {
            using (var stream = new FileStream(Path.GetFullPath(path), FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                writer.Write(CanonicalJson);
        }

        private string BuildCanonicalJson(NormalCheckpointDecisionInput input)
        {
            var b = new StringBuilder();
            b.Append('{')
                .Append(Json("criteriaVersion", CriteriaVersion)).Append(',')
                .Append("\"trainingIteration\":").Append(input.TrainingIteration).Append(',')
                .Append(Json("candidateModelId", input.Candidate.ModelId)).Append(',')
                .Append(Json("candidateModelSha256", input.Candidate.Sha256)).Append(',')
                .Append(Json("championModelId", input.Champion.ModelId)).Append(',')
                .Append(Json("championModelSha256", input.Champion.Sha256)).Append(',')
                .Append(Json("checkpointModelId", input.CurrentCheckpoint.ModelId)).Append(',')
                .Append(Json("checkpointModelSha256", input.CurrentCheckpoint.Sha256)).Append(',')
                .Append("\"currentGeneration\":").Append(CurrentGeneration).Append(',')
                .Append("\"plannedGeneration\":").Append(PlannedGeneration).Append(',')
                .Append("\"minimumCandidateWinRate\":").Append(Number(MinimumCandidateWinRate)).Append(',')
                .Append("\"maximumConsecutiveGenerations\":").Append(MaximumConsecutiveGenerations).Append(',')
                .Append(Json("preliminaryEvaluationId", input.PreliminarySummary == null ? string.Empty : input.PreliminarySummary.Identity.EvaluationId)).Append(',')
                .Append("\"preliminaryWinRate\":").Append(NullableNumber(PreliminaryWinRate)).Append(',')
                .Append(Json("confirmationEvaluationId", input.ConfirmationSummary == null ? string.Empty : input.ConfirmationSummary.Identity.EvaluationId)).Append(',')
                .Append("\"confirmationWinRate\":").Append(NullableNumber(ConfirmationWinRate)).Append(',')
                .Append("\"evaluationAuthenticityConfirmed\":").Append(Bool(input.EvaluationAuthenticityConfirmed)).Append(',')
                .Append("\"evaluationIntegrityConfirmed\":").Append(Bool(input.EvaluationIntegrityConfirmed)).Append(',')
                .Append("\"formalAdoptionCriteriaMet\":").Append(Bool(FormalAdoptionCriteriaMet)).Append(',')
                .Append(Json("action", Action.ToString())).Append(',')
                .Append("\"reasons\":[");
            for (int i = 0; i < reasons.Count; i++)
            {
                if (i > 0) b.Append(',');
                b.Append('"').Append(Escape(reasons[i])).Append('"');
            }
            b.Append("]}\n");
            return b.ToString();
        }

        private static string Json(string name, string value)
        {
            return "\"" + Escape(name) + "\":\"" + Escape(value) + "\"";
        }

        private static string Escape(string value)
        {
            return (value ?? string.Empty).Replace("\\", "\\\\")
                .Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n");
        }

        private static string Bool(bool value) => value ? "true" : "false";
        private static string Number(double value) => value.ToString("R", CultureInfo.InvariantCulture);
        private static string NullableNumber(double? value) => value.HasValue ? Number(value.Value) : "null";
    }

    /// <summary>
    /// 第5-D用の純粋な判定器です。ファイルコピー、モデル更新、進捗更新は行いません。
    /// </summary>
    public sealed class NormalCheckpointManagementEngine
    {
        private readonly NormalCheckpointManagementSettings settings;

        public NormalCheckpointManagementEngine(NormalCheckpointManagementSettings settings = null)
        {
            this.settings = settings ?? NormalCheckpointManagementSettings.Default;
        }

        public NormalTrainingBaseDecision SelectNextTrainingBase(
            NormalManagedModelRecord champion,
            NormalManagedModelRecord currentCheckpoint)
        {
            if (champion == null) throw new ArgumentNullException(nameof(champion));
            if (currentCheckpoint == null) throw new ArgumentNullException(nameof(currentCheckpoint));
            RequireState(champion, NormalManagedModelState.Champion, nameof(champion));
            if (currentCheckpoint.State != NormalManagedModelState.Checkpoint
                && currentCheckpoint.State != NormalManagedModelState.Champion)
                throw new ArgumentException("学習基点にはCheckpointまたはChampionだけを指定できます。", nameof(currentCheckpoint));

            bool lineageChanged = !currentCheckpoint.Matches(
                currentCheckpoint.TrainingStartChampionId,
                currentCheckpoint.TrainingStartChampionSha256)
                && (!string.Equals(currentCheckpoint.TrainingStartChampionId, champion.ModelId, StringComparison.Ordinal)
                    || !string.Equals(currentCheckpoint.TrainingStartChampionSha256, champion.Sha256, StringComparison.OrdinalIgnoreCase));
            bool isNewChampionSeries = !string.Equals(
                    currentCheckpoint.TrainingStartChampionId,
                    champion.ModelId,
                    StringComparison.Ordinal)
                || !string.Equals(
                    currentCheckpoint.TrainingStartChampionSha256,
                    champion.Sha256,
                    StringComparison.OrdinalIgnoreCase);

            if (lineageChanged || isNewChampionSeries
                || currentCheckpoint.Generation >= settings.MaximumConsecutiveGenerations)
            {
                string reason = isNewChampionSeries
                    ? "正式採用モデルが更新されたため、世代数を初期化してChampionから再出発します。"
                    : "連続更新世代上限に到達したため、Championから再出発します。";
                return new NormalTrainingBaseDecision(champion, true, 1, reason);
            }

            return new NormalTrainingBaseDecision(
                currentCheckpoint,
                false,
                currentCheckpoint.Generation + 1,
                "世代上限未満のため、現在のCheckpointを学習基点にできます。");
        }

        public NormalCheckpointDecisionRecord Decide(NormalCheckpointDecisionInput input)
        {
            if (input == null) throw new ArgumentNullException(nameof(input));
            ValidateRoles(input);
            var reasons = new List<string>();
            bool formalPassed = input.FormalAdoptionDecision != null
                && input.FormalAdoptionDecision.FormalAdoptionCriteriaMet;

            if (!MatchesChampionSeries(input.Candidate, input.Champion)
                || !MatchesChampionSeries(input.CurrentCheckpoint, input.Champion))
            {
                reasons.Add("学習開始時のChampionと現在のChampionが一致しないため、世代を引き継ぎません。");
                return Record(NormalCheckpointAction.RestartFromChampion, formalPassed, input, 0, reasons);
            }

            if (input.CurrentCheckpoint.Generation >= settings.MaximumConsecutiveGenerations)
            {
                reasons.Add("現在のCheckpointが連続更新世代上限に到達しています。");
                return Record(NormalCheckpointAction.RestartFromChampion, formalPassed, input, 0, reasons);
            }

            if (!input.Candidate.Matches(
                    input.Candidate.ModelId,
                    input.Candidate.Sha256)
                || !input.CurrentCheckpoint.Matches(
                    input.Candidate.ParentModelId,
                    input.Candidate.ParentModelSha256))
            {
                reasons.Add("候補モデルの親IDまたはSHA-256が現在のCheckpointと一致しません。");
                return Record(NormalCheckpointAction.UpdateProhibitedAbnormal, formalPassed, input,
                    input.CurrentCheckpoint.Generation, reasons);
            }

            int expectedGeneration = input.CurrentCheckpoint.Generation + 1;
            if (input.Candidate.Generation != expectedGeneration
                || input.Candidate.Generation > settings.MaximumConsecutiveGenerations)
            {
                reasons.Add("候補モデルの世代数が親Checkpointから一意に導けません。");
                return Record(NormalCheckpointAction.UpdateProhibitedAbnormal, formalPassed, input,
                    input.CurrentCheckpoint.Generation, reasons);
            }

            if (!input.EvaluationAuthenticityConfirmed || !input.EvaluationIntegrityConfirmed)
            {
                reasons.Add("評価データの真正性または完全性が確認されていません。");
                return Record(NormalCheckpointAction.PendingInsufficientEvaluation, formalPassed, input,
                    input.CurrentCheckpoint.Generation, reasons);
            }

            NormalCheckpointAction preliminaryFailure = ValidatePreliminary(input, reasons);
            if (preliminaryFailure != NormalCheckpointAction.CheckpointUpdateCandidate)
                return Record(preliminaryFailure, formalPassed, input,
                    input.CurrentCheckpoint.Generation, reasons);

            if (input.FormalAdoptionDecision != null && input.ConfirmationSummary == null)
            {
                reasons.Add("正式採用判定記録に対応する確認評価がありません。");
                return Record(NormalCheckpointAction.UpdateProhibitedAbnormal, formalPassed, input,
                    input.CurrentCheckpoint.Generation, reasons);
            }

            if (input.ConfirmationSummary != null)
            {
                NormalCheckpointAction confirmationFailure = ValidateConfirmation(input, reasons);
                if (confirmationFailure != NormalCheckpointAction.CheckpointUpdateCandidate)
                    return Record(confirmationFailure, formalPassed, input,
                        input.CurrentCheckpoint.Generation, reasons);
            }

            if (input.PreliminarySummary.CandidateWinRate < settings.MinimumCandidateWinRate)
            {
                reasons.Add("予備評価勝率が学習途中モデル更新基準を下回りました。");
                return Record(NormalCheckpointAction.MaintainCheckpoint, formalPassed, input,
                    input.CurrentCheckpoint.Generation, reasons);
            }

            if (string.Equals(input.Candidate.Sha256, input.CurrentCheckpoint.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                reasons.Add("候補モデルは現在のCheckpointと同一SHA-256のため、更新しません。");
                return Record(NormalCheckpointAction.MaintainCheckpoint, formalPassed, input,
                    input.CurrentCheckpoint.Generation, reasons);
            }

            reasons.Add("予備評価、安全条件、系譜及び世代上限の条件をすべて満たしました。");
            if (formalPassed)
                reasons.Add("正式採用条件合格は別判定として記録し、Champion更新は行いません。");
            return Record(NormalCheckpointAction.CheckpointUpdateCandidate, formalPassed, input,
                input.Candidate.Generation, reasons);
        }

        private NormalCheckpointAction ValidatePreliminary(
            NormalCheckpointDecisionInput input,
            List<string> reasons)
        {
            PairedEvaluationSummary summary = input.PreliminarySummary;
            if (summary == null)
            {
                reasons.Add("予備評価結果がありません。");
                return NormalCheckpointAction.PendingInsufficientEvaluation;
            }
            if (!MatchesEvaluationModels(summary, input.Candidate, input.Champion))
            {
                reasons.Add("予備評価のモデルIDまたはSHA-256が管理対象と一致しません。");
                return NormalCheckpointAction.UpdateProhibitedAbnormal;
            }
            NormalCheckpointEvaluationContract contract = input.EvaluationContract;
            if (!string.Equals(summary.Identity.SuiteId, contract.PreliminarySuiteId, StringComparison.Ordinal)
                || !string.Equals(summary.Identity.SuiteSha256, contract.PreliminarySuiteSha256, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(summary.Identity.SearchProfileId, contract.SearchProfileId, StringComparison.Ordinal)
                || !string.Equals(summary.Identity.SearchProfileSha256, contract.SearchProfileSha256, StringComparison.OrdinalIgnoreCase))
            {
                reasons.Add("予備評価の局面群または正式評価用探索プロファイルが契約値と一致しません。");
                return NormalCheckpointAction.UpdateProhibitedAbnormal;
            }
            if (summary.ExpectedPairCount != settings.RequiredPreliminaryPairCount
                || summary.CompletePairCount != settings.RequiredPreliminaryPairCount
                || !summary.AllPairsCompleteAndValid)
            {
                reasons.Add("予備評価20組40局が正常完了していません。");
                return HasAbnormal(summary)
                    ? NormalCheckpointAction.UpdateProhibitedAbnormal
                    : NormalCheckpointAction.PendingInsufficientEvaluation;
            }
            if (HasAbnormal(summary))
            {
                reasons.Add("予備評価に違法手、探索失敗、モデル読込失敗、フォールバックまたは異常終了があります。");
                return NormalCheckpointAction.UpdateProhibitedAbnormal;
            }
            return NormalCheckpointAction.CheckpointUpdateCandidate;
        }

        private NormalCheckpointAction ValidateConfirmation(
            NormalCheckpointDecisionInput input,
            List<string> reasons)
        {
            PairedEvaluationSummary summary = input.ConfirmationSummary;
            if (!MatchesEvaluationModels(summary, input.Candidate, input.Champion))
            {
                reasons.Add("確認評価のモデルIDまたはSHA-256が管理対象と一致しません。");
                return NormalCheckpointAction.UpdateProhibitedAbnormal;
            }
            if (!string.Equals(summary.Identity.SearchProfileId, input.EvaluationContract.SearchProfileId, StringComparison.Ordinal)
                || !string.Equals(summary.Identity.SearchProfileSha256, input.EvaluationContract.SearchProfileSha256, StringComparison.OrdinalIgnoreCase))
            {
                reasons.Add("確認評価が正式評価用探索プロファイルを使用していません。");
                return NormalCheckpointAction.UpdateProhibitedAbnormal;
            }
            try
            {
                NormalAdoptionDecisionEngine.RequireIndependentStages(
                    input.PreliminarySummary.Identity,
                    summary.Identity);
            }
            catch (InvalidOperationException exception)
            {
                reasons.Add("予備評価と確認評価が独立していません: " + exception.Message);
                return NormalCheckpointAction.UpdateProhibitedAbnormal;
            }
            if (!summary.AllPairsCompleteAndValid)
            {
                reasons.Add("提示された確認評価が正常完了していません。");
                return HasAbnormal(summary)
                    ? NormalCheckpointAction.UpdateProhibitedAbnormal
                    : NormalCheckpointAction.PendingInsufficientEvaluation;
            }
            if (HasAbnormal(summary))
            {
                reasons.Add("確認評価に安全上の異常があります。");
                return NormalCheckpointAction.UpdateProhibitedAbnormal;
            }
            if (summary.CandidateWinRate < settings.MinimumCandidateWinRate)
            {
                reasons.Add("完了済み確認評価で50％未満の性能低下が確認されたため、予備評価だけでは更新しません。");
                return NormalCheckpointAction.MaintainCheckpoint;
            }
            if (input.FormalAdoptionDecision != null
                && (!string.Equals(input.FormalAdoptionDecision.Summary.Identity.EvaluationId,
                        summary.Identity.EvaluationId,
                        StringComparison.Ordinal)
                    || !MatchesEvaluationModels(
                        input.FormalAdoptionDecision.Summary,
                        input.Candidate,
                        input.Champion)))
            {
                reasons.Add("正式採用判定記録の評価IDまたはモデル識別情報が確認評価と一致しません。");
                return NormalCheckpointAction.UpdateProhibitedAbnormal;
            }
            return NormalCheckpointAction.CheckpointUpdateCandidate;
        }

        private static bool MatchesEvaluationModels(
            PairedEvaluationSummary summary,
            NormalManagedModelRecord candidate,
            NormalManagedModelRecord champion)
        {
            return summary != null
                && candidate.Matches(summary.Identity.CandidateModelId, summary.Identity.CandidateModelSha256)
                && champion.Matches(summary.Identity.IncumbentModelId, summary.Identity.IncumbentModelSha256);
        }

        private static bool HasAbnormal(PairedEvaluationSummary summary)
        {
            return summary.AbnormalGameCount != 0
                || summary.IllegalMoveCount != 0
                || summary.SearchFailureCount != 0
                || summary.ModelLoadFailureCount != 0
                || summary.FallbackCount != 0
                || summary.AbnormalTerminationCount != 0;
        }

        private static bool MatchesChampionSeries(
            NormalManagedModelRecord model,
            NormalManagedModelRecord champion)
        {
            return string.Equals(model.TrainingStartChampionId, champion.ModelId, StringComparison.Ordinal)
                && string.Equals(model.TrainingStartChampionSha256, champion.Sha256, StringComparison.OrdinalIgnoreCase);
        }

        private static void ValidateRoles(NormalCheckpointDecisionInput input)
        {
            RequireState(input.Champion, NormalManagedModelState.Champion, nameof(input.Champion));
            if (input.CurrentCheckpoint.State != NormalManagedModelState.Checkpoint
                && input.CurrentCheckpoint.State != NormalManagedModelState.Champion)
                throw new ArgumentException("現在モデルはCheckpointまたはChampionでなければなりません。", nameof(input.CurrentCheckpoint));
            if (input.Candidate.State != NormalManagedModelState.Candidate
                && input.Candidate.State != NormalManagedModelState.PreliminaryPassed
                && input.Candidate.State != NormalManagedModelState.ConfirmationFailed
                && input.Candidate.State != NormalManagedModelState.FormalAdoptionCriteriaPassed)
                throw new ArgumentException("候補として扱えないモデル状態です。", nameof(input.Candidate));
        }

        private static void RequireState(
            NormalManagedModelRecord model,
            NormalManagedModelState expected,
            string name)
        {
            if (model.State != expected)
                throw new ArgumentException("モデル状態が" + expected + "ではありません。", name);
        }

        private NormalCheckpointDecisionRecord Record(
            NormalCheckpointAction action,
            bool formalPassed,
            NormalCheckpointDecisionInput input,
            int plannedGeneration,
            IEnumerable<string> reasons)
        {
            return new NormalCheckpointDecisionRecord(
                action,
                formalPassed,
                input,
                settings,
                plannedGeneration,
                reasons);
        }
    }
}
