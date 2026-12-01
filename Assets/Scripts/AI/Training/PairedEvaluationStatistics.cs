using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Goryujin.GameCore;

namespace Goryujin.AI
{
    public enum PairedEvaluationOutcome
    {
        CandidateWin,
        IncumbentWin,
        Draw,
    }

    public sealed class PairedEvaluationGameObservation
    {
        public string PairId { get; }
        public string GameId { get; }
        public PairedEvaluationSeat Seat { get; }
        public PairedEvaluationOutcome? Outcome { get; }
        public bool IsCompleted { get; }
        public bool IsValid { get; }
        public string GameFingerprint { get; }
        public bool IllegalMoveDetected { get; }
        public bool SearchFailureDetected { get; }
        public bool ModelLoadFailureDetected { get; }
        public bool FallbackDetected { get; }
        public bool AbnormalTerminationDetected { get; }

        public PairedEvaluationGameObservation(
            string pairId,
            string gameId,
            PairedEvaluationSeat seat,
            PairedEvaluationOutcome? outcome,
            bool isCompleted,
            bool isValid,
            string gameFingerprint,
            bool illegalMoveDetected = false,
            bool searchFailureDetected = false,
            bool modelLoadFailureDetected = false,
            bool fallbackDetected = false,
            bool abnormalTerminationDetected = false)
        {
            if (string.IsNullOrWhiteSpace(pairId))
                throw new ArgumentException("ペアIDが必要です。", nameof(pairId));
            if (string.IsNullOrWhiteSpace(gameId))
                throw new ArgumentException("対局IDが必要です。", nameof(gameId));
            if (!Enum.IsDefined(typeof(PairedEvaluationSeat), seat))
                throw new ArgumentOutOfRangeException(nameof(seat));
            if (outcome.HasValue && !Enum.IsDefined(typeof(PairedEvaluationOutcome), outcome.Value))
                throw new ArgumentOutOfRangeException(nameof(outcome));
            if (isCompleted && isValid && !outcome.HasValue)
                throw new ArgumentException("正常完了対局には勝敗または引き分けが必要です。", nameof(outcome));
            if (!isCompleted && isValid)
                throw new ArgumentException("未完了対局を正常扱いにはできません。", nameof(isValid));

            PairId = pairId;
            GameId = gameId;
            Seat = seat;
            Outcome = outcome;
            IsCompleted = isCompleted;
            IsValid = isValid;
            GameFingerprint = gameFingerprint ?? string.Empty;
            IllegalMoveDetected = illegalMoveDetected;
            SearchFailureDetected = searchFailureDetected;
            ModelLoadFailureDetected = modelLoadFailureDetected;
            FallbackDetected = fallbackDetected;
            AbnormalTerminationDetected = abnormalTerminationDetected;
        }

        internal static PairedEvaluationGameObservation FromRecord(PairedEvaluationGameRecord record)
        {
            if (record == null) throw new ArgumentNullException(nameof(record));
            PairedEvaluationOutcome? outcome = !record.Winner.HasValue
                ? (record.IsValid ? (PairedEvaluationOutcome?)PairedEvaluationOutcome.Draw : null)
                : record.CandidateWon
                    ? PairedEvaluationOutcome.CandidateWin
                    : PairedEvaluationOutcome.IncumbentWin;
            var fingerprint = new StringBuilder();
            foreach (PairedEvaluationMoveRecord move in record.Moves)
            {
                fingerprint.Append(move.Player ? '2' : '1').Append(':')
                    .Append(PairedEvaluationOpening.MoveKey(move.Move)).Append('\n');
            }
            return new PairedEvaluationGameObservation(
                record.Specification.PairId,
                record.Specification.GameId,
                record.Specification.Seat,
                outcome,
                record.Status != GameStatus.InProgress,
                record.IsValid,
                PairedEvaluationHash.Text(fingerprint.ToString()),
                record.IllegalMoveDetected,
                record.SearchFailureDetected,
                record.ModelLoadFailureDetected,
                record.FallbackDetected,
                record.AbnormalTerminationDetected);
        }
    }

    public sealed class PairedEvaluationDatasetIdentity
    {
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

