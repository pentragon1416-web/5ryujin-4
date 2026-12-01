using System;
using System.Collections.Generic;
using System.Linq;

namespace Goryujin.AI
{
    public enum NormalSuiteAssignmentState
    {
        Reserved,
        Running,
        Completed,
        AbandonedBeforeStart,
        AbandonedAfterStart,
    }

    public sealed class NormalEvaluationSuiteAssignment
    {
        public string AssignmentId { get; }
        public int IterationNumber { get; }
        public string CandidateKey { get; }
        public string SuiteId { get; }
        public string SuiteSha256 { get; }
        public NormalEvaluationPhase Phase { get; }
        public bool ReservedBeforeCandidateResult { get; }
        public string SeedManifestSha256 { get; }
        public string SearchProfileFingerprint { get; }
        public NormalSuiteAssignmentState State { get; internal set; }

        public NormalEvaluationSuiteAssignment(
            string assignmentId,
            int iterationNumber,
            string candidateKey,
            string suiteId,
            string suiteSha256,
            NormalEvaluationPhase phase,
            bool reservedBeforeCandidateResult,
            string seedManifestSha256 = null,
            string searchProfileFingerprint = null)
        {
            AssignmentId = Require(assignmentId, nameof(assignmentId));
            if (iterationNumber <= 0) throw new ArgumentOutOfRangeException(nameof(iterationNumber));
            IterationNumber = iterationNumber;
            CandidateKey = Require(candidateKey, nameof(candidateKey));
            SuiteId = Require(suiteId, nameof(suiteId));
            SuiteSha256 = RequireSha(suiteSha256, nameof(suiteSha256));
            if (!Enum.IsDefined(typeof(NormalEvaluationPhase), phase))
                throw new ArgumentOutOfRangeException(nameof(phase));
            Phase = phase;
            if (!reservedBeforeCandidateResult)
                throw new InvalidOperationException("候補結果を見た後のsuite割当は禁止されています。");
            ReservedBeforeCandidateResult = true;
            SeedManifestSha256 = string.IsNullOrWhiteSpace(seedManifestSha256)
                ? string.Empty
                : RequireSha(seedManifestSha256, nameof(seedManifestSha256));
            SearchProfileFingerprint = (searchProfileFingerprint ?? string.Empty).Trim();
            State = NormalSuiteAssignmentState.Reserved;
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

    public sealed class NormalEvaluationSuiteRegistry
    {
        private readonly Dictionary<string, NormalEvaluationSuiteAssignment> assignments =
            new Dictionary<string, NormalEvaluationSuiteAssignment>(StringComparer.Ordinal);

        public IReadOnlyCollection<NormalEvaluationSuiteAssignment> Assignments => assignments.Values;

        public bool Reserve(NormalEvaluationSuiteAssignment assignment)
        {
            if (assignment == null) throw new ArgumentNullException(nameof(assignment));
            if (assignments.TryGetValue(assignment.AssignmentId, out NormalEvaluationSuiteAssignment existing))
            {
                if (Same(existing, assignment) && existing.State == NormalSuiteAssignmentState.Reserved)
                    return false;
                throw new InvalidOperationException("同じsuite割当IDを異なる内容又は終了後に再利用できません。");
            }
            if (assignments.Values.Any(x =>
                string.Equals(x.SuiteSha256, assignment.SuiteSha256, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(x.CandidateKey, assignment.CandidateKey, StringComparison.Ordinal)))
                throw new InvalidOperationException("確認suiteを別候補へ再利用できません。");
            if (assignments.Values.Any(x =>
                x.IterationNumber == assignment.IterationNumber
                && x.Phase == assignment.Phase
                && !string.Equals(x.CandidateKey, assignment.CandidateKey, StringComparison.Ordinal)))
                throw new InvalidOperationException("同じ反復・段階へ複数候補を割り当てられません。");
            assignments.Add(assignment.AssignmentId, assignment);
            return true;
        }

        public void Start(string assignmentId) => SetState(
            assignmentId, NormalSuiteAssignmentState.Reserved, NormalSuiteAssignmentState.Running);

        public void StartOrResume(string assignmentId)
        {
            NormalEvaluationSuiteAssignment value = Find(assignmentId);
            if (value.State == NormalSuiteAssignmentState.Running) return;
            if (value.State != NormalSuiteAssignmentState.Reserved)
                throw new InvalidOperationException("suite cannot be started from its current state.");
            value.State = NormalSuiteAssignmentState.Running;
        }

        public void Complete(string assignmentId) => SetState(
            assignmentId, NormalSuiteAssignmentState.Running, NormalSuiteAssignmentState.Completed);

        public void CompleteOrVerify(string assignmentId)
        {
            NormalEvaluationSuiteAssignment value = Find(assignmentId);
            if (value.State == NormalSuiteAssignmentState.Completed) return;
            if (value.State != NormalSuiteAssignmentState.Running)
                throw new InvalidOperationException("suite cannot be completed from its current state.");
            value.State = NormalSuiteAssignmentState.Completed;
        }

        public void Abandon(string assignmentId)
        {
            NormalEvaluationSuiteAssignment value = Find(assignmentId);
            if (value.State == NormalSuiteAssignmentState.Completed)
                throw new InvalidOperationException("完了suiteを放棄状態へ戻せません。");
            if (value.State == NormalSuiteAssignmentState.AbandonedBeforeStart
                || value.State == NormalSuiteAssignmentState.AbandonedAfterStart)
                return;
            value.State = value.State == NormalSuiteAssignmentState.Reserved
                ? NormalSuiteAssignmentState.AbandonedBeforeStart
                : NormalSuiteAssignmentState.AbandonedAfterStart;
        }

        public NormalEvaluationSuiteAssignment RequireSingle(
            int iterationNumber,
            string candidateKey,
            NormalEvaluationPhase phase)
        {
            NormalEvaluationSuiteAssignment[] matches = assignments.Values.Where(x =>
                x.IterationNumber == iterationNumber
                && x.Phase == phase
                && string.Equals(x.CandidateKey, candidateKey, StringComparison.OrdinalIgnoreCase))
                .ToArray();
            if (matches.Length != 1)
                throw new InvalidOperationException("exactly one suite assignment is required for the branch.");
            return matches[0];
        }

        public NormalEvaluationSuiteAssignment RequireSingle(
            int iterationNumber,
            NormalEvaluationPhase phase)
        {
            NormalEvaluationSuiteAssignment[] matches = assignments.Values.Where(x =>
                x.IterationNumber == iterationNumber && x.Phase == phase).ToArray();
            if (matches.Length != 1)
                throw new InvalidOperationException("exactly one suite assignment is required for the phase.");
            return matches[0];
        }

        private void SetState(
            string assignmentId,
            NormalSuiteAssignmentState expected,
            NormalSuiteAssignmentState next)
        {
            NormalEvaluationSuiteAssignment value = Find(assignmentId);
            if (value.State != expected)
                throw new InvalidOperationException("suite割当の状態遷移が不正です。");
            value.State = next;
        }

        private NormalEvaluationSuiteAssignment Find(string assignmentId)
        {
            if (!assignments.TryGetValue(assignmentId ?? string.Empty, out NormalEvaluationSuiteAssignment value))
                throw new KeyNotFoundException("suite割当がありません。");
            return value;
        }

        private static bool Same(
            NormalEvaluationSuiteAssignment a,
            NormalEvaluationSuiteAssignment b)
        {
            return a.IterationNumber == b.IterationNumber
                && a.Phase == b.Phase
                && a.CandidateKey == b.CandidateKey
                && a.SuiteId == b.SuiteId
                && string.Equals(a.SuiteSha256, b.SuiteSha256, StringComparison.OrdinalIgnoreCase)
                && string.Equals(a.SeedManifestSha256, b.SeedManifestSha256, StringComparison.OrdinalIgnoreCase)
                && string.Equals(a.SearchProfileFingerprint, b.SearchProfileFingerprint, StringComparison.Ordinal);
        }
    }
}
