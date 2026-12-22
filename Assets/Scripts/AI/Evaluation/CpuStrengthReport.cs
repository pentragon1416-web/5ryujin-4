using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace Goryujin.AI
{
    public static class CpuStrengthReport
    {
        private static string Percent(double rate)
        {
            return (rate * 100).ToString("0.0", CultureInfo.InvariantCulture) + "%";
        }

        public static string Format(PairedEvaluationSummary summary)
        {
            if (summary == null) throw new ArgumentNullException(nameof(summary));
            if (!summary.AllPairsCompleteAndValid || summary.Draws != 0 ||
                summary.ValidCompletedGameCount < CpuStrengthEvaluator.MinimumGames ||
                summary.FallbackCount + summary.IllegalMoveCount + summary.SearchFailureCount +
                summary.ModelLoadFailureCount + summary.AbnormalTerminationCount != 0)
                throw new InvalidDataException("正常に終了した先後交代の対局がそろっていません。");

            int pairs = summary.CompletePairCount;
            var interval = PairedEvaluationStatistics.BootstrapInterval(summary);
            double lower = interval.Lower;
            double upper = interval.Upper;
            string method = "同じ序盤の2局を1組として、10万回の再抽出で推定しました。";
            // 全組が同じ得点のときは再抽出の幅がゼロになるため、有界な組得点の保守的な範囲を使う。
            if (lower == upper)
            {
                double radius = Math.Sqrt(Math.Log(40d) / (2d * pairs));
                lower = Math.Max(0d, summary.CandidateWinRate - radius);
                upper = Math.Min(1d, summary.CandidateWinRate + radius);
                method = "再抽出で幅が出ないため、ヘフディングの不等式で広めに推定しました。";
            }
            string verdict = lower > 0.5d
                ? "この条件では、モデルありの方が強いという結果です。"
                : upper < 0.5d
                    ? "この条件では、従来MCTSの方が強いという結果です。"
                    : "信頼区間が50%を含むため、どちらが強いかはまだ判断できません。";
            return $"HARD　{summary.Identity.CandidateModelId} 対 従来MCTS（モデルなし）\n" +
                $"モデル側の成績　{pairs * 2}局（{pairs}組）　{summary.CandidateWins}勝 {summary.IncumbentWins}敗\n" +
                $"勝率　{Percent(summary.CandidateWinRate)}　　95%信頼区間　{Percent(lower)} ～ {Percent(upper)}\n" +
                $"先手勝率　{Percent((double)summary.CandidatePlayer1Wins / pairs)}　　" +
                $"後手勝率　{Percent((double)summary.CandidatePlayer2Wins / pairs)}\n" +
                $"2勝 {summary.CandidateTwoWinPairs}組　1勝1敗 {summary.SplitPairs}組　2敗 {summary.CandidateTwoLossPairs}組\n\n" +
                verdict + "\n" + method;
        }

        public static string SaveNew(string projectRoot, PairedEvaluationSummary summary, string report)
        {
            string directory = Path.Combine(projectRoot, "TestResults", "CpuStrength");
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, $"hard-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.txt");
            using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
            using (var writer = new StreamWriter(file, new UTF8Encoding(true)))
            {
                writer.WriteLine(report);
                writer.WriteLine();
                writer.WriteLine("探索設定　" + summary.Identity.SearchProfileId);
                writer.WriteLine("基準CPU　" + summary.Identity.IncumbentModelId);
                writer.WriteLine("モデル SHA-256　" + summary.Identity.CandidateModelSha256);
                writer.WriteLine("序盤 SHA-256　" + summary.Identity.SuiteSha256);
                writer.WriteLine("序盤の乱数シード　" + EvaluationOpeningGenerator.MasterSeed);
                writer.WriteLine("序盤番号\t対局シード\tモデル先手\tモデル後手");
                for (int i = 0; i < summary.CompletePairCount; i++)
                {
                    var pair = summary.CompletePairScores[i];
                    string first = pair.CandidatePlayer1Score == 1d ? "勝" : "敗";
                    string second = pair.CandidatePlayer2Score == 1d ? "勝" : "敗";
                    writer.WriteLine($"{pair.PairId}\t{summary.MatchSeeds[i]}\t{first}\t{second}");
                }
            }
            return path;
        }
    }
}
