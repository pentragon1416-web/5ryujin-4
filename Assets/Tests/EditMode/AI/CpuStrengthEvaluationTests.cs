using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Goryujin.GameCore;
using NUnit.Framework;

namespace Goryujin.AI.Tests
{
    public sealed class CpuStrengthEvaluationTests
    {
        private const string ModelPath = "Assets/Resources/AI/policy_value_model.json";

        [Test]
        public void HardFactory_OnlyChangesModelAndRolloutWhenSwitchingSides()
        {
            var model = PolicyValueModel.Load(ModelPath);
            var candidate = HardSearchAgentFactory.Create(model);
            var baseline = HardSearchAgentFactory.Create(null);
            Assert.That(candidate.Evaluator, Is.SameAs(model));
            Assert.That(candidate.RolloutDepth, Is.Zero);
            Assert.That(baseline.Evaluator, Is.Null);
            Assert.That(baseline.RolloutDepth, Is.EqualTo(10));
            foreach (var agent in new[] { candidate, baseline })
            {
                Assert.That(agent.IterationCount, Is.EqualTo(256));
                Assert.That(agent.CandidateLimit, Is.EqualTo(24));
                Assert.That(agent.RootVisitSamplingMoveCount, Is.Zero);
                Assert.That(agent.UseArrivalEvaluation, Is.True);
                Assert.That(agent.UseArrivalInterference, Is.True);
            }
        }

        [Test]
        public void OpeningSchedule_IsUniqueAndReproducibleWhenAddingPairs()
        {
            var suite = EvaluationOpeningGenerator.Generate(100);
            var extended = EvaluationOpeningGenerator.Generate(101);
            Assert.That(suite.Cases.Select(x => x.Opening.DuplicateKey).Distinct().Count(), Is.EqualTo(100));
            Assert.That(suite.Cases.Select(x => x.MatchSeed).Distinct().Count(), Is.EqualTo(100));
            for (int i = 0; i < 100; i++)
            {
                var item = suite.Cases[i];
                Assert.That(item.Opening.Moves.Count, Is.EqualTo(4));
                Assert.That(item.Opening.ExpectedCurrentPlayer, Is.False);
                Assert.That(item.Opening.StateSha256, Is.EqualTo(extended.Cases[i].Opening.StateSha256));
                Assert.That(item.MatchSeed, Is.EqualTo(extended.Cases[i].MatchSeed));
            }
        }

        [Test]
        public void Replay_SwapsSeatsWithoutChangingOpeningOrRandomSequence()
        {
            var item = EvaluationOpeningGenerator.Generate(1).Cases[0];
            var runner = new SelfPlayRunner();
            var a = new RandomAgent("a");
            var b = new RandomAgent("b");
            var first = runner.RunMatch(a, b, item.MatchSeed, item.Opening);
            var second = runner.RunMatch(b, a, item.MatchSeed, item.Opening);
            Assert.That(first.IsValid && second.IsValid, Is.True);
            Assert.That(first.Player1AgentId, Is.EqualTo(second.Player2AgentId));
            Assert.That(first.Moves.Take(4).Select(m => m.Move), Is.EqualTo(item.Opening.Moves));
            Assert.That(first.Moves.Select(m => m.Move), Is.EqualTo(second.Moves.Select(m => m.Move)));
            var replay = new GameState();
            var rules = new GameRules();
            foreach (var move in first.Moves)
            {
                Assert.That(move.Player, Is.EqualTo(replay.CurrentPlayer));
                Assert.That(rules.TryApplyMove(replay, move.Move, out _), Is.True);
            }
            Assert.That(replay.Status, Is.EqualTo(first.Status));
        }