        public PairedEvaluationDatasetIdentity(
            string evaluationId,
            string candidateModelId,
            string candidateModelSha256,
            string incumbentModelId,
            string incumbentModelSha256,
            string suiteId,
            string suiteSha256,
            string seedManifestSha256,
            string searchProfileId,
            string searchProfileSha256)
        {
            EvaluationId = Require(evaluationId, nameof(evaluationId));
            CandidateModelId = Require(candidateModelId, nameof(candidateModelId));
            CandidateModelSha256 = Require(candidateModelSha256, nameof(candidateModelSha256));
            IncumbentModelId = Require(incumbentModelId, nameof(incumbentModelId));
            IncumbentModelSha256 = Require(incumbentModelSha256, nameof(incumbentModelSha256));
            SuiteId = Require(suiteId, nameof(suiteId));
            SuiteSha256 = Require(suiteSha256, nameof(suiteSha256));
            SeedManifestSha256 = Require(seedManifestSha256, nameof(seedManifestSha256));
            SearchProfileId = Require(searchProfileId, nameof(searchProfileId));
            SearchProfileSha256 = Require(searchProfileSha256, nameof(searchProfileSha256));
        }

        private static string Require(string value, string name)
        {
            if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("値が必要です。", name);
            return value;
        }
    }

    public sealed class PairedEvaluationDataset
    {
        private readonly List<string> expectedPairIds;
        private readonly List<PairedEvaluationGameObservation> games;
        private readonly List<int> matchSeeds;

        public PairedEvaluationDatasetIdentity Identity { get; }
        public IReadOnlyList<string> ExpectedPairIds => expectedPairIds;
        public IReadOnlyList<PairedEvaluationGameObservation> Games => games;
        public IReadOnlyList<int> MatchSeeds => matchSeeds;

        public PairedEvaluationDataset(
            PairedEvaluationDatasetIdentity identity,
            IEnumerable<string> expectedPairIds,
            IEnumerable<PairedEvaluationGameObservation> games,
            IEnumerable<int> matchSeeds = null)
        {
            Identity = identity ?? throw new ArgumentNullException(nameof(identity));
            this.expectedPairIds = new List<string>(expectedPairIds ?? throw new ArgumentNullException(nameof(expectedPairIds)));
            this.games = new List<PairedEvaluationGameObservation>(games ?? throw new ArgumentNullException(nameof(games)));
            this.matchSeeds = matchSeeds == null ? new List<int>() : new List<int>(matchSeeds);
            if (this.expectedPairIds.Count == 0)
                throw new ArgumentException("予定ペアIDは空にできません。", nameof(expectedPairIds));
            var unique = new HashSet<string>(StringComparer.Ordinal);
            foreach (string id in this.expectedPairIds)
            {
                if (string.IsNullOrWhiteSpace(id) || !unique.Add(id))
                    throw new InvalidDataException("予定ペアIDが空または重複しています。");
            }
            if (this.matchSeeds.Count != 0)
            {
                if (this.matchSeeds.Count != this.expectedPairIds.Count)
                    throw new InvalidDataException("評価シード数が予定ペア数と一致しません。");
                if (new HashSet<int>(this.matchSeeds).Count != this.matchSeeds.Count)
                    throw new InvalidDataException("評価シードが重複しています。");
            }
        }

        public static PairedEvaluationDataset FromResult(PairedEvaluationResult result)
        {
            if (result == null) throw new ArgumentNullException(nameof(result));
            PairedEvaluationDefinition definition = result.Definition;
            IReadOnlyList<PairedEvaluationPairSpecification> specifications =
                definition.CreatePairSpecifications();
            var seedManifest = new StringBuilder();
            var pairIds = new List<string>(specifications.Count);
            var matchSeeds = new List<int>(specifications.Count);
            foreach (PairedEvaluationPairSpecification pair in specifications)
            {
                pairIds.Add(pair.PairId);
                matchSeeds.Add(pair.CandidateFirstGame.MatchSeed);
                seedManifest.Append(pair.PairId).Append('|')
                    .Append(pair.CandidateFirstGame.Opening.OpeningSha256).Append('|')
                    .Append(pair.CandidateFirstGame.MatchSeed).Append('\n');
            }
            var observations = new List<PairedEvaluationGameObservation>(result.GameCount);
            foreach (PairedEvaluationPairRecord pair in result.Pairs)
            {
                observations.Add(PairedEvaluationGameObservation.FromRecord(pair.CandidateFirstGame));
                observations.Add(PairedEvaluationGameObservation.FromRecord(pair.CandidateSecondGame));
            }
            return new PairedEvaluationDataset(
                new PairedEvaluationDatasetIdentity(
                    definition.EvaluationId,
                    definition.Candidate.ModelId,
                    definition.Candidate.FileSha256,
                    definition.Incumbent.ModelId,
                    definition.Incumbent.FileSha256,
                    definition.Suite.SuiteId,
                    definition.Suite.SuiteSha256,
                    PairedEvaluationHash.Text(seedManifest.ToString()),
                    definition.SearchProfile.ProfileId,
                    definition.SearchProfile.SettingsSha256),
                pairIds,
                observations,
                matchSeeds);
        }
    }

