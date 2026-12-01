using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Goryujin.GameCore;

namespace Goryujin.AI
{
    public sealed class FormalEvaluationOpeningFeatures
    {
        public int PlyCount { get; }
        public int OccupiedCells { get; }
        public int Player1UsedPieces { get; }
        public int Player2UsedPieces { get; }
        public int Player1DistinctPieceTypes { get; }
        public int Player2DistinctPieceTypes { get; }
        public int DistinctOrientations { get; }
        public int Player1ForwardDepth { get; }
        public int Player2ForwardDepth { get; }
        public int Player1Magnets { get; }
        public int Player2Magnets { get; }
        public int Player1LegalPlacements { get; }
        public int Player2LegalPlacements { get; }
        public double Player1MeanX { get; }
        public double Player2MeanX { get; }
        public int CentralCells { get; }
        public int FlankCells { get; }
        public string LaneClass { get; }
        public string AdvanceClass { get; }
        public string RouteClass { get; }
        public double BalanceScore { get; }

        public FormalEvaluationOpeningFeatures(
            int plyCount,
            int occupiedCells,
            int player1UsedPieces,
            int player2UsedPieces,
            int player1DistinctPieceTypes,
            int player2DistinctPieceTypes,
            int distinctOrientations,
            int player1ForwardDepth,
            int player2ForwardDepth,
            int player1Magnets,
            int player2Magnets,
            int player1LegalPlacements,
            int player2LegalPlacements,
            double player1MeanX,
            double player2MeanX,
            int centralCells,
            int flankCells,
            string laneClass,
            string advanceClass,
            string routeClass,
            double balanceScore)
        {
            PlyCount = plyCount;
            OccupiedCells = occupiedCells;
            Player1UsedPieces = player1UsedPieces;
            Player2UsedPieces = player2UsedPieces;
            Player1DistinctPieceTypes = player1DistinctPieceTypes;
            Player2DistinctPieceTypes = player2DistinctPieceTypes;
            DistinctOrientations = distinctOrientations;
            Player1ForwardDepth = player1ForwardDepth;
            Player2ForwardDepth = player2ForwardDepth;
            Player1Magnets = player1Magnets;
            Player2Magnets = player2Magnets;
            Player1LegalPlacements = player1LegalPlacements;
            Player2LegalPlacements = player2LegalPlacements;
            Player1MeanX = player1MeanX;
            Player2MeanX = player2MeanX;
            CentralCells = centralCells;
            FlankCells = flankCells;
            LaneClass = laneClass ?? throw new ArgumentNullException(nameof(laneClass));
            AdvanceClass = advanceClass ?? throw new ArgumentNullException(nameof(advanceClass));
            RouteClass = routeClass ?? throw new ArgumentNullException(nameof(routeClass));
            BalanceScore = balanceScore;
        }
    }

    public sealed class FormalEvaluationOpeningRecord
    {
        public PairedEvaluationOpening Opening { get; }
        public int GenerationSeed { get; }
        public int MatchSeed { get; }
        public FormalEvaluationOpeningFeatures Features { get; }

        public FormalEvaluationOpeningRecord(
            PairedEvaluationOpening opening,
            int generationSeed,
            int matchSeed,
            FormalEvaluationOpeningFeatures features)
        {
            Opening = opening ?? throw new ArgumentNullException(nameof(opening));
            GenerationSeed = generationSeed;
            MatchSeed = matchSeed;
            Features = features ?? throw new ArgumentNullException(nameof(features));
        }
    }

    public sealed class FormalEvaluationOpeningSuiteArtifact
    {
        private readonly List<FormalEvaluationOpeningRecord> openings;

        public int FormatVersion { get; }
        public string SuiteId { get; }
        public PairedEvaluationSuitePurpose Purpose { get; }
        public string RulesVersion { get; }
        public string RandomVersion { get; }
        public string GeneratorVersion { get; }
        public int MasterSeed { get; }
        public int MatchSeedBase { get; }
        public int FirstPlyCount { get; }
        public int LastPlyCount { get; }
        public int OpeningsPerPly { get; }
        public int CandidateCountPerPly { get; }
        public string SelectionPolicy { get; }
        public IReadOnlyList<FormalEvaluationOpeningRecord> Openings => openings;
        public PairedEvaluationOpeningSuite PairedSuite { get; }
        public string SuiteSha256 => PairedSuite.SuiteSha256;

