param(
    [string]$Root = '',
    [string]$Csc = 'C:\Program Files\dotnet\sdk\11.0.101\Roslyn\bincore\csc.dll'
)

$ErrorActionPreference = 'Stop'
if (-not $Root) { $Root = (Get-Location).Path }
$work = Join-Path $Root '.tmp\bally-card-rules-tests'
New-Item -ItemType Directory -Force $work | Out-Null

$driver = @'
using System;
using System.Collections.Generic;
using RouletteDeluxe;

internal static class Program
{
    private static int failures;

    private static void Check(string id, bool ok, string expected, string actual)
    {
        if (ok) Console.WriteLine("PASS " + id);
        else
        {
            failures++;
            Console.WriteLine("FAIL " + id + " expected=" + expected + " actual=" + actual);
        }
    }

    private static void CheckEq(string id, long actual, long expected)
    {
        Check(id, actual == expected, expected.ToString(), actual.ToString());
    }

    private static void CheckStr(string id, string actual, string expected)
    {
        Check(id, actual == expected, expected ?? "<null>", actual ?? "<null>");
    }

    private static void CheckBool(string id, bool actual, bool expected, bool unusedDetail = false)
    {
        Check(id, actual == expected, expected.ToString(), actual.ToString());
    }

    private static int[] AccountPacket(int result = 0, int words = 65)
    {
        int[] data = new int[words];
        data[0] = result;
        for (int p = 0; p < 8 && 1 + p * 8 + 7 < words; ++p)
        {
            int b = 1 + p * 8;
            data[b] = 100 + p;
            data[b + 1] = 1000 + p;       // CoinIn
            data[b + 2] = 20 + p;         // CoinOut
            data[b + 3] = 5 + p;          // ScoreIn
            data[b + 4] = 4 + p;          // ScoreOut
            data[b + 5] = 3000 + p;       // Credit
            data[b + 6] = 5000 + p;       // Bets
            data[b + 7] = 2500 + p;       // Wins
        }
        return data;
    }

    private static int[] StatusPacket(int raw = 1, int printer = 2, int jackpot = 777,
        int remain = 55, int winLock = 123, int players = 10, int words = 68)
    {
        int[] data = new int[words];
        for (int i = 0; i < words; ++i) data[i] = i;
        if (words > 0) data[0] = raw;
        if (words > 1) data[1] = printer;
        if (words > 2) data[2] = jackpot;
        if (words > 3) data[3] = remain;
        if (words > 4) data[4] = winLock;
        if (words >= 14)
        {
            data[8] = 7;
            data[9] = 900;
            data[10] = 800;
            data[11] = 700;
            data[12] = 600;
        }
        return data;
    }

    private static int[] MeterPacket(int status, uint maskLow, uint maskHigh, uint maxAgeMs,
        Func<int, ulong> valueAt)
    {
        int[] data = new int[84];
        data[0] = status;
        data[1] = unchecked((int)maskLow);
        data[2] = unchecked((int)maskHigh);
        data[3] = unchecked((int)maxAgeMs);
        for (int i = 0; i < 40; ++i)
        {
            ulong value = valueAt == null ? 0UL : valueAt(i);
            data[4 + 2 * i] = unchecked((int)(uint)(value & 0xFFFFFFFFUL));
            data[5 + 2 * i] = unchecked((int)(uint)(value >> 32));
        }
        return data;
    }

    private static int[] FullBillMeter(uint maxAgeMs = 0)
    {
        return MeterPacket(0, 0xFFFFFFFFu, 0xFFu, maxAgeMs, i =>
        {
            if (i >= 19 && i <= 27) return (ulong)(i - 18);
            return (ulong)(100 + i);
        });
    }

