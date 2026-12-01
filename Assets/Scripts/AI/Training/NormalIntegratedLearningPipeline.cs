using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Goryujin.AI
{
    public enum NormalIntegratedStage
    {
        ReadOnlyPreflight,
        AcquireSingleRunLease,
        ReserveEvaluationSuites,
        PrepareSelfPlayWork,
        GenerateAndValidateSelfPlayArtifacts,
        GenerateCandidate,
        ValidateCandidate,
        RunPreliminaryPairs,
        RunConfirmationPairs,
        DecideAdoptionStatistics,
        DecideCheckpoint,
        PrepareBoundTransaction,
        ExecuteBoundTransaction,
        FinalizeCompletion,
        ReadOnlyPostflight,
    }

    public enum NormalIntegratedStageExecutionState
    {
        Pending,
        Completed,
        NotRequired,
    }

    public sealed class NormalIntegratedStageResult
    {
        public bool Succeeded { get; }
        public string Message { get; }
        public int CompletePairCount { get; }
        public bool AdoptionRequested { get; }
        public bool IsIntermediateResult { get; }
        public bool StartedRealLearning { get; }
        public bool ExecutedFormalEvaluation { get; }
        public bool UpdatedRealModel { get; }
        public NormalAdoptionDecisionRecord PreliminaryDecision { get; }

        public NormalIntegratedStageResult(
            bool succeeded,
            string message,
            int completePairCount = 0,
            bool adoptionRequested = false,
            bool isIntermediateResult = false,
            bool startedRealLearning = false,
            bool executedFormalEvaluation = false,
            bool updatedRealModel = false,
            NormalAdoptionDecisionRecord preliminaryDecision = null)
        {
            if (completePairCount < 0) throw new ArgumentOutOfRangeException(nameof(completePairCount));
            Succeeded = succeeded;
            Message = message ?? string.Empty;
            CompletePairCount = completePairCount;
            AdoptionRequested = adoptionRequested;
            IsIntermediateResult = isIntermediateResult;
            StartedRealLearning = startedRealLearning;
            ExecutedFormalEvaluation = executedFormalEvaluation;
            UpdatedRealModel = updatedRealModel;
            PreliminaryDecision = preliminaryDecision;
        }

        public static NormalIntegratedStageResult Success(string message = "") =>
            new NormalIntegratedStageResult(true, message);
    }

    public interface INormalIntegratedLearningOperations
    {
        bool IsIsolatedSimulation { get; }
        void AcquireSingleRunLease(string iterationId);
        NormalIntegratedStageResult Execute(
            NormalIntegratedStage stage,
            NormalIntegratedLearningContext context);
        void ReleaseSingleRunLease(string iterationId);
    }

    public sealed class NormalConfirmationEvaluationBinding
    {
        public string EvaluationId { get; }
        public int AttemptNumber { get; }
        public double AssignedAlpha { get; }
        public string CandidateSha256 { get; }
        public string SuiteId { get; }
        public string SuiteSha256 { get; }
        public string SeedManifestSha256 { get; }
        public string SearchProfileFingerprint { get; }
        public string BindingSha256 { get; }

        internal NormalConfirmationEvaluationBinding(
            NormalEvaluationSuiteAssignment assignment,
            NormalMonotonicAlphaReceipt receipt)
        {
            EvaluationId = assignment.AssignmentId;
            AttemptNumber = receipt.AttemptNumber;
            AssignedAlpha = receipt.AssignedAlpha;
            CandidateSha256 = receipt.CandidateSha256;
            SuiteId = assignment.SuiteId;
            SuiteSha256 = assignment.SuiteSha256;
            SeedManifestSha256 = assignment.SeedManifestSha256;
            SearchProfileFingerprint = assignment.SearchProfileFingerprint;
            BindingSha256 = NormalIntegrationState.Sha256(
                EvaluationId + "\t" + AttemptNumber + "\t" + AssignedAlpha.ToString("R", CultureInfo.InvariantCulture)
                + "\t" + CandidateSha256 + "\t" + SuiteId + "\t" + SuiteSha256
                + "\t" + SeedManifestSha256 + "\t" + SearchProfileFingerprint);
        }
    }

    public sealed class NormalIntegratedLearningContext
    {
        public string IterationId { get; }
        public NormalIntegratedLearningSettings Settings { get; }
        public NormalIntegrationState State { get; }
        public NormalEvaluationSuiteRegistry SuiteRegistry { get; }
        public NormalMonotonicAlphaLedger AlphaLedger { get; }
        public INormalPreliminaryBranchStore PreliminaryBranchStore { get; }
        public NormalPreliminaryBranchSnapshot PreliminaryBranch { get; internal set; }
        public NormalConfirmationEvaluationBinding ConfirmationBinding { get; internal set; }

        public NormalIntegratedLearningContext(
            string iterationId,
            NormalIntegratedLearningSettings settings,
            NormalIntegrationState state,
            NormalEvaluationSuiteRegistry suiteRegistry,
            NormalMonotonicAlphaLedger alphaLedger,
            INormalPreliminaryBranchStore preliminaryBranchStore = null)
        {
            if (string.IsNullOrWhiteSpace(iterationId)) throw new ArgumentException(nameof(iterationId));
            IterationId = iterationId.Trim();
            Settings = settings ?? throw new ArgumentNullException(nameof(settings));
            State = state ?? throw new ArgumentNullException(nameof(state));
            SuiteRegistry = suiteRegistry ?? throw new ArgumentNullException(nameof(suiteRegistry));
            AlphaLedger = alphaLedger ?? throw new ArgumentNullException(nameof(alphaLedger));
            PreliminaryBranchStore = preliminaryBranchStore ?? new NormalInMemoryPreliminaryBranchStore();
        }
    }

    public sealed class NormalIntegratedLearningRunResult
    {
        public IReadOnlyList<NormalIntegratedStage> CompletedStages { get; }
        public IReadOnlyDictionary<NormalIntegratedStage, NormalIntegratedStageExecutionState> StageStates { get; }
        public bool AdoptionRequested { get; }
        public bool PreliminaryRejected { get; }
        public bool RealWorkStarted { get; }

        internal NormalIntegratedLearningRunResult(
            IReadOnlyList<NormalIntegratedStage> completedStages,
            IReadOnlyDictionary<NormalIntegratedStage, NormalIntegratedStageExecutionState> stageStates,
            bool adoptionRequested,
            bool preliminaryRejected)
        {
            CompletedStages = completedStages;
            StageStates = stageStates;
            AdoptionRequested = adoptionRequested;
            PreliminaryRejected = preliminaryRejected;
            RealWorkStarted = false;
        }
    }

    public sealed class NormalIntegratedLearningPipeline
    {
        private static readonly NormalIntegratedStage[] OrderedStages =
        {
            NormalIntegratedStage.ReadOnlyPreflight,
            NormalIntegratedStage.AcquireSingleRunLease,
            NormalIntegratedStage.ReserveEvaluationSuites,
            NormalIntegratedStage.PrepareSelfPlayWork,
            NormalIntegratedStage.GenerateAndValidateSelfPlayArtifacts,
            NormalIntegratedStage.GenerateCandidate,
            NormalIntegratedStage.ValidateCandidate,
            NormalIntegratedStage.RunPreliminaryPairs,
            NormalIntegratedStage.RunConfirmationPairs,
            NormalIntegratedStage.DecideAdoptionStatistics,
            NormalIntegratedStage.DecideCheckpoint,
            NormalIntegratedStage.PrepareBoundTransaction,
            NormalIntegratedStage.ExecuteBoundTransaction,
            NormalIntegratedStage.FinalizeCompletion,
            NormalIntegratedStage.ReadOnlyPostflight,
        };

        private readonly HashSet<string> completedIterations =
            new HashSet<string>(StringComparer.Ordinal);
        private bool running;

        public static IReadOnlyList<NormalIntegratedStage> StageOrder => OrderedStages;
        public static int LegacyDirectPathInvocationCount => 0;
        public static bool RealExecutionEnabled => false;

        public NormalIntegratedLearningRunResult RunIsolated(
            NormalIntegratedLearningContext context,
            INormalIntegratedLearningOperations operations)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            if (operations == null) throw new ArgumentNullException(nameof(operations));
            context.Settings.RequireStage5F2Isolation();
            if (!operations.IsIsolatedSimulation)
                throw new InvalidOperationException("Only isolated simulation operations are permitted.");
            if (running) throw new InvalidOperationException("A second run cannot start concurrently.");
            if (completedIterations.Contains(context.IterationId)
                || !string.IsNullOrEmpty(context.State.CompletionId))
                throw new InvalidOperationException("A completed iteration cannot be finalized twice.");
            if (context.State.IterationNumber != context.Settings.IterationNumber
                || context.State.Lineage.ChampionId != NormalIntegratedLearningSettings.ApprovedChampionId
                || context.State.Lineage.ChampionGeneration != 0)
                throw new InvalidOperationException("The integration state is not the approved iteration 51 state.");

            NormalPreliminaryBranchSnapshot branch = LoadStoredBranch(context);
            var stageStates = OrderedStages.ToDictionary(
                x => x, x => NormalIntegratedStageExecutionState.Pending);
            var completed = new List<NormalIntegratedStage>();
            bool adoptionRequested = false;
            bool leaseAcquired = false;
            int preliminaryPairs = branch == null ? 0 : branch.CompletePairCount;
            int confirmationPairs = 0;
            running = true;
            try
            {
                operations.AcquireSingleRunLease(context.IterationId);
                leaseAcquired = true;
                foreach (NormalIntegratedStage stage in OrderedStages)
                {
                    if (branch != null && !branch.ConfirmationRequired
                        && (stage == NormalIntegratedStage.RunConfirmationPairs
                            || stage == NormalIntegratedStage.DecideAdoptionStatistics))
                    {
                        stageStates[stage] = NormalIntegratedStageExecutionState.NotRequired;
                        continue;
                    }

                    if (stage == NormalIntegratedStage.RunPreliminaryPairs)
                    {
                        branch = ExecuteOrResumePreliminary(context, operations, branch);
                        preliminaryPairs = branch.CompletePairCount;
                        context.PreliminaryBranch = branch;
                        stageStates[stage] = NormalIntegratedStageExecutionState.Completed;
                        completed.Add(stage);
                        continue;
                    }

                    if (stage == NormalIntegratedStage.RunConfirmationPairs)
                    {
                        confirmationPairs = ExecuteOrResumeConfirmation(context, operations, branch);
                        stageStates[stage] = NormalIntegratedStageExecutionState.Completed;
                        completed.Add(stage);
                        continue;
                    }

                    NormalIntegratedStageResult result = ExecuteVerified(operations, stage, context);
                    if (result.AdoptionRequested)
                    {
                        if (stage != NormalIntegratedStage.DecideAdoptionStatistics
                            || result.IsIntermediateResult
                            || preliminaryPairs != context.Settings.PreliminaryPairCount
                            || confirmationPairs != context.Settings.ConfirmationPairCount
                            || branch == null
                            || !branch.ConfirmationRequired)
                            throw new InvalidOperationException("Adoption requires complete preliminary and confirmation evaluations.");
                        adoptionRequested = true;
                    }
                    stageStates[stage] = NormalIntegratedStageExecutionState.Completed;
                    completed.Add(stage);
                }

                if (branch == null) throw new InvalidOperationException("The preliminary branch was not fixed.");
                if (!branch.ConfirmationRequired && adoptionRequested)
                    throw new InvalidOperationException("A preliminary rejection cannot adopt the candidate.");
                completedIterations.Add(context.IterationId);
                return new NormalIntegratedLearningRunResult(
                    completed.AsReadOnly(),
                    new Dictionary<NormalIntegratedStage, NormalIntegratedStageExecutionState>(stageStates),
                    adoptionRequested,
                    !branch.ConfirmationRequired);
            }
            finally
            {
                if (leaseAcquired) operations.ReleaseSingleRunLease(context.IterationId);
                running = false;
            }
        }

        private static NormalPreliminaryBranchSnapshot LoadStoredBranch(
            NormalIntegratedLearningContext context)
        {
            if (!context.PreliminaryBranchStore.TryLoad(out NormalPreliminaryBranchSnapshot value))
                return null;
            value.ValidateFor(context);
            context.PreliminaryBranch = value;
            return value;
        }

        private static NormalPreliminaryBranchSnapshot ExecuteOrResumePreliminary(
            NormalIntegratedLearningContext context,
            INormalIntegratedLearningOperations operations,
            NormalPreliminaryBranchSnapshot stored)
        {
            NormalEvaluationSuiteAssignment preliminary = context.SuiteRegistry.RequireSingle(
                context.State.IterationNumber, NormalEvaluationPhase.Preliminary);
            if (stored != null)
            {
                ValidateSuiteAssignment(context, preliminary, stored, true);
                if (preliminary.State == NormalSuiteAssignmentState.Running)
                    context.SuiteRegistry.CompleteOrVerify(preliminary.AssignmentId);
                else if (preliminary.State != NormalSuiteAssignmentState.Completed)
                    throw new InvalidDataException("A persisted preliminary decision requires a started suite.");
                FinalizeConfirmationSuiteForRejectedBranch(context, stored);
                return stored;
            }

            context.SuiteRegistry.StartOrResume(preliminary.AssignmentId);
            NormalIntegratedStageResult result = ExecuteVerified(
                operations, NormalIntegratedStage.RunPreliminaryPairs, context);
            NormalAdoptionDecisionRecord decision = NormalPreliminaryDecisionValidator.Validate(
                result.PreliminaryDecision, context.Settings);
            if (result.CompletePairCount != decision.Summary.CompletePairCount)
                throw new InvalidDataException("The preliminary pair count contradicts the typed decision.");
            var branch = NormalPreliminaryBranchSnapshot.Create(
                context.IterationId,
                context.State.IterationNumber,
                context.Settings.Version,
                decision);
            branch.ValidateFor(context);
            ValidateSuiteAssignment(context, preliminary, branch, true);
            context.PreliminaryBranchStore.SaveNewOrVerify(branch);
            context.SuiteRegistry.CompleteOrVerify(preliminary.AssignmentId);
            FinalizeConfirmationSuiteForRejectedBranch(context, branch);
            return branch;
        }

        private static void FinalizeConfirmationSuiteForRejectedBranch(
            NormalIntegratedLearningContext context,
            NormalPreliminaryBranchSnapshot branch)
        {
            if (branch.ConfirmationRequired) return;
            NormalEvaluationSuiteAssignment confirmation = context.SuiteRegistry.RequireSingle(
                context.State.IterationNumber,
                branch.CandidateModelSha256,
                NormalEvaluationPhase.Confirmation);
            ValidateSuiteAssignment(context, confirmation, branch, false);
            if (confirmation.State == NormalSuiteAssignmentState.Reserved)
                context.SuiteRegistry.Abandon(confirmation.AssignmentId);
            else if (confirmation.State != NormalSuiteAssignmentState.AbandonedBeforeStart)
                throw new InvalidDataException("A rejected preliminary candidate must never start confirmation.");
        }

        private static int ExecuteOrResumeConfirmation(
            NormalIntegratedLearningContext context,
            INormalIntegratedLearningOperations operations,
            NormalPreliminaryBranchSnapshot branch)
        {
            if (branch == null || !branch.ConfirmationRequired)
                throw new InvalidOperationException("Confirmation requires a persisted passing preliminary decision.");
            NormalEvaluationSuiteAssignment assignment = context.SuiteRegistry.RequireSingle(
                context.State.IterationNumber,
                branch.CandidateModelSha256,
                NormalEvaluationPhase.Confirmation);
            ValidateSuiteAssignment(context, assignment, branch, false);
            NormalMonotonicAlphaReceipt receipt = EnsureConfirmationAlpha(context, assignment, branch);
            context.ConfirmationBinding = new NormalConfirmationEvaluationBinding(assignment, receipt);

            if (assignment.State == NormalSuiteAssignmentState.Completed)
            {
                if (receipt.State != NormalAlphaReservationState.Completed)
                    throw new InvalidDataException("The confirmation suite and alpha receipt are inconsistent.");
                return context.Settings.ConfirmationPairCount;
            }
            context.SuiteRegistry.StartOrResume(assignment.AssignmentId);
            try
            {
                NormalIntegratedStageResult result = ExecuteVerified(
                    operations, NormalIntegratedStage.RunConfirmationPairs, context);
                if (result.CompletePairCount != context.Settings.ConfirmationPairCount)
                    throw new InvalidOperationException("Confirmation requires 100 complete pairs.");
                if (result.AdoptionRequested || result.IsIntermediateResult)
                    throw new InvalidOperationException("An intermediate confirmation result cannot adopt a model.");
                context.SuiteRegistry.CompleteOrVerify(assignment.AssignmentId);
                context.AlphaLedger.MarkCompleted(receipt.EvaluationId);
                return result.CompletePairCount;
            }
            catch
            {
                if (receipt.State == NormalAlphaReservationState.Reserved)
                    context.AlphaLedger.MarkInterrupted(receipt.EvaluationId);
                throw;
            }
        }

        private static NormalMonotonicAlphaReceipt EnsureConfirmationAlpha(
            NormalIntegratedLearningContext context,
            NormalEvaluationSuiteAssignment assignment,
            NormalPreliminaryBranchSnapshot branch)
        {
            NormalMonotonicAlphaReceipt existing = context.AlphaLedger.Receipts.SingleOrDefault(
                x => x.EvaluationId == assignment.AssignmentId);
            if (existing != null)
            {
                if (!string.Equals(existing.CandidateSha256, branch.CandidateModelSha256, StringComparison.OrdinalIgnoreCase)
                    || existing.AttemptNumber != context.State.ConfirmationAttemptCount
                    || !existing.AssignedAlpha.Equals(context.Settings.AlphaSpending.GetAlpha(existing.AttemptNumber)))
                    throw new InvalidDataException("The existing alpha reservation does not match the saved branch.");
                if (existing.State == NormalAlphaReservationState.Interrupted)
                    return context.AlphaLedger.Reserve(
                        existing.EvaluationId,
                        existing.CandidateSha256,
                        existing.AttemptNumber,
                        existing.AssignedAlpha);
                if (existing.State == NormalAlphaReservationState.Reserved
                    || existing.State == NormalAlphaReservationState.Completed)
                    return existing;
                throw new InvalidDataException("An abandoned alpha reservation cannot be reused.");
            }

            int attempt = context.State.NextConfirmationAttemptNumber;
            double alpha = context.Settings.AlphaSpending.GetAlpha(attempt);
            NormalMonotonicAlphaReceipt receipt = context.AlphaLedger.Reserve(
                assignment.AssignmentId,
                branch.CandidateModelSha256,
                attempt,
                alpha);
            context.State.RecordConfirmationReservation(attempt);
            return receipt;
        }

        private static void ValidateSuiteAssignment(
            NormalIntegratedLearningContext context,
            NormalEvaluationSuiteAssignment assignment,
            NormalPreliminaryBranchSnapshot branch,
            bool preliminary)
        {
            string suiteId = preliminary
                ? NormalIntegratedLearningSettings.PreliminarySuiteId
                : NormalIntegratedLearningSettings.ConfirmationSuiteId;
            string suiteSha = preliminary
                ? NormalIntegratedLearningSettings.PreliminarySuiteSha256
                : NormalIntegratedLearningSettings.ConfirmationSuiteSha256;
            if (!string.Equals(assignment.CandidateKey, branch.CandidateModelSha256, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(assignment.SuiteId, suiteId, StringComparison.Ordinal)
                || !string.Equals(assignment.SuiteSha256, suiteSha, StringComparison.OrdinalIgnoreCase)
                || !NormalManagedModelRecord.IsSha256(assignment.SeedManifestSha256)
                || !string.Equals(
                    assignment.SearchProfileFingerprint,
                    context.Settings.FormalEvaluationProfile.Fingerprint,
                    StringComparison.Ordinal))
                throw new InvalidDataException("The suite assignment is not bound to the approved candidate and evaluation conditions.");
            if (preliminary
                && !string.Equals(assignment.SeedManifestSha256, branch.SeedManifestSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The preliminary seed manifest differs from the persisted decision.");
        }

        private static NormalIntegratedStageResult ExecuteVerified(
            INormalIntegratedLearningOperations operations,
            NormalIntegratedStage stage,
            NormalIntegratedLearningContext context)
        {
            NormalIntegratedStageResult result = operations.Execute(stage, context)
                ?? throw new InvalidOperationException("The integrated operation returned no result: " + stage);
            if (result.StartedRealLearning || result.ExecutedFormalEvaluation || result.UpdatedRealModel)
                throw new InvalidOperationException("The Stage 5-F-2 safety gate detected forbidden real work: " + stage);
            if (!result.Succeeded)
                throw new InvalidOperationException("The integrated stage failed: " + stage + " / " + result.Message);
            return result;
        }

        public static string BuildStage5F2SafetyStatus()
        {
            return "The integrated orchestrator is isolated-simulation only. "
                + "Real learning, formal evaluation, model/checkpoint/progress updates and legacy direct paths remain disabled.";
        }
    }
}
