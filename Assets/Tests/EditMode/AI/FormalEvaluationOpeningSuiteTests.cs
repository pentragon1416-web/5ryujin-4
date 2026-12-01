using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Goryujin.AI;
using Goryujin.GameCore;
using NUnit.Framework;

namespace Goryujin.AI.Tests
{
    public sealed class FormalEvaluationOpeningSuiteTests
    {
        private const string PreliminaryFileSha256 =
            "98296A858C62BD0966E0E2152C30B5D12C52D50CB8BC0D25D35BDF20A14E02CD";
        private const string ConfirmationFileSha256 =
            "03F84E5F0A6939C8A8CB5A6F4D3B8EF731E0E54FCB12A430B5794BAC5389923D";
        private const string PreliminarySuiteSha256 =
            "A9531CA71F32E2AE2E4C8B9331A5F518E896A3D5EA756981BE61C78BEF33D5D1";
        private const string ConfirmationSuiteSha256 =
            "6D5F1B4856A705ED65EBFC6675C48514680922FAFED81B571C96D39CB36368D0";

        private FormalEvaluationOpeningSuiteArtifact preliminary;
        private FormalEvaluationOpeningSuiteArtifact confirmation;
        private string preliminaryPath;
        private string confirmationPath;

        [OneTimeSetUp]
        public void LoadFixedSuites()
        {
            string root = Path.GetFullPath(Path.Combine(UnityEngine.Application.dataPath, ".."));
            string directory = Path.Combine(root, "EvaluationSuites", "Normal", "Stage5B2_20261126");
            preliminaryPath = Path.Combine(directory, "preliminary", "opening_suite.json");
            confirmationPath = Path.Combine(directory, "confirmation", "opening_suite.json");
            preliminary = FormalEvaluationOpeningSuiteStorage.LoadAndVerify(preliminaryPath);
            confirmation = FormalEvaluationOpeningSuiteStorage.LoadAndVerify(confirmationPath);
        }

        [Test]
        public void FixedFiles_HaveApprovedFileAndSuiteHashes()
        {
            Assert.That(
                FormalEvaluationOpeningSuiteStorage.ComputeFileSha256(preliminaryPath),
                Is.EqualTo(PreliminaryFileSha256));
            Assert.That(
                FormalEvaluationOpeningSuiteStorage.ComputeFileSha256(confirmationPath),
                Is.EqualTo(ConfirmationFileSha256));
            Assert.That(preliminary.SuiteSha256, Is.EqualTo(PreliminarySuiteSha256));
            Assert.That(confirmation.SuiteSha256, Is.EqualTo(ConfirmationSuiteSha256));
        }

        [Test]
        public void FixedGeneration_ReproducesApprovedSuitesExactly()
        {
            FormalEvaluationOpeningSuiteBundle regenerated =
                FormalEvaluationOpeningSuiteGenerator.GenerateBundle();
            Assert.That(regenerated.Preliminary.Suite.SuiteSha256, Is.EqualTo(PreliminarySuiteSha256));
            Assert.That(regenerated.Confirmation.Suite.SuiteSha256, Is.EqualTo(ConfirmationSuiteSha256));
            Assert.That(
                FormalEvaluationOpeningSuiteStorage.Serialize(regenerated.Preliminary.Suite),
                Is.EqualTo(File.ReadAllText(preliminaryPath)));
            Assert.That(
                FormalEvaluationOpeningSuiteStorage.Serialize(regenerated.Confirmation.Suite),
                Is.EqualTo(File.ReadAllText(confirmationPath)));
        }

        [Test]
        public void Bundle_Has20PreliminaryAnd100IndependentConfirmationOpenings()
        {
            FormalEvaluationOpeningSuiteValidator.ValidateBundle(preliminary, confirmation);
            Assert.That(preliminary.Openings, Has.Count.EqualTo(20));
            Assert.That(confirmation.Openings, Has.Count.EqualTo(100));
            Assert.That(
                preliminary.Openings.Select(item => item.Opening.DuplicateKey)
                    .Intersect(confirmation.Openings.Select(item => item.Opening.DuplicateKey)),
                Is.Empty);
            Assert.That(
                preliminary.Openings.Select(item => item.MatchSeed)
                    .Intersect(confirmation.Openings.Select(item => item.MatchSeed)),
                Is.Empty);
        }

        [Test]
        public void PlyAndSideToMoveDistributions_AreFixedAndBalanced()
        {
            for (int ply = 8; ply <= 17; ply++)
            {
                Assert.That(preliminary.Openings.Count(item => item.Features.PlyCount == ply), Is.EqualTo(2));
                Assert.That(confirmation.Openings.Count(item => item.Features.PlyCount == ply), Is.EqualTo(10));
                Assert.That(confirmation.Openings.Take(50).Count(item => item.Features.PlyCount == ply), Is.EqualTo(5));
            }
            Assert.That(preliminary.Openings.Count(item => item.Opening.ExpectedCurrentPlayer), Is.EqualTo(10));
            Assert.That(confirmation.Openings.Count(item => item.Opening.ExpectedCurrentPlayer), Is.EqualTo(50));
        }

