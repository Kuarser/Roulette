using System;

namespace RouletteDeluxe
{
    internal enum BallyValueState
    {
        Available,
        MissingSource,
        MissingBaseline,
        CorruptBaseline,
        SourceChanged,
        CounterRollback,
        InvalidDenominator
    }

    internal struct BallyMeasuredValue
    {
        public BallyValueState state;
        public long value;
        public string reason;

        public bool Available { get { return state == BallyValueState.Available; } }

        public static BallyMeasuredValue Ok(long value)
        {
            return new BallyMeasuredValue { state = BallyValueState.Available, value = value };
        }

        public static BallyMeasuredValue Invalid(BallyValueState state, string reason)
        {
            return new BallyMeasuredValue { state = state, reason = reason };
        }
    }

    // Shared accounting semantics for UI and offline behavior tests. All values
    // are raw counters; callers decide how to format their unit/currency label.
    internal struct BallyMachineMeters
    {
        public ulong? CoinIn, CoinOut, Games, Bills;
        public string Hold { get { return BallyAccountingRules.Hold(CoinIn, CoinOut); } }
        public string Yield { get { return CoinIn.HasValue && CoinOut.HasValue
            ? BallyAccountingRules.Percent(CoinOut.Value, CoinIn.Value) : "—"; } }
        public string Net { get { return CoinIn.HasValue && CoinOut.HasValue
            ? ((decimal)CoinOut.Value - CoinIn.Value).ToString("0", System.Globalization.CultureInfo.InvariantCulture) : "—"; } }
    }

    internal static class BallyAccountingRules
    {
        public static BallyMeasuredValue Master(long current, bool sourceAvailable)
        {
            return sourceAvailable
                ? BallyMeasuredValue.Ok(current)
                : BallyMeasuredValue.Invalid(BallyValueState.MissingSource, "source unavailable");
        }

        public static BallyMeasuredValue Period(long current, long baseline, bool hasBaseline,
            bool baselineValid, bool sameSource)
        {
            if (!hasBaseline) return BallyMeasuredValue.Invalid(BallyValueState.MissingBaseline, "no baseline");
            if (!baselineValid) return BallyMeasuredValue.Invalid(BallyValueState.CorruptBaseline, "baseline corrupt");
            if (!sameSource) return BallyMeasuredValue.Invalid(BallyValueState.SourceChanged, "source changed");
            if (current < baseline) return BallyMeasuredValue.Invalid(BallyValueState.CounterRollback, "counter rollback");
            return BallyMeasuredValue.Ok(current - baseline);
        }

        // Total In/Out are confirmed cash movements only. Bet/wager and win/return
        // counters are separate measures and must never be substituted here.
        public static BallyMeasuredValue TotalIn(bool confirmedAvailable, long confirmedValue)
        {
            return confirmedAvailable
                ? BallyMeasuredValue.Ok(confirmedValue)
                : BallyMeasuredValue.Invalid(BallyValueState.MissingSource, "no confirmed inflow source");
        }

        public static BallyMeasuredValue TotalOut(bool confirmedAvailable, long confirmedValue)
        {
            return confirmedAvailable
                ? BallyMeasuredValue.Ok(confirmedValue)
                : BallyMeasuredValue.Invalid(BallyValueState.MissingSource, "no confirmed outflow source");
        }

        public static BallyMeasuredValue Net(BallyMeasuredValue outValue, BallyMeasuredValue inValue)
        {
            if (!outValue.Available)
                return BallyMeasuredValue.Invalid(outValue.state, outValue.reason ?? "out unavailable");
            if (!inValue.Available)
                return BallyMeasuredValue.Invalid(inValue.state, inValue.reason ?? "in unavailable");
            return BallyMeasuredValue.Ok(outValue.value - inValue.value);
        }

        public static BallyMeasuredValue Rate(BallyMeasuredValue outValue, BallyMeasuredValue inValue)
        {
            if (!outValue.Available)
                return BallyMeasuredValue.Invalid(outValue.state, outValue.reason ?? "out unavailable");
            if (!inValue.Available)
                return BallyMeasuredValue.Invalid(inValue.state, inValue.reason ?? "in unavailable");
            if (inValue.value <= 0)
                return BallyMeasuredValue.Invalid(BallyValueState.InvalidDenominator, "zero or negative denominator");
            return BallyMeasuredValue.Ok((long)Math.Round(outValue.value * 100m / inValue.value,
                MidpointRounding.AwayFromZero));
        }

        public static string Percent(decimal numerator, decimal denominator)
        {
            if (denominator <= 0m) return "—";
            return (numerator * 100m / denominator).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " %";
        }

        public static string Hold(decimal? wagered, decimal? returned)
        {
            if (!wagered.HasValue || !returned.HasValue) return "—";
            return Percent(wagered.Value - returned.Value, wagered.Value);
        }

        // Keep full uint64 precision. A missing baseline only invalidates this slot.
        public static ulong? Meter(ulong? current, bool period, ulong? baseline)
        {
            if (!period) return current;
            if (!current.HasValue || !baseline.HasValue || current.Value < baseline.Value) return null;
            return current.Value - baseline.Value;
        }

        public static string MeterText(ulong? value, bool count = false)
        {
            return value.HasValue ? value.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + (count ? "" : " SAS units") : "—";
        }

        public static string Format(BallyMeasuredValue value)
        {
            return value.Available ? value.value.ToString() : "—";
        }
    }
}
