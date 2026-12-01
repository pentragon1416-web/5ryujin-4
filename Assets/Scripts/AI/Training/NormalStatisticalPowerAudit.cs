using System;

namespace Goryujin.AI
{
    public sealed class NormalStatisticalGuaranteeConditions
    {
        public bool PairDefinitionsFixedBeforeResults { get; }
        public bool PairsIndependentEnoughForDesign { get; }
        public bool SignsExchangeableUnderNull { get; }
        public bool CompletePairsOnly { get; }
        public bool NoPostResultGameAddition { get; }

        public bool IsSatisfied => PairDefinitionsFixedBeforeResults
            && PairsIndependentEnoughForDesign
            && SignsExchangeableUnderNull
            && CompletePairsOnly
            && NoPostResultGameAddition;

        public NormalStatisticalGuaranteeConditions(
            bool pairDefinitionsFixedBeforeResults,
            bool pairsIndependentEnoughForDesign,
            bool signsExchangeableUnderNull,
            bool completePairsOnly,
            bool noPostResultGameAddition)
        {
            PairDefinitionsFixedBeforeResults = pairDefinitionsFixedBeforeResults;
            PairsIndependentEnoughForDesign = pairsIndependentEnoughForDesign;
            SignsExchangeableUnderNull = signsExchangeableUnderNull;
            CompletePairsOnly = completePairsOnly;
            NoPostResultGameAddition = noPostResultGameAddition;
        }
    }

    public sealed class NormalStatisticalPowerAuditResult
    {
        public int AttemptNumber { get; }
        public double Alpha { get; }
        public int PairCount { get; }
        public double AssumedTrueScoreRate { get; }
        public double ObservedSplitPairRate { get; }
        public double PredictedPower { get; }
        public double MinimumReachablePValue { get; }
        public bool IsScheduledAudit { get; }
        public bool GuaranteeConditionsSatisfied { get; }
        public bool PowerWarning { get; }
        public bool MinimumPUnreachable { get; }
        public bool RequiresRedesignProposal { get; }
        public bool AutomaticPairCountChangeAllowed => false;

        internal NormalStatisticalPowerAuditResult(
            int attemptNumber,
            double alpha,
            int pairCount,
            double assumedTrueScoreRate,
            double observedSplitPairRate,
            double predictedPower,
            double minimumReachablePValue,
            bool isScheduledAudit,
            bool guaranteeConditionsSatisfied,
            bool previousScheduledAuditWasBelowTarget)
        {
            AttemptNumber = attemptNumber;
            Alpha = alpha;
            PairCount = pairCount;
            AssumedTrueScoreRate = assumedTrueScoreRate;
            ObservedSplitPairRate = observedSplitPairRate;
            PredictedPower = predictedPower;
            MinimumReachablePValue = minimumReachablePValue;
            IsScheduledAudit = isScheduledAudit;
            GuaranteeConditionsSatisfied = guaranteeConditionsSatisfied;
            PowerWarning = isScheduledAudit && predictedPower < 0.80d;
            MinimumPUnreachable = minimumReachablePValue >= alpha;
            RequiresRedesignProposal = isScheduledAudit
                && (MinimumPUnreachable || (PowerWarning && previousScheduledAuditWasBelowTarget));
        }
    }

    public sealed class NormalStatisticalPowerAudit
    {
        private const double ApprovedTargetScoreRate = 0.65d;
        private const double ApprovedTargetPower = 0.80d;
        private const double Normal975 = 1.959963984540054d;

        private readonly NormalIntegratedLearningSettings settings;

        public NormalStatisticalPowerAudit(NormalIntegratedLearningSettings settings)
        {
            this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
        }

