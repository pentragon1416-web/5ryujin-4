using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using NUnit.Framework;
using UnityEngine;
using Goryujin.GameCore;

namespace Goryujin.AI.Tests
{
    [TestFixture]
    public sealed class PairedEvaluationTests
    {
        private string modelPath;
        private string modelId;
        private string modelSha256;
        private PairedEvaluationModel candidate;
        private PairedEvaluationModel incumbent;

        [OneTimeSetUp]
        public void LoadVerifiedModels()
        {
            modelPath = Path.GetFullPath(Path.Combine(
                Application.dataPath,
                "Resources",
                "AI",
                "policy_value_model.json"));
            modelId = PolicyValueModel.Load(modelPath).Id;
            modelSha256 = ComputeSha256(modelPath);
            candidate = PairedEvaluationModel.LoadVerified(modelPath, modelId, modelSha256);
            incumbent = PairedEvaluationModel.LoadVerified(modelPath, modelId, modelSha256);
        }

        [Test]
        public void ModelBinding_RequiresExactIdAndShaWithoutFallback()
        {
            PairedEvaluationModel verified =
                PairedEvaluationModel.LoadVerified(modelPath, modelId, modelSha256);

            Assert.That(verified.ModelId, Is.EqualTo(modelId));
            Assert.That(verified.FileSha256, Is.EqualTo(modelSha256));
            Assert.Throws<InvalidDataException>(() =>
                PairedEvaluationModel.LoadVerified(modelPath, "wrong-model", modelSha256));
            Assert.Throws<InvalidDataException>(() =>
                PairedEvaluationModel.LoadVerified(modelPath, modelId, new string('0', 64)));
        }

        [Test]
        public void Opening_ReplaysLegalMovesAndPreservesCompleteStateHashes()
        {
            PairedEvaluationOpening opening = CreateOpening("opening-legal", 8, 0);
            GameState replayed = opening.Replay();

            Assert.That(replayed.MoveCount, Is.EqualTo(8));
            Assert.That(replayed.CurrentPlayer, Is.EqualTo(opening.ExpectedCurrentPlayer));
            Assert.That(replayed.IsFinished, Is.False);
            Assert.That(opening.StateSha256, Has.Length.EqualTo(64));
            Assert.That(opening.LegalMovesSha256, Has.Length.EqualTo(64));
            Assert.That(opening.OpeningSha256, Has.Length.EqualTo(64));
        }

        [Test]
        public void Opening_RejectsPassTouchdownWrongTurnAndIllegalMove()
        {
            Assert.Throws<ArgumentException>(() => new PairedEvaluationOpening(
                "pass",
                new[] { GameMove.Pass() },
                expectedCurrentPlayer: true));
            Assert.Throws<ArgumentException>(() => new PairedEvaluationOpening(
                "touchdown",
                new[] { GameMove.Place(PieceType.td, 0, 0, 0) },
                expectedCurrentPlayer: true));

            PairedEvaluationOpening valid = CreateOpening("valid", 8, 0);
            Assert.Throws<InvalidOperationException>(() => new PairedEvaluationOpening(
                "wrong-turn",
                valid.Moves,
                expectedCurrentPlayer: !valid.ExpectedCurrentPlayer));
            Assert.Throws<InvalidOperationException>(() => new PairedEvaluationOpening(
                "illegal",
                new[] { GameMove.Place(PieceType.F, 0, 0, 0) },
                expectedCurrentPlayer: true));
        }

