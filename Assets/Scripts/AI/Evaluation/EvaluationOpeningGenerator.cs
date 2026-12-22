using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Goryujin.GameCore;

namespace Goryujin.AI
{
    public static class EvaluationOpeningGenerator
    {
        // NORMALの確認用局面を使わず、モデルや評価結果に依存しない手順で各側2手ずつ置く。
        public const int MasterSeed = 20261222;
        public const int OpeningMoves = 4;

        public static PairedEvaluationOpeningSuite Generate(int pairCount, CancellationToken cancellation = default)
        {
            if (pairCount <= 0) throw new ArgumentOutOfRangeException(nameof(pairCount));
            var random = new DeterministicRandom(MasterSeed);
            var rules = new GameRules();
            var unique = new HashSet<string>();
            var cases = new List<PairedEvaluationOpeningCase>();
            while (cases.Count < pairCount)
            {
                cancellation.ThrowIfCancellationRequested();
                var state = new GameState();
                var moves = new List<GameMove>();
                for (int ply = 0; ply < OpeningMoves; ply++)
                {
                    var legal = rules.GetLegalMoves(state)
                        .Where(move => !move.IsPass && move.PieceType != PieceType.td).ToList();
                    if (legal.Count == 0) throw new InvalidOperationException("序盤の合法手がありません。");
                    GameMove move = legal[random.NextForSampling(legal.Count)];
                    if (!rules.TryApplyMove(state, move, out GameResult result))
                        throw new InvalidOperationException("序盤の生成に失敗しました。" + result.RejectionReason);
                    moves.Add(move);
                }
                var opening = new PairedEvaluationOpening($"hard-{cases.Count + 1:D4}", moves, false, rules);
                if (unique.Add(opening.DuplicateKey))
                    cases.Add(new PairedEvaluationOpeningCase(opening, 610000000 + cases.Count));
            }
            return new PairedEvaluationOpeningSuite("hard-strength-v1",
                PairedEvaluationSuitePurpose.Confirmation, MasterSeed, cases);
        }
    }
}
