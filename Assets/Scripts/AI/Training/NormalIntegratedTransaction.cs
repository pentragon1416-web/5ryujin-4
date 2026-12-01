using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Goryujin.AI
{
    public sealed class NormalMonotonicAlphaReceipt
    {
        public string EvaluationId { get; }
        public string CandidateSha256 { get; }
        public int AttemptNumber { get; }
        public double AssignedAlpha { get; }
        public NormalAlphaReservationState State { get; internal set; }
        public string ReceiptSha256 => NormalIntegrationState.Sha256(BuildCanonical());

        internal NormalMonotonicAlphaReceipt(
            string evaluationId,
            string candidateSha256,
            int attemptNumber,
            double assignedAlpha)
        {
            if (string.IsNullOrWhiteSpace(evaluationId)) throw new ArgumentException(nameof(evaluationId));
            if (!NormalManagedModelRecord.IsSha256(candidateSha256)) throw new ArgumentException(nameof(candidateSha256));
            if (attemptNumber <= 0) throw new ArgumentOutOfRangeException(nameof(attemptNumber));
            if (assignedAlpha <= 0d || assignedAlpha >= 1d) throw new ArgumentOutOfRangeException(nameof(assignedAlpha));
            EvaluationId = evaluationId.Trim();
            CandidateSha256 = candidateSha256.ToUpperInvariant();
            AttemptNumber = attemptNumber;
            AssignedAlpha = assignedAlpha;
            State = NormalAlphaReservationState.Reserved;
        }

        public string BuildCanonical() => EvaluationId + "\t" + CandidateSha256 + "\t"
            + AttemptNumber.ToString(CultureInfo.InvariantCulture) + "\t"
            + AssignedAlpha.ToString("R", CultureInfo.InvariantCulture) + "\t" + State;
    }

    public sealed class NormalMonotonicAlphaLedger
    {
        private readonly Dictionary<string, NormalMonotonicAlphaReceipt> receipts =
            new Dictionary<string, NormalMonotonicAlphaReceipt>(StringComparer.Ordinal);

        public IReadOnlyCollection<NormalMonotonicAlphaReceipt> Receipts => receipts.Values;

        public NormalMonotonicAlphaReceipt Reserve(
            string evaluationId,
            string candidateSha256,
            int attemptNumber,
            double assignedAlpha)
        {
            if (receipts.TryGetValue(evaluationId ?? string.Empty, out NormalMonotonicAlphaReceipt existing))
            {
                if (existing.CandidateSha256 != candidateSha256.ToUpperInvariant()
                    || existing.AttemptNumber != attemptNumber
                    || !existing.AssignedAlpha.Equals(assignedAlpha))
                    throw new InvalidOperationException("同一評価IDのα予約内容が変わっています。");
                if (existing.State == NormalAlphaReservationState.Interrupted)
                {
                    existing.State = NormalAlphaReservationState.Reserved;
                    return existing;
                }
                throw new InvalidOperationException("同一評価の中断再開以外ではαを再利用できません。");
            }
            if (receipts.Values.Any(x => x.AttemptNumber == attemptNumber))
                throw new InvalidOperationException("通算確認評価番号を二重消費できません。");
            if (receipts.Values.Any(x => string.Equals(
                x.CandidateSha256, candidateSha256, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("同一候補へ別評価IDでαを再予約できません。");
            var receipt = new NormalMonotonicAlphaReceipt(
                evaluationId, candidateSha256, attemptNumber, assignedAlpha);
            receipts.Add(receipt.EvaluationId, receipt);
            return receipt;
        }

        public void MarkInterrupted(string evaluationId) => SetState(
            evaluationId, NormalAlphaReservationState.Interrupted);

        public void MarkCompleted(string evaluationId) => SetState(
            evaluationId, NormalAlphaReservationState.Completed);

        public void MarkAbandoned(string evaluationId) => SetState(
            evaluationId, NormalAlphaReservationState.Abandoned);

        private void SetState(string evaluationId, NormalAlphaReservationState state)
        {
            if (!receipts.TryGetValue(evaluationId ?? string.Empty, out NormalMonotonicAlphaReceipt value))
                throw new KeyNotFoundException("α予約がありません。");
            if (value.State == NormalAlphaReservationState.Completed
                || value.State == NormalAlphaReservationState.Abandoned)
            {
                if (value.State == state) return;
                throw new InvalidOperationException("終了済みα予約の状態を戻せません。");
            }
            value.State = state;
        }
    }

    public sealed class NormalMonotonicAlphaLedgerRepository
    {
        private readonly string root;

        public NormalMonotonicAlphaLedgerRepository(string root)
        {
            if (string.IsNullOrWhiteSpace(root)) throw new ArgumentException(nameof(root));
            this.root = Path.GetFullPath(root);
            Directory.CreateDirectory(this.root);
        }

        public bool AppendEvent(string eventId, NormalMonotonicAlphaReceipt receipt)
        {
            if (string.IsNullOrWhiteSpace(eventId)
                || eventId.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                throw new ArgumentException("α台帳event IDが不正です。", nameof(eventId));
            if (receipt == null) throw new ArgumentNullException(nameof(receipt));
            string path = Path.Combine(root, eventId + ".safe");
            string canonical = receipt.BuildCanonical();
            if (File.Exists(path))
            {
                if (string.Equals(NormalSafeFileStore.ReadEnvelope(path), canonical, StringComparison.Ordinal))
                    return false;
                throw new InvalidOperationException("同じα台帳event IDを異なる内容で再利用できません。");
            }
            NormalSafeFileStore.WriteNewEnvelope(path, canonical);
            return true;
        }

        public IReadOnlyList<string> ReadAllEvents()
        {
            return Directory.GetFiles(root, "*.safe")
                .OrderBy(x => x, StringComparer.Ordinal)
                .Select(NormalSafeFileStore.ReadEnvelope)
                .ToArray();
        }
    }

    public sealed class NormalIntegratedPreparedPayload
    {
        public string Role { get; }
        public string TargetPath { get; }
        public string Payload { get; }

        public NormalIntegratedPreparedPayload(string role, string targetPath, string payload)
        {
            if (string.IsNullOrWhiteSpace(role)) throw new ArgumentException(nameof(role));
            if (string.IsNullOrWhiteSpace(targetPath)) throw new ArgumentException(nameof(targetPath));
            Role = role.Trim();
            TargetPath = Path.GetFullPath(targetPath);
            Payload = payload ?? throw new ArgumentNullException(nameof(payload));
            if (string.Equals(Role, "alpha-authority", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("権威α台帳はモデルtransactionのrollback対象にできません。");
        }
    }

    public sealed class NormalIntegratedTransactionResult
    {
        public string TransactionId { get; }
        public string CompletionId { get; }
        public string IntentDigest { get; }
        public string AfterSetDigest { get; }

        internal NormalIntegratedTransactionResult(NormalTransactionBinding binding)
        {
            TransactionId = binding.TransactionId;
            CompletionId = binding.CompletionId;
            IntentDigest = binding.IntentDigest;
            AfterSetDigest = binding.AfterSetDigest;
        }
    }

    public sealed class NormalIntegratedTransactionCoordinator
    {
        private static readonly string[] IntegratedRoles =
        {
            "champion",
            "runtime-model",
            "checkpoint",
            "integration-state",
            "iteration-state",
            "adoption-ledger",
            "checkpoint-ledger",
            "alpha-mirror",
            "suite-ledger",
            "completion-ledger",
        };

        private readonly string isolationRoot;
        private readonly string preparedRoot;
        private readonly NormalMultiFileUpdateCoordinator coordinator;

        public static IReadOnlyList<string> RequiredRoles => IntegratedRoles;

        public NormalIntegratedTransactionCoordinator(string isolationRoot, string journalRoot)
        {
            this.isolationRoot = WithSeparator(Path.GetFullPath(isolationRoot));
            preparedRoot = Path.Combine(this.isolationRoot, "prepared");
            Directory.CreateDirectory(preparedRoot);
            string fullJournal = Path.GetFullPath(journalRoot);
            RequireInsideIsolation(fullJournal);
            coordinator = new NormalMultiFileUpdateCoordinator(fullJournal);
        }

        public NormalIntegratedTransactionResult ExecuteIsolated(
            string iterationId,
            string transactionId,
            string decisionSha256,
            string alphaAuthorityReceiptSha256,
            IReadOnlyList<NormalIntegratedPreparedPayload> payloads,
            Action<NormalTransactionFaultPoint, int> fault = null)
        {
            if (string.IsNullOrWhiteSpace(iterationId)) throw new ArgumentException(nameof(iterationId));
            if (string.IsNullOrWhiteSpace(transactionId)) throw new ArgumentException(nameof(transactionId));
            RequireSha(decisionSha256, nameof(decisionSha256));
            RequireSha(alphaAuthorityReceiptSha256, nameof(alphaAuthorityReceiptSha256));
            if (payloads == null || payloads.Count == 0) throw new ArgumentException(nameof(payloads));
            if (payloads.Select(x => x.Role).Distinct(StringComparer.Ordinal).Count() != payloads.Count)
                throw new InvalidOperationException("transaction roleが重複しています。");
            string[] missingRoles = IntegratedRoles
                .Where(required => !payloads.Any(x => string.Equals(
                    x.Role, required, StringComparison.Ordinal)))
                .ToArray();
            if (missingRoles.Length != 0)
                throw new InvalidOperationException(
                    "統合transactionの必須対象が不足しています: " + string.Join(",", missingRoles));
            foreach (NormalIntegratedPreparedPayload payload in payloads)
                RequireInsideIsolation(payload.TargetPath);

            string intentCanonical = string.Join("\n", payloads
                .OrderBy(x => x.Role, StringComparer.Ordinal)
                .Select(x => x.Role + "\t" + Sha(x.Payload)))
                + "\nalphaReceipt\t" + alphaAuthorityReceiptSha256.ToUpperInvariant();
            string intentDigest = Sha(intentCanonical);
            string completionId = Sha(iterationId + "\n" + transactionId + "\n"
                + decisionSha256.ToUpperInvariant() + "\n" + intentDigest);

            var updates = new List<NormalPlannedFileUpdate>();
            for (int i = 0; i < payloads.Count; i++)
            {
                NormalIntegratedPreparedPayload payload = payloads[i];
                if (!File.Exists(payload.TargetPath))
                    throw new FileNotFoundException("模擬transactionの更新対象がありません。", payload.TargetPath);
                string preparedPath = Path.Combine(
                    preparedRoot,
                    transactionId + "-" + i.ToString("D3", CultureInfo.InvariantCulture) + ".prepared");
                string finalContent = "stage5f2-integrated-v1\ntransactionId=" + transactionId
                    + "\ncompletionId=" + completionId
                    + "\nintentDigest=" + intentDigest
                    + "\nalphaAuthorityReceiptSha256=" + alphaAuthorityReceiptSha256.ToUpperInvariant()
                    + "\n\n" + payload.Payload;
                File.WriteAllText(preparedPath, finalContent, new UTF8Encoding(false));
                updates.Add(new NormalPlannedFileUpdate(payload.Role, payload.TargetPath, preparedPath));
            }

            string afterSetDigest = NormalTransactionBinding.ComputeAfterSetDigest(updates);
            var binding = new NormalTransactionBinding(
                transactionId,
                completionId,
                iterationId,
                decisionSha256,
                intentDigest,
                afterSetDigest);
            coordinator.Execute(transactionId, updates, binding, fault);
            return new NormalIntegratedTransactionResult(binding);
        }

        public NormalTransactionRecoveryResult RecoverIsolated(
            string transactionId,
            string expectedCompletionId,
            Action<NormalTransactionRecoveryFaultPoint, int> recoveryFault = null)
        {
            NormalTransactionBinding binding = coordinator.ReadBinding(transactionId);
            if (!string.Equals(binding.CompletionId, expectedCompletionId, StringComparison.Ordinal))
                throw new InvalidOperationException("completion IDがtransaction bindingと一致しません。");
            return coordinator.Recover(transactionId, recoveryFault);
        }

        private void RequireInsideIsolation(string path)
        {
            string full = Path.GetFullPath(path);
            if (!full.StartsWith(isolationRoot, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("第5-F-2では隔離模擬領域外を更新できません。");
        }

        private static string WithSeparator(string path) =>
            path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;

        private static void RequireSha(string value, string name)
        {
            if (!NormalManagedModelRecord.IsSha256(value))
                throw new ArgumentException(name + "はSHA-256である必要があります。", name);
        }

        private static string Sha(string value)
        {
            using (SHA256 sha = SHA256.Create())
            {
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(value ?? string.Empty)))
                    .Replace("-", string.Empty);
            }
        }
    }
}
