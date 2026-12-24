using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Collections.Generic;
using System;
using System.Text;
using Goryujin.GameCore;
using NUnit.Framework;

namespace Goryujin.AI.Tests
{
    public sealed class SelfPlayTests
    {
        [Test]
        public void RandomAgent_MatchUsesOnlyLegalMovesAndFinishes()
        {
            var runner = new SelfPlayRunner();
            SelfPlayMatchRecord record = runner.RunMatch(new RandomAgent(), new RandomAgent(), 12345);

            Assert.That(record.IsValid, Is.True, record.FailureMessage);
            Assert.That(record.Moves.Count, Is.GreaterThan(0));
            Assert.That(record.Moves.Count, Is.LessThanOrEqualTo(SelfPlayRunner.DefaultMoveLimit));
            AssertReplayMatchesRecord(record);
        }

        [Test]
        public void SameSeedAndAgents_ProduceIdenticalRecord()
        {
            var runner = new SelfPlayRunner();
            var random = new RandomAgent();

            SelfPlaySeriesResult first = new SelfPlaySeriesResult(new[]
            {
                runner.RunMatch(random, random, 987654),
            });
            SelfPlaySeriesResult second = new SelfPlaySeriesResult(new[]
            {
                runner.RunMatch(random, random, 987654),
            });

            Assert.That(Write(first), Is.EqualTo(Write(second)));
        }

        [Test]
        public void RandomSeries_ManyMatchesFinishWithoutInvalidMovesOrExceptions()
        {
            var runner = new SelfPlayRunner();
            SelfPlaySeriesResult result = runner.RunSeries(
                new RandomAgent("random-a"),
                new RandomAgent("random-b"),
                20,
                2000);

            Assert.That(result.GameCount, Is.EqualTo(20));
            Assert.That(result.CompletedCount, Is.EqualTo(20));
            Assert.That(result.FailureCount, Is.Zero);
            Assert.That(result.Matches.All(match => match.IsValid), Is.True);
            Assert.That(result.Matches.All(match => match.Moves.Count <= SelfPlayRunner.DefaultMoveLimit), Is.True);
            Assert.That(result.Player1Wins + result.Player2Wins, Is.EqualTo(20));
            Assert.That(
                result.GetTerminationCount(SelfPlayTerminationReason.Touchdown)
                + result.GetTerminationCount(SelfPlayTerminationReason.FourConsecutivePasses),
                Is.EqualTo(20));

            foreach (SelfPlayMatchRecord match in result.Matches)
            {
                AssertReplayMatchesRecord(match);
            }
        }

        [Test]
        public void GreedyAgent_SelectsApplicablePlacementInsteadOfInitialPass()
        {
            var state = new GameState();
            var rules = new GameRules();
            var agent = new GreedyAgent();

            GameMove selected = agent.SelectMove(
                state,
                rules.GetLegalMoves(state),
                rules,
                new DeterministicRandom(42));

            Assert.That(selected.IsPass, Is.False);
            Assert.That(rules.TryApplyMove(state, selected, out GameResult result), Is.True, result.RejectionReason.ToString());
        }

        [Test]
        public void MctsAgent_CompletesRequestedSearchAndReturnsLegalMove()
        {
            var state = new GameState();
            var rules = new GameRules();
            var agent = new MctsAgent(iterationCount: 12, rolloutDepth: 2, candidateLimit: 6);
            var legalMoves = rules.GetLegalMoves(state);

            GameMove selected = agent.SelectMove(
                state,
                legalMoves,
                rules,
                new DeterministicRandom(42));

            Assert.That(legalMoves.Contains(selected), Is.True);
            Assert.That(agent.LastSearchStatistics, Is.Not.Null);
            Assert.That(agent.LastSearchStatistics.CompletedIterations, Is.EqualTo(12));
            Assert.That(agent.LastSearchStatistics.Moves.Sum(move => move.Visits), Is.EqualTo(12));
            Assert.That(agent.TotalSearchCount, Is.EqualTo(1));
            Assert.That(agent.TotalCompletedIterations, Is.EqualTo(12));
        }

        [Test]
        public void MctsAgent_CanSuppressVoluntaryPassForTraining()
        {
            var state = new GameState();
            var rules = new GameRules();
            var agent = new MctsAgent(
                iterationCount: 8,
                rolloutDepth: 0,
                candidateLimit: 4,
                evaluator: new PassBiasedEvaluator(),
                allowVoluntaryPass: false);
            IReadOnlyList<GameMove> legalMoves = rules.GetLegalMoves(state);

            GameMove selected = agent.SelectMove(
                state,
                legalMoves,
                rules,
                new DeterministicRandom(42));

            Assert.That(legalMoves.Any(move => move.IsPass), Is.True);
            Assert.That(legalMoves.Any(move => !move.IsPass), Is.True);
            Assert.That(selected.IsPass, Is.False);
            Assert.That(
                agent.LastSearchStatistics.Moves.Single(move => move.Move.IsPass).Visits,
                Is.Zero);
        }

        [Test]
        public void MctsAgent_TakesImmediateFourPassWin()
        {
            var state = new GameState();
            var rules = new GameRules();
            ApplyPass(state, rules);
            ApplyPass(state, rules);
            ApplyPass(state, rules);
            Assert.That(state.CurrentPlayer, Is.True);

            var agent = new MctsAgent(iterationCount: 4, rolloutDepth: 0, candidateLimit: 4);
            GameMove selected = agent.SelectMove(
                state,
                rules.GetLegalMoves(state),
                rules,
                new DeterministicRandom(42));

            Assert.That(selected.IsPass, Is.True);
            Assert.That(rules.TryApplyMove(state, selected, out GameResult result), Is.True);
            Assert.That(result.Winner, Is.True);
        }

        [Test]
        public void MctsAgent_RejectsPassThatAllowsImmediateOpponentWin()
        {
            var state = new GameState();
            var rules = new GameRules();
            ApplyPass(state, rules);
            ApplyPass(state, rules);
            Assert.That(state.CurrentPlayer, Is.False);
            Assert.That(state.ConsecutivePasses, Is.EqualTo(2));

            var agent = new MctsAgent(
                iterationCount: 8,
                rolloutDepth: 0,
                candidateLimit: 8,
                evaluator: new PassBiasedEvaluator());
            GameMove selected = agent.SelectMove(
                state,
                rules.GetLegalMoves(state),
                rules,
                new DeterministicRandom(42));

            Assert.That(selected.IsPass, Is.False);
        }