        public FormalEvaluationOpeningSuiteArtifact(
            int formatVersion,
            string suiteId,
            PairedEvaluationSuitePurpose purpose,
            string rulesVersion,
            string randomVersion,
            string generatorVersion,
            int masterSeed,
            int matchSeedBase,
            int firstPlyCount,
            int lastPlyCount,
            int openingsPerPly,
            int candidateCountPerPly,
            string selectionPolicy,
            IEnumerable<FormalEvaluationOpeningRecord> openings)
        {
            FormatVersion = formatVersion;
            SuiteId = suiteId ?? throw new ArgumentNullException(nameof(suiteId));
            Purpose = purpose;
            RulesVersion = rulesVersion ?? throw new ArgumentNullException(nameof(rulesVersion));
            RandomVersion = randomVersion ?? throw new ArgumentNullException(nameof(randomVersion));
            GeneratorVersion = generatorVersion ?? throw new ArgumentNullException(nameof(generatorVersion));
            MasterSeed = masterSeed;
            MatchSeedBase = matchSeedBase;
            FirstPlyCount = firstPlyCount;
            LastPlyCount = lastPlyCount;
            OpeningsPerPly = openingsPerPly;
            CandidateCountPerPly = candidateCountPerPly;
            SelectionPolicy = selectionPolicy ?? throw new ArgumentNullException(nameof(selectionPolicy));
            this.openings = new List<FormalEvaluationOpeningRecord>(
                openings ?? throw new ArgumentNullException(nameof(openings)));
            PairedSuite = new PairedEvaluationOpeningSuite(
                SuiteId,
                Purpose,
                MasterSeed,
                this.openings.Select(item =>
                    new PairedEvaluationOpeningCase(item.Opening, item.MatchSeed)));
        }
    }

    public sealed class FormalEvaluationOpeningGenerationAudit
    {
        public string SuiteId { get; }
        public int PlyCount { get; }
        public int CandidateIndex { get; }
        public int Seed { get; }
        public bool Eligible { get; internal set; }
        public bool Selected { get; internal set; }
        public string Reason { get; internal set; }
        public string DuplicateKey { get; internal set; }
        public FormalEvaluationOpeningFeatures Features { get; internal set; }

        internal FormalEvaluationOpeningGenerationAudit(
            string suiteId,
            int plyCount,
            int candidateIndex,
            int seed)
        {
            SuiteId = suiteId;
            PlyCount = plyCount;
            CandidateIndex = candidateIndex;
            Seed = seed;
            Reason = "generated";
        }
    }

    public sealed class FormalEvaluationOpeningGenerationResult
    {
        public FormalEvaluationOpeningSuiteArtifact Suite { get; }
        public IReadOnlyList<FormalEvaluationOpeningGenerationAudit> Audit { get; }

        public FormalEvaluationOpeningGenerationResult(
            FormalEvaluationOpeningSuiteArtifact suite,
            IReadOnlyList<FormalEvaluationOpeningGenerationAudit> audit)
        {
            Suite = suite ?? throw new ArgumentNullException(nameof(suite));
            Audit = audit ?? throw new ArgumentNullException(nameof(audit));
        }
    }

    public sealed class FormalEvaluationOpeningSuiteBundle
    {
        public FormalEvaluationOpeningGenerationResult Preliminary { get; }
        public FormalEvaluationOpeningGenerationResult Confirmation { get; }

        public FormalEvaluationOpeningSuiteBundle(
            FormalEvaluationOpeningGenerationResult preliminary,
            FormalEvaluationOpeningGenerationResult confirmation)
        {
            Preliminary = preliminary ?? throw new ArgumentNullException(nameof(preliminary));
            Confirmation = confirmation ?? throw new ArgumentNullException(nameof(confirmation));
            FormalEvaluationOpeningSuiteValidator.ValidateBundle(
                Preliminary.Suite,
                Confirmation.Suite);
        }
    }

    public static class FormalEvaluationOpeningSuiteDefinition
    {
        public const int FormatVersion = 1;
        public const string GeneratorVersion = "model-independent-stratified-v2-formal";
        public const string PreliminarySuiteId = "normal-formal-preliminary-v1-20261126";
        public const string ConfirmationSuiteId = "normal-formal-confirmation-v1-20261126";
        public const int PreliminaryMasterSeed = 2026112601;
        public const int ConfirmationMasterSeed = 2026112602;
        public const int PreliminaryMatchSeedBase = 510000000;
        public const int ConfirmationMatchSeedBase = 520000000;
        public const int FirstPlyCount = 8;
        public const int LastPlyCount = 17;
        public const int PreliminaryOpeningsPerPly = 2;
        public const int ConfirmationOpeningsPerPly = 10;
        public const int CandidateCountPerPly = 80;
        public const int PreliminaryOpeningCount = 20;
        public const int ConfirmationOpeningCount = 100;
        public const int IntermediateOpeningCount = 50;
        public const string SelectionPolicy =
            "No model, Policy, Value, MCTS or game result is used. Generate partial histories from "
            + "sorted official legal placements only; exclude pass/td, terminal/immediate-touchdown and "
            + "extreme imbalance; reject exact/horizontal-mirror duplicates; select by fixed feature "
            + "coverage and move-history distance. Confirmation entries 1-50 contain five per ply.";
    }