    private static void RunD1Account()
    {
        var state = new BallyCardAccountState();
        int[] packet = AccountPacket();
        string error;
        CheckBool("D1.account_first_accept_redraw", state.TryAccept(packet, 0f, out error), true);
        CheckStr("D1.account_first_error", error, "");
        CheckEq("D1.account_players", state.Players.Count, 8);
        CheckBool("D1.account_fresh_at_0", state.IsFresh(0f), true);
        CheckBool("D1.account_fresh_at_3", state.IsFresh(3.0f), true);
        CheckBool("D1.account_expired_after_3", state.IsFresh(3.01f), false);
        CheckBool("D1.account_observe_expiry_redraw", state.ObserveFreshness(3.01f), true);
        CheckBool("D1.account_observe_expiry_again", state.ObserveFreshness(3.2f), false);

        // Same 20016 content after expiry must still request the card redraw.
        CheckBool("D1.account_same_value_recovery_redraw", state.TryAccept(packet, 4f, out error), true);
        CheckStr("D1.account_recovery_error", error, "");
        CheckBool("D1.account_recovered_fresh", state.IsFresh(4f), true);
        CheckEq("D1.account_recovered_distinct_frames", state.DistinctFrames, 1);
        CheckEq("D1.account_recovered_players", state.Players.Count, 8);
        CheckEq("D1.account_recovered_sum_bets", state.Players[0].Bets, 5000);

        // A fresh duplicate with identical content must not churn the redraw.
        CheckBool("D1.account_same_value_while_fresh_no_redraw", state.TryAccept(packet, 4.5f, out error), false);
        CheckStr("D1.account_duplicate_error", error, "");

        // Only the verified 65-word 20016 reply is accepted; other player
        // counts and unverified DelayBets/DelayWins tails are rejected.
        CheckBool("D1.account_truncated_rejected", state.TryAccept(AccountPacket(0, 64), 5f, out error), false);
        Check("D1.account_truncated_reason", error.IndexOf("expected=65", StringComparison.Ordinal) >= 0, "expected=65", error);
        CheckBool("D1.account_extra_words_rejected", state.TryAccept(AccountPacket(0, 66), 5f, out error), false);
        CheckBool("D1.account_delay_tail_rejected", state.TryAccept(AccountPacket(0, 67), 5f, out error), false);
        CheckBool("D1.account_result_error_rejected", state.TryAccept(AccountPacket(-2), 5f, out error), false);
        Check("D1.account_result_error_reason", error.IndexOf("result=-2", StringComparison.Ordinal) >= 0, "result=-2", error);
        CheckBool("D1.account_bad_packet_keeps_snapshot", state.IsFresh(5f) && state.Players.Count == 8, true, false);
    }

    private static void RunD1Status()
    {
        var state = new BallyCardStatusState();
        string error;
        int[] live = StatusPacket();
        CheckBool("D1.status_live_first_accept", state.TryAcceptLive(live, 0f, out error), true);
        CheckStr("D1.status_live_error", error, "");
        CheckBool("D1.status_live_source", state.Source == BallyCardStatusSource.LivePacket, true);
        CheckBool("D1.status_live_fresh", state.IsFresh(0f), true);
        CheckBool("D1.status_live_fresh_at_3", state.IsFresh(3.0f), true);
        CheckBool("D1.status_live_expired_after_3", state.IsFresh(3.01f), false);
        CheckBool("D1.status_observe_expiry", state.ObserveFreshness(3.01f), true);
        CheckBool("D1.status_same_reply_recovery_redraw", state.TryAcceptLive(live, 3.2f, out error), true);
        CheckBool("D1.status_recovery_fresh", state.IsFresh(3.2f), true);
        Check("D1.status_describe_fresh", BallyCardStatusRules.DescribeSource(state, 3.2f).IndexOf("live reply", StringComparison.Ordinal) >= 0,
            "live reply", BallyCardStatusRules.DescribeSource(state, 3.2f));
        CheckEq("D1.status_live_frames", state.AcceptedLiveFrames, 2);
        CheckBool("D1.status_truncated_rejected", state.TryAcceptLive(StatusPacket(0, 0, 0, 0, 0, 0, 13), 4f, out error), false);
        Check("D1.status_truncated_reason", error.IndexOf("expected=8+6*N", StringComparison.Ordinal) >= 0, "expected=8+6*N", error);
        CheckBool("D1.status_live_snapshot_kept", state.IsFresh(4f) && state.PlayerCount == 10, true, false);

        // Normal hardware mirrors the SBoxIdea cache; it has no SDK receive
        // time, so it is never fresh and repeated reads cannot extend validity.
        var cached = new BallyCardStatusState();
        CheckBool("D1.status_cache_first_changed", cached.AcceptSdkCache(1, 2, 777, 55, 123, 10), true);
        CheckBool("D1.status_cache_flag", cached.IsCache, true);
        CheckBool("D1.status_cache_never_fresh", cached.IsFresh(0f) || cached.IsFresh(100f), false);
        CheckBool("D1.status_cache_repeat_no_change", cached.AcceptSdkCache(1, 2, 777, 55, 123, 10), false);
        Check("D1.status_cache_received_at_unchanged", cached.ReceivedAt == -10f, "-10", cached.ReceivedAt.ToString());
        Check("D1.status_cache_describe", BallyCardStatusRules.DescribeSource(cached, 100f).IndexOf("SBoxIdea cache", StringComparison.Ordinal) >= 0 &&
            BallyCardStatusRules.DescribeSource(cached, 100f).IndexOf("no SDK receive time", StringComparison.Ordinal) >= 0,
            "SBoxIdea cache / no SDK receive time", BallyCardStatusRules.DescribeSource(cached, 100f));

        var liveThenCache = new BallyCardStatusState();
        liveThenCache.TryAcceptLive(live, 0f, out error);
        CheckBool("D1.status_live_was_fresh", liveThenCache.IsFresh(1f), true);
        CheckBool("D1.status_cache_after_live_changes_source", liveThenCache.AcceptSdkCache(1, 2, 777, 55, 123, 10), true);
        CheckBool("D1.status_cache_after_live_not_fresh", liveThenCache.IsFresh(1f), false);
        CheckBool("D1.status_cache_after_live_marked_cache", liveThenCache.IsCache, true);
        CheckBool("D1.status_unavailable_clear", liveThenCache.MarkUnavailable(), true);
        CheckBool("D1.status_unavailable_after", liveThenCache.Available, false);
    }

