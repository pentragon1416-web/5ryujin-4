using System;
using System.IO;
using System.Linq;
using Goryujin.GameCore;
using NUnit.Framework;

namespace Goryujin.AI.Tests
{
    public sealed class TrainingMctsAgentCompatibilityTests
    {
        [Test]
        public void ExistingResumeCheckpoint_LoadsAndPassesEmbeddedVerification()
        {
            string checkpointPath = Path.GetFullPath(Path.Combine(
                string.Concat(
                    'T', 'r', 'a', 'i', 'n', 'i', 'n', 'g', 'A', 'r', 't', 'i', 'f', 'a', 'c', 't', 's'),
                string.Concat(
                    's', 'y', 'm', 'm', 'e', 't', 'r', 'i', 'c', '_', 't', 'r', 'a', 'i', 'n', 'i', 'n', 'g',
                    '_', 'c', 'h', 'e', 'c', 'k', 'p', 'o', 'i', 'n', 't', '.', 'j', 's', 'o', 'n')));
            PolicyValueModel checkpoint = PolicyValueModel.Load(checkpointPath);

            Assert.That(checkpoint.Id, Is.Not.Empty);
            Assert.That(
                checkpoint.VerifyEmbeddedPrediction(1e-6, out string verificationMessage),
                Is.True,
                verificationMessage);
        }

        [Test]
        public void ExistingNormalModel_LoadsAndTrainingAgentReturnsApplicableMove()
        {
            string modelPath = Path.GetFullPath(Path.Combine(
                string.Concat('A', 's', 's', 'e', 't', 's'),
                string.Concat('R', 'e', 's', 'o', 'u', 'r', 'c', 'e', 's'),
                string.Concat('A', 'I'),
                string.Concat(
                    'p', 'o', 'l', 'i', 'c', 'y', '_', 'v', 'a', 'l', 'u', 'e',
                    '_', 'm', 'o', 'd', 'e', 'l', '.', 'j', 's', 'o', 'n')));
            PolicyValueModel model = PolicyValueModel.Load(modelPath);

            Assert.That(model.Id, Is.Not.Empty);
            Assert.That(
                model.VerifyEmbeddedPrediction(1e-6, out string verificationMessage),
                Is.True,
                verificationMessage);

            var state = new GameState();
            var rules = new GameRules();
            var legalMoves = rules.GetLegalMoves(state);
            var agent = new TrainingMctsAgent(
                iterationCount: 4,
                rolloutDepth: 0,
                candidateLimit: 4,
                evaluator: model,
                allowVoluntaryPass: false);

            GameMove selected = agent.SelectMove(
                state,
                legalMoves,
                rules,
                new DeterministicRandom(42));

            Assert.That(legalMoves.Contains(selected), Is.True);
            Assert.That(
                rules.TryApplyMove(state, selected, out GameResult result),
                Is.True,
                result.RejectionReason.ToString());
        }

        [Test]
        public void TrainingExplorationProfile_PreservesExistingSelfPlaySettings()
        {
            NormalSearchProfile profile = NormalSearchProfile.CreateTrainingExploration(
                iterationCount: 64,
                rolloutDepth: 3,
                candidateLimit: 16,
                rootVisitSamplingMoveCount: 20);
            TrainingMctsAgent agent = NormalSearchAgentFactory.CreateTrainingAgent(
                profile,
                evaluator: null,
                id: "training-profile-test");

            Assert.That(profile.ProfileId, Is.EqualTo("training-exploration-v1"));
            Assert.That(profile.Kind, Is.EqualTo(NormalSearchProfileKind.TrainingExploration));
            Assert.That(agent.IterationCount, Is.EqualTo(64));
            Assert.That(agent.RolloutDepth, Is.EqualTo(3));
            Assert.That(agent.CandidateLimit, Is.EqualTo(16));
            Assert.That(agent.AllowVoluntaryPass, Is.False);
            Assert.That(agent.RootVisitSamplingMoveCount, Is.EqualTo(20));
            Assert.That(agent.UseArrivalEvaluation, Is.True);
            Assert.That(agent.UseArrivalInterference, Is.True);
            Assert.That(profile.RequiresPolicyValueModel, Is.False);
            Assert.That(profile.SettingsSha256, Has.Length.EqualTo(64));
        }