        [Test]
        public void Suite_RejectsDuplicateStateAndDuplicateSeed()
        {
            PairedEvaluationOpening first = CreateOpening("first", 8, 0);
            var sameState = new PairedEvaluationOpening(
                "same-state",
                first.Moves,
                first.ExpectedCurrentPlayer);
            PairedEvaluationOpening other = CreateDistinctOpening("other", first, 8);

            Assert.Throws<InvalidOperationException>(() => new PairedEvaluationOpeningSuite(
                "duplicate-state-suite",
                PairedEvaluationSuitePurpose.Preliminary,
                100,
                new[]
                {
                    new PairedEvaluationOpeningCase(first, 1001),
                    new PairedEvaluationOpeningCase(sameState, 1002),
                }));
            Assert.Throws<InvalidOperationException>(() => new PairedEvaluationOpeningSuite(
                "duplicate-seed-suite",
                PairedEvaluationSuitePurpose.Preliminary,
                100,
                new[]
                {
                    new PairedEvaluationOpeningCase(first, 1001),
                    new PairedEvaluationOpeningCase(other, 1001),
                }));
        }

        [Test]
        public void PairSpecifications_SwapOnlyModelsAndKeepOpeningSeedProfileAndRules()
        {
            PairedEvaluationDefinition definition = CreateDefinition(
                PairedEvaluationStage.Preliminary,
                PairedEvaluationSuitePurpose.Preliminary,
                1);
            PairedEvaluationPairSpecification pair = definition.CreatePairSpecifications()[0];
            PairedEvaluationGameSpecification a = pair.CandidateFirstGame;
            PairedEvaluationGameSpecification b = pair.CandidateSecondGame;

            Assert.That(a.Seat, Is.EqualTo(PairedEvaluationSeat.CandidatePlayer1));
            Assert.That(b.Seat, Is.EqualTo(PairedEvaluationSeat.CandidatePlayer2));
            Assert.That(a.Player1Model, Is.SameAs(candidate));
            Assert.That(a.Player2Model, Is.SameAs(incumbent));
            Assert.That(b.Player1Model, Is.SameAs(incumbent));
            Assert.That(b.Player2Model, Is.SameAs(candidate));
            Assert.That(a.Opening.StateSha256, Is.EqualTo(b.Opening.StateSha256));
            Assert.That(a.MatchSeed, Is.EqualTo(b.MatchSeed));
            Assert.That(a.SearchProfile.ProfileId, Is.EqualTo("normal-runtime-v1"));
            Assert.That(a.SearchProfile.SettingsSha256, Is.EqualTo(b.SearchProfile.SettingsSha256));
            Assert.That(a.SearchProfile.IterationCount, Is.EqualTo(64));
            Assert.That(a.SearchProfile.RolloutDepth, Is.Zero);
            Assert.That(a.SearchProfile.CandidateLimit, Is.EqualTo(12));
            Assert.That(a.SearchProfile.AllowVoluntaryPass, Is.True);
            Assert.That(a.SearchProfile.RootVisitSamplingMoveCount, Is.Zero);
            Assert.That(GameState.RulesVersion, Is.EqualTo("goryujin-rules-v1"));
        }

        [Test]
        public void FormalExecutor_OneMoveDiagnosticUses64IterationsAndIsReproducible()
        {
            PairedEvaluationDefinition definition = CreateDefinition(
                PairedEvaluationStage.Preliminary,
                PairedEvaluationSuitePurpose.Preliminary,
                1);
            PairedEvaluationPairSpecification pair = definition.CreatePairSpecifications()[0];
            var executor = new FormalPairedEvaluationGameExecutor(moveLimit: 1);

            PairedEvaluationGameRecord first = executor.Execute(pair.CandidateFirstGame);
            PairedEvaluationGameRecord swapped = executor.Execute(pair.CandidateSecondGame);
            PairedEvaluationMoveRecord firstMove = first.Moves.Last();
            PairedEvaluationMoveRecord swappedMove = swapped.Moves.Last();

            Assert.That(first.Moves.Count, Is.EqualTo(first.Specification.Opening.Moves.Count + 1));
            Assert.That(swapped.Moves.Count, Is.EqualTo(swapped.Specification.Opening.Moves.Count + 1));
            Assert.That(firstMove.IsOpeningMove, Is.False);
            Assert.That(swappedMove.IsOpeningMove, Is.False);
            Assert.That(firstMove.CompletedSearchIterations, Is.EqualTo(64));
            Assert.That(swappedMove.CompletedSearchIterations, Is.EqualTo(64));
            Assert.That(swappedMove.Move, Is.EqualTo(firstMove.Move));
            Assert.That(first.FallbackDetected, Is.False);
            Assert.That(swapped.FallbackDetected, Is.False);
            Assert.That(first.ModelLoadFailureDetected, Is.False);
            Assert.That(swapped.ModelLoadFailureDetected, Is.False);
            Assert.That(first.AbnormalTerminationDetected, Is.True,
                "1手診断は完全対局ではないため手数上限終了として記録します。");
        }