    public sealed class PairedEvaluationPairScore
    {
        public string PairId { get; }
        public double CandidatePlayer1Score { get; }
        public double CandidatePlayer2Score { get; }
        public double PairScore => (CandidatePlayer1Score + CandidatePlayer2Score) / 2d;
        public double CenteredEffect => PairScore - 0.5d;

        internal PairedEvaluationPairScore(string pairId, double player1Score, double player2Score)
        {
            PairId = pairId;
            CandidatePlayer1Score = player1Score;
            CandidatePlayer2Score = player2Score;
        }
    }

    public sealed class PairedEvaluationSummary
    {
        private readonly List<PairedEvaluationPairScore> completePairScores;
        private readonly List<int> matchSeeds;

        public PairedEvaluationDatasetIdentity Identity { get; }
        public int ExpectedPairCount { get; }
        public int ObservedPairCount { get; }
        public int CompletePairCount => completePairScores.Count;
        public int IncompletePairCount { get; }
        public int ExpectedGameCount => ExpectedPairCount * 2;
        public int ObservedGameCount { get; }
        public int CompletedGameCount { get; }
        public int ValidCompletedGameCount { get; }
        public int CandidateWins { get; }
        public int IncumbentWins { get; }
        public int Draws { get; }
        public double CandidateScore { get; }
        public double CandidateWinRate => ValidCompletedGameCount == 0
            ? 0d
            : CandidateScore / ValidCompletedGameCount;
        public int CandidateTwoWinPairs { get; }
        public int SplitPairs { get; }
        public int CandidateTwoLossPairs { get; }
        public int OtherPairResults { get; }
        public int CandidatePlayer1Wins { get; }
        public int CandidatePlayer1Losses { get; }
        public int CandidatePlayer1Draws { get; }
        public int CandidatePlayer2Wins { get; }
        public int CandidatePlayer2Losses { get; }
        public int CandidatePlayer2Draws { get; }
        public int DistinctGameCount { get; }
        public int AbnormalGameCount { get; }
        public int IllegalMoveCount { get; }
        public int SearchFailureCount { get; }
        public int ModelLoadFailureCount { get; }
        public int FallbackCount { get; }
        public int AbnormalTerminationCount { get; }
        public bool AllPairsCompleteAndValid => IncompletePairCount == 0
            && CompletePairCount == ExpectedPairCount
            && ObservedGameCount == ExpectedGameCount
            && ValidCompletedGameCount == ExpectedGameCount
            && AbnormalGameCount == 0;
        public IReadOnlyList<PairedEvaluationPairScore> CompletePairScores => completePairScores;
        public IReadOnlyList<int> MatchSeeds => matchSeeds;