    private static void RunD2Meter()
    {
        // Zero valid bits: status 0 reply is well-formed, but no meter readable.
        int[] zero = MeterPacket(0, 0u, 0u, 0u, null);
        BallyCardMeterSnapshot zeroSnapshot;
        BallyMeterFrameState zeroState = BallyCardSnapshotRules.ParseMeterFrame(zero, out zeroSnapshot);
        Check("D2.zero_state_ok", zeroState == BallyMeterFrameState.Ok, "Ok", zeroState.ToString());
        CheckEq("D2.zero_valid_count", zeroSnapshot.ValidCount, 0);
        CheckBool("D2.zero_values_enabled", zeroSnapshot.ValuesEnabled, true);
        var meter = new BallyCardMeterState();
        string error;
        CheckBool("D2.zero_accept", meter.TryAcceptFrame(zero, 0f, out error), true);
        ulong value;
        CheckBool("D2.zero_no_readable_slot", meter.TryGetMeter(0, 0f, out value) || meter.TryGetMeter(19, 0f, out value), false);
        CheckStr("D2.zero_describe", BallyCardMeterRules.DescribeStatus(meter, 0f, true), "20509 status=0 \u00b7 valid 0/40");
        BallyBillMeterReport zeroBill = BallyCardMeterRules.BuildBillReport(meter, 0f, null, null);
        CheckBool("D2.zero_bill_meter_available", zeroBill.MeterAvailable, true);
        CheckBool("D2.zero_bill_any_valid", zeroBill.AnyValid, false);
        CheckBool("D2.zero_bill_not_complete", zeroBill.Complete, false);
        CheckBool("D2.zero_bill_cumulative_unavailable", zeroBill.CumulativeAvailable, false);
        Check("D2.zero_bill_reason", zeroBill.CumulativeUnavailableReason.IndexOf("incomplete: 0/9", StringComparison.Ordinal) >= 0,
            "incomplete: 0/9", zeroBill.CumulativeUnavailableReason);

        // Partial valid mask: only asserted slots are readable; missing slots
        // must stay unavailable and cannot form a complete total.
        uint partialLow = (1u << 0) | (1u << 1) | (1u << 5) | (1u << 7) | (1u << 19) | (1u << 20);
        int[] partial = MeterPacket(0, partialLow, 0u, 0u, i => (ulong)(i == 19 ? 4 : i == 20 ? 9 : 100 + i));
        BallyCardMeterSnapshot partialSnapshot;
        Check("D2.partial_state_ok", BallyCardSnapshotRules.ParseMeterFrame(partial, out partialSnapshot) == BallyMeterFrameState.Ok,
            "Ok", "bad");
        CheckEq("D2.partial_valid_count", partialSnapshot.ValidCount, 6);
        meter = new BallyCardMeterState();
        meter.TryAcceptFrame(partial, 0f, out error);
        CheckBool("D2.partial_slot0_valid", meter.TryGetMeter(0, 0f, out value) && value == 100UL, true, false);
        CheckBool("D2.partial_slot19_valid", meter.TryGetMeter(19, 0f, out value) && value == 4UL, true, false);
        CheckBool("D2.partial_slot20_valid", meter.TryGetMeter(20, 0f, out value) && value == 9UL, true, false);
        CheckBool("D2.partial_slot21_missing", meter.TryGetMeter(21, 0f, out value), false);
        BallyBillMeterReport partialBill = BallyCardMeterRules.BuildBillReport(meter, 0f, null, null);
        CheckEq("D2.partial_bill_valid_slots", partialBill.ValidSlots, 2);
        CheckBool("D2.partial_bill_not_complete", partialBill.Complete, false);
        CheckBool("D2.partial_bill_cumulative_unavailable", partialBill.CumulativeAvailable, false);
        CheckEq("D2.partial_bill_count19", (long)partialBill.Counts[0], 4);
        CheckEq("D2.partial_bill_count20", (long)partialBill.Counts[1], 9);
        CheckBool("D2.partial_bill_slot21_missing_valid", partialBill.SlotValid[2], false);
        Check("D2.partial_bill_reason", partialBill.CumulativeUnavailableReason.IndexOf("incomplete: 2/9", StringComparison.Ordinal) >= 0,
            "incomplete: 2/9", partialBill.CumulativeUnavailableReason);

        // Above 32-bit range: slots 32..39 are selected by the high mask, and
        // their 64-bit values are reconstructed from low, high word in order.
        int[] high = MeterPacket(0, 0u, 0xFFu, 0u, i =>
        {
            if (i == 32) return 0x0000000200000001UL;
            if (i == 39) return 0x0000000100000002UL;
            return (ulong)i;
        });
        BallyCardMeterSnapshot highSnapshot;
        Check("D2.high_state_ok", BallyCardSnapshotRules.ParseMeterFrame(high, out highSnapshot) == BallyMeterFrameState.Ok,
            "Ok", "bad");
        CheckEq("D2.high_valid_count", highSnapshot.ValidCount, 8);
        meter = new BallyCardMeterState();
        meter.TryAcceptFrame(high, 0f, out error);
        CheckBool("D2.high_slot39_value", meter.TryGetMeter(39, 0f, out value) && value == 4294967298UL, true, false);
        CheckBool("D2.high_slot32_value", meter.TryGetMeter(32, 0f, out value) && value == 8589934593UL, true, false);
        CheckBool("D2.high_slot31_invalid", meter.TryGetMeter(31, 0f, out value), false);
        CheckBool("D2.high_slot0_invalid", meter.TryGetMeter(0, 0f, out value), false);

        // Exact 84 words and legal 40-bit mask only; reserved high-mask bits
        // and any other length are rejected without enabling values.
        int[] reservedMask = MeterPacket(0, 0xFFFFFFFFu, 0x100u, 0u, i => (ulong)i);
        BallyCardMeterSnapshot reservedSnapshot;
        Check("D2.reserved_mask_rejected", BallyCardSnapshotRules.ParseMeterFrame(reservedMask, out reservedSnapshot) == BallyMeterFrameState.BadMask,
            "BadMask", "other");
        CheckBool("D2.reserved_mask_values_disabled", reservedSnapshot.ValuesEnabled, false);
        int[] shortFrame = new int[83];
        BallyCardMeterSnapshot shortSnapshot;
        Check("D2.short_frame_bad_length", BallyCardSnapshotRules.ParseMeterFrame(shortFrame, out shortSnapshot) == BallyMeterFrameState.BadLength,
            "BadLength", "other");
        Check("D2.short_frame_reason", shortSnapshot.Error.IndexOf("expected=84", StringComparison.Ordinal) >= 0,
            "expected=84", shortSnapshot.Error);
        int[] longFrame = new int[85];
        BallyCardMeterSnapshot longSnapshot;
        Check("D2.long_frame_bad_length", BallyCardSnapshotRules.ParseMeterFrame(longFrame, out longSnapshot) == BallyMeterFrameState.BadLength,
            "BadLength", "other");
        var rejectState = new BallyCardMeterState();
        CheckBool("D2.bad_length_reject", rejectState.TryAcceptFrame(shortFrame, 0f, out error), false);
        Check("D2.bad_length_reject_message", rejectState.LastError.IndexOf("expected=84", StringComparison.Ordinal) >= 0,
            "expected=84", rejectState.LastError);
        CheckBool("D2.bad_length_no_snapshot", rejectState.HasSnapshot, false);

        // Unknown/non-zero status: retain raw code only, no guessed cause.
        int[] unknown = MeterPacket(-2, 0xFFFFFFFFu, 0xFFu, 0u, i => (ulong)(1000 + i));
        BallyCardMeterSnapshot unknownSnapshot;
        Check("D2.unknown_status_state", BallyCardSnapshotRules.ParseMeterFrame(unknown, out unknownSnapshot) == BallyMeterFrameState.NonZeroStatus,
            "NonZeroStatus", "other");
        CheckEq("D2.unknown_status_raw", unknownSnapshot.RawStatus, -2);
        CheckBool("D2.unknown_status_values_disabled", unknownSnapshot.ValuesEnabled, false);
        meter = new BallyCardMeterState();
        meter.TryAcceptFrame(unknown, 0f, out error);
        CheckBool("D2.unknown_status_no_values", meter.TryGetMeter(0, 0f, out value), false);
        string unknownText = BallyCardMeterRules.DescribeStatus(meter, 0f, true);
        CheckStr("D2.unknown_status_text", unknownText, "20509 status=-2 \u00b7 no readable values");
        Check("D2.unknown_status_no_guess", unknownText.IndexOf("refresh", StringComparison.OrdinalIgnoreCase) < 0 &&
            unknownText.IndexOf("not ready", StringComparison.OrdinalIgnoreCase) < 0, "no guessed cause", unknownText);
        BallyBillMeterReport unknownBill = BallyCardMeterRules.BuildBillReport(meter, 0f, null, null);
        CheckBool("D2.unknown_status_bill_unavailable", unknownBill.MeterAvailable, false);

        // Device-reported maxAgeMs over the 4 s budget is stale; boundary 4000
        // is still accepted. Receive-age > 4 s also expires and recovery with
        // an identical frame requests a redraw.
        int[] staleAge = FullBillMeter(4001u);
        BallyCardMeterSnapshot staleSnapshot;
        Check("D2.max_age_4001_stale", BallyCardSnapshotRules.ParseMeterFrame(staleAge, out staleSnapshot) == BallyMeterFrameState.StaleAge,
            "StaleAge", "other");
        CheckBool("D2.max_age_4001_values_disabled", staleSnapshot.ValuesEnabled, false);
        int[] boundaryAge = FullBillMeter(4000u);
        BallyCardMeterSnapshot boundarySnapshot;
        Check("D2.max_age_4000_ok", BallyCardSnapshotRules.ParseMeterFrame(boundaryAge, out boundarySnapshot) == BallyMeterFrameState.Ok,
            "Ok", "other");
        meter = new BallyCardMeterState();
        int[] full = FullBillMeter();
        CheckBool("D2.full_accept_redraw", meter.TryAcceptFrame(full, 0f, out error), true);
        CheckBool("D2.full_fresh_at_4", meter.IsFresh(4.0f), true);
        CheckBool("D2.full_expired_after_4", meter.IsFresh(4.01f), false);
        CheckBool("D2.full_observe_expiry", meter.ObserveFreshness(4.01f), true);
        Check("D2.full_stale_text", BallyCardMeterRules.DescribeStatus(meter, 4.01f, true).IndexOf("20509 stale", StringComparison.Ordinal) >= 0,
            "20509 stale", BallyCardMeterRules.DescribeStatus(meter, 4.01f, true));

        // Duplicate polling frame: refreshes receipt freshness, is marked as a
        // duplicate, and must not double the displayed cumulative total.
        CheckBool("D2.duplicate_same_frame_no_churn", meter.TryAcceptFrame(full, 4.2f, out error), true);
        CheckBool("D2.duplicate_recovered_fresh", meter.IsFresh(4.2f), true);
        CheckBool("D2.duplicate_flag", meter.LastFrameDuplicate, true);
        CheckEq("D2.duplicate_count", meter.DuplicateFrames, 1);
        CheckEq("D2.distinct_frame_count", meter.DistinctFrames, 1);
        CheckBool("D2.duplicate_still_same_values", meter.TryGetMeter(19, 4.2f, out value) && value == 1UL, true, false);
        CheckBool("D2.duplicate_while_fresh_no_redraw", meter.TryAcceptFrame(full, 4.3f, out error), false);
        CheckEq("D2.duplicate_frames_after_second_dup", meter.DuplicateFrames, 2);

        // Cumulative, period delta and stacker inventory stay separate.
        BallyBillMeterReport bill = BallyCardMeterRules.BuildBillReport(meter, 4.3f, null, null);
        CheckBool("D2.bill_complete_after_duplicate", bill.Complete, true);
        CheckEq("D2.bill_cumulative_count_45", (long)bill.CumulativeCount, 45);
        CheckEq("D2.bill_cumulative_amount_7260", (long)bill.CumulativeAmountUsd, 7260);
        CheckBool("D2.bill_inventory_not_claimed", bill.InventoryAvailable, false);
        Check("D2.bill_inventory_reason", bill.InventoryReason.IndexOf("no cash-box", StringComparison.Ordinal) >= 0,
            "no cash-box", bill.InventoryReason);
        CheckBool("D2.bill_period_without_baseline_unavailable", bill.PeriodAvailable, false);
        CheckStr("D2.bill_period_without_baseline_reason", bill.PeriodUnavailableReason, "no Clear Period baseline");
        ulong[] baseline = new ulong[9];
        bool[] baselineValid = new bool[9];
        for (int i = 0; i < 9; ++i)
        {
            baseline[i] = (ulong)((i + 1) - 1);
            baselineValid[i] = true;
        }
        BallyBillMeterReport periodBill = BallyCardMeterRules.BuildBillReport(meter, 4.3f, baseline, baselineValid);
        CheckBool("D2.period_delta_available", periodBill.PeriodAvailable, true);
        CheckEq("D2.period_delta_count_9", (long)periodBill.PeriodCount, 9);
        CheckEq("D2.period_delta_amount_888", (long)periodBill.PeriodAmountUsd, 888);
        CheckEq("D2.period_master_still_45", (long)periodBill.CumulativeCount, 45);
        baselineValid[4] = false;
        CheckBool("D2.period_missing_slot_unavailable",
            BallyCardMeterRules.BuildBillReport(meter, 4.3f, baseline, baselineValid).PeriodAvailable, false);
        baseline[4] = 10UL;
        baselineValid[4] = true;
        BallyBillMeterReport rollbackBill = BallyCardMeterRules.BuildBillReport(meter, 4.3f, baseline, baselineValid);
        CheckBool("D2.period_rollback_unavailable", rollbackBill.PeriodAvailable, false);
        Check("D2.period_rollback_reason", rollbackBill.PeriodUnavailableReason.IndexOf("rollback", StringComparison.Ordinal) >= 0,
            "rollback", rollbackBill.PeriodUnavailableReason);
    }