        [Test]
        public void Run_RejectsInvalidCountsMissingModelAndCancellation()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => CpuStrengthEvaluator.Run(ModelPath, 198));
            Assert.Throws<ArgumentOutOfRangeException>(() => CpuStrengthEvaluator.Run(ModelPath, 201));
            Assert.Throws<FileNotFoundException>(() => CpuStrengthEvaluator.Run(ModelPath + ".missing"));
            var token = new CancellationToken(true);
            Assert.Throws<OperationCanceledException>(() => CpuStrengthEvaluator.Run(ModelPath, cancellation: token));
            Assert.Throws<OperationCanceledException>(() => new SelfPlayRunner().RunMatch(
                new RandomAgent(), new RandomAgent(), 0, null, token));
        }

        [Test]
        public void Report_UsesWholePairsAndRejectsIncompleteResults()
        {
            var summary = BuildSummary(50, 25);
            string text = CpuStrengthReport.Format(summary);
            Assert.That(text, Does.Contain("125勝 75敗"));
            Assert.That(text, Does.Contain("62.5%"));
            Assert.That(text, Does.Contain("先手勝率　75.0%"));
            Assert.That(text, Does.Contain("後手勝率　50.0%"));
            Assert.That(text, Does.Contain("95%信頼区間"));
            Assert.That(CpuStrengthReport.Format(summary), Is.EqualTo(text));
            Assert.Throws<InvalidDataException>(() => CpuStrengthReport.Format(BuildSummary(50, 25, true)));
            var split = CpuStrengthReport.Format(BuildSummary(0, 100));
            Assert.That(split, Does.Contain("判断できません"));
            Assert.That(split, Does.Not.Contain("50.0% ～ 50.0%"));
            Assert.That(CpuStrengthReport.Format(BuildSummary(100, 0)), Does.Contain("モデルありの方が強い"));
            Assert.That(CpuStrengthReport.Format(BuildSummary(0, 0)), Does.Contain("従来MCTSの方が強い"));
        }

        [Test]
        public void Report_OnlyCreatesNewFilesOutsideModelDirectory()
        {
            string root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            var summary = BuildSummary(40, 20);
            string text = CpuStrengthReport.Format(summary);
            string first = CpuStrengthReport.SaveNew(root, summary, text);
            string second = CpuStrengthReport.SaveNew(root, summary, text);
            try
            {
                Assert.That(first, Is.Not.EqualTo(second));
                Assert.That(Path.GetDirectoryName(first), Is.EqualTo(Path.Combine(root, "TestResults", "CpuStrength")));
                Assert.That(File.ReadAllText(first), Is.EqualTo(File.ReadAllText(second)));
                Assert.That(File.ReadAllText(first), Does.Contain("pair-99"));
            }
            finally
            {
                File.Delete(first);
                File.Delete(second);
                Directory.Delete(Path.GetDirectoryName(first));
                Directory.Delete(Path.Combine(root, "TestResults"));
                Directory.Delete(root);
            }
        }

        [Test]
        public void HardAdoption_UsesRuntimeSearchForBothSeatsFromTheFirstMove()
        {
            var model = PolicyValueModel.Load(ModelPath);
            var settings = ModelEvaluationSettings.ForHardAdoption(2, 4226900, 1, 0.55d);
            var runner = new ModelEvaluationRunner(new SelfPlayRunner(moveLimit: 1));
            var result = runner.Evaluate(model, model, settings);
            Assert.That(result.Series.GameCount, Is.EqualTo(2));
            Assert.That(result.IsAccepted, Is.False, "1手で打ち切った結果は採用できません。");

            for (int i = 0; i < 2; i++)
            {
                var match = result.Series.Matches[i];
                Assert.That(match.Player1AgentId, Is.EqualTo(i == 0
                    ? ModelEvaluationRunner.CandidateAgentId : ModelEvaluationRunner.IncumbentAgentId));
                Assert.That(match.Player2AgentId, Is.EqualTo(i == 0
                    ? ModelEvaluationRunner.IncumbentAgentId : ModelEvaluationRunner.CandidateAgentId));

                var runtime = HardSearchAgentFactory.Create(model);
                var state = new GameState();
                var rules = new GameRules();
                var legal = rules.GetLegalMoves(state);
                var move = runtime.SelectMove(state, legal, rules, new DeterministicRandom(settings.FirstSeed + i));
                var played = match.Moves.Single();
                var expected = runtime.LastSearchStatistics.Moves;
                Assert.That(played.Move, Is.EqualTo(move));
                Assert.That(played.Search.TotalVisits, Is.EqualTo(256));
                Assert.That(played.Search.Policy.Count(x => x.Visits > 0), Is.EqualTo(24));
                Assert.That(played.Search.Policy.Select(x => x.Move), Is.EqualTo(expected.Select(x => x.Move)));
                Assert.That(played.Search.Policy.Select(x => x.Visits), Is.EqualTo(expected.Select(x => x.Visits)));
                Assert.That(played.Search.Policy.Select(x => x.MeanValue), Is.EqualTo(expected.Select(x => x.MeanValue)));
            }
        }

        [Test]
        public void HardAdoption_RequiresBothModelsAndDoesNotEnableOpeningSampling()
        {
            var model = PolicyValueModel.Load(ModelPath);
            var settings = ModelEvaluationSettings.ForHardAdoption(40, 42, 1, 0.55d);
            var runner = new ModelEvaluationRunner(new SelfPlayRunner(moveLimit: 1));
            Assert.Throws<ArgumentNullException>(() => runner.Evaluate(null, model, settings));
            Assert.Throws<ArgumentNullException>(() => runner.Evaluate(model, null, settings));
            var agent = HardSearchAgentFactory.CreateForAdoption(model, ModelEvaluationRunner.CandidateAgentId);
            Assert.That(agent.IterationCount, Is.EqualTo(settings.IterationCount));
            Assert.That(agent.CandidateLimit, Is.EqualTo(settings.CandidateLimit));
            Assert.That(agent.RolloutDepth, Is.EqualTo(settings.RolloutDepth));
            Assert.That(agent.AllowVoluntaryPass, Is.True);
            Assert.That(agent.RootVisitSamplingMoveCount, Is.Zero);
            Assert.That(agent.UseArrivalEvaluation && agent.UseArrivalInterference, Is.True);
            Assert.That(agent.Evaluator, Is.SameAs(model));
        }

        private static PairedEvaluationSummary BuildSummary(int sweeps, int splits, bool incomplete = false)
        {
            var ids = Enumerable.Range(0, 100).Select(i => "pair-" + i).ToArray();
            var games = new List<PairedEvaluationGameObservation>();
            for (int i = 0; i < ids.Length; i++)
            {
                foreach (bool second in new[] { false, true })
                {
                    if (incomplete && i == 99 && second) continue;
                    bool won = i < sweeps || (!second && i < sweeps + splits);
                    games.Add(new PairedEvaluationGameObservation(ids[i], ids[i] + second,
                        second ? PairedEvaluationSeat.CandidatePlayer2 : PairedEvaluationSeat.CandidatePlayer1,
                        won ? PairedEvaluationOutcome.CandidateWin : PairedEvaluationOutcome.IncumbentWin,
                        true, true, string.Empty));
                }
            }
            var identity = new PairedEvaluationDatasetIdentity(
                "test", "model", "hash", "mcts", "none", "suite", "hash", "seed", "HARD", "hash");
            return PairedEvaluationStatistics.BuildSummary(
                new PairedEvaluationDataset(identity, ids, games, Enumerable.Range(1, 100)));
        }
    }
}