        [Test]
        public void MctsAgent_PrefersExtendingDragonOverIntermediateTouchdown()
        {
            var state = new GameState();
            var rules = new GameRules();
            int player1Orientation = rules.ShapeCatalog.GetOrientationIndex(PieceType.P, 180, false);
            int player2Orientation = rules.ShapeCatalog.GetOrientationIndex(PieceType.P, 0, false);
            Assert.That(
                rules.TryApplyMove(state, GameMove.Place(PieceType.P, player1Orientation, 26, 1), out _),
                Is.True);
            Assert.That(
                rules.TryApplyMove(state, GameMove.Place(PieceType.P, player2Orientation, 14, 28), out _),
                Is.True);

            IReadOnlyList<GameMove> legalMoves = rules.GetLegalMoves(state);
            Assert.That(legalMoves.Any(move => move.PieceType == PieceType.td), Is.True);
            Assert.That(
                legalMoves.Any(move => !move.IsPass && move.PieceType != PieceType.td),
                Is.True);

            var agent = new MctsAgent(
                iterationCount: 1,
                rolloutDepth: 0,
                candidateLimit: 1,
                evaluator: new TouchdownBiasedEvaluator());
            GameMove selected = agent.SelectMove(
                state,
                legalMoves,
                rules,
                new DeterministicRandom(42));

            Assert.That(selected.PieceType, Is.Not.EqualTo(PieceType.td));
            Assert.That(selected.IsPass, Is.False);
        }

        [Test]
        public void MctsAgent_RejectsDeadEndMoveWhenDragonCanKeepGrowing()
        {
            var state = new GameState();
            var rules = new GameRules();
            int player1Orientation = rules.ShapeCatalog.GetOrientationIndex(PieceType.P, 180, false);
            int player2Orientation = rules.ShapeCatalog.GetOrientationIndex(PieceType.P, 0, false);
            Assert.That(
                rules.TryApplyMove(state, GameMove.Place(PieceType.P, player1Orientation, 26, 1), out _),
                Is.True);
            Assert.That(
                rules.TryApplyMove(state, GameMove.Place(PieceType.P, player2Orientation, 14, 28), out _),
                Is.True);

            GameMove deadEndMove = GameMove.Place(PieceType.P, 1, 21, 0);
            Assert.That(rules.GetLegalMoves(state).Contains(deadEndMove), Is.True);
            Assert.That(KeepsPlacedDragonContinuable(state, deadEndMove, rules), Is.False);

            IReadOnlyList<GameMove> legalMoves = rules.GetLegalMoves(state);
            var agent = new MctsAgent(
                iterationCount: 32,
                rolloutDepth: 0,
                candidateLimit: 32,
                evaluator: new TargetMoveEvaluator(deadEndMove),
                allowVoluntaryPass: false);
            GameMove selected = agent.SelectMove(
                state,
                legalMoves,
                rules,
                new DeterministicRandom(12345));

            Assert.That(selected, Is.Not.EqualTo(deadEndMove));
            Assert.That(selected.PieceType, Is.Not.EqualTo(PieceType.td));
            Assert.That(KeepsPlacedDragonContinuable(state, selected, rules), Is.True);
        }

        [Test]
        public void TrainingMctsAgent_BlocksOpponentMoveThatCreatesTwoGoalThreats()
        {
            var state = new GameState();
            var rules = new GameRules();
            GameMove[] fixture =
            {
                Place(PieceType.P, 2, 1, 1), Place(PieceType.P, 0, 2, 28),
                Place(PieceType.I, 0, 1, 5), Place(PieceType.I, 0, 2, 24),
                Place(PieceType.td, 0, 1, 9), Place(PieceType.td, 2, 2, 20),
                Place(PieceType.P, 3, 58, 1), Place(PieceType.P, 1, 55, 28),
                Place(PieceType.T, 2, 55, 2), Place(PieceType.U, 1, 57, 27),
                Place(PieceType.L, 6, 55, 6), Place(PieceType.P, 3, 1, 29),
                Place(PieceType.F, 6, 58, 8), Place(PieceType.td, 7, 55, 26),
                Place(PieceType.I, 0, 58, 12), Place(PieceType.P, 1, 54, 28),
                Place(PieceType.td, 4, 58, 16), Place(PieceType.P, 0, 6, 28),
                Place(PieceType.P, 2, 6, 1), Place(PieceType.N, 0, 6, 24),
                Place(PieceType.I, 0, 6, 5), Place(PieceType.td, 6, 5, 21),
                Place(PieceType.P, 3, 1, 1), GameMove.Pass(),
                Place(PieceType.Y, 5, 6, 9), GameMove.Pass(),
                Place(PieceType.F, 6, 9, 10), GameMove.Pass(),
                Place(PieceType.N, 4, 8, 13), GameMove.Pass(),
                Place(PieceType.I, 0, 8, 18), GameMove.Pass(),
                Place(PieceType.td, 4, 8, 22), GameMove.Pass(),
                Place(PieceType.P, 1, 5, 0), GameMove.Pass(),
                Place(PieceType.F, 6, 8, 1), GameMove.Pass(),
                Place(PieceType.Y, 2, 8, 4), GameMove.Pass(),
                Place(PieceType.T, 2, 11, 5), GameMove.Pass(),
                Place(PieceType.F, 3, 11, 8), GameMove.Pass(),
                Place(PieceType.F, 0, 12, 11), GameMove.Pass(),
                Place(PieceType.T, 2, 15, 12), GameMove.Pass(),
                Place(PieceType.N, 4, 14, 15), GameMove.Pass(),
                Place(PieceType.Y, 1, 14, 19), GameMove.Pass(),
                Place(PieceType.T, 2, 11, 20), GameMove.Pass(),
                Place(PieceType.I, 0, 11, 24),
            };
            foreach (GameMove move in fixture)
            {
                Assert.That(
                    rules.TryApplyMove(state, move, out GameResult result),
                    Is.True,
                    $"{move}: {result.RejectionReason}");
            }

            Assert.That(state.CurrentPlayer, Is.True);
            var forkMoves = new[]
            {
                Place(PieceType.T, 0, 11, 28),
                Place(PieceType.X, 0, 11, 28),
                Place(PieceType.Y, 1, 11, 28),
                Place(PieceType.Y, 5, 11, 28),
            };
            foreach (GameMove forkMove in forkMoves)
            {
                Assert.That(
                    rules.TryApplyMoveForPlayer(
                        state,
                        false,
                        forkMove,
                        out GameState afterFork,
                        out GameResult result),
                    Is.True,
                    $"{forkMove}: {result.RejectionReason}");
                Assert.That(CountWinningTouchdownTargets(afterFork, false, rules), Is.GreaterThanOrEqualTo(2));
            }

            var agent = new TrainingMctsAgent(
                iterationCount: 1,
                rolloutDepth: 0,
                candidateLimit: 1,
                evaluator: new UniformEvaluator());
            GameMove selected = agent.SelectMove(
                state,
                rules.GetLegalMoves(state),
                rules,
                new DeterministicRandom(42));
            GameState defended = rules.Clone(state);
            Assert.That(rules.TryApplyMove(defended, selected, out _), Is.True);

            int selectedForkCount = 0;
            foreach (GameMove forkMove in forkMoves)
            {
                GameState reply = rules.Clone(defended);
                if (rules.TryApplyMove(reply, forkMove, out GameResult result)
                    && !result.Winner.HasValue
                    && CountWinningTouchdownTargets(reply, false, rules) >= 2)
                {
                    selectedForkCount++;
                }
            }

            int minimumForkCount = int.MaxValue;
            foreach (GameMove defense in rules.GetLegalMoves(state))
            {
                GameState afterDefense = rules.Clone(state);
                if (!rules.TryApplyMove(afterDefense, defense, out GameResult defenseResult)
                    || defenseResult.Winner.HasValue)
                {
                    continue;
                }

                int forkCount = 0;
                foreach (GameMove forkMove in forkMoves)
                {
                    GameState reply = rules.Clone(afterDefense);
                    if (rules.TryApplyMove(reply, forkMove, out GameResult forkResult)
                        && !forkResult.Winner.HasValue
                        && CountWinningTouchdownTargets(reply, false, rules) >= 2)
                    {
                        forkCount++;
                    }
                }

                minimumForkCount = Math.Min(minimumForkCount, forkCount);
            }

            Assert.That(selectedForkCount, Is.EqualTo(minimumForkCount));
        }