    private sealed class FakeListenerRegistry
    {
        public string Owner20001;
        public string Owner54;

        public bool TryAdd20001(string who)
        {
            if (Owner20001 != null) return false;
            Owner20001 = who;
            return true;
        }

        public bool TryAdd54(string who)
        {
            if (Owner54 != null) return false;
            Owner54 = who;
            return true;
        }
    }

    private static void RunD3Ownership()
    {
        // Normal hardware: Load/SBoxIdea owns 20001 and 54. The backend must
        // never attempt to register or steal either listener.
        var normal = new FakeListenerRegistry { Owner20001 = "SBoxIdea", Owner54 = "SBoxIdea" };
        int attempts = 0;
        bool registered = false;
        CheckBool("D3.normal_backend_no_legacy_ownership", BallyCardChannelRules.BackendOwnsLegacyListeners(false), false);
        CheckBool("D3.normal_status_not_attempted",
            BallyCardChannelRules.EnsureLegacyListener(false, ref registered, () => { attempts++; return normal.TryAdd20001("BallyBackend"); }),
            false);
        CheckEq("D3.normal_status_attempt_count", attempts, 0);
        CheckStr("D3.normal_status_owner_stays_sboxidea", normal.Owner20001, "SBoxIdea");
        bool probeRegistered = false;
        CheckBool("D3.normal_version_not_attempted",
            BallyCardChannelRules.EnsureLegacyListener(false, ref probeRegistered, () => { attempts++; return normal.TryAdd54("BallyProbe"); }),
            false);
        CheckStr("D3.normal_version_owner_stays_sboxidea", normal.Owner54, "SBoxIdea");
        CheckEq("D3.normal_total_attempts", attempts, 0);

        // Skip mode: no SBoxIdea listener exists, so the backend claims 20001
        // once and the probe claims 54 once; repeated ticks never duplicate.
        var skip = new FakeListenerRegistry();
        bool skipStatusRegistered = false;
        bool skipProbeRegistered = false;
        attempts = 0;
        CheckBool("D3.skip_backend_owns_legacy", BallyCardChannelRules.BackendOwnsLegacyListeners(true), true);
        CheckBool("D3.skip_status_first_claim",
            BallyCardChannelRules.EnsureLegacyListener(true, ref skipStatusRegistered, () => { attempts++; return skip.TryAdd20001("BallyBackend"); }),
            true);
        CheckBool("D3.skip_status_registered_flag", skipStatusRegistered, true);
        CheckStr("D3.skip_status_owner", skip.Owner20001, "BallyBackend");
        CheckBool("D3.skip_status_second_tick_noop",
            BallyCardChannelRules.EnsureLegacyListener(true, ref skipStatusRegistered, () => { attempts++; return skip.TryAdd20001("BallyBackendAgain"); }),
            false);
        CheckEq("D3.skip_status_single_attempt", attempts, 1);
        CheckStr("D3.skip_status_owner_not_replaced", skip.Owner20001, "BallyBackend");
        CheckBool("D3.skip_version_first_claim",
            BallyCardChannelRules.EnsureLegacyListener(true, ref skipProbeRegistered, () => { attempts++; return skip.TryAdd54("BallyProbe"); }),
            true);
        CheckStr("D3.skip_version_owner", skip.Owner54, "BallyProbe");
        CheckBool("D3.skip_version_second_tick_noop",
            BallyCardChannelRules.EnsureLegacyListener(true, ref skipProbeRegistered, () => { attempts++; return skip.TryAdd54("BallyProbeAgain"); }),
            false);
        CheckEq("D3.skip_total_attempts", attempts, 2);

        // If a slot is already occupied even in skip mode, TryAdd fails and
        // ownership is never overwritten; the failed flag stays false.
        var occupied = new FakeListenerRegistry { Owner20001 = "LegacyOwner" };
        bool occupiedRegistered = false;
        CheckBool("D3.skip_occupied_claim_fails",
            BallyCardChannelRules.EnsureLegacyListener(true, ref occupiedRegistered, () => occupied.TryAdd20001("BallyBackend")),
            false);
        CheckBool("D3.skip_occupied_flag_false", occupiedRegistered, false);
        CheckStr("D3.skip_occupied_owner_kept", occupied.Owner20001, "LegacyOwner");
    }