        internal PairedEvaluationSummary(
            PairedEvaluationDatasetIdentity identity,
            int expectedPairCount,
            int observedPairCount,
            int incompletePairCount,
            int observedGameCount,
            int completedGameCount,
            int validCompletedGameCount,
            int candidateWins,
            int incumbentWins,
            int draws,
            double candidateScore,
            int candidateTwoWinPairs,
            int splitPairs,
            int candidateTwoLossPairs,
            int otherPairResults,
            int candidatePlayer1Wins,
            int candidatePlayer1Losses,
            int candidatePlayer1Draws,
            int candidatePlayer2Wins,
            int candidatePlayer2Losses,
            int candidatePlayer2Draws,
            int distinctGameCount,
            int abnormalGameCount,
            int illegalMoveCount,
            int searchFailureCount,
            int modelLoadFailureCount,
            int fallbackCount,
            int abnormalTerminationCount,
            List<PairedEvaluationPairScore> completePairScores,
            IEnumerable<int> matchSeeds)
        {
            Identity = identity;
            ExpectedPairCount = expectedPairCount;
            ObservedPairCount = observedPairCount;
            IncompletePairCount = incompletePairCount;
            ObservedGameCount = observedGameCount;
            CompletedGameCount = completedGameCount;
            ValidCompletedGameCount = validCompletedGameCount;
            CandidateWins = candidateWins;
            IncumbentWins = incumbentWins;
            Draws = draws;
            CandidateScore = candidateScore;
            CandidateTwoWinPairs = candidateTwoWinPairs;
            SplitPairs = splitPairs;
            CandidateTwoLossPairs = candidateTwoLossPairs;
            OtherPairResults = otherPairResults;
            CandidatePlayer1Wins = candidatePlayer1Wins;
            CandidatePlayer1Losses = candidatePlayer1Losses;
            CandidatePlayer1Draws = candidatePlayer1Draws;
            CandidatePlayer2Wins = candidatePlayer2Wins;
            CandidatePlayer2Losses = candidatePlayer2Losses;
            CandidatePlayer2Draws = candidatePlayer2Draws;
            DistinctGameCount = distinctGameCount;
            AbnormalGameCount = abnormalGameCount;
            IllegalMoveCount = illegalMoveCount;
            SearchFailureCount = searchFailureCount;
            ModelLoadFailureCount = modelLoadFailureCount;
            FallbackCount = fallbackCount;
            AbnormalTerminationCount = abnormalTerminationCount;
            this.completePairScores = completePairScores;
            this.matchSeeds = new List<int>(matchSeeds ?? Array.Empty<int>());
        }
    }

    public sealed class PairedBootstrapInterval
    {
        public double Lower { get; }
        public double Upper { get; }
        public double ConfidenceLevel { get; }
        public int ResampleCount { get; }
        public int Seed { get; }
        public string Method => "paired-percentile-bootstrap-v1";

        internal PairedBootstrapInterval(
            double lower,
            double upper,
            double confidenceLevel,
            int resampleCount,
            int seed)
        {
            Lower = lower;
            Upper = upper;
            ConfidenceLevel = confidenceLevel;
            ResampleCount = resampleCount;
            Seed = seed;
        }
    }

    public sealed class PairedRandomizationTestResult
    {
        public const string NullHypothesis =
            "組内で候補・現行ラベルを交換しても候補の平均得点は変わらない。";
        public const string AlternativeHypothesis =
            "候補の平均得点は現行より高い。";

        public double OneSidedPValue { get; }
        public double ObservedMeanDifference { get; }
        public int InformativePairCount { get; }
        public int TiedPairCount { get; }
        public string Method => "exact-paired-sign-flip-dynamic-programming-v1";

        internal PairedRandomizationTestResult(
            double pValue,
            double observedMeanDifference,
            int informativePairCount,
            int tiedPairCount)
        {
            OneSidedPValue = pValue;
            ObservedMeanDifference = observedMeanDifference;
            InformativePairCount = informativePairCount;
            TiedPairCount = tiedPairCount;
        }
    }

    public static class PairedEvaluationStatistics
    {
        public const int DefaultBootstrapResampleCount = 100000;
        public const double DefaultConfidenceLevel = 0.95d;