        [Test]
        public void MctsAgent_BalancedCandidatesIncludeDifferentOrientations()
        {
            var state = new GameState();
            var rules = new GameRules();
            var agent = new MctsAgent(
                iterationCount: 4,
                rolloutDepth: 0,
                candidateLimit: 4,
                evaluator: new FirstMoveBiasedEvaluator());

            agent.SelectMove(
                state,
                rules.GetLegalMoves(state),
                rules,
                new DeterministicRandom(42));

            GameMove[] searched = agent.LastSearchStatistics.Moves
                .Where(item => item.Visits > 0)
                .Select(item => item.Move)
                .ToArray();
            Assert.That(searched, Has.Length.EqualTo(4));
            Assert.That(searched.Select(move => move.Orientation).Distinct().Count(), Is.GreaterThan(1));
        }

        [Test]
        public void MctsAgent_OpeningCandidatesAreCenteredAndHorizontallyPaired()
        {
            var state = new GameState();
            var rules = new GameRules();
            var agent = new MctsAgent(
                iterationCount: 8,
                rolloutDepth: 0,
                candidateLimit: 8,
                evaluator: new FirstMoveBiasedEvaluator(),
                allowVoluntaryPass: false);

            agent.SelectMove(
                state,
                rules.GetLegalMoves(state),
                rules,
                new DeterministicRandom(42));

            GameMove[] searched = agent.LastSearchStatistics.Moves
                .Where(item => item.Visits > 0)
                .Select(item => item.Move)
                .ToArray();
            Assert.That(searched, Has.Length.EqualTo(8));
            foreach (GameMove move in searched)
            {
                GameMove mirrored = PolicyValueFeatureEncoder.MirrorMoveHorizontally(
                    move,
                    rules.ShapeCatalog);
                Assert.That(searched, Does.Contain(mirrored));
            }

            double nearestCenterDistance = searched.Min(move =>
            {
                PieceOrientation orientation = rules.ShapeCatalog
                    .GetOrientations(move.PieceType)[move.Orientation];
                int minimumX = orientation.Tiles.Min(tile => move.X + tile.X);
                int maximumX = orientation.Tiles.Max(tile => move.X + tile.X);
                return Math.Abs((minimumX + maximumX) - (GameState.BoardWidth - 1));
            });
            Assert.That(nearestCenterDistance, Is.LessThanOrEqualTo(1d));
        }

        [Test]
        public void MctsAgent_SameSeedProducesSameMoveAndVisitDistribution()
        {
            var state = new GameState();
            var rules = new GameRules();
            var first = new MctsAgent(iterationCount: 18, rolloutDepth: 2, candidateLimit: 6);
            var second = new MctsAgent(iterationCount: 18, rolloutDepth: 2, candidateLimit: 6);
            var legalMoves = rules.GetLegalMoves(state);

            GameMove firstMove = first.SelectMove(state, legalMoves, rules, new DeterministicRandom(123));
            GameMove secondMove = second.SelectMove(state, legalMoves, rules, new DeterministicRandom(123));

            Assert.That(secondMove, Is.EqualTo(firstMove));
            Assert.That(
                second.LastSearchStatistics.Moves.Select(move => move.Visits),
                Is.EqualTo(first.LastSearchStatistics.Moves.Select(move => move.Visits)));
            Assert.That(
                second.LastSearchStatistics.Moves.Select(move => move.MeanValue),
                Is.EqualTo(first.LastSearchStatistics.Moves.Select(move => move.MeanValue)));
        }