    public static class FormalEvaluationOpeningSuiteGenerator
    {
        private const int MaximumForwardDepthDifference = 8;
        private const int MaximumMagnetDifference = 8;
        private const double MaximumLegalMoveRatio = 8d;

        public static FormalEvaluationOpeningSuiteBundle GenerateBundle()
        {
            var globalDuplicateKeys = new HashSet<string>(StringComparer.Ordinal);
            var globalGenerationSeeds = new HashSet<int>();
            FormalEvaluationOpeningGenerationResult preliminary = Generate(
                FormalEvaluationOpeningSuiteDefinition.PreliminarySuiteId,
                PairedEvaluationSuitePurpose.Preliminary,
                FormalEvaluationOpeningSuiteDefinition.PreliminaryMasterSeed,
                FormalEvaluationOpeningSuiteDefinition.PreliminaryMatchSeedBase,
                FormalEvaluationOpeningSuiteDefinition.PreliminaryOpeningsPerPly,
                globalDuplicateKeys,
                globalGenerationSeeds);
            FormalEvaluationOpeningGenerationResult confirmation = Generate(
                FormalEvaluationOpeningSuiteDefinition.ConfirmationSuiteId,
                PairedEvaluationSuitePurpose.Confirmation,
                FormalEvaluationOpeningSuiteDefinition.ConfirmationMasterSeed,
                FormalEvaluationOpeningSuiteDefinition.ConfirmationMatchSeedBase,
                FormalEvaluationOpeningSuiteDefinition.ConfirmationOpeningsPerPly,
                globalDuplicateKeys,
                globalGenerationSeeds);
            return new FormalEvaluationOpeningSuiteBundle(preliminary, confirmation);
        }

        private static FormalEvaluationOpeningGenerationResult Generate(
            string suiteId,
            PairedEvaluationSuitePurpose purpose,
            int masterSeed,
            int matchSeedBase,
            int openingsPerPly,
            ISet<string> globalDuplicateKeys,
            ISet<int> globalGenerationSeeds)
        {
            var rules = new GameRules();
            var audits = new List<FormalEvaluationOpeningGenerationAudit>();
            var selectedByPly = new Dictionary<int, List<Candidate>>();
            var suiteDuplicateKeys = new HashSet<string>(StringComparer.Ordinal);

            for (int plyCount = FormalEvaluationOpeningSuiteDefinition.FirstPlyCount;
                 plyCount <= FormalEvaluationOpeningSuiteDefinition.LastPlyCount;
                 plyCount++)
            {
                var candidates = new List<Candidate>();
                for (int candidateIndex = 0;
                     candidateIndex < FormalEvaluationOpeningSuiteDefinition.CandidateCountPerPly;
                     candidateIndex++)
                {
                    int seed = unchecked(masterSeed + (plyCount * 100000) + (candidateIndex * 7919));
                    if (!globalGenerationSeeds.Add(seed))
                    {
                        throw new InvalidOperationException("Generation seed collision: " + seed);
                    }

                    Candidate candidate = TryGenerateCandidate(
                        suiteId,
                        plyCount,
                        candidateIndex,
                        seed,
                        rules);
                    candidates.Add(candidate);
                    audits.Add(candidate.Audit);
                }

                List<Candidate> selected = SelectDiverseCandidates(
                    candidates.Where(item => item.Eligible).ToList(),
                    openingsPerPly,
                    suiteDuplicateKeys,
                    globalDuplicateKeys);
                if (selected.Count != openingsPerPly)
                {
                    throw new InvalidOperationException(
                        string.Format(
                            CultureInfo.InvariantCulture,
                            "{0}: could not select {1} unique openings at ply {2}; selected {3}.",
                            suiteId,
                            openingsPerPly,
                            plyCount,
                            selected.Count));
                }
                selectedByPly.Add(plyCount, selected);
            }

            List<Candidate> ordered = OrderForEvaluation(selectedByPly, openingsPerPly);
            var records = new List<FormalEvaluationOpeningRecord>(ordered.Count);
            for (int index = 0; index < ordered.Count; index++)
            {
                Candidate candidate = ordered[index];
                candidate.Audit.Selected = true;
                candidate.Audit.Reason = "selected";
                string prefix = purpose == PairedEvaluationSuitePurpose.Preliminary ? "pre" : "con";
                string openingId = string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}-{1:D3}-ply-{2}",
                    prefix,
                    index + 1,
                    candidate.PlyCount);
                var opening = new PairedEvaluationOpening(
                    openingId,
                    candidate.Moves,
                    (candidate.PlyCount & 1) != 0,
                    rules);
                if (!string.Equals(opening.DuplicateKey, candidate.Opening.DuplicateKey, StringComparison.Ordinal))
                    throw new InvalidOperationException("Opening identity changed while assigning ID.");
                records.Add(new FormalEvaluationOpeningRecord(
                    opening,
                    candidate.Seed,
                    checked(matchSeedBase + index + 1),
                    candidate.Features));
            }