        public NormalStatisticalPowerAuditResult Evaluate(
            int completedConfirmationAttempt,
            int pairCount,
            double observedSplitPairRate,
            NormalStatisticalGuaranteeConditions guaranteeConditions,
            bool previousScheduledAuditWasBelowTarget)
        {
            if (completedConfirmationAttempt <= 0)
                throw new ArgumentOutOfRangeException(nameof(completedConfirmationAttempt));
            if (pairCount <= 0) throw new ArgumentOutOfRangeException(nameof(pairCount));
            if (observedSplitPairRate < 0d || observedSplitPairRate > 1d)
                throw new ArgumentOutOfRangeException(nameof(observedSplitPairRate));
            if (guaranteeConditions == null) throw new ArgumentNullException(nameof(guaranteeConditions));

            double alpha = settings.AlphaSpending.GetAlpha(completedConfirmationAttempt);
            double predicted = CalculatePredictedPower(
                pairCount, ApprovedTargetScoreRate, observedSplitPairRate, alpha);
            int informative = Math.Max(0, Math.Min(
                pairCount,
                (int)Math.Floor(pairCount * (1d - observedSplitPairRate) + 1e-12d)));
            double minimumP = Math.Pow(0.5d, informative);
            return new NormalStatisticalPowerAuditResult(
                completedConfirmationAttempt,
                alpha,
                pairCount,
                ApprovedTargetScoreRate,
                observedSplitPairRate,
                predicted,
                minimumP,
                settings.IsPowerAuditDue(completedConfirmationAttempt),
                guaranteeConditions.IsSatisfied,
                previousScheduledAuditWasBelowTarget);
        }

        public static double CalculatePredictedPower(
            int pairCount,
            double trueScoreRate,
            double splitPairRate,
            double alpha)
        {
            if (pairCount <= 0) throw new ArgumentOutOfRangeException(nameof(pairCount));
            if (trueScoreRate <= 0.5d || trueScoreRate >= 1d)
                throw new ArgumentOutOfRangeException(nameof(trueScoreRate));
            if (splitPairRate < 0d || splitPairRate > 1d)
                throw new ArgumentOutOfRangeException(nameof(splitPairRate));
            if (alpha <= 0d || alpha >= 1d) throw new ArgumentOutOfRangeException(nameof(alpha));

            double candidateSweep = trueScoreRate - (0.5d * splitPairRate);
            double incumbentSweep = 1d - trueScoreRate - (0.5d * splitPairRate);
            if (candidateSweep < -1e-12d || incumbentSweep < -1e-12d)
                throw new ArgumentException("得点率と1勝1敗割合の組合せが成立しません。");
            candidateSweep = Math.Max(0d, candidateSweep);
            incumbentSweep = Math.Max(0d, incumbentSweep);

            double[] logFactorial = new double[pairCount + 1];
            for (int i = 2; i <= pairCount; i++) logFactorial[i] = logFactorial[i - 1] + Math.Log(i);
            double power = 0d;
            for (int a = 0; a <= pairCount; a++)
            {
                for (int b = 0; b <= pairCount - a; b++)
                {
                    int c = pairCount - a - b;
                    if (!PassesAdoptionApproximation(a, b, c, alpha)) continue;
                    double logProbability = logFactorial[pairCount]
                        - logFactorial[a] - logFactorial[b] - logFactorial[c]
                        + LogProbability(a, candidateSweep)
                        + LogProbability(b, splitPairRate)
                        + LogProbability(c, incumbentSweep);
                    power += Math.Exp(logProbability);
                }
            }
            return Math.Max(0d, Math.Min(1d, power));
        }

        private static bool PassesAdoptionApproximation(int a, int b, int c, double alpha)
        {
            int n = a + b + c;
            double mean = (a + (0.5d * b)) / n;
            if (mean < 0.55d) return false;
            double sumSquares = a * Math.Pow(1d - mean, 2d)
                + b * Math.Pow(0.5d - mean, 2d)
                + c * Math.Pow(mean, 2d);
            double sampleVariance = n > 1 ? sumSquares / (n - 1d) : 0d;
            double lower = mean - Normal975 * Math.Sqrt(sampleVariance / n);
            if (lower <= 0.5d) return false;
            return ExactSignUpperTail(a, c) < alpha;
        }

        private static double ExactSignUpperTail(int candidateSweeps, int incumbentSweeps)
        {
            int m = candidateSweeps + incumbentSweeps;
            if (m == 0) return 1d;
            double result = 0d;
            for (int k = candidateSweeps; k <= m; k++)
            {
                result += Math.Exp(LogCombination(m, k) - (m * Math.Log(2d)));
            }
            return Math.Min(1d, result);
        }

        private static double LogCombination(int n, int k)
        {
            if (k < 0 || k > n) return double.NegativeInfinity;
            k = Math.Min(k, n - k);
            double value = 0d;
            for (int i = 1; i <= k; i++) value += Math.Log(n - k + i) - Math.Log(i);
            return value;
        }

        private static double LogProbability(int count, double probability)
        {
            if (count == 0) return 0d;
            if (probability <= 0d) return double.NegativeInfinity;
            return count * Math.Log(probability);
        }
    }
}