        [Test]
        public void MctsAgent_RootVisitSamplingDiversifiesTrainingMovesAcrossSeeds()
        {
            var state = new GameState();
            var rules = new GameRules();
            IReadOnlyList<GameMove> legalMoves = rules.GetLegalMoves(state);
            var selectedMoves = new HashSet<GameMove>();

            for (int seed = 24400; seed < 24416; seed++)
            {
                var agent = new MctsAgent(
                    iterationCount: 16,
                    rolloutDepth: 0,
                    candidateLimit: 8,
                    evaluator: new RankedEvaluator(),
                    allowVoluntaryPass: false,
                    rootVisitSamplingMoveCount: 20);
                selectedMoves.Add(agent.SelectMove(
                    state,
                    legalMoves,
                    rules,
                    new DeterministicRandom(seed)));
            }

            Assert.That(selectedMoves.Count, Is.GreaterThan(1));
        }

        [Test]
        public void TrainingMctsAgent_MoreIterationsImprovesResultsAgainstGreedy()
        {
            const int gameCount = 20;
            var runner = new SelfPlayRunner(moveLimit: 256);
            var lowSearch = new TrainingMctsAgent(8, rolloutDepth: 3, candidateLimit: 8);
            var highSearch = new TrainingMctsAgent(32, rolloutDepth: 3, candidateLimit: 8);

            var watch = Stopwatch.StartNew();
            SelfPlaySeriesResult lowResult = runner.RunSeries(
                lowSearch,
                new GreedyAgent(),
                gameCount,
                firstSeed: 5100,
                alternateSeats: true);
            long lowElapsedMilliseconds = watch.ElapsedMilliseconds;

            watch.Restart();
            SelfPlaySeriesResult highResult = runner.RunSeries(
                highSearch,
                new GreedyAgent(),
                gameCount,
                firstSeed: 5100,
                alternateSeats: true);
            watch.Stop();

            int lowWins = lowResult.GetAgentWins(lowSearch.Id);
            int highWins = highResult.GetAgentWins(highSearch.Id);
            TestContext.WriteLine(
                $"MCTS 8回: {lowWins}/{gameCount}勝, {lowElapsedMilliseconds}ms, "
                + $"1探索平均={(double)lowSearch.TotalElapsedMilliseconds / lowSearch.TotalSearchCount:F2}ms");
            TestContext.WriteLine(
                $"MCTS 32回: {highWins}/{gameCount}勝, {watch.ElapsedMilliseconds}ms, "
                + $"1探索平均={(double)highSearch.TotalElapsedMilliseconds / highSearch.TotalSearchCount:F2}ms");

            Assert.That(lowResult.FailureCount, Is.Zero);
            Assert.That(highResult.FailureCount, Is.Zero);
            if (lowWins < gameCount)
            {
                Assert.That(highWins, Is.GreaterThan(lowWins));
            }
            else
            {
                Assert.That(highWins, Is.EqualTo(gameCount));
            }
            Assert.That(highWins, Is.GreaterThan(gameCount / 2));
        }

        [Test]
        public void MixedSeries_AlternatesSeatsAndSavesSummaryAndMoves()
        {
            var runner = new SelfPlayRunner();
            SelfPlaySeriesResult series = runner.RunSeries(
                new RandomAgent(),
                new GreedyAgent(),
                4,
                3000,
                true);

            Assert.That(series.FailureCount, Is.Zero);
            Assert.That(series.Matches[0].Player1AgentId, Is.EqualTo("random-v1"));
            Assert.That(series.Matches[1].Player1AgentId, Is.EqualTo("greedy-v1"));

            string jsonl = Write(series);
            string[] lines = jsonl.Split(new[] { '\n' }, System.StringSplitOptions.RemoveEmptyEntries);
            Assert.That(lines.Length, Is.EqualTo(5));
            Assert.That(lines[0], Does.Contain("\"recordType\":\"series\""));
            Assert.That(lines[0], Does.Contain("\"winRate\":"));
            Assert.That(lines[1], Does.Contain("\"recordType\":\"match\""));
            Assert.That(lines[1], Does.Contain("\"moves\":["));
            Assert.That(lines[1], Does.Contain("\"terminationReason\":"));
        }

        [Test]
        public void IllegalAgentMove_IsRecordedAsFailureWithoutChangingRules()
        {
            var runner = new SelfPlayRunner();
            SelfPlayMatchRecord record = runner.RunMatch(new IllegalAgent(), new RandomAgent(), 1);

            Assert.That(record.IsValid, Is.False);
            Assert.That(record.Status, Is.EqualTo(GameStatus.InProgress));
            Assert.That(record.TerminationReason, Is.EqualTo(SelfPlayTerminationReason.AgentReturnedIllegalMove));
            Assert.That(record.FailureMessage, Is.Not.Empty);
        }

        [Test]
        public void MctsMatch_CapturesRootVisitDistribution()
        {
            var runner = new SelfPlayRunner(moveLimit: 1);
            SelfPlayMatchRecord record = runner.RunMatch(
                new MctsAgent(iterationCount: 6, rolloutDepth: 1, candidateLimit: 4),
                new RandomAgent(),
                7000);

            Assert.That(record.Moves, Has.Count.EqualTo(1));
            Assert.That(record.Moves[0].Search, Is.Not.Null);
            Assert.That(record.Moves[0].Search.CompletedIterations, Is.EqualTo(6));
            Assert.That(record.Moves[0].Search.TotalVisits, Is.EqualTo(6));
            Assert.That(record.Moves[0].Search.Policy.Any(item => item.Move.Equals(record.Moves[0].Move)), Is.True);
        }