    private static void RunD3PageScope()
    {
        // Bill Accounting joins the 20509 poll and redraw scope; 20016 stays
        // scoped to Game Master/Period (and Clear Period's own controller).
        CheckBool("D3.bill_owns_20509", BallyCardChannelRules.OwnsMeter20509("Bill Accounting"), true);
        CheckBool("D3.master_owns_20509", BallyCardChannelRules.OwnsMeter20509("Master Accounting"), true);
        CheckBool("D3.period_owns_20509", BallyCardChannelRules.OwnsMeter20509("Period Accounting"), true);
        CheckBool("D3.hardmeter_owns_20509", BallyCardChannelRules.OwnsMeter20509("Hard Meter Setup"), true);
        CheckBool("D3.bill_not_owns_20016", BallyCardChannelRules.OwnsAccount20016("Bill Accounting"), false);
        CheckBool("D3.gamemaster_owns_20016", BallyCardChannelRules.OwnsAccount20016("Game Master"), true);
        CheckBool("D3.gameperiod_owns_20016", BallyCardChannelRules.OwnsAccount20016("Game Period"), true);
        CheckBool("D3.master_not_owns_20016", BallyCardChannelRules.OwnsAccount20016("Master Accounting"), false);
        CheckBool("D3.bill_backend_live_page", BallyCardChannelRules.IsBackendLivePage("Bill Accounting"), true);
        CheckBool("D3.other_page_not_backend_live", BallyCardChannelRules.IsBackendLivePage("Door Button IO Diagnostics"), true);

        // Leaving a page stops the pending request and rejects late replies.
        CheckBool("D3.accept_only_when_pending_and_on_page",
            BallyCardChannelRules.AcceptReply(true, true) && !BallyCardChannelRules.AcceptReply(true, false) &&
            !BallyCardChannelRules.AcceptReply(false, true), true, false);
        CheckBool("D3.leave_triggered", BallyCardChannelRules.StoppedOnLeave(true, false), true);
        CheckBool("D3.on_page_transition_not_leave", BallyCardChannelRules.StoppedOnLeave(true, true), false);

        bool requestPending = true;
        bool pageActive = true;
        bool acceptedOnPage = BallyCardChannelRules.AcceptReply(requestPending, pageActive);
        pageActive = false; // navigate away while a reply is still in flight
        bool stopped = BallyCardChannelRules.StoppedOnLeave(true, pageActive);
        if (stopped) requestPending = false; // production clears pending flag/snapshot on leave
        bool acceptedLate = BallyCardChannelRules.AcceptReply(requestPending, pageActive);
        CheckBool("D3.inflight_accepted_before_leave", acceptedOnPage, true);
        CheckBool("D3.leave_clears_pending", stopped && !requestPending, true, false);
        CheckBool("D3.late_reply_rejected_after_leave", acceptedLate, false);
        CheckBool("D3.no_pending_no_reply", BallyCardChannelRules.AcceptReply(false, true), false);
    }