        [Test]
        public void AllOpenings_ReplayAsNonTerminalNoPassNoTouchdownStates()
        {
            var rules = new GameRules();
            foreach (FormalEvaluationOpeningRecord record in preliminary.Openings.Concat(confirmation.Openings))
            {
                GameState state = record.Opening.Replay(rules);
                Assert.That(state.IsFinished, Is.False, record.Opening.OpeningId);
                Assert.That(state.ConsecutivePasses, Is.Zero, record.Opening.OpeningId);
                Assert.That(state.Player1ReachY, Is.Zero, record.Opening.OpeningId);
                Assert.That(state.Player2ReachY, Is.EqualTo(GameState.BoardHeight - 1), record.Opening.OpeningId);
                Assert.That(record.Opening.Moves, Has.None.Matches<GameMove>(move =>
                    move.IsPass || move.PieceType == PieceType.td));
                Assert.That(state.OccupiedCellCount, Is.EqualTo(record.Features.PlyCount * 5));
            }
        }

        [Test]
        public void AllOpenings_HaveUniqueCompleteStateAndEvaluationSeeds()
        {
            List<FormalEvaluationOpeningRecord> all = preliminary.Openings.Concat(confirmation.Openings).ToList();
            Assert.That(all.Select(item => item.Opening.StateSha256).Distinct().Count(), Is.EqualTo(120));
            Assert.That(all.Select(item => item.Opening.DuplicateKey).Distinct().Count(), Is.EqualTo(120));
            Assert.That(all.Select(item => item.GenerationSeed).Distinct().Count(), Is.EqualTo(120));
            Assert.That(all.Select(item => item.MatchSeed).Distinct().Count(), Is.EqualTo(120));
        }

        [Test]
        public void StoredJson_RoundTripsByteForByte()
        {
            Assert.That(
                FormalEvaluationOpeningSuiteStorage.Serialize(preliminary),
                Is.EqualTo(File.ReadAllText(preliminaryPath)));
            Assert.That(
                FormalEvaluationOpeningSuiteStorage.Serialize(confirmation),
                Is.EqualTo(File.ReadAllText(confirmationPath)));
        }

        [Test]
        public void StoredJson_RejectsTamperedOpeningHash()
        {
            string original = File.ReadAllText(preliminaryPath);
            string tampered = original.Replace(
                preliminary.Openings[0].Opening.StateSha256,
                new string('0', 64));
            Assert.That(tampered, Is.Not.EqualTo(original));
            Assert.Throws<FormatException>(() =>
                FormalEvaluationOpeningSuiteStorage.Deserialize(tampered));
        }

        [Test]
        public void PairedSuite_RejectsDuplicateOpeningAndMatchSeed()
        {
            FormalEvaluationOpeningRecord record = preliminary.Openings[0];
            var item = new PairedEvaluationOpeningCase(record.Opening, record.MatchSeed);
            Assert.Throws<InvalidOperationException>(() =>
                new PairedEvaluationOpeningSuite(
                    "duplicate-test",
                    PairedEvaluationSuitePurpose.Preliminary,
                    1,
                    new[] { item, item }));
        }

        [Test]
        public void DiversityClasses_CoverCentralBothFlanksAndBothRouteTypes()
        {
            foreach (FormalEvaluationOpeningSuiteArtifact suite in new[] { preliminary, confirmation })
            {
                CollectionAssert.IsSupersetOf(
                    suite.Openings.Select(item => item.Features.LaneClass).Distinct().ToArray(),
                    new[] { "left-flank", "central", "right-flank" });
                CollectionAssert.IsSupersetOf(
                    suite.Openings.Select(item => item.Features.RouteClass).Distinct().ToArray(),
                    new[] { "converging", "separated" });
                Assert.That(suite.Openings.Select(item => item.Features.DistinctOrientations).Min(), Is.GreaterThan(1));
            }
        }

        [Test]
        public void FormalSuites_AreModelIndependentAndNotEvaluationResults()
        {
            Assert.That(preliminary.SelectionPolicy, Does.Contain("No model"));
            Assert.That(preliminary.SelectionPolicy, Does.Contain("game result"));
            Assert.That(confirmation.SelectionPolicy, Is.EqualTo(preliminary.SelectionPolicy));
            Assert.That(preliminary.GeneratorVersion, Is.EqualTo("model-independent-stratified-v2-formal"));
        }
    }
}
