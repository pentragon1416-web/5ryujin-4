using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Goryujin.GameCore;

namespace Goryujin.AI
{
    public enum PairedEvaluationSuitePurpose
    {
        Preliminary,
        Confirmation,
        RegressionOnly,
    }

    /// <summary>
    /// モデルに依存しない合法手列から、正式評価の開始局面を復元します。
    /// </summary>
    public sealed class PairedEvaluationOpening
    {
        private readonly List<GameMove> moves;

        public string OpeningId { get; }
        public IReadOnlyList<GameMove> Moves => moves;
        public bool ExpectedCurrentPlayer { get; }
        public string StateSha256 { get; }
        public string MirroredStateSha256 { get; }
        public string DuplicateKey { get; }
        public string LegalMovesSha256 { get; }
        public string OpeningSha256 { get; }

        public PairedEvaluationOpening(
            string openingId,
            IEnumerable<GameMove> moves,
            bool expectedCurrentPlayer,
            GameRules rules = null)
        {
            if (string.IsNullOrWhiteSpace(openingId))
                throw new ArgumentException("開始局面IDが必要です。", nameof(openingId));

            OpeningId = openingId;
            this.moves = new List<GameMove>(moves ?? throw new ArgumentNullException(nameof(moves)));
            if (this.moves.Count == 0)
                throw new ArgumentException("開始局面には1手以上の手順が必要です。", nameof(moves));

            foreach (GameMove move in this.moves)
            {
                if (move == null) throw new ArgumentException("開始手順にnullがあります。", nameof(moves));
                if (move.IsPass || move.PieceType == PieceType.td)
                {
                    throw new ArgumentException(
                        "評価開始手順にパスまたはTouchdownは使用できません。",
                        nameof(moves));
                }
            }

            ExpectedCurrentPlayer = expectedCurrentPlayer;
            GameState state = ReplayCore(rules ?? new GameRules());
            if (state.CurrentPlayer != ExpectedCurrentPlayer)
                throw new InvalidOperationException("開始局面の手番が指定値と一致しません。");
            if (state.IsFinished)
                throw new InvalidOperationException("終局済みの局面は評価開始局面にできません。");

            var validationRules = rules ?? new GameRules();
            RequireNormalPlacement(validationRules, state, false);
            RequireNormalPlacement(validationRules, state, true);

            StateSha256 = PairedEvaluationHash.Text(BuildStateCanonical(state, mirrored: false));
            MirroredStateSha256 = PairedEvaluationHash.Text(BuildStateCanonical(state, mirrored: true));
            DuplicateKey = string.CompareOrdinal(StateSha256, MirroredStateSha256) <= 0
                ? StateSha256
                : MirroredStateSha256;
            LegalMovesSha256 = PairedEvaluationHash.Text(
                BuildLegalMovesCanonical(validationRules.GetLegalMoves(state)));
            OpeningSha256 = PairedEvaluationHash.Text(BuildOpeningCanonical());
        }

        public GameState Replay(GameRules rules = null)
        {
            GameState state = ReplayCore(rules ?? new GameRules());
            string stateHash = PairedEvaluationHash.Text(BuildStateCanonical(state, mirrored: false));
            if (!string.Equals(stateHash, StateSha256, StringComparison.Ordinal))
                throw new InvalidOperationException("開始局面の再生結果SHA-256が変化しました。");
            return state;
        }

        private GameState ReplayCore(GameRules rules)
        {
            var state = new GameState();
            for (int i = 0; i < moves.Count; i++)
            {
                GameMove move = moves[i];
                if (!Contains(rules.GetLegalMoves(state), move))
                    throw new InvalidOperationException($"開始手順{i + 1}手目が合法手ではありません: {move}");
                if (!rules.TryApplyMove(state, move, out GameResult result))
                {
                    throw new InvalidOperationException(
                        $"開始手順{i + 1}手目の適用に失敗しました: {result.RejectionReason}");
                }
                if (state.IsFinished && i + 1 < moves.Count)
                    throw new InvalidOperationException("開始手順の途中で終局しました。");
            }
            return state;
        }

