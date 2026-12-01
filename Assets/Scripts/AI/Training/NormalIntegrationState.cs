using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Goryujin.AI
{
    public sealed class NormalIntegrationModelLineage
    {
        public string ChampionId { get; }
        public string ChampionSha256 { get; }
        public int ChampionGeneration { get; }
        public string CheckpointId { get; }
        public string CheckpointSha256 { get; }
        public int CheckpointGeneration { get; }
        public string CheckpointParentId { get; }
        public string CheckpointParentSha256 { get; }

        public NormalIntegrationModelLineage(
            string championId,
            string championSha256,
            int championGeneration,
            string checkpointId,
            string checkpointSha256,
            int checkpointGeneration,
            string checkpointParentId,
            string checkpointParentSha256)
        {
            ChampionId = Require(championId, nameof(championId));
            ChampionSha256 = RequireSha(championSha256, nameof(championSha256));
            CheckpointId = Require(checkpointId, nameof(checkpointId));
            CheckpointSha256 = RequireSha(checkpointSha256, nameof(checkpointSha256));
            CheckpointParentId = Require(checkpointParentId, nameof(checkpointParentId));
            CheckpointParentSha256 = RequireSha(checkpointParentSha256, nameof(checkpointParentSha256));
            if (championGeneration != 0) throw new ArgumentOutOfRangeException(nameof(championGeneration));
            if (checkpointGeneration < 0 || checkpointGeneration > 5)
                throw new ArgumentOutOfRangeException(nameof(checkpointGeneration));
            ChampionGeneration = championGeneration;
            CheckpointGeneration = checkpointGeneration;
            Validate();
        }

        public void Validate()
        {
            if (CheckpointGeneration == 0)
            {
                if (!string.Equals(ChampionId, CheckpointId, StringComparison.Ordinal)
                    || !string.Equals(ChampionSha256, CheckpointSha256, StringComparison.Ordinal)
                    || !string.Equals(ChampionId, CheckpointParentId, StringComparison.Ordinal)
                    || !string.Equals(ChampionSha256, CheckpointParentSha256, StringComparison.Ordinal))
                    throw new InvalidOperationException("世代0のCheckpointはChampionと完全一致する必要があります。");
                return;
            }
            if (string.Equals(ChampionId, CheckpointId, StringComparison.Ordinal)
                || string.Equals(ChampionSha256, CheckpointSha256, StringComparison.Ordinal))
                throw new InvalidOperationException("世代1以降のCheckpointはChampionと異なる必要があります。");
            if (string.IsNullOrWhiteSpace(CheckpointParentId)
                || !NormalManagedModelRecord.IsSha256(CheckpointParentSha256))
                throw new InvalidOperationException("Checkpoint系譜の親情報が不正です。");
        }

        private static string Require(string value, string name)
        {
            if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException(name + "は必須です。", name);
            return value.Trim();
        }

        private static string RequireSha(string value, string name)
        {
            string result = Require(value, name).ToUpperInvariant();
            if (!NormalManagedModelRecord.IsSha256(result))
                throw new ArgumentException(name + "はSHA-256である必要があります。", name);
            return result;
        }
    }

    public sealed class NormalIntegrationState
    {
        public const int FormatVersion = 1;

        public string SettingsVersion { get; }
        public int IterationNumber { get; }
        public int CompletedIterations { get; }
        public int NextSelfPlaySeed { get; }
        public int ConfirmationAttemptCount { get; private set; }
        public NormalIntegrationModelLineage Lineage { get; }
        public string CompletionId { get; private set; }
        public string TransactionId { get; private set; }
        public string IntentDigest { get; private set; }
        public bool RealExecutionArmed => false;

        public NormalIntegrationState(
            string settingsVersion,
            int iterationNumber,
            int completedIterations,
            int nextSelfPlaySeed,
            int confirmationAttemptCount,
            NormalIntegrationModelLineage lineage)
        {
            SettingsVersion = Require(settingsVersion, nameof(settingsVersion));
            if (iterationNumber <= 0) throw new ArgumentOutOfRangeException(nameof(iterationNumber));
            if (completedIterations < 0 || completedIterations + 1 != iterationNumber)
                throw new ArgumentOutOfRangeException(nameof(completedIterations));
            if (nextSelfPlaySeed < 0) throw new ArgumentOutOfRangeException(nameof(nextSelfPlaySeed));
            if (confirmationAttemptCount < 0) throw new ArgumentOutOfRangeException(nameof(confirmationAttemptCount));
            IterationNumber = iterationNumber;
            CompletedIterations = completedIterations;
            NextSelfPlaySeed = nextSelfPlaySeed;
            ConfirmationAttemptCount = confirmationAttemptCount;
            Lineage = lineage ?? throw new ArgumentNullException(nameof(lineage));
            Lineage.Validate();
        }

        public static NormalIntegrationState CreateApprovedStage5F2Initial(string modelSha256)
        {
            var lineage = new NormalIntegrationModelLineage(
                NormalIntegratedLearningSettings.ApprovedChampionId,
                modelSha256,
                0,
                NormalIntegratedLearningSettings.ApprovedChampionId,
                modelSha256,
                0,
                NormalIntegratedLearningSettings.ApprovedChampionId,
                modelSha256);
            return new NormalIntegrationState(
                NormalIntegratedLearningSettings.ApprovedVersion, 51, 50, 30610, 0, lineage);
        }

        public int NextConfirmationAttemptNumber => ConfirmationAttemptCount + 1;

        public void RecordConfirmationReservation(int attemptNumber)
        {
            if (attemptNumber != ConfirmationAttemptCount + 1)
                throw new InvalidOperationException("確認評価通算番号が連続していません。");
            ConfirmationAttemptCount = attemptNumber;
        }

        public bool BindCompletion(
            string completionId,
            string transactionId,
            string intentDigest)
        {
            string completion = Require(completionId, nameof(completionId));
            string transaction = Require(transactionId, nameof(transactionId));
            string digest = RequireSha(intentDigest, nameof(intentDigest));
            if (!string.IsNullOrEmpty(CompletionId))
            {
                if (CompletionId == completion && TransactionId == transaction && IntentDigest == digest)
                    return false;
                throw new InvalidOperationException("同じ反復を異なるcompletionで二重確定できません。");
            }
            CompletionId = completion;
            TransactionId = transaction;
            IntentDigest = digest;
            return true;
        }

        public string BuildCanonicalSnapshot()
        {
            var b = new StringBuilder();
            b.Append("formatVersion=").Append(FormatVersion).Append('\n')
                .Append("settingsVersion=").Append(SettingsVersion).Append('\n')
                .Append("iterationNumber=").Append(IterationNumber.ToString(CultureInfo.InvariantCulture)).Append('\n')
                .Append("completedIterations=").Append(CompletedIterations.ToString(CultureInfo.InvariantCulture)).Append('\n')
                .Append("nextSelfPlaySeed=").Append(NextSelfPlaySeed.ToString(CultureInfo.InvariantCulture)).Append('\n')
                .Append("confirmationAttemptCount=").Append(ConfirmationAttemptCount.ToString(CultureInfo.InvariantCulture)).Append('\n')
                .Append("championId=").Append(Lineage.ChampionId).Append('\n')
                .Append("championSha256=").Append(Lineage.ChampionSha256).Append('\n')
                .Append("checkpointId=").Append(Lineage.CheckpointId).Append('\n')
                .Append("checkpointSha256=").Append(Lineage.CheckpointSha256).Append('\n')
                .Append("checkpointGeneration=").Append(Lineage.CheckpointGeneration.ToString(CultureInfo.InvariantCulture)).Append('\n')
                .Append("checkpointParentId=").Append(Lineage.CheckpointParentId).Append('\n')
                .Append("checkpointParentSha256=").Append(Lineage.CheckpointParentSha256).Append('\n')
                .Append("completionId=").Append(CompletionId ?? string.Empty).Append('\n')
                .Append("transactionId=").Append(TransactionId ?? string.Empty).Append('\n')
                .Append("intentDigest=").Append(IntentDigest ?? string.Empty).Append('\n')
                .Append("realExecutionArmed=false\n");
            return b.ToString();
        }

        public static string Sha256(string value)
        {
            using (SHA256 sha = SHA256.Create())
            {
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(value ?? string.Empty)))
                    .Replace("-", string.Empty);
            }
        }

        private static string Require(string value, string name)
        {
            if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException(name + "は必須です。", name);
            return value.Trim();
        }

        private static string RequireSha(string value, string name)
        {
            string result = Require(value, name).ToUpperInvariant();
            if (!NormalManagedModelRecord.IsSha256(result))
                throw new ArgumentException(name + "はSHA-256である必要があります。", name);
            return result;
        }
    }
}