        [Test]
        public void StagePurpose_PreventsPreliminaryAndConfirmationSuiteMixing()
        {
            PairedEvaluationOpening opening = CreateOpening("purpose", 8, 0);
            var preliminary = CreateSuite(
                "preliminary-suite",
                PairedEvaluationSuitePurpose.Preliminary,
                new[] { opening });
            var confirmation = CreateSuite(
                "confirmation-suite",
                PairedEvaluationSuitePurpose.Confirmation,
                new[] { opening });

            Assert.Throws<InvalidOperationException>(() => new PairedEvaluationDefinition(
                "wrong-preliminary",
                PairedEvaluationStage.Preliminary,
                confirmation,
                candidate,
                incumbent,
                NormalSearchProfile.FormalAdoptionEvaluationV1));
            Assert.Throws<InvalidOperationException>(() => new PairedEvaluationDefinition(
                "wrong-confirmation",
                PairedEvaluationStage.ConfirmationIntermediate,
                preliminary,
                candidate,
                incumbent,
                NormalSearchProfile.FormalAdoptionEvaluationV1));

            var middle = new PairedEvaluationDefinition(
                "middle",
                PairedEvaluationStage.ConfirmationIntermediate,
                confirmation,
                candidate,
                incumbent,
                NormalSearchProfile.FormalAdoptionEvaluationV1);
            var final = new PairedEvaluationDefinition(
                "final",
                PairedEvaluationStage.ConfirmationFinal,
                confirmation,
                candidate,
                incumbent,
                NormalSearchProfile.FormalAdoptionEvaluationV1);
            Assert.That(middle.Suite.SuiteSha256, Is.EqualTo(final.Suite.SuiteSha256));
            Assert.That(preliminary.SuiteSha256, Is.Not.EqualTo(confirmation.SuiteSha256));
        }

        [Test]
        public void ConfirmationIntermediate_IsPrefixOfFinalWithSamePairIds()
        {
            PairedEvaluationDefinition final = CreateDefinition(
                PairedEvaluationStage.ConfirmationFinal,
                PairedEvaluationSuitePurpose.Confirmation,
                3);
            var middle = new PairedEvaluationDefinition(
                final.EvaluationId,
                PairedEvaluationStage.ConfirmationIntermediate,
                final.Suite,
                candidate,
                incumbent,
                NormalSearchProfile.FormalAdoptionEvaluationV1,
                pairCount: 2);

            IReadOnlyList<PairedEvaluationPairSpecification> middlePairs =
                middle.CreatePairSpecifications();
            IReadOnlyList<PairedEvaluationPairSpecification> finalPairs =
                final.CreatePairSpecifications();
            Assert.That(middlePairs.Count, Is.EqualTo(2));
            Assert.That(finalPairs.Count, Is.EqualTo(3));
            Assert.That(middlePairs.Select(x => x.PairId),
                Is.EqualTo(finalPairs.Take(2).Select(x => x.PairId)));
            for (int i = 0; i < middlePairs.Count; i++)
            {
                Assert.That(middlePairs[i].CandidateFirstGame.Opening.StateSha256,
                    Is.EqualTo(finalPairs[i].CandidateFirstGame.Opening.StateSha256));
                Assert.That(middlePairs[i].CandidateFirstGame.MatchSeed,
                    Is.EqualTo(finalPairs[i].CandidateFirstGame.MatchSeed));
            }
        }