        public static PairedEvaluationSummary BuildSummary(PairedEvaluationDataset dataset)
        {
            if (dataset == null) throw new ArgumentNullException(nameof(dataset));
            var expected = new HashSet<string>(dataset.ExpectedPairIds, StringComparer.Ordinal);
            var gameIds = new HashSet<string>(StringComparer.Ordinal);
            var groups = new Dictionary<string, List<PairedEvaluationGameObservation>>(StringComparer.Ordinal);
            var fingerprints = new HashSet<string>(StringComparer.Ordinal);
            int completed = 0;
            int validCompleted = 0;
            int candidateWins = 0;
            int incumbentWins = 0;
            int draws = 0;
            double candidateScore = 0d;
            int abnormal = 0;
            int illegal = 0;
            int searchFailure = 0;
            int modelFailure = 0;
            int fallback = 0;
            int abnormalTermination = 0;
            int p1Wins = 0;
            int p1Losses = 0;
            int p1Draws = 0;
            int p2Wins = 0;
            int p2Losses = 0;
            int p2Draws = 0;

            foreach (PairedEvaluationGameObservation game in dataset.Games)
            {
                if (game == null) throw new InvalidDataException("対局観測にnullがあります。");
                if (!expected.Contains(game.PairId))
                    throw new InvalidDataException("予定にないペアIDがあります: " + game.PairId);
                if (!gameIds.Add(game.GameId))
                    throw new InvalidDataException("対局IDが重複しています: " + game.GameId);
                if (!groups.TryGetValue(game.PairId, out List<PairedEvaluationGameObservation> list))
                {
                    list = new List<PairedEvaluationGameObservation>();
                    groups.Add(game.PairId, list);
                }
                list.Add(game);
                if (!string.IsNullOrEmpty(game.GameFingerprint)) fingerprints.Add(game.GameFingerprint);
                if (game.IsCompleted) completed++;
                if (!game.IsValid) abnormal++;
                if (game.IllegalMoveDetected) illegal++;
                if (game.SearchFailureDetected) searchFailure++;
                if (game.ModelLoadFailureDetected) modelFailure++;
                if (game.FallbackDetected) fallback++;
                if (game.AbnormalTerminationDetected) abnormalTermination++;
                if (!game.IsCompleted || !game.IsValid || !game.Outcome.HasValue) continue;

                validCompleted++;
                switch (game.Outcome.Value)
                {
                    case PairedEvaluationOutcome.CandidateWin:
                        candidateWins++;
                        candidateScore += 1d;
                        if (game.Seat == PairedEvaluationSeat.CandidatePlayer1) p1Wins++; else p2Wins++;
                        break;
                    case PairedEvaluationOutcome.IncumbentWin:
                        incumbentWins++;
                        if (game.Seat == PairedEvaluationSeat.CandidatePlayer1) p1Losses++; else p2Losses++;
                        break;
                    default:
                        draws++;
                        candidateScore += 0.5d;
                        if (game.Seat == PairedEvaluationSeat.CandidatePlayer1) p1Draws++; else p2Draws++;
                        break;
                }
            }

            int incomplete = 0;
            int sweeps = 0;
            int splits = 0;
            int losses = 0;
            int other = 0;
            var scores = new List<PairedEvaluationPairScore>();
            foreach (string pairId in dataset.ExpectedPairIds)
            {
                if (!groups.TryGetValue(pairId, out List<PairedEvaluationGameObservation> pairGames))
                {
                    incomplete++;
                    continue;
                }
                if (pairGames.Count > 2)
                    throw new InvalidDataException("1ペアに3局以上あります: " + pairId);
                PairedEvaluationGameObservation first = pairGames.FirstOrDefault(
                    x => x.Seat == PairedEvaluationSeat.CandidatePlayer1);
                PairedEvaluationGameObservation second = pairGames.FirstOrDefault(
                    x => x.Seat == PairedEvaluationSeat.CandidatePlayer2);
                if (pairGames.Count == 2
                    && (pairGames.Count(x => x.Seat == PairedEvaluationSeat.CandidatePlayer1) != 1
                        || pairGames.Count(x => x.Seat == PairedEvaluationSeat.CandidatePlayer2) != 1))
                {
                    throw new InvalidDataException("ペア内の先後席が重複しています: " + pairId);
                }
                if (first == null || second == null)
                {
                    incomplete++;
                    continue;
                }
                if (!first.IsCompleted || !second.IsCompleted
                    || !first.IsValid || !second.IsValid
                    || !first.Outcome.HasValue || !second.Outcome.HasValue)
                {
                    incomplete++;
                    continue;
                }

                double firstScore = Score(first.Outcome.Value);
                double secondScore = Score(second.Outcome.Value);
                scores.Add(new PairedEvaluationPairScore(pairId, firstScore, secondScore));
                if (first.Outcome == PairedEvaluationOutcome.CandidateWin
                    && second.Outcome == PairedEvaluationOutcome.CandidateWin) sweeps++;
                else if (first.Outcome == PairedEvaluationOutcome.IncumbentWin
                    && second.Outcome == PairedEvaluationOutcome.IncumbentWin) losses++;
                else if ((first.Outcome == PairedEvaluationOutcome.CandidateWin
                        && second.Outcome == PairedEvaluationOutcome.IncumbentWin)
                    || (first.Outcome == PairedEvaluationOutcome.IncumbentWin
                        && second.Outcome == PairedEvaluationOutcome.CandidateWin)) splits++;
                else other++;
            }

            return new PairedEvaluationSummary(
                dataset.Identity,
                dataset.ExpectedPairIds.Count,
                groups.Count,
                incomplete,
                dataset.Games.Count,
                completed,
                validCompleted,
                candidateWins,
                incumbentWins,
                draws,
                candidateScore,
                sweeps,
                splits,
                losses,
                other,
                p1Wins,
                p1Losses,
                p1Draws,
                p2Wins,
                p2Losses,
                p2Draws,
                fingerprints.Count,
                abnormal,
                illegal,
                searchFailure,
                modelFailure,
                fallback,
                abnormalTermination,
                scores,
                dataset.MatchSeeds);
        }

