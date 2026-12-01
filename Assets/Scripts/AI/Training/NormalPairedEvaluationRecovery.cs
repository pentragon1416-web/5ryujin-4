using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Goryujin.AI
{
    public sealed class NormalPairRecoveryIdentity
    {
        public string EvaluationId { get; }
        public string PairId { get; }
        public string OpeningId { get; }
        public string OpeningSha256 { get; }
        public long EvaluationSeed { get; }
        public string CandidateModelId { get; }
        public string CandidateModelSha256 { get; }
        public string IncumbentModelId { get; }
        public string IncumbentModelSha256 { get; }
        public string SearchProfileId { get; }
        public string SearchProfileSha256 { get; }

        public NormalPairRecoveryIdentity(
            string evaluationId,
            string pairId,
            string openingId,
            string openingSha256,
            long evaluationSeed,
            string candidateModelId,
            string candidateModelSha256,
            string incumbentModelId,
            string incumbentModelSha256,
            string searchProfileId,
            string searchProfileSha256)
        {
            EvaluationId = Require(evaluationId, nameof(evaluationId));
            PairId = Require(pairId, nameof(pairId));
            OpeningId = Require(openingId, nameof(openingId));
            OpeningSha256 = RequireSha(openingSha256, nameof(openingSha256));
            EvaluationSeed = evaluationSeed;
            CandidateModelId = Require(candidateModelId, nameof(candidateModelId));
            CandidateModelSha256 = RequireSha(candidateModelSha256, nameof(candidateModelSha256));
            IncumbentModelId = Require(incumbentModelId, nameof(incumbentModelId));
            IncumbentModelSha256 = RequireSha(incumbentModelSha256, nameof(incumbentModelSha256));
            SearchProfileId = Require(searchProfileId, nameof(searchProfileId));
            SearchProfileSha256 = RequireSha(searchProfileSha256, nameof(searchProfileSha256));
        }

        public string Fingerprint()
        {
            return NormalRecoveryHash.Text(string.Join("\n", new[]
            {
                EvaluationId,
                PairId,
                OpeningId,
                OpeningSha256,
                EvaluationSeed.ToString(CultureInfo.InvariantCulture),
                CandidateModelId,
                CandidateModelSha256,
                IncumbentModelId,
                IncumbentModelSha256,
                SearchProfileId,
                SearchProfileSha256,
            }));
        }

        private static string Require(string value, string name)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new ArgumentException("値は必須です。", name);
            }
            return value.Trim();
        }

        private static string RequireSha(string value, string name)
        {
            value = Require(value, name).ToUpperInvariant();
            if (!NormalManagedModelRecord.IsSha256(value))
            {
                throw new ArgumentException("SHA-256は64桁の16進数で指定してください。", name);
            }
            return value;
        }
    }

    public sealed class NormalPairAttemptRecord
    {
        public string AttemptId { get; }
        public NormalPairRecoveryIdentity Identity { get; }
        public bool FirstGameCompleted { get; }
        public bool FirstGameValid { get; }
        public bool SecondGameCompleted { get; }
        public bool SecondGameValid { get; }
        public int AbnormalGameCount { get; }
        public string ResultPayloadSha256 { get; }

        public bool IsCompleteAndValid =>
            FirstGameCompleted && FirstGameValid && SecondGameCompleted && SecondGameValid;

        public NormalPairAttemptRecord(
            string attemptId,
            NormalPairRecoveryIdentity identity,
            bool firstGameCompleted,
            bool firstGameValid,
            bool secondGameCompleted,
            bool secondGameValid,
            int abnormalGameCount,
            string resultPayloadSha256)
        {
            if (string.IsNullOrWhiteSpace(attemptId))
            {
                throw new ArgumentException("attemptIdは必須です。", nameof(attemptId));
            }
            if (identity == null)
            {
                throw new ArgumentNullException(nameof(identity));
            }
            if (abnormalGameCount < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(abnormalGameCount));
            }
            if (!NormalManagedModelRecord.IsSha256(resultPayloadSha256))
            {
                throw new ArgumentException("結果SHA-256が不正です。", nameof(resultPayloadSha256));
            }

            AttemptId = attemptId.Trim();
            Identity = identity;
            FirstGameCompleted = firstGameCompleted;
            FirstGameValid = firstGameValid;
            SecondGameCompleted = secondGameCompleted;
            SecondGameValid = secondGameValid;
            AbnormalGameCount = abnormalGameCount;
            ResultPayloadSha256 = resultPayloadSha256.ToUpperInvariant();
        }

        public string Fingerprint()
        {
            return NormalRecoveryHash.Text(string.Join("|", new[]
            {
                AttemptId,
                Identity.Fingerprint(),
                FirstGameCompleted ? "1" : "0",
                FirstGameValid ? "1" : "0",
                SecondGameCompleted ? "1" : "0",
                SecondGameValid ? "1" : "0",
                AbnormalGameCount.ToString(CultureInfo.InvariantCulture),
                ResultPayloadSha256,
            }));
        }
    }

    public sealed class NormalPairResumeLedger
    {
        private readonly Dictionary<string, NormalPairRecoveryIdentity> expected;
        private readonly Dictionary<string, NormalPairAttemptRecord> attempts =
            new Dictionary<string, NormalPairAttemptRecord>(StringComparer.Ordinal);
        private readonly Dictionary<string, NormalPairAttemptRecord> completed =
            new Dictionary<string, NormalPairAttemptRecord>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> historicalAbnormal =
            new Dictionary<string, int>(StringComparer.Ordinal);

        public NormalPairResumeLedger(IEnumerable<NormalPairRecoveryIdentity> expectedPairs)
        {
            if (expectedPairs == null)
            {
                throw new ArgumentNullException(nameof(expectedPairs));
            }
            expected = new Dictionary<string, NormalPairRecoveryIdentity>(StringComparer.Ordinal);
            foreach (NormalPairRecoveryIdentity identity in expectedPairs)
            {
                if (identity == null || expected.ContainsKey(identity.PairId))
                {
                    throw new InvalidOperationException("期待ペアがnull、またはペアIDが重複しています。");
                }
                expected.Add(identity.PairId, identity);
                historicalAbnormal.Add(identity.PairId, 0);
            }
        }

        public int ExpectedPairCount => expected.Count;
        public int CompletedPairCount => completed.Count;

        public bool RecordAttempt(NormalPairAttemptRecord record)
        {
            if (record == null)
            {
                throw new ArgumentNullException(nameof(record));
            }
            if (!expected.TryGetValue(record.Identity.PairId, out NormalPairRecoveryIdentity planned) ||
                !string.Equals(planned.Fingerprint(), record.Identity.Fingerprint(), StringComparison.Ordinal))
            {
                throw new InvalidOperationException("ペアの局面、シード、モデル、探索条件が計画と一致しません。");
            }
            if (attempts.TryGetValue(record.AttemptId, out NormalPairAttemptRecord prior))
            {
                if (string.Equals(prior.Fingerprint(), record.Fingerprint(), StringComparison.Ordinal))
                {
                    return false;
                }
                throw new InvalidOperationException("同一attemptIdの内容を変更できません。");
            }
            if (completed.ContainsKey(record.Identity.PairId))
            {
                throw new InvalidOperationException("正常完了済みペアは上書きできません。");
            }

            attempts.Add(record.AttemptId, record);
            historicalAbnormal[record.Identity.PairId] += record.AbnormalGameCount;
            if (record.IsCompleteAndValid)
            {
                completed.Add(record.Identity.PairId, record);
            }
            return true;
        }

        public IReadOnlyList<NormalPairRecoveryIdentity> PendingPairs()
        {
            return expected.Values
                .Where(item => !completed.ContainsKey(item.PairId))
                .OrderBy(item => item.PairId, StringComparer.Ordinal)
                .ToArray();
        }

        public IReadOnlyList<NormalPairAttemptRecord> CompletedPairsForFormalAggregation()
        {
            return completed.Values
                .Where(item => historicalAbnormal[item.Identity.PairId] == 0)
                .OrderBy(item => item.Identity.PairId, StringComparer.Ordinal)
                .ToArray();
        }

        public bool HasHistoricalAbnormality(string pairId)
        {
            return historicalAbnormal.TryGetValue(pairId, out int count) && count > 0;
        }

        public IReadOnlyList<NormalPairAttemptRecord> AttemptHistory()
        {
            return attempts.Values.OrderBy(item => item.AttemptId, StringComparer.Ordinal).ToArray();
        }
    }

    public sealed class NormalPairRecoveryRepository
    {
        private readonly string rootDirectory;

        public NormalPairRecoveryRepository(string rootDirectory)
        {
            if (string.IsNullOrWhiteSpace(rootDirectory))
            {
                throw new ArgumentException("rootDirectoryは必須です。", nameof(rootDirectory));
            }
            this.rootDirectory = Path.GetFullPath(rootDirectory);
        }

        public bool SaveAttempt(NormalPairAttemptRecord record)
        {
            if (record == null)
            {
                throw new ArgumentNullException(nameof(record));
            }
            string payload = Serialize(record);
            string path = AttemptPath(record);
            if (File.Exists(path))
            {
                string existing = NormalSafeFileStore.ReadEnvelope(path);
                if (string.Equals(existing, payload, StringComparison.Ordinal))
                {
                    return false;
                }
                throw new InvalidDataException("既存のペア試行記録と内容が一致しません。");
            }
            NormalSafeFileStore.WriteNewEnvelope(path, payload);
            return true;
        }

        public string ReadAttemptPayload(NormalPairAttemptRecord record)
        {
            if (record == null)
            {
                throw new ArgumentNullException(nameof(record));
            }
            return NormalSafeFileStore.ReadEnvelope(AttemptPath(record));
        }

        private string AttemptPath(NormalPairAttemptRecord record)
        {
            string evaluationDirectory = NormalRecoveryHash.Text(record.Identity.EvaluationId).Substring(0, 16);
            string pairDirectory = NormalRecoveryHash.Text(record.Identity.PairId).Substring(0, 16);
            string attemptFile = NormalRecoveryHash.Text(record.AttemptId).Substring(0, 16) + ".safe";
            return Path.Combine(rootDirectory, evaluationDirectory, pairDirectory, attemptFile);
        }

        private static string Serialize(NormalPairAttemptRecord record)
        {
            return string.Join("\n", new[]
            {
                "format=normal-pair-attempt-v1",
                "attemptId=" + record.AttemptId,
                "identitySha256=" + record.Identity.Fingerprint(),
                "attemptSha256=" + record.Fingerprint(),
                "firstCompleted=" + record.FirstGameCompleted,
                "firstValid=" + record.FirstGameValid,
                "secondCompleted=" + record.SecondGameCompleted,
                "secondValid=" + record.SecondGameValid,
                "abnormalGameCount=" + record.AbnormalGameCount.ToString(CultureInfo.InvariantCulture),
                "resultPayloadSha256=" + record.ResultPayloadSha256,
            }) + "\n";
        }
    }
}
