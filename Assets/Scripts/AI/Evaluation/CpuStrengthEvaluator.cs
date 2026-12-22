using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Goryujin.AI
{
    /// <summary>学習・採用処理を呼ばない、モデル対HARD基準CPUの測定。</summary>
    public static class CpuStrengthEvaluator
    {
        public const int MinimumGames = 200;

        public static PairedEvaluationSummary Run(
            string modelPath, int gameCount = MinimumGames, int parallelism = 1,
            Action<int> reportCompletedGames = null, CancellationToken cancellation = default)
        {
            if (gameCount < MinimumGames || gameCount % 2 != 0)
                throw new ArgumentOutOfRangeException(nameof(gameCount), "200以上の偶数を指定してください。");
            if (parallelism < 1) throw new ArgumentOutOfRangeException(nameof(parallelism));

            cancellation.ThrowIfCancellationRequested();
            string hash = PairedEvaluationHash.File(modelPath);
            var model = PolicyValueModel.Load(modelPath);
            if (!model.VerifyEmbeddedPrediction(1e-9, out string message))
                throw new InvalidDataException("モデルの照合に失敗しました。" + message);
            EnsureUnchanged(modelPath, hash);

            var suite = EvaluationOpeningGenerator.Generate(gameCount / 2, cancellation);
            var observations = new PairedEvaluationGameObservation[gameCount];
            int completed = 0;
            var progressLock = new object();
            var options = new ParallelOptions
            {
                MaxDegreeOfParallelism = parallelism,
                CancellationToken = cancellation
            };
            // 完了順に左右されないよう、集計位置と乱数を対局番号だけで決める。
            Parallel.For(0, gameCount, options, index =>
            {
                var item = suite.Cases[index / 2];
                bool modelIsSecond = index % 2 == 1;
                var candidate = HardSearchAgentFactory.Create(model);
                var baseline = HardSearchAgentFactory.Create(null);
                var record = new SelfPlayRunner().RunMatch(
                    modelIsSecond ? baseline : candidate, modelIsSecond ? candidate : baseline,
                    item.MatchSeed, item.Opening, cancellation);
                observations[index] = Observe(item, modelIsSecond, record, candidate.IterationCount);
                lock (progressLock)
                {
                    completed++;
                    reportCompletedGames?.Invoke(completed);
                }
            });

            cancellation.ThrowIfCancellationRequested();
            EnsureUnchanged(modelPath, hash);
            var reference = HardSearchAgentFactory.Create(null);
            var seeds = suite.Cases.Select(item => item.MatchSeed).ToArray();
            string profile = $"HARD i{reference.IterationCount} c{reference.CandidateLimit} " +
                $"d{HardSearchAgentFactory.Create(model).RolloutDepth}/{reference.RolloutDepth} " +
                $"arrival={reference.UseArrivalEvaluation} interference={reference.UseArrivalInterference}";
            var identity = new PairedEvaluationDatasetIdentity(
                "hard-strength-v1", model.Id, hash, reference.Id, "no-model",
                suite.SuiteId, suite.SuiteSha256, PairedEvaluationHash.Text(string.Join(",", seeds)),
                profile, PairedEvaluationHash.Text(profile));
            var dataset = new PairedEvaluationDataset(identity,
                suite.Cases.Select(item => item.Opening.OpeningId), observations, seeds);
            return PairedEvaluationStatistics.BuildSummary(dataset);
        }

        private static PairedEvaluationGameObservation Observe(
            PairedEvaluationOpeningCase item, bool modelIsSecond, SelfPlayMatchRecord match, int iterations)
        {
            string pairId = item.Opening.OpeningId;
            string gameId = pairId + (modelIsSecond ? "-P2" : "-P1");
            if (!match.IsValid || !match.Winner.HasValue)
                throw new InvalidDataException($"{gameId} が正常に終了しませんでした。{match.FailureMessage}");
            if (match.Moves.Skip(item.Opening.Moves.Count).Any(m => m.Search?.CompletedIterations != iterations))
                throw new InvalidDataException($"{gameId} の探索回数がHARD設定と一致しません。");

            return new PairedEvaluationGameObservation(pairId, gameId,
                modelIsSecond ? PairedEvaluationSeat.CandidatePlayer2 : PairedEvaluationSeat.CandidatePlayer1,
                match.Winner.Value == modelIsSecond
                    ? PairedEvaluationOutcome.CandidateWin : PairedEvaluationOutcome.IncumbentWin,
                true, true, PairedEvaluationHash.Text(string.Join("\n",
                    match.Moves.Select(m => PairedEvaluationOpening.MoveKey(m.Move)))));
        }

        private static void EnsureUnchanged(string path, string hash)
        {
            if (PairedEvaluationHash.File(path) != hash)
                throw new InvalidDataException("評価中にモデルが変更されたため、測定を中止しました。");
        }
    }
}
