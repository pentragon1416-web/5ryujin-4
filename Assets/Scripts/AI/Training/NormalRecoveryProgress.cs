using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Goryujin.AI
{
    public enum NormalLearningStage
    {
        Preparation,
        BaseModelVerification,
        SelfPlayGeneration,
        TrainingDataVerification,
        CandidateModelGeneration,
        PreliminaryEvaluation,
        PreliminaryDecision,
        ConfirmationEvaluation,
        IntermediateConfirmation,
        FinalConfirmation,
        FormalAdoptionDecision,
        CheckpointDecision,
        ModelUpdatePreparation,
        UpdateVerification,
        IterationCompletion,
    }

    public enum NormalWorkStatus
    {
        NotStarted,
        Running,
        Completed,
        Interrupted,
        Abnormal,
        ResumePending,
        RecoveryPending,
        NotRequired,
    }

    public enum NormalEvaluationPhase
    {
        Preliminary,
        Confirmation,
    }

    public enum NormalTrainingResumeAction
    {
        ContinueFromVerifiedSelfPlay,
        RegenerateIncompleteSelfPlay,
        RegenerateCandidateFromVerifiedData,
        ReuseVerifiedCandidate,
        ManualRecoveryRequired,
    }

    public enum NormalProtectedCommitKind
    {
        IterationCompletion,
        SeedAdvance,
        GenerationAdvance,
        AlphaReservation,
    }

    public sealed class NormalRecoveryContext
    {
        public int IterationNumber { get; }
        public string IterationId { get; }
        public string BaseModelId { get; }
        public string BaseModelSha256 { get; }
        public string ChampionModelId { get; }
        public string ChampionModelSha256 { get; }
        public string CheckpointModelId { get; }
        public string CheckpointModelSha256 { get; }
        public string TrainingSettingsSha256 { get; }
        public string SearchProfileId { get; }
        public string SearchProfileSha256 { get; }
        public string OpeningSuiteId { get; }
        public string OpeningSuiteSha256 { get; }
        public string EvaluationSeedManifestSha256 { get; }
        public string DecisionCriteriaVersion { get; }
        public string CheckpointCriteriaVersion { get; }
        public int Generation { get; }
        public string AlphaLedgerSha256 { get; }
        public string CanonicalText { get; }
        public string FingerprintSha256 { get; }

        public NormalRecoveryContext(
            int iterationNumber,
            string iterationId,
            string baseModelId,
            string baseModelSha256,
            string championModelId,
            string championModelSha256,
            string checkpointModelId,
            string checkpointModelSha256,
            string trainingSettingsSha256,
            string searchProfileId,
            string searchProfileSha256,
            string openingSuiteId,
            string openingSuiteSha256,
            string evaluationSeedManifestSha256,
            string decisionCriteriaVersion,
            string checkpointCriteriaVersion,
            int generation,
            string alphaLedgerSha256)
        {
            if (iterationNumber <= 0) throw new ArgumentOutOfRangeException(nameof(iterationNumber));
            if (generation < 0) throw new ArgumentOutOfRangeException(nameof(generation));
            IterationNumber = iterationNumber;
            IterationId = Require(iterationId, nameof(iterationId));
            BaseModelId = Require(baseModelId, nameof(baseModelId));
            BaseModelSha256 = RequireSha(baseModelSha256, nameof(baseModelSha256));
            ChampionModelId = Require(championModelId, nameof(championModelId));
            ChampionModelSha256 = RequireSha(championModelSha256, nameof(championModelSha256));
            CheckpointModelId = Require(checkpointModelId, nameof(checkpointModelId));
            CheckpointModelSha256 = RequireSha(checkpointModelSha256, nameof(checkpointModelSha256));
            TrainingSettingsSha256 = RequireSha(trainingSettingsSha256, nameof(trainingSettingsSha256));
            SearchProfileId = Require(searchProfileId, nameof(searchProfileId));
            SearchProfileSha256 = RequireSha(searchProfileSha256, nameof(searchProfileSha256));
            OpeningSuiteId = Require(openingSuiteId, nameof(openingSuiteId));
            OpeningSuiteSha256 = RequireSha(openingSuiteSha256, nameof(openingSuiteSha256));
            EvaluationSeedManifestSha256 = RequireSha(
                evaluationSeedManifestSha256,
                nameof(evaluationSeedManifestSha256));
            DecisionCriteriaVersion = Require(decisionCriteriaVersion, nameof(decisionCriteriaVersion));
            CheckpointCriteriaVersion = Require(checkpointCriteriaVersion, nameof(checkpointCriteriaVersion));
            Generation = generation;
            AlphaLedgerSha256 = RequireSha(alphaLedgerSha256, nameof(alphaLedgerSha256));
            CanonicalText = BuildCanonicalText();
            FingerprintSha256 = NormalRecoveryHash.Text(CanonicalText);
        }

        private string BuildCanonicalText()
        {
            var b = new StringBuilder();
            Append(b, "iterationNumber", IterationNumber.ToString(CultureInfo.InvariantCulture));
            Append(b, "iterationId", IterationId);
            Append(b, "baseModelId", BaseModelId);
            Append(b, "baseModelSha256", BaseModelSha256);
            Append(b, "championModelId", ChampionModelId);
            Append(b, "championModelSha256", ChampionModelSha256);
            Append(b, "checkpointModelId", CheckpointModelId);
            Append(b, "checkpointModelSha256", CheckpointModelSha256);
            Append(b, "trainingSettingsSha256", TrainingSettingsSha256);
            Append(b, "searchProfileId", SearchProfileId);
            Append(b, "searchProfileSha256", SearchProfileSha256);
            Append(b, "openingSuiteId", OpeningSuiteId);
            Append(b, "openingSuiteSha256", OpeningSuiteSha256);
            Append(b, "evaluationSeedManifestSha256", EvaluationSeedManifestSha256);
            Append(b, "decisionCriteriaVersion", DecisionCriteriaVersion);
            Append(b, "checkpointCriteriaVersion", CheckpointCriteriaVersion);
            Append(b, "generation", Generation.ToString(CultureInfo.InvariantCulture));
            Append(b, "alphaLedgerSha256", AlphaLedgerSha256);
            return b.ToString();
        }

        private static void Append(StringBuilder builder, string name, string value)
        {
            builder.Append(name).Append('=').Append(value).Append('\n');
        }

        internal static string Require(string value, string name)
        {
            if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("値が必要です。", name);
            return value;
        }

        internal static string RequireSha(string value, string name)
        {
            if (!NormalManagedModelRecord.IsSha256(value))
                throw new ArgumentException("SHA-256は64桁の16進数で指定してください。", name);
            return value.ToUpperInvariant();
        }
    }

    public sealed class NormalStageProgressRecord
    {
        public NormalLearningStage Stage { get; }
        public NormalWorkStatus Status { get; internal set; }
        public string Message { get; internal set; }
        public DateTimeOffset UpdatedUtc { get; internal set; }

        internal NormalStageProgressRecord(NormalLearningStage stage, DateTimeOffset now)
        {
            Stage = stage;
            Status = NormalWorkStatus.NotStarted;
            Message = string.Empty;
            UpdatedUtc = now;
        }
    }

    public sealed class NormalIterationRecoveryProgress
    {
        private readonly Dictionary<NormalLearningStage, NormalStageProgressRecord> stages;
        private readonly HashSet<string> completedSelfPlayIds = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> preliminaryPairIds = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> confirmationPairIds = new HashSet<string>(StringComparer.Ordinal);
        private string completionId;

        public NormalRecoveryContext Context { get; }
        public IReadOnlyDictionary<NormalLearningStage, NormalStageProgressRecord> Stages => stages;
        public int CompletedSelfPlayCount => completedSelfPlayIds.Count;
        public int CompletedPreliminaryPairCount => preliminaryPairIds.Count;
        public int CompletedConfirmationPairCount => confirmationPairIds.Count;
        public DateTimeOffset LastSavedUtc { get; private set; }
        public bool IsIterationCommitted => !string.IsNullOrEmpty(completionId);
        public string CompletionId => completionId ?? string.Empty;

        public NormalIterationRecoveryProgress(
            NormalRecoveryContext context,
            DateTimeOffset? createdUtc = null)
        {
            Context = context ?? throw new ArgumentNullException(nameof(context));
            DateTimeOffset now = (createdUtc ?? DateTimeOffset.UtcNow).ToUniversalTime();
            stages = Enum.GetValues(typeof(NormalLearningStage))
                .Cast<NormalLearningStage>()
                .ToDictionary(x => x, x => new NormalStageProgressRecord(x, now));
            LastSavedUtc = now;
        }

        public void Start(NormalLearningStage stage, DateTimeOffset? now = null)
        {
            NormalStageProgressRecord record = Get(stage);
            if (record.Status != NormalWorkStatus.NotStarted
                && record.Status != NormalWorkStatus.ResumePending)
                throw new InvalidOperationException(stage + "を開始できる状態ではありません。");
            Update(record, NormalWorkStatus.Running, "実行中", now);
        }

        public bool Complete(NormalLearningStage stage, string message, DateTimeOffset? now = null)
        {
            NormalStageProgressRecord record = Get(stage);
            if (record.Status == NormalWorkStatus.Completed) return false;
            if (record.Status != NormalWorkStatus.Running)
                throw new InvalidOperationException(stage + "は実行中ではありません。");
            Update(record, NormalWorkStatus.Completed, RequireMessage(message), now);
            return true;
        }

        public void MarkNotRequired(NormalLearningStage stage, string reason, DateTimeOffset? now = null)
        {
            NormalStageProgressRecord record = Get(stage);
            if (record.Status != NormalWorkStatus.NotStarted)
                throw new InvalidOperationException(stage + "は不要扱いに変更できません。");
            Update(record, NormalWorkStatus.NotRequired, RequireMessage(reason), now);
        }

        public void Interrupt(NormalLearningStage stage, string reason, DateTimeOffset? now = null)
        {
            NormalStageProgressRecord record = Get(stage);
            if (record.Status != NormalWorkStatus.Running)
                throw new InvalidOperationException(stage + "は実行中ではありません。");
            Update(record, NormalWorkStatus.Interrupted, RequireMessage(reason), now);
        }

        public void AwaitResume(NormalLearningStage stage, string reason, DateTimeOffset? now = null)
        {
            NormalStageProgressRecord record = Get(stage);
            if (record.Status != NormalWorkStatus.Interrupted)
                throw new InvalidOperationException(stage + "は中断状態ではありません。");
            Update(record, NormalWorkStatus.ResumePending, RequireMessage(reason), now);
        }

        public void MarkAbnormal(NormalLearningStage stage, string reason, DateTimeOffset? now = null)
        {
            NormalStageProgressRecord record = Get(stage);
            if (record.Status == NormalWorkStatus.Completed || record.Status == NormalWorkStatus.NotRequired)
                throw new InvalidOperationException("確定済み工程を異常状態へ変更できません。");
            Update(record, NormalWorkStatus.Abnormal, RequireMessage(reason), now);
        }

        public void AwaitRecovery(NormalLearningStage stage, string reason, DateTimeOffset? now = null)
        {
            NormalStageProgressRecord record = Get(stage);
            if (record.Status != NormalWorkStatus.Abnormal)
                throw new InvalidOperationException(stage + "は異常状態ではありません。");
            Update(record, NormalWorkStatus.RecoveryPending, RequireMessage(reason), now);
        }

        public bool RecordSelfPlayCompletion(string workId)
        {
            return completedSelfPlayIds.Add(NormalRecoveryContext.Require(workId, nameof(workId)));
        }

        public bool RecordEvaluationPairCompletion(NormalEvaluationPhase phase, string pairId)
        {
            if (!Enum.IsDefined(typeof(NormalEvaluationPhase), phase))
                throw new ArgumentOutOfRangeException(nameof(phase));
            string value = NormalRecoveryContext.Require(pairId, nameof(pairId));
            return phase == NormalEvaluationPhase.Preliminary
                ? preliminaryPairIds.Add(value)
                : confirmationPairIds.Add(value);
        }

        public bool TryFinalize(string requestedCompletionId, DateTimeOffset? now = null)
        {
            string id = NormalRecoveryContext.Require(requestedCompletionId, nameof(requestedCompletionId));
            if (IsIterationCommitted)
            {
                if (!string.Equals(completionId, id, StringComparison.Ordinal))
                    throw new InvalidOperationException("別の完了IDで二重確定できません。");
                return false;
            }
            foreach (KeyValuePair<NormalLearningStage, NormalStageProgressRecord> pair in stages)
            {
                if (pair.Key == NormalLearningStage.IterationCompletion) continue;
                if (pair.Value.Status != NormalWorkStatus.Completed
                    && pair.Value.Status != NormalWorkStatus.NotRequired)
                    throw new InvalidOperationException("未確定工程があります: " + pair.Key);
            }
            NormalStageProgressRecord final = Get(NormalLearningStage.IterationCompletion);
            if (final.Status == NormalWorkStatus.NotStarted) Start(NormalLearningStage.IterationCompletion, now);
            Complete(NormalLearningStage.IterationCompletion, "学習反復を正常確定", now);
            completionId = id;
            Touch(now);
            return true;
        }

        public NormalLearningStage? NextStage()
        {
            foreach (NormalLearningStage stage in Enum.GetValues(typeof(NormalLearningStage)))
            {
                NormalWorkStatus status = Get(stage).Status;
                if (status != NormalWorkStatus.Completed && status != NormalWorkStatus.NotRequired)
                    return stage;
            }
            return null;
        }

        public string BuildCanonicalSnapshot()
        {
            var b = new StringBuilder();
            b.Append("format=normal-iteration-recovery-v1\n")
                .Append("contextSha256=").Append(Context.FingerprintSha256).Append('\n')
                .Append("completionId=").Append(completionId ?? string.Empty).Append('\n')
                .Append("lastSavedUtc=").Append(LastSavedUtc.ToString("O", CultureInfo.InvariantCulture)).Append('\n');
            foreach (NormalLearningStage stage in Enum.GetValues(typeof(NormalLearningStage)))
            {
                NormalStageProgressRecord record = Get(stage);
                b.Append("stage|").Append(stage).Append('|').Append(record.Status).Append('|')
                    .Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(record.Message ?? string.Empty))).Append('|')
                    .Append(record.UpdatedUtc.ToString("O", CultureInfo.InvariantCulture)).Append('\n');
            }
            AppendSet(b, "selfplay", completedSelfPlayIds);
            AppendSet(b, "preliminaryPair", preliminaryPairIds);
            AppendSet(b, "confirmationPair", confirmationPairIds);
            return b.ToString();
        }

        public static NormalIterationRecoveryProgress ParseCanonicalSnapshot(
            NormalRecoveryContext expectedContext,
            string snapshot)
        {
            if (expectedContext == null) throw new ArgumentNullException(nameof(expectedContext));
            if (string.IsNullOrWhiteSpace(snapshot))
                throw new ArgumentException("進捗スナップショットは必須です。", nameof(snapshot));

            string[] lines = snapshot.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
            if (lines.Length < 4 || !string.Equals(lines[0], "format=normal-iteration-recovery-v1", StringComparison.Ordinal))
                throw new FormatException("進捗スナップショットの形式が不正です。");
            string contextSha = Value(lines[1], "contextSha256");
            if (!string.Equals(contextSha, expectedContext.FingerprintSha256, StringComparison.Ordinal))
                throw new InvalidOperationException("再開コンテキストのSHA-256が一致しません。");
            string savedCompletionId = Value(lines[2], "completionId");
            DateTimeOffset savedUtc = ParseUtc(Value(lines[3], "lastSavedUtc"));
            var progress = new NormalIterationRecoveryProgress(expectedContext, savedUtc);
            var seenStages = new HashSet<NormalLearningStage>();

            for (int index = 4; index < lines.Length; index++)
            {
                string line = lines[index];
                string[] fields = line.Split('|');
                if (fields.Length == 5 && string.Equals(fields[0], "stage", StringComparison.Ordinal))
                {
                    if (!Enum.TryParse(fields[1], out NormalLearningStage stage)
                        || !Enum.IsDefined(typeof(NormalLearningStage), stage)
                        || !Enum.TryParse(fields[2], out NormalWorkStatus status)
                        || !Enum.IsDefined(typeof(NormalWorkStatus), status)
                        || !seenStages.Add(stage))
                        throw new FormatException("工程状態が不正または重複しています。");
                    string message;
                    try
                    {
                        message = Encoding.UTF8.GetString(Convert.FromBase64String(fields[3]));
                    }
                    catch (FormatException ex)
                    {
                        throw new FormatException("工程メッセージが破損しています。", ex);
                    }
                    NormalStageProgressRecord record = progress.Get(stage);
                    record.Status = status;
                    record.Message = message;
                    record.UpdatedUtc = ParseUtc(fields[4]);
                    continue;
                }
                if (fields.Length == 2)
                {
                    string value;
                    try
                    {
                        value = Encoding.UTF8.GetString(Convert.FromBase64String(fields[1]));
                    }
                    catch (FormatException ex)
                    {
                        throw new FormatException("完了IDが破損しています。", ex);
                    }
                    HashSet<string> target = fields[0] == "selfplay"
                        ? progress.completedSelfPlayIds
                        : fields[0] == "preliminaryPair"
                            ? progress.preliminaryPairIds
                            : fields[0] == "confirmationPair"
                                ? progress.confirmationPairIds
                                : null;
                    if (target == null || !target.Add(value))
                        throw new FormatException("完了IDの分類が不正、または重複しています。");
                    continue;
                }
                throw new FormatException("進捗スナップショットに不正な行があります。");
            }
            if (seenStages.Count != Enum.GetValues(typeof(NormalLearningStage)).Length)
                throw new FormatException("工程状態が不足しています。");
            progress.completionId = string.IsNullOrEmpty(savedCompletionId) ? null : savedCompletionId;
            progress.LastSavedUtc = savedUtc;
            if (progress.IsIterationCommitted
                && progress.Get(NormalLearningStage.IterationCompletion).Status != NormalWorkStatus.Completed)
                throw new FormatException("反復確定IDと完了工程の状態が矛盾しています。");
            return progress;
        }

        private static void AppendSet(StringBuilder b, string label, IEnumerable<string> source)
        {
            foreach (string value in source.OrderBy(x => x, StringComparer.Ordinal))
                b.Append(label).Append('|')
                    .Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(value))).Append('\n');
        }

        private NormalStageProgressRecord Get(NormalLearningStage stage)
        {
            if (!stages.TryGetValue(stage, out NormalStageProgressRecord record))
                throw new ArgumentOutOfRangeException(nameof(stage));
            return record;
        }

        private void Update(
            NormalStageProgressRecord record,
            NormalWorkStatus status,
            string message,
            DateTimeOffset? now)
        {
            record.Status = status;
            record.Message = message;
            record.UpdatedUtc = (now ?? DateTimeOffset.UtcNow).ToUniversalTime();
            LastSavedUtc = record.UpdatedUtc;
        }

        private void Touch(DateTimeOffset? now)
        {
            LastSavedUtc = (now ?? DateTimeOffset.UtcNow).ToUniversalTime();
        }

        private static string RequireMessage(string value)
        {
            return NormalRecoveryContext.Require(value, nameof(value));
        }

        private static string Value(string line, string expectedName)
        {
            string prefix = expectedName + "=";
            if (line == null || !line.StartsWith(prefix, StringComparison.Ordinal))
                throw new FormatException(expectedName + "がありません。");
            return line.Substring(prefix.Length);
        }

        private static DateTimeOffset ParseUtc(string value)
        {
            if (!DateTimeOffset.TryParseExact(
                value,
                "O",
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out DateTimeOffset result))
                throw new FormatException("日時形式が不正です。");
            return result.ToUniversalTime();
        }
    }

    public sealed class NormalIterationRecoveryRepository
    {
        private readonly string progressPath;
        private readonly string backupDirectory;

        public NormalIterationRecoveryRepository(string progressPath, string backupDirectory)
        {
            this.progressPath = Path.GetFullPath(
                NormalRecoveryContext.Require(progressPath, nameof(progressPath)));
            this.backupDirectory = Path.GetFullPath(
                NormalRecoveryContext.Require(backupDirectory, nameof(backupDirectory)));
        }

        public void SaveNew(NormalIterationRecoveryProgress progress)
        {
            if (progress == null) throw new ArgumentNullException(nameof(progress));
            NormalSafeFileStore.WriteNewEnvelope(progressPath, progress.BuildCanonicalSnapshot());
        }

        public void Replace(NormalIterationRecoveryProgress progress, string expectedFileSha256)
        {
            if (progress == null) throw new ArgumentNullException(nameof(progress));
            NormalSafeFileStore.ReplaceEnvelope(
                progressPath,
                progress.BuildCanonicalSnapshot(),
                NormalRecoveryContext.RequireSha(expectedFileSha256, nameof(expectedFileSha256)),
                backupDirectory);
        }

        public NormalIterationRecoveryProgress Load(NormalRecoveryContext expectedContext)
        {
            return NormalIterationRecoveryProgress.ParseCanonicalSnapshot(
                expectedContext,
                NormalSafeFileStore.ReadEnvelope(progressPath));
        }
    }

    public sealed class NormalResumeValidationResult
    {
        private readonly List<string> mismatches;
        public bool CanResume => mismatches.Count == 0;
        public IReadOnlyList<string> Mismatches => mismatches;
        public NormalLearningStage? NextStage { get; }

        internal NormalResumeValidationResult(
            IEnumerable<string> mismatches,
            NormalLearningStage? nextStage)
        {
            this.mismatches = new List<string>(mismatches ?? Array.Empty<string>());
            NextStage = nextStage;
        }
    }

    public static class NormalResumeValidator
    {
        public static NormalResumeValidationResult Validate(
            NormalRecoveryContext expected,
            NormalRecoveryContext actual,
            NormalIterationRecoveryProgress progress)
        {
            if (expected == null) throw new ArgumentNullException(nameof(expected));
            if (actual == null) throw new ArgumentNullException(nameof(actual));
            if (progress == null) throw new ArgumentNullException(nameof(progress));
            var errors = new List<string>();
            Compare(errors, "学習回数", expected.IterationNumber, actual.IterationNumber);
            Compare(errors, "反復ID", expected.IterationId, actual.IterationId);
            Compare(errors, "基礎モデルID", expected.BaseModelId, actual.BaseModelId);
            Compare(errors, "基礎モデルSHA", expected.BaseModelSha256, actual.BaseModelSha256);
            Compare(errors, "Champion ID", expected.ChampionModelId, actual.ChampionModelId);
            Compare(errors, "Champion SHA", expected.ChampionModelSha256, actual.ChampionModelSha256);
            Compare(errors, "Checkpoint ID", expected.CheckpointModelId, actual.CheckpointModelId);
            Compare(errors, "Checkpoint SHA", expected.CheckpointModelSha256, actual.CheckpointModelSha256);
            Compare(errors, "学習条件", expected.TrainingSettingsSha256, actual.TrainingSettingsSha256);
            Compare(errors, "探索プロファイルID", expected.SearchProfileId, actual.SearchProfileId);
            Compare(errors, "探索プロファイルSHA", expected.SearchProfileSha256, actual.SearchProfileSha256);
            Compare(errors, "評価局面群ID", expected.OpeningSuiteId, actual.OpeningSuiteId);
            Compare(errors, "評価局面群SHA", expected.OpeningSuiteSha256, actual.OpeningSuiteSha256);
            Compare(errors, "評価シード", expected.EvaluationSeedManifestSha256, actual.EvaluationSeedManifestSha256);
            Compare(errors, "正式判定条件", expected.DecisionCriteriaVersion, actual.DecisionCriteriaVersion);
            Compare(errors, "Checkpoint条件", expected.CheckpointCriteriaVersion, actual.CheckpointCriteriaVersion);
            Compare(errors, "世代", expected.Generation, actual.Generation);
            Compare(errors, "有意水準管理", expected.AlphaLedgerSha256, actual.AlphaLedgerSha256);
            if (!string.Equals(progress.Context.FingerprintSha256, expected.FingerprintSha256, StringComparison.Ordinal))
                errors.Add("進捗記録のコンテキストが期待値と一致しません。");
            if (progress.Stages.Values.Any(x => x.Status == NormalWorkStatus.Abnormal
                || x.Status == NormalWorkStatus.RecoveryPending))
                errors.Add("異常又は復元待ち工程があるため自動再開できません。");
            return new NormalResumeValidationResult(errors, progress.NextStage());
        }

        private static void Compare(List<string> errors, string label, string expected, string actual)
        {
            if (!string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase))
                errors.Add(label + "が一致しません。");
        }

        private static void Compare(List<string> errors, string label, int expected, int actual)
        {
            if (expected != actual) errors.Add(label + "が一致しません。");
        }
    }

    public sealed class NormalSelfPlayWorkItem
    {
        public string WorkId { get; }
        public int Seed { get; }
        public string ConditionsSha256 { get; }

        public NormalSelfPlayWorkItem(string workId, int seed, string conditionsSha256)
        {
            WorkId = NormalRecoveryContext.Require(workId, nameof(workId));
            Seed = seed;
            ConditionsSha256 = NormalRecoveryContext.RequireSha(conditionsSha256, nameof(conditionsSha256));
        }
    }

    public sealed class NormalSelfPlayArtifact
    {
        public string WorkId { get; }
        public int Seed { get; }
        public string ConditionsSha256 { get; }
        public string ArtifactSha256 { get; }
        public bool IsComplete { get; }
        public bool IsValidated { get; }

        public NormalSelfPlayArtifact(
            string workId,
            int seed,
            string conditionsSha256,
            string artifactSha256,
            bool isComplete,
            bool isValidated)
        {
            WorkId = NormalRecoveryContext.Require(workId, nameof(workId));
            Seed = seed;
            ConditionsSha256 = NormalRecoveryContext.RequireSha(conditionsSha256, nameof(conditionsSha256));
            ArtifactSha256 = NormalRecoveryContext.RequireSha(artifactSha256, nameof(artifactSha256));
            IsComplete = isComplete;
            IsValidated = isValidated;
            if (isValidated && !isComplete)
                throw new ArgumentException("未完了成果物を検証済みにできません。");
        }
    }

    public sealed class NormalSelfPlayResumeLedger
    {
        private readonly Dictionary<string, NormalSelfPlayWorkItem> expected;
        private readonly Dictionary<string, NormalSelfPlayArtifact> artifacts =
            new Dictionary<string, NormalSelfPlayArtifact>(StringComparer.Ordinal);

        public NormalSelfPlayResumeLedger(IEnumerable<NormalSelfPlayWorkItem> workItems)
        {
            if (workItems == null) throw new ArgumentNullException(nameof(workItems));
            expected = new Dictionary<string, NormalSelfPlayWorkItem>(StringComparer.Ordinal);
            foreach (NormalSelfPlayWorkItem item in workItems)
            {
                if (item == null || expected.ContainsKey(item.WorkId))
                    throw new ArgumentException("自己対戦作業IDが空または重複しています。", nameof(workItems));
                expected.Add(item.WorkId, item);
            }
            if (expected.Count == 0) throw new ArgumentException("自己対戦作業が必要です。", nameof(workItems));
        }

        public bool Record(NormalSelfPlayArtifact artifact)
        {
            if (artifact == null) throw new ArgumentNullException(nameof(artifact));
            if (!expected.TryGetValue(artifact.WorkId, out NormalSelfPlayWorkItem item))
                throw new InvalidOperationException("予定されていない自己対戦作業です。");
            if (item.Seed != artifact.Seed
                || !string.Equals(item.ConditionsSha256, artifact.ConditionsSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("自己対戦シード又は条件が一致しません。");
            if (artifacts.TryGetValue(artifact.WorkId, out NormalSelfPlayArtifact existing))
            {
                bool same = existing.Seed == artifact.Seed
                    && string.Equals(existing.ConditionsSha256, artifact.ConditionsSha256, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(existing.ArtifactSha256, artifact.ArtifactSha256, StringComparison.OrdinalIgnoreCase)
                    && existing.IsComplete == artifact.IsComplete
                    && existing.IsValidated == artifact.IsValidated;
                if (same) return false;
                throw new InvalidOperationException("同一自己対戦作業を異なる内容で上書きできません。");
            }
            artifacts.Add(artifact.WorkId, artifact);
            return true;
        }

        public IReadOnlyList<NormalSelfPlayWorkItem> GetPendingWork()
        {
            return expected.Values
                .Where(x => !artifacts.TryGetValue(x.WorkId, out NormalSelfPlayArtifact a)
                    || !a.IsComplete || !a.IsValidated)
                .OrderBy(x => x.WorkId, StringComparer.Ordinal).ToList();
        }

        public int ValidatedCount => artifacts.Values.Count(x => x.IsComplete && x.IsValidated);
    }

    public sealed class NormalTrainingResumeDecision
    {
        public NormalTrainingResumeAction Action { get; }
        public string Reason { get; }

        internal NormalTrainingResumeDecision(NormalTrainingResumeAction action, string reason)
        {
            Action = action;
            Reason = reason;
        }
    }

    public static class NormalTrainingRecoveryPlanner
    {
        public static NormalTrainingResumeDecision Decide(
            bool selfPlayComplete,
            bool trainingDataValidated,
            bool candidateFileExists,
            bool candidateFileValidated,
            bool trainingConditionsMatch)
        {
            if (!trainingConditionsMatch)
                return new NormalTrainingResumeDecision(
                    NormalTrainingResumeAction.ManualRecoveryRequired,
                    "学習条件が変更されているため自動再開できません。");
            if (!selfPlayComplete)
                return new NormalTrainingResumeDecision(
                    NormalTrainingResumeAction.RegenerateIncompleteSelfPlay,
                    "未完了の自己対戦だけを同じシードで再実行します。");
            if (!trainingDataValidated)
                return new NormalTrainingResumeDecision(
                    NormalTrainingResumeAction.ContinueFromVerifiedSelfPlay,
                    "自己対戦成果を再利用し、学習データ検証から再開します。");
            if (candidateFileExists && candidateFileValidated)
                return new NormalTrainingResumeDecision(
                    NormalTrainingResumeAction.ReuseVerifiedCandidate,
                    "検証済み候補モデルを再利用します。");
            return new NormalTrainingResumeDecision(
                NormalTrainingResumeAction.RegenerateCandidateFromVerifiedData,
                "Pythonの途中状態は復元せず、検証済みデータと基礎モデルから候補生成をやり直します。");
        }
    }

    public sealed class NormalProtectedCommit
    {
        public string OperationId { get; }
        public NormalProtectedCommitKind Kind { get; }
        public string ResourceKey { get; }
        public int Delta { get; }
        public string SourceRecordSha256 { get; }

        public NormalProtectedCommit(
            string operationId,
            NormalProtectedCommitKind kind,
            string resourceKey,
            int delta,
            string sourceRecordSha256)
        {
            OperationId = NormalRecoveryContext.Require(operationId, nameof(operationId));
            if (!Enum.IsDefined(typeof(NormalProtectedCommitKind), kind))
                throw new ArgumentOutOfRangeException(nameof(kind));
            Kind = kind;
            ResourceKey = NormalRecoveryContext.Require(resourceKey, nameof(resourceKey));
            if (delta <= 0) throw new ArgumentOutOfRangeException(nameof(delta));
            Delta = delta;
            SourceRecordSha256 = NormalRecoveryContext.RequireSha(sourceRecordSha256, nameof(sourceRecordSha256));
        }
    }

    public sealed class NormalProtectedCommitLedger
    {
        private readonly Dictionary<string, NormalProtectedCommit> byOperation =
            new Dictionary<string, NormalProtectedCommit>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> resourceOwners =
            new Dictionary<string, string>(StringComparer.Ordinal);

        public bool TryCommit(NormalProtectedCommit commit)
        {
            if (commit == null) throw new ArgumentNullException(nameof(commit));
            if (byOperation.TryGetValue(commit.OperationId, out NormalProtectedCommit existing))
            {
                if (Same(existing, commit)) return false;
                throw new InvalidOperationException("同じ操作IDを異なる内容で再利用できません。");
            }
            string resource = commit.Kind + "|" + commit.ResourceKey;
            if (resourceOwners.ContainsKey(resource))
                throw new InvalidOperationException("同じ確定対象を別操作で二重更新できません。");
            byOperation.Add(commit.OperationId, commit);
            resourceOwners.Add(resource, commit.OperationId);
            return true;
        }

        public int Sum(NormalProtectedCommitKind kind)
        {
            return byOperation.Values.Where(x => x.Kind == kind).Sum(x => x.Delta);
        }

        private static bool Same(NormalProtectedCommit a, NormalProtectedCommit b)
        {
            return a.Kind == b.Kind && a.ResourceKey == b.ResourceKey && a.Delta == b.Delta
                && string.Equals(a.SourceRecordSha256, b.SourceRecordSha256, StringComparison.OrdinalIgnoreCase);
        }
    }

    public enum NormalAlphaReservationState
    {
        Reserved,
        Interrupted,
        Abandoned,
        Completed,
    }

    public sealed class NormalAlphaReservation
    {
        public string EvaluationId { get; }
        public string CandidateSha256 { get; }
        public int AttemptNumber { get; }
        public double AssignedAlpha { get; }
        public NormalAlphaReservationState State { get; internal set; }

        internal NormalAlphaReservation(
            string evaluationId,
            string candidateSha256,
            int attemptNumber,
            double assignedAlpha)
        {
            EvaluationId = evaluationId;
            CandidateSha256 = candidateSha256;
            AttemptNumber = attemptNumber;
            AssignedAlpha = assignedAlpha;
            State = NormalAlphaReservationState.Reserved;
        }
    }

    public sealed class NormalAlphaReservationLedger
    {
        private readonly Dictionary<string, NormalAlphaReservation> reservations =
            new Dictionary<string, NormalAlphaReservation>(StringComparer.Ordinal);

        public IReadOnlyCollection<NormalAlphaReservation> Reservations => reservations.Values;

        public bool Reserve(
            string evaluationId,
            string candidateSha256,
            int attemptNumber,
            double assignedAlpha)
        {
            string id = NormalRecoveryContext.Require(evaluationId, nameof(evaluationId));
            string sha = NormalRecoveryContext.RequireSha(candidateSha256, nameof(candidateSha256));
            if (attemptNumber <= 0) throw new ArgumentOutOfRangeException(nameof(attemptNumber));
            if (assignedAlpha <= 0d || assignedAlpha >= 1d)
                throw new ArgumentOutOfRangeException(nameof(assignedAlpha));
            if (reservations.TryGetValue(id, out NormalAlphaReservation existing))
            {
                if (string.Equals(existing.CandidateSha256, sha, StringComparison.OrdinalIgnoreCase)
                    && existing.AttemptNumber == attemptNumber
                    && existing.AssignedAlpha.Equals(assignedAlpha))
                {
                    if (existing.State == NormalAlphaReservationState.Interrupted)
                        existing.State = NormalAlphaReservationState.Reserved;
                    else if (existing.State == NormalAlphaReservationState.Abandoned)
                        throw new InvalidOperationException("放棄済みの有意水準予約は再利用できません。");
                    else if (existing.State == NormalAlphaReservationState.Completed)
                        throw new InvalidOperationException("完了済みの有意水準予約は再利用できません。");
                    return false;
                }
                throw new InvalidOperationException("同一評価IDの有意水準予約内容が変わっています。");
            }
            if (reservations.Values.Any(x => string.Equals(
                x.CandidateSha256, sha, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("同一候補を別評価IDで再予約できません。");
            if (reservations.Values.Any(x => x.AttemptNumber == attemptNumber))
                throw new InvalidOperationException("同じ通算確認評価番号を二重予約できません。");
            reservations.Add(id, new NormalAlphaReservation(id, sha, attemptNumber, assignedAlpha));
            return true;
        }

        public void MarkInterrupted(string evaluationId) => SetState(
            evaluationId, NormalAlphaReservationState.Interrupted);
        public void MarkAbandoned(string evaluationId) => SetState(
            evaluationId, NormalAlphaReservationState.Abandoned);
        public void MarkCompleted(string evaluationId) => SetState(
            evaluationId, NormalAlphaReservationState.Completed);

        private void SetState(string evaluationId, NormalAlphaReservationState state)
        {
            string id = NormalRecoveryContext.Require(evaluationId, nameof(evaluationId));
            if (!reservations.TryGetValue(id, out NormalAlphaReservation value))
                throw new KeyNotFoundException("有意水準予約がありません。");
            if (value.State == NormalAlphaReservationState.Completed && state != value.State)
                throw new InvalidOperationException("完了済み予約を変更できません。");
            if (value.State == NormalAlphaReservationState.Abandoned && state != value.State)
                throw new InvalidOperationException("放棄済み有意水準を再利用できません。");
            value.State = state;
        }
    }

    public static class NormalRecoveryStatusFormatter
    {
        public static string Format(
            NormalIterationRecoveryProgress progress,
            NormalResumeValidationResult validation,
            int expectedSelfPlayCount,
            int expectedEvaluationPairCount)
        {
            if (progress == null) throw new ArgumentNullException(nameof(progress));
            if (validation == null) throw new ArgumentNullException(nameof(validation));
            NormalLearningStage? next = progress.NextStage();
            NormalStageProgressRecord running = progress.Stages.Values.FirstOrDefault(
                x => x.Status == NormalWorkStatus.Running);
            bool interrupted = progress.Stages.Values.Any(
                x => x.Status == NormalWorkStatus.Interrupted
                    || x.Status == NormalWorkStatus.ResumePending);
            var b = new StringBuilder();
            b.Append("学習回数: ").Append(progress.Context.IterationNumber).Append('\n')
                .Append("現在工程: ").Append(running == null ? "なし" : running.Stage.ToString()).Append('\n')
                .Append("完了工程: ").Append(progress.Stages.Values.Count(x => x.Status == NormalWorkStatus.Completed)).Append("/15\n")
                .Append("自己対戦: ").Append(progress.CompletedSelfPlayCount).Append('/').Append(expectedSelfPlayCount).Append('\n')
                .Append("評価ペア: ").Append(progress.CompletedPreliminaryPairCount + progress.CompletedConfirmationPairCount)
                .Append('/').Append(expectedEvaluationPairCount).Append('\n')
                .Append("中断: ").Append(interrupted ? "あり" : "なし").Append('\n')
                .Append("再開可能: ").Append(validation.CanResume ? "はい" : "いいえ").Append('\n')
                .Append("異常: ").Append(validation.Mismatches.Count == 0 ? "なし" : string.Join(" / ", validation.Mismatches)).Append('\n')
                .Append("最終正常保存: ").Append(progress.LastSavedUtc.ToString("O", CultureInfo.InvariantCulture)).Append('\n')
                .Append("次工程: ").Append(next.HasValue ? next.Value.ToString() : "なし");
            return b.ToString();
        }
    }

    internal static class NormalRecoveryHash
    {
        public static string Text(string value)
        {
            return PairedEvaluationHash.Text(value ?? string.Empty);
        }
    }
}