        [Test]
        public void ParallelRunner_IsOrderedAndReproduciblePerPair()
        {
            PairedEvaluationDefinition definition = CreateDefinition(
                PairedEvaluationStage.Preliminary,
                PairedEvaluationSuitePurpose.Preliminary,
                3);
            var runner = new PairedEvaluationRunner();
            var executor = new DeterministicFakeExecutor();

            PairedEvaluationResult sequential = runner.Run(definition, executor, 1);
            PairedEvaluationResult parallel = runner.Run(definition, executor, 3);

            Assert.That(parallel.Pairs.Select(x => x.PairId),
                Is.EqualTo(sequential.Pairs.Select(x => x.PairId)));
            Assert.That(parallel.Pairs.Select(x => x.CandidateWins),
                Is.EqualTo(sequential.Pairs.Select(x => x.CandidateWins)));
            Assert.That(parallel.Pairs.Select(x => x.CandidateFirstGame.Specification.MatchSeed),
                Is.EqualTo(sequential.Pairs.Select(x => x.CandidateFirstGame.Specification.MatchSeed)));
            foreach (PairedEvaluationPairRecord pair in parallel.Pairs)
            {
                Assert.That(pair.CandidateFirstGame.Specification.MatchSeed,
                    Is.EqualTo(pair.CandidateSecondGame.Specification.MatchSeed));
                Assert.That(pair.CandidateFirstGame.Specification.Opening.StateSha256,
                    Is.EqualTo(pair.CandidateSecondGame.Specification.Opening.StateSha256));
            }
        }

        [Test]
        public void Aggregate_CountsTwoWinsSplitZeroWinsAndSeats()
        {
            PairedEvaluationResult result = new PairedEvaluationRunner().Run(
                CreateDefinition(
                    PairedEvaluationStage.Preliminary,
                    PairedEvaluationSuitePurpose.Preliminary,
                    3),
                new DeterministicFakeExecutor(),
                2);

            Assert.That(result.PairCount, Is.EqualTo(3));
            Assert.That(result.GameCount, Is.EqualTo(6));
            Assert.That(result.CandidateTwoWinPairs, Is.EqualTo(1));
            Assert.That(result.CandidateSplitPairs, Is.EqualTo(1));
            Assert.That(result.CandidateZeroWinPairs, Is.EqualTo(1));
            Assert.That(result.CandidatePlayer1Wins, Is.EqualTo(2));
            Assert.That(result.CandidatePlayer2Wins, Is.EqualTo(1));
            Assert.That(result.CandidateTotalScore, Is.EqualTo(3d));
            Assert.That(result.InvalidGameCount, Is.Zero);
        }

        [Test]
        public void PairRecord_RejectsResultFromDifferentScheduledGame()
        {
            PairedEvaluationDefinition definition = CreateDefinition(
                PairedEvaluationStage.Preliminary,
                PairedEvaluationSuitePurpose.Preliminary,
                2);
            IReadOnlyList<PairedEvaluationPairSpecification> pairs = definition.CreatePairSpecifications();
            var executor = new DeterministicFakeExecutor();
            PairedEvaluationGameRecord wrong = executor.Execute(pairs[1].CandidateFirstGame);
            PairedEvaluationGameRecord second = executor.Execute(pairs[0].CandidateSecondGame);

            Assert.Throws<InvalidOperationException>(() =>
                new PairedEvaluationPairRecord(pairs[0], wrong, second));
        }

