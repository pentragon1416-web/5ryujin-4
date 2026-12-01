using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Goryujin.AI
{
    public enum NormalPreliminaryPersistencePoint
    {
        BeforePersist,
        AfterPersist,
    }

    public sealed class NormalPreliminaryBranchSnapshot
    {
        private const string Magic = "GORYUJIN-NORMAL-PRELIMINARY-BRANCH-V1";

        public string SettingsVersion { get; }
        public string IterationId { get; }
        public int IterationNumber { get; }
        public string EvaluationId { get; }
        public string CandidateModelId { get; }
        public string CandidateModelSha256 { get; }
        public string IncumbentModelId { get; }
        public string IncumbentModelSha256 { get; }
        public string SuiteId { get; }
        public string SuiteSha256 { get; }
        public string SeedManifestSha256 { get; }
        public string SearchProfileId { get; }
        public string SearchProfileSha256 { get; }
        public int ExpectedPairCount { get; }
        public int CompletePairCount { get; }
        public int IncompletePairCount { get; }
        public double CandidateScoreRate { get; }
        public int AbnormalGameCount { get; }
        public int IllegalMoveCount { get; }
        public int SearchFailureCount { get; }
        public int ModelLoadFailureCount { get; }
        public int FallbackCount { get; }
        public int AbnormalTerminationCount { get; }
        public NormalEvaluationState DecisionState { get; }
        public string DecisionRecordSha256 { get; }
        public bool ConfirmationRequired { get; }
        public bool ConfirmationStageNotRequired => !ConfirmationRequired;
        public bool AdoptionStageNotRequired => !ConfirmationRequired;
        public string CanonicalSnapshot { get; }
        public string SnapshotSha256 { get; }

        private NormalPreliminaryBranchSnapshot(
            string settingsVersion,
            string iterationId,
            int iterationNumber,
            string evaluationId,
            string candidateModelId,
            string candidateModelSha256,
            string incumbentModelId,
            string incumbentModelSha256,
            string suiteId,
            string suiteSha256,
            string seedManifestSha256,
            string searchProfileId,
            string searchProfileSha256,
            int expectedPairCount,
            int completePairCount,
            int incompletePairCount,
            double candidateScoreRate,
            int abnormalGameCount,
            int illegalMoveCount,
            int searchFailureCount,
            int modelLoadFailureCount,
            int fallbackCount,
            int abnormalTerminationCount,
            NormalEvaluationState decisionState,
            string decisionRecordSha256)
        {
            SettingsVersion = RequireToken(settingsVersion, nameof(settingsVersion));
            IterationId = RequireToken(iterationId, nameof(iterationId));
            if (iterationNumber <= 0) throw new ArgumentOutOfRangeException(nameof(iterationNumber));
            IterationNumber = iterationNumber;
            EvaluationId = RequireToken(evaluationId, nameof(evaluationId));
            CandidateModelId = RequireToken(candidateModelId, nameof(candidateModelId));
            CandidateModelSha256 = RequireSha(candidateModelSha256, nameof(candidateModelSha256));
            IncumbentModelId = RequireToken(incumbentModelId, nameof(incumbentModelId));
            IncumbentModelSha256 = RequireSha(incumbentModelSha256, nameof(incumbentModelSha256));
            SuiteId = RequireToken(suiteId, nameof(suiteId));
            SuiteSha256 = RequireSha(suiteSha256, nameof(suiteSha256));
            SeedManifestSha256 = RequireSha(seedManifestSha256, nameof(seedManifestSha256));
            SearchProfileId = RequireToken(searchProfileId, nameof(searchProfileId));
            SearchProfileSha256 = RequireSha(searchProfileSha256, nameof(searchProfileSha256));
            if (expectedPairCount <= 0) throw new ArgumentOutOfRangeException(nameof(expectedPairCount));
            if (completePairCount < 0 || completePairCount > expectedPairCount)
                throw new ArgumentOutOfRangeException(nameof(completePairCount));
            if (incompletePairCount < 0) throw new ArgumentOutOfRangeException(nameof(incompletePairCount));
            if (candidateScoreRate < 0d || candidateScoreRate > 1d)
                throw new ArgumentOutOfRangeException(nameof(candidateScoreRate));
            if (abnormalGameCount < 0 || illegalMoveCount < 0 || searchFailureCount < 0
                || modelLoadFailureCount < 0 || fallbackCount < 0 || abnormalTerminationCount < 0)
                throw new ArgumentOutOfRangeException("abnormal counters");
            if (decisionState != NormalEvaluationState.PreliminaryPassed
                && decisionState != NormalEvaluationState.PreliminaryFailed)
                throw new InvalidDataException("Only a normal terminal preliminary decision can be persisted.");
            ExpectedPairCount = expectedPairCount;
            CompletePairCount = completePairCount;
            IncompletePairCount = incompletePairCount;
            CandidateScoreRate = candidateScoreRate;
            AbnormalGameCount = abnormalGameCount;
            IllegalMoveCount = illegalMoveCount;
            SearchFailureCount = searchFailureCount;
            ModelLoadFailureCount = modelLoadFailureCount;
            FallbackCount = fallbackCount;
            AbnormalTerminationCount = abnormalTerminationCount;
            DecisionState = decisionState;
            DecisionRecordSha256 = RequireSha(decisionRecordSha256, nameof(decisionRecordSha256));
            ConfirmationRequired = DecisionState == NormalEvaluationState.PreliminaryPassed;
            if (ConfirmationRequired != (CandidateScoreRate >= 0.55d))
                throw new InvalidDataException("The stored preliminary branch contradicts the approved 55 percent rule.");
            CanonicalSnapshot = BuildCanonical();
            SnapshotSha256 = NormalIntegrationState.Sha256(CanonicalSnapshot);
        }

        public static NormalPreliminaryBranchSnapshot Create(
            string iterationId,
            int iterationNumber,
            string settingsVersion,
            NormalAdoptionDecisionRecord decision)
        {
            if (decision == null) throw new ArgumentNullException(nameof(decision));
            PairedEvaluationSummary summary = decision.Summary;
            PairedEvaluationDatasetIdentity identity = summary.Identity;
            return new NormalPreliminaryBranchSnapshot(
                settingsVersion,
                iterationId,
                iterationNumber,
                identity.EvaluationId,
                identity.CandidateModelId,
                identity.CandidateModelSha256,
                identity.IncumbentModelId,
                identity.IncumbentModelSha256,
                identity.SuiteId,
                identity.SuiteSha256,
                identity.SeedManifestSha256,
                identity.SearchProfileId,
                identity.SearchProfileSha256,
                summary.ExpectedPairCount,
                summary.CompletePairCount,
                summary.IncompletePairCount,
                summary.CandidateWinRate,
                summary.AbnormalGameCount,
                summary.IllegalMoveCount,
                summary.SearchFailureCount,
                summary.ModelLoadFailureCount,
                summary.FallbackCount,
                summary.AbnormalTerminationCount,
                decision.State,
                decision.RecordSha256);
        }

        public void ValidateFor(NormalIntegratedLearningContext context)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            if (!string.Equals(SettingsVersion, context.Settings.Version, StringComparison.Ordinal)
                || !string.Equals(IterationId, context.IterationId, StringComparison.Ordinal)
                || IterationNumber != context.State.IterationNumber)
                throw new InvalidDataException("The stored preliminary decision belongs to a different run.");
            if (!string.Equals(IncumbentModelId, context.State.Lineage.ChampionId, StringComparison.Ordinal)
                || !string.Equals(IncumbentModelSha256, context.State.Lineage.ChampionSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The stored preliminary decision has a different incumbent.");
            if (!string.Equals(SuiteId, NormalIntegratedLearningSettings.PreliminarySuiteId, StringComparison.Ordinal)
                || !string.Equals(SuiteSha256, NormalIntegratedLearningSettings.PreliminarySuiteSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The stored preliminary suite does not match the approved suite.");
            if (!string.Equals(SearchProfileId, NormalSearchProfile.FormalAdoptionEvaluationV1.ProfileId, StringComparison.Ordinal)
                || !string.Equals(SearchProfileSha256, NormalSearchProfile.FormalAdoptionEvaluationV1.SettingsSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The stored preliminary search profile is not the approved formal profile.");
            if (ExpectedPairCount != context.Settings.PreliminaryPairCount
                || CompletePairCount != context.Settings.PreliminaryPairCount
                || IncompletePairCount != 0
                || AbnormalGameCount != 0
                || IllegalMoveCount != 0
                || SearchFailureCount != 0
                || ModelLoadFailureCount != 0
                || FallbackCount != 0
                || AbnormalTerminationCount != 0)
                throw new InvalidDataException("The stored preliminary decision is incomplete or abnormal.");
        }

        public static NormalPreliminaryBranchSnapshot Parse(string value)
        {
            string[] fields = (value ?? string.Empty).TrimEnd('\r', '\n').Split('\t');
            if (fields.Length != 28 || fields[0] != Magic)
                throw new InvalidDataException("The preliminary branch snapshot format is invalid.");
            try
            {
                var snapshot = new NormalPreliminaryBranchSnapshot(
                    Text(fields[1]), Text(fields[2]), Int(fields[3]), Text(fields[4]), Text(fields[5]),
                    fields[6], Text(fields[7]), fields[8], Text(fields[9]), fields[10], fields[11],
                    Text(fields[12]), fields[13], Int(fields[14]), Int(fields[15]), Int(fields[16]),
                    double.Parse(fields[17], CultureInfo.InvariantCulture), Int(fields[18]), Int(fields[19]),
                    Int(fields[20]), Int(fields[21]), Int(fields[22]), Int(fields[23]),
                    (NormalEvaluationState)Int(fields[24]), fields[25]);
                if ((fields[26] == "1") != snapshot.ConfirmationRequired
                    || (fields[27] == "1") != snapshot.ConfirmationStageNotRequired)
                    throw new InvalidDataException("The stored branch flags contradict the decision.");
                return snapshot;
            }
            catch (Exception ex) when (ex is FormatException || ex is OverflowException || ex is ArgumentException)
            {
                throw new InvalidDataException("The preliminary branch snapshot is corrupt.", ex);
            }
        }

        private string BuildCanonical()
        {
            return string.Join("\t", new[]
            {
                Magic,
                Enc(SettingsVersion), Enc(IterationId), IterationNumber.ToString(CultureInfo.InvariantCulture),
                Enc(EvaluationId), Enc(CandidateModelId), CandidateModelSha256,
                Enc(IncumbentModelId), IncumbentModelSha256, Enc(SuiteId), SuiteSha256,
                SeedManifestSha256, Enc(SearchProfileId), SearchProfileSha256,
                ExpectedPairCount.ToString(CultureInfo.InvariantCulture),
                CompletePairCount.ToString(CultureInfo.InvariantCulture),
                IncompletePairCount.ToString(CultureInfo.InvariantCulture),
                CandidateScoreRate.ToString("R", CultureInfo.InvariantCulture),
                AbnormalGameCount.ToString(CultureInfo.InvariantCulture),
                IllegalMoveCount.ToString(CultureInfo.InvariantCulture),
                SearchFailureCount.ToString(CultureInfo.InvariantCulture),
                ModelLoadFailureCount.ToString(CultureInfo.InvariantCulture),
                FallbackCount.ToString(CultureInfo.InvariantCulture),
                AbnormalTerminationCount.ToString(CultureInfo.InvariantCulture),
                ((int)DecisionState).ToString(CultureInfo.InvariantCulture),
                DecisionRecordSha256,
                ConfirmationRequired ? "1" : "0",
                ConfirmationStageNotRequired && AdoptionStageNotRequired ? "1" : "0",
            }) + "\n";
        }

        private static string Enc(string value) => Convert.ToBase64String(Encoding.UTF8.GetBytes(value));
        private static string Text(string value) => Encoding.UTF8.GetString(Convert.FromBase64String(value));
        private static int Int(string value) => int.Parse(value, CultureInfo.InvariantCulture);

        private static string RequireToken(string value, string name)
        {
            if (string.IsNullOrWhiteSpace(value) || value.IndexOfAny(new[] { '\t', '\r', '\n' }) >= 0)
                throw new ArgumentException(name);
            return value.Trim();
        }

        private static string RequireSha(string value, string name)
        {
            if (!NormalManagedModelRecord.IsSha256(value)) throw new ArgumentException(name);
            return value.ToUpperInvariant();
        }
    }

    public static class NormalPreliminaryDecisionValidator
    {
        public static NormalAdoptionDecisionRecord Validate(
            NormalAdoptionDecisionRecord reported,
            NormalIntegratedLearningSettings settings)
        {
            if (reported == null) throw new InvalidDataException("A typed preliminary decision is required.");
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            if (reported.Stage != NormalDecisionStage.Preliminary || reported.Summary == null)
                throw new InvalidDataException("The returned decision is not a preliminary decision.");
            PairedEvaluationSummary summary = reported.Summary;
            PairedEvaluationDatasetIdentity identity = summary.Identity
                ?? throw new InvalidDataException("The preliminary identity is missing.");
            if (summary.ExpectedPairCount != settings.PreliminaryPairCount
                || summary.CompletePairCount != settings.PreliminaryPairCount
                || summary.IncompletePairCount != 0
                || !summary.AllPairsCompleteAndValid
                || summary.MatchSeeds.Count != settings.PreliminaryPairCount
                || summary.MatchSeeds.Distinct().Count() != settings.PreliminaryPairCount)
                throw new InvalidDataException("The preliminary evaluation is incomplete.");
            if (summary.AbnormalGameCount != 0 || summary.IllegalMoveCount != 0
                || summary.SearchFailureCount != 0 || summary.ModelLoadFailureCount != 0
                || summary.FallbackCount != 0 || summary.AbnormalTerminationCount != 0)
                throw new InvalidDataException("The preliminary evaluation contains an abnormal game.");
            RequireSha(identity.CandidateModelSha256, "candidate model");
            RequireSha(identity.IncumbentModelSha256, "incumbent model");
            RequireSha(identity.SuiteSha256, "suite");
            RequireSha(identity.SeedManifestSha256, "seed manifest");
            RequireSha(identity.SearchProfileSha256, "search profile");
            if (!string.Equals(identity.SuiteId, NormalIntegratedLearningSettings.PreliminarySuiteId, StringComparison.Ordinal)
                || !string.Equals(identity.SuiteSha256, NormalIntegratedLearningSettings.PreliminarySuiteSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The preliminary suite is not the approved suite.");
            if (!string.Equals(identity.SearchProfileId, NormalSearchProfile.FormalAdoptionEvaluationV1.ProfileId, StringComparison.Ordinal)
                || !string.Equals(identity.SearchProfileSha256, NormalSearchProfile.FormalAdoptionEvaluationV1.SettingsSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The preliminary search profile is not the approved formal profile.");

            NormalAdoptionDecisionRecord expected = new NormalAdoptionDecisionEngine().DecidePreliminary(summary);
            if (reported.State != expected.State
                || !string.Equals(reported.RecordSha256, expected.RecordSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The reported preliminary flag or decision SHA contradicts the evaluation data.");
            if (expected.State != NormalEvaluationState.PreliminaryPassed
                && expected.State != NormalEvaluationState.PreliminaryFailed)
                throw new InvalidDataException("The preliminary evaluation did not end normally.");
            return expected;
        }

        private static void RequireSha(string value, string label)
        {
            if (!NormalManagedModelRecord.IsSha256(value))
                throw new InvalidDataException(label + " SHA-256 is invalid.");
        }
    }

    public interface INormalPreliminaryBranchStore
    {
        bool TryLoad(out NormalPreliminaryBranchSnapshot snapshot);
        bool SaveNewOrVerify(NormalPreliminaryBranchSnapshot snapshot);
    }

    public sealed class NormalInMemoryPreliminaryBranchStore : INormalPreliminaryBranchStore
    {
        private NormalPreliminaryBranchSnapshot value;
        private readonly Action<NormalPreliminaryPersistencePoint> fault;

        public NormalInMemoryPreliminaryBranchStore(Action<NormalPreliminaryPersistencePoint> fault = null)
        {
            this.fault = fault;
        }

        public bool TryLoad(out NormalPreliminaryBranchSnapshot snapshot)
        {
            snapshot = value;
            return snapshot != null;
        }

        public bool SaveNewOrVerify(NormalPreliminaryBranchSnapshot snapshot)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            if (value != null)
            {
                if (value.SnapshotSha256 == snapshot.SnapshotSha256) return false;
                throw new InvalidDataException("A different preliminary decision is already stored.");
            }
            fault?.Invoke(NormalPreliminaryPersistencePoint.BeforePersist);
            value = snapshot;
            fault?.Invoke(NormalPreliminaryPersistencePoint.AfterPersist);
            return true;
        }
    }

    public sealed class NormalPreliminaryBranchRepository : INormalPreliminaryBranchStore
    {
        private readonly string path;
        private readonly Action<NormalPreliminaryPersistencePoint> fault;

        public NormalPreliminaryBranchRepository(
            string path,
            Action<NormalPreliminaryPersistencePoint> fault = null)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException(nameof(path));
            this.path = Path.GetFullPath(path);
            this.fault = fault;
        }

        public bool TryLoad(out NormalPreliminaryBranchSnapshot snapshot)
        {
            if (!File.Exists(path))
            {
                snapshot = null;
                return false;
            }
            snapshot = NormalPreliminaryBranchSnapshot.Parse(NormalSafeFileStore.ReadEnvelope(path));
            return true;
        }

        public bool SaveNewOrVerify(NormalPreliminaryBranchSnapshot snapshot)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            if (TryLoad(out NormalPreliminaryBranchSnapshot existing))
            {
                if (existing.SnapshotSha256 == snapshot.SnapshotSha256) return false;
                throw new InvalidDataException("A different preliminary decision is already stored.");
            }
            fault?.Invoke(NormalPreliminaryPersistencePoint.BeforePersist);
            NormalSafeFileStore.WriteNewEnvelope(path, snapshot.CanonicalSnapshot);
            fault?.Invoke(NormalPreliminaryPersistencePoint.AfterPersist);
            NormalPreliminaryBranchSnapshot verified = NormalPreliminaryBranchSnapshot.Parse(
                NormalSafeFileStore.ReadEnvelope(path));
            if (verified.SnapshotSha256 != snapshot.SnapshotSha256)
                throw new InvalidDataException("The persisted preliminary decision SHA does not match.");
            return true;
        }
    }
}