    public static int Main()
    {
        RunD1Account();
        RunD1Status();
        RunD2Meter();
        RunD3Ownership();
        RunD3PageScope();
        CheckStr("SAS.missing", BallyCardChannelRules.SasStatusText("Printer Test", null), "—");
        CheckStr("SAS.bill_missing", BallyCardChannelRules.SasStatusText("Bill Validator Test", new[]{0,1}), "—");
        CheckStr("SAS.bill", BallyCardChannelRules.SasStatusText("Bill Validator Test", new[]{0,0,0x20101}), "Online (escrow) / code 2");
        CheckStr("SAS.printer", BallyCardChannelRules.SasStatusText("Printer Test", new[]{0,257}), "Printer status 1 (busy)");
        CheckStr("SAS.error", BallyCardChannelRules.SasStatusText("Printer Test", new[]{-2,0}), "Status -2");
        CheckStr("SAS.short", BallyCardChannelRules.SasStatusText("Protocol Accounting", new[]{1,1}), "Invalid reply");
        CheckStr("SAS.invalid", BallyCardChannelRules.SasStatusText("Protocol Accounting", new int[9]), "Link 0 / valid 0");
        CheckStr("SAS.rk3576", BallyCardChannelRules.SasStatusText("Protocol Accounting", new int[10]), "Link 0 / valid 0");
        CheckStr("SAS.valid", BallyCardChannelRules.SasStatusText("Protocol Accounting", new[]{1,1,1,0,0,0,0,0,0}), "Linked / valid");
        var partial = new BallyCardAccountTotals { InvalidPeriodFields = 1 };
        CheckBool("D1.per_field", !partial.HasField(0) && partial.HasField(1) && partial.HasWagerPair, true);
        partial.InvalidPeriodFields = 1 << 6;
        CheckBool("D1.wins_missing", partial.HasWagerPair, false);
        Console.WriteLine(failures == 0
            ? "== Bally card rules behavior failures: 0 =="
            : "== Bally card rules behavior failures: " + failures + " ==");
        return failures == 0 ? 0 : 1;
    }
}
'@

