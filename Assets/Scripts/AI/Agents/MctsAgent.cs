using System;
using System.Collections.Generic;
using System.Diagnostics;
using Goryujin.GameCore;

namespace Goryujin.AI
{
    /// <summary>
    /// モンテカルロ木探索で手を選ぶCPUです。モデル未指定時は従来のロールアウトを使います。
    /// 距離評価を有効にすると、ルート候補の探索順と探索優先度へ距離・先着範囲を加えます。
    /// </summary>
    public partial class MctsAgent : IRyujinAgent, ISearchStatisticsProvider
    {
        public const int DefaultIterationCount = 128;
        public const int DefaultRolloutDepth = 8;
        public const int DefaultCandidateLimit = 16;
        public const double DefaultExplorationConstant = 1.4142135623730951d;
        private const double IntermediateTouchdownPriorMultiplier = 0.05d;
        private const double OpeningCenterPolicyWeight = 0.35d;
        private const double OpeningCenterScoreMultiplier = 100d;
        private const int ForkThreatMinimumForwardDepth = GameState.BoardHeight - 10;

        private readonly int iterationCount;
        private readonly int rolloutDepth;
        private readonly int candidateLimit;
        private readonly double explorationConstant;
        private readonly IPolicyValueEvaluator evaluator;
        private readonly bool allowVoluntaryPass;
        private readonly int rootVisitSamplingMoveCount;
        private readonly bool useArrivalEvaluation;
        private readonly bool useArrivalInterference;
        private const double ArrivalExplorationWeight = 0.35d;

        internal virtual bool UsesTrainingCandidates => false;
        public double ExplorationConstant => explorationConstant;
        public bool AllowVoluntaryPass => allowVoluntaryPass;
        public string Id { get; }
        public int IterationCount => iterationCount;
        public int RolloutDepth => rolloutDepth;
        public int CandidateLimit => candidateLimit;
        public IPolicyValueEvaluator Evaluator => evaluator;
        public int RootVisitSamplingMoveCount => rootVisitSamplingMoveCount;
        public bool UseArrivalEvaluation => useArrivalEvaluation;
        public bool UseArrivalInterference => useArrivalEvaluation && useArrivalInterference;
        public int LastArrivalEvaluationCount { get; private set; }
        public MctsSearchStatistics LastSearchStatistics { get; private set; }
        public int TotalSearchCount { get; private set; }
        public long TotalCompletedIterations { get; private set; }
        public long TotalElapsedMilliseconds { get; private set; }

        public MctsAgent(
            int iterationCount = DefaultIterationCount,
            int rolloutDepth = DefaultRolloutDepth,
            int candidateLimit = DefaultCandidateLimit,
            double explorationConstant = DefaultExplorationConstant,
            string id = null,
            IPolicyValueEvaluator evaluator = null,
            bool allowVoluntaryPass = true,
            int rootVisitSamplingMoveCount = 0,
            bool useArrivalEvaluation = false,
            bool useArrivalInterference = true)
        {
            if (iterationCount <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(iterationCount));
            }

            if (rolloutDepth < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(rolloutDepth));
            }