        [Test]
        public void RecordWriter_SavesManifestGamesPairsSummaryAndRefusesOverwrite()
        {
            PairedEvaluationResult result = new PairedEvaluationRunner().Run(
                CreateDefinition(
                    PairedEvaluationStage.Preliminary,
                    PairedEvaluationSuitePurpose.Preliminary,
                    2),
                new DeterministicFakeExecutor(),
                2);
            string directory = Path.Combine(
                Path.GetTempPath(),
                "goryujin-stage5b-" + Guid.NewGuid().ToString("N"));
            try
            {
                PairedEvaluationRecordWriter.WriteNew(directory, result);

                string manifest = File.ReadAllText(Path.Combine(directory, "evaluation_manifest.json"));
                string games = File.ReadAllText(Path.Combine(directory, "evaluation_games.jsonl"));
                string pairs = File.ReadAllText(Path.Combine(directory, "pair_results.csv"));
                string summary = File.ReadAllText(Path.Combine(directory, "summary.json"));
                Assert.That(manifest, Does.Contain(modelSha256));
                Assert.That(manifest, Does.Contain("normal-runtime-v1"));
                Assert.That(games, Does.Contain("openingSha256"));
                Assert.That(games, Does.Contain("modelLoadFailure"));
                Assert.That(games.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries).Length,
                    Is.EqualTo(4));
                Assert.That(pairs, Does.Contain("candidatePlayer1Score"));
                Assert.That(summary, Does.Contain("candidateSplitPairs"));
                Assert.Throws<IOException>(() =>
                    PairedEvaluationRecordWriter.WriteNew(directory, result));
            }
            finally
            {
                if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
            }
        }

        [Test]
        public void FailureFlags_AreNotSilentlyExcludedFromAggregate()
        {
            PairedEvaluationDefinition definition = CreateDefinition(
                PairedEvaluationStage.Preliminary,
                PairedEvaluationSuitePurpose.Preliminary,
                1);
            PairedEvaluationResult result = new PairedEvaluationRunner().Run(
                definition,
                new FailureFakeExecutor(),
                1);

            Assert.That(result.GameCount, Is.EqualTo(2));
            Assert.That(result.InvalidGameCount, Is.EqualTo(2));
            Assert.That(result.Pairs[0].CandidateFirstGame.IllegalMoveDetected, Is.True);
            Assert.That(result.Pairs[0].CandidateSecondGame.ModelLoadFailureDetected, Is.True);
            Assert.That(result.Pairs[0].CandidateSecondGame.FallbackDetected, Is.True);
            Assert.That(result.Pairs[0].IsValid, Is.False);
        }

        private PairedEvaluationDefinition CreateDefinition(
            PairedEvaluationStage stage,
            PairedEvaluationSuitePurpose purpose,
            int openingCount)
        {
            var openings = new List<PairedEvaluationOpening>();
            int offset = 0;
            while (openings.Count < openingCount)
            {
                PairedEvaluationOpening opening = CreateOpening(
                    "opening-" + openings.Count,
                    8 + ((openings.Count & 1) * 2),
                    offset++);
                if (openings.All(x => x.DuplicateKey != opening.DuplicateKey)) openings.Add(opening);
                if (offset > 100) throw new InvalidOperationException("テスト用の異なる局面を生成できませんでした。");
            }
            PairedEvaluationOpeningSuite suite = CreateSuite("suite-" + purpose, purpose, openings);
            return new PairedEvaluationDefinition(
                "evaluation-test",
                stage,
                suite,
                candidate,
                incumbent,
                NormalSearchProfile.FormalAdoptionEvaluationV1);
        }

        private static PairedEvaluationOpeningSuite CreateSuite(
            string id,
            PairedEvaluationSuitePurpose purpose,
            IReadOnlyList<PairedEvaluationOpening> openings)
        {
            var cases = new List<PairedEvaluationOpeningCase>();
            for (int i = 0; i < openings.Count; i++)
                cases.Add(new PairedEvaluationOpeningCase(openings[i], 510000 + i));
            return new PairedEvaluationOpeningSuite(id, purpose, 500000, cases);
        }

        private static PairedEvaluationOpening CreateDistinctOpening(
            string id,
            PairedEvaluationOpening first,
            int plies)
        {
            for (int offset = 1; offset < 100; offset++)
            {
                PairedEvaluationOpening value = CreateOpening(id, plies, offset);
                if (value.DuplicateKey != first.DuplicateKey) return value;
            }
            throw new InvalidOperationException("異なるテスト局面を生成できませんでした。");
        }