$runtime = Get-ChildItem 'C:\Program Files\dotnet\shared\Microsoft.NETCore.App' |
    Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
if (-not (Test-Path $Csc)) { Write-Host "Missing csc: $Csc"; exit 1 }

$program = Join-Path $work 'Program.cs'
[IO.File]::WriteAllText($program, $driver, [Text.UTF8Encoding]::new($false))
$out = Join-Path $work 'bally-card-rules-tests.dll'
$argsList = @('-nologo', '-target:exe', '-nostdlib+', '-langversion:8.0', ('-out:"' + $out + '"'))
$refs = @()
foreach ($candidate in (Get-ChildItem $runtime.FullName -Filter '*.dll' | ForEach-Object FullName))
{
    try { $null = [Reflection.AssemblyName]::GetAssemblyName($candidate) } catch { continue }
    $refs += $candidate
}
foreach ($r in $refs) { $argsList += ('-r:"' + $r + '"') }
$argsList += @(
    (Join-Path $Root 'Assets\Scripts\Game\Roulette\RouletteBallyCardRules.cs'),
    $program)
$compile = & dotnet $Csc @argsList 2>&1 | Out-String
if ($compile -match 'error CS' -or -not (Test-Path $out))
{
    Write-Host $compile
    exit 1
}
$runtimeConfig = @{
    runtimeOptions = @{
        tfm = 'net10.0'
        framework = @{ name = 'Microsoft.NETCore.App'; version = $runtime.Name }
    }
} | ConvertTo-Json -Depth 5
[IO.File]::WriteAllText(($out -replace '\.dll$','') + '.runtimeconfig.json', $runtimeConfig, [Text.UTF8Encoding]::new($false))
& dotnet $out
exit $LASTEXITCODE