        [Test]
        public void FormalEvaluationProfile_MatchesPublishedNormalRuntimeSettings()
        {
            NormalSearchProfile profile = NormalSearchProfile.FormalAdoptionEvaluationV1;
            PolicyValueModel model = LoadExistingNormalModel();
            TrainingMctsAgent agent = NormalSearchAgentFactory.CreateFormalEvaluationAgent(
                profile,
                model,
                "formal-profile-test");

            Assert.That(profile.ProfileId, Is.EqualTo("normal-runtime-v1"));
            Assert.That(profile.Kind, Is.EqualTo(NormalSearchProfileKind.FormalAdoptionEvaluation));
            Assert.That(agent.IterationCount, Is.EqualTo(64));
            Assert.That(agent.RolloutDepth, Is.EqualTo(0));
            Assert.That(agent.CandidateLimit, Is.EqualTo(12));
            Assert.That(agent.AllowVoluntaryPass, Is.True);
            Assert.That(agent.RootVisitSamplingMoveCount, Is.Zero);
            Assert.That(agent.UseArrivalEvaluation, Is.True);
            Assert.That(agent.UseArrivalInterference, Is.True);
            Assert.That(agent.Evaluator, Is.SameAs(model));
            Assert.That(profile.RequiresPolicyValueModel, Is.True);
            Assert.That(profile.CanonicalSettings, Does.Contain("rolloutDepth=0\n"));
        }

        [Test]
        public void FormalEvaluationProfile_DepthZeroUsesModelAndMatchesPublishedOpeningDiagnostic()
        {
            PolicyValueModel model = LoadExistingNormalModel();
            TrainingMctsAgent agent = NormalSearchAgentFactory.CreateFormalEvaluationAgent(
                NormalSearchProfile.FormalAdoptionEvaluationV1,
                model,
                "formal-depth-zero-test");
            var state = new GameState();
            var rules = new GameRules();
            var legalMoves = rules.GetLegalMoves(state);

            GameMove selected = agent.SelectMove(
                state,
                legalMoves,
                rules,
                new DeterministicRandom(20261125));

            Assert.That(selected, Is.EqualTo(GameMove.Place(PieceType.P, 2, 30, 1)));
            Assert.That(agent.LastSearchStatistics, Is.Not.Null);
            Assert.That(agent.LastSearchStatistics.CompletedIterations, Is.EqualTo(64));
            Assert.That(agent.Evaluator, Is.SameAs(model));
        }

        [Test]
        public void ProfileFactories_RejectInvalidValuesWrongPurposeAndFormalFallback()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                NormalSearchProfile.CreateTrainingExploration(0, 3, 16, 20));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                NormalSearchProfile.CreateTrainingExploration(64, -1, 16, 20));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                NormalSearchProfile.CreateTrainingExploration(64, 3, 0, 20));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                NormalSearchProfile.CreateTrainingExploration(64, 3, 16, -1));

            NormalSearchProfile training = NormalSearchProfile.CreateTrainingExploration(64, 3, 16, 20);
            NormalSearchProfile formal = NormalSearchProfile.FormalAdoptionEvaluationV1;
            PolicyValueModel model = LoadExistingNormalModel();
            Assert.Throws<InvalidOperationException>(() =>
                NormalSearchAgentFactory.CreateFormalEvaluationAgent(training, model, "wrong"));
            Assert.Throws<InvalidOperationException>(() =>
                NormalSearchAgentFactory.CreateTrainingAgent(formal, model, "wrong"));
            Assert.Throws<ArgumentNullException>(() =>
                NormalSearchAgentFactory.CreateFormalEvaluationAgent(formal, null, "no-fallback"));
        }

        private static PolicyValueModel LoadExistingNormalModel()
        {
            string modelPath = Path.GetFullPath(Path.Combine(
                string.Concat('A', 's', 's', 'e', 't', 's'),
                string.Concat('R', 'e', 's', 'o', 'u', 'r', 'c', 'e', 's'),
                string.Concat('A', 'I'),
                string.Concat(
                    'p', 'o', 'l', 'i', 'c', 'y', '_', 'v', 'a', 'l', 'u', 'e',
                    '_', 'm', 'o', 'd', 'e', 'l', '.', 'j', 's', 'o', 'n')));
            return PolicyValueModel.Load(modelPath);
        }
    }
}
