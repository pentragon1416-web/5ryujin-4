using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace Goryujin.AI.Tests
{
    [TestFixture]
    public sealed class NormalAdoptionDecisionTests
    {
        private enum PairPattern
        {
            CandidateSweep,
            Split,
            IncumbentSweep,
            CandidateWinAndDraw,
            TwoDraws,
        }

        [Test]
        public void Summary_CountsPairsGamesSeatsDrawsDiversityAndOtherResults()
        {
            PairedEvaluationSummary summary = BuildSummary(new[]
            {
                PairPattern.CandidateSweep,
                PairPattern.Split,
                PairPattern.IncumbentSweep,
                PairPattern.CandidateWinAndDraw,
                PairPattern.TwoDraws,
            });

            Assert.That(summary.ExpectedPairCount, Is.EqualTo(5));
            Assert.That(summary.CompletedGameCount, Is.EqualTo(10));
            Assert.That(summary.CandidateWins, Is.EqualTo(4));
            Assert.That(summary.IncumbentWins, Is.EqualTo(3));
            Assert.That(summary.Draws, Is.EqualTo(3));
            Assert.That(summary.CandidateScore, Is.EqualTo(5.5d));
            Assert.That(summary.CandidateWinRate, Is.EqualTo(0.55d));
            Assert.That(summary.CandidateTwoWinPairs, Is.EqualTo(1));
            Assert.That(summary.SplitPairs, Is.EqualTo(1));
            Assert.That(summary.CandidateTwoLossPairs, Is.EqualTo(1));
            Assert.That(summary.OtherPairResults, Is.EqualTo(2));
            Assert.That(summary.CandidatePlayer1Wins + summary.CandidatePlayer2Wins, Is.EqualTo(4));
            Assert.That(summary.DistinctGameCount, Is.EqualTo(10));
            Assert.That(summary.AbnormalGameCount, Is.Zero);
        }

        [Test]
        public void Summary_DetectsMissingPairDuplicateGameAndDuplicateSeat()
        {
            PairedEvaluationDataset complete = CreateDataset(Repeat(PairPattern.Split, 3));
            var missingGames = complete.Games.Take(5).ToList();
            PairedEvaluationSummary missing = PairedEvaluationStatistics.BuildSummary(
                new PairedEvaluationDataset(
                    complete.Identity,
                    complete.ExpectedPairIds,
                    missingGames,
                    complete.MatchSeeds));
            Assert.That(missing.IncompletePairCount, Is.EqualTo(1));
            Assert.That(missing.AllPairsCompleteAndValid, Is.False);
            Assert.Throws<InvalidOperationException>(() =>
                PairedEvaluationStatistics.BootstrapInterval(missing, 100, 1));

            var duplicateGame = complete.Games.ToList();
            duplicateGame.Add(complete.Games[0]);
            Assert.Throws<InvalidDataException>(() => PairedEvaluationStatistics.BuildSummary(
                new PairedEvaluationDataset(
                    complete.Identity,
                    complete.ExpectedPairIds,
                    duplicateGame,
                    complete.MatchSeeds)));

            var duplicateSeat = complete.Games.ToList();
            PairedEvaluationGameObservation original = duplicateSeat[1];
            duplicateSeat[1] = Observation(
                original.PairId,
                original.GameId,
                PairedEvaluationSeat.CandidatePlayer1,
                original.Outcome.Value,
                fingerprint: "changed-seat");
            Assert.Throws<InvalidDataException>(() => PairedEvaluationStatistics.BuildSummary(
                new PairedEvaluationDataset(
                    complete.Identity,
                    complete.ExpectedPairIds,
                    duplicateSeat,
                    complete.MatchSeeds)));
        }

        [Test]
        public void Summary_AbnormalGameRemainsVisibleAndBlocksInference()
        {
            PairedEvaluationDataset complete = CreateDataset(Repeat(PairPattern.CandidateSweep, 20));
            var games = complete.Games.ToList();
            PairedEvaluationGameObservation source = games[0];
            games[0] = new PairedEvaluationGameObservation(
                source.PairId,
                source.GameId,
                source.Seat,
                null,
                isCompleted: false,
                isValid: false,
                gameFingerprint: source.GameFingerprint,
                illegalMoveDetected: true,
                searchFailureDetected: true,
                modelLoadFailureDetected: true,
                fallbackDetected: true,
                abnormalTerminationDetected: true);
            PairedEvaluationSummary summary = PairedEvaluationStatistics.BuildSummary(
                new PairedEvaluationDataset(
                    complete.Identity,
                    complete.ExpectedPairIds,
                    games,
                    complete.MatchSeeds));

            Assert.That(summary.ObservedGameCount, Is.EqualTo(40));
            Assert.That(summary.AbnormalGameCount, Is.EqualTo(1));
            Assert.That(summary.IllegalMoveCount, Is.EqualTo(1));
            Assert.That(summary.SearchFailureCount, Is.EqualTo(1));
            Assert.That(summary.ModelLoadFailureCount, Is.EqualTo(1));
            Assert.That(summary.FallbackCount, Is.EqualTo(1));
            Assert.That(summary.AbnormalTerminationCount, Is.EqualTo(1));
            Assert.That(summary.AllPairsCompleteAndValid, Is.False);
            Assert.Throws<InvalidOperationException>(() =>
                PairedEvaluationStatistics.ExactRandomizationOneSidedP(summary));
        }

        [Test]
        public void Bootstrap_BoundariesAreExactAndFixedSeedIsReproducible()
        {
            PairedBootstrapInterval allWins = PairedEvaluationStatistics.BootstrapInterval(
                BuildSummary(Repeat(PairPattern.CandidateSweep, 20)), 1000, 10);
            PairedBootstrapInterval allLosses = PairedEvaluationStatistics.BootstrapInterval(
                BuildSummary(Repeat(PairPattern.IncumbentSweep, 20)), 1000, 10);
            PairedBootstrapInterval allSplit = PairedEvaluationStatistics.BootstrapInterval(
                BuildSummary(Repeat(PairPattern.Split, 20)), 1000, 10);
            PairedEvaluationSummary mixed = BuildSummary(new[]
            {
                PairPattern.CandidateSweep, PairPattern.CandidateSweep,
                PairPattern.Split, PairPattern.IncumbentSweep,
            });
            PairedBootstrapInterval first =
                PairedEvaluationStatistics.BootstrapInterval(mixed, 10000, 1234);
            PairedBootstrapInterval second =
                PairedEvaluationStatistics.BootstrapInterval(mixed, 10000, 1234);

            Assert.That(allWins.Lower, Is.EqualTo(1d));
            Assert.That(allWins.Upper, Is.EqualTo(1d));
            Assert.That(allLosses.Lower, Is.Zero);
            Assert.That(allLosses.Upper, Is.Zero);
            Assert.That(allSplit.Lower, Is.EqualTo(0.5d));
            Assert.That(allSplit.Upper, Is.EqualTo(0.5d));
            Assert.That(second.Lower, Is.EqualTo(first.Lower));
            Assert.That(second.Upper, Is.EqualTo(first.Upper));
            Assert.That(second.Method, Is.EqualTo("paired-percentile-bootstrap-v1"));
        }

        [Test]
        public void Stage3B3Aggregate_ReproducesReportedRateIntervalAndPValue()
        {
            var patterns = new List<PairPattern>();
            patterns.AddRange(Repeat(PairPattern.CandidateSweep, 4));
            patterns.AddRange(Repeat(PairPattern.Split, 18));
            patterns.AddRange(Repeat(PairPattern.IncumbentSweep, 2));
            PairedEvaluationSummary summary = BuildSummary(patterns);
            PairedBootstrapInterval interval = PairedEvaluationStatistics.BootstrapInterval(
                summary,
                100000,
                20261126);
            PairedRandomizationTestResult test =
                PairedEvaluationStatistics.ExactRandomizationOneSidedP(summary);

            Assert.That(summary.CandidateWins, Is.EqualTo(26));
            Assert.That(summary.IncumbentWins, Is.EqualTo(22));
            Assert.That(summary.CandidateWinRate, Is.EqualTo(26d / 48d).Within(1e-12));
            Assert.That(interval.Lower, Is.EqualTo(0.4375d));
            Assert.That(interval.Upper, Is.EqualTo(31d / 48d));
            Assert.That(test.OneSidedPValue, Is.EqualTo(0.34375d).Within(1e-15));
            Assert.That(test.InformativePairCount, Is.EqualTo(6));
            Assert.That(test.TiedPairCount, Is.EqualTo(18));
        }

        [Test]
        public void Randomization_HandlesAllSplitAllWinAllLossAnd100Pairs()
        {
            PairedRandomizationTestResult split = PairedEvaluationStatistics.ExactRandomizationOneSidedP(
                BuildSummary(Repeat(PairPattern.Split, 100)));
            PairedRandomizationTestResult wins = PairedEvaluationStatistics.ExactRandomizationOneSidedP(
                BuildSummary(Repeat(PairPattern.CandidateSweep, 100)));
            PairedRandomizationTestResult losses = PairedEvaluationStatistics.ExactRandomizationOneSidedP(
                BuildSummary(Repeat(PairPattern.IncumbentSweep, 100)));

            Assert.That(split.OneSidedPValue, Is.EqualTo(1d));
            Assert.That(wins.OneSidedPValue, Is.EqualTo(Math.Pow(0.5d, 100)).Within(1e-40));
            Assert.That(losses.OneSidedPValue, Is.EqualTo(1d));
            Assert.That(wins.Method, Does.StartWith("exact-paired-sign-flip"));
        }

        [Test]
        public void Randomization_SmallSampleMatchesIndependentEnumeration()
        {
            PairedEvaluationSummary summary = BuildSummary(new[]
            {
                PairPattern.CandidateSweep,
                PairPattern.CandidateSweep,
                PairPattern.IncumbentSweep,
                PairPattern.Split,
            });
            double expected = EnumerateOneSided(new[] { 2, 2, -2 });
            double actual = PairedEvaluationStatistics
                .ExactRandomizationOneSidedP(summary).OneSidedPValue;
            Assert.That(actual, Is.EqualTo(expected).Within(1e-15));
        }

        [Test]
        public void Preliminary_Exactly55PercentPassesButNeverAdopts()
        {
            var patterns = new List<PairPattern>();
            patterns.AddRange(Repeat(PairPattern.CandidateSweep, 11));
            patterns.AddRange(Repeat(PairPattern.IncumbentSweep, 9));
            NormalAdoptionDecisionRecord decision = FastEngine().DecidePreliminary(BuildSummary(patterns));

            Assert.That(decision.Summary.CandidateWinRate, Is.EqualTo(0.55d));
            Assert.That(decision.State, Is.EqualTo(NormalEvaluationState.PreliminaryPassed));
            Assert.That(decision.FormalAdoptionCriteriaMet, Is.False);
            Assert.That(decision.Bootstrap, Is.Null);
        }

        [Test]
        public void Preliminary_Below55PercentFailsAndAbnormalDataIsSeparate()
        {
            var below = new List<PairPattern>();
            below.AddRange(Repeat(PairPattern.CandidateSweep, 10));
            below.Add(PairPattern.Split);
            below.AddRange(Repeat(PairPattern.IncumbentSweep, 9));
            NormalAdoptionDecisionRecord failed = FastEngine().DecidePreliminary(BuildSummary(below));
            Assert.That(failed.Summary.CandidateWinRate, Is.EqualTo(21d / 40d));
            Assert.That(failed.State, Is.EqualTo(NormalEvaluationState.PreliminaryFailed));

            PairedEvaluationDataset data = CreateDataset(Repeat(PairPattern.CandidateSweep, 20));
            var games = data.Games.Take(39).ToList();
            PairedEvaluationSummary incomplete = PairedEvaluationStatistics.BuildSummary(
                new PairedEvaluationDataset(data.Identity, data.ExpectedPairIds, games, data.MatchSeeds));
            NormalAdoptionDecisionRecord abnormal = FastEngine().DecidePreliminary(incomplete);
            Assert.That(abnormal.State, Is.EqualTo(NormalEvaluationState.EvaluationAbnormal));
            Assert.That(abnormal.FormalAdoptionCriteriaMet, Is.False);
        }

        [Test]
        public void Intermediate50Pairs_CannotProduceFormalAdoption()
        {
            PairedEvaluationSummary summary = BuildSummary(
                Repeat(PairPattern.CandidateSweep, 50),
                evaluationId: "confirm-middle",
                suiteTag: "confirm-1");
            NormalConfirmationAttempt attempt = Registry(summary.Identity).Reserve(summary.Identity);
            NormalAdoptionDecisionRecord decision = FastEngine().DecideIntermediate(summary, attempt);

            Assert.That(decision.State, Is.EqualTo(NormalEvaluationState.IntermediateCompleted));
            Assert.That(decision.FormalAdoptionCriteriaMet, Is.False);
            Assert.That(decision.Bootstrap, Is.Not.Null);
            Assert.That(decision.Randomization, Is.Not.Null);
        }

        [Test]
        public void Final100Pairs_AllWinsPassesAllCriteriaButDoesNotUpdateModel()
        {
            PairedEvaluationSummary summary = BuildSummary(
                Repeat(PairPattern.CandidateSweep, 100),
                evaluationId: "confirm-final-pass",
                suiteTag: "confirm-pass");
            NormalConfirmationAttempt attempt = Registry(summary.Identity).Reserve(summary.Identity);
            NormalAdoptionDecisionRecord decision = FastEngine().DecideFinal(summary, attempt);

            Assert.That(decision.State, Is.EqualTo(NormalEvaluationState.FormalAdoptionCriteriaPassed));
            Assert.That(decision.FormalAdoptionCriteriaMet, Is.True);
            Assert.That(decision.AssignedAlpha, Is.EqualTo(0.025d));
            Assert.That(decision.Summary.ModelLoadFailureCount, Is.Zero);
            Assert.That(decision.Reasons, Has.Count.EqualTo(3));
        }

        [Test]
        public void Final55PercentWithoutStatisticalEvidenceFails()
        {
            var patterns = new List<PairPattern>();
            patterns.AddRange(Repeat(PairPattern.CandidateSweep, 55));
            patterns.AddRange(Repeat(PairPattern.IncumbentSweep, 45));
            PairedEvaluationSummary summary = BuildSummary(
                patterns,
                evaluationId: "confirm-final-weak",
                suiteTag: "confirm-weak");
            NormalConfirmationAttempt attempt = Registry(summary.Identity).Reserve(summary.Identity);
            NormalAdoptionDecisionRecord decision = FastEngine().DecideFinal(summary, attempt);

            Assert.That(summary.CandidateWinRate, Is.EqualTo(0.55d));
            Assert.That(decision.State, Is.EqualTo(NormalEvaluationState.ConfirmationFailed));
            Assert.That(decision.FormalAdoptionCriteriaMet, Is.False);
            Assert.That(decision.Randomization.OneSidedPValue, Is.GreaterThanOrEqualTo(attempt.AssignedAlpha));
        }

        [Test]
        public void Final_AbnormalOrWrongModelIsEvaluationAbnormal()
        {
            PairedEvaluationSummary reservedSummary = BuildSummary(
                Repeat(PairPattern.CandidateSweep, 100),
                evaluationId: "reserved",
                suiteTag: "suite-reserved");
            NormalConfirmationAttempt attempt = Registry(reservedSummary.Identity).Reserve(reservedSummary.Identity);
            PairedEvaluationDataset wrongData = CreateDataset(
                Repeat(PairPattern.CandidateSweep, 100),
                evaluationId: "reserved",
                suiteTag: "suite-reserved",
                candidateSha: "different-candidate-sha");
            PairedEvaluationSummary wrong = PairedEvaluationStatistics.BuildSummary(wrongData);
            NormalAdoptionDecisionRecord decision = FastEngine().DecideFinal(wrong, attempt);

            Assert.That(decision.State, Is.EqualTo(NormalEvaluationState.EvaluationAbnormal));
            Assert.That(decision.FormalAdoptionCriteriaMet, Is.False);
            Assert.That(decision.Reasons.Any(x => x.Contains("一致しません")), Is.True);
        }

        [Test]
        public void AlphaSpending_IsDevelopmentWideAndNeverExceedsFamilyLimit()
        {
            NormalAlphaSpendingPolicy policy = NormalAlphaSpendingPolicy.Default;
            Assert.That(policy.GetAlpha(1), Is.EqualTo(0.025d));
            Assert.That(policy.GetAlpha(2), Is.EqualTo(0.05d / 6d).Within(1e-15));
            Assert.That(policy.GetAlpha(3), Is.EqualTo(0.05d / 12d).Within(1e-15));
            Assert.That(policy.GetCumulativeAlpha(100), Is.LessThanOrEqualTo(0.05d));
            Assert.That(policy.GetCumulativeAlpha(100), Is.EqualTo(0.05d * 100d / 101d).Within(1e-14));
        }

        [Test]
        public void Registry_ManagesAttemptsResumeCandidateAndSuiteReuse()
        {
            PairedEvaluationDatasetIdentity firstIdentity = Identity("eval-1", "candidate-a", "cand-a", "suite-a");
            var registry = new NormalEvaluationAttemptRegistry(
                "series-champion-1",
                firstIdentity.IncumbentModelId,
                firstIdentity.IncumbentModelSha256);
            NormalConfirmationAttempt first = registry.Reserve(firstIdentity);
            registry.MarkInterrupted(first.EvaluationId);
            NormalConfirmationAttempt resumed = registry.Reserve(firstIdentity);
            Assert.That(resumed, Is.SameAs(first));
            Assert.That(resumed.AttemptNumber, Is.EqualTo(1));
            Assert.That(resumed.AssignedAlpha, Is.EqualTo(0.025d));

            Assert.Throws<InvalidOperationException>(() => registry.Reserve(
                Identity("eval-candidate-repeat", "candidate-a", "cand-a", "suite-b")));
            Assert.Throws<InvalidOperationException>(() => registry.Reserve(
                Identity("eval-seed-repeat", "candidate-b", "cand-b", "suite-c", firstIdentity.SeedManifestSha256)));
            Assert.Throws<InvalidOperationException>(() => registry.Reserve(
                Identity("eval-suite-repeat", "candidate-b", "cand-b", "suite-a")));

            PairedEvaluationDatasetIdentity secondIdentity = Identity("eval-2", "candidate-b", "cand-b", "suite-b");
            NormalConfirmationAttempt second = registry.Reserve(secondIdentity);
            Assert.That(second.AttemptNumber, Is.EqualTo(2));
            Assert.That(second.AssignedAlpha, Is.EqualTo(0.05d / 6d).Within(1e-15));
            registry.MarkCompleted(second.EvaluationId);
            Assert.Throws<InvalidOperationException>(() => registry.Reserve(secondIdentity));

            var newChampionSeries = new NormalEvaluationAttemptRegistry(
                "series-champion-2",
                "new-champion",
                "new-champion-sha",
                initialCompletedAttemptCount: 2);
            PairedEvaluationDatasetIdentity resetIdentity = new PairedEvaluationDatasetIdentity(
                "eval-reset", "candidate-c", "cand-c", "new-champion", "new-champion-sha",
                "suite-reset", "suite-reset-sha", "seed-reset", "normal-runtime-v1", "profile-sha");
            Assert.That(newChampionSeries.Reserve(resetIdentity).AttemptNumber, Is.EqualTo(3));
            Assert.That(
                newChampionSeries.Reserve(
                    new PairedEvaluationDatasetIdentity(
                        "eval-reset-resume", "candidate-d", "cand-d", "new-champion", "new-champion-sha",
                        "suite-reset-2", "suite-reset-sha-2", "seed-reset-2", "normal-runtime-v1", "profile-sha"))
                    .AssignedAlpha,
                Is.EqualTo(0.05d / 20d).Within(1e-15));
        }

        [Test]
        public void PreliminaryAndConfirmationMustUseIndependentSuiteAndSeeds()
        {
            PairedEvaluationDatasetIdentity preliminary = Identity("pre", "candidate", "cand", "suite-pre");
            PairedEvaluationDatasetIdentity confirmation = Identity("confirm", "candidate", "cand", "suite-confirm");
            Assert.DoesNotThrow(() =>
                NormalAdoptionDecisionEngine.RequireIndependentStages(preliminary, confirmation));

            PairedEvaluationDatasetIdentity sameSuite = new PairedEvaluationDatasetIdentity(
                "confirm2", preliminary.CandidateModelId, preliminary.CandidateModelSha256,
                preliminary.IncumbentModelId, preliminary.IncumbentModelSha256,
                "same", preliminary.SuiteSha256, "different-seed", "normal-runtime-v1", "profile-sha");
            Assert.Throws<InvalidOperationException>(() =>
                NormalAdoptionDecisionEngine.RequireIndependentStages(preliminary, sameSuite));
            PairedEvaluationDatasetIdentity sameSeed = new PairedEvaluationDatasetIdentity(
                "confirm3", preliminary.CandidateModelId, preliminary.CandidateModelSha256,
                preliminary.IncumbentModelId, preliminary.IncumbentModelSha256,
                "different", "different-suite", preliminary.SeedManifestSha256, "normal-runtime-v1", "profile-sha");
            Assert.Throws<InvalidOperationException>(() =>
                NormalAdoptionDecisionEngine.RequireIndependentStages(preliminary, sameSeed));
        }

        [Test]
        public void Workflow_DistinguishesWaitingRunningPassedIntermediateInterruptedAndFinal()
        {
            var workflow = new NormalEvaluationWorkflow();
            Assert.That(workflow.State, Is.EqualTo(NormalEvaluationState.AwaitingPreliminary));
            workflow.StartPreliminary();
            Assert.That(workflow.State, Is.EqualTo(NormalEvaluationState.PreliminaryInProgress));
            workflow.Interrupt();
            Assert.That(workflow.State, Is.EqualTo(NormalEvaluationState.EvaluationInterrupted));
            workflow.Resume();
            Assert.That(workflow.State, Is.EqualTo(NormalEvaluationState.PreliminaryInProgress));

            NormalAdoptionDecisionRecord preliminary = FastEngine().DecidePreliminary(
                BuildSummary(Repeat(PairPattern.CandidateSweep, 20)));
            workflow.ApplyPreliminary(preliminary);
            Assert.That(workflow.State, Is.EqualTo(NormalEvaluationState.PreliminaryPassed));
            workflow.QueueConfirmation();
            Assert.That(workflow.State, Is.EqualTo(NormalEvaluationState.AwaitingConfirmation));
            workflow.StartConfirmation();
            Assert.That(workflow.State, Is.EqualTo(NormalEvaluationState.ConfirmationInProgress));

            PairedEvaluationSummary middleSummary = BuildSummary(
                Repeat(PairPattern.CandidateSweep, 50), "middle-flow", "middle-flow");
            NormalConfirmationAttempt attempt = Registry(middleSummary.Identity).Reserve(middleSummary.Identity);
            workflow.ApplyConfirmation(FastEngine().DecideIntermediate(middleSummary, attempt));
            Assert.That(workflow.State, Is.EqualTo(NormalEvaluationState.IntermediateCompleted));
        }

        [Test]
        public void DecisionRecord_IsReproducibleContainsRequiredIdentityAndRefusesOverwrite()
        {
            PairedEvaluationSummary summary = BuildSummary(
                Repeat(PairPattern.CandidateSweep, 100), "record-eval", "record-suite");
            NormalConfirmationAttempt attempt = Registry(summary.Identity).Reserve(summary.Identity);
            NormalAdoptionDecisionRecord first = FastEngine().DecideFinal(summary, attempt);
            NormalAdoptionDecisionRecord second = FastEngine().DecideFinal(summary, attempt);

            Assert.That(second.CanonicalJson, Is.EqualTo(first.CanonicalJson));
            Assert.That(second.RecordSha256, Is.EqualTo(first.RecordSha256));
            Assert.That(first.CanonicalJson, Does.Contain("candidateModelSha256"));
            Assert.That(first.CanonicalJson, Does.Contain("matchSeeds"));
            Assert.That(first.CanonicalJson, Does.Contain("assignedAlpha"));
            Assert.That(first.CanonicalJson, Does.Contain("criteriaVersion"));

            string path = Path.Combine(Path.GetTempPath(), "stage5c-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                first.WriteNew(path);
                Assert.That(File.ReadAllText(path), Is.EqualTo(first.CanonicalJson));
                Assert.Throws<IOException>(() => first.WriteNew(path));
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Test]
        public void NewDecisionEngineIsNotConnectedToLegacyAutomaticAdoption()
        {
            Assert.That(typeof(NormalAdoptionDecisionEngine).Assembly,
                Is.EqualTo(typeof(ModelEvaluationRunner).Assembly));
            Assert.That(typeof(ModelEvaluationRunner).GetMethod("Evaluate"), Is.Not.Null);
            Assert.That(typeof(ModelEvaluationRunner).GetMethods()
                .Any(x => x.ReturnType == typeof(NormalAdoptionDecisionRecord)), Is.False);
        }

        private static NormalAdoptionDecisionEngine FastEngine()
        {
            return new NormalAdoptionDecisionEngine(new NormalAdoptionDecisionSettings(
                "normal-adoption-criteria-test-v1",
                20,
                50,
                100,
                0.55d,
                0.5d,
                bootstrapResampleCount: 2000,
                bootstrapSeed: 20261126,
                bootstrapConfidenceLevel: 0.95d,
                alphaSpending: NormalAlphaSpendingPolicy.Default));
        }

        private static NormalEvaluationAttemptRegistry Registry(PairedEvaluationDatasetIdentity identity)
        {
            return new NormalEvaluationAttemptRegistry(
                "series-1",
                identity.IncumbentModelId,
                identity.IncumbentModelSha256);
        }

        private static PairedEvaluationSummary BuildSummary(
            IEnumerable<PairPattern> patterns,
            string evaluationId = "evaluation",
            string suiteTag = "suite")
        {
            return PairedEvaluationStatistics.BuildSummary(
                CreateDataset(patterns, evaluationId, suiteTag));
        }

        private static PairedEvaluationDataset CreateDataset(
            IEnumerable<PairPattern> source,
            string evaluationId = "evaluation",
            string suiteTag = "suite",
            string candidateSha = "candidate-sha")
        {
            List<PairPattern> patterns = source.ToList();
            PairedEvaluationDatasetIdentity identity = new PairedEvaluationDatasetIdentity(
                evaluationId,
                "candidate-model",
                candidateSha,
                "incumbent-model",
                "incumbent-sha",
                suiteTag,
                suiteTag + "-sha",
                suiteTag + "-seed-manifest",
                "normal-runtime-v1",
                NormalSearchProfile.FormalAdoptionEvaluationV1.SettingsSha256);
            var pairIds = new List<string>();
            var seeds = new List<int>();
            var games = new List<PairedEvaluationGameObservation>();
            for (int i = 0; i < patterns.Count; i++)
            {
                string pairId = evaluationId + "-pair-" + (i + 1).ToString("D4");
                pairIds.Add(pairId);
                seeds.Add(700000 + i);
                Outcomes(patterns[i], out PairedEvaluationOutcome first, out PairedEvaluationOutcome second);
                games.Add(Observation(pairId, pairId + "-A", PairedEvaluationSeat.CandidatePlayer1, first, "game-" + i + "-A"));
                games.Add(Observation(pairId, pairId + "-B", PairedEvaluationSeat.CandidatePlayer2, second, "game-" + i + "-B"));
            }
            return new PairedEvaluationDataset(identity, pairIds, games, seeds);
        }

        private static PairedEvaluationDatasetIdentity Identity(
            string evaluationId,
            string candidateId,
            string candidateSha,
            string suiteTag,
            string seedManifest = null)
        {
            return new PairedEvaluationDatasetIdentity(
                evaluationId,
                candidateId,
                candidateSha,
                "incumbent-model",
                "incumbent-sha",
                suiteTag,
                suiteTag + "-sha",
                seedManifest ?? suiteTag + "-seed-manifest",
                "normal-runtime-v1",
                NormalSearchProfile.FormalAdoptionEvaluationV1.SettingsSha256);
        }

        private static PairedEvaluationGameObservation Observation(
            string pairId,
            string gameId,
            PairedEvaluationSeat seat,
            PairedEvaluationOutcome outcome,
            string fingerprint)
        {
            return new PairedEvaluationGameObservation(
                pairId,
                gameId,
                seat,
                outcome,
                isCompleted: true,
                isValid: true,
                gameFingerprint: fingerprint);
        }

        private static void Outcomes(
            PairPattern pattern,
            out PairedEvaluationOutcome first,
            out PairedEvaluationOutcome second)
        {
            switch (pattern)
            {
                case PairPattern.CandidateSweep:
                    first = second = PairedEvaluationOutcome.CandidateWin;
                    break;
                case PairPattern.Split:
                    first = PairedEvaluationOutcome.CandidateWin;
                    second = PairedEvaluationOutcome.IncumbentWin;
                    break;
                case PairPattern.IncumbentSweep:
                    first = second = PairedEvaluationOutcome.IncumbentWin;
                    break;
                case PairPattern.CandidateWinAndDraw:
                    first = PairedEvaluationOutcome.CandidateWin;
                    second = PairedEvaluationOutcome.Draw;
                    break;
                default:
                    first = second = PairedEvaluationOutcome.Draw;
                    break;
            }
        }

        private static IEnumerable<PairPattern> Repeat(PairPattern value, int count)
        {
            return Enumerable.Repeat(value, count);
        }

        private static double EnumerateOneSided(int[] signedEffects)
        {
            int observed = signedEffects.Sum();
            int qualifying = 0;
            int total = 1 << signedEffects.Length;
            for (int mask = 0; mask < total; mask++)
            {
                int sum = 0;
                for (int i = 0; i < signedEffects.Length; i++)
                {
                    int magnitude = Math.Abs(signedEffects[i]);
                    sum += ((mask >> i) & 1) == 0 ? magnitude : -magnitude;
                }
                if (sum >= observed) qualifying++;
            }
            return (double)qualifying / total;
        }
    }
}