        private string BuildOpeningCanonical()
        {
            var builder = new StringBuilder();
            builder.Append("format=paired-opening-v1\n");
            builder.Append("rules=").Append(GameState.RulesVersion).Append('\n');
            builder.Append("id=").Append(OpeningId).Append('\n');
            builder.Append("expectedPlayer=").Append(ExpectedCurrentPlayer ? '2' : '1').Append('\n');
            for (int i = 0; i < moves.Count; i++)
            {
                builder.Append(i + 1).Append('=').Append(MoveKey(moves[i])).Append('\n');
            }
            builder.Append("stateSha256=").Append(StateSha256).Append('\n');
            builder.Append("legalMovesSha256=").Append(LegalMovesSha256).Append('\n');
            return builder.ToString();
        }

        internal static string BuildStateCanonical(GameState state, bool mirrored)
        {
            var builder = new StringBuilder(16384);
            builder.Append("rules=").Append(GameState.RulesVersion).Append('\n');
            builder.Append("currentPlayer=").Append(state.CurrentPlayer ? '2' : '1').Append('\n');
            builder.Append("moveCount=").Append(state.MoveCount).Append('\n');
            builder.Append("passes=").Append(state.ConsecutivePasses).Append('\n');
            builder.Append("p1Reach=").Append(state.Player1ReachY).Append('\n');
            builder.Append("p2Reach=").Append(state.Player2ReachY).Append('\n');
            builder.Append("status=").Append(state.Status).Append('\n');
            builder.Append("termination=").Append(state.TerminationReason).Append('\n');

            foreach (PieceType type in PieceShapeCatalog.NormalPieceTypes)
            {
                builder.Append("stock1:").Append(type).Append('=')
                    .Append(state.GetRemainingPieces(false, type)).Append('\n');
                builder.Append("stock2:").Append(type).Append('=')
                    .Append(state.GetRemainingPieces(true, type)).Append('\n');
            }

            for (int y = 0; y < GameState.BoardHeight; y++)
            {
                for (int x = 0; x < GameState.BoardWidth; x++)
                {
                    int sourceX = mirrored ? (GameState.BoardWidth - 1) - x : x;
                    if (state.TryGetCell(sourceX, y, out BoardCell cell))
                    {
                        builder.Append("cell:").Append(x).Append(',').Append(y).Append('=')
                            .Append(cell.Player ? '2' : '1').Append(',').Append(cell.DragonId).Append('\n');
                    }
                }
            }

            var magnets = new List<string>();
            foreach (MagnetInfo magnet in state.GetMagnets())
            {
                int x2 = mirrored
                    ? ((GameState.BoardWidth - 1) * 2) - magnet.Position.X2
                    : magnet.Position.X2;
                magnets.Add(string.Format(
                    CultureInfo.InvariantCulture,
                    "magnet:{0},{1}={2},{3}",
                    x2,
                    magnet.Position.Y2,
                    magnet.Player ? 2 : 1,
                    magnet.DragonId));
            }
            magnets.Sort(StringComparer.Ordinal);
            foreach (string magnet in magnets) builder.Append(magnet).Append('\n');
            return builder.ToString();
        }

        internal static string BuildLegalMovesCanonical(IReadOnlyList<GameMove> legalMoves)
        {
            var keys = new List<string>(legalMoves.Count);
            foreach (GameMove move in legalMoves) keys.Add(MoveKey(move));
            keys.Sort(StringComparer.Ordinal);
            return string.Join("\n", keys) + "\n";
        }

        internal static string MoveKey(GameMove move)
        {
            return move.IsPass
                ? "pass"
                : string.Format(
                    CultureInfo.InvariantCulture,
                    "place:{0}:{1}:{2}:{3}",
                    move.PieceType,
                    move.Orientation,
                    move.X,
                    move.Y);
        }

        private static void RequireNormalPlacement(GameRules rules, GameState state, bool player)
        {
            foreach (GameMove move in rules.GetLegalMoves(state, player))
            {
                if (!move.IsPass && move.PieceType != PieceType.td) return;
            }
            throw new InvalidOperationException(
                $"Player {(player ? 2 : 1)}に通常配置の合法手がありません。");
        }

        private static bool Contains(IReadOnlyList<GameMove> moves, GameMove selected)
        {
            foreach (GameMove move in moves)
            {
                if (move.Equals(selected)) return true;
            }
            return false;
        }
    }