        [Test]
        public void JsonlRoundTrip_RestoresMatchSearchOutcomeAndArbitraryPosition()
        {
            var runner = new SelfPlayRunner();
            SelfPlaySeriesResult original = runner.RunSeries(
                new SearchReportingPassAgent("search-a"),
                new SearchReportingPassAgent("search-b"),
                2,
                7100);

            string jsonl = Write(original);
            SelfPlayDataset dataset;
            using (var reader = new StringReader(jsonl))
            {
                dataset = SelfPlayJsonlReader.Read(reader);
            }

            Assert.That(dataset.Series.GameCount, Is.EqualTo(2));
            Assert.That(dataset.Series.Matches[0].Moves, Has.Count.EqualTo(4));
            Assert.That(dataset.Series.Matches[0].Moves.All(move => move.Search != null), Is.True);
            Assert.That(dataset.Series.Matches[0].Moves.All(move => move.Outcome.HasValue), Is.True);
            Assert.That(dataset.Series.Matches[0].Moves[0].Outcome, Is.EqualTo(-1));
            Assert.That(dataset.Series.Matches[0].Moves[1].Outcome, Is.EqualTo(1));
            Assert.That(dataset.Series.TotalMoveCount, Is.EqualTo(8));
            Assert.That(dataset.Series.TotalPassCount, Is.EqualTo(8));
            Assert.That(dataset.Series.PassMoveRate, Is.EqualTo(1d));

            GameState state = dataset.RecreateState(0, 2);
            Assert.That(state.MoveCount, Is.EqualTo(2));
            Assert.That(state.ConsecutivePasses, Is.EqualTo(2));
            Assert.That(state.CurrentPlayer, Is.False);

            SelfPlayInspectionReport report = SelfPlayDataInspector.Inspect(dataset);
            Assert.That(report.IsValid, Is.True, string.Join("\n", report.Errors));
            Assert.That(report.MatchCount, Is.EqualTo(2));
            Assert.That(report.PositionCount, Is.EqualTo(8));
            Assert.That(report.SearchRecordCount, Is.EqualTo(8));
        }

        [Test]
        public void ParallelSeries_PreservesSeedOrderAndDeterministicRecords()
        {
            const int gameCount = 6;
            var runner = new SelfPlayRunner();
            SelfPlaySeriesResult sequential = runner.RunSeries(
                new RandomAgent("random-a"),
                new RandomAgent("random-b"),
                gameCount,
                7200);
            SelfPlaySeriesResult parallel = runner.RunSeriesParallel(
                () => new RandomAgent("random-a"),
                () => new RandomAgent("random-b"),
                gameCount,
                7200,
                maxDegreeOfParallelism: 2);

            Assert.That(parallel.FailureCount, Is.Zero);
            Assert.That(parallel.Matches.Select(match => match.Seed),
                Is.EqualTo(Enumerable.Range(7200, gameCount)));
            Assert.That(Write(parallel), Is.EqualTo(Write(sequential)));
        }

        [Test]
        public void TrainingExporter_WritesVersionedSamplesAndSkipsPassMoves()
        {
            var runner = new SelfPlayRunner();
            SelfPlayMatchRecord placementMatch = runner.RunMatch(
                new SearchReportingPlacementAgent("search-a"),
                new SearchReportingPlacementAgent("search-b"),
                7300);
            SelfPlayMatchRecord passMatch = runner.RunMatch(
                new SearchReportingPassAgent("pass-a"),
                new SearchReportingPassAgent("pass-b"),
                7301);
            var series = new SelfPlaySeriesResult(new[] { placementMatch, passMatch });
            int placementCount = series.Matches.Sum(
                match => match.Moves.Count(move => !move.Move.IsPass));
            int passCount = series.Matches.Sum(
                match => match.Moves.Count(move => move.Move.IsPass));

            using (var writer = new StringWriter())
            {
                int sampleCount = PolicyValueTrainingExporter.Write(
                    writer,
                    new SelfPlayDataset(series));
                string jsonl = writer.ToString();

                Assert.That(placementCount, Is.GreaterThan(0));
                Assert.That(passCount, Is.GreaterThan(0));
                Assert.That(sampleCount, Is.EqualTo(placementCount * 2));
                Assert.That(
                    jsonl.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries),
                    Has.Length.EqualTo(1 + (placementCount * 2)));
                Assert.That(jsonl, Does.Contain("\"trainingDataVersion\":\"goryujin-training-data-v1\""));
                Assert.That(jsonl, Does.Contain("\"horizontalMirrorAugmentation\":true"));
                Assert.That(jsonl, Does.Contain($"\"stateFeatureCount\":{PolicyValueFeatureEncoder.StateFeatureCount}"));
                Assert.That(jsonl, Does.Contain("\"recordType\":\"sample\""));
                Assert.That(jsonl, Does.Contain("\"value\":"));
            }
        }