            var suite = new FormalEvaluationOpeningSuiteArtifact(
                FormalEvaluationOpeningSuiteDefinition.FormatVersion,
                suiteId,
                purpose,
                GameState.RulesVersion,
                DeterministicRandom.Version,
                FormalEvaluationOpeningSuiteDefinition.GeneratorVersion,
                masterSeed,
                matchSeedBase,
                FormalEvaluationOpeningSuiteDefinition.FirstPlyCount,
                FormalEvaluationOpeningSuiteDefinition.LastPlyCount,
                openingsPerPly,
                FormalEvaluationOpeningSuiteDefinition.CandidateCountPerPly,
                FormalEvaluationOpeningSuiteDefinition.SelectionPolicy,
                records);
            FormalEvaluationOpeningSuiteValidator.ValidateSuite(suite);
            return new FormalEvaluationOpeningGenerationResult(suite, audits);
        }

        private static Candidate TryGenerateCandidate(
            string suiteId,
            int plyCount,
            int candidateIndex,
            int seed,
            GameRules rules)
        {
            var audit = new FormalEvaluationOpeningGenerationAudit(
                suiteId,
                plyCount,
                candidateIndex,
                seed);
            try
            {
                var state = new GameState();
                var random = new DeterministicRandom(seed);
                var moves = new List<GameMove>(plyCount);
                for (int ply = 0; ply < plyCount; ply++)
                {
                    List<GameMove> legal = rules.GetLegalMoves(state)
                        .Where(move => !move.IsPass && move.PieceType != PieceType.td)
                        .OrderBy(move => (int)move.PieceType)
                        .ThenBy(move => move.Orientation)
                        .ThenBy(move => move.Y)
                        .ThenBy(move => move.X)
                        .ToList();
                    if (legal.Count == 0) return Reject(audit, "no-normal-placement");

                    List<IGrouping<PieceType, GameMove>> pieceBuckets = legal
                        .GroupBy(move => move.PieceType)
                        .OrderBy(group => (int)group.Key)
                        .ToList();
                    IGrouping<PieceType, GameMove> bucket = pieceBuckets[random.Next(pieceBuckets.Count)];
                    List<GameMove> bucketMoves = bucket.ToList();
                    GameMove selected = bucketMoves[random.Next(bucketMoves.Count)];
                    if (!rules.TryApplyMove(state, selected, out GameResult result))
                        return Reject(audit, "engine-rejected-legal-" + result.RejectionReason);
                    moves.Add(selected);
                    if (state.IsFinished) return Reject(audit, "finished-during-opening");
                }

                var opening = new PairedEvaluationOpening(
                    "candidate-" + seed.ToString(CultureInfo.InvariantCulture),
                    moves,
                    state.CurrentPlayer,
                    rules);
                FormalEvaluationOpeningFeatures features = Measure(state, moves, rules);
                string rejection = GetQualityRejection(state, features, rules);
                if (rejection != null) return Reject(audit, rejection);

                audit.Eligible = true;
                audit.Reason = "eligible";
                audit.DuplicateKey = opening.DuplicateKey;
                audit.Features = features;
                return new Candidate(
                    plyCount,
                    candidateIndex,
                    seed,
                    moves,
                    opening,
                    features,
                    audit,
                    true);
            }
            catch (Exception exception) when (!(exception is OutOfMemoryException))
            {
                return Reject(audit, "exception-" + exception.GetType().Name);
            }
        }

        private static string GetQualityRejection(
            GameState state,
            FormalEvaluationOpeningFeatures features,
            GameRules rules)
        {
            if (state.IsFinished) return "finished";
            if (HasImmediateWin(state, false, rules)) return "player1-immediate-touchdown";
            if (HasImmediateWin(state, true, rules)) return "player2-immediate-touchdown";
            if (features.Player1LegalPlacements == 0 || features.Player2LegalPlacements == 0)
                return "no-normal-placement";
            if (Math.Abs(features.Player1ForwardDepth - features.Player2ForwardDepth)
                > MaximumForwardDepthDifference)
                return "extreme-forward-depth";
            if (Math.Abs(features.Player1Magnets - features.Player2Magnets) > MaximumMagnetDifference)
                return "extreme-magnet-difference";
            double legalRatio = Math.Max(features.Player1LegalPlacements, features.Player2LegalPlacements)
                / (double)Math.Max(1, Math.Min(features.Player1LegalPlacements, features.Player2LegalPlacements));
            if (legalRatio > MaximumLegalMoveRatio) return "extreme-legal-move-ratio";
            return null;
        }

        private static FormalEvaluationOpeningFeatures Measure(
            GameState state,
            IReadOnlyList<GameMove> moves,
            GameRules rules)
        {
            int p1Cells = 0;
            int p2Cells = 0;
            int centralCells = 0;
            int flankCells = 0;
            long p1X = 0;
            long p2X = 0;
            int p1Depth = 0;
            int p2Depth = 0;
            for (int y = 0; y < GameState.BoardHeight; y++)
            {
                for (int x = 0; x < GameState.BoardWidth; x++)
                {
                    if (!state.TryGetCell(x, y, out BoardCell cell)) continue;
                    if (x >= 20 && x <= 39) centralCells++; else flankCells++;
                    if (cell.Player)
                    {
                        p2Cells++;
                        p2X += x;
                        p2Depth = Math.Max(p2Depth, (GameState.BoardHeight - 1) - y);
                    }
                    else
                    {
                        p1Cells++;
                        p1X += x;
                        p1Depth = Math.Max(p1Depth, y);
                    }
                }
            }

            double p1MeanX = p1Cells == 0 ? 0d : p1X / (double)p1Cells;
            double p2MeanX = p2Cells == 0 ? 0d : p2X / (double)p2Cells;
            double combinedMeanX = (p1X + p2X) / (double)Math.Max(1, p1Cells + p2Cells);
            string laneClass = combinedMeanX < 24d
                ? "left-flank"
                : combinedMeanX > 35d ? "right-flank" : "central";
            int depthDifference = p1Depth - p2Depth;
            string advanceClass = Math.Abs(depthDifference) <= 1
                ? "balanced"
                : depthDifference > 0 ? "player1-forward" : "player2-forward";
            string routeClass = Math.Abs(p1MeanX - p2MeanX) <= 8d ? "converging" : "separated";
            int p1Legal = CountNormalPlacements(state, false, rules);
            int p2Legal = CountNormalPlacements(state, true, rules);
            int p1Magnets = state.GetMagnets().Count(item => !item.Player);
            int p2Magnets = state.GetMagnets().Count(item => item.Player);
            double legalRatio = Math.Max(p1Legal, p2Legal) / (double)Math.Max(1, Math.Min(p1Legal, p2Legal));
            double balanceScore = (Math.Abs(depthDifference) * 100d)
                + (Math.Abs(Math.Log(Math.Max(1d, legalRatio))) * 20d)
                + (Math.Abs(p1Magnets - p2Magnets) * 5d);
            var p1Pieces = new HashSet<PieceType>();
            var p2Pieces = new HashSet<PieceType>();
            var orientations = new HashSet<string>(StringComparer.Ordinal);
            for (int index = 0; index < moves.Count; index++)
            {
                GameMove move = moves[index];
                if ((index & 1) == 0) p1Pieces.Add(move.PieceType); else p2Pieces.Add(move.PieceType);
                orientations.Add(move.PieceType + ":" + move.Orientation.ToString(CultureInfo.InvariantCulture));
            }

            return new FormalEvaluationOpeningFeatures(
                moves.Count,
                state.OccupiedCellCount,
                (moves.Count + 1) / 2,
                moves.Count / 2,
                p1Pieces.Count,
                p2Pieces.Count,
                orientations.Count,
                p1Depth,
                p2Depth,
                p1Magnets,
                p2Magnets,
                p1Legal,
                p2Legal,
                p1MeanX,
                p2MeanX,
                centralCells,
                flankCells,
                laneClass,
                advanceClass,
                routeClass,
                balanceScore);
        }

        private static List<Candidate> SelectDiverseCandidates(
            List<Candidate> candidates,
            int count,
            ISet<string> suiteDuplicateKeys,
            ISet<string> globalDuplicateKeys)
        {
            var unique = new List<Candidate>();
            var localKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (Candidate candidate in candidates.OrderBy(item => item.Seed))
            {
                if (!localKeys.Add(candidate.Opening.DuplicateKey)
                    || suiteDuplicateKeys.Contains(candidate.Opening.DuplicateKey)
                    || globalDuplicateKeys.Contains(candidate.Opening.DuplicateKey))
                {
                    candidate.Audit.Eligible = false;
                    candidate.Audit.Reason = "duplicate-exact-or-horizontal-mirror";
                    continue;
                }
                unique.Add(candidate);
            }

            var selected = new List<Candidate>();
            var laneClasses = new HashSet<string>(StringComparer.Ordinal);
            var advanceClasses = new HashSet<string>(StringComparer.Ordinal);
            var routeClasses = new HashSet<string>(StringComparer.Ordinal);
            while (selected.Count < count)
            {
                Candidate best = null;
                double bestScore = double.NegativeInfinity;
                foreach (Candidate candidate in unique)
                {
                    if (selected.Contains(candidate)) continue;
                    int minimumDistance = selected.Count == 0
                        ? 0
                        : selected.Min(other => MoveDistance(candidate.Moves, other.Moves));
                    double coverage = laneClasses.Contains(candidate.Features.LaneClass) ? 0d : 600d;
                    coverage += advanceClasses.Contains(candidate.Features.AdvanceClass) ? 0d : 350d;
                    coverage += routeClasses.Contains(candidate.Features.RouteClass) ? 0d : 250d;
                    double score = coverage + (minimumDistance * 12d)
                        + (candidate.Features.DistinctOrientations * 3d)
                        - candidate.Features.BalanceScore;
                    if (score > bestScore
                        || (score == bestScore && (best == null || candidate.Seed < best.Seed)))
                    {
                        best = candidate;
                        bestScore = score;
                    }
                }
                if (best == null) break;
                selected.Add(best);
                laneClasses.Add(best.Features.LaneClass);
                advanceClasses.Add(best.Features.AdvanceClass);
                routeClasses.Add(best.Features.RouteClass);
            }

            foreach (Candidate candidate in selected)
            {
                suiteDuplicateKeys.Add(candidate.Opening.DuplicateKey);
                globalDuplicateKeys.Add(candidate.Opening.DuplicateKey);
            }
            return selected;
        }

        private static List<Candidate> OrderForEvaluation(
            IReadOnlyDictionary<int, List<Candidate>> selectedByPly,
            int openingsPerPly)
        {
            var ordered = new List<Candidate>();
            int phaseSize = openingsPerPly == FormalEvaluationOpeningSuiteDefinition.ConfirmationOpeningsPerPly
                ? openingsPerPly / 2
                : openingsPerPly;
            for (int phaseStart = 0; phaseStart < openingsPerPly; phaseStart += phaseSize)
            {
                int phaseEnd = Math.Min(openingsPerPly, phaseStart + phaseSize);
                for (int ply = FormalEvaluationOpeningSuiteDefinition.FirstPlyCount;
                     ply <= FormalEvaluationOpeningSuiteDefinition.LastPlyCount;
                     ply++)
                {
                    List<Candidate> candidates = selectedByPly[ply]
                        .OrderBy(item => item.CandidateIndex)
                        .ToList();
                    for (int index = phaseStart; index < phaseEnd; index++) ordered.Add(candidates[index]);
                }
            }
            return ordered;
        }

        private static int MoveDistance(IReadOnlyList<GameMove> left, IReadOnlyList<GameMove> right)
        {
            int distance = 0;
            int length = Math.Min(left.Count, right.Count);
            for (int index = 0; index < length; index++)
            {
                GameMove a = left[index];
                GameMove b = right[index];
                if (a.PieceType != b.PieceType) distance += 4;
                if (a.Orientation != b.Orientation) distance += 2;
                distance += Math.Min(6, Math.Abs(a.X - b.X));
                distance += Math.Min(4, Math.Abs(a.Y - b.Y));
            }
            return distance + Math.Abs(left.Count - right.Count) * 8;
        }

        private static bool HasImmediateWin(GameState state, bool player, GameRules rules)
        {
            foreach (GameMove move in rules.GetLegalTouchdownMoves(state, player))
            {
                if (rules.TryApplyMoveForPlayer(state, player, move, out _, out GameResult result)
                    && result.Winner == player)
                    return true;
            }
            return false;
        }

        private static int CountNormalPlacements(GameState state, bool player, GameRules rules)
        {
            return rules.GetLegalMoves(state, player)
                .Count(move => !move.IsPass && move.PieceType != PieceType.td);
        }

        private static Candidate Reject(
            FormalEvaluationOpeningGenerationAudit audit,
            string reason)
        {
            audit.Eligible = false;
            audit.Selected = false;
            audit.Reason = reason;
            return new Candidate(audit);
        }

        private sealed class Candidate
        {
            public int PlyCount { get; }
            public int CandidateIndex { get; }
            public int Seed { get; }
            public IReadOnlyList<GameMove> Moves { get; }
            public PairedEvaluationOpening Opening { get; }
            public FormalEvaluationOpeningFeatures Features { get; }
            public FormalEvaluationOpeningGenerationAudit Audit { get; }
            public bool Eligible { get; }

            public Candidate(FormalEvaluationOpeningGenerationAudit audit)
            {
                Audit = audit;
                Moves = new List<GameMove>();
            }

            public Candidate(
                int plyCount,
                int candidateIndex,
                int seed,
                IReadOnlyList<GameMove> moves,
                PairedEvaluationOpening opening,
                FormalEvaluationOpeningFeatures features,
                FormalEvaluationOpeningGenerationAudit audit,
                bool eligible)
            {
                PlyCount = plyCount;
                CandidateIndex = candidateIndex;
                Seed = seed;
                Moves = moves;
                Opening = opening;
                Features = features;
                Audit = audit;
                Eligible = eligible;
            }
        }
    }

    public static class FormalEvaluationOpeningSuiteValidator
    {
        public static void ValidateBundle(
            FormalEvaluationOpeningSuiteArtifact preliminary,
            FormalEvaluationOpeningSuiteArtifact confirmation)
        {
            ValidateSuite(preliminary);
            ValidateSuite(confirmation);
            if (preliminary.Purpose != PairedEvaluationSuitePurpose.Preliminary
                || confirmation.Purpose != PairedEvaluationSuitePurpose.Confirmation)
                throw new InvalidOperationException("Preliminary and confirmation purposes are not separated.");

            var duplicateKeys = new HashSet<string>(StringComparer.Ordinal);
            var matchSeeds = new HashSet<int>();
            var generationSeeds = new HashSet<int>();
            foreach (FormalEvaluationOpeningRecord record in preliminary.Openings.Concat(confirmation.Openings))
            {
                if (!duplicateKeys.Add(record.Opening.DuplicateKey))
                    throw new InvalidOperationException("Cross-suite opening duplicate: " + record.Opening.OpeningId);
                if (!matchSeeds.Add(record.MatchSeed))
                    throw new InvalidOperationException("Cross-suite match seed duplicate: " + record.MatchSeed);
                if (!generationSeeds.Add(record.GenerationSeed))
                    throw new InvalidOperationException("Cross-suite generation seed duplicate: " + record.GenerationSeed);
            }
        }

        public static void ValidateSuite(FormalEvaluationOpeningSuiteArtifact suite)
        {
            if (suite == null) throw new ArgumentNullException(nameof(suite));
            if (suite.FormatVersion != FormalEvaluationOpeningSuiteDefinition.FormatVersion
                || suite.RulesVersion != GameState.RulesVersion
                || suite.RandomVersion != DeterministicRandom.Version
                || suite.GeneratorVersion != FormalEvaluationOpeningSuiteDefinition.GeneratorVersion
                || suite.FirstPlyCount != FormalEvaluationOpeningSuiteDefinition.FirstPlyCount
                || suite.LastPlyCount != FormalEvaluationOpeningSuiteDefinition.LastPlyCount
                || suite.CandidateCountPerPly != FormalEvaluationOpeningSuiteDefinition.CandidateCountPerPly
                || suite.SelectionPolicy != FormalEvaluationOpeningSuiteDefinition.SelectionPolicy)
                throw new InvalidOperationException("Opening suite generation contract does not match.");

            int expectedCount = (suite.LastPlyCount - suite.FirstPlyCount + 1) * suite.OpeningsPerPly;
            if (suite.Openings.Count != expectedCount)
                throw new InvalidOperationException("Opening count does not match the stratification contract.");

            var ids = new HashSet<string>(StringComparer.Ordinal);
            var matchSeeds = new HashSet<int>();
            var generationSeeds = new HashSet<int>();
            var duplicateKeys = new HashSet<string>(StringComparer.Ordinal);
            var countsByPly = new Dictionary<int, int>();
            var rules = new GameRules();
            foreach (FormalEvaluationOpeningRecord record in suite.Openings)
            {
                if (record == null || !ids.Add(record.Opening.OpeningId))
                    throw new InvalidOperationException("Opening ID is missing or duplicated.");
                if (!matchSeeds.Add(record.MatchSeed))
                    throw new InvalidOperationException("Match seed is duplicated.");
                if (!generationSeeds.Add(record.GenerationSeed))
                    throw new InvalidOperationException("Generation seed is duplicated.");
                if (!duplicateKeys.Add(record.Opening.DuplicateKey))
                    throw new InvalidOperationException("Exact or horizontal-mirror state is duplicated.");
                if (record.Opening.Moves.Count != record.Features.PlyCount)
                    throw new InvalidOperationException("Move history and ply count differ.");
                if (record.Opening.ExpectedCurrentPlayer != ((record.Features.PlyCount & 1) != 0))
                    throw new InvalidOperationException("Side to move does not match ply parity.");
                if (record.Opening.Moves.Any(move => move.IsPass || move.PieceType == PieceType.td))
                    throw new InvalidOperationException("Opening contains pass or touchdown.");

                GameState state = record.Opening.Replay(rules);
                if (state.IsFinished || state.ConsecutivePasses != 0)
                    throw new InvalidOperationException("Opening is terminal or has an invalid pass state.");
                if (state.Player1ReachY != 0 || state.Player2ReachY != GameState.BoardHeight - 1)
                    throw new InvalidOperationException("Opening has an unexpected touchdown reach state.");
                if (state.OccupiedCellCount != record.Features.PlyCount * 5)
                    throw new InvalidOperationException("Occupied cells do not match pentomino move history.");
                ValidateStocks(record, state);
                ValidateFeatures(record.Features, state, rules);
                countsByPly.TryGetValue(record.Features.PlyCount, out int count);
                countsByPly[record.Features.PlyCount] = count + 1;
            }

            for (int ply = suite.FirstPlyCount; ply <= suite.LastPlyCount; ply++)
            {
                if (!countsByPly.TryGetValue(ply, out int count) || count != suite.OpeningsPerPly)
                    throw new InvalidOperationException("Ply distribution is not fixed at ply " + ply);
            }

            if (suite.Purpose == PairedEvaluationSuitePurpose.Confirmation)
            {
                IReadOnlyList<FormalEvaluationOpeningRecord> intermediate = suite.Openings
                    .Take(FormalEvaluationOpeningSuiteDefinition.IntermediateOpeningCount)
                    .ToList();
                for (int ply = suite.FirstPlyCount; ply <= suite.LastPlyCount; ply++)
                {
                    if (intermediate.Count(item => item.Features.PlyCount == ply) != 5)
                        throw new InvalidOperationException("Intermediate 50 openings are not stratified.");
                }
            }
        }

        private static void ValidateStocks(FormalEvaluationOpeningRecord record, GameState state)
        {
            foreach (bool player in new[] { false, true })
            {
                foreach (PieceType pieceType in PieceShapeCatalog.NormalPieceTypes)
                {
                    int used = 0;
                    for (int index = 0; index < record.Opening.Moves.Count; index++)
                    {
                        if (((index & 1) != 0) == player
                            && record.Opening.Moves[index].PieceType == pieceType)
                            used++;
                    }
                    int expected = GameState.InitialStockPerPiece - used;
                    if (state.GetRemainingPieces(player, pieceType) != expected)
                        throw new InvalidOperationException("Remaining piece stock does not match history.");
                }
            }
        }

        private static void ValidateFeatures(
            FormalEvaluationOpeningFeatures features,
            GameState state,
            GameRules rules)
        {
            int actualPlayer1Depth = 0;
            int actualPlayer2Depth = 0;
            for (int y = 0; y < GameState.BoardHeight; y++)
            {
                for (int x = 0; x < GameState.BoardWidth; x++)
                {
                    if (!state.TryGetCell(x, y, out BoardCell cell)) continue;
                    if (cell.Player)
                        actualPlayer2Depth = Math.Max(actualPlayer2Depth, (GameState.BoardHeight - 1) - y);
                    else
                        actualPlayer1Depth = Math.Max(actualPlayer1Depth, y);
                }
            }
            int actualPlayer1Magnets = state.GetMagnets().Count(item => !item.Player);
            int actualPlayer2Magnets = state.GetMagnets().Count(item => item.Player);
            int actualPlayer1Legal = CountNormalPlacements(state, false, rules);
            int actualPlayer2Legal = CountNormalPlacements(state, true, rules);
            if (features.OccupiedCells != state.OccupiedCellCount
                || features.Player1ForwardDepth != actualPlayer1Depth
                || features.Player2ForwardDepth != actualPlayer2Depth
                || features.Player1Magnets != actualPlayer1Magnets
                || features.Player2Magnets != actualPlayer2Magnets
                || features.Player1LegalPlacements != actualPlayer1Legal
                || features.Player2LegalPlacements != actualPlayer2Legal)
            {
                throw new InvalidOperationException(string.Format(
                    CultureInfo.InvariantCulture,
                    "Stored opening features do not match replayed state: cells {0}/{1}, depths {2}/{3} {4}/{5}, magnets {6}/{7} {8}/{9}, legal {10}/{11} {12}/{13}.",
                    features.OccupiedCells,
                    state.OccupiedCellCount,
                    features.Player1ForwardDepth,
                    actualPlayer1Depth,
                    features.Player2ForwardDepth,
                    actualPlayer2Depth,
                    features.Player1Magnets,
                    actualPlayer1Magnets,
                    features.Player2Magnets,
                    actualPlayer2Magnets,
                    features.Player1LegalPlacements,
                    actualPlayer1Legal,
                    features.Player2LegalPlacements,
                    actualPlayer2Legal));
            }
        }

        private static int CountNormalPlacements(GameState state, bool player, GameRules rules)
        {
            return rules.GetLegalMoves(state, player)
                .Count(move => !move.IsPass && move.PieceType != PieceType.td);
        }
    }
}