    public sealed class PairedEvaluationOpeningCase
    {
        public PairedEvaluationOpening Opening { get; }
        public int MatchSeed { get; }

        public PairedEvaluationOpeningCase(PairedEvaluationOpening opening, int matchSeed)
        {
            Opening = opening ?? throw new ArgumentNullException(nameof(opening));
            MatchSeed = matchSeed;
        }
    }

    /// <summary>
    /// 予備評価、確認評価、回帰確認を相互に混在させない開始局面群です。
    /// </summary>
    public sealed class PairedEvaluationOpeningSuite
    {
        private readonly List<PairedEvaluationOpeningCase> cases;

        public string SuiteId { get; }
        public PairedEvaluationSuitePurpose Purpose { get; }
        public int MasterSeed { get; }
        public IReadOnlyList<PairedEvaluationOpeningCase> Cases => cases;
        public string SuiteSha256 { get; }

        public PairedEvaluationOpeningSuite(
            string suiteId,
            PairedEvaluationSuitePurpose purpose,
            int masterSeed,
            IEnumerable<PairedEvaluationOpeningCase> cases)
        {
            if (string.IsNullOrWhiteSpace(suiteId))
                throw new ArgumentException("局面スイートIDが必要です。", nameof(suiteId));
            if (!Enum.IsDefined(typeof(PairedEvaluationSuitePurpose), purpose))
                throw new ArgumentOutOfRangeException(nameof(purpose));

            SuiteId = suiteId;
            Purpose = purpose;
            MasterSeed = masterSeed;
            this.cases = new List<PairedEvaluationOpeningCase>(
                cases ?? throw new ArgumentNullException(nameof(cases)));
            if (this.cases.Count == 0)
                throw new ArgumentException("局面スイートは空にできません。", nameof(cases));

            var ids = new HashSet<string>(StringComparer.Ordinal);
            var seeds = new HashSet<int>();
            var duplicates = new HashSet<string>(StringComparer.Ordinal);
            foreach (PairedEvaluationOpeningCase item in this.cases)
            {
                if (item == null) throw new ArgumentException("局面スイートにnullがあります。", nameof(cases));
                if (!ids.Add(item.Opening.OpeningId))
                    throw new InvalidOperationException($"開始局面IDが重複しています: {item.Opening.OpeningId}");
                if (!seeds.Add(item.MatchSeed))
                    throw new InvalidOperationException($"評価シードが重複しています: {item.MatchSeed}");
                if (!duplicates.Add(item.Opening.DuplicateKey))
                    throw new InvalidOperationException(
                        $"同一または左右鏡像の開始局面が重複しています: {item.Opening.OpeningId}");
            }

            SuiteSha256 = PairedEvaluationHash.Text(BuildCanonical());
        }

        private string BuildCanonical()
        {
            var builder = new StringBuilder();
            builder.Append("format=paired-opening-suite-v1\n");
            builder.Append("suiteId=").Append(SuiteId).Append('\n');
            builder.Append("purpose=").Append(Purpose).Append('\n');
            builder.Append("masterSeed=").Append(MasterSeed).Append('\n');
            foreach (PairedEvaluationOpeningCase item in cases)
            {
                builder.Append(item.Opening.OpeningId).Append('|')
                    .Append(item.Opening.OpeningSha256).Append('|')
                    .Append(item.MatchSeed).Append('\n');
            }
            return builder.ToString();
        }
    }

    internal static class PairedEvaluationHash
    {
        public static string Text(string value)
        {
            if (value == null) throw new ArgumentNullException(nameof(value));
            using (SHA256 algorithm = SHA256.Create())
            {
                return Hex(algorithm.ComputeHash(Encoding.UTF8.GetBytes(value)));
            }
        }

        public static string File(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                throw new ArgumentException("ファイルパスが必要です。", nameof(path));
            using (var stream = System.IO.File.OpenRead(System.IO.Path.GetFullPath(path)))
            using (SHA256 algorithm = SHA256.Create())
            {
                return Hex(algorithm.ComputeHash(stream));
            }
        }

        private static string Hex(byte[] hash)
        {
            var builder = new StringBuilder(hash.Length * 2);
            foreach (byte item in hash)
                builder.Append(item.ToString("X2", CultureInfo.InvariantCulture));
            return builder.ToString();
        }
    }
}