            if (candidateLimit <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(candidateLimit));
            }

            if (double.IsNaN(explorationConstant)
                || double.IsInfinity(explorationConstant)
                || explorationConstant < 0d)
            {
                throw new ArgumentOutOfRangeException(nameof(explorationConstant));
            }

            if (rootVisitSamplingMoveCount < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(rootVisitSamplingMoveCount));
            }

            this.iterationCount = iterationCount;
            this.rolloutDepth = rolloutDepth;
            this.candidateLimit = candidateLimit;
            this.explorationConstant = explorationConstant;
            this.evaluator = evaluator;
            this.allowVoluntaryPass = allowVoluntaryPass;
            this.rootVisitSamplingMoveCount = rootVisitSamplingMoveCount;
            this.useArrivalEvaluation = useArrivalEvaluation;
            this.useArrivalInterference = useArrivalInterference;
            Id = string.IsNullOrWhiteSpace(id)
                ? evaluator == null
                    ? $"mcts-v1-i{iterationCount}-d{rolloutDepth}-c{candidateLimit}"
                    : $"mcts-model-v1-i{iterationCount}-c{candidateLimit}-{evaluator.Id}"
                : id;
            if (useArrivalEvaluation && string.IsNullOrWhiteSpace(id))
                Id += useArrivalInterference ? "-arrival-v3" : "-arrival-base-v1";
        }

        public GameMove SelectMove(
            GameState state,
            IReadOnlyList<GameMove> legalMoves,
            GameRules rules,
            DeterministicRandom random)
        {
            if (state == null)
            {
                throw new ArgumentNullException(nameof(state));
            }

            if (legalMoves == null || legalMoves.Count == 0)
            {
                throw new ArgumentException("合法手がありません。", nameof(legalMoves));
            }

            if (rules == null)
            {
                throw new ArgumentNullException(nameof(rules));
            }

            if (random == null)
            {
                throw new ArgumentNullException(nameof(random));
            }

            bool rootPlayer = state.CurrentPlayer;
            var stopwatch = Stopwatch.StartNew();
            List<CandidateMove> rootCandidates = GetRootCandidates(state, legalMoves, rules);
            var root = new SearchNode(state.Clone(), null, null, 1d, rootCandidates);

            int completedIterations = 0;
            for (int i = 0; i < iterationCount; i++)
            {
                SearchNode node = root;

                while (!node.State.IsFinished)
                {
                    // 新しい子はまず局面価値だけを評価する。次の手を調べるのは再訪したとき。
                    if (node.UnexpandedMoves == null)
                    {
                        node.UnexpandedMoves = GetCandidates(
                            node.State, rules.GetLegalMoves(node.State), rules.ShapeCatalog, candidateLimit);
                    }
                    if (node.UnexpandedMoves.Count > 0)
                    {
                        node = Expand(node, rules);
                        break;
                    }
                    if (node.Children.Count == 0) break;
                    node = SelectChild(node, rootPlayer, random);
                }

                double value = RunRollout(node.State, rules, random, rootPlayer);
                Backpropagate(node, value);
                completedIterations++;
            }

            SearchNode best = state.MoveCount < rootVisitSamplingMoveCount
                ? SampleRootChildByVisits(root, random)
                : SelectMostVisitedRootChild(root, random);
            if (best == null)
            {
                throw new InvalidOperationException("MCTSが選択可能な手を展開できませんでした。");
            }

            stopwatch.Stop();
            LastSearchStatistics = CreateStatistics(
                root,
                legalMoves,
                completedIterations,
                stopwatch.ElapsedMilliseconds);
            TotalSearchCount++;
            TotalCompletedIterations += completedIterations;
            TotalElapsedMilliseconds += stopwatch.ElapsedMilliseconds;
            return best.Move;
        }

        private List<CandidateMove> GetRootCandidates(
            GameState state, IReadOnlyList<GameMove> legalMoves, GameRules rules)
        {
            IReadOnlyList<GameMove> tacticalMoves = GetTacticalRootMoves(state, legalMoves, rules);
            bool expandPool = UsesTrainingCandidates && GetHorizontalBounds(state, state.CurrentPlayer).HasCells;
            int limit = expandPool
                ? Math.Min(tacticalMoves.Count, Math.Max(candidateLimit, candidateLimit * RootCandidatePoolMultiplier))
                : candidateLimit;
            var candidates = GetCandidates(state, tacticalMoves, rules.ShapeCatalog, limit, rules);
            if (expandPool)
                candidates = EnsureNewDragonRootCandidates(state, tacticalMoves, candidates, rules);

            candidates = PreferContinuableRootMoves(state, candidates, rules);
            var beforeDefense = candidates;
            candidates = PreferAnswerableGoalThreats(state, tacticalMoves, candidates, rules);
            bool restricted = !ReferenceEquals(candidates, beforeDefense);
            // 学習用は元の合法手からも途中TDを再検査する。即敗・詰めろは追加しない。
            candidates = PreserveSafeTouchdownChoices(
                state, UsesTrainingCandidates ? legalMoves : tacticalMoves, candidates, rules);
            if (expandPool)
                candidates = AddTrainingDefensesAndAdvances(state, tacticalMoves, candidates, rules, restricted);

            EvaluateRootContinuationPaths(state, candidates, rules);
            LastArrivalEvaluationCount = 0;
            if (UsesTrainingCandidates)
                return FinalizeTrainingCandidates(state, tacticalMoves, candidates, rules, isOpening: !expandPool);
            return useArrivalEvaluation && candidates.Count > 1
                ? EvaluateRootArrivals(state, candidates, rules)
                : candidates;
        }

        private List<CandidateMove> EvaluateRootArrivals(GameState state, List<CandidateMove> candidates, GameRules rules)
        {
            var arrival = new ArrivalPositionEvaluator(rules, useArrivalInterference);
            var scored = new List<CandidateMove>(candidates.Count);
            double maximumPrior = 0d;
            foreach (CandidateMove candidate in candidates)
            {
                GameState next = rules.Clone(state);
                if (!rules.TryApplyMove(next, candidate.Move, out GameResult result))
                    throw new InvalidOperationException($"距離評価の配置に失敗しました: {result.RejectionReason}");
                double value = arrival.Evaluate(next, state.CurrentPlayer);
                scored.Add(new CandidateMove(candidate.Move, candidate.Prior, value));
                maximumPrior = Math.Max(maximumPrior, candidate.Prior);
                LastArrivalEvaluationCount++;
            }
            // 小さい探索回数でも結果を使う。既存の方策を主とし、距離評価を補助にする。
            double priorScale = Math.Max(1e-12d, maximumPrior);
            scored.Sort((left, right) =>
            {
                double leftScore = left.Prior / priorScale * 0.75d + (left.ArrivalValue + 1d) * 0.125d;
                double rightScore = right.Prior / priorScale * 0.75d + (right.ArrivalValue + 1d) * 0.125d;
                int comparison = leftScore.CompareTo(rightScore);
                return comparison != 0 ? comparison : CompareMoves(right.Move, left.Move);
            });
            return scored;
        }

        private SearchNode Expand(SearchNode parent, GameRules rules)
        {
            int lastIndex = parent.UnexpandedMoves.Count - 1;
            CandidateMove candidate = parent.UnexpandedMoves[lastIndex];
            parent.UnexpandedMoves.RemoveAt(lastIndex);
            GameMove move = candidate.Move;

            GameState childState = rules.Clone(parent.State);
            if (!rules.TryApplyMove(childState, move, out GameResult result))
            {
                throw new InvalidOperationException($"合法手の展開に失敗しました: {move} ({result.RejectionReason})");
            }

            var child = new SearchNode(
                childState, parent, move, candidate.Prior,
                unexpandedMoves: null, arrivalValue: candidate.ArrivalValue);
            parent.Children.Add(child);
            return child;
        }

        private SearchNode SelectChild(SearchNode parent, bool rootPlayer, DeterministicRandom random)
        {
            double logParentVisits = Math.Log(Math.Max(1, parent.Visits));
            double bestScore = double.NegativeInfinity;
            var bestChildren = new List<SearchNode>();
            bool maximizingRootValue = parent.State.CurrentPlayer == rootPlayer;

            foreach (SearchNode child in parent.Children)
            {
                double meanValue = child.ValueSum / child.Visits;
                double exploitation = maximizingRootValue ? meanValue : -meanValue;
                double exploration = evaluator == null
                    ? explorationConstant * Math.Sqrt(logParentVisits / child.Visits)
                    : explorationConstant * child.Prior * Math.Sqrt(Math.Max(1, parent.Visits))
                        / (1 + child.Visits);
                double score = exploitation + exploration;
                if (parent.Parent == null && (stalledRootMoves.Contains(child.Move)
                    || prematureTouchdownMoves.Contains(child.Move)))
                    score -= 0.2d;
                // ルートの候補ごとに一度だけ計算した値を利用し、探索実績が増えるほど影響を弱める。
                if (useArrivalEvaluation && parent.Parent == null)
                    score += ArrivalExplorationWeight * child.ArrivalValue / Math.Sqrt(1d + child.Visits);
                if (score > bestScore)
                {
                    bestScore = score;
                    bestChildren.Clear();
                    bestChildren.Add(child);
                }
                else if (score == bestScore)
                {
                    bestChildren.Add(child);
                }
            }

            return bestChildren[random.Next(bestChildren.Count)];
        }

        private double RunRollout(
            GameState source,
            GameRules rules,
            DeterministicRandom random,
            bool rootPlayer)
        {
            if (source.IsFinished)
            {
                return EvaluateState(source, rootPlayer);
            }

            if (evaluator != null)
            {
                PolicyValuePrediction prediction = evaluator.Predict(
                    source,
                    Array.Empty<GameMove>(),
                    rules.ShapeCatalog);
                return source.CurrentPlayer == rootPlayer ? prediction.Value : -prediction.Value;
            }

            GameState rollout = rules.Clone(source);
            for (int depth = 0; depth < rolloutDepth && !rollout.IsFinished; depth++)
            {
                IReadOnlyList<GameMove> legalMoves = rules.GetLegalMoves(rollout);
                List<CandidateMove> candidates = GetCandidates(
                    rollout,
                    legalMoves,
                    rules.ShapeCatalog,
                    Math.Min(3, candidateLimit));
                GameMove move = candidates[random.Next(candidates.Count)].Move;
                if (!rules.TryApplyMove(rollout, move, out GameResult result))
                {
                    throw new InvalidOperationException($"ロールアウト中の合法手適用に失敗しました: {move} ({result.RejectionReason})");
                }
            }

            return EvaluateState(rollout, rootPlayer);
        }

        private static void Backpropagate(SearchNode node, double value)
        {
            while (node != null)
            {
                node.Visits++;
                node.ValueSum += value;
                node = node.Parent;
            }
        }

        private static SearchNode SelectMostVisitedRootChild(SearchNode root, DeterministicRandom random)
        {
            int bestVisits = -1;
            double bestMean = double.NegativeInfinity;
            var bestChildren = new List<SearchNode>();
            foreach (SearchNode child in root.Children)
            {
                double mean = child.Visits == 0 ? double.NegativeInfinity : child.ValueSum / child.Visits;
                if (child.Visits > bestVisits || (child.Visits == bestVisits && mean > bestMean))
                {
                    bestVisits = child.Visits;
                    bestMean = mean;
                    bestChildren.Clear();
                    bestChildren.Add(child);
                }
                else if (child.Visits == bestVisits && mean == bestMean)
                {
                    bestChildren.Add(child);
                }
            }

            return bestChildren.Count == 0 ? null : bestChildren[random.Next(bestChildren.Count)];
        }

        private static SearchNode SampleRootChildByVisits(SearchNode root, DeterministicRandom random)
        {
            int totalVisits = 0;
            foreach (SearchNode child in root.Children)
            {
                totalVisits = checked(totalVisits + child.Visits);
            }

            if (totalVisits <= 0)
            {
                return null;
            }

            // 自己対戦では連番シードを使うため、低いビットの相関を避けて抽選します。
            int selectedVisit = random.NextForSampling(totalVisits);
            foreach (SearchNode child in root.Children)
            {
                if (selectedVisit < child.Visits)
                {
                    return child;
                }

                selectedVisit -= child.Visits;
            }

            throw new InvalidOperationException("訪問回数に基づく手の抽選に失敗しました。");
        }

        private List<CandidateMove> GetCandidates(
            GameState state,
            IReadOnlyList<GameMove> legalMoves,
            PieceShapeCatalog catalog,
            int limit,
            GameRules rootRules = null)
        {
            bool suppressPass = !allowVoluntaryPass && ContainsPlacement(legalMoves);
            var scored = new List<ScoredMove>(legalMoves.Count);
            PolicyValuePrediction prediction = evaluator?.Predict(state, legalMoves, catalog);
            HorizontalBounds ownBounds = GetHorizontalBounds(state, state.CurrentPlayer);
            double[] policyScores = CreateCandidatePolicy(
                legalMoves,
                catalog,
                prediction,
                !ownBounds.HasCells);
            IReadOnlyList<MagnetInfo> magnets = state.GetMagnets();
            for (int i = 0; i < legalMoves.Count; i++)
            {
                GameMove move = legalMoves[i];
                if (suppressPass && move.IsPass)
                {
                    continue;
                }

                bool isIntermediateTouchdown = move.PieceType == PieceType.td
                    && !IsImmediateWinningMove(state, move, catalog, state.CurrentPlayer);
                double policyScore = policyScores[i]
                    * (isIntermediateTouchdown ? IntermediateTouchdownPriorMultiplier : 1d);
                scored.Add(ScoreMove(state, move, catalog, ownBounds, magnets, policyScore, prediction != null));
            }

            List<ScoredMove> selected = SelectBalancedMoves(scored, limit, catalog);
            if (rootRules != null)
            {
                PreserveSafeContinuableRootMove(state, scored, selected, rootRules);
            }
            selected.Sort(CompareByPrimaryScore);
            int count = selected.Count;
            var candidates = new List<CandidateMove>(count);
            double selectedPriorTotal = 0d;
            for (int i = 0; i < count; i++)
            {
                selectedPriorTotal += Math.Max(0d, selected[i].PolicyScore);
            }

            // 展開時は末尾から取り出すため、評価の高い手が末尾になるよう逆順で格納します。
            for (int i = count - 1; i >= 0; i--)
            {
                double prior = selectedPriorTotal <= 0d
                    ? 1d / count
                    : Math.Max(0d, selected[i].PolicyScore) / selectedPriorTotal;
                candidates.Add(new CandidateMove(selected[i].Move, prior));
            }

            return candidates;
        }

        private static void PreserveSafeContinuableRootMove(
            GameState state,
            List<ScoredMove> scored,
            List<ScoredMove> selected,
            GameRules rules)
        {
            var checkedMoves = new HashSet<GameMove>();
            foreach (ScoredMove candidate in selected)
            {
                checkedMoves.Add(candidate.Move);
                if (IsSafeContinuablePlacement(state, candidate.Move, rules))
                {
                    return;
                }
            }

            // 継続の確認を16手への絞り込み後だけで行うと、伸ばせる配置を
            // すべて落とす場合があります。戦術選別を通った手から1枠を確保します。
            foreach (ScoredMove candidate in RankMoves(scored, item => item.PrimaryScore))
            {
                if (checkedMoves.Contains(candidate.Move)
                    || !IsSafeContinuablePlacement(state, candidate.Move, rules))
                {
                    continue;
                }

                selected.Sort(CompareByPrimaryScore);
                int replaceIndex = selected.Count - 1;
                // 枠が複数ある場合は、既存の途中TDの予約枠も維持します。
                for (int i = selected.Count - 1; i >= 0; i--)
                {
                    if (!selected[i].Move.IsPass && selected[i].Move.PieceType != PieceType.td)
                    {
                        replaceIndex = i;
                        break;
                    }
                }
                if (replaceIndex >= 0)
                {
                    selected[replaceIndex] = candidate;
                }
                return;
            }
        }

        private static bool IsSafeContinuablePlacement(GameState state, GameMove move, GameRules rules)
        {
            if (move.IsPass || move.PieceType == PieceType.td
                || !KeepsPlacedDragonContinuable(state, move, rules))
            {
                return false;
            }

            GameState next = rules.Clone(state);
            if (!rules.TryApplyMove(next, move, out GameResult result))
            {
                return false;
            }
            return result.Winner == state.CurrentPlayer
                || (!next.IsFinished && !AllowsImmediateOpponentWin(next, rules, !state.CurrentPlayer));
        }

        private static double[] CreateCandidatePolicy(
            IReadOnlyList<GameMove> legalMoves,
            PieceShapeCatalog catalog,
            PolicyValuePrediction prediction,
            bool isOpening)
        {
            var scores = new double[legalMoves.Count];
            for (int i = 0; i < legalMoves.Count; i++)
            {
                scores[i] = prediction == null ? 1d : Math.Max(0d, prediction.Policy[i]);
            }

            if (!isOpening)
            {
                return scores;
            }

            var moveIndices = new Dictionary<GameMove, int>();
            for (int i = 0; i < legalMoves.Count; i++)
            {
                moveIndices[legalMoves[i]] = i;
            }

            var symmetricPolicy = new double[legalMoves.Count];
            var centerPolicy = new double[legalMoves.Count];
            double symmetricTotal = 0d;
            double centerTotal = 0d;
            for (int i = 0; i < legalMoves.Count; i++)
            {
                GameMove move = legalMoves[i];
                GameMove mirrored = PolicyValueFeatureEncoder.MirrorMoveHorizontally(move, catalog);
                double mirroredScore = moveIndices.TryGetValue(mirrored, out int mirroredIndex)
                    ? scores[mirroredIndex]
                    : scores[i];
                symmetricPolicy[i] = (scores[i] + mirroredScore) * 0.5d;
                symmetricTotal += symmetricPolicy[i];

                if (!move.IsPass)
                {
                    double centerDistance = -GetCenterScore(move, catalog);
                    centerPolicy[i] = 1d / (1d + centerDistance);
                    centerTotal += centerPolicy[i];
                }
            }

            for (int i = 0; i < scores.Length; i++)
            {
                double centered = centerTotal > 0d ? centerPolicy[i] / centerTotal : 0d;
                if (prediction == null)
                {
                    scores[i] = centered;
                    continue;
                }

                double symmetric = symmetricTotal > 0d
                    ? symmetricPolicy[i] / symmetricTotal
                    : 1d / Math.Max(1, scores.Length);
                scores[i] = ((1d - OpeningCenterPolicyWeight) * symmetric)
                    + (OpeningCenterPolicyWeight * centered);
            }

            return scores;
        }

        private static List<CandidateMove> PreferContinuableRootMoves(
            GameState state,
            List<CandidateMove> candidates,
            GameRules rules)
        {
            var keepCandidate = new bool[candidates.Count];
            bool hasContinuableNormalMove = false;
            for (int i = 0; i < candidates.Count; i++)
            {
                CandidateMove candidate = candidates[i];
                bool keep = KeepsPlacedDragonContinuable(state, candidate.Move, rules);
                keepCandidate[i] = keep;
                if (!candidate.Move.IsPass &&
                    candidate.Move.PieceType != PieceType.td &&
                    keep)
                {
                    hasContinuableNormalMove = true;
                }
            }

            // 通常駒で伸ばせる候補が一つもない場合は、行き止まりの手も禁止しません。
            // パスやTDが候補に含まれることだけを理由に、必要な通常手を消さないためです。
            if (!hasContinuableNormalMove)
            {
                return candidates;
            }

            var continuable = new List<CandidateMove>(candidates.Count);
            for (int i = 0; i < candidates.Count; i++)
            {
                CandidateMove candidate = candidates[i];
                if (candidate.Move.IsPass ||
                    candidate.Move.PieceType == PieceType.td ||
                    keepCandidate[i])
                {
                    continuable.Add(candidate);
                }
            }

            if (continuable.Count == candidates.Count)
            {
                return candidates;
            }

            double totalPrior = 0d;
            foreach (CandidateMove candidate in continuable)
            {
                totalPrior += candidate.Prior;
            }

            if (totalPrior <= 0d)
            {
                double uniformPrior = 1d / continuable.Count;
                for (int i = 0; i < continuable.Count; i++)
                {
                    continuable[i] = new CandidateMove(continuable[i].Move, uniformPrior);
                }
                return continuable;
            }

            for (int i = 0; i < continuable.Count; i++)
            {
                continuable[i] = new CandidateMove(
                    continuable[i].Move,
                    continuable[i].Prior / totalPrior);
            }
            return continuable;
        }

        // A placement that accepts one more piece can still lead straight into a dead end.
        // Keep all tactical choices, but discount dead-end routes during root selection.
        private readonly HashSet<GameMove> stalledRootMoves = new HashSet<GameMove>();
        private readonly HashSet<GameMove> prematureTouchdownMoves = new HashSet<GameMove>();

        private void EvaluateRootContinuationPaths(
            GameState state, List<CandidateMove> candidates, GameRules rules)
        {
            stalledRootMoves.Clear();
            prematureTouchdownMoves.Clear();
            if (candidates.Count < 2) return;
            var sustainable = new bool[candidates.Count];
            var progressingDragons = new HashSet<int>();
            bool hasSustainablePlacement = false;
            for (int i = 0; i < candidates.Count; i++)
            {
                GameMove move = candidates[i].Move;
                if (move.IsPass || move.PieceType == PieceType.td) continue;
                sustainable[i] = HasForwardContinuationPath(state, move, rules);
                hasSustainablePlacement |= sustainable[i];
                if (sustainable[i] && move.PieceType != PieceType.P
                    && TryGetConnectedDragon(state, move, rules.ShapeCatalog, out int dragonId))
                    progressingDragons.Add(dragonId);
            }
            if (!hasSustainablePlacement) return;
            for (int i = 0; i < candidates.Count; i++)
            {
                var candidate = candidates[i];
                bool normal = !candidate.Move.IsPass && candidate.Move.PieceType != PieceType.td;
                if (normal && !sustainable[i]) stalledRootMoves.Add(candidate.Move);
                if (!candidate.Move.IsPass && candidate.Move.PieceType == PieceType.td
                    && TryGetConnectedDragon(state, candidate.Move, rules.ShapeCatalog, out int dragonId)
                    && progressingDragons.Contains(dragonId)
                    && !IsImmediateWinningMove(state, candidate.Move, rules.ShapeCatalog, state.CurrentPlayer))
                    prematureTouchdownMoves.Add(candidate.Move);
            }
        }

        private static bool TryGetConnectedDragon(GameState state, GameMove move,
            PieceShapeCatalog catalog, out int dragonId)
        {
            foreach (GridPoint tile in catalog.GetOrientations(move.PieceType)[move.Orientation].Tiles)
                foreach (GridPoint offset in ContinuationNeighborOffsets)
                    if (state.TryGetCell(move.X + tile.X + offset.X, move.Y + tile.Y + offset.Y, out BoardCell cell)
                        && cell.Player == state.CurrentPlayer)
                    {
                        dragonId = cell.DragonId;
                        return true;
                    }
            dragonId = -1;
            return false;
        }

        private static bool HasForwardContinuationPath(GameState state, GameMove move, GameRules rules)
        {
            bool player = state.CurrentPlayer;
            if (!rules.TryApplyMoveForPlayer(state, player, move, out GameState next, out GameResult result))
                return false;
            if (result.Winner.HasValue) return true;
            var firstTile = rules.ShapeCatalog.GetOrientations(move.PieceType)[move.Orientation].Tiles[0];
            if (!next.TryGetCell(move.X + firstTile.X, move.Y + firstTile.Y, out BoardCell placed))
                return false;
            int frontier = -1;
            for (int x = 0; x < GameState.BoardWidth; x++)
                for (int y = 0; y < GameState.BoardHeight; y++)
                    if (next.TryGetCell(x, y, out BoardCell cell) && cell.Player == player && cell.DragonId == placed.DragonId)
                        frontier = Math.Max(frontier, player ? GameState.BoardHeight - 1 - y : y);

            foreach (GameMove continuation in rules.GetLegalMoves(next, player))
            {
                if (continuation.IsPass || continuation.PieceType == PieceType.P || continuation.PieceType == PieceType.td)
                    continue;
                bool sameDragon = false, advances = false;
                foreach (GridPoint tile in rules.ShapeCatalog.GetOrientations(continuation.PieceType)[continuation.Orientation].Tiles)
                {
                    int x = continuation.X + tile.X, y = continuation.Y + tile.Y;
                    advances |= (player ? GameState.BoardHeight - 1 - y : y) > frontier;
                    foreach (GridPoint offset in ContinuationNeighborOffsets)
                        if (next.TryGetCell(x + offset.X, y + offset.Y, out BoardCell cell)
                            && cell.Player == player && cell.DragonId == placed.DragonId)
                            sameDragon = true;
                }
                if (!sameDragon || !advances) continue;
                if (rules.TryApplyMoveForPlayer(next, player, continuation, out GameState after, out _)
                    && rules.HasNormalContinuation(after, player, placed.DragonId))
                    return true;
            }
            return false;
        }

        private static readonly GridPoint[] ContinuationNeighborOffsets =
        {
            new GridPoint(-1, 0), new GridPoint(1, 0), new GridPoint(0, -1), new GridPoint(0, 1)
        };

        private static bool KeepsPlacedDragonContinuable(
            GameState state,
            GameMove move,
            GameRules rules)
        {
            if (move.IsPass || move.PieceType == PieceType.td)
            {
                return true;
            }

            bool player = state.CurrentPlayer;
            GameState next = rules.Clone(state);
            if (!rules.TryApplyMove(next, move, out GameResult result))
            {
                return false;
            }
            if (result.Winner.HasValue)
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

        private IReadOnlyList<GameMove> GetTacticalRootMoves(
            GameState state,
            IReadOnlyList<GameMove> legalMoves,
            GameRules rules)
        {
            bool player = state.CurrentPlayer;
            var winningMoves = new List<GameMove>();
            bool hasTouchdownMove = false;
            foreach (GameMove move in legalMoves)
            {
                if (!move.IsPass && move.PieceType == PieceType.td)
                {
                    hasTouchdownMove = true;
                }
                if (IsImmediateWinningMove(state, move, rules.ShapeCatalog, player))
                {
                    winningMoves.Add(move);
                }
            }
            if (winningMoves.Count > 0)
            {
                return winningMoves;
            }

            bool opponent = !player;
            bool passSequenceRisk = state.ConsecutivePasses >= 2;
            bool couldHaveTouchdownThreat = CouldHaveTouchdownThreat(
                state,
                opponent,
                rules.ShapeCatalog);
            var opponentWinningMoves = new List<GameMove>();
            if (couldHaveTouchdownThreat)
            {
                IReadOnlyList<GameMove> opponentMoves = rules.GetLegalTouchdownMoves(state, opponent);
                foreach (GameMove move in opponentMoves)
                {
                    if (IsImmediateWinningMove(state, move, rules.ShapeCatalog, opponent))
                    {
                        opponentWinningMoves.Add(move);
                    }
                }
            }

            IReadOnlyList<GameMove> tacticalMoves = legalMoves;
            // TDで開始P駒が消えると、今は重なりで置けない相手の勝利TDが
            // 置けるようになる場合があります。着手前に勝ち手がなくても検査します。
            bool touchdownMayExposeOpponentWin = hasTouchdownMove && couldHaveTouchdownThreat;
            if (opponentWinningMoves.Count > 0 || passSequenceRisk || touchdownMayExposeOpponentWin)
            {
                var blockingMoves = new List<GameMove>();
                foreach (GameMove move in legalMoves)
                {
                    GameState next = rules.Clone(state);
                    if (!rules.TryApplyMove(next, move, out GameResult result))
                    {
                        continue;
                    }
                    if (result.Winner.HasValue)
                    {
                        continue;
                    }
                    if (!AllowsImmediateOpponentWin(next, rules, opponent))
                    {
                        blockingMoves.Add(move);
                    }
                }

                if (blockingMoves.Count == 0)
                {
                    return legalMoves;
                }

                // 安全な配置がなくパスだけで即敗を避けられる場合は、パスだけを
                // 残します。後段の任意パス除外も、配置候補がなければ適用されません。
                tacticalMoves = blockingMoves;
            }

            // 即敗を防ぐ唯一の手がPASSなら、二股対策で危険な配置を戻さない。
            if (tacticalMoves.Count == 1 && tacticalMoves[0].IsPass)
                return tacticalMoves;

            if (GetOccupiedForwardDepth(state, opponent) < ForkThreatMinimumForwardDepth)
            {
                return tacticalMoves;
            }

            List<GameMove> forkCreatingMoves = FindOpponentForkCreatingMoves(
                state,
                opponent,
                rules);
            if (forkCreatingMoves.Count == 0)
            {
                return tacticalMoves;
            }

            var forkBlockingMoves = new List<GameMove>();
            foreach (GameMove move in tacticalMoves)
            {
                GameState next = rules.Clone(state);
                if (!rules.TryApplyMove(next, move, out GameResult result)
                    || result.Winner.HasValue)
                {
                    continue;
                }

                if (!AllowsOpponentGoalFork(next, forkCreatingMoves, rules, opponent))
                {
                    forkBlockingMoves.Add(move);
                }
            }

            return forkBlockingMoves.Count > 0 ? forkBlockingMoves : tacticalMoves;
        }

        private static bool AllowsImmediateOpponentWin(
            GameState state,
            GameRules rules,
            bool opponent)
        {
            foreach (GameMove response in rules.GetLegalTouchdownMoves(state))
            {
                GameState reply = rules.Clone(state);
                if (rules.TryApplyMove(reply, response, out GameResult knownResult)
                    && knownResult.Winner == opponent)
                {
                    return true;
                }
            }

            if (IsImmediateWinningMove(state, GameMove.Pass(), rules.ShapeCatalog, opponent))
            {
                GameState reply = rules.Clone(state);
                return rules.TryApplyMove(reply, GameMove.Pass(), out GameResult passResult)
                    && passResult.Winner == opponent;
            }

            return false;
        }

        private List<CandidateMove> PreferAnswerableGoalThreats(
            GameState state,
            IReadOnlyList<GameMove> tacticalMoves,
            List<CandidateMove> candidates,
            GameRules rules)
        {
            if (GetOccupiedForwardDepth(state, !state.CurrentPlayer) < ForkThreatMinimumForwardDepth)
            {
                return candidates;
            }

            var tested = new HashSet<GameMove>();
            var safe = new List<CandidateMove>();
            foreach (CandidateMove candidate in candidates)
            {
                tested.Add(candidate.Move);
                if (!AllowsPreparedGoalWin(state, candidate.Move, rules))
                {
                    safe.Add(candidate);
                }
            }
            if (safe.Count == candidates.Count)
            {
                return candidates;
            }

            // 候補がすべて危険な場合だけ、戦術選別を通った残りの配置へ広げます。
            // 通常の候補上限を維持し、任意パスは配置の代案を調べた後に扱います。
            var remaining = new List<GameMove>();
            foreach (GameMove move in tacticalMoves)
            {
                if (!move.IsPass && !tested.Contains(move)) remaining.Add(move);
            }
            while (safe.Count == 0 && remaining.Count > 0)
            {
                List<CandidateMove> batch = GetCandidates(state, remaining, rules.ShapeCatalog, candidateLimit);
                foreach (CandidateMove candidate in batch)
                {
                    tested.Add(candidate.Move);
                    if (!AllowsPreparedGoalWin(state, candidate.Move, rules)) safe.Add(candidate);
                }
                remaining.RemoveAll(move => tested.Contains(move));
            }
            if (safe.Count == 0 && !tested.Contains(GameMove.Pass()))
            {
                foreach (GameMove move in tacticalMoves)
                {
                    if (move.IsPass && !AllowsPreparedGoalWin(state, move, rules))
                    {
                        safe.Add(new CandidateMove(move, 1d));
                        break;
                    }
                }
            }
            if (safe.Count == 0)
            {
                return candidates;
            }

            double total = 0d;
            foreach (CandidateMove candidate in safe) total += Math.Max(0d, candidate.Prior);
            for (int i = 0; i < safe.Count; i++)
            {
                safe[i] = new CandidateMove(safe[i].Move,
                    total > 0d ? Math.Max(0d, safe[i].Prior) / total : 1d / safe.Count);
            }
            return safe;
        }

        private List<CandidateMove> PreserveSafeTouchdownChoices(
            GameState state,
            IReadOnlyList<GameMove> tacticalMoves,
            List<CandidateMove> candidates,
            GameRules rules)
        {
            if (candidates.Count == 0 || candidates.Count >= candidateLimit
                || GetOccupiedForwardDepth(state, !state.CurrentPlayer) < ForkThreatMinimumForwardDepth)
            {
                return candidates;
            }

            // 安全な途中TDだけになった場合は、最初のTD予約枠で落ちた代案も比較します。
            // 即勝ち・通常配置・パスが残る局面と、防御不能時の候補は変更しません。
            var safeMoves = new List<GameMove>();
            foreach (CandidateMove candidate in candidates)
            {
                GameMove move = candidate.Move;
                if (move.IsPass || move.PieceType != PieceType.td
                    || IsImmediateWinningMove(state, move, rules.ShapeCatalog, state.CurrentPlayer)
                    || AllowsPreparedGoalWin(state, move, rules))
                {
                    return candidates;
                }
                safeMoves.Add(move);
            }

            foreach (GameMove move in tacticalMoves)
            {
                if (!move.IsPass && move.PieceType == PieceType.td
                    && !safeMoves.Contains(move)
                    && !AllowsPreparedGoalWin(state, move, rules))
                {
                    safeMoves.Add(move);
                }
            }
            return safeMoves.Count == candidates.Count
                ? candidates
                : GetCandidates(state, safeMoves, rules.ShapeCatalog, candidateLimit);
        }

        private static bool AllowsPreparedGoalWin(GameState state, GameMove move, GameRules rules)
        {
            bool player = state.CurrentPlayer;
            bool opponent = !player;
            GameState next = rules.Clone(state);
            if (!rules.TryApplyMove(next, move, out GameResult result)) return true;
            if (next.IsFinished) return result.Winner != player;
            if (AllowsImmediateOpponentWin(next, rules, opponent)) return true;

            foreach (GameMove setup in rules.GetLegalMoves(next))
            {
                if (setup.IsPass || (setup.PieceType != PieceType.td
                    && !MoveCouldCreateTouchdownThreat(setup, opponent, rules.ShapeCatalog)))
                {
                    continue;
                }
                GameState afterSetup = rules.Clone(next);
                if (!rules.TryApplyMove(afterSetup, setup, out GameResult setupResult)) continue;
                if (afterSetup.IsFinished)
                {
                    if (setupResult.Winner == opponent) return true;
                    continue;
                }
                if (!HasWinningTouchdown(afterSetup, opponent, rules)) continue;

                // 勝利への接続点が1つでも、全合法防御が負けるなら準備を許しません。
                bool canDefend = false;
                foreach (GameMove defense in rules.GetLegalMoves(afterSetup))
                {
                    GameState afterDefense = rules.Clone(afterSetup);
                    if (!rules.TryApplyMove(afterDefense, defense, out GameResult defenseResult)) continue;
                    if (defenseResult.Winner == player
                        || (!afterDefense.IsFinished && !AllowsImmediateOpponentWin(afterDefense, rules, opponent)))
                    {
                        canDefend = true;
                        break;
                    }
                }
                if (!canDefend) return true;
            }
            return false;
        }

        private static bool HasWinningTouchdown(GameState state, bool player, GameRules rules)
        {
            foreach (GameMove move in rules.GetLegalTouchdownMoves(state, player))
            {
                if (rules.TryApplyMoveForPlayer(state, player, move, out _, out GameResult result)
                    && result.Winner == player) return true;
            }
            return false;
        }

        private List<GameMove> FindOpponentForkCreatingMoves(
            GameState state,
            bool opponent,
            GameRules rules)
        {
            var result = new List<GameMove>();
            IReadOnlyList<GameMove> opponentMoves = rules.GetLegalMoves(state, opponent);
            foreach (GameMove move in opponentMoves)
            {
                if (move.IsPass
                    || move.PieceType == PieceType.td
                || (!UsesTrainingCandidates && !MoveCouldCreateTouchdownThreat(move, opponent, rules.ShapeCatalog)))
                {
                    continue;
                }

                if (!rules.TryApplyMoveForPlayer(
                        state,
                        opponent,
                        move,
                        out GameState afterMove,
                        out GameResult moveResult)
                    || moveResult.Winner.HasValue)
                {
                    continue;
                }

                if (CountWinningTouchdownTargets(afterMove, opponent, rules, 2) >= 2)
                {
                    result.Add(move);
                }
            }

            return result;
        }

        private static bool AllowsOpponentGoalFork(
            GameState state,
            IReadOnlyList<GameMove> knownForkCreatingMoves,
            GameRules rules,
            bool opponent)
        {
            foreach (GameMove forkMove in knownForkCreatingMoves)
            {
                GameState afterFork = rules.Clone(state);
                if (!rules.TryApplyMove(afterFork, forkMove, out GameResult result)
                    || result.Winner.HasValue)
                {
                    continue;
                }

                if (CountWinningTouchdownTargets(afterFork, opponent, rules, 2) >= 2)
                {
                    return true;
                }
            }

            return false;
        }

        private static int CountWinningTouchdownTargets(
            GameState state,
            bool player,
            GameRules rules,
            int stopAt)
        {
            var targets = new HashSet<MagnetPoint>();
            IReadOnlyList<MagnetInfo> magnets = state.GetMagnets();
            foreach (GameMove move in rules.GetLegalTouchdownMoves(state, player))
            {
                if (!IsImmediateWinningMove(state, move, rules.ShapeCatalog, player)
                    || !TryGetConnectedMagnet(move, player, rules.ShapeCatalog, magnets, out MagnetPoint target))
                {
                    continue;
                }

                targets.Add(target);
                if (targets.Count >= stopAt)
                {
                    return targets.Count;
                }
            }

            return targets.Count;
        }

        private static bool TryGetConnectedMagnet(
            GameMove move,
            bool player,
            PieceShapeCatalog catalog,
            IReadOnlyList<MagnetInfo> targets,
            out MagnetPoint connected)
        {
            PieceOrientation orientation = catalog.GetOrientations(move.PieceType)[move.Orientation];
            foreach (MagnetPoint local in orientation.Magnets)
            {
                var world = new MagnetPoint(
                    local.X2 + (move.X * 2),
                    local.Y2 + (move.Y * 2));
                foreach (MagnetInfo target in targets)
                {
                    if (target.Player == player && target.Position.Equals(world))
                    {
                        connected = world;
                        return true;
                    }
                }
            }

            connected = default;
            return false;
        }

        private static bool MoveCouldCreateTouchdownThreat(
            GameMove move,
            bool player,
            PieceShapeCatalog catalog)
        {
            PieceOrientation orientation = catalog.GetOrientations(move.PieceType)[move.Orientation];
            foreach (MagnetPoint local in orientation.Magnets)
            {
                var target = new MagnetPoint(
                    local.X2 + (move.X * 2),
                    local.Y2 + (move.Y * 2));
                if (MagnetCouldReachGoal(target, player, catalog))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool MagnetCouldReachGoal(
            MagnetPoint target,
            bool player,
            PieceShapeCatalog catalog)
        {
            foreach (PieceOrientation orientation in catalog.GetOrientations(PieceType.td))
            {
                foreach (MagnetPoint localMagnet in orientation.Magnets)
                {
                    int originY2 = target.Y2 - localMagnet.Y2;
                    if ((originY2 & 1) != 0)
                    {
                        continue;
                    }

                    int originY = originY2 / 2;
                    foreach (GridPoint tile in orientation.Tiles)
                    {
                        int y = originY + tile.Y;
                        if ((!player && y == GameState.BoardHeight - 1) || (player && y == 0))
                        {
                            return true;
                        }
                    }
                }
            }

            return false;
        }

        private static bool CouldHaveTouchdownThreat(
            GameState state,
            bool player,
            PieceShapeCatalog catalog)
        {
            foreach (MagnetInfo target in state.GetMagnets())
            {
                if (target.Player != player)
                {
                    continue;
                }

                foreach (PieceOrientation orientation in catalog.GetOrientations(PieceType.td))
                {
                    foreach (MagnetPoint localMagnet in orientation.Magnets)
                    {
                        int originY2 = target.Position.Y2 - localMagnet.Y2;
                        if ((originY2 & 1) != 0)
                        {
                            continue;
                        }

                        int originY = originY2 / 2;
                        foreach (GridPoint tile in orientation.Tiles)
                        {
                            int y = originY + tile.Y;
                            if ((!player && y == GameState.BoardHeight - 1) || (player && y == 0))
                            {
                                return true;
                            }
                        }
                    }
                }
            }

            return false;
        }

        private static bool IsImmediateWinningMove(
            GameState state,
            GameMove move,
            PieceShapeCatalog catalog,
            bool player)
        {
            if (move.IsPass)
            {
                if (state.ConsecutivePasses != 3)
                {
                    return false;
                }
                bool winner = state.Player1Depth > state.Player2Depth ? false : true;
                return winner == player;
            }
            if (move.PieceType != PieceType.td
                || !catalog.TryGetOrientation(move.PieceType, move.Orientation, out PieceOrientation orientation))
            {
                return false;
            }

            foreach (GridPoint tile in orientation.Tiles)
            {
                int y = move.Y + tile.Y;
                if ((!player && y == GameState.BoardHeight - 1) || (player && y == 0))
                {
                    return true;
                }
            }
            return false;
        }

        private ScoredMove ScoreMove(
            GameState state,
            GameMove move,
            PieceShapeCatalog catalog,
            HorizontalBounds ownBounds,
            IReadOnlyList<MagnetInfo> magnets,
            double policyScore,
            bool hasPolicy)
        {
            if (move.IsPass)
            {
                double passPrimary = hasPolicy ? policyScore : -1000000d;
                return new ScoredMove(
                    move,
                    passPrimary,
                    policyScore,
                    -1d,
                    -1000000d,
                    -1d,
                    -1d,
                    false);
            }

            PieceOrientation orientation = catalog.GetOrientations(move.PieceType)[move.Orientation];
            bool isIntermediateTouchdown = move.PieceType == PieceType.td
                && !IsImmediateWinningMove(state, move, catalog, state.CurrentPlayer);
            int forwardDepth = 0;
            int moveMinimumX = GameState.BoardWidth;
            int moveMaximumX = -1;
            int opponentContacts = 0;
            int minimumOpponentMagnetDistance = int.MaxValue;
            foreach (GridPoint tile in orientation.Tiles)
            {
                int x = tile.X + move.X;
                int y = tile.Y + move.Y;
                int depth = state.CurrentPlayer ? (GameState.BoardHeight - 1) - y : y;
                forwardDepth = Math.Max(forwardDepth, depth);
                moveMinimumX = Math.Min(moveMinimumX, x);
                moveMaximumX = Math.Max(moveMaximumX, x);

                opponentContacts += IsOpponent(state, x - 1, y, state.CurrentPlayer) ? 1 : 0;
                opponentContacts += IsOpponent(state, x + 1, y, state.CurrentPlayer) ? 1 : 0;
                opponentContacts += IsOpponent(state, x, y - 1, state.CurrentPlayer) ? 1 : 0;
                opponentContacts += IsOpponent(state, x, y + 1, state.CurrentPlayer) ? 1 : 0;

                foreach (MagnetInfo magnet in magnets)
                {
                    if (magnet.Player == state.CurrentPlayer)
                    {
                        continue;
                    }
                    int distance = Math.Abs((x * 2) - magnet.Position.X2)
                        + Math.Abs((y * 2) - magnet.Position.Y2);
                    minimumOpponentMagnetDistance = Math.Min(minimumOpponentMagnetDistance, distance);
                }
            }

            if (UsesTrainingCandidates)
            {
                int connection = GetConnectedMagnetForwardDepth(move, orientation, magnets, state.CurrentPlayer);
                forwardDepth = connection == int.MinValue ? forwardDepth * 2 : connection;
            }

            int moveWidth = moveMaximumX - moveMinimumX + 1;
            int oldSpan = ownBounds.HasCells ? ownBounds.MaximumX - ownBounds.MinimumX + 1 : 0;
            int newMinimumX = ownBounds.HasCells ? Math.Min(ownBounds.MinimumX, moveMinimumX) : moveMinimumX;
            int newMaximumX = ownBounds.HasCells ? Math.Max(ownBounds.MaximumX, moveMaximumX) : moveMaximumX;
            int newSpan = newMaximumX - newMinimumX + 1;
            double lateralScore = ((newSpan - oldSpan) * 100d) + (moveWidth * 10d);
            double proximityScore = minimumOpponentMagnetDistance == int.MaxValue
                ? 0d
                : Math.Max(0d, 180d - minimumOpponentMagnetDistance);
            double defenseScore = (opponentContacts * 1000d) + proximityScore + (moveWidth * 20d);
            double centerScore = -Math.Abs(
                (moveMinimumX + moveMaximumX) - (GameState.BoardWidth - 1));
            double primaryScore = hasPolicy
                ? policyScore
                : (forwardDepth * 10000d)
                    + (lateralScore * 10d)
                    + defenseScore
                    + (!ownBounds.HasCells ? centerScore * OpeningCenterScoreMultiplier : 0d);
            return new ScoredMove(
                move,
                primaryScore,
                policyScore,
                forwardDepth,
                centerScore,
                lateralScore,
                defenseScore,
                isIntermediateTouchdown);
        }

        private static double GetCenterScore(GameMove move, PieceShapeCatalog catalog)
        {
            if (move.IsPass)
            {
                return -1000000d;
            }

            PieceOrientation orientation = catalog.GetOrientations(move.PieceType)[move.Orientation];
            int minimumX = GameState.BoardWidth;
            int maximumX = -1;
            foreach (GridPoint tile in orientation.Tiles)
            {
                int x = move.X + tile.X;
                minimumX = Math.Min(minimumX, x);
                maximumX = Math.Max(maximumX, x);
            }

            return -Math.Abs((minimumX + maximumX) - (GameState.BoardWidth - 1));
        }

        private static List<ScoredMove> SelectBalancedMoves(
            List<ScoredMove> moves,
            int limit,
            PieceShapeCatalog catalog)
        {
            int targetCount = Math.Min(limit, moves.Count);
            var selected = new List<ScoredMove>(targetCount);
            var seen = new HashSet<GameMove>();
            var moveLookup = new Dictionary<GameMove, ScoredMove>();
            foreach (ScoredMove move in moves)
            {
                moveLookup[move.Move] = move;
            }
            List<ScoredMove> preferredMoves = moves.FindAll(item => !item.IsIntermediateTouchdown);
            List<ScoredMove> intermediateTouchdowns = RankMoves(
                moves.FindAll(item => item.IsIntermediateTouchdown),
                item => item.PrimaryScore);

            // 途中TDは竜の先端を閉じるため、通常の延長手を先に調べます。
            // ただし戦略的に必要な局面もあるので、候補枠が複数なら最良の1手だけ残します。
            int reservedTouchdownCount = targetCount > 1
                && preferredMoves.Count > 0
                && intermediateTouchdowns.Count > 0
                    ? 1
                    : 0;
            AddBalancedMoves(
                preferredMoves,
                targetCount - reservedTouchdownCount,
                selected,
                seen,
                moveLookup,
                catalog);

            if (reservedTouchdownCount > 0 && selected.Count < targetCount)
            {
                ScoredMove touchdown = intermediateTouchdowns[0];
                selected.Add(touchdown);
                seen.Add(touchdown.Move);
            }

            AddBalancedMoves(moves, targetCount, selected, seen, moveLookup, catalog);
            return selected;
        }

        private static void AddBalancedMoves(
            List<ScoredMove> moves,
            int targetCount,
            List<ScoredMove> selected,
            HashSet<GameMove> seen,
            Dictionary<GameMove, ScoredMove> moveLookup,
            PieceShapeCatalog catalog)
        {
            var rankings = new[]
            {
                RankMoves(moves, item => item.PrimaryScore),
                RankMoves(moves, item => item.ForwardScore),
                RankMoves(moves, item => item.CenterScore),
                RankMoves(moves, item => item.LateralScore),
                RankMoves(moves, item => item.DefenseScore),
            };
            var indices = new int[rankings.Length];

            while (selected.Count < targetCount)
            {
                bool added = false;
                for (int category = 0; category < rankings.Length && selected.Count < targetCount; category++)
                {
                    List<ScoredMove> ranking = rankings[category];
                    while (indices[category] < ranking.Count
                        && seen.Contains(ranking[indices[category]].Move))
                    {
                        indices[category]++;
                    }
                    if (indices[category] >= ranking.Count)
                    {
                        continue;
                    }

                    ScoredMove move = ranking[indices[category]++];
                    seen.Add(move.Move);
                    selected.Add(move);
                    if (selected.Count < targetCount && !move.Move.IsPass)
                    {
                        GameMove mirrored = PolicyValueFeatureEncoder.MirrorMoveHorizontally(
                            move.Move,
                            catalog);
                        if (!seen.Contains(mirrored)
                            && moveLookup.TryGetValue(mirrored, out ScoredMove mirroredMove))
                        {
                            seen.Add(mirrored);
                            selected.Add(mirroredMove);
                        }
                    }
                    added = true;
                }
                if (!added)
                {
                    break;
                }
            }
        }

        private static List<ScoredMove> RankMoves(
            List<ScoredMove> moves,
            Func<ScoredMove, double> scoreSelector)
        {
            var result = new List<ScoredMove>(moves);
            result.Sort((left, right) =>
            {
                int comparison = scoreSelector(right).CompareTo(scoreSelector(left));
                return comparison != 0 ? comparison : CompareMoves(left.Move, right.Move);
            });
            return result;
        }

        private static int CompareByPrimaryScore(ScoredMove left, ScoredMove right)
        {
            if (left.IsIntermediateTouchdown != right.IsIntermediateTouchdown)
            {
                return left.IsIntermediateTouchdown ? 1 : -1;
            }

            int comparison = right.PrimaryScore.CompareTo(left.PrimaryScore);
            return comparison != 0 ? comparison : CompareMoves(left.Move, right.Move);
        }

        private static HorizontalBounds GetHorizontalBounds(GameState state, bool player)
        {
            int minimumX = GameState.BoardWidth;
            int maximumX = -1;
            for (int x = 0; x < GameState.BoardWidth; x++)
            {
                for (int y = 0; y < GameState.BoardHeight; y++)
                {
                    if (state.TryGetCell(x, y, out BoardCell cell) && cell.Player == player)
                    {
                        minimumX = Math.Min(minimumX, x);
                        maximumX = Math.Max(maximumX, x);
                    }
                }
            }
            return new HorizontalBounds(maximumX >= 0, minimumX, maximumX);
        }

        private static bool IsOpponent(GameState state, int x, int y, bool player)
        {
            return state.TryGetCell(x, y, out BoardCell cell) && cell.Player != player;
        }

        private static bool ContainsPlacement(IReadOnlyList<GameMove> moves)
        {
            for (int i = 0; i < moves.Count; i++)
            {
                if (!moves[i].IsPass)
                {
                    return true;
                }
            }

            return false;
        }

        private static int CompareMoves(GameMove left, GameMove right)
        {
            int comparison = ((int)left.MoveType).CompareTo((int)right.MoveType);
            if (comparison != 0) return comparison;
            if (!left.IsPass && !right.IsPass)
            {
                int leftCenterDistance = Math.Abs((left.X * 2) - (GameState.BoardWidth - 1));
                int rightCenterDistance = Math.Abs((right.X * 2) - (GameState.BoardWidth - 1));
                comparison = leftCenterDistance.CompareTo(rightCenterDistance);
                if (comparison != 0) return comparison;
            }
            comparison = ((int)left.PieceType).CompareTo((int)right.PieceType);
            if (comparison != 0) return comparison;
            comparison = left.Orientation.CompareTo(right.Orientation);
            if (comparison != 0) return comparison;
            comparison = left.Y.CompareTo(right.Y);
            if (comparison != 0) return comparison;

            bool preferRight = ((((int)left.PieceType) + left.Orientation + left.Y) & 1) == 0;
            return preferRight
                ? right.X.CompareTo(left.X)
                : left.X.CompareTo(right.X);
        }

        private static double EvaluateState(GameState state, bool rootPlayer)
        {
            if (state.IsFinished)
            {
                bool player2Won = state.Status == GameStatus.Player2Won;
                return player2Won == rootPlayer ? 1d : -1d;
            }

            int rootOfficialDepth = rootPlayer ? state.Player2Depth : state.Player1Depth;
            int opponentOfficialDepth = rootPlayer ? state.Player1Depth : state.Player2Depth;
            int rootForwardDepth = GetOccupiedForwardDepth(state, rootPlayer);
            int opponentForwardDepth = GetOccupiedForwardDepth(state, !rootPlayer);
            int rootMagnets = 0;
            int opponentMagnets = 0;
            foreach (MagnetInfo magnet in state.GetMagnets())
            {
                if (magnet.Player == rootPlayer)
                {
                    rootMagnets++;
                }
                else
                {
                    opponentMagnets++;
                }
            }

            double official = (rootOfficialDepth - opponentOfficialDepth) / (double)(GameState.BoardHeight - 1);
            double forward = (rootForwardDepth - opponentForwardDepth) / (double)(GameState.BoardHeight - 1);
            double mobility = (rootMagnets - opponentMagnets) / (double)Math.Max(1, rootMagnets + opponentMagnets);
            double value = (official * 0.55d) + (forward * 0.35d) + (mobility * 0.10d);
            return Math.Max(-0.95d, Math.Min(0.95d, value));
        }

        private static int GetOccupiedForwardDepth(GameState state, bool player)
        {
            int maximum = 0;
            for (int x = 0; x < GameState.BoardWidth; x++)
            {
                for (int y = 0; y < GameState.BoardHeight; y++)
                {
                    if (!state.TryGetCell(x, y, out BoardCell cell) || cell.Player != player)
                    {
                        continue;
                    }

                    int depth = player ? (GameState.BoardHeight - 1) - y : y;
                    maximum = Math.Max(maximum, depth);
                }
            }

            return maximum;
        }

        private static MctsSearchStatistics CreateStatistics(
            SearchNode root,
            IReadOnlyList<GameMove> legalMoves,
            int completedIterations,
            long elapsedMilliseconds)
        {
            var searchedChildren = new Dictionary<GameMove, SearchNode>();
            foreach (SearchNode child in root.Children)
            {
                searchedChildren.Add(child.Move, child);
            }

            var moves = new List<MctsMoveStatistics>(legalMoves.Count);
            foreach (GameMove move in legalMoves)
            {
                if (!searchedChildren.TryGetValue(move, out SearchNode child))
                {
                    moves.Add(new MctsMoveStatistics(move, 0, 0d));
                    continue;
                }

                moves.Add(new MctsMoveStatistics(
                    move,
                    child.Visits,
                    child.Visits == 0 ? 0d : child.ValueSum / child.Visits));
            }

            moves.Sort((left, right) => CompareMoves(left.Move, right.Move));
            return new MctsSearchStatistics(completedIterations, elapsedMilliseconds, moves);
        }

        private sealed class SearchNode
        {
            public GameState State { get; }
            public SearchNode Parent { get; }
            public GameMove Move { get; }
            public double Prior { get; }
            public double ArrivalValue { get; }
            public List<CandidateMove> UnexpandedMoves { get; set; }
            public List<SearchNode> Children { get; } = new List<SearchNode>();
            public int Visits { get; set; }
            public double ValueSum { get; set; }

            public SearchNode(
                GameState state,
                SearchNode parent,
                GameMove move,
                double prior,
                List<CandidateMove> unexpandedMoves,
                double arrivalValue = 0d)
            {
                State = state;
                Parent = parent;
                Move = move;
                Prior = prior;
                ArrivalValue = arrivalValue;
                UnexpandedMoves = unexpandedMoves;
            }
        }

        private readonly struct CandidateMove
        {
            public GameMove Move { get; }
            public double Prior { get; }
            public double ArrivalValue { get; }

            public CandidateMove(GameMove move, double prior, double arrivalValue = 0d)
            {
                Move = move;
                Prior = prior;
                ArrivalValue = arrivalValue;
            }
        }

        private readonly struct ScoredMove
        {
            public GameMove Move { get; }
            public double PrimaryScore { get; }
            public double PolicyScore { get; }
            public double ForwardScore { get; }
            public double CenterScore { get; }
            public double LateralScore { get; }
            public double DefenseScore { get; }
            public bool IsIntermediateTouchdown { get; }

            public ScoredMove(
                GameMove move,
                double primaryScore,
                double policyScore,
                double forwardScore,
                double centerScore,
                double lateralScore,
                double defenseScore,
                bool isIntermediateTouchdown)
            {
                Move = move;
                PrimaryScore = primaryScore;
                PolicyScore = policyScore;
                ForwardScore = forwardScore;
                CenterScore = centerScore;
                LateralScore = lateralScore;
                DefenseScore = defenseScore;
                IsIntermediateTouchdown = isIntermediateTouchdown;
            }
        }

        private readonly struct HorizontalBounds
        {
            public bool HasCells { get; }
            public int MinimumX { get; }
            public int MaximumX { get; }

            public HorizontalBounds(bool hasCells, int minimumX, int maximumX)
            {
                HasCells = hasCells;
                MinimumX = minimumX;
                MaximumX = maximumX;
            }
        }
    }

    /// <summary>
    /// ルート局面で各手を調べた回数と評価です。
    /// </summary>
    public sealed class MctsMoveStatistics
    {
        public GameMove Move { get; }
        public int Visits { get; }
        public double MeanValue { get; }

        public MctsMoveStatistics(GameMove move, int visits, double meanValue)
        {
            Move = move ?? throw new ArgumentNullException(nameof(move));
            Visits = visits;
            MeanValue = meanValue;
        }
    }

    /// <summary>
    /// 直前のMCTS探索にかかった回数と時間です。
    /// </summary>
    public sealed class MctsSearchStatistics
    {
        private readonly List<MctsMoveStatistics> moves;

        public int CompletedIterations { get; }
        public long ElapsedMilliseconds { get; }
        public IReadOnlyList<MctsMoveStatistics> Moves => moves;

        public MctsSearchStatistics(
            int completedIterations,
            long elapsedMilliseconds,
            IEnumerable<MctsMoveStatistics> moves)
        {
            CompletedIterations = completedIterations;
            ElapsedMilliseconds = elapsedMilliseconds;
            this.moves = new List<MctsMoveStatistics>(moves ?? throw new ArgumentNullException(nameof(moves)));
        }
    }
}