        private static PairedEvaluationOpening CreateOpening(string id, int plies, int offset)
        {
            var rules = new GameRules();
            var state = new GameState();
            var moves = new List<GameMove>();
            for (int ply = 0; ply < plies; ply++)
            {
                List<GameMove> legal = rules.GetLegalMoves(state)
                    .Where(x => !x.IsPass && x.PieceType != PieceType.td)
                    .OrderBy(x => x.ToString(), StringComparer.Ordinal)
                    .ToList();
                if (legal.Count == 0) throw new InvalidOperationException("テスト開始手順を生成できません。 ");
                GameMove selected = legal[(offset + (ply * 17)) % legal.Count];
                Assert.That(rules.TryApplyMove(state, selected, out _), Is.True);
                Assert.That(state.IsFinished, Is.False);
                moves.Add(selected);
            }
            return new PairedEvaluationOpening(id, moves, state.CurrentPlayer, rules);
        }

        private static string ComputeSha256(string path)
        {
            using (var stream = File.OpenRead(path))
            using (SHA256 algorithm = SHA256.Create())
            {
                return BitConverter.ToString(algorithm.ComputeHash(stream)).Replace("-", string.Empty);
            }
        }

        private sealed class DeterministicFakeExecutor : IPairedEvaluationGameExecutor
        {
            public PairedEvaluationGameRecord Execute(PairedEvaluationGameSpecification specification)
            {
                int pairNumber = int.Parse(
                    specification.PairId.Substring(specification.PairId.Length - 4),
                    System.Globalization.CultureInfo.InvariantCulture);
                bool candidateWins = pairNumber == 1
                    || (pairNumber == 2 && specification.Seat == PairedEvaluationSeat.CandidatePlayer1);
                GameStatus status;
                if (specification.Seat == PairedEvaluationSeat.CandidatePlayer1)
                    status = candidateWins ? GameStatus.Player1Won : GameStatus.Player2Won;
                else
                    status = candidateWins ? GameStatus.Player2Won : GameStatus.Player1Won;

                return Complete(specification, status);
            }
        }

        private sealed class FailureFakeExecutor : IPairedEvaluationGameExecutor
        {
            public PairedEvaluationGameRecord Execute(PairedEvaluationGameSpecification specification)
            {
                bool first = specification.Seat == PairedEvaluationSeat.CandidatePlayer1;
                return new PairedEvaluationGameRecord(
                    specification,
                    OpeningRecords(specification),
                    GameStatus.InProgress,
                    first
                        ? PairedEvaluationTerminationReason.AgentReturnedIllegalMove
                        : PairedEvaluationTerminationReason.Exception,
                    specification.Opening.Moves.Count,
                    0d,
                    illegalMoveDetected: first,
                    searchFailureDetected: !first,
                    modelLoadFailureDetected: !first,
                    fallbackDetected: !first,
                    abnormalTerminationDetected: true,
                    failureMessage: "expected-test-failure");
            }
        }

        private static PairedEvaluationGameRecord Complete(
            PairedEvaluationGameSpecification specification,
            GameStatus status)
        {
            return new PairedEvaluationGameRecord(
                specification,
                OpeningRecords(specification),
                status,
                PairedEvaluationTerminationReason.Touchdown,
                specification.Opening.Moves.Count,
                0.01d);
        }

        private static IEnumerable<PairedEvaluationMoveRecord> OpeningRecords(
            PairedEvaluationGameSpecification specification)
        {
            bool player = false;
            for (int i = 0; i < specification.Opening.Moves.Count; i++)
            {
                yield return new PairedEvaluationMoveRecord(
                    i + 1,
                    player,
                    specification.Opening.Moves[i],
                    isOpeningMove: true,
                    completedSearchIterations: null);
                player = !player;
            }
        }
    }
}