        [Test]
        public void TrainingExporter_IncludesEveryLegalMoveAndZeroVisitTargets()
        {
            var runner = new SelfPlayRunner();
            SelfPlayMatchRecord match = runner.RunMatch(
                new SearchReportingPlacementAgent("a"),
                new SearchReportingPlacementAgent("b"), 7302);
            int legalMoveCount = new GameRules().GetLegalMoves(new GameState()).Count;
            using (var writer = new StringWriter())
            {
                PolicyValueTrainingExporter.Write(writer,
                    new SelfPlayDataset(new SelfPlaySeriesResult(new[] { match })));
                string[] lines = writer.ToString().Split(
                    new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
                Assert.That(lines[0], Does.Contain("\"policyTargetMoves\":\"all-legal-v1\""));
                // 初手は1手だけ訪問するfixture。反転前・反転後とも全合法手を保持する。
                foreach (string sample in lines.Skip(1).Take(2))
                {
                    Assert.That(System.Text.RegularExpressions.Regex.Matches(
                        sample, "\"probability\":").Count, Is.EqualTo(legalMoveCount));
                    Assert.That(System.Text.RegularExpressions.Regex.Matches(
                        sample, "\"probability\":0[},]").Count, Is.EqualTo(legalMoveCount - 1));
                }
            }
        }

        [Test]
        public void HumanTrainingRecorder_WritesAllLegalMovesWithChosenMoveAsTeacher()
        {
            var state = new GameState();
            var rules = new GameRules();
            IReadOnlyList<GameMove> legalMoves = rules.GetLegalMoves(state);
            GameMove selected = legalMoves.First(move => !move.IsPass);
            var recorder = new HumanPolicyTrainingRecorder();

            recorder.RecordChoice(state, selected, rules);

            using (var writer = new StringWriter())
            {
                int sampleCount = recorder.Write(
                    writer,
                    winner: false,
                    humanPlayer: false,
                    opponentAgentId: "cpu-test");
                string jsonl = writer.ToString();
                string[] lines = jsonl.Split(
                    new[] { '\n' },
                    StringSplitOptions.RemoveEmptyEntries);

                Assert.That(sampleCount, Is.EqualTo(2));
                Assert.That(lines, Has.Length.EqualTo(3));
                Assert.That(lines[0], Does.Contain("\"source\":\"human-vs-cpu\""));
                Assert.That(lines[0], Does.Contain("\"humanWon\":true"));
                Assert.That(
                    lines[1].Split(new[] { "\"move\":" }, StringSplitOptions.None).Length - 1,
                    Is.EqualTo(legalMoves.Count));
                Assert.That(
                    lines[2].Split(new[] { "\"move\":" }, StringSplitOptions.None).Length - 1,
                    Is.EqualTo(legalMoves.Count));
                Assert.That(
                    lines[1].Split(new[] { "\"probability\":1" }, StringSplitOptions.None).Length - 1,
                    Is.EqualTo(1));
                Assert.That(lines[1], Does.Contain("\"value\":1"));
            }
        }

        [Test]
        public void HumanTrainingRecorder_DoesNotTreatPassAsExpertMove()
        {
            var state = new GameState();
            var rules = new GameRules();
            var recorder = new HumanPolicyTrainingRecorder();

            recorder.RecordChoice(state, GameMove.Pass(), rules);

            Assert.That(recorder.SampleCount, Is.Zero);
        }

        [Test]
        public void PolicyValueModel_EmbeddedPredictionMatchesAndCanDriveMcts()
        {
            string json = BuildZeroModelJson();
            PolicyValueModel model;
            using (var reader = new StringReader(json))
            {
                model = PolicyValueModel.Read(reader);
            }

            Assert.That(model.VerifyEmbeddedPrediction(1e-12, out string message), Is.True, message);

            var state = new GameState();
            var rules = new GameRules();
            var agent = new MctsAgent(
                iterationCount: 4,
                rolloutDepth: 0,
                candidateLimit: 4,
                evaluator: model);
            IReadOnlyList<GameMove> legalMoves = rules.GetLegalMoves(state);
            GameMove selected = agent.SelectMove(state, legalMoves, rules, new DeterministicRandom(99));

            Assert.That(legalMoves.Contains(selected), Is.True);
            Assert.That(agent.Evaluator, Is.SameAs(model));
            Assert.That(agent.LastSearchStatistics.CompletedIterations, Is.EqualTo(4));
        }

        [Test]
        public void ModelEvaluation_AcceptsOnlyWhenWinRateAndAllMatchesPass()
        {
            SelfPlayMatchRecord CandidateWin(string player1, string player2, bool player2Won)
            {
                return new SelfPlayMatchRecord(
                    1,
                    player1,
                    player2,
                    Array.Empty<SelfPlayMoveRecord>(),
                    player2Won ? GameStatus.Player2Won : GameStatus.Player1Won,
                    SelfPlayTerminationReason.FourConsecutivePasses,
                    null,
                    4,
                    1,
                    1);
            }

            var passingSeries = new SelfPlaySeriesResult(new[]
            {
                CandidateWin(ModelEvaluationRunner.CandidateAgentId, ModelEvaluationRunner.IncumbentAgentId, false),
                CandidateWin(ModelEvaluationRunner.IncumbentAgentId, ModelEvaluationRunner.CandidateAgentId, true),
                CandidateWin(ModelEvaluationRunner.CandidateAgentId, ModelEvaluationRunner.IncumbentAgentId, false),
                CandidateWin(ModelEvaluationRunner.IncumbentAgentId, ModelEvaluationRunner.CandidateAgentId, false),
            });
            ModelEvaluationResult passing = ModelEvaluationResult.FromSeries(passingSeries, 0.75d);

            Assert.That(passing.CandidateWins, Is.EqualTo(3));
            Assert.That(passing.IncumbentWins, Is.EqualTo(1));
            Assert.That(passing.CandidateWinRate, Is.EqualTo(0.75d));
            Assert.That(passing.IsAccepted, Is.True);

            var failedMatch = new SelfPlayMatchRecord(
                2,
                ModelEvaluationRunner.CandidateAgentId,
                ModelEvaluationRunner.IncumbentAgentId,
                Array.Empty<SelfPlayMoveRecord>(),
                GameStatus.InProgress,
                SelfPlayTerminationReason.Exception,
                "test failure",
                0,
                0,
                0);
            ModelEvaluationResult withFailure = ModelEvaluationResult.FromSeries(
                new SelfPlaySeriesResult(new[] { passingSeries.Matches[0], failedMatch }),
                0.5d);

            Assert.That(withFailure.CandidateWinRate, Is.EqualTo(1d));
            Assert.That(withFailure.IsAccepted, Is.False);
        }

        [Test]
        public void ModelEvaluation_OpeningSamplingDiversifiesMovesAcrossSeeds()
        {
            const int gameCount = 16;
            var runner = new ModelEvaluationRunner(new SelfPlayRunner(moveLimit: 1));
            var settings = new ModelEvaluationSettings(
                gameCount,
                firstSeed: 24400,
                iterationCount: 16,
                rolloutDepth: 0,
                candidateLimit: 8,
                workerCount: 1,
                minimumWinRate: 0.5d);
            var evaluator = new RankedEvaluator();

            ModelEvaluationResult result = runner.Evaluate(evaluator, evaluator, settings);
            int distinctOpeningMoves = result.Series.Matches
                .Select(match => match.Moves[0].Move)
                .Distinct()
                .Count();

            Assert.That(ModelEvaluationRunner.OpeningSamplingMoveCount, Is.EqualTo(8));
            Assert.That(result.Series.GameCount, Is.EqualTo(gameCount));
            Assert.That(distinctOpeningMoves, Is.GreaterThan(1));
        }

        [Test]
        public void FeatureEncoder_ProducesFiniteFixedLengthInputs()
        {
            var state = new GameState();
            var rules = new GameRules();
            double[] stateFeatures = PolicyValueFeatureEncoder.EncodeState(state);
            GameMove move = rules.GetLegalMoves(state).First(item => !item.IsPass);
            double[] moveFeatures = PolicyValueFeatureEncoder.EncodeMove(state, move, rules.ShapeCatalog);

            Assert.That(stateFeatures, Has.Length.EqualTo(PolicyValueFeatureEncoder.StateFeatureCount));
            Assert.That(moveFeatures, Has.Length.EqualTo(PolicyValueFeatureEncoder.MoveFeatureCount));
            Assert.That(stateFeatures.All(value => !double.IsNaN(value) && !double.IsInfinity(value)), Is.True);
            Assert.That(moveFeatures.All(value => !double.IsNaN(value) && !double.IsInfinity(value)), Is.True);
        }

        [Test]
        public void FeatureEncoder_HorizontalMirrorReversesColumnsAndMoves()
        {
            var state = new GameState();
            var rules = new GameRules();
            IReadOnlyList<GameMove> openingMoves = rules.GetLegalMoves(state);
            GameMove openingMove = openingMoves
                .Where(move => !move.IsPass)
                .OrderBy(move => move.X)
                .First();
            GameMove mirroredMove = PolicyValueFeatureEncoder.MirrorMoveHorizontally(
                openingMove,
                rules.ShapeCatalog);

            Assert.That(openingMoves, Does.Contain(mirroredMove));
            Assert.That(
                PolicyValueFeatureEncoder.MirrorMoveHorizontally(
                    mirroredMove,
                    rules.ShapeCatalog),
                Is.EqualTo(openingMove));
            Assert.That(rules.TryApplyMove(state, openingMove, out _), Is.True);

            double[] original = PolicyValueFeatureEncoder.EncodeState(state);
            double[] mirrored = PolicyValueFeatureEncoder.EncodeHorizontallyMirroredState(state);
            const int columnOffset = 120;
            const int columnFeatureCount = 4 * GameState.BoardWidth;
            for (int index = 0; index < original.Length; index++)
            {
                if (index >= columnOffset && index < columnOffset + columnFeatureCount)
                {
                    int relativeIndex = index - columnOffset;
                    int channel = relativeIndex / GameState.BoardWidth;
                    int x = relativeIndex % GameState.BoardWidth;
                    int expectedIndex = columnOffset
                        + (channel * GameState.BoardWidth)
                        + (GameState.BoardWidth - 1 - x);
                    Assert.That(mirrored[index], Is.EqualTo(original[expectedIndex]));
                }
                else
                {
                    Assert.That(mirrored[index], Is.EqualTo(original[index]));
                }
            }
        }

        private static string Write(SelfPlaySeriesResult series)
        {
            using (var writer = new StringWriter())
            {
                SelfPlayJsonlWriter.Write(writer, series);
                return writer.ToString().Replace("\r\n", "\n");
            }
        }

        internal static string BuildZeroModelJson()
        {
            var builder = new StringBuilder();
            builder.Append("{\"formatVersion\":1,\"id\":\"zero-test\"");
            builder.Append(",\"modelVersion\":\"goryujin-policy-value-v1\"");
            builder.Append(",\"rulesVersion\":\"goryujin-rules-v1\"");
            builder.Append(",\"stateVersion\":\"goryujin-state-v1\"");
            builder.Append(",\"actionVersion\":\"goryujin-action-v1\"");
            builder.Append(",\"stateFeatureCount\":").Append(PolicyValueFeatureEncoder.StateFeatureCount);
            builder.Append(",\"moveFeatureCount\":").Append(PolicyValueFeatureEncoder.MoveFeatureCount);
            builder.Append(",\"hiddenSize\":1,\"value\":");
            AppendZeroNetwork(builder, PolicyValueFeatureEncoder.StateFeatureCount);
            builder.Append(",\"policy\":");
            AppendZeroNetwork(
                builder,
                PolicyValueFeatureEncoder.StateFeatureCount + PolicyValueFeatureEncoder.MoveFeatureCount);
            builder.Append(",\"verification\":{\"state\":");
            AppendZeros(builder, PolicyValueFeatureEncoder.StateFeatureCount);
            builder.Append(",\"moves\":[");
            AppendZeros(builder, PolicyValueFeatureEncoder.MoveFeatureCount);
            builder.Append(',');
            AppendZeros(builder, PolicyValueFeatureEncoder.MoveFeatureCount);
            builder.Append("],\"value\":0,\"policy\":[0.5,0.5]}}");
            return builder.ToString();
        }

        private static void AppendZeroNetwork(StringBuilder builder, int inputSize)
        {
            builder.Append("{\"inputWeights\":");
            AppendZeros(builder, inputSize);
            builder.Append(",\"hiddenBias\":[0],\"outputWeights\":[0],\"outputBias\":0}");
        }

        private static void AppendZeros(StringBuilder builder, int count)
        {
            builder.Append('[');
            for (int i = 0; i < count; i++)
            {
                if (i > 0) builder.Append(',');
                builder.Append('0');
            }
            builder.Append(']');
        }

        private static void AssertReplayMatchesRecord(SelfPlayMatchRecord record)
        {
            var rules = new GameRules();
            var state = new GameState();
            foreach (SelfPlayMoveRecord played in record.Moves)
            {
                Assert.That(state.CurrentPlayer, Is.EqualTo(played.Player), $"ply={played.Ply}");
                Assert.That(rules.GetLegalMoves(state).Contains(played.Move), Is.True, $"ply={played.Ply}: {played.Move}");
                Assert.That(
                    rules.TryApplyMove(state, played.Move, out GameResult result),
                    Is.True,
                    $"ply={played.Ply}: {result.RejectionReason}");
            }

            Assert.That(state.Status, Is.EqualTo(record.Status));
            Assert.That(state.Player1Depth, Is.EqualTo(record.Player1Depth));
            Assert.That(state.Player2Depth, Is.EqualTo(record.Player2Depth));
        }

        private static GameMove Place(PieceType pieceType, int orientation, int x, int y)
        {
            return GameMove.Place(pieceType, orientation, x, y);
        }

        private static int CountWinningTouchdownTargets(
            GameState state,
            bool player,
            GameRules rules)
        {
            var targets = new HashSet<MagnetPoint>();
            IReadOnlyList<MagnetInfo> magnets = state.GetMagnets();
            foreach (GameMove move in rules.GetLegalTouchdownMoves(state, player))
            {
                if (!rules.TryApplyMoveForPlayer(
                        state,
                        player,
                        move,
                        out _,
                        out GameResult result)
                    || result.Winner != player)
                {
                    continue;
                }

                PieceOrientation orientation = rules.ShapeCatalog
                    .GetOrientations(PieceType.td)[move.Orientation];
                foreach (MagnetPoint local in orientation.Magnets)
                {
                    var world = new MagnetPoint(
                        local.X2 + (move.X * 2),
                        local.Y2 + (move.Y * 2));
                    if (magnets.Any(target => target.Player == player && target.Position.Equals(world)))
                    {
                        targets.Add(world);
                    }
                }
            }

            return targets.Count;
        }

        private static bool KeepsPlacedDragonContinuable(
            GameState state,
            GameMove move,
            GameRules rules)
        {
            bool player = state.CurrentPlayer;
            GameState next = rules.Clone(state);
            if (!rules.TryApplyMove(next, move, out GameResult result))
            {
                return false;
            }

            if (result.Status != GameStatus.InProgress)
            {
                return true;
            }

            PieceOrientation orientation = rules.ShapeCatalog
                .GetOrientations(move.PieceType)[move.Orientation];
            foreach (GridPoint tile in orientation.Tiles)
            {
                int x = move.X + tile.X;
                int y = move.Y + tile.Y;
                if (next.TryGetCell(x, y, out BoardCell cell) && cell.Player == player)
                {
                    return rules.HasNormalContinuation(next, player, cell.DragonId);
                }
            }

            return false;
        }

        private static void ApplyPass(GameState state, GameRules rules)
        {
            Assert.That(rules.TryApplyMove(state, GameMove.Pass(), out GameResult result), Is.True);
            Assert.That(result.MoveApplied, Is.True);
        }

        private sealed class IllegalAgent : IRyujinAgent
        {
            public string Id => "illegal-test";

            public GameMove SelectMove(
                GameState state,
                System.Collections.Generic.IReadOnlyList<GameMove> legalMoves,
                GameRules rules,
                DeterministicRandom random)
            {
                return GameMove.Place(PieceType.F, 0, -100, -100);
            }
        }

        private sealed class PassBiasedEvaluator : IPolicyValueEvaluator
        {
            public string Id => "pass-biased-test";

            public PolicyValuePrediction Predict(
                GameState state,
                IReadOnlyList<GameMove> legalMoves,
                PieceShapeCatalog catalog)
            {
                return new PolicyValuePrediction(
                    0d,
                    legalMoves.Select(move => move.IsPass ? 1d : 0d).ToArray());
            }
        }

        private sealed class FirstMoveBiasedEvaluator : IPolicyValueEvaluator
        {
            public string Id => "first-move-biased-test";

            public PolicyValuePrediction Predict(
                GameState state,
                IReadOnlyList<GameMove> legalMoves,
                PieceShapeCatalog catalog)
            {
                var policy = new double[legalMoves.Count];
                if (policy.Length > 0)
                {
                    policy[0] = 1d;
                }
                return new PolicyValuePrediction(0d, policy);
            }
        }

        private sealed class TouchdownBiasedEvaluator : IPolicyValueEvaluator
        {
            public string Id => "touchdown-biased-test";

            public PolicyValuePrediction Predict(
                GameState state,
                IReadOnlyList<GameMove> legalMoves,
                PieceShapeCatalog catalog)
            {
                return new PolicyValuePrediction(
                    0d,
                    legalMoves.Select(move => move.PieceType == PieceType.td ? 1d : 0d).ToArray());
            }
        }

        private sealed class TargetMoveEvaluator : IPolicyValueEvaluator
        {
            private readonly GameMove target;

            public TargetMoveEvaluator(GameMove target)
            {
                this.target = target;
            }

            public string Id => "target-move-test";

            public PolicyValuePrediction Predict(
                GameState state,
                IReadOnlyList<GameMove> legalMoves,
                PieceShapeCatalog catalog)
            {
                return new PolicyValuePrediction(
                    0d,
                    legalMoves.Select(move => move.Equals(target) ? 1d : 0.000001d).ToArray());
            }
        }

        private sealed class UniformEvaluator : IPolicyValueEvaluator
        {
            public string Id => "uniform-test";

            public PolicyValuePrediction Predict(
                GameState state,
                IReadOnlyList<GameMove> legalMoves,
                PieceShapeCatalog catalog)
            {
                return new PolicyValuePrediction(
                    0d,
                    Enumerable.Repeat(1d, legalMoves.Count).ToArray());
            }
        }

        private sealed class RankedEvaluator : IPolicyValueEvaluator
        {
            public string Id => "ranked-test";

            public PolicyValuePrediction Predict(
                GameState state,
                IReadOnlyList<GameMove> legalMoves,
                PieceShapeCatalog catalog)
            {
                return new PolicyValuePrediction(
                    0d,
                    legalMoves.Select((move, index) => (double)(legalMoves.Count - index)).ToArray());
            }
        }

        private sealed class SearchReportingPlacementAgent : IRyujinAgent, ISearchStatisticsProvider
        {
            public string Id { get; }
            public MctsSearchStatistics LastSearchStatistics { get; private set; }

            public SearchReportingPlacementAgent(string id)
            {
                Id = id;
            }

            public GameMove SelectMove(
                GameState state,
                IReadOnlyList<GameMove> legalMoves,
                GameRules rules,
                DeterministicRandom random)
            {
                GameMove selected = legalMoves.FirstOrDefault(move => !move.IsPass)
                    ?? legalMoves.Single(move => move.IsPass);
                LastSearchStatistics = new MctsSearchStatistics(
                    1,
                    0,
                    legalMoves.Select(move => new MctsMoveStatistics(
                        move,
                        move.Equals(selected) ? 1 : 0,
                        0d)));
                return selected;
            }
        }

        private sealed class SearchReportingPassAgent : IRyujinAgent, ISearchStatisticsProvider
        {
            public string Id { get; }
            public MctsSearchStatistics LastSearchStatistics { get; private set; }

            public SearchReportingPassAgent(string id)
            {
                Id = id;
            }

            public GameMove SelectMove(
                GameState state,
                IReadOnlyList<GameMove> legalMoves,
                GameRules rules,
                DeterministicRandom random)
            {
                GameMove selected = legalMoves.Single(move => move.IsPass);
                LastSearchStatistics = new MctsSearchStatistics(
                    1,
                    0,
                    legalMoves.Select(move => new MctsMoveStatistics(
                        move,
                        move.Equals(selected) ? 1 : 0,
                        0d)));
                return selected;
            }
        }
    }
}