        public static PairedBootstrapInterval BootstrapInterval(
            PairedEvaluationSummary summary,
            int resampleCount = DefaultBootstrapResampleCount,
            int seed = 20261126,
            double confidenceLevel = DefaultConfidenceLevel)
        {
            RequireComplete(summary);
            if (resampleCount <= 0) throw new ArgumentOutOfRangeException(nameof(resampleCount));
            if (confidenceLevel <= 0d || confidenceLevel >= 1d
                || double.IsNaN(confidenceLevel) || double.IsInfinity(confidenceLevel))
                throw new ArgumentOutOfRangeException(nameof(confidenceLevel));

            int pairCount = summary.CompletePairScores.Count;
            var random = new DeterministicRandom(seed);
            var estimates = new double[resampleCount];
            for (int sample = 0; sample < resampleCount; sample++)
            {
                double total = 0d;
                for (int draw = 0; draw < pairCount; draw++)
                    total += summary.CompletePairScores[random.Next(pairCount)].PairScore;
                estimates[sample] = total / pairCount;
            }
            Array.Sort(estimates);
            double tail = (1d - confidenceLevel) / 2d;
            return new PairedBootstrapInterval(
                Percentile(estimates, tail),
                Percentile(estimates, 1d - tail),
                confidenceLevel,
                resampleCount,
                seed);
        }

        public static PairedRandomizationTestResult ExactRandomizationOneSidedP(
            PairedEvaluationSummary summary)
        {
            RequireComplete(summary);
            var magnitudes = new List<int>();
            int observedUnits = 0;
            int tied = 0;
            foreach (PairedEvaluationPairScore pair in summary.CompletePairScores)
            {
                int units = (int)Math.Round(pair.CenteredEffect * 4d, MidpointRounding.AwayFromZero);
                observedUnits += units;
                if (units == 0) tied++; else magnitudes.Add(Math.Abs(units));
            }

            var probabilities = new Dictionary<int, double> { { 0, 1d } };
            foreach (int magnitude in magnitudes)
            {
                var next = new Dictionary<int, double>();
                foreach (KeyValuePair<int, double> item in probabilities)
                {
                    AddProbability(next, item.Key + magnitude, item.Value * 0.5d);
                    AddProbability(next, item.Key - magnitude, item.Value * 0.5d);
                }
                probabilities = next;
            }
            double pValue = 0d;
            foreach (KeyValuePair<int, double> item in probabilities)
            {
                if (item.Key >= observedUnits) pValue += item.Value;
            }
            if (pValue > 1d) pValue = 1d;
            return new PairedRandomizationTestResult(
                pValue,
                summary.CandidateWinRate - 0.5d,
                magnitudes.Count,
                tied);
        }

        private static void RequireComplete(PairedEvaluationSummary summary)
        {
            if (summary == null) throw new ArgumentNullException(nameof(summary));
            if (!summary.AllPairsCompleteAndValid)
                throw new InvalidOperationException("不完全または異常なペアには推測統計を実行できません。");
        }

        private static double Percentile(double[] sorted, double probability)
        {
            int index = (int)Math.Floor(probability * (sorted.Length - 1));
            if (index < 0) index = 0;
            if (index >= sorted.Length) index = sorted.Length - 1;
            return sorted[index];
        }

        private static double Score(PairedEvaluationOutcome outcome)
        {
            return outcome == PairedEvaluationOutcome.CandidateWin
                ? 1d
                : outcome == PairedEvaluationOutcome.Draw ? 0.5d : 0d;
        }

        private static void AddProbability(Dictionary<int, double> values, int key, double probability)
        {
            values[key] = values.TryGetValue(key, out double current)
                ? current + probability
                : probability;
        }
    }
}
